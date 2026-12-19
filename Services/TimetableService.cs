using RotaElo.Models;

namespace RotaElo.Services;

/// <summary>
/// Manages weekly university timetable sessions (Mon-Fri), bi-weekly schedules,
/// attendance XP tracking, and color sync across identical course codes.
/// </summary>
public static class TimetableService
{
    public static DateOnly GetMondayOfWeek(DateOnly date)
    {
        int offset = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-offset);
    }

    public static DateOnly GetDateForDayInWeek(DateOnly weekMonday, DayOfWeek day)
    {
        DateOnly mon = GetMondayOfWeek(weekMonday);
        int delta = ((int)day + 6) % 7;
        return mon.AddDays(delta);
    }

    /// <summary>
    /// Seeds the default university timetable once if the user has no sessions yet.
    /// </summary>
    public static bool EnsureDefaultTimetable(AppData data)
    {
        data.CourseSessions ??= [];
        data.AttendanceRecords ??= [];

        if (data.TimetableSeeded || data.CourseSessions.Count > 0)
            return false;

        data.CourseSessions.AddRange(CreateDefaultSessions());
        data.TimetableSeeded = true;
        return true;
    }

    public static List<CourseSession> CreateDefaultSessions() =>
    [
        // Pazartesi
        new() { CourseCode = "CS 101",      Room = "B101",  DayOfWeek = DayOfWeek.Monday,    StartTime = "09:00", EndTime = "11:00", ColorHex = "#8B5CF6", XpReward = 25 },
        new() { CourseCode = "EE 201",      Room = "A204",  DayOfWeek = DayOfWeek.Monday,    StartTime = "11:00", EndTime = "12:00", ColorHex = "#EF4444", XpReward = 25 },
        new() { CourseCode = "PHYS 102 Lab",Room = "Lab-1", DayOfWeek = DayOfWeek.Monday,    StartTime = "13:00", EndTime = "15:00", ColorHex = "#06B6D4", XpReward = 25, IsBiWeekly = true, BiWeeklyAnchorDate = new DateTime(2026, 12, 14) },

        // Salı
        new() { CourseCode = "HIST 104",    Room = "C110",  DayOfWeek = DayOfWeek.Tuesday,   StartTime = "09:00", EndTime = "11:00", ColorHex = "#EC4899", XpReward = 25 },
        new() { CourseCode = "EE 201",      Room = "A208",  DayOfWeek = DayOfWeek.Tuesday,   StartTime = "11:00", EndTime = "13:00", ColorHex = "#EF4444", XpReward = 25 },

        // Çarşamba
        new() { CourseCode = "CS 101",      Room = "B104",  DayOfWeek = DayOfWeek.Wednesday, StartTime = "09:00", EndTime = "11:00", ColorHex = "#8B5CF6", XpReward = 25 },
        new() { CourseCode = "PHYS 102",    Room = "D205",  DayOfWeek = DayOfWeek.Wednesday, StartTime = "12:00", EndTime = "14:00", ColorHex = "#F97316", XpReward = 25 },

        // Perşembe
        new() { CourseCode = "HIST 104",    Room = "C110",  DayOfWeek = DayOfWeek.Thursday,  StartTime = "11:00", EndTime = "12:00", ColorHex = "#EC4899", XpReward = 25 },
        new() { CourseCode = "MATH 203",    Room = "B112",  DayOfWeek = DayOfWeek.Thursday,  StartTime = "13:00", EndTime = "15:00", ColorHex = "#10B981", XpReward = 25 },

        // Cuma
        new() { CourseCode = "PHYS 102",    Room = "D205",  DayOfWeek = DayOfWeek.Friday,    StartTime = "09:00", EndTime = "10:00", ColorHex = "#F97316", XpReward = 25 },
        new() { CourseCode = "EE 201",      Room = "Lab-2", DayOfWeek = DayOfWeek.Friday,    StartTime = "10:00", EndTime = "12:00", ColorHex = "#EF4444", XpReward = 25 },
        new() { CourseCode = "MATH 203",    Room = "B112",  DayOfWeek = DayOfWeek.Friday,    StartTime = "14:00", EndTime = "15:00", ColorHex = "#10B981", XpReward = 25 }
    ];

    public static AttendanceRecord? GetAttendance(AppData data, string sessionId, DateOnly date)
    {
        if (data.AttendanceRecords == null) return null;
        string dateKey = RpgEngine.ToDateKey(date);
        return data.AttendanceRecords.FirstOrDefault(r =>
            r.SessionId == sessionId && string.Equals(r.DateKey, dateKey, StringComparison.Ordinal));
    }

    /// <summary>
    /// Marks a course session Attended (+ELO) / Missed (-ELO) / Pending (Undo) on a given date.
    /// Prevents double awards or double penalties and updates FACEIT Elo atomically.
    /// </summary>
    public static (bool Changed, int XpDelta) SetAttendance(
        AppData data,
        CourseSession session,
        DateOnly date,
        AttendanceStatus newStatus)
    {
        data.AttendanceRecords ??= [];
        if (newStatus != AttendanceStatus.Pending && !session.IsActiveInWeek(date))
            return (false, 0);

        string dateKey = RpgEngine.ToDateKey(date);
        var existing = data.AttendanceRecords.FirstOrDefault(r =>
            r.SessionId == session.Id && string.Equals(r.DateKey, dateKey, StringComparison.Ordinal));

        int prevElo = existing == null
            ? 0
            : existing.Status switch
            {
                AttendanceStatus.Attended => Math.Max(0, existing.XpAwarded),
                AttendanceStatus.Missed => existing.XpAwarded < 0 ? existing.XpAwarded : 0,
                _ => 0
            };

        if (newStatus == AttendanceStatus.Pending)
        {
            if (existing == null) return (false, 0);
            data.AttendanceRecords.Remove(existing);
            int undoDelta = -prevElo;
            if (undoDelta != 0)
                EloService.ApplyEloDelta(data, undoDelta, $"{session.CourseCode} (Geri Alındı)", date);
            return (true, undoDelta);
        }

        if (existing != null && existing.Status == newStatus)
            return (false, 0); // Idempotent -> never awards double Elo or double penalty

        int reward = RpgEngine.ClampPoints(session.XpReward);
        int newElo = newStatus == AttendanceStatus.Attended ? reward : -reward;

        if (existing == null)
        {
            data.AttendanceRecords.Add(new AttendanceRecord
            {
                DateKey = dateKey,
                SessionId = session.Id,
                Status = newStatus,
                XpAwarded = newElo
            });
        }
        else
        {
            existing.Status = newStatus;
            existing.XpAwarded = newElo;
        }

        int delta = newElo - prevElo;
        if (delta != 0)
        {
            string reason = newStatus == AttendanceStatus.Attended
                ? $"{session.CourseCode} (Katıldım)"
                : $"{session.CourseCode} (Katılmadım)";
            EloService.ApplyEloDelta(data, delta, reason, date);
        }

        return (true, delta);
    }

    public static void ApplyColorToSameCourseCode(AppData data, string courseCode, string colorHex)
    {
        if (string.IsNullOrWhiteSpace(courseCode) || string.IsNullOrWhiteSpace(colorHex)) return;
        string trimmed = courseCode.Trim();
        foreach (var s in data.CourseSessions)
        {
            if (string.Equals(s.CourseCode.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                s.ColorHex = colorHex;
        }
    }

    public static (int AttendedCount, int ActiveSessionCount) GetWeekAttendanceSummary(AppData data, DateOnly weekMonday)
    {
        DateOnly mon = GetMondayOfWeek(weekMonday);
        int active = 0;
        int attended = 0;

        foreach (var s in data.CourseSessions)
        {
            if (!s.IsActiveInWeek(mon)) continue;
            active++;
            DateOnly sessionDate = GetDateForDayInWeek(mon, s.DayOfWeek);
            var rec = GetAttendance(data, s.Id, sessionDate);
            if (rec?.Status == AttendanceStatus.Attended)
                attended++;
        }

        return (attended, active);
    }
}
