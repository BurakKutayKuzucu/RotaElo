using RotaElo.Models;

namespace RotaElo.Services;

/// <summary>
/// FACEIT-style Elo & Level 1-10 progression engine with derank penalties,
/// legacy XP migration, end-of-day habit penalty checks, and Win/Loss form tracking.
/// </summary>
public static class EloService
{
    public const int MinEloFloor = 100;
    public const int DefaultStartingElo = 1000;
    public const int MaxMigratedElo = 1650;
    public const int MissedHabitPenalty = -15;
    public const int WinStreakBonusElo = 10;
    public const int WinStreakThreshold = 3;
    public const int MaxHistoryEntries = 100;

    private static readonly (int Level, int MinElo, int? MaxElo, string ColorHex)[] LevelTable =
    [
        (1,  100,  500,  "#9CA3AF"), // Gri
        (2,  501,  750,  "#22C55E"), // Yeşil
        (3,  751,  900,  "#22C55E"), // Yeşil
        (4,  901,  1050, "#EAB308"), // Sarı
        (5,  1051, 1200, "#EAB308"), // Sarı
        (6,  1201, 1350, "#EAB308"), // Sarı
        (7,  1351, 1530, "#EAB308"), // Sarı
        (8,  1531, 1750, "#F97316"), // Turuncu
        (9,  1751, 2000, "#F97316"), // Turuncu
        (10, 2001, null, "#FF5500")  // FACEIT Kırmızı
    ];

    /// <summary>
    /// Computes FACEIT Level 1-10 metadata, color hex, remaining Elo to next level, and progress percentage.
    /// </summary>
    public static EloLevelInfo GetLevelInfo(int rawElo)
    {
        int elo = Math.Max(MinEloFloor, rawElo);

        for (int i = 0; i < LevelTable.Length; i++)
        {
            var tier = LevelTable[i];
            if (tier.MaxElo == null || elo <= tier.MaxElo.Value)
            {
                if (tier.MaxElo == null)
                {
                    return new EloLevelInfo(
                        Level: 10,
                        Elo: elo,
                        MinElo: tier.MinElo,
                        NextLevelElo: null,
                        EloToNextLevel: 0,
                        ProgressPercent: 100.0,
                        ColorHex: tier.ColorHex,
                        RankTitle: "Level 10");
                }

                int nextThreshold = tier.MaxElo.Value + 1;
                int span = Math.Max(1, nextThreshold - tier.MinElo);
                int into = Math.Clamp(elo - tier.MinElo, 0, span);
                double pct = Math.Round(into * 100.0 / span, 1);

                return new EloLevelInfo(
                    Level: tier.Level,
                    Elo: elo,
                    MinElo: tier.MinElo,
                    NextLevelElo: nextThreshold,
                    EloToNextLevel: Math.Max(0, nextThreshold - elo),
                    ProgressPercent: pct,
                    ColorHex: tier.ColorHex,
                    RankTitle: $"Level {tier.Level}");
            }
        }

        return new EloLevelInfo(10, elo, 2001, null, 0, 100.0, "#FF5500", "Level 10");
    }

    /// <summary>
    /// Compressed migration formula from legacy TotalXp to starting FACEIT Elo:
    /// Math.Clamp(1000 + (TotalXp / 5), 1000, 1650).
    /// </summary>
    public static int ComputeMigratedElo(int legacyTotalXp)
    {
        int safeXp = Math.Max(0, legacyTotalXp);
        return Math.Clamp(DefaultStartingElo + (safeXp / 5), DefaultStartingElo, MaxMigratedElo);
    }

