using RotaElo.Models;

namespace RotaElo.Services;

public static class RpgEngine
{
    public const string DateFormat = "yyyy-MM-dd";
    public const string BonusEventCategory = "Event";
    public const string BonusEventColorHex = "#06B6D4";
    public const int BonusEventPoints = 50;

    public static readonly string[] EventPalette =
    [
        "#EF4444", // Kırmızı
        "#F97316", // Turuncu
        "#EAB308", // Sarı
        "#22C55E", // Yeşil
        "#06B6D4", // Turkuaz (Event)
        "#3B82F6", // Mavi
        "#8B5CF6", // Mor
        "#EC4899"  // Pembe
    ];

    public static string ToDateKey(DateOnly date) => date.ToString(DateFormat);

    public static DateOnly ParseDateKey(string key) =>
        DateOnly.TryParseExact(key, DateFormat, out var parsed)
            ? parsed
            : DateOnly.FromDateTime(DateTime.Today);

    public static int ClampPoints(int points) => Math.Clamp(points, 1, 100000);

    public static int ClampTargetCount(int targetCount) => Math.Clamp(targetCount, 1, 20);

    public static int GetTaskEarnedPoints(ScheduledTask task)
    {
        if (task.Kind == EntryKind.Reminder) return 0;
        int steps = Math.Clamp(task.CompletedCount, 0, ClampTargetCount(task.TargetCount));
        return steps <= 0 ? 0 : steps * ClampPoints(task.Points);
    }

    public static int GetTaskPlannedPoints(ScheduledTask task)
    {
        if (task.Kind == EntryKind.Reminder) return 0;
        return ClampTargetCount(task.TargetCount) * ClampPoints(task.Points);
    }

    /// <summary>
    /// Validates and normalizes a time string to strict "HH:mm" format.
    /// Empty/whitespace input is valid and yields normalized = null.
    /// </summary>
    public static bool TryValidateTimeInput(string? raw, out string? normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = null;
            return true;
        }

