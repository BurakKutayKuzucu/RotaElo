using System.Globalization;
using RotaElo.Models;

namespace RotaElo.Services;

/// <summary>
/// Manages extensible Addictions & Limits trackers (Counter, CleanStreak with daily count, Duration),
/// TL cost calculations (e.g. 120 TL/pack = 6 TL/cigarette), streak records,
/// weekly/monthly Profile analytics + 7-day matrix, and idempotent FACEIT Elo reconciliation.
/// </summary>
public static class AddictionService
{
    public const string KeySmoking = "smoking";
    public const string KeyAlcohol = "alcohol";
    public const string KeySelfControl = "self_control";
    public const string KeyScreenTime = "screen_time";

    private static readonly string[] TurkishShortDays = ["Pzt", "Sal", "Çar", "Per", "Cum", "Cmt", "Paz"];

    /// <summary>
    /// Seeds the 4 default addiction tracker cards once if the user has no items yet.
    /// </summary>
    public static bool EnsureDefaultAddictions(AppData data)
    {
        data.AddictionItems ??= [];
        data.AddictionLogs ??= [];

        if (data.AddictionsSeeded || data.AddictionItems.Count > 0)
            return false;

        data.AddictionItems.AddRange(CreateDefaultItems());
        data.AddictionsSeeded = true;
        return true;
    }

    /// <summary>
    /// Backward-compatibility migration: any legacy CleanStreak log marked Broken with Value == 0
    /// is normalized to Value = 1 so count-based totals and -1 decrements work seamlessly.
    /// </summary>
    public static bool NormalizeLegacyCleanStreakLogs(AppData data)
    {
        if (data.AddictionItems == null || data.AddictionLogs == null) return false;
        var cleanStreakIds = data.AddictionItems
            .Where(i => i.TrackerType == AddictionTrackerType.CleanStreak)
            .Select(i => i.Id)
            .ToHashSet(StringComparer.Ordinal);

        bool changed = false;
        foreach (var log in data.AddictionLogs)
        {
            if (cleanStreakIds.Contains(log.ItemId) && log.Status == AddictionDayStatus.Broken && log.Value <= 0)
            {
                log.Value = 1;
                changed = true;
            }
        }
        return changed;
    }

    public static int GetEffectiveCleanStreakCount(AddictionDailyLog? log)
    {
        if (log == null) return 0;
        if (log.Value > 0) return log.Value;
        return log.Status == AddictionDayStatus.Broken ? 1 : 0;
    }

    public static List<AddictionItem> CreateDefaultItems() =>
    [
        new()
        {
            BuiltInKey = KeySmoking,
            Name = "Sigara",
            TrackerType = AddictionTrackerType.Counter,
            UnitName = "Dal",
            UnitsPerPack = 20,
            UnitPriceTl = 6m, // 120 TL / 20 dal = 6 TL/dal
            DailyLimit = 10,
            CleanEloReward = 15,
            PenaltyElo = 20,
            ColorHex = "#F97316"
        },
        new()
        {
            BuiltInKey = KeyAlcohol,
            Name = "Alkol",
            TrackerType = AddictionTrackerType.Counter,
            UnitName = "Bira / Kadeh",
            UnitsPerPack = 1,
            UnitPriceTl = 90m,
            DailyLimit = 0,
            CleanEloReward = 15,
            PenaltyElo = 20,
            ColorHex = "#EAB308"
        },
        new()
        {
            BuiltInKey = KeySelfControl,
            Name = "Öz Kontrol",
            TrackerType = AddictionTrackerType.CleanStreak,
            UnitName = "Kez",
            UnitsPerPack = 1,
            UnitPriceTl = 0m,
            DailyLimit = 0,
            CleanEloReward = 15,
            PenaltyElo = 20,
            ColorHex = "#22C55E"
        },
        new()
        {
            BuiltInKey = KeyScreenTime,
            Name = "Ekran Süresi",
            TrackerType = AddictionTrackerType.Duration,
            UnitName = "dk",
            UnitsPerPack = 1,
            UnitPriceTl = 0m,
            DailyLimit = 180, // 3s 00dk
            CleanEloReward = 15,
            PenaltyElo = 20,
            ColorHex = "#3B82F6"
        }
    ];

