using System.Windows;
using System.Windows.Controls;
using RotaElo.Services;

namespace RotaElo;

public partial class MainWindow
{
    private const string NoComPortPlaceholder = "COM port bulunamadı";
    private readonly DigitalIdBridgeService _digitalIdBridge = new();
    private bool _digitalIdBridgeInitialized;

    private void InitializeDigitalIdBridge()
    {
        if (!_digitalIdBridgeInitialized)
        {
            _digitalIdBridgeInitialized = true;
            _digitalIdBridge.StatusChanged += status =>
            {
                try
                {
                    Dispatcher.BeginInvoke(() => UpdateDigitalIdStatusUi(status));
                }
                catch { }
            };
        }

        _digitalIdBridge.Configure(_data.Settings.DigitalIdEnabled, _data.Settings.DigitalIdComPort);
        PushDigitalIdSnapshot();
        UpdateDigitalIdStatusUi(_digitalIdBridge.CurrentStatus);
        _digitalIdBridge.Start();
    }

    private void DisposeDigitalIdBridge()
    {
        try { _digitalIdBridge.Dispose(); } catch { }
    }

    private void PushDigitalIdSnapshot()
    {
        if (!_digitalIdBridgeInitialized) return;
        try
        {
            var payload = DigitalIdBridgeService.BuildPayload(_data, _pomodoro, _today, _latestMediaSnapshot);
            _digitalIdBridge.UpdateSnapshot(payload);
        }
        catch { }
    }

    private void PopulateDigitalIdSettingsUi()
    {
        if (DigitalIdEnableCheckBox == null || DigitalIdComPortCombo == null) return;
        DigitalIdEnableCheckBox.IsChecked = _data.Settings.DigitalIdEnabled;
        RefreshDigitalIdPortsList();
        PopulateDigitalIdIdleGifCombo();
        UpdateDigitalIdStatusUi(_digitalIdBridge.CurrentStatus);
    }

    private void PopulateDigitalIdIdleGifCombo()
    {
        if (DigitalIdIdleGifCombo == null) return;

        bool prevGuard = _isUpdatingSettingsUi;
        _isUpdatingSettingsUi = true;
        try
        {
            DigitalIdIdleGifCombo.ItemsSource = DigitalIdBridgeService.IdleGifOptions;
            string savedId = DigitalIdBridgeService.NormalizeIdleGifId(_data.Settings.DigitalIdIdleGifId);
            DigitalIdIdleGifCombo.SelectedValue = savedId;
        }
        finally
        {
            _isUpdatingSettingsUi = prevGuard;
        }
    }

    private void RefreshDigitalIdPortsList()
    {
        if (DigitalIdComPortCombo == null) return;

        bool prevGuard = _isUpdatingSettingsUi;
        _isUpdatingSettingsUi = true;
        try
        {
            var ports = DigitalIdBridgeService.GetAvailableComPorts();
            string saved = (_data.Settings.DigitalIdComPort ?? string.Empty).Trim().ToUpperInvariant();

            if (!string.IsNullOrWhiteSpace(saved) && !ports.Contains(saved, StringComparer.OrdinalIgnoreCase))
                ports.Insert(0, saved);

            DigitalIdComPortCombo.Items.Clear();

            if (ports.Count == 0)
            {
                DigitalIdComPortCombo.Items.Add(NoComPortPlaceholder);
                DigitalIdComPortCombo.SelectedIndex = 0;
            }
            else
            {
                foreach (string p in ports)
                    DigitalIdComPortCombo.Items.Add(p);

                if (!string.IsNullOrWhiteSpace(saved))
                {
                    int idx = ports.FindIndex(p => string.Equals(p, saved, StringComparison.OrdinalIgnoreCase));
                    DigitalIdComPortCombo.SelectedIndex = idx >= 0 ? idx : 0;
                }
                else
                {
                    DigitalIdComPortCombo.SelectedIndex = 0;
                }
            }
        }
        finally
        {
            _isUpdatingSettingsUi = prevGuard;
        }
    }

