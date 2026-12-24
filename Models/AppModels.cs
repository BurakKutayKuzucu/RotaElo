namespace RotaElo.Models;

public enum TaskPriority
{
    Low = 0,
    Medium = 1,
    High = 2
}

public enum WidgetPinMode
{
    DesktopPinned = 0,
    Normal = 1,
    AlwaysOnTop = 2
}

public enum CheckStatus
{
    Pending = 0,
    Done = 1,
    NotDone = 2
}

public enum AttendanceStatus
{
    Pending = 0,
    Attended = 1,
    Missed = 2
}

public enum AddictionTrackerType
{
    Counter = 0,
    CleanStreak = 1,
    Duration = 2
}

public enum AddictionDayStatus
{
    Pending = 0,
    Clean = 1,
    Broken = 2
}

public enum MailSourceType
{
    GmailImap = 0,
    PowerAutomateJson = 1
}

public enum EntryKind
{
    Task = 0,       // Görev (To-Do): CheckBox + XP + counts in daily denominator
    Reminder = 1,   // Anımsatıcı (Event): No CheckBox, no XP, never affects % or streak
    BonusEvent = 2  // Opsiyonel Bonus (+50 XP): Optional side quest, excluded from denominator if incomplete
}

public enum HabitRecurrenceType
{
    Daily = 0,        // Her gün
    EveryNDays = 1,   // Her X günde bir
    SpecificDays = 2  // Haftanın belirli günleri
}

public class ScheduledTask
{
    private int _targetCount = 1;
    private int _completedCount;
    private bool _hasExplicitCompletedCount;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DateKey { get; set; } = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string ColorHex { get; set; } = string.Empty;
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public int Points { get; set; } = 50;

    /// <summary>
    /// Daily target repetitions (default 1, range 1..20). Backward-compatible with legacy data.json.
    /// </summary>
    public int TargetCount
    {
        get => _targetCount;
        set
        {
            _targetCount = Math.Clamp(value, 1, 20);
            if (_completedCount > _targetCount)
                _completedCount = _targetCount;
        }
    }

    /// <summary>
    /// Number of completed steps for this task (0..TargetCount).
    /// </summary>
    public int CompletedCount
    {
        get => _completedCount;
        set
        {
            _hasExplicitCompletedCount = true;
            _completedCount = Math.Clamp(value, 0, Math.Max(1, _targetCount));
        }
    }

    /// <summary>
    /// True when CompletedCount >= TargetCount. Preserves backward-compatible JSON deserialization
    /// for legacy entries that only stored IsCompleted = true/false.
    /// </summary>
    public bool IsCompleted
    {
        get => _completedCount >= Math.Max(1, _targetCount);
        set
        {
            if (value)
            {
                _completedCount = Math.Max(1, _targetCount);
            }
            else if (!_hasExplicitCompletedCount || _completedCount >= Math.Max(1, _targetCount))
            {
                _completedCount = 0;
            }
        }
    }

    public EntryKind Kind { get; set; } = EntryKind.Task;
    public bool IsOptionalBonus { get; set; }
    public string Source { get; set; } = "Manual"; // "Manual" | "OutlookAI"
    public string? ExternalMessageId { get; set; }
    public string? GoogleEventId { get; set; }
    public string? GoogleTaskId { get; set; }
    public string? Summary { get; set; }
    public string? StartTime { get; set; }    // "HH:mm"
    public string? EndTime { get; set; }      // "HH:mm"
    public string? Location { get; set; }     // e.g. "A116", "Online"
    public string? Description { get; set; }  // Optional detailed notes
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? CompletedAt { get; set; }
}

public class DailyHabit
{
    private int _targetCount = 1;
    private int _completedCount;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public int Points { get; set; } = 40;
    public string CreatedDateKey { get; set; } = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    public bool IsArchived { get; set; }

    /// <summary>
    /// Daily target repetitions (default 1, range 1..20). Backward-compatible with legacy data.json.
    /// </summary>
    public int TargetCount
    {
        get => _targetCount;
        set
        {
            _targetCount = Math.Clamp(value, 1, 20);
            if (_completedCount > _targetCount)
                _completedCount = _targetCount;
        }
    }

    /// <summary>
    /// Today's completed step count (0..TargetCount). Automatically resets to 0 on a new day.
    /// </summary>
    public int CompletedCount
    {
        get => _completedCount;
        set => _completedCount = Math.Clamp(value, 0, Math.Max(1, _targetCount));
    }

    /// <summary>
    /// Tracks which date CompletedCount belongs to, enabling automatic midnight/daily reset.
    /// </summary>
    public string? LastCompletedDateKey { get; set; }

