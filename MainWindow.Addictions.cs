using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RotaElo.Models;
using RotaElo.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;

namespace RotaElo;

public partial class MainWindow
{
    private DateOnly _addictionsSelectedDate = DateOnly.FromDateTime(DateTime.Today);
    private AddictionItem? _editingAddiction;

    private void InitializeAddictions()
    {
        if (AddictionService.EnsureDefaultAddictions(_data))
            _storage.Save(_data);

        _addictionsSelectedDate = _today;
    }

    private void OpenAddictions_Click(object sender, RoutedEventArgs e)
    {
        if (AddictionService.EnsureDefaultAddictions(_data))
            _storage.Save(_data);

        _addictionsSelectedDate = _today;
        _editingAddiction = null;
        AddictionEditorBorder.Visibility = Visibility.Collapsed;
        RenderAddictionsView();
        AddictionsOverlay.Visibility = Visibility.Visible;
    }

    private void OpenAddictionsFromProfile_Click(object sender, RoutedEventArgs e)
    {
        ProfileOverlay.Visibility = Visibility.Collapsed;
        OpenAddictions_Click(sender, e);
    }

    private void CloseAddictions_Click(object sender, RoutedEventArgs e)
    {
        AddictionsOverlay.Visibility = Visibility.Collapsed;
    }

    private void AddictionsPrevDay_Click(object sender, RoutedEventArgs e)
    {
        _addictionsSelectedDate = _addictionsSelectedDate.AddDays(-1);
        RenderAddictionsView();
    }

    private void AddictionsToday_Click(object sender, RoutedEventArgs e)
    {
        _addictionsSelectedDate = _today;
        RenderAddictionsView();
    }

    private void AddictionsNextDay_Click(object sender, RoutedEventArgs e)
    {
        if (_addictionsSelectedDate < _today)
        {
            _addictionsSelectedDate = _addictionsSelectedDate.AddDays(1);
            RenderAddictionsView();
        }
    }

    // ==================== ADD / EDIT CARD FORM ====================

    private void AddictionNewCard_Click(object sender, RoutedEventArgs e)
    {
        OpenAddictionEditor(null);
    }

    private void OpenAddictionEditor(AddictionItem? item)
    {
        _editingAddiction = item;
        AddictionEditorFeedbackText.Text = string.Empty;

        if (item == null)
        {
            AddictionEditorTitleText.Text = "Yeni Takip Kartı Ekle";
            AddictionNameBox.Text = string.Empty;
            AddictionTypeCounter.IsChecked = true;
            AddictionUnitBox.Text = "Adet";
            AddictionPackSizeBox.Text = "1";
            AddictionPriceBox.Text = "0";
            AddictionLimitBox.Text = "0";
            AddictionCleanEloBox.Text = "15";
            AddictionPenaltyEloBox.Text = "20";
            AddictionDeleteBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            AddictionEditorTitleText.Text = $"Kartı Düzenle — {item.Name}";
            AddictionNameBox.Text = item.Name;
            AddictionTypeCounter.IsChecked = item.TrackerType == AddictionTrackerType.Counter;
            AddictionTypeCleanStreak.IsChecked = item.TrackerType == AddictionTrackerType.CleanStreak;
            AddictionTypeDuration.IsChecked = item.TrackerType == AddictionTrackerType.Duration;
            AddictionUnitBox.Text = item.UnitName;
            int packSize = Math.Max(1, item.UnitsPerPack);
            AddictionPackSizeBox.Text = packSize.ToString(CultureInfo.InvariantCulture);
            decimal displayPrice = packSize > 1 ? item.PackPriceTl : item.UnitPriceTl;
            AddictionPriceBox.Text = displayPrice.ToString("0.##", CultureInfo.InvariantCulture);
            AddictionLimitBox.Text = item.DailyLimit.ToString(CultureInfo.InvariantCulture);
            AddictionCleanEloBox.Text = Math.Abs(item.CleanEloReward).ToString(CultureInfo.InvariantCulture);
            AddictionPenaltyEloBox.Text = Math.Abs(item.PenaltyElo).ToString(CultureInfo.InvariantCulture);
            AddictionDeleteBtn.Visibility = Visibility.Visible;
        }

        UpdateAddictionEditorFieldsVisibility();
        AddictionEditorBorder.Visibility = Visibility.Visible;
        AddictionNameBox.Focus();
    }

    private void AddictionType_Changed(object sender, RoutedEventArgs e)
    {
        UpdateAddictionEditorFieldsVisibility();
    }