    public static AddictionDailyLog? GetLog(AppData data, string itemId, DateOnly date)
    {
        if (data.AddictionLogs == null) return null;
        string dateKey = RpgEngine.ToDateKey(date);
        return data.AddictionLogs.FirstOrDefault(l =>
            l.ItemId == itemId && string.Equals(l.DateKey, dateKey, StringComparison.Ordinal));
    }

    private static AddictionDailyLog GetOrCreateLog(AppData data, string itemId, DateOnly date)
    {
        data.AddictionLogs ??= [];
        var existing = GetLog(data, itemId, date);
        if (existing != null) return existing;

        var created = new AddictionDailyLog
        {
            DateKey = RpgEngine.ToDateKey(date),
            ItemId = itemId,
            Value = 0,
            Status = AddictionDayStatus.Pending,
            EloDeltaApplied = 0
        };
        data.AddictionLogs.Add(created);
        return created;
    }

    /// <summary>
    /// Adjusts Counter or Duration value by delta (clamped >= 0) and reconciles FACEIT Elo idempotently.
    /// If called on a CleanStreak item, delegates to count-based StepCleanStreakCount.
    /// </summary>
    public static (int NewValue, AddictionDayStatus NewStatus, int EloDiff) AdjustValue(
        AppData data,
        AddictionItem item,
        DateOnly date,
        int delta)
    {
        if (item.TrackerType == AddictionTrackerType.CleanStreak)
            return StepCleanStreakCount(data, item, date, delta);

        var log = GetOrCreateLog(data, item.Id, date);
        int nextVal = Math.Max(0, log.Value + delta);
        return SetValue(data, item, date, nextVal);
    }

    /// <summary>
    /// Increments (+1) or decrements (-1) daily relapse count for a CleanStreak item (e.g. Öz Kontrol).
    /// Target ELO for count >= 1 is -(count * PenaltyElo); count == 0 reverts to Pending (0 ELO).
    /// Applies only exact (targetElo - EloDeltaApplied) diff.
    /// </summary>
    public static (int NewCount, AddictionDayStatus NewStatus, int EloDiff) StepCleanStreakCount(
        AppData data,
        AddictionItem item,
        DateOnly date,
        int delta)
    {
        var log = GetOrCreateLog(data, item.Id, date);
        int currentCount = GetEffectiveCleanStreakCount(log);
        int nextCount = Math.Max(0, currentCount + delta);

        if (nextCount == currentCount && (nextCount > 0 || log.Status != AddictionDayStatus.Broken))
            return (currentCount, log.Status, 0);

        log.Value = nextCount;
        AddictionDayStatus nextStatus = nextCount >= 1 ? AddictionDayStatus.Broken : AddictionDayStatus.Pending;
        string sign = delta >= 0 ? $"+{delta}" : delta.ToString(CultureInfo.InvariantCulture);
        string reason = nextCount >= 1
            ? $"{item.Name} ({sign} → {nextCount} kez)"
            : $"{item.Name} ({sign} → 0)";

        int diff = ReconcileLogStatus(data, item, log, date, nextStatus, reason);
        if (log.Value == 0 && log.Status == AddictionDayStatus.Pending && log.EloDeltaApplied == 0)
            data.AddictionLogs.Remove(log);

        return (nextCount, nextStatus, diff);
    }

