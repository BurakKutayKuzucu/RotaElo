using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RotaElo.Models;
using RotaElo.Services;

namespace RotaElo;

public partial class MainWindow
{
    private bool _isGoogleSyncBusy;

    private void OpenGoogleSetupWizard_Click(object sender, RoutedEventArgs e)
    {
        SettingsOverlay.Visibility = Visibility.Collapsed;
        ProfileOverlay.Visibility = Visibility.Collapsed;

        var wizard = new GoogleSetupWizardWindow(_data, _secretStore, _storage, _googleAuth, _googleSync)
        {
            Owner = this
        };
        bool? connected = wizard.ShowDialog();
        RefreshAll();

        if (connected == true && wizard.ConnectionSucceeded)
        {
            _activeTopTabId = TabGoogleId;
            RefreshAll();
            _ = RunGoogleSyncAsync(isSilent: false);
        }
    }

    private void OpenGoogleSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenSettingsModal(openMailTab: true);
    }

    private void OpenGoogleSettingsFromProfile_Click(object sender, RoutedEventArgs e)
    {
        ProfileOverlay.Visibility = Visibility.Collapsed;
        OpenSettingsModal(openMailTab: true);
    }

    private void GoogleAutoSyncCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingSettingsUi || _isInitializing) return;
        _data.GoogleSettings.AutoSyncEnabled = GoogleAutoSyncCheckBox.IsChecked == true;
        _storage.Save(_data);
    }

    private void DisconnectGoogle_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "Google Takvim & Görevler bağlantısı kesilsin mi?\n\nKayıtlı OAuth tokenları silinecek, ancak RotaElo'deki yerel verilerin korunacaktır.",
            "Google Bağlantısını Kes",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        var currentSecrets = _secretStore.Load();
        _secretStore.Save(currentSecrets with
        {
            GoogleAccessToken = string.Empty,
            GoogleRefreshToken = string.Empty,
            GoogleTokenExpiresAtUtc = null
        });

        _data.GoogleSettings.IsConnected = false;
        _data.GoogleSettings.ConnectedAccountEmail = string.Empty;
        _storage.Save(_data);

        RefreshGoogleSettingsUi();
        RefreshAll();
    }

    private async void SyncGoogleNow_Click(object sender, RoutedEventArgs e)
    {
        if (!_data.GoogleSettings.IsConnected)
        {
            OpenGoogleSetupWizard_Click(sender, e);
            return;
        }

        await RunGoogleSyncAsync(isSilent: false);
    }

    private async Task RunSilentBackgroundGoogleSyncAsync()
    {
        if (_isExplicitExit || !_data.GoogleSettings.IsConnected || !_data.GoogleSettings.AutoSyncEnabled)
            return;

        if (!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())
            return;

        await RunGoogleSyncAsync(isSilent: true);
    }

    private async Task RunGoogleSyncAsync(bool isSilent)
    {
        if (_isGoogleSyncBusy || _isExplicitExit) return;

        _isGoogleSyncBusy = true;
        SetGoogleSyncButtonsEnabled(false);
        if (!isSilent)
            ShowGoogleSyncStatus("Google Takvim ve Google Tasks ile çift yönlü senkronizasyon yapılıyor...", isError: false);

        try
        {
            var result = await _googleSync.SyncAllAsync(_data, _secretStore, _today);
            _storage.Save(_data);

            if (!isSilent)
                ShowGoogleSyncStatus(result.SummaryMessage, isError: false);

            LogMailSync($"Google Senkron: {result.SummaryMessage}");
            RefreshAll(checkLevelUp: result.PhoneXpAwarded > 0);
        }
        catch (Exception ex)
        {
            string msg = $"Google senkronizasyonu tamamlanamadı (çevrimdışı devam ediliyor): {ex.Message}";
            LogMailSync($"Google Senkron hatası ({ex.GetType().Name}): {ex.Message}");
            if (!isSilent)
                ShowGoogleSyncStatus(msg, isError: true);
        }
        finally
        {
            _isGoogleSyncBusy = false;
            SetGoogleSyncButtonsEnabled(true);
        }
    }

    private void SetGoogleSyncButtonsEnabled(bool enabled)
    {
        if (SyncGoogleNowButton != null)
        {
            SyncGoogleNowButton.IsEnabled = enabled;
            SyncGoogleNowButton.Content = enabled ? "Şimdi Senkronize Et" : "Senkronize Ediliyor...";
        }

        if (ProfileSyncGoogleBtn != null)
        {
            ProfileSyncGoogleBtn.IsEnabled = enabled;
            ProfileSyncGoogleBtn.Content = enabled ? "Şimdi Senkronize Et" : "Senkronize Ediliyor...";
        }
    }

    private void ShowGoogleSyncStatus(string message, bool isError)
    {
        if (GoogleSyncStatusBanner != null && GoogleSyncStatusBannerText != null)
        {
            GoogleSyncStatusBanner.Visibility = Visibility.Visible;
            GoogleSyncStatusBannerText.Text = message;
            GoogleSyncStatusBannerText.Foreground = isError ? ResBrush("DangerTextBrush") : ResBrush("SuccessTextBrush");
        }

        if (ProfileOverlay.Visibility == Visibility.Visible && ProfileGoogleFeedbackText != null)
        {
            ProfileGoogleFeedbackText.Visibility = Visibility.Visible;
            ProfileGoogleFeedbackText.Text = message;
            ProfileGoogleFeedbackText.Foreground = isError ? ResBrush("DangerTextBrush") : ResBrush("SuccessTextBrush");
        }
    }

    private void RefreshGoogleSettingsUi()
    {
        if (SettingsGoogleStatusText == null || GoogleAutoSyncCheckBox == null) return;
        var gs = _data.GoogleSettings;
        GoogleAutoSyncCheckBox.IsChecked = gs.AutoSyncEnabled;
        SettingsGoogleStatusText.Text = gs.IsConnected
            ? $"Durum: Bağlı ({(string.IsNullOrWhiteSpace(gs.ConnectedAccountEmail) ? "Google Hesabı" : gs.ConnectedAccountEmail)}) · Takvim: {gs.CalendarName}"
            : "Durum: Bağlı Değil (Kurulum Sihirbazı ile 4 adımda bağlan)";
        SettingsGoogleStatusText.Foreground = gs.IsConnected ? ResBrush("SuccessTextBrush") : ResBrush("TextSecondaryBrush");
        if (SettingsDisconnectGoogleBtn != null)
            SettingsDisconnectGoogleBtn.Visibility = gs.IsConnected ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderProfileGoogleCard()
    {
        if (ProfileGoogleConnText == null || ProfileGoogleMetaText == null) return;
        var gs = _data.GoogleSettings;

        if (gs.IsConnected)
        {
            string acct = string.IsNullOrWhiteSpace(gs.ConnectedAccountEmail) ? "Google Hesabı" : gs.ConnectedAccountEmail;
            ProfileGoogleConnText.Text = $"Durum: Bağlı ({acct})";
            ProfileGoogleConnText.Foreground = ResBrush("SuccessTextBrush");
        }
        else
        {
            ProfileGoogleConnText.Text = "Durum: Bağlı Değil";
            ProfileGoogleConnText.Foreground = ResBrush("TextMutedBrush");
        }

        string lastSync = gs.LastSyncAt.HasValue
            ? gs.LastSyncAt.Value.ToString("dd.MM.yyyy HH:mm")
            : "Henüz yapılmadı";
        string calName = string.IsNullOrWhiteSpace(gs.CalendarName) ? "RotaElo" : gs.CalendarName;
        ProfileGoogleMetaText.Text = $"Son senkronizasyon: {lastSync} · Aktif takvim: {calName}";
    }

    private int GetUnsyncedGoogleItemsCount()
    {
        if (!_data.GoogleSettings.IsConnected) return 0;

        DateOnly min = _today.AddDays(-1);
        DateOnly max = _today.AddDays(60);
        int unsyncedEvents = _data.Tasks.Count(t =>
            (t.Kind == EntryKind.Reminder || RpgEngine.IsBonusTask(t)) &&
            string.IsNullOrWhiteSpace(t.GoogleEventId) &&
            RpgEngine.ParseDateKey(t.DateKey) >= min &&
            RpgEngine.ParseDateKey(t.DateKey) <= max);

        DateOnly taskMax = _today.AddDays(14);
        int unsyncedTasks = _data.Tasks.Count(t =>
            t.Kind == EntryKind.Task && !RpgEngine.IsBonusTask(t) &&
            string.IsNullOrWhiteSpace(t.GoogleTaskId) &&
            RpgEngine.ParseDateKey(t.DateKey) >= min &&
            RpgEngine.ParseDateKey(t.DateKey) <= taskMax);

        return unsyncedEvents + unsyncedTasks;
    }

    private void RenderGoogleSyncView()
    {
        var gs = _data.GoogleSettings;
        string calName = string.IsNullOrWhiteSpace(gs.CalendarName) ? "RotaElo" : gs.CalendarName;
        string listName = string.IsNullOrWhiteSpace(gs.TaskListName) ? "RotaElo" : gs.TaskListName;
        string lastSync = gs.LastSyncAt.HasValue ? gs.LastSyncAt.Value.ToString("d MMM HH:mm", TrCulture) : "Henüz yapılmadı";
        string account = gs.IsConnected
            ? (string.IsNullOrWhiteSpace(gs.ConnectedAccountEmail) ? "Bağlı" : $"Bağlı: {gs.ConnectedAccountEmail}")
            : "Bağlı Değil";

        GoogleSyncMetaText.Text = $"{account} · Son senkronizasyon: {lastSync} · Takvim/Liste: {calName} / {listName}";

        GoogleNotConnectedBox.Visibility = gs.IsConnected ? Visibility.Collapsed : Visibility.Visible;
        GoogleConnectedContent.Visibility = gs.IsConnected ? Visibility.Visible : Visibility.Collapsed;

        if (!gs.IsConnected) return;

        // 1. Upcoming synced / pending events
        GoogleSyncedEventsPanel.Children.Clear();
        var upcomingEvents = _data.Tasks
            .Where(t => (t.Kind == EntryKind.Reminder || RpgEngine.IsBonusTask(t)) &&
                        RpgEngine.ParseDateKey(t.DateKey) >= _today)
            .OrderBy(t => t.DateKey)
            .ThenBy(t => RpgEngine.GetStartTimeSortKey(t.StartTime))
            .Take(8)
            .ToList();

        if (upcomingEvents.Count == 0)
        {
            GoogleSyncedEventsPanel.Children.Add(new TextBlock
            {
                Text = "Yaklaşan etkinlik yok. Takvime veya Mailden Yakalananlar'dan eklediğin Event kayıtları burada görünür.",
                FontSize = 11.2,
                Foreground = ResBrush("TextMutedBrush"),
                TextWrapping = TextWrapping.Wrap
            });
        }
        else
        {
            foreach (var ev in upcomingEvents)
            {
                bool synced = !string.IsNullOrWhiteSpace(ev.GoogleEventId);
                string timeRange = RpgEngine.FormatTimeRange(ev.StartTime, ev.EndTime);
                string meta = RpgEngine.ParseDateKey(ev.DateKey).ToString("d MMM", TrCulture)
                    + (string.IsNullOrEmpty(timeRange) ? "" : $" · {timeRange}")
                    + (string.IsNullOrWhiteSpace(ev.Location) ? "" : $" · {ev.Location}");

                GoogleSyncedEventsPanel.Children.Add(CreateGoogleSyncListRow(
                    ev.Title,
                    meta,
                    synced ? "Senkronize" : "Bekliyor",
                    synced));
            }
        }

        // 2. Daily tasks & due habits in Google Tasks
        GoogleSyncedTasksPanel.Children.Clear();
        string todayKey = RpgEngine.ToDateKey(_today);
        _data.HabitGoogleTaskIdsByDate.TryGetValue(todayKey, out var habitTaskIds);

        var activeTasks = _data.Tasks
            .Where(t => t.Kind == EntryKind.Task && !RpgEngine.IsBonusTask(t) &&
                        RpgEngine.ParseDateKey(t.DateKey) >= _today &&
                        RpgEngine.ParseDateKey(t.DateKey) <= _today.AddDays(7))
            .OrderBy(t => t.IsCompleted)
            .ThenBy(t => t.DateKey)
            .Take(5)
            .ToList();

        var todayHabits = _data.Habits
            .Where(h => !h.IsArchived && h.IsDueOn(_today))
            .Take(5)
            .ToList();

        if (activeTasks.Count == 0 && todayHabits.Count == 0)
        {
            GoogleSyncedTasksPanel.Children.Add(new TextBlock
            {
                Text = "Bugün veya bu hafta için aktif görev/alışkanlık yok.",
                FontSize = 11.2,
                Foreground = ResBrush("TextMutedBrush")
            });
        }
        else
        {
            foreach (var t in activeTasks)
            {
                bool synced = !string.IsNullOrWhiteSpace(t.GoogleTaskId);
                string status = t.IsCompleted ? "Tamamlandı" : (synced ? "Tasks'ta" : "Bekliyor");
                GoogleSyncedTasksPanel.Children.Add(CreateGoogleSyncListRow(
                    t.Title,
                    $"Görev · {t.DateKey} · +{RpgEngine.GetTaskPlannedPoints(t)} ELO",
                    status,
                    synced || t.IsCompleted));
            }

            foreach (var h in todayHabits)
            {
                bool synced = habitTaskIds != null && habitTaskIds.ContainsKey(h.Id);
                bool done = RpgEngine.IsHabitFullyCompletedOn(_data, h, _today);
                string status = done ? "Tamamlandı" : (synced ? "Tasks'ta" : "Bekliyor");
                GoogleSyncedTasksPanel.Children.Add(CreateGoogleSyncListRow(
                    h.Title,
                    $"Alışkanlık · Bugün · +{RpgEngine.ClampPoints(h.Points)} ELO",
                    status,
                    synced || done));
            }
        }

        // 3. Recent phone -> PC XP history
        GoogleSyncHistoryPanel.Children.Clear();
        var history = gs.RecentSyncHistory ?? [];
        if (history.Count == 0)
        {
            GoogleSyncHistoryPanel.Children.Add(new TextBlock
            {
                Text = "Henüz telefondan tamamlanıp RotaElo'e ELO olarak aktarılan bir kayıt yok. Telefonundaki Google Tasks uygulamasından bir göreve tik atıp 'Şimdi Senkronize Et' butonuna basabilirsin.",
                FontSize = 11.2,
                Foreground = ResBrush("TextMutedBrush"),
                TextWrapping = TextWrapping.Wrap
            });
        }
        else
        {
            foreach (var entry in history.Take(10))
            {
                string badge = entry.XpAwarded > 0 ? $"+{entry.XpAwarded} ELO" : entry.Direction;
                GoogleSyncHistoryPanel.Children.Add(CreateGoogleSyncListRow(
                    entry.Title,
                    $"{entry.Direction} · {entry.Timestamp:d MMM HH:mm} · {entry.Detail}",
                    badge,
                    isPositive: true));
            }
        }
    }

    private Border CreateGoogleSyncListRow(string title, string subtitle, string badgeText, bool isPositive)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        left.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = ResBrush("TextPrimaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        left.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 10.5,
            Foreground = ResBrush("TextMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var pill = new Border
        {
            Background = isPositive ? ResBrush("SuccessSoftBgBrush") : ResBrush("PanelBgBrush"),
            BorderBrush = isPositive ? ResBrush("SuccessSoftBorderBrush") : ResBrush("BorderBrushSoft"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(7, 2, 7, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = badgeText,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = isPositive ? ResBrush("SuccessTextBrush") : ResBrush("TextSecondaryBrush")
            }
        };
        Grid.SetColumn(pill, 1);
        grid.Children.Add(pill);

        return new Border
        {
            Background = ResBrush("PanelBgBrush"),
            BorderBrush = ResBrush("BorderBrushSoft"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 0, 0, 6),
            Child = grid
        };
    }
}