    /// <summary>
    /// Ensures CurrentElo, PeakElo, EloHistory, and DailyMatchResults are initialized.
    /// Migrates legacy TotalXp once when CurrentElo is null.
    /// </summary>
    public static bool EnsureEloInitialized(AppData data, DateOnly? todayOverride = null)
    {
        data.EloHistory ??= [];
        data.DailyMatchResults ??= [];

        if (data.CurrentElo.HasValue)
        {
            int clamped = Math.Max(MinEloFloor, data.CurrentElo.Value);
            bool fixedAny = false;
            if (data.CurrentElo.Value != clamped)
            {
                data.CurrentElo = clamped;
                fixedAny = true;
            }
            if (data.PeakElo < clamped)
            {
                data.PeakElo = clamped;
                fixedAny = true;
            }
            return fixedAny;
        }

        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        int legacyXp = RpgEngine.CalculateLegacyTotalXp(data);
        int migratedElo = ComputeMigratedElo(legacyXp);

        data.LegacySeason0Xp = legacyXp;
        data.CurrentElo = migratedElo;
        data.PeakElo = migratedElo;

        // Baseline penalty check date to yesterday so existing users aren't retroactively penalized for old history
        if (string.IsNullOrWhiteSpace(data.LastEloPenaltyCheckDate))
            data.LastEloPenaltyCheckDate = RpgEngine.ToDateKey(today.AddDays(-1));

        if (legacyXp > 0)
        {
            data.EloHistory.Insert(0, new EloHistoryEntry
            {
                Date = DateTime.Now,
                DateKey = RpgEngine.ToDateKey(today),
                Delta = migratedElo - DefaultStartingElo,
                NewElo = migratedElo,
                Reason = $"Sezon 0 Geçişi ({legacyXp} Legacy XP)"
            });
        }

        return true;
    }

    public static int GetCurrentElo(AppData data, DateOnly? todayOverride = null)
    {
        EnsureEloInitialized(data, todayOverride);
        return Math.Max(MinEloFloor, data.CurrentElo ?? DefaultStartingElo);
    }

    public static EloLevelInfo GetCurrentLevelInfo(AppData data, DateOnly? todayOverride = null)
    {
        return GetLevelInfo(GetCurrentElo(data, todayOverride));
    }

    /// <summary>
    /// Applies a positive or negative Elo delta, enforces the 100 Elo minimum floor,
    /// updates PeakElo, and logs an EloHistoryEntry.
    /// </summary>
    public static int ApplyEloDelta(AppData data, int delta, string reason, DateOnly? dateOverride = null)
    {
        EnsureEloInitialized(data, dateOverride);
        if (delta == 0) return 0;

        int before = Math.Max(MinEloFloor, data.CurrentElo ?? DefaultStartingElo);
        int after = Math.Max(MinEloFloor, before + delta);
        int appliedDelta = after - before;

        data.CurrentElo = after;
        if (after > data.PeakElo)
            data.PeakElo = after;

        DateOnly entryDate = dateOverride ?? DateOnly.FromDateTime(DateTime.Today);
        if (appliedDelta != 0 || delta < 0)
        {
            data.EloHistory.Insert(0, new EloHistoryEntry
            {
                Date = DateTime.Now,
                DateKey = RpgEngine.ToDateKey(entryDate),
                Delta = appliedDelta,
                NewElo = after,
                Reason = string.IsNullOrWhiteSpace(reason) ? (delta > 0 ? "Görev Tamamlandı" : "Elo Düzeltmesi") : reason.Trim()
            });

            if (data.EloHistory.Count > MaxHistoryEntries)
                data.EloHistory = data.EloHistory.Take(MaxHistoryEntries).ToList();
        }

        return appliedDelta;
    }

