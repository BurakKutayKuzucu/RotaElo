using System.Text.Json;
using System.Windows;
using RotaElo.Models;
using RotaElo.Services;

namespace RotaElo;

public partial class MainWindow
{
    private readonly AppleMusicMediaService _appleMusicMedia = new();
    private readonly SupabaseSyncService _supabaseSync = new();

    private MediaPlaybackSnapshot _latestMediaSnapshot = MediaPlaybackSnapshot.Empty;
    private readonly HashSet<string> _processedMobileActionIds = new(StringComparer.Ordinal);
    private bool _supabaseAndMediaInitialized;
    private bool _isApplyingRemoteSupabase;
    private string _lastSyncedAppStateSig = string.Empty;
    private string _lastSyncedTodayTasksSig = string.Empty;

    private void InitializeSupabaseAndMedia()
    {
        if (!_supabaseAndMediaInitialized)
        {
            _supabaseAndMediaInitialized = true;

            // 1) Local Windows Apple Music GSMTC tracker -> strictly local ESP-32S bridge (never written to Supabase)
            _appleMusicMedia.MediaChanged += snapshot =>
            {
                _latestMediaSnapshot = snapshot;
                try
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        UpdateAppleMusicStatusUi(snapshot);
                        PushDigitalIdSnapshot();
                    });
                }
                catch { }
            };

            // 2) Supabase Realtime & REST events -> marshal safely onto WPF UI thread
            _supabaseSync.StatusChanged += status =>
            {
                try { Dispatcher.BeginInvoke(() => UpdateSupabaseStatusUi(status)); }
                catch { }
            };

            _supabaseSync.RemoteAppStateReceived += remoteState =>
            {
                try { Dispatcher.BeginInvoke(() => ApplyRemoteSupabaseAppState(remoteState)); }
                catch { }
            };

            _supabaseSync.RemoteTaskUpserted += remoteTask =>
            {
                try { Dispatcher.BeginInvoke(() => ApplyRemoteSupabaseTaskUpsert(remoteTask)); }
                catch { }
            };

            _supabaseSync.RemoteTaskDeleted += deletedTaskId =>
            {
                try { Dispatcher.BeginInvoke(() => ApplyRemoteSupabaseTaskDelete(deletedTaskId)); }
                catch { }
            };
        }

        _appleMusicMedia.Start();
        UpdateAppleMusicStatusUi(_appleMusicMedia.CurrentSnapshot);

        var config = SupabaseSyncService.ResolveConfig(_secretStore.Load());
        _supabaseSync.Configure(config, _data.Settings.SupabaseSyncEnabled);
        UpdateSupabaseStatusUi(_supabaseSync.CurrentStatus);

        if (config.IsConfigured && _data.Settings.SupabaseSyncEnabled)
        {
            _ = PullInitialSupabaseAsync(pushLocalAfterPull: true);
        }
    }

    private void DisposeSupabaseAndMedia()
    {
        try { _appleMusicMedia.Dispose(); } catch { }
        try { _supabaseSync.Dispose(); } catch { }
    }

    private async Task PullInitialSupabaseAsync(bool pushLocalAfterPull)
    {
        var result = await _supabaseSync.PullInitialAsync(_today);
        if (!result.Ok)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (SupabaseFeedbackText != null && !string.IsNullOrWhiteSpace(result.Error))
                {
                    SupabaseFeedbackText.Text = result.Error;
                    SupabaseFeedbackText.Foreground = ResBrush("DangerTextBrush");
                }
            });
            return;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            bool dataChanged = false;
            _isApplyingRemoteSupabase = true;
            try
            {
                if (result.AppState != null)
                {
                    ApplyRemoteSupabaseAppStateCore(result.AppState, ref dataChanged);
                }

                foreach (var remoteTask in result.TodayTasks)
                {
                    if (SupabaseSyncService.MergeRemoteTaskIntoAppData(_data, remoteTask, _today))
                        dataChanged = true;
                }

                if (dataChanged)
                    _storage.Save(_data);

                // Refresh UI & ESP-32S bridge cleanly
                UpdatePomodoroUi();
                RefreshAll();
                PopulateDigitalIdIdleGifCombo();
            }
            finally
            {
                _isApplyingRemoteSupabase = false;
            }

            if (SupabaseFeedbackText != null)
            {
                SupabaseFeedbackText.Text = $"Senkronize edildi ({DateTime.Now:HH:mm:ss}) · {result.TodayTasks.Count} özel görev";
                SupabaseFeedbackText.Foreground = ResBrush("SuccessTextBrush");
            }
        });

        if (pushLocalAfterPull)
        {
            ScheduleSupabaseSyncFromLocalState(forceAppState: true, forceTasks: true);
        }
    }

    private void ApplyRemoteSupabaseAppState(SupabaseAppStateRow remote)
    {
        bool dataChanged = false;
        bool hadPendingActions = remote.MobileActions is { Count: > 0 };
        _isApplyingRemoteSupabase = true;
        try
        {
            ApplyRemoteSupabaseAppStateCore(remote, ref dataChanged);
            if (dataChanged)
                _storage.Save(_data);

            UpdatePomodoroUi();
            PopulateDigitalIdIdleGifCombo();
            if (dataChanged)
            {
                RefreshAll(checkLevelUp: true);
                if (AddictionsOverlay.Visibility == Visibility.Visible) RenderAddictionsView();
                if (TimetableOverlay.Visibility == Visibility.Visible) RenderTimetableView();
            }
            else
            {
                PushDigitalIdSnapshot();
            }
        }
        finally
        {
            _isApplyingRemoteSupabase = false;
        }

        // Push authoritative snapshot back & clear processed mobile_actions queue
        if (hadPendingActions || dataChanged)
        {
            ScheduleSupabaseSyncFromLocalState(forceAppState: true, forceTasks: true);
        }
    }

    private void ApplyRemoteSupabaseAppStateCore(SupabaseAppStateRow remote, ref bool dataChanged)
    {
        // 1) Process queued bidirectional mobile actions (Calendar, Habits, Timetable, Addictions)
        if (remote.MobileActions is { Count: > 0 } &&
            MobileSyncEngine.ApplyMobileActions(_data, remote.MobileActions, _processedMobileActionIds, _today))
        {
            dataChanged = true;
        }

        // 2) Idle GIF selection
        string normalizedGif = DigitalIdBridgeService.NormalizeIdleGifId(remote.IdleGifId);
        if (!string.Equals(_data.Settings.DigitalIdIdleGifId, normalizedGif, StringComparison.Ordinal))
        {
            _data.Settings.DigitalIdIdleGifId = normalizedGif;
            dataChanged = true;
        }

        // 3) Pomodoro state & countdown sync
        _pomodoro.ApplyRemoteState(
            remote.PomodoroState,
            remote.PomodoroEndAt,
            remote.PomodoroRemainingSec,
            remote.PomodoroLabel);

        if (_pomodoro.IsRunning)
            _pomodoroTimer?.Start();
        else
            _pomodoroTimer?.Stop();

        if (PomodoroLabelBox != null)
        {
            _isUpdatingPomodoroUi = true;
            PomodoroLabelBox.Text = _pomodoro.SessionLabel;
            _isUpdatingPomodoroUi = false;
        }

        // Update cached local signature so we don't bounce the exact same state right back
        var rebuilt = SupabaseSyncService.BuildAppStateRow(_data, _pomodoro, _today);
        _lastSyncedAppStateSig = BuildStableAppStateKey(rebuilt);
    }

    private void ApplyRemoteSupabaseTaskUpsert(SupabaseTaskRow remote)
    {
        _isApplyingRemoteSupabase = true;
        try
        {
            if (SupabaseSyncService.MergeRemoteTaskIntoAppData(_data, remote, _today))
            {
                _storage.Save(_data);
                _lastSyncedTodayTasksSig = BuildTodayTasksKey(SupabaseSyncService.BuildTodaySpecialTasks(_data, _today));
                RefreshAll(checkLevelUp: true);
            }
        }
        finally
        {
            _isApplyingRemoteSupabase = false;
        }
    }

    private void ApplyRemoteSupabaseTaskDelete(string taskId)
    {
        _isApplyingRemoteSupabase = true;
        try
        {
            if (SupabaseSyncService.RemoveRemoteTaskFromAppData(_data, taskId, _today))
            {
                _storage.Save(_data);
                _lastSyncedTodayTasksSig = BuildTodayTasksKey(SupabaseSyncService.BuildTodaySpecialTasks(_data, _today));
                RefreshAll();
            }
        }
        finally
        {
            _isApplyingRemoteSupabase = false;
        }
    }

    private void ScheduleSupabaseSyncFromLocalState(bool forceAppState = false, bool forceTasks = false)
    {
        if (!_supabaseAndMediaInitialized || _isApplyingRemoteSupabase || _isInitializing)
            return;
        if (!_supabaseSync.IsEnabled || !_supabaseSync.CurrentConfig.IsConfigured)
            return;

        var appState = SupabaseSyncService.BuildAppStateRow(_data, _pomodoro, _today);
        string appStateSig = BuildStableAppStateKey(appState);
        bool shouldPushState = forceAppState || !string.Equals(appStateSig, _lastSyncedAppStateSig, StringComparison.Ordinal);

        var todayTasks = SupabaseSyncService.BuildTodaySpecialTasks(_data, _today);
        string tasksSig = BuildTodayTasksKey(todayTasks);
        bool shouldPushTasks = forceTasks || !string.Equals(tasksSig, _lastSyncedTodayTasksSig, StringComparison.Ordinal);

        if (shouldPushState)
        {
            _lastSyncedAppStateSig = appStateSig;
            _ = _supabaseSync.PushAppStateAsync(appState);
        }

        if (shouldPushTasks)
        {
            _lastSyncedTodayTasksSig = tasksSig;
            if (todayTasks.Count > 0)
                _ = _supabaseSync.UpsertTasksAsync(todayTasks);
        }
    }

    private void NotifySupabaseTaskDeleted(string taskId, string dateKey)
    {
        if (!_supabaseAndMediaInitialized || _isApplyingRemoteSupabase || _isInitializing)
            return;
        if (!_supabaseSync.IsEnabled || !_supabaseSync.CurrentConfig.IsConfigured)
            return;
        if (!string.Equals(dateKey, RpgEngine.ToDateKey(_today), StringComparison.Ordinal))
            return;

        _ = _supabaseSync.DeleteTaskAsync(taskId);
    }

    /// <summary>
    /// Signature that intentionally ignores 1-second timer countdown ticks while running,
    /// so Supabase only receives writes on real state transitions (Start/Pause/Reset/Label/ELO/GIF).
    /// </summary>
    private static string BuildStableAppStateKey(SupabaseAppStateRow s)
    {
        // Bucket running end_at to 5-second window to ignore local clock jitter while still detecting resets/jumps
        long endBucket = s.PomodoroEndAt.HasValue ? s.PomodoroEndAt.Value.ToUnixTimeSeconds() / 5 : 0;
        int pausedRem = s.PomodoroState == "paused" ? s.PomodoroRemainingSec : 0;
        string snapRaw = s.MobileSnapshot.HasValue ? s.MobileSnapshot.Value.GetRawText() : string.Empty;
        string snapHash = string.IsNullOrEmpty(snapRaw)
            ? string.Empty
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(snapRaw)));
        return $"{s.PomodoroState}|{endBucket}|{pausedRem}|{s.PomodoroLabel}|{s.FaceitElo}|{s.FaceitLevel}|{s.IdleGifId}|{snapHash}";
    }

    private static string BuildTodayTasksKey(List<SupabaseTaskRow> tasks) =>
        string.Join(";", tasks.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => $"{t.Id}:{t.Title}:{t.IsDone}"));

    // ==================== SETTINGS UI (SUPABASE & APPLE MUSIC) ====================

    private void PopulateSupabaseSettingsUi()
    {
        if (SupabaseEnableCheckBox == null || SupabaseUrlBox == null || SupabaseAnonKeyBox == null)
            return;

        bool prev = _isUpdatingSettingsUi;
        _isUpdatingSettingsUi = true;
        try
        {
            var secrets = _secretStore.Load();
            var resolved = SupabaseSyncService.ResolveConfig(secrets);

            SupabaseEnableCheckBox.IsChecked = _data.Settings.SupabaseSyncEnabled;
            SupabaseUrlBox.Text = !string.IsNullOrWhiteSpace(secrets.SupabaseUrl) ? secrets.SupabaseUrl : resolved.Url;
            SupabaseAnonKeyBox.Password = !string.IsNullOrWhiteSpace(secrets.SupabaseAnonKey) ? secrets.SupabaseAnonKey : resolved.AnonKey;
            UpdateSupabaseStatusUi(_supabaseSync.CurrentStatus);
            UpdateAppleMusicStatusUi(_latestMediaSnapshot);
        }
        finally
        {
            _isUpdatingSettingsUi = prev;
        }
    }

    private void UpdateSupabaseStatusUi(SupabaseSyncStatus status)
    {
        if (SupabaseStatusBadge == null || SupabaseStatusDot == null || SupabaseStatusText == null)
            return;

        if (!status.IsConfigured)
        {
            SupabaseStatusText.Text = "Ayarlanmadı";
            SupabaseStatusText.Foreground = HexBrush("#A1A1AA");
            SupabaseStatusDot.Fill = HexBrush("#71717A");
            SupabaseStatusBadge.Background = HexBrush("#27272A");
            SupabaseStatusBadge.BorderBrush = HexBrush("#3F3F46");
            return;
        }

        if (!_data.Settings.SupabaseSyncEnabled)
        {
            SupabaseStatusText.Text = "Kapalı";
            SupabaseStatusText.Foreground = HexBrush("#A1A1AA");
            SupabaseStatusDot.Fill = HexBrush("#71717A");
            SupabaseStatusBadge.Background = HexBrush("#27272A");
            SupabaseStatusBadge.BorderBrush = HexBrush("#3F3F46");
            return;
        }

        if (status.IsRealtimeConnected)
        {
            SupabaseStatusText.Text = "Canlı";
            SupabaseStatusText.Foreground = HexBrush("#4ADE80");
            SupabaseStatusDot.Fill = HexBrush("#22C55E");
            SupabaseStatusBadge.Background = HexBrush("#14532D");
            SupabaseStatusBadge.BorderBrush = HexBrush("#22C55E");
        }
        else
        {
            SupabaseStatusText.Text = "Bağlanıyor";
            SupabaseStatusText.Foreground = HexBrush("#FACC15");
            SupabaseStatusDot.Fill = HexBrush("#EAB308");
            SupabaseStatusBadge.Background = HexBrush("#27272A");
            SupabaseStatusBadge.BorderBrush = HexBrush("#52525B");
        }
    }

    private void UpdateAppleMusicStatusUi(MediaPlaybackSnapshot media)
    {
        if (DigitalIdMediaNowPlayingText == null) return;

        if (media.HasTrack)
        {
            string srcLabel = string.Equals(media.Source, "spotify", StringComparison.OrdinalIgnoreCase) ? "Spotify" : "Apple Music";
            string stateIcon = media.Playing ? "▶" : "❚❚";
            string artistPart = string.IsNullOrWhiteSpace(media.Artist) ? string.Empty : $" — {media.Artist}";
            string artTag = media.ArtId > 0 ? " [Kapak OK]" : string.Empty;
            DigitalIdMediaNowPlayingText.Text = $"{srcLabel} {stateIcon} {media.Title}{artistPart}{artTag}";
            DigitalIdMediaNowPlayingText.Foreground = media.Playing ? HexBrush("#4ADE80") : ResBrush("TextSecondaryBrush");
        }
        else
        {
            DigitalIdMediaNowPlayingText.Text = "Apple Music / Spotify: Çalan parça yok (yalnızca yerel USB)";
            DigitalIdMediaNowPlayingText.Foreground = ResBrush("TextMutedBrush");
        }
    }

    private void SupabaseSyncEnableCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingSettingsUi || _isInitializing) return;
        _data.Settings.SupabaseSyncEnabled = SupabaseEnableCheckBox.IsChecked == true;
        _storage.Save(_data);

        var config = SupabaseSyncService.ResolveConfig(_secretStore.Load());
        _supabaseSync.Configure(config, _data.Settings.SupabaseSyncEnabled);
        UpdateSupabaseStatusUi(_supabaseSync.CurrentStatus);

        if (_data.Settings.SupabaseSyncEnabled && config.IsConfigured)
            _ = PullInitialSupabaseAsync(pushLocalAfterPull: true);
    }

    private async void SupabaseSaveAndConnect_Click(object sender, RoutedEventArgs e)
    {
        string url = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        string anonKey = SupabaseAnonKeyBox.Password.Trim();

        if (!string.IsNullOrWhiteSpace(url) && !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            SupabaseFeedbackText.Text = "Geçerli bir Supabase URL gir (https://xxxx.supabase.co).";
            SupabaseFeedbackText.Foreground = ResBrush("DangerTextBrush");
            return;
        }

        // Persist encrypted in Windows DPAPI secrets.dpapi (never plain-text data.json)
        var currentSecrets = _secretStore.Load();
        var updatedSecrets = currentSecrets with
        {
            SupabaseUrl = url,
            SupabaseAnonKey = anonKey
        };
        _secretStore.Save(updatedSecrets);

        _data.Settings.SupabaseSyncEnabled = SupabaseEnableCheckBox.IsChecked == true;
        _storage.Save(_data);

        var cfg = SupabaseSyncService.ResolveConfig(updatedSecrets);
        _supabaseSync.Configure(cfg, _data.Settings.SupabaseSyncEnabled);
        UpdateSupabaseStatusUi(_supabaseSync.CurrentStatus);

        if (cfg.IsConfigured && _data.Settings.SupabaseSyncEnabled)
        {
            SupabaseFeedbackText.Text = "DPAPI'ye şifreli kaydedildi · Supabase ile senkronize ediliyor...";
            SupabaseFeedbackText.Foreground = ResBrush("TextSecondaryBrush");
            await PullInitialSupabaseAsync(pushLocalAfterPull: true);
        }
        else
        {
            SupabaseFeedbackText.Text = "Kaydedildi (URL/Anon Key boş veya senkron kapalı).";
            SupabaseFeedbackText.Foreground = ResBrush("TextSecondaryBrush");
        }
    }

    private async void SupabasePullNow_Click(object sender, RoutedEventArgs e)
    {
        var cfg = _supabaseSync.CurrentConfig;
        if (!cfg.IsConfigured)
        {
            SupabaseFeedbackText.Text = "Önce Supabase URL ve Anon Key girip kaydet (veya .env dosyası ekle).";
            SupabaseFeedbackText.Foreground = ResBrush("DangerTextBrush");
            return;
        }

        SupabaseFeedbackText.Text = "Supabase'ten son durum çekiliyor...";
        SupabaseFeedbackText.Foreground = ResBrush("TextSecondaryBrush");
        await PullInitialSupabaseAsync(pushLocalAfterPull: true);
    }

    private async void OpenSupabaseSetupWizard_Click(object sender, RoutedEventArgs e)
    {
        var wizard = new SupabaseSetupWizardWindow(_data, _secretStore, _storage, _supabaseSync, _today)
        {
            Owner = this
        };
        bool? result = wizard.ShowDialog();
        PopulateSupabaseSettingsUi();

        if (result == true || wizard.ConnectionSucceeded)
        {
            await PullInitialSupabaseAsync(pushLocalAfterPull: true);
        }
    }
}
