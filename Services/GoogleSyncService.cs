using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RotaElo.Models;

namespace RotaElo.Services;

public record RemoteGoogleTask(string Id, string Title, string Status, DateTime? CompletedAtUtc);

public record GoogleSyncResult(
    int EventsSynced,
    int TasksSynced,
    int PhoneCompletedCount,
    int PhoneXpAwarded,
    string SummaryMessage);

/// <summary>
/// Zero-NuGet bidirectional Google Calendar API v3 + Google Tasks API v1 synchronization service.
/// - Idempotent push via GoogleEventId &amp; GoogleTaskId (prevents duplicate events/tasks).
/// - Pulls completed Google Tasks from phone -> marks completed in RotaElo &amp; awards XP once (double-XP protected).
/// </summary>
public class GoogleSyncService
{
    private const string CalendarBase = "https://www.googleapis.com/calendar/v3";
    private const string TasksBase = "https://tasks.googleapis.com/tasks/v1";

    private static readonly HttpClient SharedHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly GoogleAuthService _auth;
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _sendAsync;

    public GoogleSyncService(
        GoogleAuthService? authService = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? httpSendOverride = null)
    {
        _auth = authService ?? new GoogleAuthService(httpSendOverride);
        _sendAsync = httpSendOverride ?? ((req, ct) => SharedHttp.SendAsync(req, ct));
    }

    /// <summary>
    /// Ensures the dedicated "RotaElo" secondary calendar and "RotaElo" task list exist in the user's Google account.
    /// </summary>
    public async Task EnsureRotaEloContainersAsync(
        string accessToken,
        GoogleSyncSettings settings,
        CancellationToken ct = default)
    {
        string calName = string.IsNullOrWhiteSpace(settings.CalendarName) ? "RotaElo" : settings.CalendarName.Trim();
        string listName = string.IsNullOrWhiteSpace(settings.TaskListName) ? "RotaElo" : settings.TaskListName.Trim();

        // 1. Find or create "RotaElo" calendar
        if (string.IsNullOrWhiteSpace(settings.CalendarId) || !await CalendarExistsAsync(accessToken, settings.CalendarId, ct))
        {
            string? existingCalId = await FindCalendarByNameAsync(accessToken, calName, ct);
            settings.CalendarId = existingCalId ?? await CreateCalendarAsync(accessToken, calName, ct);
            settings.CalendarName = calName;
        }

        // 2. Find or create "RotaElo" Google Tasks list
        if (string.IsNullOrWhiteSpace(settings.TaskListId) || !await TaskListExistsAsync(accessToken, settings.TaskListId, ct))
        {
            string? existingListId = await FindTaskListByNameAsync(accessToken, listName, ct);
            settings.TaskListId = existingListId ?? await CreateTaskListAsync(accessToken, listName, ct);
            settings.TaskListName = listName;
        }
    }

    /// <summary>
    /// Runs a full bidirectional sync:
    /// 1) Push upcoming RotaElo events -> Google Calendar ("RotaElo") using GoogleEventId
    /// 2) Push active tasks &amp; today's habits -> Google Tasks ("RotaElo") using GoogleTaskId
    /// 3) Pull completed tasks from phone -> mark done in RotaElo &amp; grant XP safely once
    /// </summary>
    public async Task<GoogleSyncResult> SyncAllAsync(
        AppData data,
        SecretStoreService secretStore,
        DateOnly? todayOverride = null,
        CancellationToken ct = default)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        var gs = data.GoogleSettings;
        gs.AwardedPhoneTaskIds ??= [];
        gs.RecentSyncHistory ??= [];
        data.HabitGoogleTaskIdsByDate ??= [];

        string accessToken = await _auth.EnsureValidAccessTokenAsync(secretStore, ct);
        await EnsureRotaEloContainersAsync(accessToken, gs, ct);

        int eventsSynced = 0;
        int tasksSynced = 0;

        // 1. Pull completed tasks from Google Tasks FIRST so phone completions are credited before pushing status
        var remoteTasks = await FetchRemoteTasksAsync(accessToken, gs.TaskListId, ct);
        var (phoneCompleted, phoneXp) = ApplyRemoteCompletedTasks(data, remoteTasks, today);

        // 2. Push upcoming Calendar Events (Reminder + BonusEvent within [-1..+60] days)
        DateOnly eventMin = today.AddDays(-1);
        DateOnly eventMax = today.AddDays(60);
        var calendarEvents = data.Tasks
            .Where(t => (t.Kind == EntryKind.Reminder || RpgEngine.IsBonusTask(t)) &&
                        RpgEngine.ParseDateKey(t.DateKey) >= eventMin &&
                        RpgEngine.ParseDateKey(t.DateKey) <= eventMax)
            .ToList();

