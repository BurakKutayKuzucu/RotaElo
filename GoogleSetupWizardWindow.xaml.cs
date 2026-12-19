using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RotaElo.Models;
using RotaElo.Services;

namespace RotaElo;

public partial class GoogleSetupWizardWindow : Window
{
    private const string CloudConsoleUrl = "https://console.cloud.google.com/";
    private const string CalendarApiUrl = "https://console.cloud.google.com/apis/library/calendar-json.googleapis.com";
    private const string TasksApiUrl = "https://console.cloud.google.com/apis/library/tasks.googleapis.com";
    private const string ConsentScreenUrl = "https://console.cloud.google.com/apis/credentials/consent";
    private const string CredentialsUrl = "https://console.cloud.google.com/apis/credentials";

    private readonly AppData _data;
    private readonly SecretStoreService _secretStore;
    private readonly StorageService _storage;
    private readonly GoogleAuthService _authService;
    private readonly GoogleSyncService _syncService;

    private int _step = 1;
    private bool _isConnecting;
    private CancellationTokenSource? _connectCts;

    public bool ConnectionSucceeded { get; private set; }

    public GoogleSetupWizardWindow(
        AppData data,
        SecretStoreService secretStore,
        StorageService storage,
        GoogleAuthService authService,
        GoogleSyncService syncService)
    {
        InitializeComponent();
        _data = data;
        _secretStore = secretStore;
        _storage = storage;
        _authService = authService;
        _syncService = syncService;

        var secrets = _secretStore.Load();
        ClientIdBox.Text = secrets.GoogleClientId;
        ClientSecretBox.Password = secrets.GoogleClientSecret;

        SetStep(1);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_isConnecting)
        {
            Close();
            e.Handled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        _connectCts?.Cancel();
        DialogResult = ConnectionSucceeded;
        Close();
    }