    private void UpdateAddictionEditorFieldsVisibility()
    {
        if (AddictionUnitField == null || AddictionPackSizeField == null || AddictionPriceField == null || AddictionLimitField == null)
            return;

        if (AddictionTypeCleanStreak.IsChecked == true)
        {
            AddictionUnitField.Visibility = Visibility.Collapsed;
            AddictionPackSizeField.Visibility = Visibility.Collapsed;
            AddictionPriceField.Visibility = Visibility.Collapsed;
            AddictionLimitField.Visibility = Visibility.Collapsed;
        }
        else if (AddictionTypeDuration.IsChecked == true)
        {
            AddictionUnitField.Visibility = Visibility.Collapsed;
            AddictionPackSizeField.Visibility = Visibility.Collapsed;
            AddictionPriceField.Visibility = Visibility.Collapsed;
            AddictionLimitField.Visibility = Visibility.Visible;
            AddictionLimitLabelText.Text = "GÜNLÜK LİMİT (DK)";
        }
        else
        {
            AddictionUnitField.Visibility = Visibility.Visible;
            AddictionPackSizeField.Visibility = Visibility.Visible;
            AddictionPriceField.Visibility = Visibility.Visible;
            AddictionLimitField.Visibility = Visibility.Visible;
            AddictionPriceLabelText.Text = "PAKET / BİRİM TL";
            AddictionLimitLabelText.Text = "GÜNLÜK LİMİT";
        }
    }

    private void AddictionEditorCancel_Click(object sender, RoutedEventArgs e)
    {
        _editingAddiction = null;
        AddictionEditorBorder.Visibility = Visibility.Collapsed;
    }

    private void AddictionEditorSave_Click(object sender, RoutedEventArgs e)
    {
        string name = AddictionNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            AddictionEditorFeedbackText.Text = "Kart adı boş bırakılamaz.";
            return;
        }

        AddictionTrackerType type = AddictionTypeCleanStreak.IsChecked == true
            ? AddictionTrackerType.CleanStreak
            : AddictionTypeDuration.IsChecked == true
                ? AddictionTrackerType.Duration
                : AddictionTrackerType.Counter;

        string unitName = type == AddictionTrackerType.Duration
            ? "dk"
            : type == AddictionTrackerType.CleanStreak
                ? "Gün"
                : string.IsNullOrWhiteSpace(AddictionUnitBox.Text) ? "Adet" : AddictionUnitBox.Text.Trim();

        int packSize = type == AddictionTrackerType.Counter && int.TryParse(AddictionPackSizeBox.Text.Trim(), out int ps)
            ? Math.Clamp(ps, 1, 100)
            : 1;

        decimal enteredPrice = 0m;
        if (type == AddictionTrackerType.Counter)
        {
            string rawPrice = AddictionPriceBox.Text.Trim().Replace(',', '.');
            if (!decimal.TryParse(rawPrice, NumberStyles.Any, CultureInfo.InvariantCulture, out enteredPrice) || enteredPrice < 0m)
            {
                AddictionEditorFeedbackText.Text = "Geçerli bir TL fiyatı gir (örn. 120).";
                return;
            }
        }
        decimal unitPrice = packSize > 1 ? Math.Round(enteredPrice / packSize, 4) : enteredPrice;

        int dailyLimit = 0;
        if (type != AddictionTrackerType.CleanStreak)
        {
            if (!int.TryParse(AddictionLimitBox.Text.Trim(), out dailyLimit) || dailyLimit < 0)
            {
                AddictionEditorFeedbackText.Text = "Geçerli bir günlük limit gir (0 veya üzeri).";
                return;
            }
        }

        int cleanElo = int.TryParse(AddictionCleanEloBox.Text.Trim(), out int ce) ? Math.Clamp(ce, 0, 500) : 15;
        int penaltyElo = int.TryParse(AddictionPenaltyEloBox.Text.Trim(), out int pe) ? Math.Clamp(pe, 0, 500) : 20;

        if (_editingAddiction == null)
        {
            _data.AddictionItems.Add(new AddictionItem
            {
                Name = name,
                TrackerType = type,
                UnitName = unitName,
                UnitsPerPack = packSize,
                UnitPriceTl = unitPrice,
                DailyLimit = dailyLimit,
                CleanEloReward = cleanElo,
                PenaltyElo = penaltyElo,
                ColorHex = type switch
                {
                    AddictionTrackerType.CleanStreak => "#22C55E",
                    AddictionTrackerType.Duration => "#3B82F6",
                    _ => "#8B5CF6"
                }
            });
        }
        else
        {
            _editingAddiction.Name = name;
            _editingAddiction.TrackerType = type;
            _editingAddiction.UnitName = unitName;
            _editingAddiction.UnitsPerPack = packSize;
            _editingAddiction.UnitPriceTl = unitPrice;
            _editingAddiction.DailyLimit = dailyLimit;
            _editingAddiction.CleanEloReward = cleanElo;
            _editingAddiction.PenaltyElo = penaltyElo;
        }

        _data.AddictionsSeeded = true;
        _storage.Save(_data);