    /// <summary>
    /// Evaluates ended days since LastEloPenaltyCheckDate up through yesterday:
    /// - Deducts -15 ELO per missed mandatory habit (never twice for the same date).
    /// - Records daily Match Result ("W" if all mandatory habits completed and zero missed courses; "L" if penalized).
    /// - Awards +10 Streak Bonus ELO on 3+ consecutive "W" days.
    /// </summary>
    public static (bool Changed, int TotalPenaltyDelta, int StreakBonusDelta, int DaysProcessed) ProcessEndOfDayElo(
        AppData data,
        DateOnly? todayOverride = null)
    {
        EnsureEloInitialized(data, todayOverride);

        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        DateOnly yesterday = today.AddDays(-1);

        if (string.IsNullOrWhiteSpace(data.LastEloPenaltyCheckDate))
        {
            data.LastEloPenaltyCheckDate = RpgEngine.ToDateKey(yesterday);
            return (true, 0, 0, 0);
        }

        DateOnly lastChecked = RpgEngine.ParseDateKey(data.LastEloPenaltyCheckDate);
        if (lastChecked >= yesterday)
            return (false, 0, 0, 0);

        // Cap catch-up window to 30 days to avoid runaway loops on extreme clock jumps
        DateOnly startDay = lastChecked.AddDays(1);
        DateOnly floorDay = yesterday.AddDays(-29);
        if (startDay < floorDay)
            startDay = floorDay;

        int totalPenaltyDelta = 0;
        int totalBonusDelta = 0;
        int daysProcessed = 0;

        for (DateOnly day = startDay; day <= yesterday; day = day.AddDays(1))
        {
            daysProcessed++;
            string dateKey = RpgEngine.ToDateKey(day);

            var mandatoryHabits = (data.Habits ?? [])
                .Where(h => !h.IsArchived && h.IsDueOn(day))
                .ToList();

            int missedHabits = 0;
            foreach (var habit in mandatoryHabits)
            {
                if (!RpgEngine.IsHabitFullyCompletedOn(data, habit, day))
                {
                    missedHabits++;
                    int applied = ApplyEloDelta(data, MissedHabitPenalty, $"Kaçırılan alışkanlık: {habit.Title} ({day:dd.MM})", day);
                    totalPenaltyDelta += applied;
                }
            }

            bool hasMissedCourse = (data.AttendanceRecords ?? [])
                .Any(r => string.Equals(r.DateKey, dateKey, StringComparison.Ordinal) && r.Status == AttendanceStatus.Missed);

            bool hasAnyPositiveActivity =
                (data.Tasks ?? []).Any(t => t.Kind != EntryKind.Reminder && t.DateKey == dateKey && RpgEngine.GetTaskEarnedPoints(t) > 0) ||
                (data.HabitCompletionsByDate != null && data.HabitCompletionsByDate.TryGetValue(dateKey, out var hMap) && hMap.Values.Any(v => v > 0)) ||
                (data.AttendanceRecords ?? []).Any(r => r.DateKey == dateKey && r.Status == AttendanceStatus.Attended) ||
                PomodoroService.GetUnifiedPomodoroEntries(data).Any(p => DateOnly.FromDateTime(p.CompletedAt) == day);

            if (missedHabits > 0 || hasMissedCourse)
            {
                data.DailyMatchResults[dateKey] = "L";
            }
            else if (mandatoryHabits.Count > 0 || hasAnyPositiveActivity)
            {
                data.DailyMatchResults[dateKey] = "W";
                int winStreak = GetConsecutiveWinStreakUpTo(data, day);
                if (winStreak >= WinStreakThreshold)
                {
                    int bonus = ApplyEloDelta(data, WinStreakBonusElo, $"Win Streak Bonusu ({winStreak}W)", day);
                    totalBonusDelta += bonus;
                }
            }
        }

        data.LastEloPenaltyCheckDate = RpgEngine.ToDateKey(yesterday);
        return (true, totalPenaltyDelta, totalBonusDelta, daysProcessed);
    }

