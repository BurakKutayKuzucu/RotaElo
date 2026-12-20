using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RotaElo.Models;
using RotaElo.Services;

namespace RotaElo;

public partial class SupabaseSetupWizardWindow : Window
{
    private const string SupabaseDashboardUrl = "https://supabase.com/dashboard";
    private const string VercelNewProjectUrl = "https://vercel.com/new";

    private const string EmbeddedSqlSchema = """
        create table if not exists public.app_state (
            id integer primary key default 1 check (id = 1),
            pomodoro_state text not null default 'idle' check (pomodoro_state in ('running', 'paused', 'idle')),
            pomodoro_end_at timestamptz null,
            pomodoro_remaining_sec integer not null default 2700 check (pomodoro_remaining_sec >= 0),
            pomodoro_label text not null default '45/15',
            faceit_elo integer not null default 1000 check (faceit_elo >= 100),
            faceit_level integer not null default 4 check (faceit_level between 1 and 10),
            idle_gif_id text not null default 'gengar',
            mobile_snapshot jsonb not null default '{}'::jsonb,
            mobile_actions jsonb not null default '[]'::jsonb,
            updated_at timestamptz not null default now()
        );
        alter table public.app_state
            add column if not exists mobile_snapshot jsonb not null default '{}'::jsonb,
            add column if not exists mobile_actions jsonb not null default '[]'::jsonb;
        insert into public.app_state (id) values (1) on conflict (id) do nothing;

        create table if not exists public.tasks (
            id text primary key,
            title text not null check (length(trim(title)) > 0),
            is_done boolean not null default false,
            task_date date not null,
            updated_at timestamptz not null default now()
        );
        create index if not exists idx_tasks_task_date_updated on public.tasks (task_date, updated_at desc);

        alter table public.app_state replica identity full;
        alter table public.tasks replica identity full;

        do $$
        begin
            if not exists (select 1 from pg_publication_tables where pubname = 'supabase_realtime' and schemaname = 'public' and tablename = 'app_state') then
                alter publication supabase_realtime add table public.app_state;
            end if;
            if not exists (select 1 from pg_publication_tables where pubname = 'supabase_realtime' and schemaname = 'public' and tablename = 'tasks') then
                alter publication supabase_realtime add table public.tasks;
            end if;
        end $$;

        alter table public.app_state enable row level security;
        alter table public.tasks enable row level security;

        drop policy if exists "rotaelo_personal_app_state" on public.app_state;
        create policy "rotaelo_personal_app_state" on public.app_state for all to anon, authenticated using (id = 1) with check (id = 1);

        drop policy if exists "rotaelo_personal_tasks" on public.tasks;
        create policy "rotaelo_personal_tasks" on public.tasks for all to anon, authenticated using (true) with check (true);
        """;

    private readonly AppData _data;
    private readonly SecretStoreService _secretStore;
    private readonly StorageService _storage;
    private readonly SupabaseSyncService _supabaseSync;
    private readonly DateOnly _today;

    private int _step = 1;
    private bool _isTesting;

    public bool ConnectionSucceeded { get; private set; }

