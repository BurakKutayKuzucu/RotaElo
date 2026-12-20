using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RotaElo.Models;

namespace RotaElo.Services;

public sealed record SupabaseConfig(
    string Url,
    string AnonKey,
    string AccessToken = "")
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Url) &&
        !string.IsNullOrWhiteSpace(AnonKey) &&
        Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    public string NormalizedUrl => Url.Trim().TrimEnd('/');
    public string EffectiveBearer => string.IsNullOrWhiteSpace(AccessToken) ? AnonKey.Trim() : AccessToken.Trim();
}

public sealed record SupabaseAppStateRow(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("pomodoro_state")] string PomodoroState,
    [property: JsonPropertyName("pomodoro_end_at")] DateTimeOffset? PomodoroEndAt,
    [property: JsonPropertyName("pomodoro_remaining_sec")] int PomodoroRemainingSec,
    [property: JsonPropertyName("pomodoro_label")] string PomodoroLabel,
    [property: JsonPropertyName("faceit_elo")] int FaceitElo,
    [property: JsonPropertyName("faceit_level")] int FaceitLevel,
    [property: JsonPropertyName("idle_gif_id")] string IdleGifId,
    [property: JsonPropertyName("updated_at")] DateTimeOffset? UpdatedAt = null,
    [property: JsonPropertyName("mobile_snapshot")] JsonElement? MobileSnapshot = null,
    [property: JsonPropertyName("mobile_actions")] List<MobileActionItem>? MobileActions = null);

public sealed record SupabaseTaskRow(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("is_done")] bool IsDone,
    [property: JsonPropertyName("task_date")] string TaskDate,
    [property: JsonPropertyName("updated_at")] DateTimeOffset? UpdatedAt = null);

public sealed record SupabaseSyncStatus(
    bool IsConfigured,
    bool IsRealtimeConnected,
    string Message,
    DateTimeOffset? LastSyncUtc = null);

public sealed record SupabaseRealtimeParsedEvent(
    string Table,
    string EventType,
    SupabaseAppStateRow? AppState,
    SupabaseTaskRow? Task,
    string? DeletedTaskId);