    /// <summary>
    /// True when today's CompletedCount >= TargetCount.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCompleted => _completedCount >= Math.Max(1, _targetCount);

    // Flexible recurrence fields (backward-compatible defaults -> Daily)
    public HabitRecurrenceType RecurrenceType { get; set; } = HabitRecurrenceType.Daily;
    public int IntervalDays { get; set; } = 1;
    public List<DayOfWeek> DaysOfWeek { get; set; } = [];
    public string? StartDateKey { get; set; }

    public DateOnly GetEffectiveStartDate()
    {
        if (!string.IsNullOrWhiteSpace(StartDateKey) &&
            DateOnly.TryParseExact(StartDateKey.Trim(), "yyyy-MM-dd", out var start))
            return start;

        if (DateOnly.TryParseExact(CreatedDateKey, "yyyy-MM-dd", out var created))
            return created;

        return DateOnly.FromDateTime(DateTime.Today);
    }

    public bool IsDueOn(DateOnly date)
    {
        DateOnly start = GetEffectiveStartDate();
        if (date < start) return false;

        return RecurrenceType switch
        {
            HabitRecurrenceType.EveryNDays => (date.DayNumber - start.DayNumber) % Math.Max(1, IntervalDays) == 0,
            HabitRecurrenceType.SpecificDays => DaysOfWeek != null && DaysOfWeek.Count > 0 && DaysOfWeek.Contains(date.DayOfWeek),
            _ => true
        };
    }

    public string GetRecurrenceLabel()
    {
        return RecurrenceType switch
        {
            HabitRecurrenceType.EveryNDays => Math.Max(1, IntervalDays) <= 1
                ? "Her gün"
                : $"Her {Math.Max(1, IntervalDays)} günde bir",
            HabitRecurrenceType.SpecificDays => FormatDaysOfWeek(DaysOfWeek),
            _ => "Her gün"
        };
    }

    private static string FormatDaysOfWeek(List<DayOfWeek>? days)
    {
        if (days == null || days.Count == 0) return "Belirli günler";
        var ordered = new[]
        {
            (DayOfWeek.Monday, "Pzt"),
            (DayOfWeek.Tuesday, "Sal"),
            (DayOfWeek.Wednesday, "Çar"),
            (DayOfWeek.Thursday, "Per"),
            (DayOfWeek.Friday, "Cum"),
            (DayOfWeek.Saturday, "Cmt"),
            (DayOfWeek.Sunday, "Paz")
        };
        var labels = ordered.Where(x => days.Contains(x.Item1)).Select(x => x.Item2).ToList();
        return labels.Count == 7 ? "Her gün" : string.Join(" · ", labels);
    }
}

public class RoadmapItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#8B5CF6";
    public int Points { get; set; } = 50;
    public CheckStatus Status { get; set; } = CheckStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? CompletedAt { get; set; }
}

public class RoadmapTab
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "EE Yol Haritası";
    public string Icon { get; set; } = "⚡";
    public List<RoadmapItem> Items { get; set; } = [];
}

public class PendingMailItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ExternalMessageId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string DateKey { get; set; } = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    public string Classification { get; set; } = "Genel"; // Sınav | Ödev | Lab | Event | Genel
    public EntryKind Kind { get; set; } = EntryKind.Task; // Task (To Do) | Reminder (Event) | BonusEvent (Event +50 XP)
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public int SuggestedXp { get; set; } = 50;
    public string ColorHex { get; set; } = "#3B82F6";
    public bool IsOptionalBonus { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
    public string? Location { get; set; }
    public string? Description { get; set; }
    public string Sender { get; set; } = string.Empty;
    public DateTime ReceivedAt { get; set; } = DateTime.Now;
}

public class MailAutomationSettings
{
    public MailSourceType SourceType { get; set; } = MailSourceType.GmailImap;
    public string GmailAddress { get; set; } = string.Empty;
    public string ImapLabel { get; set; } = "Okul";
    public string GeminiModel { get; set; } = "gemini-3.5-flash-lite";
    public string AiProvider { get; set; } = "gemini"; // gemini | openai | groq | deepseek | custom
    public string AiCustomBaseUrl { get; set; } = string.Empty;
    public string AiCustomModel { get; set; } = string.Empty;
    public bool EnableLocalFastPath { get; set; } = true;
    public string PowerAutomateFeedPath { get; set; } = string.Empty;
    public string NotifyToEmail { get; set; } = string.Empty;
    public string DailySummaryTime { get; set; } = "08:30";
    public bool AutoAddToCalendar { get; set; } = false;
    public bool EnableDailySummaryEmail { get; set; } = false;
    public string? LastSummarySentDateKey { get; set; }
    public DateTime? LastSyncAt { get; set; }
    public HashSet<string> ProcessedMessageIds { get; set; } = [];
}