        foreach (var ev in calendarEvents)
        {
            ct.ThrowIfCancellationRequested();
            await UpsertCalendarEventAsync(accessToken, gs.CalendarId, ev, ct);
            eventsSynced++;
        }

        // 3. Push active To-Do tasks (within [-1..+14] days) to Google Tasks
        DateOnly taskMin = today.AddDays(-1);
        DateOnly taskMax = today.AddDays(14);
        var todoTasks = data.Tasks
            .Where(t => t.Kind == EntryKind.Task && !RpgEngine.IsBonusTask(t) &&
                        RpgEngine.ParseDateKey(t.DateKey) >= taskMin &&
                        RpgEngine.ParseDateKey(t.DateKey) <= taskMax)
            .ToList();

        foreach (var task in todoTasks)
        {
            ct.ThrowIfCancellationRequested();
            await UpsertGoogleTaskForScheduledTaskAsync(accessToken, gs.TaskListId, task, ct);
            tasksSynced++;
        }

        // 4. Push today's due habits to Google Tasks (idempotent per date via HabitGoogleTaskIdsByDate)
        string todayKey = RpgEngine.ToDateKey(today);
        if (!data.HabitGoogleTaskIdsByDate.TryGetValue(todayKey, out var habitTaskIdMap))
        {
            habitTaskIdMap = [];
            data.HabitGoogleTaskIdsByDate[todayKey] = habitTaskIdMap;
        }

        var dueHabits = data.Habits.Where(h => !h.IsArchived && h.IsDueOn(today)).ToList();
        foreach (var habit in dueHabits)
        {
            ct.ThrowIfCancellationRequested();
            habitTaskIdMap.TryGetValue(habit.Id, out string? existingTaskId);
            bool isDone = RpgEngine.IsHabitFullyCompletedOn(data, habit, today);
            string notes = habit.TargetCount > 1
                ? $"RotaElo Alışkanlık · Hedef: {habit.TargetCount}× ({RpgEngine.ClampPoints(habit.Points)} XP/adım)"
                : $"RotaElo Alışkanlık · +{RpgEngine.ClampPoints(habit.Points)} XP";

            string syncedId = await UpsertGoogleTaskRawAsync(
                accessToken,
                gs.TaskListId,
                existingTaskId,
                habit.Title,
                notes,
                todayKey,
                isDone,
                ct);

            habitTaskIdMap[habit.Id] = syncedId;
            tasksSynced++;
        }

        gs.IsConnected = true;
        gs.LastSyncAt = DateTime.Now;

        if (gs.RecentSyncHistory.Count > 25)
            gs.RecentSyncHistory = gs.RecentSyncHistory.Take(25).ToList();

        string summary = phoneCompleted > 0
            ? $"Senkronize edildi: {eventsSynced} etkinlik, {tasksSynced} görev · Telefondan {phoneCompleted} tamamlandı (+{phoneXp} XP)!"
            : $"Senkronize edildi: {eventsSynced} etkinlik, {tasksSynced} görev güncel.";

