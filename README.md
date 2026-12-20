# RotaElo

**Competitive Planning, FACEIT ELO Progression, iPhone PWA & ESP-32S Hardware Hub**

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20%2B%20iOS%20PWA%20%2B%20ESP--32S-0A84FF?style=flat-square)
![Runtime](https://img.shields.io/badge/.NET-10%20WPF%20(Zero%20NuGet)-512BD4?style=flat-square)
![Realtime](https://img.shields.io/badge/Sync-Supabase%20Realtime%20%2B%20Vercel%20PWA-3ECF8E?style=flat-square)
![Tests](https://img.shields.io/badge/Unit%20Tests-240%2B%20Passing-22C55E?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-71717A?style=flat-square)

**[English](#english) · [Türkçe](#türkçe) · [iPhone PWA & Supabase](#iphone-pwa--supabase-realtime)**

---

## Desktop App Screenshots / Masaüstü Uygulama Görüntüleri

| Main Dashboard (Apple HIG SplitView & FACEIT ELO) | FACEIT Level 1–10 Profile, W/L Form & ELO Ledger |
| :---: | :---: |
| ![RotaElo Dashboard](docs/screenshots/dashboard.png) | ![RotaElo FACEIT Profile](docs/screenshots/profile_elo.png) |

| Weekly Timetable (Solid Cards, Bi-Weekly Lab & Attendance ELO) | Focus Pomodoro Timer (MP3 Audio & Course Chips) |
| :---: | :---: |
| ![RotaElo Timetable](docs/screenshots/timetable.png) | ![RotaElo Pomodoro](docs/screenshots/pomodoro.png) |

---

<a id="iphone-pwa--supabase-realtime"></a>

## iPhone Standalone PWA (`web_pwa/` · Vercel + Supabase Realtime)

Full feature parity with the desktop app inside a zero-bloat, dark-mode **iPhone Safari Standalone PWA** (`Add to Home Screen`), synchronized in real time with PC **RotaElo** and the **ESP-32S** desktop display via **Supabase PostgreSQL + Phoenix Realtime WebSockets**:

| Takvim & Alışkanlıklar | Bağımlılıklar & Limitler | Haftalık Ders Programı | Pomodoro Odak | FACEIT Profil & Grafik |
| :---: | :---: | :---: | :---: | :---: |
| <img src="docs/screenshots/pwa_calendar.png" width="185" alt="iPhone PWA Calendar & Habits" /> | <img src="docs/screenshots/pwa_limits.png" width="185" alt="iPhone PWA Addictions & Self-Control Limits" /> | <img src="docs/screenshots/pwa_timetable.png" width="185" alt="iPhone PWA Weekly Timetable" /> | <img src="docs/screenshots/pwa_focus.png" width="185" alt="iPhone PWA Pomodoro Focus" /> | <img src="docs/screenshots/pwa_profile.png" width="185" alt="iPhone PWA FACEIT Profile & Analytics" /> |

---

## System Architecture / Sistem Mimarisi

```mermaid
flowchart LR
    PWA["iPhone Safari PWA<br/>(web_pwa/ · Vercel · Service Worker)"]
    SB["Supabase Cloud<br/>(PostgreSQL · JSONB · RLS · Phoenix Realtime WS)"]
    PC["RotaElo Desktop<br/>(.NET 10 WPF · Zero NuGet · Authoritative Engine)"]
    AM["Windows Apple Music<br/>(Native WinRT COM · GSMTC)"]
    ESP["ESP-32S Digital ID Card<br/>(Win32 UART 115200 8N1 · < 1 KB JSON)"]
    AI["Gmail TLS IMAP + Gemini AI<br/>& Google Calendar / Tasks"]

    PWA <-->|"REST + Realtime WS<br/>(mobile_snapshot / mobile_actions)"| SB
    SB <-->|"ClientWebSocket + PostgREST"| PC
    AM -->|"Local-Only Media Events"| PC
    AI <-->|"TLS IMAP / OAuth 2.0 / REST"| PC
    PC -->|"1-2 Hz '\n' JSON (DTR/RTS Off)"| ESP
```

### Real-Time Bidirectional Sync Flow (Optimistic UI + Authoritative PC Engine)

```mermaid
sequenceDiagram
    participant Phone as iPhone PWA (Safari Standalone)
    participant Supa as Supabase (PostgreSQL + Realtime WS)
    participant PC as RotaElo Desktop (C# Authoritative Engine)
    participant ESP as ESP-32S (USB UART 115200)

    Phone->>Phone: User taps "+1 Step", "Attended", "Clean", or "Start Pomodoro"
    Phone->>Supa: Optimistic UI update + append UUID action to app_state.mobile_actions
    Supa-->>PC: Phoenix Realtime postgres_changes (UPDATE app_state)
    PC->>PC: Deduplicate action UUID -> run FACEIT ELO / Streak / Heatmap engine -> save data.json
    PC->>Supa: Push authoritative faceit_elo, mobile_snapshot & clear mobile_actions
    Supa-->>Phone: Realtime push updates exact ELO, streaks & charts (~200 ms)
    PC->>ESP: Push compact < 1 KB '\n' JSON frame (Pomodoro, ELO, Today's Tasks, Apple Music)
```

---

<a id="english"></a>

## English

**RotaElo** is a lightweight, **zero-NuGet-dependency** native Windows **.NET 10 WPF** desktop application paired with a full 5-tab **iPhone Standalone PWA**, **Supabase Realtime** cloud synchronization backend, native **Windows GSMTC Apple Music** media tracker, and a live **ESP-32S USB UART** hardware bridge.

Designed for engineering students and competitive self-trackers, RotaElo combines daily academic planning, multi-step habits, bi-weekly university timetables, Pomodoro focus sessions, and self-control tracking under a **FACEIT-style Level 1–10 ELO rating engine** — with real derank risk for missed mandatory habits or skipped classes.

### Deep Dive: iPhone PWA & Supabase Cloud Architecture

Rather than building a stripped-down companion web page, RotaElo's mobile layer (`web_pwa/`) mirrors the entire desktop feature set while preserving **single-source-of-truth ELO integrity**:

* **5 Native iOS Bottom Tabs (Zero Feature Loss):**
  1. **Calendar (`Takvim`):** Interactive monthly grid with category dots, day-specific tasks/reminders/bonus events, multi-step `+`/`-` counters (`2/3`), daily habits, and collapsible **Off-Day Bonus** cards.
  2. **Limits (`Limitler`):** Date-navigable self-control & addiction tracker — Smoking (`+1`, `+10`, `+20`, `-1`, `Clean`, automatic TL pack/unit cost calculation), Alcohol, **Self-Control multi-count** (`Clean`, `+1`, `-1`, streak & record), and Screen Time (`+15m`, `+30m`, `+1h`, `-15m`, dynamic limit bar).
  3. **Timetable (`Dersler`):** Weekly switcher (`Prev / This Week / Next`), Mon–Fri pills, solid high-contrast course cards, **bi-weekly lab anchoring** (`2H · Aktif`), and one-tap attendance (`✓ Attended +ELO` / `✕ Missed -ELO` / `Undo`).
  4. **Focus (`Odak`):** Drift-free Pomodoro countdown synchronized via UTC ISO timestamp (`pomodoro_end_at`) across iPhone, PC, and ESP-32S, quick presets (`45/15`, `25/5`, `50/10`), course label chips, and weekly `+100 Bonus ELO` goal progress bar.
  5. **Profile (`Profil`):** Live FACEIT Level 1–10 ring, Peak ELO & Win Streak, 10-day `W/L` form strip, 7-day Pomodoro bar chart, weekly limits & TL spend breakdown, and recent ELO transaction ledger. *(ESP-32S idle GIF selection is tucked cleanly inside the `⚙` Settings modal so the main screens stay clutter-free.)*
* **Single-Row Snapshot + Idempotent Action Queue (`docs/supabase_schema.sql`):**
  * `public.app_state` (`id = 1` singleton): Stores core Pomodoro/FACEIT/GIF state alongside `mobile_snapshot` (`jsonb`: 130-day calendar window, habits, timetable, addictions, analytics) and `mobile_actions` (`jsonb`: UUID-tagged mobile actions).
  * Every mobile action (`task_add`, `task_step`, `task_delete`, `habit_step`, `attendance_set`, `addiction_adjust/clean/undo`) renders optimistically on iPhone, then executes through RotaElo's authoritative C# engine (`Services/MobileSyncSnapshot.cs`) with **UUID replay protection** — making duplicate ELO rewards or double penalties impossible.
  * `public.tasks`: Strictly filters **today-only special tasks/deadlines** (excluding daily habits and fixed weekly courses) for clean ESP-32S rendering and iOS **Scriptable** home-screen widgets.
* **Security & Zero-Secret Cloud Deployment:**
  * Desktop credentials (`SUPABASE_URL`, `SUPABASE_ANON_KEY`) are encrypted per-user with **Windows DPAPI** (`secrets.dpapi`) and never written to `data.json` or Git.
  * Built-in 4-step **Supabase Setup Wizard** (`SupabaseSetupWizardWindow`) enforces an automatic guard that blocks accidental entry of `sb_secret_*` / `service_role` keys.
  * Supports both quick personal RLS and strict single-user Supabase Auth UUID locking (`auth.uid() = '<USER_UUID>'`).
  * **Vercel** static deployment (`web_pwa/vercel.json` + `web_pwa/build-config.mjs`) injects `SUPABASE_URL` & `SUPABASE_ANON_KEY` into `config.js` at build time from Vercel Environment Variables — zero keys in the repository.

### Evolution Since Initial Release (`v1.0` → `v4.1`)

| Version | Major Engineering Additions |
| :--- | :--- |
| **v1.0** | Local-first .NET 10 WPF calendar & habit widget, raw zero-NuGet TLS Gmail IMAP client, Gemini AI structured JSON mail parser, Windows DPAPI credential encryption, atomic JSON persistence, and custom Windows Installer (`RotaEloSetup`). |
| **v2.0** | **Multi-step daily targets** (`TargetCount > 1` with incremental ELO & undo), **off-day bonus habit completions** without breaking recurrence streaks, **Google Calendar & Google Tasks two-way sync** (loopback OAuth 2.0 via `HttpListener` + 4-step wizard), and **academic priority mail sorting** (`Exam → Quiz → Homework → Lab/Project → Event`, newest first). |
| **v3.0** | Draggable `GridSplitter` layout, high-contrast solid-card **Weekly Timetable** with bi-weekly course anchoring & attendance tracking, customizable **MP3 Pomodoro Timer** (`45/15`, `25/5`, `50/10`) with weekly focus analytics & `+100 ELO` goal bonus, and **Addictions & Self-Control Limits** module (multi-count daily tracking, TL cost analytics, 7-day Profile matrix). |
| **v3.5** | **FACEIT ELO (Level 1–10)** competitive engine (dynamic tier arcs, compressed Season 0 migration, `100 ELO` floor, idempotent end-of-day penalties, 10-day `W/L` form, 3+ Win streak bonus) + full **Apple HIG SplitView** UI overhaul. |
| **v4.0** | **ESP-32S USB Serial Bridge** (`115200` baud Win32 P/Invoke, `DTR/RTS` disabled, port-busy detection, `< 1 KB` single-line JSON), **native WinRT COM GSMTC Apple Music tracker** (local-only), and **Supabase PostgreSQL + Phoenix Realtime WebSocket** sync. |
| **v4.1** | Full 5-tab **iPhone Standalone PWA** (`Calendar`, `Limits`, `Timetable`, `Focus`, `Profile`) with `mobile_snapshot`/`mobile_actions` authoritative bidirectional sync, built-in **4-Step Supabase/Vercel/ESP-32S Setup Wizard**, and opaque `sb_publishable_*` key support. |

### Engineering Skills & Technical Competencies Demonstrated

This project was intentionally built with **zero third-party NuGet packages** to practice low-level systems engineering, protocol implementation, hardware interfacing, and full-stack cloud architecture from first principles:

* **Embedded Systems & Hardware Interfacing:**
  * Native Win32 `kernel32.dll` UART driver (`CreateFileW`, `GetCommState`/`SetCommState` `DCB`, `COMMTIMEOUTS`) at `115200 8N1` with explicit `DTR/RTS` suppression to prevent ESP-32S auto-reset boot loops.
  * Hot-unplug resilient background worker, Win32 `ERROR_ACCESS_DENIED`/`ERROR_SHARING_VIOLATION` busy-port diagnostics (e.g., open Serial Monitor), `< 1 KB` UTF-8 JSON framing (`\n`-delimited), and `1–2 Hz` rate limiting.
* **Windows OS Internals & Native Interop:**
  * Zero-NuGet **WinRT COM vtable P/Invoke** (`combase.dll`: `RoGetActivationFactory`, `HSTRING`, agile `TypedEventHandler` COM sinks) subscribing directly to Windows `GlobalSystemMediaTransportControlsSessionManager` (GSMTC) for real-time Apple Music telemetry & playback position interpolation.
  * **Windows DPAPI** (`crypt32.dll` `CryptProtectData`/`CryptUnprotectData`) per-user encryption with app-specific entropy, secure memory zeroing (`CryptographicOperations.ZeroMemory`), and silent v1→v2 schema migration.
  * Native `user32.dll` desktop widget pinning, System Tray integration, Registry COM port discovery, and single-instance Mutex locking.
* **Networking, Protocols & Cloud Sync:**
  * Custom **Supabase Realtime** client built over `System.Net.WebSockets.ClientWebSocket` (Phoenix Channels v1.0.0 `phx_join`, `postgres_changes`, 25s heartbeats, exponential backoff, echo-loop suppression) paired with PostgREST JSONB upserts and authoritative action reconciliation.
  * Raw **TLS IMAP4rev1** client (`SslStream`) with `{N}` literal block parsing, desync protection, and CRLF sanitization.
  * **Google OAuth 2.0** loopback auth flow (`HttpListener`), silent refresh-token rotation, idempotent Calendar/Tasks synchronization, and **Gemini REST API** structured JSON schema extraction.
* **Full-Stack Mobile PWA & DevOps:**
  * Mobile-first 5-tab **iPhone Safari Standalone PWA** (`web_pwa/`) with `manifest.json`, network-first app-shell Service Worker (`sw.js`), Supabase JS v2 Realtime subscriptions, ISO-timestamp drift-free Pomodoro synchronization, and zero-secret Vercel deployment (`build-config.mjs` + `vercel.json`).
  * PostgreSQL schema design (`docs/supabase_schema.sql`) with JSONB snapshots/queues, `updated_at` triggers, `REPLICA IDENTITY FULL`, Row Level Security (RLS), and Scriptable iOS widget REST endpoints.
* **Software Architecture & Verification:**
  * Clean modular C# / .NET 10 WPF architecture, atomic crash-safe file writes (`Flush(true)` + rolling 7-day backups), and **240+ deterministic unit tests** covering mobile snapshot/action reconciliation, serial framing, WinRT GSMTC filtering, Supabase REST/Realtime parsing, FACEIT ELO boundaries, IMAP literals, DPAPI migration, and installer safety guards.

### Quick Start

#### 1. Build Desktop App & Installer (Windows 10/11 + .NET 10 SDK)
```powershell
git clone https://github.com/BurakKutayKuzucu/RotaElo.git
cd RotaElo
dotnet build RotaElo.csproj -c Release
dotnet build Installer/RotaEloSetup.csproj -c Release
```

#### 2. Set Up Supabase + iPhone PWA on Vercel (Built-In 4-Step Wizard)
1. **Database Schema (Supabase):** Create a free project on [supabase.com](https://supabase.com), open **SQL Editor**, and run [`docs/supabase_schema.sql`](docs/supabase_schema.sql) (also one-click copyable inside RotaElo's Setup Wizard).
2. **Connect Desktop App:** Open **Settings → General → Supabase & iPhone PWA → `Kurulum Sihirbazı`** → paste your `SUPABASE_URL` and `sb_publishable_*` (or `anon public`) key → click **Test & Save** (encrypted via Windows DPAPI; `sb_secret_*` is automatically rejected).
3. **Deploy iPhone PWA (Vercel):** Import your fork on [vercel.com](https://vercel.com), set **Root Directory** to `web_pwa`, add `SUPABASE_URL` and `SUPABASE_ANON_KEY` in Environment Variables, and deploy.
4. **Install on iPhone:** Open your Vercel URL in iPhone Safari → **Share → Add to Home Screen** (`Ana Ekrana Ekle`) for fullscreen, native-like real-time sync with your PC and ESP-32S.

### License

Licensed under the [MIT License](LICENSE) — `Copyright (c) 2026 RotaElo`.

* **GitHub Issues:** [RotaElo Issues](https://github.com/BurakKutayKuzucu/RotaElo/issues)
* **GitHub Profile:** [BurakKutayKuzucu](https://github.com/BurakKutayKuzucu)

---

<a id="türkçe"></a>

## Türkçe

**RotaElo**; sıfır harici NuGet paketiyle geliştirilmiş yerel **Windows .NET 10 WPF** masaüstü uygulamasını, 5 sekmeli tam özellikli **iPhone Standalone PWA** arayüzünü, **Supabase Realtime** bulut senkronizasyonunu, yerel **Windows GSMTC Apple Music** takibini ve **ESP-32S USB UART** donanım köprüsünü tek bir ekosistemde birleştiren rekabetçi bir planlama ve odak platformudur.

Mühendislik öğrencileri ve disiplinli çalışanlar için tasarlanan RotaElo; günlük akademik görevleri, çok adımlı alışkanlıkları, 2 haftada bir destekli ders programını, Pomodoro seanslarını ve öz kontrol/limit takibini **FACEIT tarzı Level 1–10 ELO** sistemiyle yönetir — kaçırılan zorunlu dersler veya yapılmayan alışkanlıklar gerçek **derank (-ELO)** riski taşır.

### Detaylı Bakış: iPhone PWA & Supabase Bulut Mimarisi

RotaElo'nun mobil tarafı (`web_pwa/`) kırpılmış bir yardımcı sayfa değildir; masaüstündeki tüm modülleri sıfır özellik kaybıyla iPhone'a taşır ve **tek gerçek kaynak (Single Source of Truth)** ELO bütünlüğünü korur:

* **5 Yerel iOS Alt Sekmesi (Sıfır Özellik Kaybı):**
  1. **Takvim:** Renkli görev noktalı aylık takvim, seçili günün görev/anımsatıcı/bonus ekleme-silme işlemleri, çok adımlı (`2/3`) sayaçlar, günlük alışkanlıklar ve açılır **Off Günü / Bonus** kartları.
  2. **Limitler (Bağımlılıklar):** Gün gezginli takip — Sigara (`+1`, `+10`, `+20`, `-1`, `Temiz` + otomatik TL gider hesabı), Alkol, **Öz Kontrol çoklu adet** (`Temiz`, `+1`, `-1`, aktif seri & rekor) ve Ekran Süresi (`+15dk`, `+30dk`, `+1s`, `-15dk`, dinamik limit çubuğu).
  3. **Dersler:** Hafta geçişi (`Önceki / Bu Hafta / Sonraki`), Pzt–Cum seçici, tam opak yüksek kontrastlı ders kartları, **2 haftada bir lab desteği** (`2H · Aktif`) ve tek dokunuşla yoklama (`✓ Katıldım +ELO` / `✕ Katılmadım -ELO` / `Geri Al`).
  4. **Odak (Pomodoro):** UTC ISO zaman damgası (`pomodoro_end_at`) sayesinde PC, iPhone ve ESP-32S arasında saniyesi saniyesine kaymasız geri sayım, hazır süreler (`45/15`, `25/5`, `50/10`), ders etiket chipleri ve haftalık `+100 Bonus ELO` ilerleme çubuğu.
  5. **Profil:** Canlı FACEIT Level 1–10 halkası, Peak ELO & Win Streak, son 10 gün `W/L` formu, 7 günlük Pomodoro çubuk grafiği, haftalık limit & TL harcama özeti ve son ELO hareketleri. *(ESP-32S bekleme GIF seçimi ana ekranı işgal etmemesi için `⚙` Ayarlar penceresine alınmıştır.)*
* **Tek Satır Snapshot + Çift ELO Korumalı İşlem Kuyruğu (`docs/supabase_schema.sql`):**
  * `public.app_state` (`id = 1` tekil satır): Canlı Pomodoro/FACEIT/GIF durumuyla birlikte `mobile_snapshot` (`jsonb`: 130 günlük takvim penceresi, alışkanlıklar, ders programı, limitler, grafikler) ve `mobile_actions` (`jsonb`: UUID etiketli mobil aksiyon kuyruğu) alanlarını taşır.
  * iPhone'dan yapılan her hamle (`task_add`, `task_step`, `habit_step`, `attendance_set`, `addiction_adjust/clean/undo`) telefonda anında (optimistik) görünür; eş zamanlı olarak PC'deki otoriter C# motoru (`Services/MobileSyncSnapshot.cs`) üzerinden **UUID tekrar korumasıyla** işlenir ve kesin ELO/seri/heatmap sonucu geri yazılır — çift ELO ödülü veya çift ceza kesinlikle oluşmaz.
  * `public.tasks`: Yalnızca **bugüne özel görev/teslimleri** senkronlar (günlük alışkanlık ve rutin dersleri hariç tutar); böylece ESP-32S ekranı ve iPhone **Scriptable** ana ekran widget'ı her zaman temiz kalır.
* **Güvenlik & Anahtarsız Bulut Dağıtımı:**
  * Masaüstü Supabase bilgileri **Windows DPAPI** (`secrets.dpapi`) ile şifrelenir; `data.json` veya Git reposuna asla yazılmaz.
  * Dahili 4 adımlı **Kurulum Sihirbazı** (`SupabaseSetupWizardWindow`), yanlışlıkla sunucu anahtarı (`sb_secret_*` / `service_role`) girilmesini otomatik engeller.
  * **Vercel** dağıtımı (`web_pwa/vercel.json` + `web_pwa/build-config.mjs`) anahtarları build anında Vercel Environment Variables'dan okuyup `config.js` üretir — repoda tek bir gizli anahtar bulunmaz.

### İlk Sürümden Bu Yana Eklenenler (`v1.0` → `v4.1`)

| Sürüm | Öne Çıkan Mühendislik Eklemeleri |
| :--- | :--- |
| **v1.0** | Yerel .NET 10 WPF takvim ve alışkanlık widget'ı, sıfır NuGet TLS Gmail IMAP istemcisi, Gemini AI yapılandırılmış JSON mail analizi, Windows DPAPI şifreleme, atomik JSON depolama ve özel kurulum sihirbazı (`RotaEloSetup`). |
| **v2.0** | **Çok adımlı günlük hedefler** (`TargetCount > 1`, adım başı ELO + geri alma), **off günü bonus alışkanlık tamamlama**, **Google Calendar & Google Tasks çift yönlü senkronizasyon** (`HttpListener` OAuth 2.0 + 4 adımlı kurulum sihirbazı) ve **akademik öncelikli mail sıralama** (`Sınav → Quiz → Ödev → Lab/Proje → Etkinlik`, en yeni üstte). |
| **v3.0** | Sürüklenebilir `GridSplitter` düzeni, tam opak kartlı **Haftalık Ders Programı** (2 haftada bir lab desteği & yoklama ELO'su), MP3 sesli **Pomodoro Zamanlayıcı** (haftalık grafik + `+100 ELO` hedef bonusu) ve **Bağımlılıklar & Öz Kontrol Limitleri** modülü (çoklu adet sayacı, TL gider hesabı, 7 günlük Profil matrisi). |
| **v3.5** | **FACEIT ELO (Level 1–10)** rekabetçi derecelendirme motoru (Sezon 0 göçü, `100 ELO` tabanı, idempotent gün sonu cezası, 10 günlük `W/L` formu, 3+ galibiyet seri bonusu) ve **Apple HIG SplitView** arayüz yenilemesi. |
| **v4.0** | **ESP-32S USB Seri Port Köprüsü** (`115200` baud Win32 P/Invoke, `DTR/RTS` kapalı, meşgul port tespiti, `< 1 KB` tek satır JSON), native **WinRT COM GSMTC Apple Music takibi** (yalnızca yerel) ve **Supabase PostgreSQL + Phoenix Realtime WebSocket** senkronizasyonu. |
| **v4.1** | 5 sekmeli tam özellikli **iPhone Standalone PWA** (`Takvim`, `Limitler`, `Dersler`, `Odak`, `Profil`), `mobile_snapshot`/`mobile_actions` otoriter çift yönlü senkron motoru, 4 adımlı **Supabase / Vercel / ESP-32S Kurulum Sihirbazı** ve `sb_publishable_*` anahtar desteği. |

### Bu Projede Kullanılan Teknik Yetkinlikler (Mühendislik & Staj Portföy Özeti)

Harici kütüphanelere yaslanmak yerine temel sistem, protokol ve donanım katmanlarını derinlemesine uygulamak amacıyla proje **sıfır harici NuGet bağımlılığı** ile geliştirilmiştir:

* **Gömülü Sistemler & Donanım Haberleşmesi:**
  * Win32 `kernel32.dll` P/Invoke ile sıfırdan UART sürücüsü (`CreateFileW`, `DCB`, `COMMTIMEOUTS`), `115200 8N1` akış, ESP-32S boot-loop engelleyen `DTR/RTS` kontrolü, kablo kopmasında otomatik yeniden bağlanma, meşgul COM port hata tespiti, `< 1 KB` `\n`-sonlu JSON paketleme ve `1–2 Hz` hız sınırlama.
* **Windows İşletim Sistemi & Düşük Seviye Interop:**
  * Sıfır NuGet ile native **WinRT COM vtable P/Invoke** (`combase.dll`, `RoGetActivationFactory`, agile `TypedEventHandler` COM sink) kullanarak Windows **GSMTC** üzerinden anlık Apple Music parça/süre takibi.
  * **Windows DPAPI** (`crypt32.dll`) ile kullanıcıya özel şifreleme, hassas bellek temizliği (`ZeroMemory`) ve sessiz v1→v2 şema göçü.
  * Win32 `user32.dll` masaüstü sabitleme, Sistem Tepsisi (Tray), Registry COM port tarama ve tekil örnek (Mutex) kilidi.
* **Ağ Protokolleri, Güvenlik & Bulut Senkronizasyonu:**
  * `ClientWebSocket` üzerinde sıfırdan **Supabase Realtime** (Phoenix Channels v1.0.0 `phx_join`, `postgres_changes`, 25 sn heartbeat, üstel geri çekilme, yankı engelleme) + PostgREST JSONB snapshot/kuyruk uzlaştırması.
  * `SslStream` ile ham **TLS IMAP4rev1** protokol istemcisi (`{N}` literal ayrıştırma ve desync koruması).
  * **Google OAuth 2.0** loopback yetkilendirme (`HttpListener`), token yenileme, idempotent Calendar/Tasks senkronu ve **Gemini REST API** JSON şema çıkarımı.
* **Full-Stack Mobil PWA & Dağıtım:**
  * iPhone Safari tam ekran uyumlu 5 sekmeli **PWA** (`web_pwa/`: `manifest.json`, network-first Service Worker, Supabase JS v2 Realtime, ISO timestamp tabanlı kaymasız Pomodoro) ve anahtarsız **Vercel** dağıtım hattı.
  * **PostgreSQL** tablo tasarımı (`docs/supabase_schema.sql`), JSONB snapshot/kuyruk yapısı, `updated_at` trigger'ları, Row Level Security (RLS) ve iPhone Scriptable widget REST sorguları.
* **Yazılım Mimarisi & Test Otomasyonu:**
  * Modüler C# / .NET 10 WPF mimarisi, atomik dosya yazımı (`Flush(true)` + 7 günlük yedekleme) ve mobil snapshot/aksiyon uzlaştırması, seri port, GSMTC, Supabase, FACEIT ELO, IMAP, DPAPI ve kurulum güvenliğini kapsayan **240+ deterministik birim testi**.

### Hızlı Kurulum

#### 1. Kaynak Koddan Derleme (Windows 10/11 + .NET 10 SDK)
```powershell
git clone https://github.com/BurakKutayKuzucu/RotaElo.git
cd RotaElo
dotnet build RotaElo.csproj -c Release
dotnet build Installer/RotaEloSetup.csproj -c Release
```

#### 2. Supabase + iPhone PWA (Vercel) Kurulumu (4 Adımlı Sihirbaz)
1. **Veritabanı (Supabase):** [supabase.com](https://supabase.com) üzerinde ücretsiz proje aç, **SQL Editor**'de [`docs/supabase_schema.sql`](docs/supabase_schema.sql) dosyasını çalıştır (uygulama içi Kurulum Sihirbazı'ndan da tek tıkla kopyalanabilir).
2. **Masaüstü Bağlantısı:** RotaElo → **Ayarlar → Genel → Supabase & iPhone PWA → `Kurulum Sihirbazı`** → `SUPABASE_URL` ve `sb_publishable_*` (veya `anon public`) anahtarını yapıştır → **Test Et & Kaydet** (Windows DPAPI ile şifrelenir; yanlışlıkla `sb_secret_*` girilirse otomatik reddeder).
3. **iPhone PWA Yayını (Vercel):** Repoyu [vercel.com](https://vercel.com)'a bağla, **Root Directory** olarak `web_pwa` seç, Environment Variables kısmına `SUPABASE_URL` ve `SUPABASE_ANON_KEY` ekleyip deploy et.
4. **iPhone Ana Ekrana Ekleme:** Çıkan linki iPhone Safari'de aç → **Paylaş → Ana Ekrana Ekle** ile PC ↔ iPhone ↔ ESP-32S hattını tam ekran kullan.

### Lisans

[MIT Lisansı](LICENSE) altında açık kaynak olarak sunulmuştur — `Copyright (c) 2026 RotaElo`.

* **GitHub Issues:** [RotaElo Issues](https://github.com/BurakKutayKuzucu/RotaElo/issues)
* **GitHub Profili:** [BurakKutayKuzucu](https://github.com/BurakKutayKuzucu)