public class UserSettings
{
    public WidgetPinMode PinMode { get; set; } = WidgetPinMode.DesktopPinned;
    public bool IsCompactMode { get; set; } = false;
    public bool UseDarkTheme { get; set; } = true;
    public double BackgroundOpacity { get; set; } = 1.0;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double ExpandedWidth { get; set; } = 960;
    public double ExpandedHeight { get; set; } = 660;
    public double CompactWidth { get; set; } = 385;
    public double CompactHeight { get; set; } = 540;
    public bool StartWithWindows { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = false;

    // Optional profile customization & setup wizard state (backward-compatible defaults)
    public string DisplayName { get; set; } = string.Empty;
    public string ProfileSubtitle { get; set; } = string.Empty;
    public string StatusNote { get; set; } = string.Empty;
    public string CustomAvatarPath { get; set; } = string.Empty;
    public bool HasDismissedSetupWizard { get; set; } = false;
    public double? CalendarPanelWidth { get; set; }

    // ESP-32S USB Digital ID Card Bridge settings (backward-compatible)
    public bool DigitalIdEnabled { get; set; } = false;
    public string DigitalIdComPort { get; set; } = string.Empty;
    public string DigitalIdIdleGifId { get; set; } = "gengar";

    // Supabase Realtime & iPhone PWA bidirectional sync toggle (URL/Key stay in DPAPI or .env, never in data.json)
    public bool SupabaseSyncEnabled { get; set; } = true;
}

public class CourseSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CourseCode { get; set; } = string.Empty;
    public string Room { get; set; } = string.Empty;
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Monday;
    public string StartTime { get; set; } = "09:00"; // "HH:mm"
    public string EndTime { get; set; } = "10:00";   // "HH:mm"
    public string ColorHex { get; set; } = "#8B5CF6";
    public int XpReward { get; set; } = 25;
    public bool IsBiWeekly { get; set; } = false;
    public DateTime? BiWeeklyAnchorDate { get; set; }

    public bool IsActiveInWeek(DateOnly weekDate)
    {
        if (!IsBiWeekly || BiWeeklyAnchorDate == null)
            return true;

        DateOnly anchorMonday = GetMonday(DateOnly.FromDateTime(BiWeeklyAnchorDate.Value));
        DateOnly targetMonday = GetMonday(weekDate);
        int weeksDiff = (targetMonday.DayNumber - anchorMonday.DayNumber) / 7;
        return Math.Abs(weeksDiff) % 2 == 0;
    }

    private static DateOnly GetMonday(DateOnly d)
    {
        int offset = ((int)d.DayOfWeek + 6) % 7;
        return d.AddDays(-offset);
    }
}

public class AttendanceRecord
{
    public string DateKey { get; set; } = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    public string SessionId { get; set; } = string.Empty;
    public AttendanceStatus Status { get; set; } = AttendanceStatus.Pending;
    public int XpAwarded { get; set; }
}

public class PomodoroSettings
{
    public int FocusMinutes { get; set; } = 45;
    public int BreakMinutes { get; set; } = 15;
    public int XpReward { get; set; } = 25;
    public string SoundPath { get; set; } = string.Empty;
    public bool IsMuted { get; set; } = false;
}

public class PomodoroSessionRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DateKey { get; set; } = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    public string Label { get; set; } = string.Empty;
    public int FocusMinutes { get; set; } = 45;
    public int XpAwarded { get; set; } = 25;
    public DateTime CompletedAt { get; set; } = DateTime.Now;
}

public class PomodoroHistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CompletedAt { get; set; } = DateTime.Now;
    public int DurationMinutes { get; set; } = 45;
    public int EloEarned { get; set; } = 25;
    public string? Label { get; set; }
}

public class AddictionItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public AddictionTrackerType TrackerType { get; set; } = AddictionTrackerType.Counter;
    public string UnitName { get; set; } = "Adet";
    public int UnitsPerPack { get; set; } = 1;
    public decimal UnitPriceTl { get; set; } = 0m;
    public int DailyLimit { get; set; } = 0;
    public int CleanEloReward { get; set; } = 15;
    public int PenaltyElo { get; set; } = 20;
    public string ColorHex { get; set; } = "#8B5CF6";
    public bool IsArchived { get; set; } = false;
    public string BuiltInKey { get; set; } = string.Empty;

    public decimal PackPriceTl => Math.Max(1, UnitsPerPack) * Math.Max(0m, UnitPriceTl);
}