        return new GoogleSyncResult(eventsSynced, tasksSynced, phoneCompleted, phoneXp, summary);
    }

    /// <summary>
    /// Pure, testable phone -> PC completion processor:
    /// Marks local RotaElo tasks/habits completed when Google Tasks reports status == "completed",
    /// awarding XP strictly ONCE per GoogleTaskId (prevents double XP).
    /// </summary>
    public static (int CompletedCount, int XpAwarded) ApplyRemoteCompletedTasks(
        AppData data,
        IEnumerable<RemoteGoogleTask> remoteTasks,
        DateOnly today)
    {
        var gs = data.GoogleSettings;
        gs.AwardedPhoneTaskIds ??= [];
        gs.RecentSyncHistory ??= [];
        data.HabitGoogleTaskIdsByDate ??= [];

        int completedCount = 0;
        int totalXpAwarded = 0;
        string todayKey = RpgEngine.ToDateKey(today);

        foreach (var remote in remoteTasks)
        {
            if (string.IsNullOrWhiteSpace(remote.Id) ||
                !string.Equals(remote.Status, "completed", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Double-XP protection: if this remote task ID was already credited, never credit again
            if (gs.AwardedPhoneTaskIds.Contains(remote.Id))
                continue;

            // 1. Check matching ScheduledTask by GoogleTaskId
            var localTask = data.Tasks.FirstOrDefault(t =>
                string.Equals(t.GoogleTaskId, remote.Id, StringComparison.Ordinal));

            if (localTask != null)
            {
                if (!localTask.IsCompleted && RpgEngine.CanCompleteOnDate(localTask.DateKey, today))
                {
                    int beforeXp = RpgEngine.GetTaskEarnedPoints(localTask);
                    if (RpgEngine.TryToggleTaskCompletion(localTask, true, today))
                    {
                        int afterXp = RpgEngine.GetTaskEarnedPoints(localTask);
                        int gained = Math.Max(0, afterXp - beforeXp);
                        if (gained > 0)
                            EloService.ApplyEloDelta(data, gained, $"{localTask.Title} (Google Tasks)", today);
                        gs.AwardedPhoneTaskIds.Add(remote.Id);
                        completedCount++;
                        totalXpAwarded += gained;
                        gs.RecentSyncHistory.Insert(0, new GoogleSyncLogEntry
                        {
                            Timestamp = DateTime.Now,
                            Direction = "Telefon → PC",
                            Title = localTask.Title,
                            XpAwarded = gained,
                            Detail = $"Google Tasks üzerinden tamamlandı (+{gained} ELO)"
                        });
                    }
                }
                else if (localTask.IsCompleted)
                {
                    // Already completed on PC -> mark ID so it is never re-credited
                    gs.AwardedPhoneTaskIds.Add(remote.Id);
                }
                continue;
            }

            // 2. Check matching Habit by HabitGoogleTaskIdsByDate
            foreach (var (dateKey, map) in data.HabitGoogleTaskIdsByDate)
            {
                var match = map.FirstOrDefault(kv => string.Equals(kv.Value, remote.Id, StringComparison.Ordinal));
                if (string.IsNullOrWhiteSpace(match.Key)) continue;

                var habit = data.Habits.FirstOrDefault(h => h.Id == match.Key && !h.IsArchived);
                if (habit == null) break;

                DateOnly habitDate = RpgEngine.ParseDateKey(dateKey);
                if (!RpgEngine.CanCompleteOnDate(habitDate, today)) break;

                if (!RpgEngine.IsHabitFullyCompletedOn(data, habit, habitDate))
                {
                    int beforeXp = RpgEngine.GetHabitEarnedPointsOn(data, habit, habitDate);
                    RpgEngine.SetHabitCountOnDate(data, habit, habitDate, habit.TargetCount, today);
                    int afterXp = RpgEngine.GetHabitEarnedPointsOn(data, habit, habitDate);
                    int gained = Math.Max(0, afterXp - beforeXp);
                    if (gained > 0)
                        EloService.ApplyEloDelta(data, gained, $"{habit.Title} (Google Tasks)", habitDate);

                    gs.AwardedPhoneTaskIds.Add(remote.Id);
                    completedCount++;
                    totalXpAwarded += gained;
                    gs.RecentSyncHistory.Insert(0, new GoogleSyncLogEntry
                    {
                        Timestamp = DateTime.Now,
                        Direction = "Telefon → PC",
                        Title = habit.Title,
                        XpAwarded = gained,
                        Detail = $"Alışkanlık telefondan tamamlandı (+{gained} ELO)"
                    });
                }
                else
                {
                    gs.AwardedPhoneTaskIds.Add(remote.Id);
                }
                break;
            }
        }

        if (gs.RecentSyncHistory.Count > 25)
            gs.RecentSyncHistory = gs.RecentSyncHistory.Take(25).ToList();

        return (completedCount, totalXpAwarded);
    }

    // ==================== GOOGLE CALENDAR REST HELPERS ====================

    private async Task<bool> CalendarExistsAsync(string token, string calendarId, CancellationToken ct)
    {
        using var req = CreateAuthedRequest(HttpMethod.Get, $"{CalendarBase}/calendars/{Uri.EscapeDataString(calendarId)}", token);
        using var resp = await _sendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    private async Task<string?> FindCalendarByNameAsync(string token, string name, CancellationToken ct)
    {
        using var req = CreateAuthedRequest(HttpMethod.Get, $"{CalendarBase}/users/me/calendarList", token);
        using var resp = await _sendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var item in items.EnumerateArray())
        {
            string summary = item.TryGetProperty("summary", out var s) ? s.GetString() ?? "" : "";
            if (summary.Equals(name, StringComparison.OrdinalIgnoreCase) && item.TryGetProperty("id", out var idEl))
                return idEl.GetString();
        }
        return null;
    }

    private async Task<string> CreateCalendarAsync(string token, string name, CancellationToken ct)
    {
        var payload = new
        {
            summary = name,
            description = "RotaElo masaüstü uygulaması tarafından otomatik senkronize edilen takvim.",
            timeZone = TimeZoneInfo.Local.Id
        };
        using var req = CreateAuthedJsonRequest(HttpMethod.Post, $"{CalendarBase}/calendars", token, payload);
        using var resp = await _sendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"RotaElo takvimi oluşturulamadı ({(int)resp.StatusCode}): {ExtractApiError(body)}");

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    public async Task UpsertCalendarEventAsync(string token, string calendarId, ScheduledTask ev, CancellationToken ct)
    {
        object startObj;
        object endObj;
        DateOnly date = RpgEngine.ParseDateKey(ev.DateKey);
        string? startStr = RpgEngine.NormalizeTimeString(ev.StartTime);
        string? endStr = RpgEngine.NormalizeTimeString(ev.EndTime);

        if (startStr != null && TimeOnly.TryParse(startStr, out var startTime))
        {
            var startLocal = new DateTimeOffset(date.ToDateTime(startTime), TimeZoneInfo.Local.GetUtcOffset(date.ToDateTime(startTime)));
            DateTimeOffset endLocal;
            if (endStr != null && TimeOnly.TryParse(endStr, out var endTime) && endTime > startTime)
                endLocal = new DateTimeOffset(date.ToDateTime(endTime), TimeZoneInfo.Local.GetUtcOffset(date.ToDateTime(endTime)));
            else
                endLocal = startLocal.AddHours(1);

            startObj = new { dateTime = startLocal.ToString("yyyy-MM-ddTHH:mm:sszzz") };
            endObj = new { dateTime = endLocal.ToString("yyyy-MM-ddTHH:mm:sszzz") };
        }
        else
        {
            startObj = new { date = ev.DateKey };
            endObj = new { date = RpgEngine.ToDateKey(date.AddDays(1)) };
        }

        string prefix = string.IsNullOrWhiteSpace(ev.Category) ? "" : $"[{ev.Category}] ";
        var payload = new
        {
            summary = $"{prefix}{ev.Title}".Trim(),
            location = ev.Location ?? string.Empty,
            description = ev.Description ?? ev.Summary ?? "RotaElo etkinliği",
            start = startObj,
            end = endObj
        };

        if (!string.IsNullOrWhiteSpace(ev.GoogleEventId))
        {
            string patchUrl = $"{CalendarBase}/calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(ev.GoogleEventId)}";
            using var patchReq = CreateAuthedJsonRequest(HttpMethod.Patch, patchUrl, token, payload);
            using var patchResp = await _sendAsync(patchReq, ct);
            if (patchResp.IsSuccessStatusCode) return;
            if (patchResp.StatusCode != HttpStatusCode.NotFound && patchResp.StatusCode != HttpStatusCode.Gone)
            {
                string errBody = await patchResp.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException($"Google Takvim güncelleme hatası ({(int)patchResp.StatusCode}): {ExtractApiError(errBody)}");
            }
        }

        string postUrl = $"{CalendarBase}/calendars/{Uri.EscapeDataString(calendarId)}/events";
        using var postReq = CreateAuthedJsonRequest(HttpMethod.Post, postUrl, token, payload);
        using var postResp = await _sendAsync(postReq, ct);
        string body = await postResp.Content.ReadAsStringAsync(ct);
        if (!postResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Google Takvim etkinlik ekleme hatası ({(int)postResp.StatusCode}): {ExtractApiError(body)}");

        using var doc = JsonDocument.Parse(body);
        ev.GoogleEventId = doc.RootElement.GetProperty("id").GetString();
    }

    // ==================== GOOGLE TASKS REST HELPERS ====================

    private async Task<bool> TaskListExistsAsync(string token, string taskListId, CancellationToken ct)
    {
        using var req = CreateAuthedRequest(HttpMethod.Get, $"{TasksBase}/users/@me/lists/{Uri.EscapeDataString(taskListId)}", token);
        using var resp = await _sendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    private async Task<string?> FindTaskListByNameAsync(string token, string name, CancellationToken ct)
    {
        using var req = CreateAuthedRequest(HttpMethod.Get, $"{TasksBase}/users/@me/lists", token);
        using var resp = await _sendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var item in items.EnumerateArray())
        {
            string title = item.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            if (title.Equals(name, StringComparison.OrdinalIgnoreCase) && item.TryGetProperty("id", out var idEl))
                return idEl.GetString();
        }
        return null;
    }

    private async Task<string> CreateTaskListAsync(string token, string name, CancellationToken ct)
    {
        using var req = CreateAuthedJsonRequest(HttpMethod.Post, $"{TasksBase}/users/@me/lists", token, new { title = name });
        using var resp = await _sendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"RotaElo görev listesi oluşturulamadı ({(int)resp.StatusCode}): {ExtractApiError(body)}");

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    private async Task<List<RemoteGoogleTask>> FetchRemoteTasksAsync(string token, string taskListId, CancellationToken ct)
    {
        string url = $"{TasksBase}/lists/{Uri.EscapeDataString(taskListId)}/tasks?showCompleted=true&showHidden=true&maxResults=100";
        using var req = CreateAuthedRequest(HttpMethod.Get, url, token);
        using var resp = await _sendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return [];

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<RemoteGoogleTask>();
        foreach (var item in items.EnumerateArray())
        {
            string id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
            string title = item.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? "" : "";
            string status = item.TryGetProperty("status", out var sEl) ? sEl.GetString() ?? "needsAction" : "needsAction";
            DateTime? completedUtc = item.TryGetProperty("completed", out var cEl) &&
                                     DateTime.TryParse(cEl.GetString(), out var dt)
                ? dt.ToUniversalTime()
                : null;
            if (!string.IsNullOrWhiteSpace(id))
                list.Add(new RemoteGoogleTask(id, title, status, completedUtc));
        }
        return list;
    }

    public async Task UpsertGoogleTaskForScheduledTaskAsync(string token, string taskListId, ScheduledTask task, CancellationToken ct)
    {
        string prefix = string.IsNullOrWhiteSpace(task.Category) ? "" : $"[{task.Category}] ";
        string notes = task.Description ?? task.Summary ?? $"RotaElo Görev · +{RpgEngine.GetTaskPlannedPoints(task)} XP";
        task.GoogleTaskId = await UpsertGoogleTaskRawAsync(
            token,
            taskListId,
            task.GoogleTaskId,
            $"{prefix}{task.Title}".Trim(),
            notes,
            task.DateKey,
            task.IsCompleted,
            ct);
    }

    private async Task<string> UpsertGoogleTaskRawAsync(
        string token,
        string taskListId,
        string? existingTaskId,
        string title,
        string notes,
        string dateKey,
        bool isCompleted,
        CancellationToken ct)
    {
        var payload = new
        {
            title,
            notes,
            due = $"{dateKey}T00:00:00.000Z",
            status = isCompleted ? "completed" : "needsAction"
        };

        if (!string.IsNullOrWhiteSpace(existingTaskId))
        {
            string patchUrl = $"{TasksBase}/lists/{Uri.EscapeDataString(taskListId)}/tasks/{Uri.EscapeDataString(existingTaskId)}";
            using var patchReq = CreateAuthedJsonRequest(HttpMethod.Patch, patchUrl, token, payload);
            using var patchResp = await _sendAsync(patchReq, ct);
            if (patchResp.IsSuccessStatusCode) return existingTaskId;
            if (patchResp.StatusCode != HttpStatusCode.NotFound && patchResp.StatusCode != HttpStatusCode.Gone)
            {
                string errBody = await patchResp.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException($"Google Tasks güncelleme hatası ({(int)patchResp.StatusCode}): {ExtractApiError(errBody)}");
            }
        }

        string postUrl = $"{TasksBase}/lists/{Uri.EscapeDataString(taskListId)}/tasks";
        using var postReq = CreateAuthedJsonRequest(HttpMethod.Post, postUrl, token, payload);
        using var postResp = await _sendAsync(postReq, ct);
        string body = await postResp.Content.ReadAsStringAsync(ct);
        if (!postResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Google Tasks ekleme hatası ({(int)postResp.StatusCode}): {ExtractApiError(body)}");

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    private static HttpRequestMessage CreateAuthedRequest(HttpMethod method, string url, string token)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static HttpRequestMessage CreateAuthedJsonRequest(HttpMethod method, string url, string token, object payload)
    {
        var req = CreateAuthedRequest(method, url, token);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        return req;
    }

    private static string ExtractApiError(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var err) &&
                err.ValueKind == JsonValueKind.Object &&
                err.TryGetProperty("message", out var msg))
            {
                return msg.GetString() ?? json;
            }
        }
        catch { }
        return json.Length > 200 ? json[..200] : json;
    }
}