/// <summary>
/// Zero-NuGet bidirectional Supabase REST + Realtime WebSocket (Phoenix Channels v1.0.0) sync service.
/// Keeps app_state (Pomodoro, FACEIT ELO/Level, idle_gif_id) and today's day-specific tasks
/// synchronized in real time between PC RotaElo and the iPhone PWA.
/// Never syncs local Apple Music media or daily recurring habits / weekly timetable routines.
/// </summary>
public sealed class SupabaseSyncService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan MinReconnectDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly object _lock = new();

    private SupabaseConfig _config = new(string.Empty, string.Empty);
    private bool _enabled;
    private CancellationTokenSource? _realtimeCts;
    private Task? _realtimeTask;
    private SupabaseSyncStatus _status = new(false, false, "Yapılandırılmadı");

    // Tracks recent self-pushed signatures briefly to prevent echo feedback loops
    private string _lastPushedAppStateSignature = string.Empty;
    private DateTimeOffset _lastAppStatePushUtc = DateTimeOffset.MinValue;
    private bool _supportsMobileColumns = true;

    public event Action<SupabaseAppStateRow>? RemoteAppStateReceived;
    public event Action<SupabaseTaskRow>? RemoteTaskUpserted;
    public event Action<string>? RemoteTaskDeleted;
    public event Action<SupabaseSyncStatus>? StatusChanged;

    public SupabaseSyncStatus CurrentStatus
    {
        get { lock (_lock) return _status; }
    }

    public SupabaseConfig CurrentConfig
    {
        get { lock (_lock) return _config; }
    }

    public bool IsEnabled
    {
        get { lock (_lock) return _enabled; }
    }

    public SupabaseSyncService(HttpMessageHandler? httpHandler = null)
    {
        if (httpHandler != null)
        {
            _http = new HttpClient(httpHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
            _ownsHttpClient = true;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            _ownsHttpClient = true;
        }
    }

    /// <summary>
    /// Resolves Supabase credentials without hardcoding any keys:
    /// Priority 1: Windows DPAPI secrets.dpapi
    /// Priority 2: .env file in %AppData%\RotaElo\.env or app directory
    /// Priority 3: Process environment variables (SUPABASE_URL, SUPABASE_ANON_KEY, SUPABASE_ACCESS_TOKEN)
    /// </summary>
    public static SupabaseConfig ResolveConfig(SecretBundle? secrets, string? customEnvDirectory = null)
    {
        string url = secrets?.SupabaseUrl?.Trim() ?? string.Empty;
        string anonKey = secrets?.SupabaseAnonKey?.Trim() ?? string.Empty;
        string accessToken = secrets?.SupabaseAccessToken?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(anonKey))
        {
            var envPaths = new List<string>();
            if (!string.IsNullOrWhiteSpace(customEnvDirectory))
                envPaths.Add(Path.Combine(customEnvDirectory, ".env"));

            envPaths.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "RotaElo",
                ".env"));
            envPaths.Add(Path.Combine(AppContext.BaseDirectory, ".env"));

            foreach (string path in envPaths)
            {
                if (!File.Exists(path)) continue;
                var map = ParseDotEnvFile(path);
                if (string.IsNullOrWhiteSpace(url) && map.TryGetValue("SUPABASE_URL", out var u))
                    url = u;
                if (string.IsNullOrWhiteSpace(anonKey) && map.TryGetValue("SUPABASE_ANON_KEY", out var k))
                    anonKey = k;
                if (string.IsNullOrWhiteSpace(accessToken) && map.TryGetValue("SUPABASE_ACCESS_TOKEN", out var t))
                    accessToken = t;
            }
        }

        if (string.IsNullOrWhiteSpace(url))
            url = Environment.GetEnvironmentVariable("SUPABASE_URL")?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(anonKey))
            anonKey = Environment.GetEnvironmentVariable("SUPABASE_ANON_KEY")?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(accessToken))
            accessToken = Environment.GetEnvironmentVariable("SUPABASE_ACCESS_TOKEN")?.Trim() ?? string.Empty;

        return new SupabaseConfig(url, anonKey, accessToken);
    }

    public static Dictionary<string, string> ParseDotEnvFile(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string rawLine in File.ReadLines(path))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                    continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line[..eq].Trim();
                string val = line[(eq + 1)..].Trim();
                if (val.Length >= 2 &&
                    ((val.StartsWith('"') && val.EndsWith('"')) || (val.StartsWith('\'') && val.EndsWith('\''))))
                {
                    val = val[1..^1];
                }
                if (!string.IsNullOrWhiteSpace(key))
                    result[key] = val;
            }
        }
        catch { }
        return result;
    }

    /// <summary>
    /// Builds the canonical singleton app_state row from live RotaElo data + Pomodoro state.
    /// </summary>
    public static SupabaseAppStateRow BuildAppStateRow(
        AppData data,
        PomodoroService pomodoro,
        DateOnly? todayOverride = null,
        DateTimeOffset? utcNowOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        DateTimeOffset now = utcNowOverride ?? DateTimeOffset.UtcNow;
        var elo = EloService.GetCurrentLevelInfo(data, today);

        string pomoState = DigitalIdBridgeService.ResolvePomodoroSyncState(pomodoro);
        int remSec = pomoState == "idle"
            ? Math.Max(60, pomodoro.FocusMinutes * 60)
            : Math.Max(0, pomodoro.RemainingSeconds);
        DateTimeOffset? endAt = pomoState == "running" && pomodoro.RemainingSeconds > 0
            ? now.AddSeconds(pomodoro.RemainingSeconds)
            : null;

        string label = !string.IsNullOrWhiteSpace(pomodoro.SessionLabel)
            ? pomodoro.SessionLabel.Trim()
            : $"{pomodoro.FocusMinutes}/{pomodoro.BreakMinutes}";

        var snapshot = MobileSyncEngine.BuildSnapshot(data, today);
        var snapshotElement = MobileSyncEngine.SerializeSnapshotToElement(snapshot, JsonOpts);

        return new SupabaseAppStateRow(
            Id: 1,
            PomodoroState: pomoState,
            PomodoroEndAt: endAt,
            PomodoroRemainingSec: remSec,
            PomodoroLabel: label,
            FaceitElo: elo.Elo,
            FaceitLevel: elo.Level,
            IdleGifId: DigitalIdBridgeService.NormalizeIdleGifId(data.Settings.DigitalIdIdleGifId),
            UpdatedAt: now,
            MobileSnapshot: snapshotElement,
            MobileActions: []);
    }

    /// <summary>
    /// Extracts ONLY today's day-specific special tasks for Supabase sync.
    /// Strictly excludes daily recurring habits, weekly timetable courses, addictions, and roadmap items.
    /// </summary>
    public static List<SupabaseTaskRow> BuildTodaySpecialTasks(AppData data, DateOnly? todayOverride = null)
    {
        if (data.Tasks == null || data.Tasks.Count == 0)
            return [];

        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        string todayKey = RpgEngine.ToDateKey(today);

        return data.Tasks
            .Where(t =>
                t != null &&
                string.Equals(t.DateKey, todayKey, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(t.Title))
            .Select(t => new SupabaseTaskRow(
                Id: string.IsNullOrWhiteSpace(t.Id) ? Guid.NewGuid().ToString("N") : t.Id,
                Title: t.Title.Trim(),
                IsDone: t.Kind != EntryKind.Reminder && t.IsCompleted,
                TaskDate: todayKey,
                UpdatedAt: t.CompletedAt.HasValue
                    ? new DateTimeOffset(DateTime.SpecifyKind(t.CompletedAt.Value, DateTimeKind.Local)).ToUniversalTime()
                    : new DateTimeOffset(DateTime.SpecifyKind(t.CreatedAt, DateTimeKind.Local)).ToUniversalTime()))
            .ToList();
    }

    /// <summary>
    /// Merges remote today tasks received from Supabase/iPhone PWA into local AppData cleanly
    /// (updates completion + FACEIT ELO delta on toggle, inserts iPhone-created special tasks).
    /// Returns true if local AppData was modified.
    /// </summary>
    public static bool MergeRemoteTaskIntoAppData(AppData data, SupabaseTaskRow remote, DateOnly today)
    {
        if (remote == null || string.IsNullOrWhiteSpace(remote.Id) || string.IsNullOrWhiteSpace(remote.Title))
            return false;

        string todayKey = RpgEngine.ToDateKey(today);
        if (!string.Equals(remote.TaskDate, todayKey, StringComparison.Ordinal))
            return false;

        data.Tasks ??= [];
        var existing = data.Tasks.FirstOrDefault(t => string.Equals(t.Id, remote.Id, StringComparison.Ordinal));
        if (existing != null)
        {
            bool changed = false;
            string cleanTitle = remote.Title.Trim();
            if (!string.Equals(existing.Title, cleanTitle, StringComparison.Ordinal))
            {
                existing.Title = cleanTitle;
                changed = true;
            }

            if (existing.Kind != EntryKind.Reminder && existing.IsCompleted != remote.IsDone)
            {
                int prevEarned = RpgEngine.GetTaskEarnedPoints(existing);
                if (RpgEngine.TryToggleTaskCompletion(existing, remote.IsDone, today))
                {
                    int nextEarned = RpgEngine.GetTaskEarnedPoints(existing);
                    int delta = nextEarned - prevEarned;
                    if (delta != 0)
                        EloService.ApplyEloDelta(data, delta, existing.Title, today);
                    changed = true;
                }
            }

            return changed;
        }

        // New day-specific task added from iPhone PWA
        var created = new ScheduledTask
        {
            Id = remote.Id.Trim(),
            DateKey = todayKey,
            Title = remote.Title.Trim(),
            Category = "Genel",
            ColorHex = "#3B82F6",
            Priority = TaskPriority.Medium,
            Points = 50,
            Kind = EntryKind.Task,
            Source = "SupabasePWA",
            CreatedAt = DateTime.Now
        };

        if (remote.IsDone && RpgEngine.TryToggleTaskCompletion(created, true, today))
        {
            int earned = RpgEngine.GetTaskEarnedPoints(created);
            if (earned > 0)
                EloService.ApplyEloDelta(data, earned, created.Title, today);
        }

        data.Tasks.Add(created);
        return true;
    }

    /// <summary>
    /// Removes a task deleted on iPhone PWA from local AppData (reversing its ELO if it was completed today).
    /// </summary>
    public static bool RemoveRemoteTaskFromAppData(AppData data, string taskId, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(taskId) || data.Tasks == null)
            return false;

        var existing = data.Tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
        if (existing == null)
            return false;

        int earned = RpgEngine.GetTaskEarnedPoints(existing);
        if (earned > 0)
            EloService.ApplyEloDelta(data, -earned, $"{existing.Title} (Silindi)", today);

        data.Tasks.Remove(existing);
        return true;
    }

    public static string BuildRealtimeWebSocketUri(SupabaseConfig config)
    {
        var uri = new Uri(config.NormalizedUrl);
        string scheme = uri.Scheme == Uri.UriSchemeHttp ? "ws" : "wss";
        string portPart = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
        return $"{scheme}://{uri.Host}{portPart}/realtime/v1/websocket?apikey={Uri.EscapeDataString(config.AnonKey.Trim())}&vsn=1.0.0";
    }

    /// <summary>
    /// Parses a Supabase Realtime Phoenix postgres_changes frame cleanly.
    /// </summary>
    public static SupabaseRealtimeParsedEvent? ParseRealtimeFrame(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("event", out var evEl) ||
                !string.Equals(evEl.GetString(), "postgres_changes", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (!root.TryGetProperty("payload", out var payloadEl) || payloadEl.ValueKind != JsonValueKind.Object)
                return null;

            JsonElement dataEl = payloadEl.TryGetProperty("data", out var nestedData) && nestedData.ValueKind == JsonValueKind.Object
                ? nestedData
                : payloadEl;

            string table = dataEl.TryGetProperty("table", out var tblEl) ? tblEl.GetString() ?? string.Empty : string.Empty;
            string eventType = dataEl.TryGetProperty("type", out var typeEl)
                ? typeEl.GetString() ?? string.Empty
                : (dataEl.TryGetProperty("eventType", out var etEl) ? etEl.GetString() ?? string.Empty : string.Empty);

            if (string.Equals(table, "app_state", StringComparison.OrdinalIgnoreCase))
            {
                if (dataEl.TryGetProperty("record", out var recEl) && recEl.ValueKind == JsonValueKind.Object)
                {
                    var state = JsonSerializer.Deserialize<SupabaseAppStateRow>(recEl.GetRawText(), JsonOpts);
                    if (state != null)
                        return new SupabaseRealtimeParsedEvent("app_state", eventType, state, null, null);
                }
                return null;
            }

            if (string.Equals(table, "tasks", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(eventType, "DELETE", StringComparison.OrdinalIgnoreCase))
                {
                    if (dataEl.TryGetProperty("old_record", out var oldEl) &&
                        oldEl.ValueKind == JsonValueKind.Object &&
                        oldEl.TryGetProperty("id", out var idEl))
                    {
                        string? deletedId = idEl.GetString();
                        if (!string.IsNullOrWhiteSpace(deletedId))
                            return new SupabaseRealtimeParsedEvent("tasks", "DELETE", null, null, deletedId);
                    }
                    return null;
                }

                if (dataEl.TryGetProperty("record", out var recEl) && recEl.ValueKind == JsonValueKind.Object)
                {
                    var task = JsonSerializer.Deserialize<SupabaseTaskRow>(recEl.GetRawText(), JsonOpts);
                    if (task != null && !string.IsNullOrWhiteSpace(task.Id))
                        return new SupabaseRealtimeParsedEvent("tasks", eventType, null, task, null);
                }
            }
        }
        catch { }

        return null;
    }

    public void Configure(SupabaseConfig config, bool enabled)
    {
        bool restartRealtime;
        lock (_lock)
        {
            restartRealtime = _enabled != enabled ||
                              !string.Equals(_config.Url, config.Url, StringComparison.Ordinal) ||
                              !string.Equals(_config.AnonKey, config.AnonKey, StringComparison.Ordinal) ||
                              !string.Equals(_config.AccessToken, config.AccessToken, StringComparison.Ordinal);
            _config = config;
            _enabled = enabled;
        }

        if (!config.IsConfigured)
        {
            StopRealtime();
            UpdateStatus(false, false, "Supabase yapılandırılmadı");
            return;
        }

        if (!enabled)
        {
            StopRealtime();
            UpdateStatus(true, false, "Senkron kapalı");
            return;
        }

        if (restartRealtime || _realtimeTask == null)
        {
            StopRealtime();
            StartRealtime();
        }
    }

    public async Task<(bool Ok, SupabaseAppStateRow? AppState, List<SupabaseTaskRow> TodayTasks, string? Error)> PullInitialAsync(
        DateOnly today,
        CancellationToken ct = default)
    {
        SupabaseConfig cfg;
        lock (_lock) cfg = _config;
        if (!cfg.IsConfigured)
            return (false, null, [], "Supabase URL veya Anon Key eksik.");

        try
        {
            string todayKey = RpgEngine.ToDateKey(today);

            using var stateReq = CreateRestRequest(HttpMethod.Get, $"{cfg.NormalizedUrl}/rest/v1/app_state?id=eq.1&select=*", cfg);
            using var stateResp = await _http.SendAsync(stateReq, ct);
            string stateBody = await stateResp.Content.ReadAsStringAsync(ct);
            if (!stateResp.IsSuccessStatusCode)
                return (false, null, [], $"app_state okunamadı ({(int)stateResp.StatusCode}): {TrimError(stateBody)}");

            var states = JsonSerializer.Deserialize<List<SupabaseAppStateRow>>(stateBody, JsonOpts) ?? [];
            SupabaseAppStateRow? appState = states.FirstOrDefault();

            using var tasksReq = CreateRestRequest(
                HttpMethod.Get,
                $"{cfg.NormalizedUrl}/rest/v1/tasks?task_date=eq.{Uri.EscapeDataString(todayKey)}&select=id,title,is_done,task_date,updated_at&order=updated_at.asc",
                cfg);
            using var tasksResp = await _http.SendAsync(tasksReq, ct);
            string tasksBody = await tasksResp.Content.ReadAsStringAsync(ct);
            if (!tasksResp.IsSuccessStatusCode)
                return (false, appState, [], $"tasks okunamadı ({(int)tasksResp.StatusCode}): {TrimError(tasksBody)}");

            var tasks = JsonSerializer.Deserialize<List<SupabaseTaskRow>>(tasksBody, JsonOpts) ?? [];
            UpdateStatus(true, CurrentStatus.IsRealtimeConnected, CurrentStatus.IsRealtimeConnected ? "Canlı bağlı" : "Senkronize edildi", DateTimeOffset.UtcNow);
            return (true, appState, tasks, null);
        }
        catch (Exception ex)
        {
            return (false, null, [], $"Supabase bağlantı hatası: {ex.Message}");
        }
    }

    public async Task<(bool Ok, string? Error)> PushAppStateAsync(SupabaseAppStateRow state, CancellationToken ct = default)
    {
        SupabaseConfig cfg;
        bool enabled;
        lock (_lock)
        {
            cfg = _config;
            enabled = _enabled;
        }
        if (!enabled || !cfg.IsConfigured)
            return (false, "Supabase senkron kapalı veya yapılandırılmadı.");

        try
        {
            bool includeMobileCols;
            lock (_lock)
            {
                _lastPushedAppStateSignature = BuildAppStateSignature(state);
                _lastAppStatePushUtc = DateTimeOffset.UtcNow;
                includeMobileCols = _supportsMobileColumns;
            }

            SupabaseAppStateRow toSend = includeMobileCols
                ? state
                : state with { MobileSnapshot = null, MobileActions = null };

            using var req = CreateRestRequest(HttpMethod.Post, $"{cfg.NormalizedUrl}/rest/v1/app_state?on_conflict=id", cfg);
            req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
            req.Content = new StringContent(JsonSerializer.Serialize(toSend, JsonOpts), Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                string err = await resp.Content.ReadAsStringAsync(ct);
                // Graceful fallback if DB hasn't run ALTER TABLE for mobile_snapshot/mobile_actions yet
                if (includeMobileCols &&
                    (int)resp.StatusCode == 400 &&
                    (err.Contains("mobile_snapshot", StringComparison.OrdinalIgnoreCase) ||
                     err.Contains("mobile_actions", StringComparison.OrdinalIgnoreCase)))
                {
                    lock (_lock) _supportsMobileColumns = false;
                    var stripped = state with { MobileSnapshot = null, MobileActions = null };
                    using var retryReq = CreateRestRequest(HttpMethod.Post, $"{cfg.NormalizedUrl}/rest/v1/app_state?on_conflict=id", cfg);
                    retryReq.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
                    retryReq.Content = new StringContent(JsonSerializer.Serialize(stripped, JsonOpts), Encoding.UTF8, "application/json");
                    using var retryResp = await _http.SendAsync(retryReq, ct);
                    if (retryResp.IsSuccessStatusCode)
                    {
                        UpdateStatus(true, CurrentStatus.IsRealtimeConnected, CurrentStatus.IsRealtimeConnected ? "Canlı bağlı" : "Senkronize edildi", DateTimeOffset.UtcNow);
                        return (true, null);
                    }
                    err = await retryResp.Content.ReadAsStringAsync(ct);
                }
                return (false, $"app_state yazılamadı ({(int)resp.StatusCode}): {TrimError(err)}");
            }

            UpdateStatus(true, CurrentStatus.IsRealtimeConnected, CurrentStatus.IsRealtimeConnected ? "Canlı bağlı" : "Senkronize edildi", DateTimeOffset.UtcNow);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool Ok, string? Error)> UpsertTasksAsync(IReadOnlyList<SupabaseTaskRow> tasks, CancellationToken ct = default)
    {
        SupabaseConfig cfg;
        bool enabled;
        lock (_lock)
        {
            cfg = _config;
            enabled = _enabled;
        }
        if (!enabled || !cfg.IsConfigured)
            return (false, "Supabase senkron kapalı veya yapılandırılmadı.");
        if (tasks == null || tasks.Count == 0)
            return (true, null);

        try
        {
            using var req = CreateRestRequest(HttpMethod.Post, $"{cfg.NormalizedUrl}/rest/v1/tasks?on_conflict=id", cfg);
            req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
            req.Content = new StringContent(JsonSerializer.Serialize(tasks, JsonOpts), Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                string err = await resp.Content.ReadAsStringAsync(ct);
                return (false, $"tasks yazılamadı ({(int)resp.StatusCode}): {TrimError(err)}");
            }

            UpdateStatus(true, CurrentStatus.IsRealtimeConnected, CurrentStatus.IsRealtimeConnected ? "Canlı bağlı" : "Senkronize edildi", DateTimeOffset.UtcNow);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool Ok, string? Error)> DeleteTaskAsync(string taskId, CancellationToken ct = default)
    {
        SupabaseConfig cfg;
        bool enabled;
        lock (_lock)
        {
            cfg = _config;
            enabled = _enabled;
        }
        if (!enabled || !cfg.IsConfigured || string.IsNullOrWhiteSpace(taskId))
            return (false, null);

        try
        {
            using var req = CreateRestRequest(
                HttpMethod.Delete,
                $"{cfg.NormalizedUrl}/rest/v1/tasks?id=eq.{Uri.EscapeDataString(taskId.Trim())}",
                cfg);
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode
                ? (true, null)
                : (false, $"Silinemedi ({(int)resp.StatusCode})");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private void StartRealtime()
    {
        _realtimeCts = new CancellationTokenSource();
        var ct = _realtimeCts.Token;
        _realtimeTask = Task.Run(() => RealtimeLoopAsync(ct), ct);
    }

    private void StopRealtime()
    {
        try
        {
            _realtimeCts?.Cancel();
            _realtimeTask?.Wait(TimeSpan.FromMilliseconds(350));
        }
        catch { }

        try { _realtimeCts?.Dispose(); } catch { }
        _realtimeCts = null;
        _realtimeTask = null;
    }

    private async Task RealtimeLoopAsync(CancellationToken ct)
    {
        TimeSpan backoff = MinReconnectDelay;
        int msgRef = 1;

        while (!ct.IsCancellationRequested)
        {
            SupabaseConfig cfg;
            bool enabled;
            lock (_lock)
            {
                cfg = _config;
                enabled = _enabled;
            }

            if (!enabled || !cfg.IsConfigured)
                return;

            using var ws = new ClientWebSocket();
            try
            {
                UpdateStatus(true, false, "Realtime bağlanıyor...");
                var wsUri = new Uri(BuildRealtimeWebSocketUri(cfg));
                await ws.ConnectAsync(wsUri, ct);

                string joinJson = JsonSerializer.Serialize(new
                {
                    topic = "realtime:public",
                    @event = "phx_join",
                    payload = new
                    {
                        config = new
                        {
                            broadcast = new { self = false },
                            presence = new { key = "rotaelo-pc" },
                            postgres_changes = new object[]
                            {
                                new { @event = "*", schema = "public", table = "app_state", filter = "id=eq.1" },
                                new { @event = "*", schema = "public", table = "tasks" }
                            }
                        },
                        access_token = IsJwtToken(cfg.EffectiveBearer) ? cfg.EffectiveBearer : null
                    },
                    @ref = (msgRef++).ToString()
                }, JsonOpts);

                await SendTextAsync(ws, joinJson, ct);
                backoff = MinReconnectDelay;
                UpdateStatus(true, true, "Canlı bağlı", DateTimeOffset.UtcNow);

                using var hbCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var hbTask = Task.Run(async () =>
                {
                    while (!hbCts.Token.IsCancellationRequested && ws.State == WebSocketState.Open)
                    {
                        await Task.Delay(HeartbeatInterval, hbCts.Token);
                        string hb = JsonSerializer.Serialize(new
                        {
                            topic = "phoenix",
                            @event = "heartbeat",
                            payload = new { },
                            @ref = Interlocked.Increment(ref msgRef).ToString()
                        });
                        await SendTextAsync(ws, hb, hbCts.Token);
                    }
                }, hbCts.Token);

                var buffer = new byte[16 * 1024];
                var sb = new StringBuilder();

                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    sb.Clear();
                    WebSocketReceiveResult recv;
                    do
                    {
                        recv = await ws.ReceiveAsync(buffer, ct);
                        if (recv.MessageType == WebSocketMessageType.Close)
                            break;
                        sb.Append(Encoding.UTF8.GetString(buffer, 0, recv.Count));
                    }
                    while (!recv.EndOfMessage);

                    if (recv.MessageType == WebSocketMessageType.Close)
                        break;

                    DispatchRealtimeFrame(sb.ToString());
                }

                hbCts.Cancel();
                try { await hbTask; } catch { }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                UpdateStatus(true, false, $"Yeniden bağlanılıyor ({TrimError(ex.Message)})");
            }

            if (ct.IsCancellationRequested)
                break;

            try { await Task.Delay(backoff, ct); } catch { break; }
            backoff = TimeSpan.FromSeconds(Math.Min(MaxReconnectDelay.TotalSeconds, backoff.TotalSeconds * 2));
        }

        UpdateStatus(_config.IsConfigured, false, _enabled ? "Bağlantı kapalı" : "Senkron kapalı");
    }

    private void DispatchRealtimeFrame(string rawJson)
    {
        var parsed = ParseRealtimeFrame(rawJson);
        if (parsed == null) return;

        if (parsed.Table == "app_state" && parsed.AppState != null)
        {
            bool hasPendingMobileActions = parsed.AppState.MobileActions is { Count: > 0 };
            string sig = BuildAppStateSignature(parsed.AppState);
            bool isSelfEcho;
            lock (_lock)
            {
                isSelfEcho = !hasPendingMobileActions &&
                             string.Equals(sig, _lastPushedAppStateSignature, StringComparison.Ordinal) &&
                             (DateTimeOffset.UtcNow - _lastAppStatePushUtc) < TimeSpan.FromSeconds(4);
            }

            if (!isSelfEcho)
            {
                try { RemoteAppStateReceived?.Invoke(parsed.AppState); } catch { }
            }
            return;
        }

        if (parsed.Table == "tasks")
        {
            if (parsed.EventType == "DELETE" && !string.IsNullOrWhiteSpace(parsed.DeletedTaskId))
            {
                try { RemoteTaskDeleted?.Invoke(parsed.DeletedTaskId); } catch { }
            }
            else if (parsed.Task != null)
            {
                try { RemoteTaskUpserted?.Invoke(parsed.Task); } catch { }
            }
        }
    }

    private static string BuildAppStateSignature(SupabaseAppStateRow s) =>
        $"{s.PomodoroState}|{s.PomodoroEndAt?.ToUnixTimeSeconds() ?? 0}|{s.PomodoroRemainingSec}|{s.PomodoroLabel}|{s.FaceitElo}|{s.FaceitLevel}|{s.IdleGifId}";

    private static async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    private static bool IsJwtToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        int dots = 0;
        foreach (char c in value)
            if (c == '.') dots++;
        return dots == 2;
    }

    private static HttpRequestMessage CreateRestRequest(HttpMethod method, string url, SupabaseConfig cfg)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("apikey", cfg.AnonKey.Trim());
        // New Supabase sb_publishable_* keys are opaque (not JWTs); sending them as Bearer triggers 401 Invalid JWT.
        if (IsJwtToken(cfg.EffectiveBearer))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.EffectiveBearer);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return req;
    }

    private void UpdateStatus(bool configured, bool connected, string message, DateTimeOffset? lastSync = null)
    {
        SupabaseSyncStatus next;
        bool changed;
        lock (_lock)
        {
            next = new SupabaseSyncStatus(configured, connected, message, lastSync ?? _status.LastSyncUtc);
            changed = !Equals(_status, next);
            _status = next;
        }
        if (changed)
        {
            try { StatusChanged?.Invoke(next); } catch { }
        }
    }

    private static string TrimError(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string clean = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return clean.Length <= 110 ? clean : clean[..110] + "…";
    }

    public void Dispose()
    {
        StopRealtime();
        if (_ownsHttpClient)
        {
            try { _http.Dispose(); } catch { }
        }
    }
}
