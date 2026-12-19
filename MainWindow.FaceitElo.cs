using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using RotaElo.Models;
using RotaElo.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace RotaElo;

public partial class MainWindow
{
    /// <summary>
    /// Creates a crisp, high-contrast FACEIT-style circular progress Level 1-10 badge
    /// with zero external dependencies using WPF vector Geometry.
    /// </summary>
    private UIElement CreateFaceitLevelBadge(EloLevelInfo info, double size)
    {
        double stroke = Math.Max(2.4, Math.Round(size * 0.115, 1));
        double center = size / 2.0;
        double radius = center - stroke / 2.0 - 0.5;
        Color tierColor = ParseHexColor(info.ColorHex);
        var tierBrush = new SolidColorBrush(tierColor);
        tierBrush.Freeze();

        var grid = new Grid
        {
            Width = size,
            Height = size,
            SnapsToDevicePixels = true
        };

        // Solid matte dark circular core (opaque & high contrast)
        grid.Children.Add(new Ellipse
        {
            Width = size,
            Height = size,
            Fill = HexBrush("#141519")
        });

        // Background track ring
        grid.Children.Add(new Ellipse
        {
            Width = radius * 2.0,
            Height = radius * 2.0,
            Stroke = HexBrush("#2E313A"),
            StrokeThickness = stroke,
            Fill = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        // Progress arc (full circle at Level 10 or >= 99.5%)
        double ratio = Math.Clamp(info.ProgressPercent / 100.0, 0.0, 1.0);
        if (info.Level >= 10 || ratio >= 0.995)
        {
            grid.Children.Add(new Ellipse
            {
                Width = radius * 2.0,
                Height = radius * 2.0,
                Stroke = tierBrush,
                StrokeThickness = stroke,
                Fill = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        else if (ratio > 0.005)
        {
            // Arc starts at 12 o'clock (-90 deg) and sweeps clockwise
            double angleDeg = ratio * 360.0;
            double startRad = -Math.PI / 2.0;
            double endRad = startRad + (angleDeg * Math.PI / 180.0);

            var startPt = new Point(center + radius * Math.Cos(startRad), center + radius * Math.Sin(startRad));
            var endPt = new Point(center + radius * Math.Cos(endRad), center + radius * Math.Sin(endRad));

            var fig = new PathFigure { StartPoint = startPt, IsClosed = false, IsFilled = false };
            fig.Segments.Add(new ArcSegment
            {
                Point = endPt,
                Size = new Size(radius, radius),
                IsLargeArc = angleDeg > 180.0,
                SweepDirection = SweepDirection.Clockwise,
                IsStroked = true
            });

            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            geo.Freeze();

            grid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geo,
                Stroke = tierBrush,
                StrokeThickness = stroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
        }

        // Bold centered level number (1..10)
        grid.Children.Add(new TextBlock
        {
            Text = info.Level.ToString(CultureInfo.InvariantCulture),
            FontSize = info.Level >= 10 ? size * 0.36 : size * 0.44,
            FontWeight = FontWeights.ExtraBold,
            Foreground = tierBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        return grid;
    }

    private static string FormatEloNumber(int elo)
    {
        return elo.ToString("N0", CultureInfo.InvariantCulture);
    }

    private void OpenProfileBadge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        OpenProfile_Click(sender, e);
    }

    private void RenderHeaderAndStripFaceitElo(EloLevelInfo eloInfo)
    {
        var tierBrush = HexBrush(eloInfo.ColorHex);
        string formattedElo = FormatEloNumber(eloInfo.Elo);

        // Title bar badge (mini FACEIT ring + Elo text)
        if (HeaderFaceitBadgeHost != null)
            HeaderFaceitBadgeHost.Child = CreateFaceitLevelBadge(eloInfo, 22);

        LevelBadgeText.Text = $"{formattedElo} ELO";
        LevelBadgeText.Foreground = tierBrush;

        // Row 2 strip (medium FACEIT ring + Elo summary + colored progress bar)
        if (MainFaceitBadgeHost != null)
            MainFaceitBadgeHost.Child = CreateFaceitLevelBadge(eloInfo, 34);

        // Apple Sidebar mini profile card
        if (SidebarFaceitBadgeHost != null)
            SidebarFaceitBadgeHost.Child = CreateFaceitLevelBadge(eloInfo, 34);
        if (SidebarUserNameText != null)
            SidebarUserNameText.Text = string.IsNullOrWhiteSpace(_data.Settings.DisplayName)
                ? "RotaElo"
                : _data.Settings.DisplayName.Trim();
        if (SidebarEloSummaryText != null)
        {
            SidebarEloSummaryText.Text = $"{formattedElo} ELO · Lvl {eloInfo.Level}";
            SidebarEloSummaryText.Foreground = tierBrush;
        }

        if (eloInfo.NextLevelElo.HasValue)
        {
            XpSummaryText.Text = $"{formattedElo} ELO  ·  Level {eloInfo.Level}";
            XpNextText.Text = $"{eloInfo.EloToNextLevel} ELO → Lvl {eloInfo.Level + 1}";
        }
        else
        {
            XpSummaryText.Text = $"{formattedElo} ELO  ·  Level 10 (MAX)";
            XpNextText.Text = "2,001+ ELO · FACEIT Level 10";
        }

        XpNextText.Foreground = tierBrush;
        XpBarFill.Background = tierBrush;
    }

    private void ShowRankChangeToast(EloLevelInfo eloInfo, bool isRankUp)
    {
        LevelUpToastBadgeText.Text = isRankUp ? "RANK UP" : "DERANK";
        LevelUpToastBadgeText.Foreground = isRankUp ? HexBrush("#22C55E") : HexBrush("#EF4444");
        LevelUpToastText.Text = $"Level {eloInfo.Level} · {FormatEloNumber(eloInfo.Elo)} ELO";
        LevelUpToast.BorderBrush = HexBrush(eloInfo.ColorHex);
        LevelUpToast.Visibility = Visibility.Visible;
        LevelUpToast.Opacity = 0;

        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220));
        LevelUpToast.BeginAnimation(OpacityProperty, fadeIn);

        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void RenderProfileFaceitCard(EloLevelInfo eloInfo)
    {
        var tierBrush = HexBrush(eloInfo.ColorHex);
        string formattedElo = FormatEloNumber(eloInfo.Elo);
        int peakElo = Math.Max(eloInfo.Elo, _data.PeakElo);
        int winStreak = EloService.GetCurrentWinStreak(_data, _today);

        // Header rank badge inside Profile
        ProfileHeaderRankText.Text = $"Lvl {eloInfo.Level} · {formattedElo} ELO";
        ProfileHeaderRankText.Foreground = tierBrush;

        // Large FACEIT badge
        ProfileFaceitBadgeHost.Child = CreateFaceitLevelBadge(eloInfo, 68);

        ProfileCurrentEloText.Text = $"{formattedElo} ELO";
        ProfileCurrentEloText.Foreground = tierBrush;
        ProfileFaceitLevelTagText.Text = $"FACEIT LEVEL {eloInfo.Level}";
        ProfileFaceitLevelTagText.Foreground = tierBrush;

        ProfileNextEloText.Text = eloInfo.NextLevelElo.HasValue
            ? $"{eloInfo.EloToNextLevel} ELO → Lvl {eloInfo.Level + 1} ({FormatEloNumber(eloInfo.NextLevelElo.Value)} ELO)"
            : "Maksimum Seviye (Level 10 · 2,001+ ELO)";

        ProfilePeakEloText.Text = $"{FormatEloNumber(peakElo)} ELO";
        ProfileWinStreakText.Text = winStreak >= EloService.WinStreakThreshold
            ? $"{winStreak}W (+10 ELO/gün)"
            : $"{winStreak}W";
        ProfileWinStreakText.Foreground = winStreak >= EloService.WinStreakThreshold
            ? HexBrush("#22C55E")
            : ResBrush("TextPrimaryBrush");

        // Season 0 Legacy XP badge (only visible if user migrated from legacy XP > 0)
        if (_data.LegacySeason0Xp > 0)
        {
            ProfileLegacyXpBadge.Visibility = Visibility.Visible;
            ProfileLegacyXpText.Text = $"Sezon 0 Legacy XP: {_data.LegacySeason0Xp:N0} XP";
        }
        else
        {
            ProfileLegacyXpBadge.Visibility = Visibility.Collapsed;
        }

        // Progress bar inside FACEIT card
        ProfileEloBarFill.Background = tierBrush;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            if (ProfileEloBarFill.Parent is FrameworkElement parent && parent.ActualWidth > 0)
                ProfileEloBarFill.Width = Math.Clamp(parent.ActualWidth * (eloInfo.ProgressPercent / 100.0), 0, parent.ActualWidth);
        }));

        // Last 10 Days W / L Form Boxes
        ProfileFormPanel.Children.Clear();
        var recentForm = EloService.GetRecentForm(_data, _today, count: 10);
        foreach (var entry in recentForm)
        {
            bool isWin = entry.Result == "W";
            bool isLoss = entry.Result == "L";
            string tipStatus = isWin ? "Win (Tüm zorunlu alışkanlıklar tamam, ders kaçırma yok)"
                : isLoss ? "Loss (Elo cezası alındı)"
                : entry.Date == _today ? "Bugün devam ediyor" : "Kayıt yok";

            var box = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 0, 5, 0),
                Background = isWin ? HexBrush("#16A34A") : isLoss ? HexBrush("#DC2626") : HexBrush("#27272A"),
                BorderBrush = entry.Date == _today
                    ? Brushes.White
                    : isWin ? HexBrush("#4ADE80") : isLoss ? HexBrush("#F87171") : HexBrush("#3F3F46"),
                BorderThickness = new Thickness(entry.Date == _today ? 1.5 : 1),
                ToolTip = $"{entry.Date:dd MMM yyyy (ddd)} · {tipStatus}",
                Child = new TextBlock
                {
                    Text = entry.Result,
                    FontSize = 11.5,
                    FontWeight = FontWeights.ExtraBold,
                    Foreground = (isWin || isLoss) ? Brushes.White : HexBrush("#71717A"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            ProfileFormPanel.Children.Add(box);
        }

        // Recent Elo History list (latest 8 entries)
        ProfileEloHistoryPanel.Children.Clear();
        var history = (_data.EloHistory ?? []).Take(8).ToList();
        if (history.Count == 0)
        {
            ProfileEloHistoryPanel.Children.Add(new TextBlock
            {
                Text = "Henüz Elo hareketi yok. Görev, alışkanlık, ders veya Pomodoro tamamladıkça burada görünecek.",
                FontSize = 11,
                Foreground = ResBrush("TextMutedBrush"),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var item in history)
        {
            bool isPos = item.Delta >= 0;
            string deltaStr = isPos ? $"+{item.Delta} ELO" : $"{item.Delta} ELO";

            var row = new Border
            {
                Background = HexBrush("#1E1F22"),
                BorderBrush = HexBrush("#2F3136"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 0, 4)
            };

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var deltaPill = new Border
            {
                Background = isPos ? HexBrush("#14532D") : HexBrush("#7F1D1D"),
                BorderBrush = isPos ? HexBrush("#22C55E") : HexBrush("#EF4444"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 1.5, 5, 1.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = deltaStr,
                    FontSize = 10.2,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White
                }
            };
            Grid.SetColumn(deltaPill, 0);
            rowGrid.Children.Add(deltaPill);

            var reasonTxt = new TextBlock
            {
                Text = item.Reason,
                FontSize = 11.2,
                FontWeight = FontWeights.Medium,
                Foreground = ResBrush("TextPrimaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 8, 0)
            };
            Grid.SetColumn(reasonTxt, 1);
            rowGrid.Children.Add(reasonTxt);

            var rightTxt = new TextBlock
            {
                Text = $"→ {FormatEloNumber(item.NewElo)}  ·  {item.Date:dd.MM HH:mm}",
                FontSize = 10.2,
                Foreground = ResBrush("TextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(rightTxt, 2);
            rowGrid.Children.Add(rightTxt);

            row.Child = rowGrid;
            ProfileEloHistoryPanel.Children.Add(row);
        }
    }

    private void RenderProfileWeeklyPomodoroCard()
    {
        var stats = PomodoroService.CalculateWeeklyStats(_data, _today);

        string rangeLabel = stats.WeekMonday.Month == stats.WeekSunday.Month
            ? $"{stats.WeekMonday.Day} – {stats.WeekSunday.Day} {CapitalizeFirst(stats.WeekSunday.ToString("MMM yyyy", TrCulture))}"
            : $"{stats.WeekMonday.Day} {CapitalizeFirst(stats.WeekMonday.ToString("MMM", TrCulture))} – {stats.WeekSunday.Day} {CapitalizeFirst(stats.WeekSunday.ToString("MMM yyyy", TrCulture))}";
        ProfilePomoWeekRangeText.Text = rangeLabel;

        ProfilePomoGoalSummaryText.Text = $"Hedef: {stats.CompletedSessions} / {stats.GoalSessions} seans";
        ProfilePomoGoalBox.Text = stats.GoalSessions.ToString(CultureInfo.InvariantCulture);

        ProfilePomoSessionsText.Text = $"{stats.CompletedSessions} seans";
        ProfilePomoMinutesText.Text = PomodoroService.FormatDurationTr(stats.TotalMinutes);
        ProfilePomoEloText.Text = $"+{stats.TotalElo} ELO";
        ProfilePomoEloSubText.Text = stats.WeeklyBonusAwarded
            ? $"+{stats.SessionElo} seans · +{stats.BonusElo} bonus"
            : "seans kazancı";

        // 7-Day Mini Vertical Bar Chart (Pzt..Paz)
        ProfilePomoBarChartGrid.Children.Clear();
        int maxMinutes = Math.Max(45, stats.DailyStats.Max(d => d.TotalMinutes));
        const double maxBarHeight = 60.0;

        foreach (var day in stats.DailyStats)
        {
            bool isToday = day.Date == _today;
            bool hasData = day.TotalMinutes > 0;
            double barHeight = hasData
                ? Math.Clamp(day.TotalMinutes * maxBarHeight / maxMinutes, 10.0, maxBarHeight)
                : 4.0;

            string topLabel = hasData
                ? (day.TotalMinutes >= 60 ? PomodoroService.FormatDurationTr(day.TotalMinutes) : $"{day.TotalMinutes}dk")
                : "0";

            string tip = hasData
                ? $"{day.Date:d MMM yyyy} ({day.ShortDayName})\n{day.SessionCount} seans · {PomodoroService.FormatDurationTr(day.TotalMinutes)} · +{day.EloEarned} ELO"
                : $"{day.Date:d MMM yyyy} ({day.ShortDayName})\nHenüz odak seansı yok";

            var colGrid = new Grid
            {
                Margin = new Thickness(4, 0, 4, 0),
                Background = Brushes.Transparent,
                ToolTip = tip
            };
            colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) }); // top minute label
            colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // bar area
            colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) }); // weekday label

            var valueTxt = new TextBlock
            {
                Text = topLabel,
                FontSize = 9.5,
                FontWeight = hasData ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = hasData
                    ? (isToday ? HexBrush("#DDD6FE") : HexBrush("#E4E4E7"))
                    : HexBrush("#52525B"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(valueTxt, 0);
            colGrid.Children.Add(valueTxt);

            var barBorder = new Border
            {
                Width = 22,
                Height = barHeight,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = hasData ? new CornerRadius(5, 5, 2, 2) : new CornerRadius(2),
                Background = hasData
                    ? (isToday ? HexBrush("#A78BFA") : HexBrush("#8B5CF6"))
                    : HexBrush("#27272A"),
                BorderBrush = isToday
                    ? (hasData ? Brushes.White : HexBrush("#7C6EF6"))
                    : Brushes.Transparent,
                BorderThickness = new Thickness(isToday ? 1.2 : 0)
            };
            Grid.SetRow(barBorder, 1);
            colGrid.Children.Add(barBorder);

            var dayTxt = new TextBlock
            {
                Text = day.ShortDayName,
                FontSize = 10.5,
                FontWeight = isToday ? FontWeights.Bold : FontWeights.Medium,
                Foreground = isToday ? HexBrush("#C4BFFA") : HexBrush("#A1A1AA"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 3, 0, 0)
            };
            Grid.SetRow(dayTxt, 2);
            colGrid.Children.Add(dayTxt);

            ProfilePomoBarChartGrid.Children.Add(colGrid);
        }

        // Goal progress bar & +100 Bonus ELO badge
        int remaining = Math.Max(0, stats.GoalSessions - stats.CompletedSessions);
        bool goalMet = stats.CompletedSessions >= stats.GoalSessions;

        if (stats.WeeklyBonusAwarded)
        {
            ProfilePomoGoalRemainingText.Text = $"✓ Haftalık hedef tamamlandı ({stats.CompletedSessions}/{stats.GoalSessions} seans)!";
            ProfilePomoGoalRemainingText.Foreground = HexBrush("#4ADE80");
            ProfilePomoBonusBadge.Background = HexBrush("#14532D");
            ProfilePomoBonusBadge.BorderBrush = HexBrush("#22C55E");
            ProfilePomoBonusBadgeText.Text = "✓ +100 Bonus ELO Kazanıldı";
            ProfilePomoBonusBadgeText.Foreground = Brushes.White;
        }
        else if (goalMet)
        {
            ProfilePomoGoalRemainingText.Text = "Hedefe ulaşıldı!";
            ProfilePomoGoalRemainingText.Foreground = HexBrush("#4ADE80");
            ProfilePomoBonusBadge.Background = HexBrush("#14532D");
            ProfilePomoBonusBadge.BorderBrush = HexBrush("#22C55E");
            ProfilePomoBonusBadgeText.Text = "+100 Bonus ELO Hazır";
            ProfilePomoBonusBadgeText.Foreground = Brushes.White;
        }
        else
        {
            ProfilePomoGoalRemainingText.Text = $"Haftalık +100 Bonus ELO için {remaining} seans kaldı";
            ProfilePomoGoalRemainingText.Foreground = HexBrush("#D4D4D8");
            ProfilePomoBonusBadge.Background = HexBrush("#27272A");
            ProfilePomoBonusBadge.BorderBrush = HexBrush("#3F3F46");
            ProfilePomoBonusBadgeText.Text = "+100 Bonus ELO";
            ProfilePomoBonusBadgeText.Foreground = HexBrush("#EAB308");
        }

        double goalRatio = stats.GoalSessions > 0
            ? Math.Clamp(stats.CompletedSessions * 1.0 / stats.GoalSessions, 0.0, 1.0)
            : 0.0;
        ProfilePomoGoalBarFill.Background = (stats.WeeklyBonusAwarded || goalMet)
            ? HexBrush("#22C55E")
            : HexBrush("#8B5CF6");

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            if (ProfilePomoGoalBarFill.Parent is FrameworkElement parent && parent.ActualWidth > 0)
                ProfilePomoGoalBarFill.Width = Math.Clamp(parent.ActualWidth * goalRatio, 0, parent.ActualWidth);
        }));
    }

    private void SaveProfilePomoGoal_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(ProfilePomoGoalBox.Text.Trim(), out int parsed))
            parsed = PomodoroService.DefaultWeeklyGoalSessions;

        _data.WeeklyPomodoroGoalSessions = PomodoroService.ClampWeeklyGoal(parsed);
        var (bonusAwarded, _) = PomodoroService.CheckAndAwardWeeklyGoalBonus(_data, _today);
        _storage.Save(_data);

        RefreshAll(checkLevelUp: bonusAwarded);
        RenderProfileView();
    }
}
