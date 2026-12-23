using System.Globalization;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using RotaElo.Models;
using RotaElo.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace RotaElo;

public partial class MainWindow
{
    private static readonly string[] CoursePaletteHexes =
    [
        "#8B5CF6", "#EF4444", "#06B6D4", "#EC4899",
        "#F97316", "#10B981", "#3B82F6", "#EAB308"
    ];

    private const double TimetableHourHeight = 84.0;
    private const int TimetableStartHour = 9;
    private const int TimetableEndHour = 17; // 8 hours: 09:00..17:00

    private DateOnly _timetableWeekMonday = TimetableService.GetMondayOfWeek(DateOnly.FromDateTime(DateTime.Today));
    private CourseSession? _editingCourse;
    private string _selectedCourseColor = "#8B5CF6";

    private readonly PomodoroService _pomodoro = new();
    private DispatcherTimer? _pomodoroTimer;
    private MediaPlayer? _pomodoroPlayer;
    private bool _isUpdatingPomodoroUi;

    // ==================== INITIALIZATION & SPLITTER ====================

    private void InitializeTimetableAndPomodoro()
    {
        if (TimetableService.EnsureDefaultTimetable(_data))
            _storage.Save(_data);

        _timetableWeekMonday = TimetableService.GetMondayOfWeek(_today);

        _data.PomodoroSettings ??= new PomodoroSettings();
        _pomodoro.LoadFromSettings(_data.PomodoroSettings);

        if (_pomodoroTimer == null)
        {
            _pomodoroTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _pomodoroTimer.Tick += PomodoroTimer_Tick;
        }

        SyncPomodoroSettingsInputs();
        UpdatePomodoroUi();
    }

    private void DisposePomodoroResources()
    {
        _pomodoroTimer?.Stop();
        try
        {
            _pomodoroPlayer?.Stop();
            _pomodoroPlayer?.Close();
        }
        catch { }
    }

    private double GetSavedCalendarPanelWidth()
    {
        return Math.Clamp(_data.Settings.CalendarPanelWidth ?? 300.0, 260.0, 560.0);
    }