    private void SetStep(int step)
    {
        _step = Math.Clamp(step, 1, 4);
        Step1Panel.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;
        Step4Panel.Visibility = _step == 4 ? Visibility.Visible : Visibility.Collapsed;

        StepSubtitleText.Text = _step switch
        {
            1 => "Adım 1 / 4 · Google Cloud & API'ler",
            2 => "Adım 2 / 4 · OAuth İzin Ekranı & Test Kullanıcısı",
            3 => "Adım 3 / 4 · Kimlik Bilgileri (Client ID & Secret)",
            _ => "Adım 4 / 4 · Google ile Bağlan & Doğrula"
        };

        Brush accent = (Brush)FindResource("AccentBrush");
        Brush track = (Brush)FindResource("TrackBgBrush");
        StepBar1.Background = _step >= 1 ? accent : track;
        StepBar2.Background = _step >= 2 ? accent : track;
        StepBar3.Background = _step >= 3 ? accent : track;
        StepBar4.Background = _step >= 4 ? accent : track;

        BackBtn.Visibility = _step > 1 ? Visibility.Visible : Visibility.Collapsed;
        NextBtn.Content = _step == 4 ? (ConnectionSucceeded ? "Bitir" : "Kapat") : "İleri ›";
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_isConnecting) SetStep(_step - 1);
    }

    private void NextBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isConnecting) return;

        if (_step == 3)
        {
            string id = ClientIdBox.Text.Trim();
            string secret = ClientSecretBox.Password.Trim();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret))
            {
                Step3FeedbackText.Text = "Devam etmek için Client ID ve Client Secret bilgilerini gir veya credentials.json seç.";
                Step3FeedbackText.Foreground = (Brush)FindResource("DangerTextBrush");
                return;
            }

            // Persist credentials encrypted in DPAPI right away (preserving Gemini & Gmail keys)
            var current = _secretStore.Load();
            _secretStore.Save(current with
            {
                GoogleClientId = id,
                GoogleClientSecret = secret
            });
            Step3FeedbackText.Text = "Client ID ve Secret DPAPI ile güvenle kaydedildi.";
            Step3FeedbackText.Foreground = (Brush)FindResource("SuccessTextBrush");
        }

        if (_step < 4)
        {
            SetStep(_step + 1);
        }
        else
        {
            DialogResult = ConnectionSucceeded;
            Close();
        }
    }

    private void ImportCredentialsJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Google Cloud credentials.json Dosyasını Seç",
            Filter = "JSON Dosyaları (*.json)|*.json|Tüm Dosyalar (*.*)|*.*"
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            string raw = File.ReadAllText(dlg.FileName);
            var creds = GoogleAuthService.ParseCredentialsJson(raw);
            ClientIdBox.Text = creds.ClientId;
            ClientSecretBox.Password = creds.ClientSecret;
            Step3FeedbackText.Text = $"credentials.json okundu! Client ID ve Client Secret dolduruldu ({Path.GetFileName(dlg.FileName)}).";
            Step3FeedbackText.Foreground = (Brush)FindResource("SuccessTextBrush");
        }
        catch (Exception ex)
        {
            Step3FeedbackText.Text = "credentials.json okunamadı: " + ex.Message;
            Step3FeedbackText.Foreground = (Brush)FindResource("DangerTextBrush");
        }
    }

    private async void ConnectGoogle_Click(object sender, RoutedEventArgs e)
    {
        if (_isConnecting) return;

        string clientId = ClientIdBox.Text.Trim();
        string clientSecret = ClientSecretBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            ShowStep4Status("Client ID veya Client Secret eksik. Adım 3'e dönüp bilgilerini gir.", isError: true);
            return;
        }

        _isConnecting = true;
        ConnectGoogleBtn.IsEnabled = false;
        ConnectGoogleBtn.Content = "Tarayıcı onayı bekleniyor...";
        BackBtn.IsEnabled = false;
        NextBtn.IsEnabled = false;
        ShowStep4Status("Tarayıcında Google OAuth onay sayfası açıldı. İzni verdikten sonra bu pencere otomatik güncellenecek...", isError: false);

        _connectCts = new CancellationTokenSource();
        try
        {
            var token = await _authService.AuthorizeInteractiveAsync(clientId, clientSecret, _connectCts.Token);

            // Save tokens securely via DPAPI (preserving GeminiApiKey & GmailAppPassword)
            var currentSecrets = _secretStore.Load();
            _secretStore.Save(currentSecrets with
            {
                GoogleClientId = clientId,
                GoogleClientSecret = clientSecret,
                GoogleAccessToken = token.AccessToken,
                GoogleRefreshToken = string.IsNullOrWhiteSpace(token.RefreshToken)
                    ? currentSecrets.GoogleRefreshToken
                    : token.RefreshToken,
                GoogleTokenExpiresAtUtc = token.ExpiresAtUtc
            });

            ShowStep4Status("OAuth onayı alındı! 'RotaElo' takvimi ve görev listesi hazırlanıyor...", isError: false);

            var gs = _data.GoogleSettings;
            if (!string.IsNullOrWhiteSpace(token.ConnectedEmail))
                gs.ConnectedAccountEmail = token.ConnectedEmail;

            await _syncService.EnsureRotaEloContainersAsync(token.AccessToken, gs, _connectCts.Token);
            gs.IsConnected = true;
            _storage.Save(_data);

            ConnectionSucceeded = true;
            string acct = string.IsNullOrWhiteSpace(gs.ConnectedAccountEmail) ? "Google Hesabı" : gs.ConnectedAccountEmail;
            ShowStep4Status(
                $"✓ Bağlantı başarılı! ({acct})\n" +
                $"• Tokenlar Windows DPAPI (secrets.dpapi) ile şifrelendi.\n" +
                $"• '{gs.CalendarName}' alt takvimi ve '{gs.TaskListName}' görev listesi doğrulandı.\n" +
                $"Artık 'Bitir' butonuna basıp ilk senkronizasyonu başlatabilirsin.",
                isError: false,
                isSuccess: true);
            NextBtn.Content = "Bitir";
        }
        catch (Exception ex)
        {
            ShowStep4Status("Google bağlantısı tamamlanamadı: " + ex.Message, isError: true);
        }
        finally
        {
            _isConnecting = false;
            ConnectGoogleBtn.IsEnabled = true;
            ConnectGoogleBtn.Content = ConnectionSucceeded ? "Yeniden Bağlan" : "Google ile Bağlan";
            BackBtn.IsEnabled = true;
            NextBtn.IsEnabled = true;
            _connectCts?.Dispose();
            _connectCts = null;
        }
    }

    private void ShowStep4Status(string text, bool isError, bool isSuccess = false)
    {
        Step4StatusBox.Visibility = Visibility.Visible;
        Step4StatusText.Text = text;
        if (isSuccess)
        {
            Step4StatusBox.Background = (Brush)FindResource("SuccessSoftBgBrush");
            Step4StatusBox.BorderBrush = (Brush)FindResource("SuccessSoftBorderBrush");
            Step4StatusText.Foreground = (Brush)FindResource("SuccessTextBrush");
        }
        else if (isError)
        {
            Step4StatusBox.Background = (Brush)FindResource("DangerSoftBgBrush");
            Step4StatusBox.BorderBrush = (Brush)FindResource("DangerSoftBorderBrush");
            Step4StatusText.Foreground = (Brush)FindResource("DangerTextBrush");
        }
        else
        {
            Step4StatusBox.Background = (Brush)FindResource("SubtleSurfaceBrush");
            Step4StatusBox.BorderBrush = (Brush)FindResource("BorderBrushSoft");
            Step4StatusText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch { }
    }

    private void OpenCloudConsole_Click(object sender, RoutedEventArgs e) => OpenUrl(CloudConsoleUrl);
    private void OpenCalendarApi_Click(object sender, RoutedEventArgs e) => OpenUrl(CalendarApiUrl);
    private void OpenTasksApi_Click(object sender, RoutedEventArgs e) => OpenUrl(TasksApiUrl);
    private void OpenConsentScreen_Click(object sender, RoutedEventArgs e) => OpenUrl(ConsentScreenUrl);
    private void OpenCredentialsPage_Click(object sender, RoutedEventArgs e) => OpenUrl(CredentialsUrl);
}