public class AddictionDailyLog
{
    public string DateKey { get; set; } = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    public string ItemId { get; set; } = string.Empty;
    public int Value { get; set; } = 0;
    public AddictionDayStatus Status { get; set; } = AddictionDayStatus.Pending;
    public int EloDeltaApplied { get; set; } = 0;
}

public record WeeklyAddictionSummary(
    DateOnly WeekMonday,
    DateOnly WeekSunday,
    int SmokingTotalUnits,
    double SmokingTotalPacks,
    decimal SmokingTotalCostTl,
    decimal SmokingPackPriceTl,
    int AlcoholTotalUnits,
    decimal AlcoholTotalCostTl,
    int AlcoholCleanStreak,
    int AverageDailyScreenMinutes,
    int ScreenDailyLimitMinutes,
    int SelfControlCurrentStreak,
    int SelfControlBestStreak
);

public record AddictionMatrixCell(
    DateOnly Date,
    string ShortDayName,
    AddictionDayStatus Status,
    int Value,
    bool HasRecord,
    string ShortText,
    string TooltipText,
    int EloDeltaApplied
);

public record AddictionMatrixRow(
    string ItemId,
    string Name,
    AddictionTrackerType TrackerType,
    string ColorHex,
    List<AddictionMatrixCell> Days
);

public record AddictionPeriodSummary(
    bool IsMonth,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    int PeriodDayCount,
    int SmokingTotalUnits,
    double SmokingTotalPacks,
    decimal SmokingTotalCostTl,
    decimal SmokingPackPriceTl,
    int SmokingCleanDays,
    int AlcoholTotalUnits,
    decimal AlcoholTotalCostTl,
    int AlcoholCleanStreak,
    int SelfControlTotalCount,
    int SelfControlCleanDays,
    int SelfControlCurrentStreak,
    int SelfControlBestStreak,
    int AverageDailyScreenMinutes,
    int TotalScreenMinutes,
    int ScreenDailyLimitMinutes,
    int ScreenUnderLimitDays,
    decimal TotalPeriodSpendTl,
    int TotalPeriodNetElo,
    List<AddictionMatrixRow> WeeklyMatrixRows
);

public record DailyPomodoroStat(
    DateOnly Date,
    string ShortDayName,
    int SessionCount,
    int TotalMinutes,
    int EloEarned
);

public record WeeklyPomodoroStats(
    DateOnly WeekMonday,
    DateOnly WeekSunday,
    string IsoWeekKey,
    int GoalSessions,
    int CompletedSessions,
    int TotalMinutes,
    int SessionElo,
    int BonusElo,
    int TotalElo,
    bool WeeklyBonusAwarded,
    List<DailyPomodoroStat> DailyStats
);

public class AppData
{
    public List<ScheduledTask> Tasks { get; set; } = [];
    public List<DailyHabit> Habits { get; set; } = [];

    /// <summary>
    /// Maps DateKey ("yyyy-MM-dd") -> (HabitId -> EarnedPoints snapshot) for habits with at least 1 completed step.
    /// </summary>
    public Dictionary<string, Dictionary<string, int>> HabitCompletionsByDate { get; set; } = [];

    /// <summary>
    /// Maps DateKey ("yyyy-MM-dd") -> (HabitId -> CompletedCount) for multi-step daily habits (backward-compatible).
    /// </summary>
    public Dictionary<string, Dictionary<string, int>> HabitCountsByDate { get; set; } = [];

    /// <summary>
    /// Maps DateKey ("yyyy-MM-dd") -> Set of HabitIds completed as optional Bonus on an off/rest day.
    /// </summary>
    public Dictionary<string, HashSet<string>> HabitBonusByDate { get; set; } = [];

    /// <summary>
    /// Maps DateKey ("yyyy-MM-dd") -> Set of HabitIds explicitly marked 'Yapmadım'.
    /// </summary>
    public Dictionary<string, HashSet<string>> HabitMissedByDate { get; set; } = [];

    /// <summary>
    /// Top-level custom checklist/roadmap tabs (e.g. EE Yol Haritası).
    /// </summary>
    public List<RoadmapTab> RoadmapTabs { get; set; } = [];

    /// <summary>
    /// AI-captured upcoming academic tasks & optional bonus events awaiting user approval.
    /// </summary>
    public List<PendingMailItem> PendingMailItems { get; set; } = [];