    private void MainGridSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_isInitializing || _data.Settings.IsCompactMode || _isFullscreen) return;

        double w = CalendarColumn.ActualWidth;
        if (w >= 260.0 && w <= 560.0)
        {
            _data.Settings.CalendarPanelWidth = Math.Round(w, 1);
            _storage.Save(_data);
        }
    }

    // ==================== WEEKLY TIMETABLE (DERS PROGRAMI) ====================

    private void OpenTimetable_Click(object sender, RoutedEventArgs e)
    {
        if (TimetableService.EnsureDefaultTimetable(_data))
            _storage.Save(_data);

        _timetableWeekMonday = TimetableService.GetMondayOfWeek(_today);
        CourseEditorBorder.Visibility = Visibility.Collapsed;
        _editingCourse = null;

        RenderTimetableView();
        AnimateOverlayOpen(TimetableOverlay);
    }

    private void CloseTimetable_Click(object sender, RoutedEventArgs e)
    {
        TimetableOverlay.Visibility = Visibility.Collapsed;
    }

    private void TimetablePrevWeek_Click(object sender, RoutedEventArgs e)
    {
        _timetableWeekMonday = _timetableWeekMonday.AddDays(-7);
        RenderTimetableView();
    }

    private void TimetableCurrentWeek_Click(object sender, RoutedEventArgs e)
    {
        _timetableWeekMonday = TimetableService.GetMondayOfWeek(_today);
        RenderTimetableView();
    }

    private void TimetableNextWeek_Click(object sender, RoutedEventArgs e)
    {
        _timetableWeekMonday = _timetableWeekMonday.AddDays(7);
        RenderTimetableView();
    }

    private void TimetableNewCourse_Click(object sender, RoutedEventArgs e)
    {
        OpenCourseEditor(null);
    }

    private void OpenCourseEditor(CourseSession? session)
    {
        _editingCourse = session;
        CourseEditorFeedbackText.Text = string.Empty;

        if (session == null)
        {
            CourseEditorTitleText.Text = "Yeni Ders Ekle";
            CourseCodeBox.Text = string.Empty;
            CourseRoomBox.Text = string.Empty;
            CourseStartBox.Text = "09:00";
            CourseEndBox.Text = "11:00";
            CourseXpBox.Text = "25";
            SelectCourseDayRadio(DayOfWeek.Monday);
            _selectedCourseColor = "#8B5CF6";
            CourseSyncColorCheckBox.IsChecked = true;
            CourseBiWeeklyCheckBox.IsChecked = false;
            CourseBiWeeklyAnchorBox.Text = _timetableWeekMonday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            CourseBiWeeklyAnchorPanel.Visibility = Visibility.Collapsed;
            CourseDeleteBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            CourseEditorTitleText.Text = $"Dersi Düzenle — {session.CourseCode}";
            CourseCodeBox.Text = session.CourseCode;
            CourseRoomBox.Text = session.Room;
            CourseStartBox.Text = session.StartTime;
            CourseEndBox.Text = session.EndTime;
            CourseXpBox.Text = session.XpReward.ToString(CultureInfo.InvariantCulture);
            SelectCourseDayRadio(session.DayOfWeek);
            _selectedCourseColor = string.IsNullOrWhiteSpace(session.ColorHex) ? "#8B5CF6" : session.ColorHex;
            CourseSyncColorCheckBox.IsChecked = true;
            CourseBiWeeklyCheckBox.IsChecked = session.IsBiWeekly;
            var anchor = session.BiWeeklyAnchorDate ?? new DateTime(2026, 12, 14);
            CourseBiWeeklyAnchorBox.Text = anchor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            CourseBiWeeklyAnchorPanel.Visibility = session.IsBiWeekly ? Visibility.Visible : Visibility.Collapsed;
            CourseDeleteBtn.Visibility = Visibility.Visible;
        }

        RenderCourseColorSwatches();
        CourseEditorBorder.Visibility = Visibility.Visible;
        CourseCodeBox.Focus();
    }

    private void RenderCourseColorSwatches()
    {
        CourseColorSwatches.Children.Clear();
        foreach (string hex in CoursePaletteHexes)
        {
            var c = ParseHexColor(hex);
            bool isSelected = string.Equals(_selectedCourseColor, hex, StringComparison.OrdinalIgnoreCase);

            var swatch = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(c),
                BorderBrush = isSelected ? Brushes.White : Brushes.Transparent,
                BorderThickness = new Thickness(isSelected ? 2 : 0),
                Margin = new Thickness(0, 0, 5, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = hex
            };
            string captured = hex;
            swatch.MouseLeftButtonDown += (_, _) =>
            {
                _selectedCourseColor = captured;
                RenderCourseColorSwatches();
            };
            CourseColorSwatches.Children.Add(swatch);
        }
    }

    private void SelectCourseDayRadio(DayOfWeek day)
    {
        CourseDayMon.IsChecked = day == DayOfWeek.Monday;
        CourseDayTue.IsChecked = day == DayOfWeek.Tuesday;
        CourseDayWed.IsChecked = day == DayOfWeek.Wednesday;
        CourseDayThu.IsChecked = day == DayOfWeek.Thursday;
        CourseDayFri.IsChecked = day == DayOfWeek.Friday;
    }

    private DayOfWeek GetSelectedCourseDay()
    {
        if (CourseDayTue.IsChecked == true) return DayOfWeek.Tuesday;
        if (CourseDayWed.IsChecked == true) return DayOfWeek.Wednesday;
        if (CourseDayThu.IsChecked == true) return DayOfWeek.Thursday;
        if (CourseDayFri.IsChecked == true) return DayOfWeek.Friday;
        return DayOfWeek.Monday;
    }

    private void CourseBiWeeklyCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (CourseBiWeeklyAnchorPanel == null) return;
        CourseBiWeeklyAnchorPanel.Visibility = CourseBiWeeklyCheckBox.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void CourseEditorCancel_Click(object sender, RoutedEventArgs e)
    {
        _editingCourse = null;
        CourseEditorBorder.Visibility = Visibility.Collapsed;
    }

    private void CourseEditorSave_Click(object sender, RoutedEventArgs e)
    {
        string code = CourseCodeBox.Text.Trim();
        string room = CourseRoomBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            CourseEditorFeedbackText.Text = "Ders kodu boş bırakılamaz.";
            return;
        }

        if (!TryParseTimeMinutes(CourseStartBox.Text.Trim(), out int startMin) ||
            !TryParseTimeMinutes(CourseEndBox.Text.Trim(), out int endMin))
        {
            CourseEditorFeedbackText.Text = "Saat formatı HH:mm olmalı (örn. 09:00).";
            return;
        }

        if (endMin <= startMin)
        {
            CourseEditorFeedbackText.Text = "Bitiş saati başlangıç saatinden sonra olmalı.";
            return;
        }

        if (!int.TryParse(CourseXpBox.Text.Trim(), out int xp))
            xp = 25;
        xp = RpgEngine.ClampPoints(xp);

        bool isBiWeekly = CourseBiWeeklyCheckBox.IsChecked == true;
        DateTime? anchorDate = null;
        if (isBiWeekly)
        {
            if (DateOnly.TryParseExact(CourseBiWeeklyAnchorBox.Text.Trim(), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedAnchor))
            {
                anchorDate = parsedAnchor.ToDateTime(TimeOnly.MinValue);
            }
            else
            {
                CourseEditorFeedbackText.Text = "Aktif hafta tarihi YYYY-MM-DD formatında olmalı (örn. 2026-12-14).";
                return;
            }
        }

        string startFormatted = $"{startMin / 60:D2}:{startMin % 60:D2}";
        string endFormatted = $"{endMin / 60:D2}:{endMin % 60:D2}";
        DayOfWeek day = GetSelectedCourseDay();

        if (_editingCourse == null)
        {
            var created = new CourseSession
            {
                CourseCode = code,
                Room = room,
                DayOfWeek = day,
                StartTime = startFormatted,
                EndTime = endFormatted,
                ColorHex = _selectedCourseColor,
                XpReward = xp,
                IsBiWeekly = isBiWeekly,
                BiWeeklyAnchorDate = anchorDate
            };
            _data.CourseSessions.Add(created);
        }
        else
        {
            _editingCourse.CourseCode = code;
            _editingCourse.Room = room;
            _editingCourse.DayOfWeek = day;
            _editingCourse.StartTime = startFormatted;
            _editingCourse.EndTime = endFormatted;
            _editingCourse.ColorHex = _selectedCourseColor;
            _editingCourse.XpReward = xp;
            _editingCourse.IsBiWeekly = isBiWeekly;
            _editingCourse.BiWeeklyAnchorDate = anchorDate;
        }

        if (CourseSyncColorCheckBox.IsChecked == true)
            TimetableService.ApplyColorToSameCourseCode(_data, code, _selectedCourseColor);

        _data.TimetableSeeded = true;
        _storage.Save(_data);

        _editingCourse = null;
        CourseEditorBorder.Visibility = Visibility.Collapsed;
        RenderTimetableView();
        RenderPomodoroCourseChips();
    }

    private void CourseEditorDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingCourse == null) return;

        _data.CourseSessions.Remove(_editingCourse);
        _storage.Save(_data);

        _editingCourse = null;
        CourseEditorBorder.Visibility = Visibility.Collapsed;
        RenderTimetableView();
        RenderPomodoroCourseChips();
        RefreshAll();
    }

    private void RenderTimetableView()
    {
        DateOnly friday = _timetableWeekMonday.AddDays(4);
        string rangeLabel = _timetableWeekMonday.Month == friday.Month
            ? $"{_timetableWeekMonday.Day} – {friday.Day} {CapitalizeFirst(friday.ToString("MMMM yyyy", TrCulture))}"
            : $"{_timetableWeekMonday.Day} {CapitalizeFirst(_timetableWeekMonday.ToString("MMM", TrCulture))} – {friday.Day} {CapitalizeFirst(friday.ToString("MMM yyyy", TrCulture))}";
        TimetableWeekRangeText.Text = rangeLabel;

        var (attendedCount, activeCount) = TimetableService.GetWeekAttendanceSummary(_data, _timetableWeekMonday);
        TimetableWeekStatsText.Text = $"Bu hafta: {attendedCount}/{activeCount} ders";

        bool isDark = _data.Settings.UseDarkTheme;
        var gridLineBrush = new SolidColorBrush(ParseHexColor(isDark ? "#3F3F46" : "#94A3B8"));
        var hourLabelBrush = new SolidColorBrush(ParseHexColor(isDark ? "#D4D4D8" : "#334155"));
        var headerBgBrush = new SolidColorBrush(ParseHexColor(isDark ? "#27272A" : "#E2E8F0"));
        var timeGutterBgBrush = new SolidColorBrush(ParseHexColor(isDark ? "#18181B" : "#F1F5F9"));

        if (TimetableGridFrame != null)
            TimetableGridFrame.BorderBrush = gridLineBrush;

        TimetableScheduleGrid.Children.Clear();
        TimetableScheduleGrid.ColumnDefinitions.Clear();
        TimetableScheduleGrid.RowDefinitions.Clear();
        TimetableScheduleGrid.SnapsToDevicePixels = true;

        // Columns: Time gutter + Mon..Fri
        TimetableScheduleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        for (int d = 0; d < 5; d++)
            TimetableScheduleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 132 });

        int hourCount = TimetableEndHour - TimetableStartHour; // 8 hours (09:00..17:00)
        TimetableScheduleGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) }); // Day headers
        for (int h = 0; h < hourCount; h++)
            TimetableScheduleGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TimetableHourHeight) });

        var weekdays = new (DayOfWeek Day, string Name)[]
        {
            (DayOfWeek.Monday, "Pazartesi"),
            (DayOfWeek.Tuesday, "Salı"),
            (DayOfWeek.Wednesday, "Çarşamba"),
            (DayOfWeek.Thursday, "Perşembe"),
            (DayOfWeek.Friday, "Cuma")
        };

        // Top-left corner header ("Saat") with crisp vertical & bottom grid lines
        var cornerCell = new Border
        {
            Background = headerBgBrush,
            BorderBrush = gridLineBrush,
            BorderThickness = new Thickness(0, 0, 1, 1),
            Child = new TextBlock
            {
                Text = "SAAT",
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = hourLabelBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetRow(cornerCell, 0);
        Grid.SetColumn(cornerCell, 0);
        TimetableScheduleGrid.Children.Add(cornerCell);

        // Day headers with sharp 1px vertical & bottom borders
        for (int i = 0; i < 5; i++)
        {
            DateOnly dayDate = _timetableWeekMonday.AddDays(i);
            bool isToday = dayDate == _today;

            var headerBorder = new Border
            {
                Background = isToday ? ResBrush("AccentSoftBgBrush") : headerBgBrush,
                BorderBrush = gridLineBrush,
                BorderThickness = new Thickness(0, 0, i < 4 ? 1 : 0, 1),
                Padding = new Thickness(6, 4, 6, 4),
                Child = new StackPanel
                {
                    Orientation = System.Windows.Controls.Orientation.Horizontal,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = weekdays[i].Name,
                            FontSize = 12,
                            FontWeight = FontWeights.Bold,
                            Foreground = isToday ? ResBrush("AccentTextBrush") : ResBrush("TextPrimaryBrush")
                        },
                        new TextBlock
                        {
                            Text = $" · {dayDate.Day} {CapitalizeFirst(dayDate.ToString("MMM", TrCulture))}",
                            FontSize = 11,
                            FontWeight = FontWeights.Medium,
                            Foreground = isToday ? ResBrush("AccentTextBrush") : hourLabelBrush
                        }
                    }
                }
            };
            Grid.SetRow(headerBorder, 0);
            Grid.SetColumn(headerBorder, i + 1);
            TimetableScheduleGrid.Children.Add(headerBorder);
        }

        // Hour labels & sharp 1px horizontal + vertical grid lines
        for (int h = 0; h < hourCount; h++)
        {
            int hour = TimetableStartHour + h;
            var timeGrid = new Grid();
            timeGrid.Children.Add(new TextBlock
            {
                Text = $"{hour:D2}:00",
                FontSize = 11.2,
                FontWeight = FontWeights.SemiBold,
                Foreground = hourLabelBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 8, 0)
            });

            // Show final 17:00 label at bottom of the last row
            if (h == hourCount - 1)
            {
                timeGrid.Children.Add(new TextBlock
                {
                    Text = $"{TimetableEndHour:D2}:00",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = hourLabelBrush,
                    Opacity = 0.85,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 8, 3)
                });
            }

            var timeCell = new Border
            {
                Background = timeGutterBgBrush,
                BorderBrush = gridLineBrush,
                BorderThickness = new Thickness(0, 0, 1, h < hourCount - 1 ? 1 : 0),
                Child = timeGrid
            };
            Grid.SetRow(timeCell, h + 1);
            Grid.SetColumn(timeCell, 0);
            TimetableScheduleGrid.Children.Add(timeCell);

            for (int c = 1; c <= 5; c++)
            {
                var cellGuide = new Border
                {
                    Background = Brushes.Transparent,
                    BorderBrush = gridLineBrush,
                    BorderThickness = new Thickness(0, 0, c < 5 ? 1 : 0, h < hourCount - 1 ? 1 : 0)
                };
                Grid.SetRow(cellGuide, h + 1);
                Grid.SetColumn(cellGuide, c);
                TimetableScheduleGrid.Children.Add(cellGuide);
            }
        }

        // Day columns overlay containers with proportionally positioned course blocks
        for (int i = 0; i < 5; i++)
        {
            DayOfWeek day = weekdays[i].Day;
            DateOnly dayDate = _timetableWeekMonday.AddDays(i);

            var dayLayer = new Grid { Margin = new Thickness(3, 0, 3, 0) };
            Grid.SetRow(dayLayer, 1);
            Grid.SetRowSpan(dayLayer, hourCount);
            Grid.SetColumn(dayLayer, i + 1);

            var daySessions = _data.CourseSessions
                .Where(s => s.DayOfWeek == day)
                .OrderBy(s => s.StartTime, StringComparer.Ordinal)
                .ToList();

            foreach (var session in daySessions)
            {
                dayLayer.Children.Add(CreateCourseBlockElement(session, dayDate));
            }

            TimetableScheduleGrid.Children.Add(dayLayer);
        }
    }

    private UIElement CreateCourseBlockElement(CourseSession session, DateOnly sessionDate)
    {
        if (!TryParseTimeMinutes(session.StartTime, out int startMin)) startMin = TimetableStartHour * 60;
        if (!TryParseTimeMinutes(session.EndTime, out int endMin)) endMin = startMin + 60;

        int clampedStart = Math.Clamp(startMin, TimetableStartHour * 60, TimetableEndHour * 60 - 30);
        int clampedEnd = Math.Clamp(endMin, clampedStart + 30, TimetableEndHour * 60);

        double top = (clampedStart - TimetableStartHour * 60) / 60.0 * TimetableHourHeight;
        double height = Math.Max(54.0, (clampedEnd - clampedStart) / 60.0 * TimetableHourHeight - 5.0);
        bool isCompactBlock = height < 105.0;

        bool isActiveThisWeek = session.IsActiveInWeek(_timetableWeekMonday);
        var record = TimetableService.GetAttendance(_data, session.Id, sessionDate);
        AttendanceStatus status = record?.Status ?? AttendanceStatus.Pending;

        Color accent = ParseHexColor(session.ColorHex);
        Brush cardBg = isActiveThisWeek
            ? new SolidColorBrush(accent)
            : new SolidColorBrush(ParseHexColor("#27272A"));

        Brush cardBorderBrush = !isActiveThisWeek
            ? Brushes.Transparent
            : status == AttendanceStatus.Attended
                ? new SolidColorBrush(ParseHexColor("#86EFAC"))
                : status == AttendanceStatus.Missed
                    ? new SolidColorBrush(ParseHexColor("#FCA5A5"))
                    : new SolidColorBrush(Color.FromArgb(220, 15, 23, 42));

        var card = new Border
        {
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            Margin = new Thickness(1, top + 2, 1, 0),
            Height = height,
            CornerRadius = new CornerRadius(8),
            Background = cardBg,
            BorderBrush = cardBorderBrush,
            BorderThickness = new Thickness(isActiveThisWeek ? (status == AttendanceStatus.Attended ? 1.5 : 1) : 0),
            ClipToBounds = true
        };

        var rootLayer = new Grid();

        // Subtle darkening scrim for Missed sessions so text stays sharp while visually distinct
        if (isActiveThisWeek && status == AttendanceStatus.Missed)
        {
            rootLayer.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(105, 9, 9, 11)),
                IsHitTestVisible = false
            });
        }

        // Crisp dashed outline for inactive bi-weekly sessions ("Bu hafta yok")
        if (!isActiveThisWeek)
        {
            rootLayer.Children.Add(new Rectangle
            {
                RadiusX = 8,
                RadiusY = 8,
                Stroke = new SolidColorBrush(ParseHexColor("#71717A")),
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                Fill = Brushes.Transparent,
                IsHitTestVisible = false
            });
        }

        var body = new Grid { Margin = new Thickness(9, isCompactBlock ? 5 : 7, 7, isCompactBlock ? 5 : 7) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top row: Bold white CourseCode (+ 2H pill) + high-contrast edit button
        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = session.CourseCode,
            FontSize = 12.5,
            FontWeight = FontWeights.Bold,
            Foreground = isActiveThisWeek
                ? Brushes.White
                : new SolidColorBrush(ParseHexColor("#E4E4E7")),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (session.IsBiWeekly)
        {
            titleStack.Children.Add(new Border
            {
                Background = new SolidColorBrush(ParseHexColor("#B30F172A")),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(4.5, 0.5, 4.5, 0.5),
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "2H",
                    FontSize = 9.2,
                    FontWeight = FontWeights.Bold,
                    Foreground = isActiveThisWeek
                        ? Brushes.White
                        : new SolidColorBrush(ParseHexColor("#D4D4D8"))
                }
            });
        }
        Grid.SetColumn(titleStack, 0);
        topRow.Children.Add(titleStack);

        var editBtn = new System.Windows.Controls.Button
        {
            Style = (Style)FindResource("TimetableCardPillButtonStyle"),
            Content = "✎",
            FontSize = 10.5,
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = "Dersi düzenle / rengini değiştir",
            VerticalAlignment = VerticalAlignment.Center
        };
        var capturedForEdit = session;
        editBtn.Click += (_, _) => OpenCourseEditor(capturedForEdit);
        Grid.SetColumn(editBtn, 1);
        topRow.Children.Add(editBtn);

        Grid.SetRow(topRow, 0);
        body.Children.Add(topRow);

        // Middle info: Crisp off-white (#F3F4F6) 12px Room & Time
        string roomAndTime = string.IsNullOrWhiteSpace(session.Room)
            ? $"{session.StartTime}–{session.EndTime}"
            : $"{session.Room} · {session.StartTime}–{session.EndTime}";

        var infoText = new TextBlock
        {
            Text = roomAndTime,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = isActiveThisWeek
                ? new SolidColorBrush(ParseHexColor("#F3F4F6"))
                : new SolidColorBrush(ParseHexColor("#A1A1AA")),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0)
        };
        Grid.SetRow(infoText, 1);
        body.Children.Add(infoText);

        // Bottom row: High-contrast dark pill action buttons / attendance badges
        var actionPanel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 3, 0, 0)
        };

        if (!isActiveThisWeek)
        {
            actionPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(ParseHexColor("#18181B")),
                BorderBrush = new SolidColorBrush(ParseHexColor("#52525B")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                Child = new TextBlock
                {
                    Text = "Bu hafta yok",
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(ParseHexColor("#D4D4D8"))
                }
            });
        }
        else if (status == AttendanceStatus.Pending)
        {
            var attendBtn = CreateTimetableMiniButton(
                $"✓ +{session.XpReward}",
                $"Derse katıldım (+{session.XpReward} ELO)");
            var capSession = session;
            attendBtn.Click += (_, _) => ApplyCourseAttendance(capSession, sessionDate, AttendanceStatus.Attended);
            actionPanel.Children.Add(attendBtn);

            var missBtn = CreateTimetableMiniButton(
                "✕",
                $"Katılmadım (-{RpgEngine.ClampPoints(session.XpReward)} ELO)");
            missBtn.Margin = new Thickness(5, 0, 0, 0);
            missBtn.Click += (_, _) => ApplyCourseAttendance(capSession, sessionDate, AttendanceStatus.Missed);
            actionPanel.Children.Add(missBtn);
        }
        else if (status == AttendanceStatus.Attended)
        {
            int awarded = record?.XpAwarded ?? session.XpReward;
            actionPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(ParseHexColor("#E0064E3B")),
                BorderBrush = new SolidColorBrush(ParseHexColor("#34D399")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = isCompactBlock ? $"✓ +{awarded} ELO" : $"✓ Katıldım (+{awarded} ELO)",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White
                }
            });

            var undoBtn = CreateTimetableMiniButton("↺", "Geri al (ELO geri alınır)");
            undoBtn.Margin = new Thickness(5, 0, 0, 0);
            var capSession = session;
            undoBtn.Click += (_, _) => ApplyCourseAttendance(capSession, sessionDate, AttendanceStatus.Pending);
            actionPanel.Children.Add(undoBtn);
        }
        else // Missed
        {
            int penalty = Math.Abs(record?.XpAwarded ?? session.XpReward);
            actionPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(ParseHexColor("#E07F1D1D")),
                BorderBrush = new SolidColorBrush(ParseHexColor("#FCA5A5")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = isCompactBlock ? $"✕ -{penalty}" : $"✕ Katılmadım (-{penalty} ELO)",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White
                }
            });

            var undoBtn = CreateTimetableMiniButton("↺", $"Geri al (+{penalty} ELO geri gelir)");
            undoBtn.Margin = new Thickness(5, 0, 0, 0);
            var capSession = session;
            undoBtn.Click += (_, _) => ApplyCourseAttendance(capSession, sessionDate, AttendanceStatus.Pending);
            actionPanel.Children.Add(undoBtn);
        }

        Grid.SetRow(actionPanel, 2);
        body.Children.Add(actionPanel);
        rootLayer.Children.Add(body);
        card.Child = rootLayer;
        return card;
    }

    private System.Windows.Controls.Button CreateTimetableMiniButton(string text, string tooltip)
    {
        return new System.Windows.Controls.Button
        {
            Style = (Style)FindResource("TimetableCardPillButtonStyle"),
            Content = text,
            ToolTip = tooltip,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private void ApplyCourseAttendance(CourseSession session, DateOnly date, AttendanceStatus status)
    {
        var (changed, xpDelta) = TimetableService.SetAttendance(_data, session, date, status);
        if (!changed) return;

        _storage.Save(_data);
        RenderTimetableView();
        RefreshAll(checkLevelUp: xpDelta != 0);
    }

    private static bool TryParseTimeMinutes(string input, out int totalMinutes)
    {
        totalMinutes = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;

        string[] parts = input.Split(':');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], out int h) || !int.TryParse(parts[1], out int m)) return false;
        if (h < 0 || h > 23 || m < 0 || m > 59) return false;

        totalMinutes = h * 60 + m;
        return true;
    }

    // ==================== POMODORO TIMER & MP3 AUDIO ====================

    private void OpenPomodoro_Click(object sender, RoutedEventArgs e)
    {
        SyncPomodoroSettingsInputs();
        RenderPomodoroCourseChips();
        UpdatePomodoroUi();
        AnimateOverlayOpen(PomodoroOverlay);
    }

    private void ClosePomodoro_Click(object sender, RoutedEventArgs e)
    {
        PomodoroOverlay.Visibility = Visibility.Collapsed;
    }

    private void RenderPomodoroCourseChips()
    {
        if (PomodoroCourseChipsPanel == null) return;
        PomodoroCourseChipsPanel.Children.Clear();

        var labels = _data.CourseSessions
            .Select(c => c.CourseCode.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        labels.Add("Genel Odak");

        foreach (string label in labels)
        {
            var chip = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("GhostButtonStyle"),
                Content = label,
                FontSize = 10.2,
                Padding = new Thickness(7, 2.5, 7, 2.5),
                Margin = new Thickness(0, 0, 4, 4)
            };
            string cap = label;
            chip.Click += (_, _) =>
            {
                PomodoroLabelBox.Text = cap;
                _pomodoro.SessionLabel = cap;
            };
            PomodoroCourseChipsPanel.Children.Add(chip);
        }
    }

    private void PomodoroLabelBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingPomodoroUi) return;
        _pomodoro.SessionLabel = PomodoroLabelBox.Text.Trim();
        PushDigitalIdSnapshot();
        ScheduleSupabaseSyncFromLocalState();
    }

    private void PomodoroStartPause_Click(object sender, RoutedEventArgs e)
    {
        _pomodoro.ToggleStartPause();
        if (_pomodoro.IsRunning)
            _pomodoroTimer?.Start();
        else
            _pomodoroTimer?.Stop();

        UpdatePomodoroUi();
    }

    private void PomodoroReset_Click(object sender, RoutedEventArgs e)
    {
        _pomodoroTimer?.Stop();
        _pomodoro.ResetCurrentPhase();
        PomodoroStatusText.Text = "Süre sıfırlandı (yarım kalan seans için ELO verilmez).";
        PomodoroStatusText.Foreground = ResBrush("TextSecondaryBrush");
        UpdatePomodoroUi();
    }

    private void PomodoroSwitchPhase_Click(object sender, RoutedEventArgs e)
    {
        _pomodoroTimer?.Stop();
        _pomodoro.SwitchPhase();
        PomodoroStatusText.Text = _pomodoro.CurrentPhase == PomodoroPhase.Focus
            ? $"Odak seansını tamamlayınca +{_pomodoro.XpReward} ELO kazanırsın."
            : "Mola modundasın · Dinlen ve bir sonraki odağa hazırlan.";
        PomodoroStatusText.Foreground = ResBrush("TextSecondaryBrush");
        UpdatePomodoroUi();
    }

    private void PomodoroPreset45_Click(object sender, RoutedEventArgs e) => ApplyPomodoroPreset(45, 15);
    private void PomodoroPreset25_Click(object sender, RoutedEventArgs e) => ApplyPomodoroPreset(25, 5);
    private void PomodoroPreset50_Click(object sender, RoutedEventArgs e) => ApplyPomodoroPreset(50, 10);

    private void ApplyPomodoroPreset(int focusMin, int breakMin)
    {
        _pomodoroTimer?.Stop();
        _pomodoro.ApplyPreset(focusMin, breakMin);
        _data.PomodoroSettings.FocusMinutes = _pomodoro.FocusMinutes;
        _data.PomodoroSettings.BreakMinutes = _pomodoro.BreakMinutes;
        _storage.Save(_data);

        SyncPomodoroSettingsInputs();
        PomodoroStatusText.Text = $"Ön ayar uygulandı: {focusMin} dk odak / {breakMin} dk mola (+{_pomodoro.XpReward} ELO).";
        PomodoroStatusText.Foreground = ResBrush("TextSecondaryBrush");
        UpdatePomodoroUi();
    }

    private void PomodoroApplySettings_Click(object sender, RoutedEventArgs e)
    {
        int focus = int.TryParse(PomodoroFocusMinBox.Text.Trim(), out int f) ? f : _pomodoro.FocusMinutes;
        int brk = int.TryParse(PomodoroBreakMinBox.Text.Trim(), out int b) ? b : _pomodoro.BreakMinutes;
        int xp = int.TryParse(PomodoroXpBox.Text.Trim(), out int x) ? x : _pomodoro.XpReward;

        _pomodoroTimer?.Stop();
        _pomodoro.Configure(focus, brk, xp, resetTimer: true);

        _data.PomodoroSettings.FocusMinutes = _pomodoro.FocusMinutes;
        _data.PomodoroSettings.BreakMinutes = _pomodoro.BreakMinutes;
        _data.PomodoroSettings.XpReward = _pomodoro.XpReward;
        _storage.Save(_data);

        SyncPomodoroSettingsInputs();
        PomodoroStatusText.Text = $"Ayarlar kaydedildi: {_pomodoro.FocusMinutes} dk odak / {_pomodoro.BreakMinutes} dk mola (+{_pomodoro.XpReward} ELO).";
        PomodoroStatusText.Foreground = ResBrush("SuccessTextBrush");
        UpdatePomodoroUi();
    }

    private void PomodoroMute_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingPomodoroUi || _isInitializing) return;
        _data.PomodoroSettings.IsMuted = PomodoroMuteCheckBox.IsChecked == true;
        _storage.Save(_data);
        UpdatePomodoroSoundLabel();
    }

    private void PomodoroPickSound_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pomodoro Bildirim Sesi Seç (.mp3)",
            Filter = "MP3 Ses Dosyaları (*.mp3)|*.mp3|Ses Dosyaları (*.mp3;*.wav)|*.mp3;*.wav|Tüm Dosyalar (*.*)|*.*",
            CheckFileExists = true
        };

        if (dlg.ShowDialog(this) == true)
        {
            _data.PomodoroSettings.SoundPath = dlg.FileName;
            _storage.Save(_data);
            UpdatePomodoroSoundLabel();
        }
    }

    private void PomodoroClearSound_Click(object sender, RoutedEventArgs e)
    {
        _data.PomodoroSettings.SoundPath = string.Empty;
        _storage.Save(_data);
        UpdatePomodoroSoundLabel();
    }

    private void PomodoroTestSound_Click(object sender, RoutedEventArgs e)
    {
        PlayPomodoroSound(ignoreMute: false);
    }

    private void PomodoroTimer_Tick(object? sender, EventArgs e)
    {
        var result = _pomodoro.Tick(_data, 1, _today);
        if (result.PhaseCompleted)
        {
            _pomodoroTimer?.Stop();
            PlayPomodoroSound(ignoreMute: false);

            if (result.CompletedPhase == PomodoroPhase.Focus)
            {
                _storage.Save(_data);
                PomodoroStatusText.Text = result.WeeklyBonusAwarded
                    ? $"Odak tamamlandı! +{result.XpAwarded} ELO + {result.WeeklyBonusElo} Haftalık Hedef Bonusu ELO! · Mola hazır."
                    : $"Odak tamamlandı! +{result.XpAwarded} ELO kazandın · Mola hazır.";
                PomodoroStatusText.Foreground = ResBrush("SuccessTextBrush");
                RefreshAll(checkLevelUp: result.XpAwarded > 0 || result.WeeklyBonusAwarded);
            }
            else
            {
                PomodoroStatusText.Text = $"Mola tamamlandı! Yeni {_pomodoro.FocusMinutes} dk odak seansı hazır.";
                PomodoroStatusText.Foreground = ResBrush("AccentTextBrush");
            }
        }

        UpdatePomodoroUi();
    }

    private void SyncPomodoroSettingsInputs()
    {
        _isUpdatingPomodoroUi = true;
        PomodoroFocusMinBox.Text = _pomodoro.FocusMinutes.ToString(CultureInfo.InvariantCulture);
        PomodoroBreakMinBox.Text = _pomodoro.BreakMinutes.ToString(CultureInfo.InvariantCulture);
        PomodoroXpBox.Text = _pomodoro.XpReward.ToString(CultureInfo.InvariantCulture);
        PomodoroMuteCheckBox.IsChecked = _data.PomodoroSettings.IsMuted;
        if (string.IsNullOrEmpty(PomodoroLabelBox.Text) && !string.IsNullOrEmpty(_pomodoro.SessionLabel))
            PomodoroLabelBox.Text = _pomodoro.SessionLabel;
        UpdatePomodoroSoundLabel();
        _isUpdatingPomodoroUi = false;
    }

    private void UpdatePomodoroSoundLabel()
    {
        string customPath = _data.PomodoroSettings.SoundPath ?? string.Empty;
        string bundledPath = GetBundledPomodoroMp3Path();

        if (!string.IsNullOrWhiteSpace(customPath))
        {
            bool exists = File.Exists(customPath);
            PomodoroSoundFileText.Text = exists
                ? $"Seçili ses: {System.IO.Path.GetFileName(customPath)}"
                : $"Seçili dosya bulunamadı (sistem sesi kullanılacak): {System.IO.Path.GetFileName(customPath)}";
            PomodoroClearSoundBtn.Visibility = Visibility.Visible;
        }
        else if (File.Exists(bundledPath))
        {
            PomodoroSoundFileText.Text = "Varsayılan MP3: Assets\\Sounds\\pomodoro.mp3";
            PomodoroClearSoundBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            PomodoroSoundFileText.Text = "Varsayılan: Sistem bildirim sesi (Assets\\Sounds\\pomodoro.mp3 eklenebilir veya .mp3 seçilebilir)";
            PomodoroClearSoundBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdatePomodoroUi()
    {
        bool isFocus = _pomodoro.CurrentPhase == PomodoroPhase.Focus;
        PomodoroTimerText.Text = _pomodoro.FormattedRemaining;
        PomodoroPhaseText.Text = isFocus ? "ODAK SEANSI" : "MOLA";
        PomodoroPhaseBadge.Background = isFocus
            ? (_pomodoro.IsRunning ? ResBrush("WarpSoftBgBrush") : ResBrush("SubtleSurfaceBrush"))
            : ResBrush("SuccessSoftBgBrush");
        PomodoroPhaseBadge.BorderBrush = isFocus
            ? (_pomodoro.IsRunning ? ResBrush("WarpSoftBorderBrush") : ResBrush("BorderBrushMain"))
            : ResBrush("SuccessSoftBorderBrush");
        PomodoroPhaseText.Foreground = isFocus
            ? (_pomodoro.IsRunning ? ResBrush("WarpTextBrush") : ResBrush("TextSecondaryBrush"))
            : ResBrush("SuccessTextBrush");

        PomodoroSwitchPhaseBtn.Content = isFocus ? "Molaya Geç" : "Odağa Geç";

        double trackWidth = PomodoroProgressTrack.ActualWidth > 0 ? PomodoroProgressTrack.ActualWidth : 408.0;
        double targetBarW = Math.Clamp(trackWidth * _pomodoro.ProgressRatio, 0, trackWidth);
        SetBarWidth(PomodoroProgressFill, targetBarW, animate: true);
        PomodoroProgressFill.Background = isFocus
            ? (_pomodoro.IsRunning ? ResBrush("WarpActiveGrad") : ResBrush("PrimaryBtnBgBrush"))
            : ResBrush("SuccessBrush");

        UpdateWarpPomodoroHalo(_pomodoro.IsRunning, isFocus);

        // Header live countdown badge next to 'Bugüne Dön'
        if (_pomodoro.IsRunning)
        {
            PomodoroLiveBadge.Visibility = Visibility.Visible;
            PomodoroLiveBadge.Background = isFocus ? ResBrush("AccentBrush") : ResBrush("SuccessBrush");
            PomodoroLiveTimeText.Text = _pomodoro.FormattedRemaining;
        }
        else
        {
            PomodoroLiveBadge.Visibility = Visibility.Collapsed;
        }

        // Today's Pomodoro summary
        var todaySessions = PomodoroService.GetUnifiedPomodoroEntries(_data)
            .Where(p => DateOnly.FromDateTime(p.CompletedAt) == _today)
            .ToList();
        int todayElo = todaySessions.Sum(p => Math.Max(0, p.EloEarned));
        PomodoroTodayStatsText.Text = $"Bugün: {todaySessions.Count} odak seansı · +{todayElo} ELO";
        PushDigitalIdSnapshot();
        ScheduleSupabaseSyncFromLocalState();
    }

    private static string GetBundledPomodoroMp3Path()
    {
        return System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Sounds", "pomodoro.mp3");
    }

    private void PlayPomodoroSound(bool ignoreMute)
    {
        if (!ignoreMute && _data.PomodoroSettings.IsMuted)
            return;

        string? mp3Path = null;
        if (!string.IsNullOrWhiteSpace(_data.PomodoroSettings.SoundPath) && File.Exists(_data.PomodoroSettings.SoundPath))
            mp3Path = _data.PomodoroSettings.SoundPath;
        else
        {
            string bundled = GetBundledPomodoroMp3Path();
            if (File.Exists(bundled))
                mp3Path = bundled;
        }

        if (!string.IsNullOrEmpty(mp3Path))
        {
            try
            {
                _pomodoroPlayer ??= new MediaPlayer();
                _pomodoroPlayer.Stop();
                _pomodoroPlayer.Open(new Uri(mp3Path, UriKind.Absolute));
                _pomodoroPlayer.Volume = 1.0;
                _pomodoroPlayer.Play();
                return;
            }
            catch
            {
                // Fall back gracefully to built-in system sound
            }
        }

        try
        {
            SystemSounds.Exclamation.Play();
        }
        catch { }
    }
}