    /// <summary>
    /// Sets exact Counter or Duration value (clamped >= 0) and reconciles FACEIT Elo idempotently.
    /// </summary>
    public static (int NewValue, AddictionDayStatus NewStatus, int EloDiff) SetValue(
        AppData data,
        AddictionItem item,
        DateOnly date,
        int newValue)
    {
        var log = GetOrCreateLog(data, item.Id, date);
        int clamped = Math.Max(0, newValue);
        log.Value = clamped;

        if (item.TrackerType == AddictionTrackerType.CleanStreak)
        {
            AddictionDayStatus csStatus = clamped >= 1 ? AddictionDayStatus.Broken : AddictionDayStatus.Pending;
            string csReason = clamped >= 1 ? $"{item.Name} ({clamped} kez)" : $"{item.Name} (0)";
            int csDiff = ReconcileLogStatus(data, item, log, date, csStatus, csReason);
            if (log.Value == 0 && log.Status == AddictionDayStatus.Pending && log.EloDeltaApplied == 0)
                data.AddictionLogs.Remove(log);
            return (log.Value, log.Status, csDiff);
        }

        int limit = Math.Max(0, item.DailyLimit);
        AddictionDayStatus nextStatus;
        string reason;

        if (clamped > limit)
        {
            nextStatus = AddictionDayStatus.Broken;
            reason = item.TrackerType == AddictionTrackerType.Duration
                ? $"{item.Name} limiti aşıldı ({PomodoroService.FormatDurationTr(clamped)} / {PomodoroService.FormatDurationTr(limit)})"
                : $"{item.Name} limiti aşıldı ({clamped} {item.UnitName})";
        }
        else
        {
            if (log.Status == AddictionDayStatus.Broken)
            {
                nextStatus = AddictionDayStatus.Pending;
                reason = $"{item.Name} limit altına geri alındı";
            }
            else if (log.Status == AddictionDayStatus.Clean && clamped > 0)
            {
                nextStatus = AddictionDayStatus.Pending;
                reason = $"{item.Name} güncellendi";
            }
            else
            {
                nextStatus = log.Status;
                reason = $"{item.Name} güncellendi";
            }
        }

        int diff = ReconcileLogStatus(data, item, log, date, nextStatus, reason);
        return (log.Value, log.Status, diff);
    }

    /// <summary>
    /// Marks a day as Clean (+CleanEloReward). For CleanStreak and Counter "Temiz (0)", resets Value to 0.
    /// For Counter/Duration limit-under confirmation, rejects if Value > DailyLimit.
    /// </summary>
    public static (bool Changed, int EloDiff) MarkClean(
        AppData data,
        AddictionItem item,
        DateOnly date,
        bool resetValueToZero = false)
    {
        var log = GetOrCreateLog(data, item.Id, date);

        if (resetValueToZero || item.TrackerType == AddictionTrackerType.CleanStreak)
        {
            log.Value = 0;
        }
        else if (log.Value > Math.Max(0, item.DailyLimit))
        {
            return (false, 0);
        }

        if (log.Status == AddictionDayStatus.Clean && log.Value == 0 && log.EloDeltaApplied == Math.Abs(item.CleanEloReward))
            return (false, 0);

        if (item.TrackerType != AddictionTrackerType.CleanStreak &&
            log.Status == AddictionDayStatus.Clean &&
            log.EloDeltaApplied == Math.Abs(item.CleanEloReward))
            return (false, 0);

        string reason = item.TrackerType == AddictionTrackerType.Duration
            ? $"{item.Name} limit altı ({PomodoroService.FormatDurationTr(log.Value)})"
            : log.Value == 0
                ? $"{item.Name} (Temiz)"
                : $"{item.Name} limit altı ({log.Value} {item.UnitName})";

        int diff = ReconcileLogStatus(data, item, log, date, AddictionDayStatus.Clean, reason);
        return (true, diff);
    }

    /// <summary>
    /// Marks a CleanStreak (or any item) as Broken (-PenaltyElo, or -(Value * PenaltyElo) for CleanStreak).
    /// </summary>
    public static (bool Changed, int EloDiff) MarkBroken(
        AppData data,
        AddictionItem item,
        DateOnly date)
    {
        var log = GetOrCreateLog(data, item.Id, date);
        if (item.TrackerType == AddictionTrackerType.CleanStreak && log.Value <= 0)
            log.Value = 1;

        int targetPenalty = item.TrackerType == AddictionTrackerType.CleanStreak
            ? -(Math.Max(1, log.Value) * Math.Abs(item.PenaltyElo))
            : -Math.Abs(item.PenaltyElo);

        if (log.Status == AddictionDayStatus.Broken && log.EloDeltaApplied == targetPenalty)
            return (false, 0);

        string reason = item.TrackerType == AddictionTrackerType.CleanStreak
            ? $"{item.Name} ({Math.Max(1, log.Value)} kez)"
            : $"{item.Name} (Bozuldu)";

        int diff = ReconcileLogStatus(data, item, log, date, AddictionDayStatus.Broken, reason);
        return (true, diff);
    }