    private void UpdateDigitalIdStatusUi(DigitalIdBridgeStatus status)
    {
        bool enabled = _data.Settings.DigitalIdEnabled;
        string port = (_data.Settings.DigitalIdComPort ?? string.Empty).Trim().ToUpperInvariant();

        // Sidebar connected-devices pill
        if (SidebarUsbStatusText != null && SidebarUsbDot != null)
        {
            if (!enabled)
            {
                SidebarUsbStatusText.Text = "Kapalı";
                SidebarUsbStatusText.Foreground = ResBrush("TextMutedBrush");
                SidebarUsbDot.Fill = HexBrush("#71717A");
            }
            else if (status.IsConnected)
            {
                SidebarUsbStatusText.Text = string.IsNullOrEmpty(port) ? "Bağlı" : port;
                SidebarUsbStatusText.Foreground = HexBrush("#30D158");
                SidebarUsbDot.Fill = HexBrush("#30D158");
            }
            else if (status.IsPortBusy)
            {
                SidebarUsbStatusText.Text = "Port Meşgul";
                SidebarUsbStatusText.Foreground = HexBrush("#FF453A");
                SidebarUsbDot.Fill = HexBrush("#FF453A");
            }
            else
            {
                SidebarUsbStatusText.Text = "Bekleniyor";
                SidebarUsbStatusText.Foreground = HexBrush("#FF9F0A");
                SidebarUsbDot.Fill = HexBrush("#FF9F0A");
            }
        }

        if (DigitalIdPortErrorText != null)
        {
            if (enabled && status.IsPortBusy)
            {
                DigitalIdPortErrorText.Text = $"⚠ {status.Message}";
                DigitalIdPortErrorText.Visibility = Visibility.Visible;
            }
            else
            {
                DigitalIdPortErrorText.Text = string.Empty;
                DigitalIdPortErrorText.Visibility = Visibility.Collapsed;
            }
        }

        if (DigitalIdStatusText == null || DigitalIdStatusDot == null || DigitalIdStatusBadge == null)
            return;

        if (!enabled)
        {
            DigitalIdStatusText.Text = "Kapalı";
            DigitalIdStatusText.Foreground = HexBrush("#A1A1AA");
            DigitalIdStatusDot.Fill = HexBrush("#71717A");
            DigitalIdStatusBadge.Background = HexBrush("#27272A");
            DigitalIdStatusBadge.BorderBrush = HexBrush("#3F3F46");
            return;
        }

        if (status.IsConnected)
        {
            DigitalIdStatusText.Text = "Bağlı";
            DigitalIdStatusText.Foreground = HexBrush("#4ADE80");
            DigitalIdStatusDot.Fill = HexBrush("#22C55E");
            DigitalIdStatusBadge.Background = HexBrush("#14532D");
            DigitalIdStatusBadge.BorderBrush = HexBrush("#22C55E");
        }
        else if (status.IsPortBusy)
        {
            DigitalIdStatusText.Text = "Port Meşgul";
            DigitalIdStatusText.Foreground = HexBrush("#FCA5A5");
            DigitalIdStatusDot.Fill = HexBrush("#EF4444");
            DigitalIdStatusBadge.Background = HexBrush("#450A0A");
            DigitalIdStatusBadge.BorderBrush = HexBrush("#EF4444");
        }
        else
        {
            DigitalIdStatusText.Text = "Bekleniyor";
            DigitalIdStatusText.Foreground = HexBrush("#FACC15");
            DigitalIdStatusDot.Fill = HexBrush("#EAB308");
            DigitalIdStatusBadge.Background = HexBrush("#27272A");
            DigitalIdStatusBadge.BorderBrush = HexBrush("#52525B");
        }
    }

    private void RefreshDigitalIdPorts_Click(object sender, RoutedEventArgs e)
    {
        RefreshDigitalIdPortsList();

        if (string.IsNullOrWhiteSpace(_data.Settings.DigitalIdComPort) &&
            DigitalIdComPortCombo.SelectedItem is string sel &&
            !string.Equals(sel, NoComPortPlaceholder, StringComparison.Ordinal))
        {
            ApplyDigitalIdSettingsFromUi();
        }
    }

    private void DigitalIdSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingSettingsUi || _isInitializing) return;
        ApplyDigitalIdSettingsFromUi();
    }

    private void DigitalIdComPortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSettingsUi || _isInitializing) return;
        ApplyDigitalIdSettingsFromUi();
    }

    private void DigitalIdIdleGifCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSettingsUi || _isInitializing) return;
        ApplyDigitalIdSettingsFromUi();
    }

    private void ApplyDigitalIdSettingsFromUi()
    {
        bool enabled = DigitalIdEnableCheckBox.IsChecked == true;
        string selectedPort = DigitalIdComPortCombo.SelectedItem is string s &&
                              !string.Equals(s, NoComPortPlaceholder, StringComparison.Ordinal)
            ? s.Trim().ToUpperInvariant()
            : string.Empty;
        string selectedGifId = DigitalIdBridgeService.NormalizeIdleGifId(
            DigitalIdIdleGifCombo?.SelectedValue as string ?? _data.Settings.DigitalIdIdleGifId);

        _data.Settings.DigitalIdEnabled = enabled;
        _data.Settings.DigitalIdComPort = selectedPort;
        _data.Settings.DigitalIdIdleGifId = selectedGifId;
        _storage.Save(_data);

        _digitalIdBridge.Configure(enabled, selectedPort);
        PushDigitalIdSnapshot();
        UpdateDigitalIdStatusUi(_digitalIdBridge.CurrentStatus);
        ScheduleSupabaseSyncFromLocalState(forceAppState: true);
    }
}
