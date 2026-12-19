using System.Globalization;
using RotaElo.Models;

namespace RotaElo.Services;

public enum PomodoroPhase
{
    Focus = 0,
    Break = 1
}

public record PomodoroTickResult(
    bool PhaseCompleted,
    PomodoroPhase CompletedPhase,
    int XpAwarded,
    bool WeeklyBonusAwarded = false,
    int WeeklyBonusElo = 0);

/// <summary>
/// UI-independent Pomodoro state machine (default 45 min focus / 15 min break, +25 ELO on full focus completion),
/// weekly focus analytics (Mon-Sun), and one-time weekly goal bonus (+100 ELO).
/// Zero ELO is awarded if reset/aborted mid-session.
/// </summary>
public class PomodoroService
{
    public const int DefaultWeeklyGoalSessions = 10;
    public const int WeeklyGoalBonusElo = 100;

    private static readonly string[] TurkishShortDays = ["Pzt", "Sal", "Çar", "Per", "Cum", "Cmt", "Paz"];

    public int FocusMinutes { get; private set; } = 45;
    public int BreakMinutes { get; private set; } = 15;
    public int XpReward { get; private set; } = 25;

    public PomodoroPhase CurrentPhase { get; private set; } = PomodoroPhase.Focus;
    public int TotalPhaseSeconds { get; private set; } = 45 * 60;
    public int RemainingSeconds { get; private set; } = 45 * 60;
    public bool IsRunning { get; private set; }
    public string SessionLabel { get; set; } = string.Empty;

    public double ProgressRatio =>
        TotalPhaseSeconds > 0
            ? Math.Clamp((TotalPhaseSeconds - RemainingSeconds) * 1.0 / TotalPhaseSeconds, 0.0, 1.0)
            : 0.0;

    public string FormattedRemaining
    {
        get
        {
            int secs = Math.Max(0, RemainingSeconds);
            int m = secs / 60;
            int s = secs % 60;
            return $"{m:D2}:{s:D2}";
        }
    }