    /// <summary>
    /// Reverts the item's status on `date` back to Pending, reversing exact EloDeltaApplied (zero double-undo).
    /// </summary>
    public static (bool Changed, int EloDiff) UndoDay(
        AppData data,
        AddictionItem item,
        DateOnly date,
        bool resetValue = false)
    {
        var log = GetLog(data, item.Id, date);
        if (log == null) return (false, 0);

        bool shouldResetVal = resetValue || item.TrackerType == AddictionTrackerType.CleanStreak;
        bool hadAnything = log.Status != AddictionDayStatus.Pending || log.EloDeltaApplied != 0 || (shouldResetVal && log.Value != 0);
        if (!hadAnything) return (false, 0);

        if (shouldResetVal)
            log.Value = 0;

        int diff = ReconcileLogStatus(data, item, log, date, AddictionDayStatus.Pending, $"{item.Name} (Geri Alındı)");
        if (log.Value == 0 && log.Status == AddictionDayStatus.Pending && log.EloDeltaApplied == 0)
            data.AddictionLogs.Remove(log);

        return (true, diff);
    }

    private static int ReconcileLogStatus(
        AppData data,
        AddictionItem item,
        AddictionDailyLog log,
        DateOnly date,
        AddictionDayStatus targetStatus,
        string reason)
    {
        log.Status = targetStatus;
        int targetElo;
        if (targetStatus == AddictionDayStatus.Clean)
        {
            targetElo = Math.Abs(item.CleanEloReward);
        }
        else if (targetStatus == AddictionDayStatus.Broken)
        {
            int multiplier = item.TrackerType == AddictionTrackerType.CleanStreak
                ? Math.Max(1, GetEffectiveCleanStreakCount(log))
                : 1;
            targetElo = -(multiplier * Math.Abs(item.PenaltyElo));
        }
        else
        {
            targetElo = 0;
        }

        int diff = targetElo - log.EloDeltaApplied;
        if (diff != 0)
        {
            EloService.ApplyEloDelta(data, diff, reason, date);
            log.EloDeltaApplied = targetElo;
        }
        return diff;
    }

    /// <summary>
    /// Computes daily, weekly (Mon-Sun), and monthly unit totals and TL cost for a Counter item.
    /// </summary>
    public static (int DayUnits, decimal DayCostTl, int WeekUnits, decimal WeekCostTl, int MonthUnits, decimal MonthCostTl)
        GetCounterSpendStats(AppData data, AddictionItem item, DateOnly referenceDate)
    {
        DateOnly monday = TimetableService.GetMondayOfWeek(referenceDate);
        DateOnly sunday = monday.AddDays(6);
        string dayKey = RpgEngine.ToDateKey(referenceDate);
        string monthPrefix = $"{referenceDate.Year:D4}-{referenceDate.Month:D2}-";

        int dayUnits = 0, weekUnits = 0, monthUnits = 0;
        foreach (var log in (data.AddictionLogs ?? []).Where(l => l.ItemId == item.Id && l.Value > 0))
        {
            if (string.Equals(log.DateKey, dayKey, StringComparison.Ordinal))
                dayUnits += log.Value;

            DateOnly d = RpgEngine.ParseDateKey(log.DateKey);
            if (d >= monday && d <= sunday)
                weekUnits += log.Value;

            if (log.DateKey.StartsWith(monthPrefix, StringComparison.Ordinal))
                monthUnits += log.Value;
        }

        decimal unitPrice = Math.Max(0m, item.UnitPriceTl);
        return (
            dayUnits, dayUnits * unitPrice,
            weekUnits, weekUnits * unitPrice,
            monthUnits, monthUnits * unitPrice
        );
    }

    public static double ToPacks(AddictionItem item, int units)
    {
        int perPack = Math.Max(1, item.UnitsPerPack);
        return Math.Round(units * 1.0 / perPack, 2);
    }

