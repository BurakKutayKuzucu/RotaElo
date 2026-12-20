using System.Text.Json;
using System.Text.Json.Serialization;
using RotaElo.Models;

namespace RotaElo.Services;

public sealed record MobileTaskDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("dateKey")] string DateKey,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("colorHex")] string ColorHex,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("startTime")] string? StartTime,
    [property: JsonPropertyName("endTime")] string? EndTime,
    [property: JsonPropertyName("location")] string? Location,
    [property: JsonPropertyName("points")] int Points,
    [property: JsonPropertyName("targetCount")] int TargetCount,
    [property: JsonPropertyName("completedCount")] int CompletedCount,
    [property: JsonPropertyName("isDone")] bool IsDone);

public sealed record MobileHabitDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("points")] int Points,
    [property: JsonPropertyName("targetCount")] int TargetCount,
    [property: JsonPropertyName("completedCount")] int CompletedCount,
    [property: JsonPropertyName("streak")] int Streak,
    [property: JsonPropertyName("isDueToday")] bool IsDueToday,
    [property: JsonPropertyName("isBonus")] bool IsBonus,
    [property: JsonPropertyName("recurrence")] string Recurrence);

public sealed record MobileCourseSessionDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("courseCode")] string CourseCode,
    [property: JsonPropertyName("room")] string Room,
    [property: JsonPropertyName("dayOfWeek")] int DayOfWeek,
    [property: JsonPropertyName("startTime")] string StartTime,
    [property: JsonPropertyName("endTime")] string EndTime,
    [property: JsonPropertyName("colorHex")] string ColorHex,
    [property: JsonPropertyName("xpReward")] int XpReward,
    [property: JsonPropertyName("isBiWeekly")] bool IsBiWeekly,
    [property: JsonPropertyName("anchorDate")] string? AnchorDate);

public sealed record MobileAttendanceDto(
    [property: JsonPropertyName("dateKey")] string DateKey,
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("status")] string Status);

public sealed record MobileTimetableDto(
    [property: JsonPropertyName("sessions")] List<MobileCourseSessionDto> Sessions,
    [property: JsonPropertyName("attendance")] List<MobileAttendanceDto> Attendance);

public sealed record MobileAddictionItemDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("trackerType")] string TrackerType,
    [property: JsonPropertyName("unitName")] string UnitName,
    [property: JsonPropertyName("unitsPerPack")] int UnitsPerPack,
    [property: JsonPropertyName("unitPriceTl")] decimal UnitPriceTl,
    [property: JsonPropertyName("dailyLimit")] int DailyLimit,
    [property: JsonPropertyName("cleanEloReward")] int CleanEloReward,
    [property: JsonPropertyName("penaltyElo")] int PenaltyElo,
    [property: JsonPropertyName("colorHex")] string ColorHex,
    [property: JsonPropertyName("currentStreak")] int CurrentStreak,
    [property: JsonPropertyName("bestStreak")] int BestStreak);

public sealed record MobileAddictionLogDto(
    [property: JsonPropertyName("dateKey")] string DateKey,
    [property: JsonPropertyName("itemId")] string ItemId,
    [property: JsonPropertyName("value")] int Value,
    [property: JsonPropertyName("status")] string Status);

public sealed record MobileAddictionWeeklyDto(
    [property: JsonPropertyName("smokingUnits")] int SmokingUnits,
    [property: JsonPropertyName("smokingPacks")] double SmokingPacks,
    [property: JsonPropertyName("smokingCostTl")] decimal SmokingCostTl,
    [property: JsonPropertyName("alcoholUnits")] int AlcoholUnits,
    [property: JsonPropertyName("alcoholCostTl")] decimal AlcoholCostTl,
    [property: JsonPropertyName("totalCostTl")] decimal TotalCostTl,
    [property: JsonPropertyName("avgScreenMinutes")] int AvgScreenMinutes,
    [property: JsonPropertyName("selfControlCount")] int SelfControlCount,
    [property: JsonPropertyName("selfControlStreak")] int SelfControlStreak,
    [property: JsonPropertyName("selfControlBestStreak")] int SelfControlBestStreak);