        string trimmed = raw.Trim();
        if (TimeOnly.TryParseExact(trimmed, ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
        {
            normalized = parsed.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }

        normalized = null;
        return false;
    }

    public static string? NormalizeTimeString(string? raw) =>
        TryValidateTimeInput(raw, out var normalized) ? normalized : null;

    /// <summary>
    /// Returns minutes since midnight (0..1439) for chronological sorting, or int.MaxValue when untimed.
    /// </summary>
    public static int GetStartTimeSortKey(string? startTime)
    {
        if (string.IsNullOrWhiteSpace(startTime)) return int.MaxValue;
        return TimeOnly.TryParseExact(startTime.Trim(), ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)
            ? t.Hour * 60 + t.Minute
            : int.MaxValue;
    }

    public static string FormatTimeRange(string? startTime, string? endTime)
    {
        string? s = NormalizeTimeString(startTime);
        string? e = NormalizeTimeString(endTime);
        if (s != null && e != null) return $"{s} - {e}";
        if (s != null) return s;
        if (e != null) return e;
        return string.Empty;
    }

    public static string FormatEmailSchedulePrefix(string? startTime, string? location)
    {
        string? s = NormalizeTimeString(startTime);
        string? loc = string.IsNullOrWhiteSpace(location) ? null : location.Trim();

        if (s != null && loc != null) return $"[{s} | {loc}] ";
        if (s != null) return $"[{s}] ";
        if (loc != null) return $"[{loc}] ";
        return string.Empty;
    }

    public static bool IsBonusEventCategory(string? category) =>
        string.Equals(category?.Trim(), BonusEventCategory, StringComparison.OrdinalIgnoreCase);

    public static bool IsReminder(ScheduledTask task) => task.Kind == EntryKind.Reminder;

    public static bool IsBonusTask(ScheduledTask task) =>
        task.Kind == EntryKind.BonusEvent || (task.Kind == EntryKind.Task && task.IsOptionalBonus);

    /// <summary>
    /// Future dates cannot be checked off before their day arrives.
    /// </summary>
    public static bool CanCompleteOnDate(string dateKey, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        return ParseDateKey(dateKey) <= today;
    }

    public static bool CanCompleteOnDate(DateOnly date, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        return date <= today;
    }

    /// <summary>
    /// Enforces business rules before toggling task completion:
    /// 1) Reminder entries can never be completed.
    /// 2) Future-dated tasks/bonus events cannot be marked completed before their date arrives.
    /// </summary>
    public static bool TryToggleTaskCompletion(ScheduledTask task, bool desiredCompleted, DateOnly? todayOverride = null)
    {
        if (task.Kind == EntryKind.Reminder)
        {
            task.CompletedCount = 0;
            task.CompletedAt = null;
            return false;
        }

        if (desiredCompleted && !CanCompleteOnDate(task.DateKey, todayOverride))
            return false;

        task.CompletedCount = desiredCompleted ? ClampTargetCount(task.TargetCount) : 0;
        task.CompletedAt = task.IsCompleted ? DateTime.Now : null;
        return true;
    }

    /// <summary>
    /// Increments (+1) or decrements (-1) a multi-step task's CompletedCount safely within [0, TargetCount].
    /// </summary>
    public static bool TryStepTask(ScheduledTask task, int delta, DateOnly? todayOverride = null)
    {
        if (task.Kind == EntryKind.Reminder || delta == 0)
            return false;

        if (delta > 0 && !CanCompleteOnDate(task.DateKey, todayOverride))
            return false;

        int target = ClampTargetCount(task.TargetCount);
        int current = Math.Clamp(task.CompletedCount, 0, target);
        int next = Math.Clamp(current + delta, 0, target);
        if (next == current)
            return false;

        task.CompletedCount = next;
        task.CompletedAt = task.IsCompleted ? DateTime.Now : null;
        return true;
    }

    /// <summary>
    /// Returns the number of completed steps for a habit on a specific date (backward-compatible with legacy data.json).
    /// </summary>
    public static int GetHabitCompletedCount(AppData data, DailyHabit habit, DateOnly date)
    {
        string dateKey = ToDateKey(date);
        int target = ClampTargetCount(habit.TargetCount);

        if (data.HabitCountsByDate != null &&
            data.HabitCountsByDate.TryGetValue(dateKey, out var countMap) &&
            countMap.TryGetValue(habit.Id, out int storedCount))
        {
            return Math.Clamp(storedCount, 0, target);
        }

        // Legacy fallback: if HabitCompletionsByDate has an entry but HabitCountsByDate doesn't, treat as fully completed
        if (data.HabitCompletionsByDate.TryGetValue(dateKey, out var xpMap) &&
            xpMap.TryGetValue(habit.Id, out int xp) && xp > 0)
        {
            return target;
        }

        return 0;
    }

    public static bool IsHabitFullyCompletedOn(AppData data, DailyHabit habit, DateOnly date) =>
        GetHabitCompletedCount(data, habit, date) >= ClampTargetCount(habit.TargetCount);

    /// <summary>
    /// Returns true if the habit has at least 1 bonus step completed on an off/rest day.
    /// </summary>
    public static bool IsHabitBonusOnDate(AppData data, DailyHabit habit, DateOnly date)
    {
        if (GetHabitCompletedCount(data, habit, date) <= 0)
            return false;

        string dateKey = ToDateKey(date);
        if (data.HabitBonusByDate != null &&
            data.HabitBonusByDate.TryGetValue(dateKey, out var bonusSet) &&
            bonusSet.Contains(habit.Id))
        {
            return true;
        }

        return !habit.IsDueOn(date);
    }

    public static int GetHabitEarnedPointsOn(AppData data, DailyHabit habit, DateOnly date)
    {
        string dateKey = ToDateKey(date);
        if (data.HabitCompletionsByDate.TryGetValue(dateKey, out var xpMap) &&
            xpMap.TryGetValue(habit.Id, out int earned))
        {
            return Math.Max(0, earned);
        }
        return 0;
    }

    /// <summary>
    /// Increments (+1) or decrements (-1) a habit's step count on a given date with incremental per-step XP.
    /// </summary>
    public static bool TryStepHabit(AppData data, DailyHabit habit, DateOnly date, int delta, DateOnly? todayOverride = null)
    {
        if (delta == 0) return false;
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        if (delta > 0 && !CanCompleteOnDate(date, today))
            return false;

        int target = ClampTargetCount(habit.TargetCount);
        int current = GetHabitCompletedCount(data, habit, date);
        int next = Math.Clamp(current + delta, 0, target);
        if (next == current)
            return false;

        SetHabitCountOnDate(data, habit, date, next, today);
        return true;
    }

    /// <summary>
    /// Sets exact habit step count on a given date (0..TargetCount), updating per-step XP and daily counter cleanly.
    /// </summary>
    public static void SetHabitCountOnDate(AppData data, DailyHabit habit, DateOnly date, int count, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        string key = ToDateKey(date);
        int target = ClampTargetCount(habit.TargetCount);
        int clamped = Math.Clamp(count, 0, target);

        data.HabitCountsByDate ??= [];
        data.HabitBonusByDate ??= [];
        bool isOffDay = !habit.IsDueOn(date);

        if (clamped > 0 && data.HabitMissedByDate.TryGetValue(key, out var mSet))
        {
            mSet.Remove(habit.Id);
            if (mSet.Count == 0) data.HabitMissedByDate.Remove(key);
        }

        if (clamped == 0)
        {
            if (data.HabitCountsByDate.TryGetValue(key, out var cMap))
            {
                cMap.Remove(habit.Id);
                if (cMap.Count == 0) data.HabitCountsByDate.Remove(key);
            }
            if (data.HabitCompletionsByDate.TryGetValue(key, out var xpMap))
            {
                xpMap.Remove(habit.Id);
                if (xpMap.Count == 0) data.HabitCompletionsByDate.Remove(key);
            }
            if (data.HabitBonusByDate.TryGetValue(key, out var bSet))
            {
                bSet.Remove(habit.Id);
                if (bSet.Count == 0) data.HabitBonusByDate.Remove(key);
            }
        }
        else
        {
            if (!data.HabitCountsByDate.TryGetValue(key, out var cMap))
            {
                cMap = [];
                data.HabitCountsByDate[key] = cMap;
            }
            cMap[habit.Id] = clamped;

            if (!data.HabitCompletionsByDate.TryGetValue(key, out var xpMap))
            {
                xpMap = [];
                data.HabitCompletionsByDate[key] = xpMap;
            }
            xpMap[habit.Id] = Math.Max(0, clamped * ClampPoints(habit.Points));

            if (isOffDay)
            {
                if (!data.HabitBonusByDate.TryGetValue(key, out var bSet))
                {
                    bSet = [];
                    data.HabitBonusByDate[key] = bSet;
                }
                bSet.Add(habit.Id);
            }
            else if (data.HabitBonusByDate.TryGetValue(key, out var bSet))
            {
                bSet.Remove(habit.Id);
                if (bSet.Count == 0) data.HabitBonusByDate.Remove(key);
            }
        }

        if (date == today)
        {
            habit.CompletedCount = clamped;
            habit.LastCompletedDateKey = key;
        }
    }

    /// <summary>
    /// Synchronizes each habit's CompletedCount with today's date (resets to 0 when the calendar day changes).
    /// </summary>
    public static void SyncDailyHabitCounters(AppData data, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        string todayKey = ToDateKey(today);

        foreach (var habit in data.Habits)
        {
            habit.TargetCount = ClampTargetCount(habit.TargetCount);
            int todayCount = GetHabitCompletedCount(data, habit, today);
            habit.CompletedCount = todayCount;
            habit.LastCompletedDateKey = todayKey;
        }

        foreach (var task in data.Tasks)
        {
            task.TargetCount = ClampTargetCount(task.TargetCount);
            if (task.Kind == EntryKind.Reminder)
                task.CompletedCount = 0;
        }
    }

    /// <summary>
    /// Normalizes ScheduledTask properties based on its EntryKind (Task, Reminder, BonusEvent).
    /// </summary>
    public static void ApplyEntryKindRule(ScheduledTask task)
    {
        if (task.Kind == EntryKind.Reminder)
        {
            task.CompletedCount = 0;
            task.CompletedAt = null;
            task.IsOptionalBonus = false;
            task.Points = 0;
            task.TargetCount = 1;
            if (string.IsNullOrWhiteSpace(task.ColorHex))
                task.ColorHex = GetColorForClassification(task.Category, task.Priority);
            return;
        }

        if (task.Kind == EntryKind.BonusEvent || task.IsOptionalBonus)
        {
            task.Kind = EntryKind.BonusEvent;
            task.IsOptionalBonus = true;
            task.TargetCount = ClampTargetCount(task.TargetCount);
            if (string.IsNullOrWhiteSpace(task.Category))
                task.Category = BonusEventCategory;
            task.ColorHex = BonusEventColorHex;
            task.Points = BonusEventPoints;
            return;
        }

        // Standard Task (To-Do)
        task.Kind = EntryKind.Task;
        task.IsOptionalBonus = false;
        task.TargetCount = ClampTargetCount(task.TargetCount);
        task.Points = ClampPoints(task.Points);
    }

    /// <summary>
    /// Backwards-compatible helper used when creating or updating tasks.
    /// </summary>
    public static void ApplyBonusEventRule(ScheduledTask task)
    {
        if (task.Kind != EntryKind.Reminder && (task.Kind == EntryKind.BonusEvent || task.IsOptionalBonus || IsBonusEventCategory(task.Category)))
        {
            task.Kind = EntryKind.BonusEvent;
            task.IsOptionalBonus = true;
        }
        ApplyEntryKindRule(task);
    }

    public static string GetColorForClassification(string? classification, TaskPriority priority)
    {
        string c = classification?.Trim() ?? string.Empty;
        if (c.Equals("Event", StringComparison.OrdinalIgnoreCase)) return BonusEventColorHex;
        if (c.Equals("Sınav", StringComparison.OrdinalIgnoreCase) || c.Equals("Sinav", StringComparison.OrdinalIgnoreCase)) return "#EF4444";
        if (c.Equals("Ödev", StringComparison.OrdinalIgnoreCase) || c.Equals("Odev", StringComparison.OrdinalIgnoreCase)) return "#F97316";
        if (c.Equals("Lab", StringComparison.OrdinalIgnoreCase)) return "#8B5CF6";
        if (c.Equals("Proje", StringComparison.OrdinalIgnoreCase)) return "#EC4899";
        if (c.Equals("Ders", StringComparison.OrdinalIgnoreCase)) return "#3B82F6";
        return GetDefaultColorHex(priority);
    }

    public static int GetDefaultPoints(TaskPriority priority) => priority switch
    {
        TaskPriority.High => 85,
        TaskPriority.Medium => 50,
        TaskPriority.Low => 20,
        _ => 50
    };

    public static string GetDefaultColorHex(TaskPriority priority) => priority switch
    {
        TaskPriority.High => "#EF4444",
        TaskPriority.Medium => "#F59E0B",
        TaskPriority.Low => "#3B82F6",
        _ => "#8B5CF6"
    };

    public static string ResolveTaskColorHex(ScheduledTask task)
    {
        if (task.Kind == EntryKind.Reminder)
        {
            return !string.IsNullOrWhiteSpace(task.ColorHex)
                ? task.ColorHex
                : GetColorForClassification(task.Category, task.Priority);
        }

        if (IsBonusTask(task))
            return BonusEventColorHex;

        return !string.IsNullOrWhiteSpace(task.ColorHex)
            ? task.ColorHex
            : GetDefaultColorHex(task.Priority);
    }

    public static string GetPriorityLabel(TaskPriority priority) => priority switch
    {
        TaskPriority.High => "Yüksek",
        TaskPriority.Medium => "Orta",
        TaskPriority.Low => "Düşük",
        _ => "Orta"
    };

    public static int XpForNextLevel(int currentLevel)
    {
        int lvl = Math.Max(1, currentLevel);
        return 150 + (lvl - 1) * 50;
    }

    public static (string Title, string Badge) GetRankForLevel(int level) => level switch
    {
        <= 2 => ("Çaylak", "🌱"),
        <= 5 => ("Gezgin", "🧭"),
        <= 9 => ("Savaşçı", "⚔️"),
        <= 14 => ("Şövalye", "🛡️"),
        <= 19 => ("Usta", "🔥"),
        <= 29 => ("Kahraman", "👑"),
        <= 44 => ("Efsane", "⚡"),
        _ => ("Ölümsüz", "✨")
    };

    public static int CalculateLegacyTotalXp(AppData data)
    {
        int taskXp = (data.Tasks ?? [])
            .Where(t => t.Kind != EntryKind.Reminder)
            .Sum(GetTaskEarnedPoints);

        int habitXp = (data.HabitCompletionsByDate ?? [])
            .Values
            .SelectMany(dict => dict.Values)
            .Sum(p => Math.Max(0, p));

        int roadmapXp = (data.RoadmapTabs ?? [])
            .SelectMany(tab => tab.Items)
            .Where(item => item.Status == CheckStatus.Done)
            .Sum(item => ClampPoints(item.Points));

        int attendanceXp = (data.AttendanceRecords ?? [])
            .Where(r => r.Status == AttendanceStatus.Attended)
            .Sum(r => Math.Max(0, r.XpAwarded));

        int pomodoroXp = PomodoroService.GetUnifiedPomodoroEntries(data)
            .Sum(p => Math.Max(0, p.EloEarned));

        return Math.Max(0, taskXp + habitXp + roadmapXp + attendanceXp + pomodoroXp);
    }

    public static RpgProfile CalculateProfile(AppData data, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        int totalXp = CalculateLegacyTotalXp(data);

        int level = 1;
        int remaining = totalXp;
        while (remaining >= XpForNextLevel(level))
        {
            remaining -= XpForNextLevel(level);
            level++;
        }

        int xpRequired = XpForNextLevel(level);
        double progressPct = xpRequired > 0 ? Math.Round(remaining * 100.0 / xpRequired, 1) : 0;
        var (title, badge) = GetRankForLevel(level);

        var (currentStreak, bestStreak) = CalculateOverallStreaks(data, today);

        return new RpgProfile(
            TotalXp: totalXp,
            Level: level,
            RankTitle: title,
            RankBadge: badge,
            XpIntoCurrentLevel: remaining,
            XpRequiredForNextLevel: xpRequired,
            LevelProgressPercent: progressPct,
            CurrentOverallStreak: currentStreak,
            BestOverallStreak: bestStreak
        );
    }

    public static DaySummary CalculateDaySummary(AppData data, DateOnly date, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        string dateKey = ToDateKey(date);

        var dayTasks = data.Tasks
            .Where(t => t.DateKey == dateKey && t.Kind != EntryKind.Reminder)
            .ToList();

        // Mandatory tasks always enter denominator.
        // Reminders (Kind == Reminder) are completely excluded from XP, PlannedPoints, and TotalCount.
        // Optional Bonus Events (Kind == BonusEvent / IsOptionalBonus):
        //   - When NOT completed: excluded from PlannedPoints & TotalCount
        //   - When completed: adds Bonus XP to EarnedPoints
        int earnedTaskPts = dayTasks.Sum(GetTaskEarnedPoints);
        var mandatoryTasks = dayTasks.Where(t => !IsBonusTask(t)).ToList();
        int plannedTaskPts = mandatoryTasks.Sum(GetTaskPlannedPoints);
        int completedMandatoryCount = mandatoryTasks.Count(t => t.IsCompleted);
        int completedBonusCount = dayTasks.Count(t => IsBonusTask(t) && t.IsCompleted);

        data.HabitCompletionsByDate.TryGetValue(dateKey, out var completedHabits);
        completedHabits ??= [];

        int earnedHabitPts = completedHabits.Values.Sum(p => Math.Max(0, p));

        // Only habits that are actually due on `date` enter that day's planned denominator
        var applicableHabits = data.Habits.Where(h =>
            !h.IsArchived && h.IsDueOn(date)
        ).ToList();

        int plannedHabitPts = 0;
        int totalHabitCount = 0;
        int completedHabitCount = 0;
        var countedIds = new HashSet<string>();

        foreach (var habit in applicableHabits)
        {
            countedIds.Add(habit.Id);
            totalHabitCount++;
            int fullPlanned = ClampTargetCount(habit.TargetCount) * ClampPoints(habit.Points);
            int earnedSnap = completedHabits.TryGetValue(habit.Id, out int s) ? Math.Max(0, s) : 0;
            plannedHabitPts += Math.Max(fullPlanned, earnedSnap);

            if (IsHabitFullyCompletedOn(data, habit, date))
                completedHabitCount++;
        }

        foreach (var kvp in completedHabits)
        {
            if (countedIds.Add(kvp.Key))
            {
                var habitRef = data.Habits.FirstOrDefault(h => h.Id == kvp.Key);
                bool isOffDayBonus = habitRef != null && !habitRef.IsArchived && !habitRef.IsDueOn(date);

                // Off-day bonus habits contribute to EarnedPoints & Heatmap (and CompletedCount when done)
                // WITHOUT inflating mandatory PlannedPoints or TotalCount!
                if (isOffDayBonus)
                {
                    if (IsHabitFullyCompletedOn(data, habitRef!, date))
                        completedHabitCount++;
                }
                else
                {
                    totalHabitCount++;
                    plannedHabitPts += Math.Max(0, kvp.Value);
                    if (habitRef == null || IsHabitFullyCompletedOn(data, habitRef, date))
                        completedHabitCount++;
                }
            }
        }

        int attendancePts = (data.AttendanceRecords ?? [])
            .Where(r => r.DateKey == dateKey && r.Status == AttendanceStatus.Attended)
            .Sum(r => Math.Max(0, r.XpAwarded));

        int pomodoroPts = PomodoroService.GetUnifiedPomodoroEntries(data)
            .Where(p => DateOnly.FromDateTime(p.CompletedAt) == date)
            .Sum(p => Math.Max(0, p.EloEarned));

        int earned = earnedTaskPts + earnedHabitPts + attendancePts + pomodoroPts;
        int planned = plannedTaskPts + plannedHabitPts;
        int completedCount = completedMandatoryCount + completedBonusCount + completedHabitCount;
        int totalCount = mandatoryTasks.Count + totalHabitCount;

        int percent = planned > 0
            ? Math.Clamp((int)Math.Round(earned * 100.0 / planned), 0, 100)
            : earned > 0 ? 100 : 0;

        int heatLevel = earned <= 0
            ? 0
            : percent switch
            {
                >= 100 => 4,
                >= 70 => 3,
                >= 40 => 2,
                _ => 1
            };

        return new DaySummary(
            Date: date,
            EarnedPoints: earned,
            PlannedPoints: planned,
            CompletedCount: completedCount,
            TotalCount: totalCount,
            CompletionPercent: percent,
            HeatLevel: heatLevel
        );
    }

    public static (int CurrentStreak, int BestStreak) CalculateOverallStreaks(AppData data, DateOnly today)
    {
        var activeDates = new HashSet<DateOnly>();

        foreach (var task in data.Tasks.Where(t => t.Kind != EntryKind.Reminder && GetTaskEarnedPoints(t) > 0))
            activeDates.Add(ParseDateKey(task.DateKey));

        foreach (var (dateKey, habitMap) in data.HabitCompletionsByDate)
            if (habitMap.Values.Any(v => v > 0))
                activeDates.Add(ParseDateKey(dateKey));

        foreach (var rec in (data.AttendanceRecords ?? []).Where(r => r.Status == AttendanceStatus.Attended && r.XpAwarded > 0))
            activeDates.Add(ParseDateKey(rec.DateKey));

        foreach (var pom in PomodoroService.GetUnifiedPomodoroEntries(data).Where(p => p.EloEarned > 0))
            activeDates.Add(DateOnly.FromDateTime(pom.CompletedAt));

        if (activeDates.Count == 0)
            return (0, 0);

        int current = 0;
        DateOnly cursor = activeDates.Contains(today) ? today : today.AddDays(-1);
        while (activeDates.Contains(cursor))
        {
            current++;
            cursor = cursor.AddDays(-1);
        }

        var sorted = activeDates.OrderBy(d => d).ToList();
        int best = 1;
        int run = 1;
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i] == sorted[i - 1].AddDays(1))
            {
                run++;
                if (run > best) best = run;
            }
            else
            {
                run = 1;
            }
        }

        return (current, Math.Max(best, current));
    }

    /// <summary>
    /// Recurrence-aware habit streak:
    /// - Rest days (IsDueOn == false) are skipped and NEVER break the streak.
    /// - If today is due and not yet completed, the streak up through the previous due day stays alive.
    /// - Streak resets only when a past due day (date &lt; today) was missed.
    /// </summary>
    public static int GetHabitStreak(AppData data, string habitId, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        var habit = data.Habits.FirstOrDefault(h => h.Id == habitId);

        bool IsDoneOn(DateOnly d)
        {
            if (habit != null)
                return IsHabitFullyCompletedOn(data, habit, d);

            string key = ToDateKey(d);
            return data.HabitCompletionsByDate.TryGetValue(key, out var map) && map.ContainsKey(habitId);
        }

        // Legacy fallback if habit record was removed
        if (habit == null)
        {
            DateOnly fallbackCursor = IsDoneOn(today) ? today : today.AddDays(-1);
            int fallbackStreak = 0;
            while (IsDoneOn(fallbackCursor))
            {
                fallbackStreak++;
                fallbackCursor = fallbackCursor.AddDays(-1);
            }
            return fallbackStreak;
        }

        DateOnly startDate = habit.GetEffectiveStartDate();
        DateOnly earliestScan = today.AddDays(-3650);
        DateOnly floorDate = startDate > earliestScan ? startDate : earliestScan;

        int streak = 0;
        for (DateOnly cursor = today; cursor >= floorDate; cursor = cursor.AddDays(-1))
        {
            if (!habit.IsDueOn(cursor))
            {
                // Rest day — skip without breaking streak!
                // (If user somehow completed on a non-due day, still don't break.)
                continue;
            }

            if (IsDoneOn(cursor))
            {
                streak++;
            }
            else if (cursor == today)
            {
                // Today is still in progress; keep previous consecutive due days intact
                continue;
            }
            else
            {
                // A past due day was missed -> streak breaks here
                break;
            }
        }

        return streak;
    }

    public static (int MonthXp, int MonthCompletedTasks) CalculateMonthStats(AppData data, int year, int month)
    {
        string prefix = $"{year:D4}-{month:D2}-";

        int taskXp = 0;
        int completedCount = 0;

        foreach (var t in data.Tasks)
        {
            if (t.Kind != EntryKind.Reminder && t.DateKey.StartsWith(prefix, StringComparison.Ordinal))
            {
                taskXp += GetTaskEarnedPoints(t);
                if (t.IsCompleted) completedCount++;
            }
        }

        int habitXp = 0;
        foreach (var (dateKey, map) in data.HabitCompletionsByDate)
        {
            if (dateKey.StartsWith(prefix, StringComparison.Ordinal))
            {
                habitXp += map.Values.Sum(v => Math.Max(0, v));
                DateOnly d = ParseDateKey(dateKey);
                foreach (var habitId in map.Keys)
                {
                    var h = data.Habits.FirstOrDefault(x => x.Id == habitId);
                    if (h == null || IsHabitFullyCompletedOn(data, h, d))
                        completedCount++;
                }
            }
        }

        int extraXp = (data.AttendanceRecords ?? [])
            .Where(r => r.Status == AttendanceStatus.Attended && r.DateKey.StartsWith(prefix, StringComparison.Ordinal))
            .Sum(r => Math.Max(0, r.XpAwarded))
            + PomodoroService.GetUnifiedPomodoroEntries(data)
            .Where(p => p.CompletedAt.Year == year && p.CompletedAt.Month == month)
            .Sum(p => Math.Max(0, p.EloEarned));

        return (taskXp + habitXp + extraXp, completedCount);
    }

    public static EntryKind ResolvePendingMailKind(PendingMailItem item)
    {
        if (item.Kind == EntryKind.Reminder) return EntryKind.Reminder;
        if (item.Kind == EntryKind.BonusEvent || item.IsOptionalBonus || IsBonusEventCategory(item.Classification))
            return EntryKind.BonusEvent;

        string cls = item.Classification?.Trim() ?? string.Empty;
        if (cls.Equals("Sınav", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("Sinav", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("Quiz", StringComparison.OrdinalIgnoreCase))
            return EntryKind.Reminder;

        return EntryKind.Task;
    }

    public static bool IsPendingMailEvent(PendingMailItem item)
    {
        var kind = ResolvePendingMailKind(item);
        return kind == EntryKind.Reminder || kind == EntryKind.BonusEvent;
    }

    /// <summary>
    /// Returns display priority rank for Mail Inbox items (lower number = shown higher):
    /// 0 = Sınav (Final/Midterm/Vize/Sınav/Exam)
    /// 1 = Quiz (Quiz/Kısa Sınav)
    /// 2 = Ödev (Ödev/Homework/Assignment/HW)
    /// 3 = Lab / Proje (Prelab/Lab/Proje)
    /// 4 = Diğer Zorunlu Görev / Etkinlik
    /// 5 = Opsiyonel Bonus Etkinlik / Seminer / Kulüp
    /// </summary>
    public static int GetPendingMailPriorityRank(PendingMailItem item)
    {
        var resolvedKind = ResolvePendingMailKind(item);
        string cls = (item.Classification ?? string.Empty).Trim();
        string title = (item.Title ?? string.Empty).Trim();
        string summary = (item.Summary ?? string.Empty).Trim();

        const System.Text.RegularExpressions.RegexOptions RxOpts =
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;

        // 1) Quiz check FIRST because MailAnalyzerService stores quizzes with Classification="Sınav"
        if (cls.Equals("Quiz", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(title, @"\b(quiz|quizzes|kısa\s*sınav\w*|kisa\s*sinav\w*)\b", RxOpts) ||
            (resolvedKind != EntryKind.BonusEvent &&
             System.Text.RegularExpressions.Regex.IsMatch(summary, @"\b(quiz|quizzes|kısa\s*sınav\w*|kisa\s*sinav\w*)\b", RxOpts)))
        {
            return 1;
        }

        // 0) Sınav (Midterm / Final / Vize / Exam / Bütünleme)
        if (cls.Equals("Sınav", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("Sinav", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(title, @"\b(sınav\w*|sinav\w*|midterm\w*|vize\w*|exam\w*|bütünleme|butunleme|make[\s-]?up\s+exam)\b", RxOpts) ||
            (resolvedKind != EntryKind.BonusEvent &&
             System.Text.RegularExpressions.Regex.IsMatch(title, @"\bfinal\b", RxOpts)))
        {
            return 0;
        }

        // 2) Ödev (Homework / Assignment / HW)
        if (cls.Equals("Ödev", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("Odev", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(title, @"\b(ödev\w*|odev\w*|homework\w*|assignment\w*|hw\s*\d*)\b", RxOpts))
        {
            return 2;
        }

        // 3) Lab / Proje (mandatory academic deliverables)
        if (cls.Equals("Lab", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("Proje", StringComparison.OrdinalIgnoreCase) ||
            (resolvedKind != EntryKind.BonusEvent &&
             System.Text.RegularExpressions.Regex.IsMatch(title, @"\b(pre[\s-]?lab|lab\s*\d*|lab\s*report|lab\s*rapor\w*|proje\w*|project\w*)\b", RxOpts)))
        {
            return 3;
        }

        // 5) Optional Bonus Events (seminars, clubs, workshops, side quests)
        if (resolvedKind == EntryKind.BonusEvent)
            return 5;

        // 4) Other mandatory To-Do / Reminder items
        return 4;
    }

    /// <summary>
    /// Sorts pending mail items by academic priority (Sınav -> Quiz -> Ödev -> Lab/Proje -> Diğer -> Bonus Event),
    /// and within each priority group with newest date and most recently received email first.
    /// </summary>
    public static List<PendingMailItem> SortPendingMailItems(IEnumerable<PendingMailItem> items)
    {
        return items
            .OrderBy(GetPendingMailPriorityRank)
            .ThenByDescending(i => ParseDateKey(i.DateKey))
            .ThenByDescending(i => i.ReceivedAt)
            .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static ScheduledTask CreateTaskFromPendingMail(PendingMailItem item)
    {
        EntryKind resolvedKind = ResolvePendingMailKind(item);
        string? startTime = NormalizeTimeString(item.StartTime);
        string? endTime = NormalizeTimeString(item.EndTime);
        string? location = string.IsNullOrWhiteSpace(item.Location) ? null : item.Location.Trim();

        string baseDesc = !string.IsNullOrWhiteSpace(item.Description)
            ? item.Description.Trim()
            : (string.IsNullOrWhiteSpace(item.Summary) ? string.Empty : item.Summary.Trim());

        // Ensure time & location are also preserved in Description details when present
        string timeRange = FormatTimeRange(startTime, endTime);
        var scheduleBits = new List<string>();
        if (!string.IsNullOrEmpty(timeRange) && !baseDesc.Contains(timeRange, StringComparison.OrdinalIgnoreCase))
            scheduleBits.Add($"Saat: {timeRange}");
        if (!string.IsNullOrEmpty(location) && !baseDesc.Contains(location, StringComparison.OrdinalIgnoreCase))
            scheduleBits.Add($"Yer: {location}");

        string? finalDesc = scheduleBits.Count > 0
            ? (string.IsNullOrEmpty(baseDesc)
                ? string.Join(" · ", scheduleBits)
                : $"{string.Join(" · ", scheduleBits)}\n{baseDesc}")
            : (string.IsNullOrEmpty(baseDesc) ? null : baseDesc);

        var task = new ScheduledTask
        {
            DateKey = item.DateKey,
            Title = item.Title,
            Category = item.Classification,
            ColorHex = item.ColorHex,
            Priority = item.Priority,
            Points = resolvedKind == EntryKind.Reminder ? 0 : ClampPoints(item.SuggestedXp),
            IsCompleted = false,
            Kind = resolvedKind,
            IsOptionalBonus = resolvedKind == EntryKind.BonusEvent,
            Source = "OutlookAI",
            ExternalMessageId = item.ExternalMessageId,
            Summary = item.Summary,
            StartTime = startTime,
            EndTime = endTime,
            Location = location,
            Description = finalDesc
        };
        ApplyEntryKindRule(task);
        return task;
    }

    public static List<RoadmapItem> ParseKeepLines(string rawText, string defaultCategory, string colorHex, int defaultPoints)
    {
        var result = new List<RoadmapItem>();
        if (string.IsNullOrWhiteSpace(rawText)) return result;

        int pts = ClampPoints(defaultPoints);
        string[] lines = rawText.Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries);

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            var status = CheckStatus.Pending;

            string[] donePrefixes = ["- [x]", "- [X]", "[x]", "[X]", "☑", "✓", "✅"];
            string[] todoPrefixes = ["- [ ]", "[ ]", "☐"];

            string? matchedDone = donePrefixes.FirstOrDefault(p => line.StartsWith(p, StringComparison.Ordinal));
            string? matchedTodo = matchedDone == null
                ? todoPrefixes.FirstOrDefault(p => line.StartsWith(p, StringComparison.Ordinal))
                : null;

            if (matchedDone != null)
            {
                status = CheckStatus.Done;
                line = line[matchedDone.Length..].Trim();
            }
            else if (matchedTodo != null)
            {
                line = line[matchedTodo.Length..].Trim();
            }
            else
            {
                line = line.TrimStart('-', '*', '•', '◦', '▪', '–', '—').Trim();
                int dotIdx = line.IndexOf('.');
                if (dotIdx > 0 && dotIdx <= 3 && int.TryParse(line[..dotIdx], out _))
                    line = line[(dotIdx + 1)..].Trim();
                else
                {
                    int parenIdx = line.IndexOf(')');
                    if (parenIdx > 0 && parenIdx <= 3 && int.TryParse(line[..parenIdx], out _))
                        line = line[(parenIdx + 1)..].Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(line)) continue;

            string cat = defaultCategory.Trim();
            if (line.StartsWith('[') && line.IndexOf(']') is int closeIdx && closeIdx > 1 && closeIdx < 24)
            {
                cat = line[1..closeIdx].Trim();
                line = line[(closeIdx + 1)..].Trim();
            }

            if (string.IsNullOrWhiteSpace(line)) continue;

            result.Add(new RoadmapItem
            {
                Title = line,
                Category = cat,
                ColorHex = string.IsNullOrWhiteSpace(colorHex) ? "#8B5CF6" : colorHex,
                Points = pts,
                Status = status,
                CompletedAt = status == CheckStatus.Done ? DateTime.Now : null
            });
        }

        return result;
    }

    /// <summary>
    /// Generates a clean Gmail filter expression ("to:EMAIL OR from:DOMAIN") for Setup Wizard Step 3.
    /// </summary>
    public static string BuildGmailFilterQuery(string? schoolEmail)
    {
        string trimmed = schoolEmail?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
            return "from:edu.tr";

        int at = trimmed.IndexOf('@');
        if (at > 0 && at < trimmed.Length - 1)
        {
            string domain = trimmed[(at + 1)..].Trim();
            return $"to:{trimmed} OR from:{domain}";
        }

        return $"from:{trimmed}";
    }

    /// <summary>
    /// Computes Profile analytics: weekly/monthly completions, 16-week GitHub-style heatmap,
    /// category distribution, habit consistency report, and unlocked achievements.
    /// </summary>
    public static ProfileAnalytics CalculateProfileAnalytics(AppData data, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        var profile = CalculateProfile(data, today);

        // Monday-based current week window
        int daysFromMonday = ((int)today.DayOfWeek + 6) % 7;
        DateOnly weekStart = today.AddDays(-daysFromMonday);
        DateOnly monthStart = new(today.Year, today.Month, 1);

        int weekCompleted = 0;
        int monthCompleted = 0;

        foreach (var t in data.Tasks)
        {
            if (t.Kind == EntryKind.Reminder || !t.IsCompleted) continue;
            DateOnly d = ParseDateKey(t.DateKey);
            if (d >= weekStart && d <= today) weekCompleted++;
            if (d >= monthStart && d <= today) monthCompleted++;
        }

        foreach (var (dateKey, doneMap) in data.HabitCompletionsByDate)
        {
            if (doneMap.Count == 0) continue;
            DateOnly d = ParseDateKey(dateKey);
            if (d >= weekStart && d <= today) weekCompleted += doneMap.Count;
            if (d >= monthStart && d <= today) monthCompleted += doneMap.Count;
        }

        int totalCompletedTasks = data.Tasks.Count(t => t.Kind != EntryKind.Reminder && t.IsCompleted);
        int totalBonusCompleted = data.Tasks.Count(t => IsBonusTask(t) && t.IsCompleted);
        int totalRoadmapItems = data.RoadmapTabs.Sum(tab => tab.Items.Count);
        int totalRoadmapDone = data.RoadmapTabs.Sum(tab => tab.Items.Count(i => i.Status == CheckStatus.Done));

        // 16-week (112 days) Monday-aligned heatmap ending on the Sunday of the current week
        DateOnly gridEnd = weekStart.AddDays(6);
        DateOnly gridStart = gridEnd.AddDays(-(16 * 7 - 1));
        var heatmapCells = new List<HeatmapCell>(16 * 7);

        int last30SumPct = 0;
        int last30ActiveDays = 0;
        DateOnly last30Start = today.AddDays(-29);

        for (DateOnly d = gridStart; d <= gridEnd; d = d.AddDays(1))
        {
            if (d > today)
            {
                heatmapCells.Add(new HeatmapCell(d, 0, 0, 0, 0, 0));
                continue;
            }

            var summary = CalculateDaySummary(data, d, today);
            heatmapCells.Add(new HeatmapCell(
                Date: d,
                CompletionPercent: summary.CompletionPercent,
                EarnedPoints: summary.EarnedPoints,
                CompletedCount: summary.CompletedCount,
                TotalCount: summary.TotalCount,
                HeatLevel: summary.HeatLevel));

            if (d >= last30Start && summary.TotalCount > 0)
            {
                last30SumPct += summary.CompletionPercent;
                last30ActiveDays++;
            }
        }

        int avg30Pct = last30ActiveDays > 0
            ? (int)Math.Round(last30SumPct * 1.0 / last30ActiveDays)
            : 0;

        // Category / Event distribution
        static string NormalizeBucket(ScheduledTask t)
        {
            if (IsBonusTask(t)) return "Etkinlik (Bonus)";
            string c = t.Category?.Trim() ?? string.Empty;
            if (c.Equals("Sınav", StringComparison.OrdinalIgnoreCase) || c.Equals("Sinav", StringComparison.OrdinalIgnoreCase)) return "Sınav";
            if (c.Equals("Ödev", StringComparison.OrdinalIgnoreCase) || c.Equals("Odev", StringComparison.OrdinalIgnoreCase)) return "Ödev";
            if (c.Equals("Lab", StringComparison.OrdinalIgnoreCase)) return "Lab";
            if (c.Equals("Proje", StringComparison.OrdinalIgnoreCase)) return "Proje";
            if (c.Equals("Ders", StringComparison.OrdinalIgnoreCase)) return "Ders";
            return string.IsNullOrWhiteSpace(c) ? "Genel" : c;
        }

        string[] bucketOrder = ["Sınav", "Ödev", "Lab", "Proje", "Etkinlik (Bonus)", "Ders", "Genel"];
        var grouped = data.Tasks
            .GroupBy(NormalizeBucket, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                string label = g.Key;
                string color = label switch
                {
                    "Sınav" => "#EF4444",
                    "Ödev" => "#F97316",
                    "Lab" => "#8B5CF6",
                    "Proje" => "#EC4899",
                    "Etkinlik (Bonus)" => BonusEventColorHex,
                    "Ders" => "#3B82F6",
                    _ => "#64748B"
                };
                int completed = g.Count(t => t.Kind == EntryKind.Reminder ? ParseDateKey(t.DateKey) <= today : t.IsCompleted);
                return new CategoryStat(label, color, g.Count(), completed);
            })
            .OrderBy(s =>
            {
                int idx = Array.FindIndex(bucketOrder, b => b.Equals(s.Label, StringComparison.OrdinalIgnoreCase));
                return idx >= 0 ? idx : 99;
            })
            .ThenByDescending(s => s.TotalCount)
            .ToList();

        // Habit consistency report (last 30 days on due dates)
        var habitReports = new List<HabitConsistencyStat>();
        foreach (var h in data.Habits.Where(x => !x.IsArchived))
        {
            int curStreak = GetHabitStreak(data, h.Id, today);
            int bestStreak = CalculateHabitBestStreak(data, h, today);

            int dueCount = 0;
            int doneCount = 0;
            for (DateOnly d = last30Start; d <= today; d = d.AddDays(1))
            {
                if (!h.IsDueOn(d)) continue;
                dueCount++;
                if (IsHabitFullyCompletedOn(data, h, d))
                    doneCount++;
            }

            int pct = dueCount > 0 ? (int)Math.Round(doneCount * 100.0 / dueCount) : 0;
            habitReports.Add(new HabitConsistencyStat(
                HabitId: h.Id,
                Title: h.Title,
                RecurrenceLabel: h.GetRecurrenceLabel(),
                CurrentStreak: curStreak,
                BestStreak: bestStreak,
                Last30DoneDays: doneCount,
                Last30DueDays: dueCount,
                ConsistencyPercent: pct));
        }

        // Achievements / Badges
        int maxHabitBest = habitReports.Count > 0 ? habitReports.Max(h => h.BestStreak) : 0;
        double roadmapPct = totalRoadmapItems > 0 ? (totalRoadmapDone * 100.0 / totalRoadmapItems) : 0;

        var badges = new List<AchievementBadge>
        {
            new("🔥", "7 Gün Seri", "Üst üste 7 gün puan kazan", profile.BestOverallStreak >= 7),
            new("⚡", "30 Gün Seri", "Üst üste 30 gün disiplin", profile.BestOverallStreak >= 30),
            new("✓", "İlk 10 Görev", "10 görev tamamla", totalCompletedTasks >= 10),
            new("★", "50 Görev Ustası", "50 görev tamamla", totalCompletedTasks >= 50),
            new("🎯", "İlk Side Quest", "Opsiyonel bonus etkinlik tamamla", totalBonusCompleted >= 1),
            new("🔁", "Alışkanlık Makinesi", "Bir alışkanlıkta 7+ seri yap", maxHabitBest >= 7),
            new("🗺", "Yol Haritası %50", "Yol haritasının yarısını bitir", totalRoadmapItems > 0 && roadmapPct >= 50),
            new("👑", "Seviye 5+", "Lv. 5 ve üstüne ulaş", profile.Level >= 5)
        };

        return new ProfileAnalytics(
            WeekCompletedCount: weekCompleted,
            MonthCompletedCount: monthCompleted,
            TotalCompletedTasks: totalCompletedTasks,
            TotalBonusCompleted: totalBonusCompleted,
            TotalRoadmapDone: totalRoadmapDone,
            TotalRoadmapItems: totalRoadmapItems,
            AverageLast30DaysPercent: avg30Pct,
            CategoryBreakdown: grouped,
            HabitReports: habitReports,
            HeatmapCells: heatmapCells,
            Badges: badges);
    }

    private static int CalculateHabitBestStreak(AppData data, DailyHabit habit, DateOnly today)
    {
        DateOnly start = habit.GetEffectiveStartDate();
        if (start > today) return 0;

        int best = 0;
        int current = 0;
        for (DateOnly d = start; d <= today; d = d.AddDays(1))
        {
            if (!habit.IsDueOn(d)) continue;
            bool done = IsHabitFullyCompletedOn(data, habit, d);
            if (done)
            {
                current++;
                if (current > best) best = current;
            }
            else if (d < today)
            {
                current = 0;
            }
        }
        return best;
    }
}