    public MailAutomationSettings MailSettings { get; set; } = new();
    public GoogleSyncSettings GoogleSettings { get; set; } = new();
    public Dictionary<string, Dictionary<string, string>> HabitGoogleTaskIdsByDate { get; set; } = [];
    public List<CourseSession> CourseSessions { get; set; } = [];
    public List<AttendanceRecord> AttendanceRecords { get; set; } = [];
    public bool TimetableSeeded { get; set; } = false;
    public PomodoroSettings PomodoroSettings { get; set; } = new();
    public List<PomodoroSessionRecord> PomodoroSessions { get; set; } = [];
    public List<PomodoroHistoryEntry> PomodoroHistory { get; set; } = [];
    public int WeeklyPomodoroGoalSessions { get; set; } = 10;
    public List<string> AwardedWeeklyPomodoroBonusWeeks { get; set; } = [];

    // Addictions & Limits Module (backward-compatible)
    public List<AddictionItem> AddictionItems { get; set; } = [];
    public List<AddictionDailyLog> AddictionLogs { get; set; } = [];
    public bool AddictionsSeeded { get; set; } = false;

    // FACEIT Elo System (Level 1-10, backward-compatible with legacy TotalXp migration)
    public int? CurrentElo { get; set; }
    public int PeakElo { get; set; } = 1000;
    public int LegacySeason0Xp { get; set; } = 0;
    public string? LastEloPenaltyCheckDate { get; set; }
    public List<EloHistoryEntry> EloHistory { get; set; } = [];
    public Dictionary<string, string> DailyMatchResults { get; set; } = [];

    public UserSettings Settings { get; set; } = new();
}

public class EloHistoryEntry
{
    public DateTime Date { get; set; } = DateTime.Now;
    public string DateKey { get; set; } = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    public int Delta { get; set; }
    public int NewElo { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public record EloLevelInfo(
    int Level,
    int Elo,
    int MinElo,
    int? NextLevelElo,
    int EloToNextLevel,
    double ProgressPercent,
    string ColorHex,
    string RankTitle
);

public record DailyFormEntry(
    DateOnly Date,
    string Result // "W", "L", or "-"
);

public class GoogleSyncLogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Direction { get; set; } = "PC → Google"; // "Telefon → PC" | "PC → Google"
    public string Title { get; set; } = string.Empty;
    public int XpAwarded { get; set; }
    public string Detail { get; set; } = string.Empty;
}

public class GoogleSyncSettings
{
    public bool IsConnected { get; set; } = false;
    public string ConnectedAccountEmail { get; set; } = string.Empty;
    public string CalendarId { get; set; } = string.Empty;
    public string CalendarName { get; set; } = "RotaElo";
    public string TaskListId { get; set; } = string.Empty;
    public string TaskListName { get; set; } = "RotaElo";
    public bool AutoSyncEnabled { get; set; } = true;
    public DateTime? LastSyncAt { get; set; }
    public HashSet<string> AwardedPhoneTaskIds { get; set; } = [];
    public List<GoogleSyncLogEntry> RecentSyncHistory { get; set; } = [];
}

public record RawEmailMessage(
    string MessageId,
    string Subject,
    string From,
    DateTime ReceivedAt,
    string BodyText
);

public record RpgProfile(
    int TotalXp,
    int Level,
    string RankTitle,
    string RankBadge,
    int XpIntoCurrentLevel,
    int XpRequiredForNextLevel,
    double LevelProgressPercent,
    int CurrentOverallStreak,
    int BestOverallStreak
);

public record DaySummary(
    DateOnly Date,
    int EarnedPoints,
    int PlannedPoints,
    int CompletedCount,
    int TotalCount,
    int CompletionPercent,
    int HeatLevel
);

public record HeatmapCell(
    DateOnly Date,
    int CompletionPercent,
    int EarnedPoints,
    int CompletedCount,
    int TotalCount,
    int HeatLevel
);

public record CategoryStat(
    string Label,
    string ColorHex,
    int TotalCount,
    int CompletedCount
);

public record HabitConsistencyStat(
    string HabitId,
    string Title,
    string RecurrenceLabel,
    int CurrentStreak,
    int BestStreak,
    int Last30DoneDays,
    int Last30DueDays,
    int ConsistencyPercent
);

public record AchievementBadge(
    string Icon,
    string Title,
    string Description,
    bool Unlocked
);

public record ProfileAnalytics(
    int WeekCompletedCount,
    int MonthCompletedCount,
    int TotalCompletedTasks,
    int TotalBonusCompleted,
    int TotalRoadmapDone,
    int TotalRoadmapItems,
    int AverageLast30DaysPercent,
    List<CategoryStat> CategoryBreakdown,
    List<HabitConsistencyStat> HabitReports,
    List<HeatmapCell> HeatmapCells,
    List<AchievementBadge> Badges
);