    /// <summary>
    /// Computes active consecutive Clean streak and all-time Best Clean streak for a tracker item.
    /// For CleanStreak items, Count >= 1 or Status == Broken breaks the streak; Count == 0 & Status == Clean continues it.
    /// </summary>
    public static (int CurrentStreak, int BestStreak) GetCleanStreaks(AppData data, AddictionItem item, DateOnly today)
    {
        var logs = (data.AddictionLogs ?? [])
            .Where(l => l.ItemId == item.Id)
            .ToList();

        if (logs.Count == 0)
            return (0, 0);

        var cleanDates = new HashSet<DateOnly>();
        var brokenDates = new HashSet<DateOnly>();

        foreach (var l in logs)
        {
            DateOnly d = RpgEngine.ParseDateKey(l.DateKey);
            bool isBroken = item.TrackerType == AddictionTrackerType.CleanStreak
                ? (l.Status == AddictionDayStatus.Broken || GetEffectiveCleanStreakCount(l) >= 1)
                : (l.Status == AddictionDayStatus.Broken || (item.TrackerType == AddictionTrackerType.Counter && l.Value > Math.Max(0, item.DailyLimit)));

            if (isBroken)
                brokenDates.Add(d);
            else if (l.Status == AddictionDayStatus.Clean)
                cleanDates.Add(d);
        }

        if (cleanDates.Count == 0)
            return (0, 0);

        int current = 0;
        if (!brokenDates.Contains(today))
        {
            DateOnly cursor = cleanDates.Contains(today) ? today : today.AddDays(-1);
            while (cleanDates.Contains(cursor) && !brokenDates.Contains(cursor))
            {
                current++;
                cursor = cursor.AddDays(-1);
            }
        }

        var sortedClean = cleanDates.Where(d => !brokenDates.Contains(d)).OrderBy(d => d).ToList();
        int best = 0;
        int run = 0;
        DateOnly? prev = null;
        foreach (var d in sortedClean)
        {
            if (prev.HasValue && d == prev.Value.AddDays(1))
                run++;
            else
                run = 1;

            if (run > best) best = run;
            prev = d;
        }

        return (current, Math.Max(best, current));
    }

    /// <summary>
    /// Backward-compatible weekly summary wrapper.
    /// </summary>
    public static WeeklyAddictionSummary CalculateWeeklySummary(AppData data, DateOnly today)
    {
        var p = CalculatePeriodSummary(data, today, isMonth: false);
        return new WeeklyAddictionSummary(
            WeekMonday: p.PeriodStart,
            WeekSunday: p.PeriodEnd,
            SmokingTotalUnits: p.SmokingTotalUnits,
            SmokingTotalPacks: p.SmokingTotalPacks,
            SmokingTotalCostTl: p.SmokingTotalCostTl,
            SmokingPackPriceTl: p.SmokingPackPriceTl,
            AlcoholTotalUnits: p.AlcoholTotalUnits,
            AlcoholTotalCostTl: p.AlcoholTotalCostTl,
            AlcoholCleanStreak: p.AlcoholCleanStreak,
            AverageDailyScreenMinutes: p.AverageDailyScreenMinutes,
            ScreenDailyLimitMinutes: p.ScreenDailyLimitMinutes,
            SelfControlCurrentStreak: p.SelfControlCurrentStreak,
            SelfControlBestStreak: p.SelfControlBestStreak
        );
    }