    public SupabaseSetupWizardWindow(
        AppData data,
        SecretStoreService secretStore,
        StorageService storage,
        SupabaseSyncService supabaseSync,
        DateOnly today)
    {
        InitializeComponent();
        _data = data;
        _secretStore = secretStore;
        _storage = storage;
        _supabaseSync = supabaseSync;
        _today = today;

        var secrets = _secretStore.Load();
        var resolved = SupabaseSyncService.ResolveConfig(secrets);
        WizardSupabaseUrlBox.Text = !string.IsNullOrWhiteSpace(secrets.SupabaseUrl) ? secrets.SupabaseUrl : resolved.Url;
        WizardSupabaseKeyBox.Password = !string.IsNullOrWhiteSpace(secrets.SupabaseAnonKey) ? secrets.SupabaseAnonKey : resolved.AnonKey;

        SetStep(1);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_isTesting)
        {
            DialogResult = ConnectionSucceeded;
            Close();
            e.Handled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isTesting) return;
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
            1 => "Adım 1 / 4 · Supabase Projesi & SQL Şeması",
            2 => "Adım 2 / 4 · Project URL & Publishable/Anon Key",
            3 => "Adım 3 / 4 · Canlı Bağlantı Testi & Realtime",
            _ => "Adım 4 / 4 · iPhone PWA (Vercel) & ESP-32S USB"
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
        if (!_isTesting) SetStep(_step - 1);
    }

    private void NextBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isTesting) return;

        if (_step == 2)
        {
            if (!ValidateAndSaveStep2(requireNonEmpty: true))
                return;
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

    private bool ValidateAndSaveStep2(bool requireNonEmpty)
    {
        string url = WizardSupabaseUrlBox.Text.Trim().TrimEnd('/');
        string key = WizardSupabaseKeyBox.Password.Trim();

        if (requireNonEmpty && (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(key)))
        {
            Step2FeedbackText.Text = "Devam etmek için SUPABASE_URL ve Publishable/Anon Key bilgilerini gir.";
            Step2FeedbackText.Foreground = (Brush)FindResource("DangerTextBrush");
            return false;
        }

        if (!string.IsNullOrWhiteSpace(url) && !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            Step2FeedbackText.Text = "Geçerli bir Supabase URL gir (ör. https://xxxx.supabase.co).";
            Step2FeedbackText.Foreground = (Brush)FindResource("DangerTextBrush");
            return false;
        }

        if (key.StartsWith("sb_secret_", StringComparison.OrdinalIgnoreCase))
        {
            Step2FeedbackText.Text = "Güvenlik uyarısı: 'sb_secret_...' sunucu anahtarıdır! Lütfen 'sb_publishable_...' veya 'anon public' anahtarını gir.";
            Step2FeedbackText.Foreground = (Brush)FindResource("DangerTextBrush");
            return false;
        }

        var current = _secretStore.Load();
        _secretStore.Save(current with
        {
            SupabaseUrl = url,
            SupabaseAnonKey = key
        });

        _data.Settings.SupabaseSyncEnabled = true;
        _storage.Save(_data);

        Step2FeedbackText.Text = "Supabase bilgileri Windows DPAPI (secrets.dpapi) ile şifrelenerek kaydedildi.";
        Step2FeedbackText.Foreground = (Brush)FindResource("SuccessTextBrush");
        return true;
    }

    private void CopySqlSchema_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string sql = EmbeddedSqlSchema;
            string externalPath = Path.Combine(AppContext.BaseDirectory, "docs", "supabase_schema.sql");
            if (File.Exists(externalPath))
                sql = File.ReadAllText(externalPath);

            System.Windows.Clipboard.SetText(sql);
            Step1FeedbackText.Text = "✓ SQL şeması panoya kopyalandı! Supabase SQL Editor'e yapıştırıp Run'a basabilirsin.";
            Step1FeedbackText.Foreground = (Brush)FindResource("SuccessTextBrush");
        }
        catch (Exception ex)
        {
            Step1FeedbackText.Text = "Panoya kopyalanamadı: " + ex.Message;
            Step1FeedbackText.Foreground = (Brush)FindResource("DangerTextBrush");
        }
    }

    private void ImportDotEnv_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = ".env Dosyası Seç",
            Filter = "Env Dosyaları (*.env;.env*)|*.env;.env*|Tüm Dosyalar (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var map = SupabaseSyncService.ParseDotEnvFile(dlg.FileName);
            bool found = false;
            if (map.TryGetValue("SUPABASE_URL", out var url) && !string.IsNullOrWhiteSpace(url))
            {
                WizardSupabaseUrlBox.Text = url.Trim().TrimEnd('/');
                found = true;
            }
            if (map.TryGetValue("SUPABASE_ANON_KEY", out var key) && !string.IsNullOrWhiteSpace(key))
            {
                WizardSupabaseKeyBox.Password = key.Trim();
                found = true;
            }

            Step2FeedbackText.Text = found
                ? $"✓ .env dosyası okundu ({Path.GetFileName(dlg.FileName)})."
                : "Dosyada SUPABASE_URL veya SUPABASE_ANON_KEY bulunamadı.";
            Step2FeedbackText.Foreground = (Brush)FindResource(found ? "SuccessTextBrush" : "DangerTextBrush");
        }
        catch (Exception ex)
        {
            Step2FeedbackText.Text = ".env okunamadı: " + ex.Message;
            Step2FeedbackText.Foreground = (Brush)FindResource("DangerTextBrush");
        }
    }

    private void CopyEnvForVercel_Click(object sender, RoutedEventArgs e)
    {
        string url = WizardSupabaseUrlBox.Text.Trim().TrimEnd('/');
        string key = WizardSupabaseKeyBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(key))
        {
            var msg = "Önce Adım 2'de SUPABASE_URL ve SUPABASE_ANON_KEY değerlerini gir.";
            Step2FeedbackText.Text = msg;
            Step4FeedbackText.Text = msg;
            return;
        }

        try
        {
            string envBlock = $"SUPABASE_URL={url}\nSUPABASE_ANON_KEY={key}";
            System.Windows.Clipboard.SetText(envBlock);
            string okMsg = "✓ Vercel Environment Variables için .env bloğu panoya kopyalandı (Key kutusuna Ctrl+V yapabilirsin).";
            Step2FeedbackText.Text = okMsg;
            Step2FeedbackText.Foreground = (Brush)FindResource("SuccessTextBrush");
            Step4FeedbackText.Text = okMsg;
            Step4FeedbackText.Foreground = (Brush)FindResource("SuccessTextBrush");
        }
        catch { }
    }

    private async void TestSupabase_Click(object sender, RoutedEventArgs e)
    {
        if (_isTesting) return;
        if (!ValidateAndSaveStep2(requireNonEmpty: true))
        {
            ShowStep3Status("Adım 2'deki SUPABASE_URL veya Publishable/Anon Key geçersiz. Geri dönüp kontrol et.", isError: true);
            return;
        }

        _isTesting = true;
        TestSupabaseBtn.IsEnabled = false;
        TestSupabaseBtn.Content = "Bağlantı test ediliyor...";
        BackBtn.IsEnabled = false;
        NextBtn.IsEnabled = false;
        ShowStep3Status("Supabase REST & Realtime bağlantısı doğrulanıyor...", isError: false);

        try
        {
            var cfg = SupabaseSyncService.ResolveConfig(_secretStore.Load());
            _supabaseSync.Configure(cfg, enabled: true);

            var pull = await _supabaseSync.PullInitialAsync(_today);
            if (!pull.Ok)
            {
                string hint = (pull.Error ?? string.Empty).Contains("404") || (pull.Error ?? string.Empty).Contains("relation")
                    ? "\n\nİpucu: Adım 1'deki SQL şemasını Supabase SQL Editor'de çalıştırdığından emin ol."
                    : string.Empty;
                ShowStep3Status($"Bağlantı hatası: {pull.Error}{hint}", isError: true);
                return;
            }

            ConnectionSucceeded = true;
            string eloPart = pull.AppState != null
                ? $"ELO: {pull.AppState.FaceitElo} (Lv. {pull.AppState.FaceitLevel}) · GIF: {pull.AppState.IdleGifId}"
                : "app_state hazır";
            ShowStep3Status(
                $"✓ Supabase bağlantısı doğrulandı ve şifreli kaydedildi!\n" +
                $"• Durum: {eloPart}\n" +
                $"• Bugünün özel görevleri: {pull.TodayTasks.Count} kayıt\n" +
                $"• Realtime WebSocket akışı arka planda aktif.",
                isError: false,
                isSuccess: true);
            NextBtn.Content = "İleri ›";
        }
        catch (Exception ex)
        {
            ShowStep3Status($"Beklenmeyen hata: {ex.Message}", isError: true);
        }
        finally
        {
            _isTesting = false;
            TestSupabaseBtn.IsEnabled = true;
            TestSupabaseBtn.Content = ConnectionSucceeded ? "Yeniden Test Et" : "Bağlantıyı Test Et & Kaydet";
            BackBtn.IsEnabled = true;
            NextBtn.IsEnabled = true;
        }
    }

    private void ShowStep3Status(string message, bool isError, bool isSuccess = false)
    {
        Step3StatusBox.Visibility = Visibility.Visible;
        Step3StatusText.Text = message;
        if (isError)
        {
            Step3StatusBox.BorderBrush = (Brush)FindResource("DangerTextBrush");
            Step3StatusText.Foreground = (Brush)FindResource("DangerTextBrush");
        }
        else if (isSuccess)
        {
            Step3StatusBox.BorderBrush = (Brush)FindResource("SuccessSoftBorderBrush");
            Step3StatusText.Foreground = (Brush)FindResource("SuccessTextBrush");
        }
        else
        {
            Step3StatusBox.BorderBrush = (Brush)FindResource("BorderBrushSoft");
            Step3StatusText.Foreground = (Brush)FindResource("TextPrimaryBrush");
        }
    }

    private void OpenSupabaseDashboard_Click(object sender, RoutedEventArgs e) => OpenExternalUrl(SupabaseDashboardUrl);
    private void OpenVercelNew_Click(object sender, RoutedEventArgs e) => OpenExternalUrl(VercelNewProjectUrl);

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }
}