public sealed record MobileAddictionsDto(
    [property: JsonPropertyName("items")] List<MobileAddictionItemDto> Items,
    [property: JsonPropertyName("logs")] List<MobileAddictionLogDto> Logs,
    [property: JsonPropertyName("weekly")] MobileAddictionWeeklyDto Weekly);

public sealed record MobileFormEntryDto(
    [property: JsonPropertyName("dateKey")] string DateKey,
    [property: JsonPropertyName("result")] string Result);

public sealed record MobileEloHistoryDto(
    [property: JsonPropertyName("date")] string Date,
    [property: JsonPropertyName("delta")] int Delta,
    [property: JsonPropertyName("newElo")] int NewElo,
    [property: JsonPropertyName("reason")] string Reason);

public sealed record MobileFaceitDto(
    [property: JsonPropertyName("elo")] int Elo,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("peakElo")] int PeakElo,
    [property: JsonPropertyName("winStreak")] int WinStreak,
    [property: JsonPropertyName("recentForm")] List<MobileFormEntryDto> RecentForm,
    [property: JsonPropertyName("recentHistory")] List<MobileEloHistoryDto> RecentHistory);

public sealed record MobilePomodoroDayDto(
    [property: JsonPropertyName("shortDay")] string ShortDay,
    [property: JsonPropertyName("dateKey")] string DateKey,
    [property: JsonPropertyName("minutes")] int Minutes,
    [property: JsonPropertyName("sessions")] int Sessions,
    [property: JsonPropertyName("elo")] int Elo);

public sealed record MobileWeeklyPomodoroDto(
    [property: JsonPropertyName("completedSessions")] int CompletedSessions,
    [property: JsonPropertyName("goalSessions")] int GoalSessions,
    [property: JsonPropertyName("totalMinutes")] int TotalMinutes,
    [property: JsonPropertyName("totalElo")] int TotalElo,
    [property: JsonPropertyName("bonusAwarded")] bool BonusAwarded,
    [property: JsonPropertyName("days")] List<MobilePomodoroDayDto> Days);

public sealed record MobileSnapshot(
    [property: JsonPropertyName("todayKey")] string TodayKey,
    [property: JsonPropertyName("tasks")] List<MobileTaskDto> Tasks,
    [property: JsonPropertyName("habits")] List<MobileHabitDto> Habits,
    [property: JsonPropertyName("timetable")] MobileTimetableDto Timetable,
    [property: JsonPropertyName("addictions")] MobileAddictionsDto Addictions,
    [property: JsonPropertyName("faceit")] MobileFaceitDto Faceit,
    [property: JsonPropertyName("weeklyPomodoro")] MobileWeeklyPomodoroDto WeeklyPomodoro);

public sealed record MobileActionItem(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("dateKey")] string? DateKey = null,
    [property: JsonPropertyName("itemId")] string? ItemId = null,
    [property: JsonPropertyName("delta")] int Delta = 0,
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("title")] string? Title = null,
    [property: JsonPropertyName("category")] string? Category = null,
    [property: JsonPropertyName("kind")] string? Kind = null,
    [property: JsonPropertyName("points")] int? Points = null,
    [property: JsonPropertyName("targetCount")] int? TargetCount = null,
    [property: JsonPropertyName("startTime")] string? StartTime = null,
    [property: JsonPropertyName("location")] string? Location = null);