    /// <summary>
    /// Computes comprehensive weekly (Mon-Sun) or monthly Profile analytics across all active addiction cards,
    /// including total period spend, net ELO impact, and the 7-day Mon-Sun status matrix.
    /// </summary>
    public static AddictionPeriodSummary CalculatePeriodSummary(AppData data, DateOnly today, bool isMonth)
    {
        DateOnly weekMonday = TimetableService.GetMondayOfWeek(today);
        DateOnly weekSunday = weekMonday.AddDays(6);

        DateOnly periodStart = isMonth ? new DateOnly(today.Year, today.Month, 1) : weekMonday;
        DateOnly periodEnd = isMonth ? new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)) : weekSunday;
        int periodDayCount = periodEnd.DayNumber - periodStart.DayNumber + 1;

        var activeItems = (data.AddictionItems ?? []).Where(i => !i.IsArchived).ToList();
        var itemMap = activeItems.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var periodLogs = (data.AddictionLogs ?? [])
            .Where(l =>
            {
                DateOnly d = RpgEngine.ParseDateKey(l.DateKey);
                return d >= periodStart && d <= periodEnd;
            })
            .ToList();

        var smoking = FindBuiltInOrByName(activeItems, KeySmoking, "Sigara");
        var alcohol = FindBuiltInOrByName(activeItems, KeyAlcohol, "Alkol");
        var selfControl = FindBuiltInOrByName(activeItems, KeySelfControl, "Öz Kontrol");
        var screenTime = FindBuiltInOrByName(activeItems, KeyScreenTime, "Ekran Süresi");

        // 1. Smoking stats
        int smokingUnits = 0, smokingCleanDays = 0;
        double smokingPacks = 0;
        decimal smokingCost = 0m, smokingPackPrice = 120m;
        if (smoking != null)
        {
            var logs = periodLogs.Where(l => l.ItemId == smoking.Id).ToList();
            smokingUnits = logs.Sum(l => Math.Max(0, l.Value));
            smokingPacks = ToPacks(smoking, smokingUnits);
            smokingCost = smokingUnits * Math.Max(0m, smoking.UnitPriceTl);
            smokingPackPrice = smoking.PackPriceTl;
            smokingCleanDays = logs.Count(l => l.Status == AddictionDayStatus.Clean);
        }

        // 2. Alcohol stats
        int alcoholUnits = 0, alcoholStreak = 0;
        decimal alcoholCost = 0m;
        if (alcohol != null)
        {
            var logs = periodLogs.Where(l => l.ItemId == alcohol.Id).ToList();
            alcoholUnits = logs.Sum(l => Math.Max(0, l.Value));
            alcoholCost = alcoholUnits * Math.Max(0m, alcohol.UnitPriceTl);
            alcoholStreak = GetCleanStreaks(data, alcohol, today).CurrentStreak;
        }

        // 3. Self Control stats (count-based!)
        int scTotalCount = 0, scCleanDays = 0, scCurrent = 0, scBest = 0;
        if (selfControl != null)
        {
            var logs = periodLogs.Where(l => l.ItemId == selfControl.Id).ToList();
            scTotalCount = logs.Sum(GetEffectiveCleanStreakCount);
            scCleanDays = logs.Count(l => l.Status == AddictionDayStatus.Clean && GetEffectiveCleanStreakCount(l) == 0);
            (scCurrent, scBest) = GetCleanStreaks(data, selfControl, today);
        }

        // 4. Screen Time stats
        int avgScreenMin = 0, totalScreenMin = 0, screenUnderLimitDays = 0;
        int screenLimit = screenTime?.DailyLimit ?? 180;
        if (screenTime != null)
        {
            var logs = periodLogs
                .Where(l => l.ItemId == screenTime.Id && (l.Value > 0 || l.Status != AddictionDayStatus.Pending))
                .ToList();
            if (logs.Count > 0)
            {
                totalScreenMin = logs.Sum(l => Math.Max(0, l.Value));
                avgScreenMin = (int)Math.Round(totalScreenMin * 1.0 / logs.Count);
                screenUnderLimitDays = logs.Count(l => l.Status == AddictionDayStatus.Clean || (l.Status != AddictionDayStatus.Broken && l.Value <= screenLimit));
            }
        }

        // 5. Total Period Spend (all Counter items) & Net ELO across all addictions
        decimal totalPeriodSpend = 0m;
        foreach (var l in periodLogs)
        {
            if (l.Value > 0 && itemMap.TryGetValue(l.ItemId, out var it) && it.TrackerType == AddictionTrackerType.Counter)
                totalPeriodSpend += l.Value * Math.Max(0m, it.UnitPriceTl);
        }
        int totalPeriodNetElo = periodLogs.Sum(l => l.EloDeltaApplied);

        // 6. 7-Day Mon-Sun Tracking Matrix across ALL active items (including custom user cards)
        var matrixRows = new List<AddictionMatrixRow>();
        foreach (var item in activeItems)
        {
            var cells = new List<AddictionMatrixCell>(7);
            for (int i = 0; i < 7; i++)
            {
                DateOnly day = weekMonday.AddDays(i);
                var log = GetLog(data, item.Id, day);
                cells.Add(BuildMatrixCell(item, day, TurkishShortDays[i], log));
            }
            matrixRows.Add(new AddictionMatrixRow(item.Id, item.Name, item.TrackerType, item.ColorHex, cells));
        }

        return new AddictionPeriodSummary(
            IsMonth: isMonth,
            PeriodStart: periodStart,
            PeriodEnd: periodEnd,
            PeriodDayCount: periodDayCount,
            SmokingTotalUnits: smokingUnits,
            SmokingTotalPacks: smokingPacks,
            SmokingTotalCostTl: smokingCost,
            SmokingPackPriceTl: smokingPackPrice,
            SmokingCleanDays: smokingCleanDays,
            AlcoholTotalUnits: alcoholUnits,
            AlcoholTotalCostTl: alcoholCost,
            AlcoholCleanStreak: alcoholStreak,
            SelfControlTotalCount: scTotalCount,
            SelfControlCleanDays: scCleanDays,
            SelfControlCurrentStreak: scCurrent,
            SelfControlBestStreak: scBest,
            AverageDailyScreenMinutes: avgScreenMin,
            TotalScreenMinutes: totalScreenMin,
            ScreenDailyLimitMinutes: screenLimit,
            ScreenUnderLimitDays: screenUnderLimitDays,
            TotalPeriodSpendTl: totalPeriodSpend,
            TotalPeriodNetElo: totalPeriodNetElo,
            WeeklyMatrixRows: matrixRows
        );
    }

    private static AddictionMatrixCell BuildMatrixCell(AddictionItem item, DateOnly day, string shortDay, AddictionDailyLog? log)
    {
        if (log == null || (log.Status == AddictionDayStatus.Pending && log.Value == 0 && log.EloDeltaApplied == 0))
        {
            return new AddictionMatrixCell(
                Date: day,
                ShortDayName: shortDay,
                Status: AddictionDayStatus.Pending,
                Value: 0,
                HasRecord: false,
                ShortText: "—",
                TooltipText: $"{day:d MMM yyyy} ({shortDay}) · {item.Name}\nKayıt girilmemiş",
                EloDeltaApplied: 0);
        }

        int val = item.TrackerType == AddictionTrackerType.CleanStreak
            ? GetEffectiveCleanStreakCount(log)
            : Math.Max(0, log.Value);
        int elo = log.EloDeltaApplied;
        string eloStr = elo > 0 ? $"+{elo} ELO" : elo < 0 ? $"{elo} ELO" : "0 ELO";

        string shortText;
        string detail;

        if (item.TrackerType == AddictionTrackerType.CleanStreak)
        {
            if (val >= 1 || log.Status == AddictionDayStatus.Broken)
            {
                shortText = val.ToString(CultureInfo.InvariantCulture);
                detail = $"{val} kez · {eloStr}";
            }
            else
            {
                shortText = "✓";
                detail = $"Temiz (0) · {eloStr}";
            }
        }
        else if (item.TrackerType == AddictionTrackerType.Duration)
        {
            shortText = val >= 60 ? $"{val / 60}s" : $"{val}d";
            if (log.Status == AddictionDayStatus.Clean && val == 0) shortText = "✓";
            detail = $"{PomodoroService.FormatDurationTr(val)} / {PomodoroService.FormatDurationTr(item.DailyLimit)} · {eloStr}";
        }
        else // Counter
        {
            decimal cost = val * Math.Max(0m, item.UnitPriceTl);
            shortText = val == 0 && log.Status == AddictionDayStatus.Clean ? "✓" : val.ToString(CultureInfo.InvariantCulture);
            detail = cost > 0m
                ? $"{val} {item.UnitName} · {cost:0} TL · {eloStr}"
                : $"{val} {item.UnitName} · {eloStr}";
        }

        AddictionDayStatus effectiveStatus = log.Status;
        if (item.TrackerType == AddictionTrackerType.CleanStreak && val >= 1)
            effectiveStatus = AddictionDayStatus.Broken;
        else if (item.TrackerType != AddictionTrackerType.CleanStreak && val > Math.Max(0, item.DailyLimit))
            effectiveStatus = AddictionDayStatus.Broken;
        else if (effectiveStatus == AddictionDayStatus.Pending && val <= Math.Max(0, item.DailyLimit))
            effectiveStatus = AddictionDayStatus.Clean; // within-limit recorded day shows green in matrix

        return new AddictionMatrixCell(
            Date: day,
            ShortDayName: shortDay,
            Status: effectiveStatus,
            Value: val,
            HasRecord: true,
            ShortText: shortText,
            TooltipText: $"{day:d MMM yyyy} ({shortDay}) · {item.Name}\n{detail}",
            EloDeltaApplied: elo);
    }

    private static AddictionItem? FindBuiltInOrByName(List<AddictionItem> items, string key, string fallbackName)
    {
        return items.FirstOrDefault(i => string.Equals(i.BuiltInKey, key, StringComparison.OrdinalIgnoreCase))
            ?? items.FirstOrDefault(i => i.Name.Contains(fallbackName, StringComparison.OrdinalIgnoreCase));
    }
}