        _editingAddiction = null;
        AddictionEditorBorder.Visibility = Visibility.Collapsed;
        RenderAddictionsView();
        if (ProfileOverlay.Visibility == Visibility.Visible)
            RenderProfileView();
    }

    private void AddictionEditorDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingAddiction == null) return;
        _data.AddictionItems.Remove(_editingAddiction);
        _storage.Save(_data);

        _editingAddiction = null;
        AddictionEditorBorder.Visibility = Visibility.Collapsed;
        RenderAddictionsView();
        if (ProfileOverlay.Visibility == Visibility.Visible)
            RenderProfileView();
    }

    // ==================== RENDER ADDICTIONS CARDS ====================

    private void RenderAddictionsView()
    {
        string dateText = CapitalizeWords(_addictionsSelectedDate.ToString("d MMMM yyyy, dddd", TrCulture));
        AddictionsDateTitleText.Text = _addictionsSelectedDate == _today ? $"{dateText} (Bugün)" : dateText;

        var activeItems = (_data.AddictionItems ?? []).Where(i => !i.IsArchived).ToList();
        string dateKey = RpgEngine.ToDateKey(_addictionsSelectedDate);
        int dayNetElo = (_data.AddictionLogs ?? [])
            .Where(l => string.Equals(l.DateKey, dateKey, StringComparison.Ordinal))
            .Sum(l => l.EloDeltaApplied);

        AddictionsDayEloSummaryText.Text = dayNetElo > 0
            ? $"Seçili gün net: +{dayNetElo} ELO"
            : dayNetElo < 0
                ? $"Seçili gün net: {dayNetElo} ELO"
                : "Seçili gün net: 0 ELO";
        AddictionsDayEloSummaryText.Foreground = dayNetElo > 0
            ? HexBrush("#4ADE80")
            : dayNetElo < 0
                ? HexBrush("#F87171")
                : HexBrush("#D4D4D8");

        AddictionsCardsGrid.Children.Clear();
        foreach (var item in activeItems)
        {
            AddictionsCardsGrid.Children.Add(CreateAddictionCardElement(item, _addictionsSelectedDate));
        }
    }

    private UIElement CreateAddictionCardElement(AddictionItem item, DateOnly date)
    {
        var log = AddictionService.GetLog(_data, item.Id, date);
        int val = log?.Value ?? 0;
        AddictionDayStatus status = log?.Status ?? AddictionDayStatus.Pending;
        int eloApplied = log?.EloDeltaApplied ?? 0;

        bool isClean = status == AddictionDayStatus.Clean;
        bool isBroken = status == AddictionDayStatus.Broken;

        Brush cardBorder = isClean
            ? HexBrush("#22C55E")
            : isBroken
                ? HexBrush("#EF4444")
                : HexBrush("#3F3F46");

        var card = new Border
        {
            Background = HexBrush("#18181B"),
            BorderBrush = cardBorder,
            BorderThickness = new Thickness(isClean || isBroken ? 1.6 : 1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(5)
        };

        var root = new StackPanel();

        // Top Header: Name + Status Pill + Edit Button
        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftTitle.Children.Add(new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            Background = HexBrush(item.ColorHex),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        leftTitle.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(leftTitle, 0);
        header.Children.Add(leftTitle);

        var rightHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (isClean)
        {
            string cleanLabel = item.TrackerType == AddictionTrackerType.CleanStreak
                ? $"✓ Temiz (0) · +{Math.Abs(eloApplied > 0 ? eloApplied : item.CleanEloReward)} ELO"
                : $"✓ Temiz (+{Math.Abs(eloApplied > 0 ? eloApplied : item.CleanEloReward)} ELO)";
            rightHeader.Children.Add(CreateStatusPill(cleanLabel, "#14532D", "#22C55E"));
        }
        else if (isBroken)
        {
            int cleanStreakCount = AddictionService.GetEffectiveCleanStreakCount(log);
            int shownPenalty = Math.Abs(eloApplied < 0 ? eloApplied : (item.TrackerType == AddictionTrackerType.CleanStreak ? cleanStreakCount * item.PenaltyElo : item.PenaltyElo));
            string brokenTxt = item.TrackerType == AddictionTrackerType.CleanStreak
                ? $"{(date == _today ? "Bugün" : $"{date:dd.MM}")}: {cleanStreakCount} kez (-{shownPenalty} ELO)"
                : $"✕ Limit Aşıldı (-{shownPenalty} ELO)";
            rightHeader.Children.Add(CreateStatusPill(brokenTxt, "#7F1D1D", "#EF4444"));
        }
        else
        {
            rightHeader.Children.Add(CreateStatusPill($"+{item.CleanEloReward} / -{item.PenaltyElo} ELO", "#27272A", "#3F3F46", "#D4D4D8"));
        }

        var editBtn = new Button
        {
            Style = (Style)FindResource("GhostButtonStyle"),
            Content = "✎",
            FontSize = 11.5,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = "Kart ayarlarını düzenle (limit, fiyat, ELO)"
        };
        var capEdit = item;
        editBtn.Click += (_, _) => OpenAddictionEditor(capEdit);
        rightHeader.Children.Add(editBtn);

        Grid.SetColumn(rightHeader, 1);
        header.Children.Add(rightHeader);
        root.Children.Add(header);

        // Tracker Type Specific Body
        if (item.TrackerType == AddictionTrackerType.Counter)
        {
            BuildCounterCardBody(root, item, date, val, status);
        }
        else if (item.TrackerType == AddictionTrackerType.CleanStreak)
        {
            int dayCount = AddictionService.GetEffectiveCleanStreakCount(log);
            BuildCleanStreakCardBody(root, item, date, dayCount, status);
        }
        else
        {
            BuildDurationCardBody(root, item, date, val, status);
        }

        card.Child = root;
        return card;
    }

    private void BuildCounterCardBody(StackPanel root, AddictionItem item, DateOnly date, int val, AddictionDayStatus status)
    {
        var spend = AddictionService.GetCounterSpendStats(_data, item, date);
        bool isPackBased = item.UnitsPerPack > 1;
        bool isAlcohol = string.Equals(item.BuiltInKey, AddictionService.KeyAlcohol, StringComparison.OrdinalIgnoreCase);

        // Big value + limit + packs/streak line
        var metricRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        string mainText = isPackBased
            ? $"{val} {item.UnitName}  ({AddictionService.ToPacks(item, val):0.##} paket)"
            : $"{val} {item.UnitName}";

        metricRow.Children.Add(new TextBlock
        {
            Text = mainText,
            FontSize = 18,
            FontWeight = FontWeights.ExtraBold,
            Foreground = val > item.DailyLimit ? HexBrush("#F87171") : Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        });

        var rightMeta = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        rightMeta.Children.Add(new TextBlock
        {
            Text = $"Günlük limit: {item.DailyLimit} {item.UnitName}",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = HexBrush("#A1A1AA"),
            HorizontalAlignment = HorizontalAlignment.Right
        });
        if (isAlcohol)
        {
            var (curStreak, _) = AddictionService.GetCleanStreaks(_data, item, _today);
            rightMeta.Children.Add(new TextBlock
            {
                Text = $"Alkolsüz seri: {curStreak} gün",
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = HexBrush("#4ADE80"),
                HorizontalAlignment = HorizontalAlignment.Right
            });
        }
        else if (isPackBased && item.UnitPriceTl > 0)
        {
            rightMeta.Children.Add(new TextBlock
            {
                Text = $"{item.PackPriceTl:0.##} TL/paket ({item.UnitPriceTl:0.##} TL/{item.UnitName.ToLower(TrCulture)})",
                FontSize = 10,
                Foreground = HexBrush("#A1A1AA"),
                HorizontalAlignment = HorizontalAlignment.Right
            });
        }
        metricRow.Children.Add(rightMeta);
        root.Children.Add(metricRow);

        // Limit progress bar (when DailyLimit > 0)
        if (item.DailyLimit > 0)
        {
            double ratio = Math.Clamp(val * 1.0 / item.DailyLimit, 0.0, 1.0);
            Brush barColor = val > item.DailyLimit
                ? HexBrush("#EF4444")
                : ratio >= 0.75
                    ? HexBrush("#EAB308")
                    : HexBrush(item.ColorHex);

            root.Children.Add(BuildPercentageBar(ratio, barColor));
        }

        // Daily / Weekly / Monthly TL Spend strip
        if (item.UnitPriceTl > 0m)
        {
            var spendBorder = new Border
            {
                Background = HexBrush("#23242A"),
                BorderBrush = HexBrush("#34363E"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 6, 0, 8)
            };
            var spendGrid = new Grid();
            spendGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            spendGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            spendGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            spendGrid.Children.Add(BuildMiniSpendCol("GÜNLÜK", $"{spend.DayCostTl:0} TL", 0));
            spendGrid.Children.Add(BuildMiniSpendCol("HAFTALIK", $"{spend.WeekCostTl:0} TL ({spend.WeekUnits})", 1));
            spendGrid.Children.Add(BuildMiniSpendCol("AYLIK", $"{spend.MonthCostTl:0} TL ({spend.MonthUnits})", 2));
            spendBorder.Child = spendGrid;
            root.Children.Add(spendBorder);
        }

        // Quick action buttons
        var btns = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        if (isPackBased)
        {
            int halfPack = Math.Max(1, item.UnitsPerPack / 2);
            int fullPack = Math.Max(1, item.UnitsPerPack);
            btns.Children.Add(CreateAddictionActionBtn($"+1 {item.UnitName}", "#27272A", () => ApplyCounterDelta(item, date, +1)));
            btns.Children.Add(CreateAddictionActionBtn($"+0.5 Paket (+{halfPack})", "#27272A", () => ApplyCounterDelta(item, date, halfPack)));
            btns.Children.Add(CreateAddictionActionBtn($"+1 Paket (+{fullPack})", "#27272A", () => ApplyCounterDelta(item, date, fullPack)));
            btns.Children.Add(CreateAddictionActionBtn("-1", "#27272A", () => ApplyCounterDelta(item, date, -1)));
            btns.Children.Add(CreateAddictionActionBtn($"✓ Bugün Temiz (0)", "#14532D", () => ApplyMarkClean(item, date, resetValueToZero: true)));
            if (val > 0 && val <= item.DailyLimit && status != AddictionDayStatus.Clean)
                btns.Children.Add(CreateAddictionActionBtn($"✓ Limit Altı (+{item.CleanEloReward} ELO)", "#14532D", () => ApplyMarkClean(item, date, resetValueToZero: false)));
        }
        else if (isAlcohol)
        {
            btns.Children.Add(CreateAddictionActionBtn($"✓ Temiz (0)", "#14532D", () => ApplyMarkClean(item, date, resetValueToZero: true)));
            btns.Children.Add(CreateAddictionActionBtn("+1 Bira", "#27272A", () => ApplyCounterDelta(item, date, +1)));
            btns.Children.Add(CreateAddictionActionBtn("+2 Bira", "#27272A", () => ApplyCounterDelta(item, date, +2)));
            btns.Children.Add(CreateAddictionActionBtn("-1", "#27272A", () => ApplyCounterDelta(item, date, -1)));
        }
        else
        {
            btns.Children.Add(CreateAddictionActionBtn($"+1 {item.UnitName}", "#27272A", () => ApplyCounterDelta(item, date, +1)));
            btns.Children.Add(CreateAddictionActionBtn("+2", "#27272A", () => ApplyCounterDelta(item, date, +2)));
            btns.Children.Add(CreateAddictionActionBtn("-1", "#27272A", () => ApplyCounterDelta(item, date, -1)));
            btns.Children.Add(CreateAddictionActionBtn("✓ Temiz (0)", "#14532D", () => ApplyMarkClean(item, date, resetValueToZero: true)));
            if (val > 0 && val <= item.DailyLimit && status != AddictionDayStatus.Clean)
                btns.Children.Add(CreateAddictionActionBtn($"✓ Limit Altı (+{item.CleanEloReward})", "#14532D", () => ApplyMarkClean(item, date, resetValueToZero: false)));
        }

        if (status != AddictionDayStatus.Pending)
            btns.Children.Add(CreateAddictionActionBtn("↺ Geri Al", "#3F3F46", () => ApplyUndoDay(item, date, resetValue: false)));

        root.Children.Add(btns);
    }

    private void BuildCleanStreakCardBody(StackPanel root, AddictionItem item, DateOnly date, int dayCount, AddictionDayStatus status)
    {
        var (currentStreak, bestStreak) = AddictionService.GetCleanStreaks(_data, item, _today);

        var streakCard = new Border
        {
            Background = HexBrush("#23242A"),
            BorderBrush = HexBrush("#34363E"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 2, 0, 10)
        };

        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = $"{currentStreak} Gün Temiz",
            FontSize = 21,
            FontWeight = FontWeights.ExtraBold,
            Foreground = currentStreak > 0 ? HexBrush("#4ADE80") : Brushes.White
        });

        string dayCountLine = status == AddictionDayStatus.Clean && dayCount == 0
            ? $"{(date == _today ? "Bugün" : $"{date:dd.MM}")}: Temiz (0) · +{item.CleanEloReward} ELO"
            : dayCount >= 1
                ? $"{(date == _today ? "Bugün" : $"{date:dd.MM}")}: {dayCount} kez (-{dayCount * Math.Abs(item.PenaltyElo)} ELO)"
                : "Her +1 adet için -" + Math.Abs(item.PenaltyElo) + " ELO düşer";

        left.Children.Add(new TextBlock
        {
            Text = dayCountLine,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = dayCount >= 1 ? HexBrush("#F87171") : status == AddictionDayStatus.Clean ? HexBrush("#4ADE80") : HexBrush("#A1A1AA"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(left, 0);
        g.Children.Add(left);

        var recordBadge = new Border
        {
            Background = HexBrush("#18181B"),
            BorderBrush = HexBrush("#3F3F46"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "EN UZUN REKOR", FontSize = 8.8, FontWeight = FontWeights.Bold, Foreground = HexBrush("#A1A1AA"), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = $"{bestStreak} Gün", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = HexBrush("#FACC15"), HorizontalAlignment = HorizontalAlignment.Center }
                }
            }
        };
        Grid.SetColumn(recordBadge, 1);
        g.Children.Add(recordBadge);
        streakCard.Child = g;
        root.Children.Add(streakCard);

        var btns = new WrapPanel { Orientation = Orientation.Horizontal };
        btns.Children.Add(CreateAddictionActionBtn($"✓ Bugün Temiz (0) (+{item.CleanEloReward} ELO)", "#14532D", () => ApplyMarkClean(item, date, resetValueToZero: true)));
        btns.Children.Add(CreateAddictionActionBtn($"+1 Ekle (-{item.PenaltyElo} ELO)", "#7F1D1D", () => ApplyCleanStreakStep(item, date, +1)));

        var minusBtn = CreateAddictionActionBtn("-1 Azalt", "#27272A", () => ApplyCleanStreakStep(item, date, -1));
        minusBtn.IsEnabled = dayCount > 0;
        minusBtn.Opacity = dayCount > 0 ? 1.0 : 0.4;
        btns.Children.Add(minusBtn);

        if (status != AddictionDayStatus.Pending || dayCount > 0)
            btns.Children.Add(CreateAddictionActionBtn("↺ Geri Al / Sıfırla", "#3F3F46", () => ApplyUndoDay(item, date, resetValue: true)));
        root.Children.Add(btns);
    }

    private void BuildDurationCardBody(StackPanel root, AddictionItem item, DateOnly date, int valMinutes, AddictionDayStatus status)
    {
        int limitMin = Math.Max(1, item.DailyLimit);
        double ratio = Math.Clamp(valMinutes * 1.0 / limitMin, 0.0, 1.0);
        bool exceeded = valMinutes > limitMin;
        bool nearLimit = !exceeded && ratio >= 0.75;

        Brush barColor = exceeded
            ? HexBrush("#EF4444")
            : nearLimit
                ? HexBrush("#EAB308")
                : HexBrush("#22C55E");

        var metricRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        metricRow.Children.Add(new TextBlock
        {
            Text = PomodoroService.FormatDurationTr(valMinutes),
            FontSize = 20,
            FontWeight = FontWeights.ExtraBold,
            Foreground = exceeded ? HexBrush("#F87171") : nearLimit ? HexBrush("#FACC15") : Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        });
        metricRow.Children.Add(new TextBlock
        {
            Text = $"Hedef tavan: {PomodoroService.FormatDurationTr(limitMin)}",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = HexBrush("#A1A1AA"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(metricRow);

        root.Children.Add(BuildPercentageBar(ratio, barColor));

        // Direct Hour / Minute input row
        var inputRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 8, 0, 8),
            VerticalAlignment = VerticalAlignment.Center
        };
        var hourBox = new TextBox
        {
            Style = (Style)FindResource("CleanTextBoxStyle"),
            Width = 42,
            Padding = new Thickness(4, 3, 4, 3),
            FontSize = 11.5,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Text = (valMinutes / 60).ToString(CultureInfo.InvariantCulture)
        };
        var minBox = new TextBox
        {
            Style = (Style)FindResource("CleanTextBoxStyle"),
            Width = 42,
            Padding = new Thickness(4, 3, 4, 3),
            FontSize = 11.5,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Text = (valMinutes % 60).ToString(CultureInfo.InvariantCulture)
        };
        var setBtn = CreateAddictionActionBtn("Uygula", "#36344A", () =>
        {
            int h = int.TryParse(hourBox.Text.Trim(), out int ph) ? Math.Clamp(ph, 0, 24) : 0;
            int m = int.TryParse(minBox.Text.Trim(), out int pm) ? Math.Clamp(pm, 0, 59) : 0;
            ApplySetValue(item, date, h * 60 + m);
        });
        setBtn.Margin = new Thickness(6, 0, 0, 0);

        inputRow.Children.Add(hourBox);
        inputRow.Children.Add(new TextBlock { Text = "sa", FontSize = 11, Foreground = HexBrush("#A1A1AA"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) });
        inputRow.Children.Add(minBox);
        inputRow.Children.Add(new TextBlock { Text = "dk", FontSize = 11, Foreground = HexBrush("#A1A1AA"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        inputRow.Children.Add(setBtn);
        root.Children.Add(inputRow);

        // Quick duration buttons
        var btns = new WrapPanel { Orientation = Orientation.Horizontal };
        btns.Children.Add(CreateAddictionActionBtn("+15dk", "#27272A", () => ApplyCounterDelta(item, date, +15)));
        btns.Children.Add(CreateAddictionActionBtn("+30dk", "#27272A", () => ApplyCounterDelta(item, date, +30)));
        btns.Children.Add(CreateAddictionActionBtn("+1s", "#27272A", () => ApplyCounterDelta(item, date, +60)));
        btns.Children.Add(CreateAddictionActionBtn("-15dk", "#27272A", () => ApplyCounterDelta(item, date, -15)));

        if (!exceeded && status != AddictionDayStatus.Clean)
            btns.Children.Add(CreateAddictionActionBtn($"✓ Limit Altı (+{item.CleanEloReward} ELO)", "#14532D", () => ApplyMarkClean(item, date, resetValueToZero: false)));

        if (status != AddictionDayStatus.Pending)
            btns.Children.Add(CreateAddictionActionBtn("↺ Geri Al", "#3F3F46", () => ApplyUndoDay(item, date, resetValue: false)));

        root.Children.Add(btns);
    }

    private Border BuildPercentageBar(double ratio, Brush fillBrush)
    {
        var track = new Grid { Height = 7, Margin = new Thickness(0, 2, 0, 2) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3.5), Background = HexBrush("#27272A") });

        if (ratio > 0)
        {
            var barGrid = new Grid();
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1.0 - ratio), GridUnitType.Star) });
            var fill = new Border { CornerRadius = new CornerRadius(3.5), Background = fillBrush };
            Grid.SetColumn(fill, 0);
            barGrid.Children.Add(fill);
            track.Children.Add(barGrid);
        }

        return new Border { Child = track };
    }

    private UIElement BuildMiniSpendCol(string label, string value, int column)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = label, FontSize = 8.5, FontWeight = FontWeights.Bold, Foreground = HexBrush("#A1A1AA"), HorizontalAlignment = HorizontalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = value, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        Grid.SetColumn(sp, column);
        return sp;
    }

    private Border CreateStatusPill(string text, string bgHex, string borderHex, string fgHex = "#FFFFFF")
    {
        return new Border
        {
            Background = HexBrush(bgHex),
            BorderBrush = HexBrush(borderHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = HexBrush(fgHex)
            }
        };
    }

    private Button CreateAddictionActionBtn(string label, string bgHex, Action onClick)
    {
        var btn = new Button
        {
            Style = (Style)FindResource("TimetableCardPillButtonStyle"),
            Content = label,
            Background = HexBrush(bgHex),
            Foreground = Brushes.White,
            FontSize = 10.5,
            Padding = new Thickness(8, 3.5, 8, 3.5),
            Margin = new Thickness(0, 0, 5, 5)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void ApplyCounterDelta(AddictionItem item, DateOnly date, int delta)
    {
        var (_, _, eloDiff) = AddictionService.AdjustValue(_data, item, date, delta);
        _storage.Save(_data);
        RenderAddictionsView();
        RefreshAll(checkLevelUp: eloDiff != 0);
    }

    private void ApplySetValue(AddictionItem item, DateOnly date, int newValue)
    {
        var (_, _, eloDiff) = AddictionService.SetValue(_data, item, date, newValue);
        _storage.Save(_data);
        RenderAddictionsView();
        RefreshAll(checkLevelUp: eloDiff != 0);
    }

    private void ApplyMarkClean(AddictionItem item, DateOnly date, bool resetValueToZero)
    {
        var (changed, eloDiff) = AddictionService.MarkClean(_data, item, date, resetValueToZero);
        if (!changed) return;
        _storage.Save(_data);
        RenderAddictionsView();
        RefreshAll(checkLevelUp: eloDiff != 0);
    }

    private void ApplyCleanStreakStep(AddictionItem item, DateOnly date, int delta)
    {
        var (_, _, eloDiff) = AddictionService.StepCleanStreakCount(_data, item, date, delta);
        _storage.Save(_data);
        RenderAddictionsView();
        RefreshAll(checkLevelUp: eloDiff != 0);
    }

    private void ApplyUndoDay(AddictionItem item, DateOnly date, bool resetValue)
    {
        var (changed, eloDiff) = AddictionService.UndoDay(_data, item, date, resetValue);
        if (!changed) return;
        _storage.Save(_data);
        RenderAddictionsView();
        RefreshAll(checkLevelUp: eloDiff != 0);
    }

    // ==================== PROFILE: COMPREHENSIVE ADDICTIONS & SELF-CONTROL SECTION ====================

    private void ProfileAddictPeriod_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || ProfileAddictMatrixPanel == null) return;
        RenderProfileWeeklyAddictionsCard();
    }

    private void RenderProfileWeeklyAddictionsCard()
    {
        if (AddictionService.EnsureDefaultAddictions(_data))
            _storage.Save(_data);

        bool isMonth = ProfileAddictPeriodMonthRadio != null && ProfileAddictPeriodMonthRadio.IsChecked == true;
        var sum = AddictionService.CalculatePeriodSummary(_data, _today, isMonth);

        string rangeLabel = isMonth
            ? CapitalizeFirst(_today.ToString("MMMM yyyy", TrCulture))
            : sum.PeriodStart.Month == sum.PeriodEnd.Month
                ? $"{sum.PeriodStart.Day} – {sum.PeriodEnd.Day} {CapitalizeFirst(sum.PeriodEnd.ToString("MMM yyyy", TrCulture))}"
                : $"{sum.PeriodStart.Day} {CapitalizeFirst(sum.PeriodStart.ToString("MMM", TrCulture))} – {sum.PeriodEnd.Day} {CapitalizeFirst(sum.PeriodEnd.ToString("MMM yyyy", TrCulture))}";
        ProfileAddictWeekRangeText.Text = rangeLabel;

        // 4-Column Dynamic Period Summary
        ProfileAddictSmokingText.Text = $"{sum.SmokingTotalUnits} dal · {sum.SmokingTotalPacks.ToString("0.##", TrCulture)} pkt";
        ProfileAddictSmokingCostText.Text = $"{sum.SmokingTotalCostTl:0} TL ({sum.SmokingPackPriceTl:0} TL/pkt) · {sum.SmokingCleanDays}g temiz";

        ProfileAddictAlcoholText.Text = $"{sum.AlcoholTotalUnits} Bira/Kadeh";
        ProfileAddictAlcoholSubText.Text = $"{sum.AlcoholTotalCostTl:0} TL · {sum.AlcoholCleanStreak}g alkolsüz";

        ProfileAddictSelfControlText.Text = $"{sum.SelfControlTotalCount} kez · {sum.SelfControlCleanDays}/{sum.PeriodDayCount} temiz";
        ProfileAddictSelfControlText.Foreground = sum.SelfControlTotalCount > 0 ? HexBrush("#F87171") : HexBrush("#22C55E");
        ProfileAddictSelfControlBestText.Text = $"Seri: {sum.SelfControlCurrentStreak}g · Rekor: {sum.SelfControlBestStreak}g";

        ProfileAddictScreenText.Text = $"{PomodoroService.FormatDurationTr(sum.AverageDailyScreenMinutes)} / gün";
        ProfileAddictScreenText.Foreground = sum.AverageDailyScreenMinutes > sum.ScreenDailyLimitMinutes
            ? HexBrush("#F87171")
            : HexBrush("#60A5FA");
        ProfileAddictScreenSubText.Text = $"Toplam: {PomodoroService.FormatDurationTr(sum.TotalScreenMinutes)} · {sum.ScreenUnderLimitDays}g limit altı";

        // 7-Day Mon-Sun Tracking Matrix across all active Addictions
        ProfileAddictMatrixPanel.Children.Clear();
        if (sum.WeeklyMatrixRows.Count > 0)
        {
            // Column header row (Pzt..Paz)
            var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
            for (int c = 0; c < 7; c++)
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var firstRowDays = sum.WeeklyMatrixRows[0].Days;
            for (int c = 0; c < 7; c++)
            {
                bool isTodayCol = firstRowDays[c].Date == _today;
                var dayHdr = new TextBlock
                {
                    Text = firstRowDays[c].ShortDayName,
                    FontSize = 9.5,
                    FontWeight = isTodayCol ? FontWeights.Bold : FontWeights.Medium,
                    Foreground = isTodayCol ? HexBrush("#C4BFFA") : HexBrush("#71717A"),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                Grid.SetColumn(dayHdr, c + 1);
                headerGrid.Children.Add(dayHdr);
            }
            ProfileAddictMatrixPanel.Children.Add(headerGrid);

            foreach (var row in sum.WeeklyMatrixRows)
            {
                var rowGrid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
                for (int c = 0; c < 7; c++)
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var nameStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                nameStack.Children.Add(new Border
                {
                    Width = 7,
                    Height = 7,
                    CornerRadius = new CornerRadius(3.5),
                    Background = HexBrush(row.ColorHex),
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                nameStack.Children.Add(new TextBlock
                {
                    Text = row.Name,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = HexBrush("#E4E4E7"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 96,
                    VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(nameStack, 0);
                rowGrid.Children.Add(nameStack);

                for (int c = 0; c < row.Days.Count; c++)
                {
                    var cell = row.Days[c];
                    bool isTodayCol = cell.Date == _today;
                    Brush bg = !cell.HasRecord
                        ? HexBrush("#27272A")
                        : cell.Status == AddictionDayStatus.Broken
                            ? HexBrush("#DC2626")
                            : HexBrush("#16A34A");
                    Brush border = isTodayCol
                        ? Brushes.White
                        : !cell.HasRecord
                            ? HexBrush("#3F3F46")
                            : cell.Status == AddictionDayStatus.Broken
                                ? HexBrush("#F87171")
                                : HexBrush("#4ADE80");

                    var box = new Border
                    {
                        Height = 23,
                        Margin = new Thickness(2.5, 0, 2.5, 0),
                        CornerRadius = new CornerRadius(5),
                        Background = bg,
                        BorderBrush = border,
                        BorderThickness = new Thickness(isTodayCol ? 1.4 : 1),
                        ToolTip = cell.TooltipText,
                        Child = new TextBlock
                        {
                            Text = cell.ShortText,
                            FontSize = 10,
                            FontWeight = cell.HasRecord ? FontWeights.Bold : FontWeights.Normal,
                            Foreground = cell.HasRecord ? Brushes.White : HexBrush("#71717A"),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    Grid.SetColumn(box, c + 1);
                    rowGrid.Children.Add(box);
                }

                ProfileAddictMatrixPanel.Children.Add(rowGrid);
            }
        }

        // Bottom Totals Strip: Period Spend + Net ELO Impact
        ProfileAddictTotalSpendText.Text = $"{sum.TotalPeriodSpendTl:0} TL";

        string eloSign = sum.TotalPeriodNetElo > 0 ? $"+{sum.TotalPeriodNetElo} ELO" : $"{sum.TotalPeriodNetElo} ELO";
        ProfileAddictNetEloText.Text = $"Bağımlılık ELO Etkisi: {eloSign}";
        if (sum.TotalPeriodNetElo > 0)
        {
            ProfileAddictNetEloBadge.Background = HexBrush("#14532D");
            ProfileAddictNetEloBadge.BorderBrush = HexBrush("#22C55E");
            ProfileAddictNetEloText.Foreground = Brushes.White;
        }
        else if (sum.TotalPeriodNetElo < 0)
        {
            ProfileAddictNetEloBadge.Background = HexBrush("#7F1D1D");
            ProfileAddictNetEloBadge.BorderBrush = HexBrush("#EF4444");
            ProfileAddictNetEloText.Foreground = Brushes.White;
        }
        else
        {
            ProfileAddictNetEloBadge.Background = HexBrush("#27272A");
            ProfileAddictNetEloBadge.BorderBrush = HexBrush("#3F3F46");
            ProfileAddictNetEloText.Foreground = HexBrush("#D4D4D8");
        }
    }
}