    public static string GetIsoWeekKey(DateOnly date)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        int year = ISOWeek.GetYear(dt);
        int week = ISOWeek.GetWeekOfYear(dt);
        return $"{year:D4}-W{week:D2}";
    }

    public static int ClampWeeklyGoal(int goal) => Math.Clamp(goal <= 0 ? DefaultWeeklyGoalSessions : goal, 1, 100);

    public static string FormatDurationTr(int totalMinutes)
    {
        int mins = Math.Max(0, totalMinutes);
        if (mins < 60) return $"{mins}dk";
        int h = mins / 60;
        int rem = mins % 60;
        return rem == 0 ? $"{h}s" : $"{h}s {rem}dk";
    }

    /// <summary>
    /// Returns deduplicated completed Pomodoro sessions combining PomodoroHistory and legacy PomodoroSessions.
    /// </summary>
    public static List<PomodoroHistoryEntry> GetUnifiedPomodoroEntries(AppData data)
    {
        var result = new List<PomodoroHistoryEntry>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        if (data.PomodoroHistory != null)
        {
            foreach (var h in data.PomodoroHistory)
            {
                if (h == null) continue;
                if (!string.IsNullOrEmpty(h.Id))
                    seenIds.Add(h.Id);
                result.Add(h);
            }
        }

        if (data.PomodoroSessions != null)
        {
            foreach (var s in data.PomodoroSessions)
            {
                if (s == null) continue;
                if (!string.IsNullOrEmpty(s.Id) && !seenIds.Add(s.Id))
                    continue;

                DateTime completedAt = s.CompletedAt;
                if (!string.IsNullOrWhiteSpace(s.DateKey))
                {
                    DateOnly parsed = RpgEngine.ParseDateKey(s.DateKey);
                    if (DateOnly.FromDateTime(completedAt) != parsed)
                        completedAt = parsed.ToDateTime(TimeOnly.FromDateTime(completedAt));
                }

                result.Add(new PomodoroHistoryEntry
                {
                    Id = s.Id,
                    CompletedAt = completedAt,
                    DurationMinutes = Math.Max(1, s.FocusMinutes),
                    EloEarned = Math.Max(0, s.XpAwarded),
                    Label = string.IsNullOrWhiteSpace(s.Label) ? null : s.Label
                });
            }
        }

        return result;
    }

    /// <summary>
    /// Computes Mon-Sun weekly Pomodoro focus stats, per-day bars, and bonus status.
    /// </summary>
    public static WeeklyPomodoroStats CalculateWeeklyStats(AppData data, DateOnly today)
    {
        DateOnly monday = TimetableService.GetMondayOfWeek(today);
        DateOnly sunday = monday.AddDays(6);
        string isoWeek = GetIsoWeekKey(today);
        int goal = ClampWeeklyGoal(data.WeeklyPomodoroGoalSessions);

        var entries = GetUnifiedPomodoroEntries(data);
        var weekEntries = entries
            .Where(e =>
            {
                DateOnly d = DateOnly.FromDateTime(e.CompletedAt);
                return d >= monday && d <= sunday;
            })
            .ToList();

        var dailyStats = new List<DailyPomodoroStat>(7);
        for (int i = 0; i < 7; i++)
        {
            DateOnly day = monday.AddDays(i);
            var dayItems = weekEntries.Where(e => DateOnly.FromDateTime(e.CompletedAt) == day).ToList();
            dailyStats.Add(new DailyPomodoroStat(
                Date: day,
                ShortDayName: TurkishShortDays[i],
                SessionCount: dayItems.Count,
                TotalMinutes: dayItems.Sum(e => Math.Max(0, e.DurationMinutes)),
                EloEarned: dayItems.Sum(e => Math.Max(0, e.EloEarned))
            ));
        }

        int completedSessions = weekEntries.Count;
        int totalMinutes = weekEntries.Sum(e => Math.Max(0, e.DurationMinutes));
        int sessionElo = weekEntries.Sum(e => Math.Max(0, e.EloEarned));
        bool bonusAwarded = (data.AwardedWeeklyPomodoroBonusWeeks ?? [])
            .Any(w => string.Equals(w, isoWeek, StringComparison.OrdinalIgnoreCase));
        int bonusElo = bonusAwarded ? WeeklyGoalBonusElo : 0;

        return new WeeklyPomodoroStats(
            WeekMonday: monday,
            WeekSunday: sunday,
            IsoWeekKey: isoWeek,
            GoalSessions: goal,
            CompletedSessions: completedSessions,
            TotalMinutes: totalMinutes,
            SessionElo: sessionElo,
            BonusElo: bonusElo,
            TotalElo: sessionElo + bonusElo,
            WeeklyBonusAwarded: bonusAwarded,
            DailyStats: dailyStats
        );
    }

    /// <summary>
    /// Checks whether the current ISO week reached WeeklyPomodoroGoalSessions and grants +100 Bonus ELO once per week.
    /// </summary>
    public static (bool Awarded, int BonusElo) CheckAndAwardWeeklyGoalBonus(AppData data, DateOnly today)
    {
        data.AwardedWeeklyPomodoroBonusWeeks ??= [];
        string isoWeek = GetIsoWeekKey(today);

        if (data.AwardedWeeklyPomodoroBonusWeeks.Any(w => string.Equals(w, isoWeek, StringComparison.OrdinalIgnoreCase)))
            return (false, 0);

        var stats = CalculateWeeklyStats(data, today);
        if (stats.CompletedSessions < stats.GoalSessions)
            return (false, 0);

        data.AwardedWeeklyPomodoroBonusWeeks.Add(isoWeek);
        EloService.ApplyEloDelta(data, WeeklyGoalBonusElo, "Haftalık Pomodoro Hedefi", today);
        return (true, WeeklyGoalBonusElo);
    }

    public void LoadFromSettings(PomodoroSettings settings)
    {
        Configure(settings.FocusMinutes, settings.BreakMinutes, settings.XpReward, resetTimer: !IsRunning);
    }

    public void Configure(int focusMinutes, int breakMinutes, int xpReward, bool resetTimer = true)
    {
        FocusMinutes = Math.Clamp(focusMinutes, 1, 180);
        BreakMinutes = Math.Clamp(breakMinutes, 1, 60);
        XpReward = RpgEngine.ClampPoints(xpReward);

        if (resetTimer)
        {
            IsRunning = false;
            TotalPhaseSeconds = (CurrentPhase == PomodoroPhase.Focus ? FocusMinutes : BreakMinutes) * 60;
            RemainingSeconds = TotalPhaseSeconds;
        }
    }

    public void ApplyPreset(int focusMinutes, int breakMinutes)
    {
        CurrentPhase = PomodoroPhase.Focus;
        Configure(focusMinutes, breakMinutes, XpReward, resetTimer: true);
    }

    public void Start() => IsRunning = true;

    public void Pause() => IsRunning = false;

    public void ToggleStartPause() => IsRunning = !IsRunning;

    /// <summary>
    /// Resets the active phase without granting any ELO.
    /// </summary>
    public void ResetCurrentPhase()
    {
        IsRunning = false;
        TotalPhaseSeconds = (CurrentPhase == PomodoroPhase.Focus ? FocusMinutes : BreakMinutes) * 60;
        RemainingSeconds = TotalPhaseSeconds;
    }

    /// <summary>
    /// Manually switches between Focus and Break without granting ELO.
    /// </summary>
    public void SwitchPhase()
    {
        IsRunning = false;
        CurrentPhase = CurrentPhase == PomodoroPhase.Focus ? PomodoroPhase.Break : PomodoroPhase.Focus;
        TotalPhaseSeconds = (CurrentPhase == PomodoroPhase.Focus ? FocusMinutes : BreakMinutes) * 60;
        RemainingSeconds = TotalPhaseSeconds;
    }

    /// <summary>
    /// Applies a remote Pomodoro state received from Supabase Realtime / iPhone PWA cleanly
    /// without awarding duplicate ELO or resetting custom phase lengths.
    /// </summary>
    public void ApplyRemoteState(
        string? remoteState,
        DateTimeOffset? endAtUtc,
        int? remainingSecHint,
        string? remoteLabel,
        DateTimeOffset? utcNowOverride = null)
    {
        string state = (remoteState ?? "idle").Trim().ToLowerInvariant();
        DateTimeOffset now = utcNowOverride ?? DateTimeOffset.UtcNow;

        if (!string.IsNullOrWhiteSpace(remoteLabel))
        {
            string trimmed = remoteLabel.Trim();
            string defaultPair = $"{FocusMinutes}/{BreakMinutes}";
            SessionLabel = string.Equals(trimmed, defaultPair, StringComparison.Ordinal) ? string.Empty : trimmed;
        }

        int basePhaseSec = Math.Max(60, (CurrentPhase == PomodoroPhase.Focus ? FocusMinutes : BreakMinutes) * 60);

        if (state == "running")
        {
            int rem = endAtUtc.HasValue
                ? Math.Max(0, (int)Math.Round((endAtUtc.Value - now).TotalSeconds))
                : Math.Max(0, remainingSecHint ?? RemainingSeconds);

            if (rem <= 0)
            {
                IsRunning = false;
                TotalPhaseSeconds = basePhaseSec;
                RemainingSeconds = basePhaseSec;
                return;
            }

            TotalPhaseSeconds = Math.Max(basePhaseSec, rem);
            RemainingSeconds = rem;
            IsRunning = true;
            return;
        }

        if (state == "paused")
        {
            int rem = remainingSecHint.HasValue && remainingSecHint.Value > 0
                ? remainingSecHint.Value
                : (endAtUtc.HasValue ? Math.Max(1, (int)Math.Round((endAtUtc.Value - now).TotalSeconds)) : RemainingSeconds);

            TotalPhaseSeconds = Math.Max(basePhaseSec, rem + 1);
            RemainingSeconds = Math.Clamp(rem, 1, TotalPhaseSeconds - 1);
            IsRunning = false;
            return;
        }

        // idle
        IsRunning = false;
        TotalPhaseSeconds = basePhaseSec;
        RemainingSeconds = basePhaseSec;
    }

    /// <summary>
    /// Advances the timer by 1 second (or custom delta for deterministic testing).
    /// Awards ELO, appends PomodoroHistory, and triggers one-time weekly goal bonus (+100 ELO)
    /// strictly when a Focus phase reaches 0 naturally.
    /// </summary>
    public PomodoroTickResult Tick(AppData data, int elapsedSeconds = 1, DateOnly? todayOverride = null)
    {
        if (!IsRunning || elapsedSeconds <= 0)
            return new PomodoroTickResult(false, CurrentPhase, 0);

        RemainingSeconds = Math.Max(0, RemainingSeconds - elapsedSeconds);
        if (RemainingSeconds > 0)
            return new PomodoroTickResult(false, CurrentPhase, 0);

        PomodoroPhase finished = CurrentPhase;
        IsRunning = false;
        int awarded = 0;
        bool weeklyBonusAwarded = false;
        int weeklyBonusElo = 0;

        if (finished == PomodoroPhase.Focus)
        {
            DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
            DateTime completedAt = todayOverride.HasValue
                ? today.ToDateTime(TimeOnly.FromDateTime(DateTime.Now))
                : DateTime.Now;

            awarded = RpgEngine.ClampPoints(XpReward);
            string? cleanLabel = string.IsNullOrWhiteSpace(SessionLabel) ? null : SessionLabel.Trim();
            string recordId = Guid.NewGuid().ToString("N");

            data.PomodoroHistory ??= [];
            data.PomodoroHistory.Add(new PomodoroHistoryEntry
            {
                Id = recordId,
                CompletedAt = completedAt,
                DurationMinutes = FocusMinutes,
                EloEarned = awarded,
                Label = cleanLabel
            });

            // Keep legacy PomodoroSessions synchronized with the same Id (deduplicated everywhere)
            data.PomodoroSessions ??= [];
            data.PomodoroSessions.Add(new PomodoroSessionRecord
            {
                Id = recordId,
                DateKey = RpgEngine.ToDateKey(today),
                Label = cleanLabel ?? "Odak Seansı",
                FocusMinutes = FocusMinutes,
                XpAwarded = awarded,
                CompletedAt = completedAt
            });

            string eloReason = string.IsNullOrWhiteSpace(cleanLabel)
                ? $"Pomodoro ({FocusMinutes} dk)"
                : $"Pomodoro: {cleanLabel} ({FocusMinutes} dk)";
            EloService.ApplyEloDelta(data, awarded, eloReason, today);

            // Check one-time weekly focus goal bonus (+100 ELO)
            var bonusResult = CheckAndAwardWeeklyGoalBonus(data, today);
            weeklyBonusAwarded = bonusResult.Awarded;
            weeklyBonusElo = bonusResult.BonusElo;

            CurrentPhase = PomodoroPhase.Break;
            TotalPhaseSeconds = BreakMinutes * 60;
            RemainingSeconds = TotalPhaseSeconds;
        }
        else
        {
            CurrentPhase = PomodoroPhase.Focus;
            TotalPhaseSeconds = FocusMinutes * 60;
            RemainingSeconds = TotalPhaseSeconds;
        }

        return new PomodoroTickResult(true, finished, awarded, weeklyBonusAwarded, weeklyBonusElo);
    }
}