    /// <summary>
    /// Computes active consecutive Win streak ending on the latest recorded day (including live today if already W).
    /// </summary>
    public static int GetCurrentWinStreak(AppData data, DateOnly? todayOverride = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        string todayResult = EvaluateLiveDayResult(data, today);
        if (todayResult == "L")
            return 0;

        int streak = todayResult == "W" ? 1 : 0;
        DateOnly cursor = today.AddDays(-1);
        while (TryGetRecordedOrEvaluatedResult(data, cursor, out string res) && res == "W")
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }
        return streak;
    }

    /// <summary>
    /// Returns the last N days (chronological oldest -> newest) of FACEIT W/L form entries.
    /// </summary>
    public static List<DailyFormEntry> GetRecentForm(AppData data, DateOnly today, int count = 10)
    {
        var list = new List<DailyFormEntry>(count);
        for (int i = count - 1; i >= 0; i--)
        {
            DateOnly d = today.AddDays(-i);
            string key = RpgEngine.ToDateKey(d);
            string result;
            if (d == today)
            {
                result = EvaluateLiveDayResult(data, today);
            }
            else if (data.DailyMatchResults != null && data.DailyMatchResults.TryGetValue(key, out string? saved) && (saved == "W" || saved == "L"))
            {
                result = saved;
            }
            else
            {
                result = EvaluateHistoricalFallbackResult(data, d);
            }
            list.Add(new DailyFormEntry(d, result));
        }
        return list;
    }

    private static int GetConsecutiveWinStreakUpTo(AppData data, DateOnly endDate)
    {
        int streak = 0;
        DateOnly cursor = endDate;
        while (data.DailyMatchResults != null &&
               data.DailyMatchResults.TryGetValue(RpgEngine.ToDateKey(cursor), out string? res) &&
               res == "W")
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }
        return streak;
    }

    private static bool TryGetRecordedOrEvaluatedResult(AppData data, DateOnly date, out string result)
    {
        string key = RpgEngine.ToDateKey(date);
        if (data.DailyMatchResults != null && data.DailyMatchResults.TryGetValue(key, out string? saved) && (saved == "W" || saved == "L"))
        {
            result = saved;
            return true;
        }
        result = EvaluateHistoricalFallbackResult(data, date);
        return result == "W" || result == "L";
    }

    private static string EvaluateLiveDayResult(AppData data, DateOnly today)
    {
        string key = RpgEngine.ToDateKey(today);
        bool hasMissedCourse = (data.AttendanceRecords ?? [])
            .Any(r => r.DateKey == key && r.Status == AttendanceStatus.Missed);
        if (hasMissedCourse) return "L";

        var mandatoryHabits = (data.Habits ?? []).Where(h => !h.IsArchived && h.IsDueOn(today)).ToList();
        if (mandatoryHabits.Count > 0)
        {
            return mandatoryHabits.All(h => RpgEngine.IsHabitFullyCompletedOn(data, h, today)) ? "W" : "-";
        }

        bool hasActivity =
            (data.Tasks ?? []).Any(t => t.Kind != EntryKind.Reminder && t.DateKey == key && RpgEngine.GetTaskEarnedPoints(t) > 0) ||
            (data.AttendanceRecords ?? []).Any(r => r.DateKey == key && r.Status == AttendanceStatus.Attended) ||
            PomodoroService.GetUnifiedPomodoroEntries(data).Any(p => DateOnly.FromDateTime(p.CompletedAt) == today);
        return hasActivity ? "W" : "-";
    }

    private static string EvaluateHistoricalFallbackResult(AppData data, DateOnly day)
    {
        string key = RpgEngine.ToDateKey(day);
        bool hasMissedCourse = (data.AttendanceRecords ?? [])
            .Any(r => r.DateKey == key && r.Status == AttendanceStatus.Missed);
        if (hasMissedCourse) return "L";

        bool hasActivity =
            (data.Tasks ?? []).Any(t => t.Kind != EntryKind.Reminder && t.DateKey == key && RpgEngine.GetTaskEarnedPoints(t) > 0) ||
            (data.HabitCompletionsByDate != null && data.HabitCompletionsByDate.TryGetValue(key, out var hMap) && hMap.Values.Any(v => v > 0)) ||
            (data.AttendanceRecords ?? []).Any(r => r.DateKey == key && r.Status == AttendanceStatus.Attended) ||
            PomodoroService.GetUnifiedPomodoroEntries(data).Any(p => DateOnly.FromDateTime(p.CompletedAt) == day);
        return hasActivity ? "W" : "-";
    }
}