/// <summary>
/// Builds rich mobile snapshots (Calendar, Habits, Timetable, Addictions, FACEIT, Pomodoro)
/// and idempotently executes actions queued from the iPhone PWA through the authoritative C# engines.
/// </summary>
public static class MobileSyncEngine
{
    public static MobileSnapshot BuildSnapshot(AppData data, DateOnly today)
    {
        DateOnly calStart = today.AddDays(-35);
        DateOnly calEnd = today.AddDays(95);
        string todayKey = RpgEngine.ToDateKey(today);

        // 1) Calendar tasks & events within window
        var tasks = (data.Tasks ?? [])
            .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Title))
            .Select(t => (Task: t, Date: RpgEngine.ParseDateKey(t.DateKey)))
            .Where(x => x.Date >= calStart && x.Date <= calEnd)
            .OrderBy(x => x.Date)
            .ThenBy(x => RpgEngine.GetStartTimeSortKey(x.Task.StartTime ?? x.Task.EndTime))
            .Select(x =>
            {
                var t = x.Task;
                string kindStr = t.Kind == EntryKind.Reminder
                    ? "event"
                    : (RpgEngine.IsBonusTask(t) ? "bonus" : "task");
                return new MobileTaskDto(
                    Id: t.Id,
                    DateKey: t.DateKey,
                    Title: t.Title.Trim(),
                    Category: string.IsNullOrWhiteSpace(t.Category) ? "Genel" : t.Category.Trim(),
                    ColorHex: string.IsNullOrWhiteSpace(t.ColorHex) ? "#3B82F6" : t.ColorHex,
                    Kind: kindStr,
                    StartTime: t.StartTime,
                    EndTime: t.EndTime,
                    Location: t.Location,
                    Points: RpgEngine.ClampPoints(t.Points),
                    TargetCount: RpgEngine.ClampTargetCount(t.TargetCount),
                    CompletedCount: Math.Clamp(t.CompletedCount, 0, RpgEngine.ClampTargetCount(t.TargetCount)),
                    IsDone: t.Kind != EntryKind.Reminder && t.IsCompleted);
            })
            .ToList();

        // 2) Active daily habits (due today + off-day bonus)
        var habits = (data.Habits ?? [])
            .Where(h => h != null && !h.IsArchived && !string.IsNullOrWhiteSpace(h.Title))
            .Select(h =>
            {
                int target = RpgEngine.ClampTargetCount(h.TargetCount);
                int count = RpgEngine.GetHabitCompletedCount(data, h, today);
                bool due = h.IsDueOn(today);
                return new MobileHabitDto(
                    Id: h.Id,
                    Title: h.Title.Trim(),
                    Points: RpgEngine.ClampPoints(h.Points),
                    TargetCount: target,
                    CompletedCount: count,
                    Streak: RpgEngine.GetHabitStreak(data, h.Id, today),
                    IsDueToday: due,
                    IsBonus: !due && count > 0,
                    Recurrence: h.GetRecurrenceLabel());
            })
            .ToList();

        // 3) Weekly timetable sessions + recent attendance records
        TimetableService.EnsureDefaultTimetable(data);
        var sessions = (data.CourseSessions ?? [])
            .Where(s => s != null && !string.IsNullOrWhiteSpace(s.CourseCode))
            .Select(s => new MobileCourseSessionDto(
                Id: s.Id,
                CourseCode: s.CourseCode.Trim(),
                Room: s.Room?.Trim() ?? string.Empty,
                DayOfWeek: (int)s.DayOfWeek,
                StartTime: s.StartTime,
                EndTime: s.EndTime,
                ColorHex: string.IsNullOrWhiteSpace(s.ColorHex) ? "#8B5CF6" : s.ColorHex,
                XpReward: RpgEngine.ClampPoints(s.XpReward),
                IsBiWeekly: s.IsBiWeekly,
                AnchorDate: s.BiWeeklyAnchorDate?.ToString("yyyy-MM-dd")))
            .ToList();

        DateOnly attStart = today.AddDays(-14);
        DateOnly attEnd = today.AddDays(21);
        var attendance = (data.AttendanceRecords ?? [])
            .Where(r => r != null && r.Status != AttendanceStatus.Pending)
            .Select(r => (Rec: r, Date: RpgEngine.ParseDateKey(r.DateKey)))
            .Where(x => x.Date >= attStart && x.Date <= attEnd)
            .Select(x => new MobileAttendanceDto(
                DateKey: x.Rec.DateKey,
                SessionId: x.Rec.SessionId,
                Status: x.Rec.Status == AttendanceStatus.Attended ? "attended" : "missed"))
            .ToList();

        // 4) Addictions & Self-Control items + last 14 days logs + weekly summary
        AddictionService.EnsureDefaultAddictions(data);
        AddictionService.NormalizeLegacyCleanStreakLogs(data);

        var addictionItems = (data.AddictionItems ?? [])
            .Where(a => a != null && !a.IsArchived && !string.IsNullOrWhiteSpace(a.Name))
            .Select(a =>
            {
                var streaks = AddictionService.GetCleanStreaks(data, a, today);
                string trackerStr = a.TrackerType switch
                {
                    AddictionTrackerType.CleanStreak => "clean_streak",
                    AddictionTrackerType.Duration => "duration",
                    _ => "counter"
                };
                return new MobileAddictionItemDto(
                    Id: a.Id,
                    Name: a.Name.Trim(),
                    TrackerType: trackerStr,
                    UnitName: a.UnitName?.Trim() ?? "Adet",
                    UnitsPerPack: Math.Max(1, a.UnitsPerPack),
                    UnitPriceTl: Math.Max(0m, a.UnitPriceTl),
                    DailyLimit: Math.Max(0, a.DailyLimit),
                    CleanEloReward: Math.Abs(a.CleanEloReward),
                    PenaltyElo: Math.Abs(a.PenaltyElo),
                    ColorHex: string.IsNullOrWhiteSpace(a.ColorHex) ? "#8B5CF6" : a.ColorHex,
                    CurrentStreak: streaks.CurrentStreak,
                    BestStreak: streaks.BestStreak);
            })
            .ToList();

        DateOnly logStart = today.AddDays(-14);
        var addictionLogs = (data.AddictionLogs ?? [])
            .Where(l => l != null)
            .Select(l => (Log: l, Date: RpgEngine.ParseDateKey(l.DateKey)))
            .Where(x => x.Date >= logStart && x.Date <= today.AddDays(1))
            .Select(x => new MobileAddictionLogDto(
                DateKey: x.Log.DateKey,
                ItemId: x.Log.ItemId,
                Value: x.Log.Value,
                Status: x.Log.Status switch
                {
                    AddictionDayStatus.Clean => "clean",
                    AddictionDayStatus.Broken => "broken",
                    _ => "pending"
                }))
            .ToList();

        var weeklyAdd = AddictionService.CalculatePeriodSummary(data, today, isMonth: false);
        var addictionsDto = new MobileAddictionsDto(
            Items: addictionItems,
            Logs: addictionLogs,
            Weekly: new MobileAddictionWeeklyDto(
                SmokingUnits: weeklyAdd.SmokingTotalUnits,
                SmokingPacks: Math.Round(weeklyAdd.SmokingTotalPacks, 2),
                SmokingCostTl: Math.Round(weeklyAdd.SmokingTotalCostTl, 2),
                AlcoholUnits: weeklyAdd.AlcoholTotalUnits,
                AlcoholCostTl: Math.Round(weeklyAdd.AlcoholTotalCostTl, 2),
                TotalCostTl: Math.Round(weeklyAdd.TotalPeriodSpendTl, 2),
                AvgScreenMinutes: weeklyAdd.AverageDailyScreenMinutes,
                SelfControlCount: weeklyAdd.SelfControlTotalCount,
                SelfControlStreak: weeklyAdd.SelfControlCurrentStreak,
                SelfControlBestStreak: weeklyAdd.SelfControlBestStreak));

        // 5) FACEIT ELO, W/L 10-day form & recent history
        var eloInfo = EloService.GetCurrentLevelInfo(data, today);
        var recentForm = EloService.GetRecentForm(data, today, 10)
            .Select(f => new MobileFormEntryDto(
                DateKey: RpgEngine.ToDateKey(f.Date),
                Result: f.Result ?? "-"))
            .ToList();

        var recentHistory = (data.EloHistory ?? [])
            .OrderByDescending(h => h.Date)
            .Take(10)
            .Select(h => new MobileEloHistoryDto(
                Date: h.Date.ToString("dd.MM HH:mm"),
                Delta: h.Delta,
                NewElo: h.NewElo,
                Reason: h.Reason ?? string.Empty))
            .ToList();

        var faceitDto = new MobileFaceitDto(
            Elo: eloInfo.Elo,
            Level: eloInfo.Level,
            PeakElo: Math.Max(data.PeakElo, eloInfo.Elo),
            WinStreak: EloService.GetCurrentWinStreak(data, today),
            RecentForm: recentForm,
            RecentHistory: recentHistory);

        // 6) Weekly Pomodoro summary & 7-day bars
        var wp = PomodoroService.CalculateWeeklyStats(data, today);
        var weeklyPomoDto = new MobileWeeklyPomodoroDto(
            CompletedSessions: wp.CompletedSessions,
            GoalSessions: wp.GoalSessions,
            TotalMinutes: wp.TotalMinutes,
            TotalElo: wp.TotalElo,
            BonusAwarded: wp.WeeklyBonusAwarded,
            Days: wp.DailyStats.Select(d => new MobilePomodoroDayDto(
                ShortDay: d.ShortDayName,
                DateKey: RpgEngine.ToDateKey(d.Date),
                Minutes: d.TotalMinutes,
                Sessions: d.SessionCount,
                Elo: d.EloEarned)).ToList());

        return new MobileSnapshot(
            TodayKey: todayKey,
            Tasks: tasks,
            Habits: habits,
            Timetable: new MobileTimetableDto(sessions, attendance),
            Addictions: addictionsDto,
            Faceit: faceitDto,
            WeeklyPomodoro: weeklyPomoDto);
    }

    public static JsonElement SerializeSnapshotToElement(MobileSnapshot snapshot, JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(snapshot, options);

    /// <summary>
    /// Applies queued actions originating from the iPhone PWA idempotently using the authoritative engines.
    /// Returns true if any state changed.
    /// </summary>
    public static bool ApplyMobileActions(
        AppData data,
        IReadOnlyList<MobileActionItem>? actions,
        HashSet<string> processedActionIds,
        DateOnly today)
    {
        if (actions == null || actions.Count == 0)
            return false;

        bool changed = false;

        foreach (var act in actions)
        {
            if (act == null || string.IsNullOrWhiteSpace(act.Id) || string.IsNullOrWhiteSpace(act.Type))
                continue;
            if (!processedActionIds.Add(act.Id))
                continue;

            DateOnly targetDate = !string.IsNullOrWhiteSpace(act.DateKey)
                ? RpgEngine.ParseDateKey(act.DateKey)
                : today;

            switch (act.Type.Trim().ToLowerInvariant())
            {
                case "task_add":
                {
                    string title = act.Title?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(title)) break;
                    string id = !string.IsNullOrWhiteSpace(act.ItemId) ? act.ItemId.Trim() : Guid.NewGuid().ToString("N");
                    if (data.Tasks.Any(t => string.Equals(t.Id, id, StringComparison.Ordinal))) break;

                    string kindStr = (act.Kind ?? "task").Trim().ToLowerInvariant();
                    EntryKind kind = kindStr switch
                    {
                        "event" => EntryKind.Reminder,
                        "bonus" => EntryKind.BonusEvent,
                        _ => EntryKind.Task
                    };
                    string category = string.IsNullOrWhiteSpace(act.Category)
                        ? (kind == EntryKind.BonusEvent ? RpgEngine.BonusEventCategory : "Genel")
                        : act.Category.Trim();

                    var newTask = new ScheduledTask
                    {
                        Id = id,
                        DateKey = RpgEngine.ToDateKey(targetDate),
                        Title = title,
                        Category = category,
                        ColorHex = kind == EntryKind.BonusEvent
                            ? RpgEngine.BonusEventColorHex
                            : RpgEngine.GetColorForClassification(category, TaskPriority.Medium),
                        Kind = kind,
                        IsOptionalBonus = kind == EntryKind.BonusEvent,
                        Points = kind == EntryKind.Reminder ? 0 : RpgEngine.ClampPoints(act.Points ?? 50),
                        TargetCount = kind == EntryKind.Reminder ? 1 : RpgEngine.ClampTargetCount(act.TargetCount ?? 1),
                        StartTime = RpgEngine.NormalizeTimeString(act.StartTime),
                        Location = string.IsNullOrWhiteSpace(act.Location) ? null : act.Location.Trim(),
                        Source = "SupabasePWA",
                        CreatedAt = DateTime.Now
                    };
                    RpgEngine.ApplyEntryKindRule(newTask);
                    data.Tasks.Add(newTask);
                    changed = true;
                    break;
                }

                case "task_step":
                {
                    var task = data.Tasks.FirstOrDefault(t => string.Equals(t.Id, act.ItemId, StringComparison.Ordinal));
                    if (task == null || task.Kind == EntryKind.Reminder) break;
                    int delta = act.Delta != 0 ? act.Delta : (task.IsCompleted ? -1 : 1);
                    int prev = RpgEngine.GetTaskEarnedPoints(task);
                    if (RpgEngine.TryStepTask(task, delta, today))
                    {
                        int next = RpgEngine.GetTaskEarnedPoints(task);
                        if (next != prev)
                            EloService.ApplyEloDelta(data, next - prev, task.Title, today);
                        changed = true;
                    }
                    break;
                }

                case "task_delete":
                {
                    if (!string.IsNullOrWhiteSpace(act.ItemId) &&
                        SupabaseSyncService.RemoveRemoteTaskFromAppData(data, act.ItemId, today))
                    {
                        changed = true;
                    }
                    break;
                }

                case "habit_step":
                {
                    var habit = data.Habits.FirstOrDefault(h => string.Equals(h.Id, act.ItemId, StringComparison.Ordinal));
                    if (habit == null) break;
                    int delta = act.Delta != 0 ? act.Delta : 1;
                    int prev = RpgEngine.GetHabitEarnedPointsOn(data, habit, targetDate);
                    if (RpgEngine.TryStepHabit(data, habit, targetDate, delta, today))
                    {
                        int next = RpgEngine.GetHabitEarnedPointsOn(data, habit, targetDate);
                        if (next != prev)
                        {
                            bool bonus = !habit.IsDueOn(targetDate);
                            string label = bonus ? $"{habit.Title} (Bonus)" : habit.Title;
                            EloService.ApplyEloDelta(data, next - prev, label, targetDate);
                        }
                        changed = true;
                    }
                    break;
                }

                case "attendance_set":
                {
                    var session = (data.CourseSessions ?? []).FirstOrDefault(s => string.Equals(s.Id, act.ItemId, StringComparison.Ordinal));
                    if (session == null) break;
                    AttendanceStatus st = (act.Status ?? "pending").Trim().ToLowerInvariant() switch
                    {
                        "attended" => AttendanceStatus.Attended,
                        "missed" => AttendanceStatus.Missed,
                        _ => AttendanceStatus.Pending
                    };
                    var res = TimetableService.SetAttendance(data, session, targetDate, st);
                    if (res.Changed) changed = true;
                    break;
                }

                case "addiction_adjust":
                {
                    var item = (data.AddictionItems ?? []).FirstOrDefault(a => string.Equals(a.Id, act.ItemId, StringComparison.Ordinal));
                    if (item == null || act.Delta == 0) break;
                    AddictionService.AdjustValue(data, item, targetDate, act.Delta);
                    changed = true;
                    break;
                }

                case "addiction_clean":
                {
                    var item = (data.AddictionItems ?? []).FirstOrDefault(a => string.Equals(a.Id, act.ItemId, StringComparison.Ordinal));
                    if (item == null) break;
                    bool resetZero = string.Equals(act.Status, "zero", StringComparison.OrdinalIgnoreCase);
                    var res = AddictionService.MarkClean(data, item, targetDate, resetZero);
                    if (res.Changed) changed = true;
                    break;
                }

                case "addiction_undo":
                {
                    var item = (data.AddictionItems ?? []).FirstOrDefault(a => string.Equals(a.Id, act.ItemId, StringComparison.Ordinal));
                    if (item == null) break;
                    var res = AddictionService.UndoDay(data, item, targetDate, resetValue: true);
                    if (res.Changed) changed = true;
                    break;
                }
            }
        }

        // Keep processed ID set bounded in memory
        if (processedActionIds.Count > 250)
        {
            var keep = processedActionIds.TakeLast(120).ToList();
            processedActionIds.Clear();
            foreach (var id in keep) processedActionIds.Add(id);
        }

        return changed;
    }
}
