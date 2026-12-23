# RotaElo

**Competitive Planning, FACEIT ELO Progression, Scoped Gemini AI Assistant, iPhone PWA & ESP-32S Hardware Hub**

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20%2B%20iOS%20PWA%20%2B%20ESP--32S-1A73E8?style=flat-square)
![Runtime](https://img.shields.io/badge/.NET-10%20WPF%20(Zero%20NuGet)-512BD4?style=flat-square)
![AI](https://img.shields.io/badge/AI-Gemini%203.5%20Flash--Lite%20(Scoped%20JSON)-1E40AF?style=flat-square)
![Realtime](https://img.shields.io/badge/Sync-Supabase%20Realtime%20%2B%20Vercel%20PWA-3ECF8E?style=flat-square)
![Tests](https://img.shields.io/badge/Unit%20Tests-250%2B%20Passing-22C55E?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-71717A?style=flat-square)
[![Hardware](https://img.shields.io/badge/Hardware%20Repo-RotaElo--DeskHub%20(ESP--32S)-E7352C?style=flat-square)](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub)

**[English](#english) · [Türkçe](#türkçe) · [iPhone PWA & Supabase](#iphone-pwa--supabase-realtime) · [Scoped AI Assistant](#scoped-ai-assistant--motion) · [ESP-32S Hardware (`RotaElo-DeskHub`)](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub)**

---

## Desktop App Screenshots / Masaüstü Uygulama Görüntüleri

| Main Dashboard (Antigravity Dark UI & FACEIT ELO) | FACEIT Level 1–10 Profile, W/L Form & ELO Ledger |
| :---: | :---: |
| ![RotaElo Dashboard](docs/screenshots/dashboard.png) | ![RotaElo FACEIT Profile](docs/screenshots/profile_elo.png) |

| Weekly Timetable (Solid Cards, Bi-Weekly Lab & Attendance ELO) | Focus Pomodoro Timer (MP3 Audio & Course Chips) |
| :---: | :---: |
| ![RotaElo Timetable](docs/screenshots/timetable.png) | ![RotaElo Pomodoro](docs/screenshots/pomodoro.png) |

---

<a id="iphone-pwa--supabase-realtime"></a>

## iPhone Standalone PWA (`web_pwa/` · Vercel + Supabase Realtime + Deep-Navy WARP Motion)

Full feature parity with the desktop app inside a zero-bloat, **Google Antigravity Dark** **iPhone Safari Standalone PWA** (`Add to Home Screen`), featuring a **6-layer Deep-Navy Cloudflare WARP-inspired Focus Switch** and real-time bidirectional sync with PC **RotaElo** and the **ESP-32S** display:

| Takvim & Alışkanlıklar | Bağımlılıklar & Limitler | Haftalık Ders Programı | Deep-Navy WARP Pomodoro | FACEIT Profil & Grafik |
| :---: | :---: | :---: | :---: | :---: |
| <img src="docs/screenshots/pwa_calendar.png" width="185" alt="iPhone PWA Calendar & Habits" /> | <img src="docs/screenshots/pwa_limits.png" width="185" alt="iPhone PWA Addictions & Self-Control Limits" /> | <img src="docs/screenshots/pwa_timetable.png" width="185" alt="iPhone PWA Weekly Timetable" /> | <img src="docs/screenshots/pwa_focus.png" width="185" alt="iPhone PWA Deep-Navy WARP Pomodoro" /> | <img src="docs/screenshots/pwa_profile.png" width="185" alt="iPhone PWA FACEIT Profile & Analytics" /> |

---

## System Architecture / Sistem Mimarisi

```mermaid
flowchart LR
    PWA["iPhone Safari PWA<br/>(web_pwa/ · Vercel · Auto-Update SW)"]
    SB["Supabase Cloud<br/>(PostgreSQL · JSONB · RLS · Phoenix Realtime WS)"]
    PC["RotaElo Desktop<br/>(.NET 10 WPF · Zero NuGet · Authoritative Engine)"]
    LLM["Scoped Gemini AI Assistant<br/>(gemini-3.5-flash-lite · Strict JSON Router)"]
    AM["Windows Apple Music<br/>(Native WinRT COM · GSMTC)"]
    ESP["ESP-32S Digital ID Card<br/>(Win32 UART 115200 8N1 · < 1 KB JSON)"]
    AI["Gmail TLS IMAP + Gemini Parser<br/>& Google Calendar / Tasks"]

    PWA <-->|"REST + Realtime WS<br/>(mobile_snapshot / mobile_actions)"| SB
    SB <-->|"ClientWebSocket + PostgREST"| PC
    PC <-->|"Natural Language -> Structured Actions<br/>(Free-Tier Quota Safe + Inline Undo)"| LLM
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

    Phone->>Phone: User taps "+1 Step", "Attended", "Clean", or flips WARP Pomodoro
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

**RotaElo** is a lightweight, **zero-NuGet-dependency** native Windows **.NET 10 WPF** desktop application paired with a **scoped Gemini 3.5 Flash-Lite AI Assistant**, a full 5-tab **iPhone Standalone PWA**, **Supabase Realtime** cloud synchronization backend, native **Windows GSMTC Apple Music** media tracker, and a live **ESP-32S USB UART** hardware bridge.

Designed for engineering students and competitive self-trackers, RotaElo combines daily academic planning, multi-step habits, bi-weekly university timetables, Pomodoro focus sessions, and self-control tracking under a **FACEIT-style Level 1–10 ELO rating engine** — with real derank risk for missed mandatory habits or skipped classes.

<a id="scoped-ai-assistant--motion"></a>

### Scoped Gemini AI Assistant & Deep-Navy WARP Motion Engine

* **Built-In Scoped AI Assistant (`AI Asistan` — `Services/AiAssistantService.cs`):**
  * Runs directly inside the desktop app using the user's existing DPAPI-encrypted **free-tier Gemini API key** (`gemini-3.5-flash-lite`) with **zero external NuGet packages**.
  * **Natural-Language Action Router:** Type *"11 Ocak'ta CMPE finali var"* → automatically resolves cross-year date rollover (`2027-01-11`), classifies as `Sınav` (`#EF4444`, Reminder), adds it straight to the calendar, and syncs live to **Supabase → iPhone PWA** and **ESP-32S**.
  * **Whitelisted Non-Destructive Actions Only:** Supports `add_task`, `complete_task`, `add_habit`, `complete_habit`, `start_pomodoro`, `log_addiction`, and schedule/ELO Q&A. Strictly refuses out-of-scope chat to save quota, **never executes delete commands**, and embeds an inline **`Geri Al` (Undo)** button on every executed action card.
  * **Free-Tier Quota Engineering:** Ultra-compact system context (~1.2 KB: upcoming 30-day window + active habits/limits), 4-turn rolling chat window, 1.5s double-send debounce, and clean `429` rate-limit feedback.
* **Google Antigravity UI & 6-Layer Deep-Navy Cloudflare WARP Motion (`MainWindow.Motion.cs` & `web_pwa/`):**
  * **Matte Antigravity Dark/Light System:** Eye-friendly `#141518` / `#1A1C20` carbon-charcoal surfaces, crisp `1px` `#2E313A` hairlines, monochrome sidebar iconography, clean `#1A73E8` Google Blue primary actions, and zero-overlap `Ctrl K` command search pill.
  * **6-Layer Deep-Navy Cloudflare WARP Focus Switch:** Built identically in native WPF and iPhone PWA CSS — (1) tactile pre-tension liquid thumb squash on press, (2) keyframed liquid-stretch flight (`46 → 66 → 43 → 46px`) with `BackEase` elastic lock-in, (3) dual staggered concentric expanding sonar ripple rings (`0ms` & `165ms`), (4) cross-fading deep Lacivert gradient (`#0A193B → #14357D → #2563EB`) with continuous diagonal liquid-glass shimmer sweep, (5) `180°` rotating concentric thumb core ring, and (6) dual counter-phased deep-navy breathing aurora (`3.1s` / `4.3s`) that drops to `0%` CPU when idle.
  * **Fluid Choreography:** Tab transitions and modal overlays glide with Apple/Cloudflare-grade `ExponentialEase (Exponent=5)` curves.

### Deep Dive: iPhone PWA & Supabase Cloud Architecture

Rather than building a stripped-down companion web page, RotaElo's mobile layer (`web_pwa/`) mirrors the entire desktop feature set while preserving **single-source-of-truth ELO integrity**:

* **5 Native iOS Bottom Tabs (Zero Feature Loss):**
  1. **Calendar (`Takvim`):** Interactive monthly grid with category dots, day-specific tasks/reminders/bonus events, multi-step `+`/`-` counters (`2/3`), daily habits, and collapsible **Off-Day Bonus** cards.
  2. **Limits (`Limitler`):** Date-navigable self-control & addiction tracker — Smoking (`+1`, `+10`, `+20`, `-1`, `Clean`, automatic TL pack/unit cost calculation), Alcohol, **Self-Control multi-count** (`Clean`, `+1`, `-1`, streak & record), and Screen Time (`+15m`, `+30m`, `+1h`, `-15m`, dynamic limit bar).
  3. **Timetable (`Dersler`):** Weekly switcher (`Prev / This Week / Next`), Mon–Fri pills, solid high-contrast course cards, **bi-weekly lab anchoring** (`2H · Aktif`), and one-tap attendance (`✓ Attended +ELO` / `✕ Missed -ELO` / `Undo`).
  4. **Focus (`Odak`):** Drift-free Pomodoro countdown synchronized via UTC ISO timestamp (`pomodoro_end_at`) across iPhone, PC, and ESP-32S, 6-layer Deep-Navy WARP capsule switch, quick presets (`45/15`, `25/5`, `50/10`), course label chips, and weekly `+100 Bonus ELO` goal bar.
  5. **Profile (`Profil`):** Live FACEIT Level 1–10 ring, Peak ELO & Win Streak, 10-day `W/L` form strip, 7-day Pomodoro bar chart, weekly limits & TL spend breakdown, and recent ELO transaction ledger. *(ESP-32S idle GIF selection is tucked cleanly inside the `⚙` Settings modal.)*
* **Single-Row Snapshot + Idempotent Action Queue (`docs/supabase_schema.sql`):**
  * `public.app_state` (`id = 1` singleton): Stores core Pomodoro/FACEIT/GIF state alongside `mobile_snapshot` (`jsonb`: 130-day calendar window, habits, timetable, addictions, analytics) and `mobile_actions` (`jsonb`: UUID-tagged mobile actions).
  * Every mobile action renders optimistically on iPhone, then executes through RotaElo's authoritative C# engine (`Services/MobileSyncSnapshot.cs`) with **UUID replay protection** — making duplicate ELO rewards or double penalties impossible.
  * `public.tasks`: Strictly filters **today-only special tasks/deadlines** (excluding daily habits and fixed weekly courses) for clean ESP-32S rendering and iOS **Scriptable** home-screen widgets.
* **Security & Zero-Stale-Cache Vercel Deployment:**
  * Desktop credentials are encrypted per-user with **Windows DPAPI** (`secrets.dpapi`) and never written to `data.json` or Git; the 4-step Setup Wizard automatically blocks accidental `sb_secret_*` entry.
  * **Vercel** (`web_pwa/vercel.json` + `web_pwa/build-config.mjs`) injects `SUPABASE_URL` & `SUPABASE_ANON_KEY` into `config.js` at build time with `Cache-Control: no-cache`, versioned assets, and automatic Service Worker `controllerchange` reload so iPhone PWA updates roll out cleanly without stale caches.

### Evolution Since Initial Release (`v1.0` → `v4.3`)

| Version | Major Engineering Additions |
| :--- | :--- |
| **v1.0** | Local-first .NET 10 WPF calendar & habit widget, raw zero-NuGet TLS Gmail IMAP client, Gemini AI structured JSON mail parser, Windows DPAPI credential encryption, atomic JSON persistence, and custom Windows Installer (`RotaEloSetup`). |
| **v2.0** | **Multi-step daily targets** (`TargetCount > 1` with incremental ELO & undo), **off-day bonus habit completions** without breaking recurrence streaks, **Google Calendar & Google Tasks two-way sync** (loopback OAuth 2.0 via `HttpListener` + 4-step wizard), and **academic priority mail sorting** (`Exam → Quiz → Homework → Lab/Project → Event`, newest first). |
| **v3.0** | Draggable `GridSplitter` layout, high-contrast solid-card **Weekly Timetable** with bi-weekly course anchoring & attendance tracking, customizable **MP3 Pomodoro Timer** (`45/15`, `25/5`, `50/10`) with weekly focus analytics & `+100 ELO` goal bonus, and **Addictions & Self-Control Limits** module (multi-count daily tracking, TL cost analytics, 7-day Profile matrix). |
| **v3.5** | **FACEIT ELO (Level 1–10)** competitive engine (dynamic tier arcs, compressed Season 0 migration, `100 ELO` floor, idempotent end-of-day penalties, 10-day `W/L` form, 3+ Win streak bonus) + SplitView sidebar architecture. |
| **v4.0** | **ESP-32S USB Serial Bridge** (`115200` baud Win32 P/Invoke, `DTR/RTS` disabled, port-busy detection, `< 1 KB` single-line JSON), **native WinRT COM GSMTC Apple Music tracker** (local-only), and **Supabase PostgreSQL + Phoenix Realtime WebSocket** sync. |
| **v4.1** | Full 5-tab **iPhone Standalone PWA** (`Calendar`, `Limits`, `Timetable`, `Focus`, `Profile`) with `mobile_snapshot`/`mobile_actions` authoritative bidirectional sync, built-in **4-Step Supabase/Vercel/ESP-32S Setup Wizard**, and opaque `sb_publishable_*` key support. |
| **v4.2** | **Google Antigravity Dark/Light Theme** overhaul across Desktop, Setup Wizards, Installer, and iPhone PWA + **6-Layer Deep-Navy Cloudflare WARP Motion Engine** (liquid-stretch press & flight physics, dual sonar ripples, diagonal shimmer sweep, counter-phased aurora, `ExponentialEase` choreography). |
| **v4.3** | Built-in **Scoped Gemini 3.5 Flash-Lite AI Assistant (`AI Asistan`)** with strict JSON action routing, cross-year date rollover, Free-Tier quota protection, non-destructive inline **Undo (`Geri Al`)**, and zero-stale-cache iPhone PWA auto-updates. |

### Engineering Skills & Technical Competencies Demonstrated

This project was intentionally built with **zero third-party NuGet packages** to practice low-level systems engineering, protocol implementation, hardware interfacing, AI agent scoping, and full-stack cloud architecture from first principles:

* **Embedded Systems & Hardware Interfacing:**
  * Native Win32 `kernel32.dll` UART driver (`CreateFileW`, `GetCommState`/`SetCommState` `DCB`, `COMMTIMEOUTS`) at `115200 8N1` with explicit `DTR/RTS` suppression to prevent ESP-32S auto-reset boot loops.
  * Hot-unplug resilient background worker, Win32 `ERROR_ACCESS_DENIED`/`ERROR_SHARING_VIOLATION` busy-port diagnostics (e.g., open Serial Monitor), `< 1 KB` UTF-8 JSON framing (`\n`-delimited), and `1–2 Hz` rate limiting.
* **Applied AI Engineering (Scoped Structured Agents):**
  * Zero-NuGet **Gemini REST API** structured output (`responseSchema`) action router with whitelisted non-destructive tool actions, compact Free-Tier token engineering (~1.2 KB state context + rolling 4-turn memory), cross-year date resolution, rate-limit resilience (`429`), and transactional UI Undo callbacks.
* **Windows OS Internals & Native Interop:**
  * Zero-NuGet **WinRT COM vtable P/Invoke** (`combase.dll`: `RoGetActivationFactory`, `HSTRING`, agile `TypedEventHandler` COM sinks) subscribing directly to Windows `GlobalSystemMediaTransportControlsSessionManager` (GSMTC) for real-time Apple Music telemetry & playback position interpolation.
  * **Windows DPAPI** (`crypt32.dll` `CryptProtectData`/`CryptUnprotectData`) per-user encryption with app-specific entropy, secure memory zeroing (`CryptographicOperations.ZeroMemory`), and silent v1→v2 schema migration.
  * Native `user32.dll` desktop widget pinning, System Tray integration, Registry COM port discovery, and single-instance Mutex locking.
* **Networking, Protocols & Cloud Sync:**
  * Custom **Supabase Realtime** client built over `System.Net.WebSockets.ClientWebSocket` (Phoenix Channels v1.0.0 `phx_join`, `postgres_changes`, 25s heartbeats, exponential backoff, echo-loop suppression) paired with PostgREST JSONB upserts and authoritative action reconciliation.
  * Raw **TLS IMAP4rev1** client (`SslStream`) with `{N}` literal block parsing, desync protection, and CRLF sanitization.
  * **Google OAuth 2.0** loopback auth flow (`HttpListener`), silent refresh-token rotation, and idempotent Calendar/Tasks synchronization.
* **Full-Stack Mobile PWA, Motion Design & DevOps:**
  * Mobile-first 5-tab **iPhone Safari Standalone PWA** (`web_pwa/`) with `manifest.json`, network-first auto-updating Service Worker (`sw.js`), Supabase JS v2 Realtime subscriptions, ISO-timestamp drift-free Pomodoro synchronization, GPU-accelerated CSS/WPF physics choreography, and zero-secret Vercel deployment (`build-config.mjs` + `vercel.json`).
  * PostgreSQL schema design (`docs/supabase_schema.sql`) with JSONB snapshots/queues, `updated_at` triggers, `REPLICA IDENTITY FULL`, Row Level Security (RLS), and Scriptable iOS widget REST endpoints.
* **Software Architecture & Verification:**
  * Clean modular C# / .NET 10 WPF architecture, atomic crash-safe file writes (`Flush(true)` + rolling 7-day backups), and **250+ deterministic unit tests across 21 test suites** covering scoped AI parsing/undo, mobile snapshot/action reconciliation, serial framing, WinRT GSMTC filtering, Supabase REST/Realtime parsing, FACEIT ELO boundaries, IMAP literals, DPAPI migration, and installer safety guards.

### Hardware Companion Repo: [`RotaElo-DeskHub`](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub) (ESP-32S + OpenSCAD CAD)

RotaElo connects directly over USB (`115200 8N1`, Win32 `kernel32.dll` UART) to its dedicated open-source embedded companion repository — [**`RotaElo-DeskHub`**](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub):

* **Dual-Core FreeRTOS Firmware (ESP-32S):** Core 1 renders a 5-page ST7735S TFT UI + procedural screensavers with an `8 KB` UART ring buffer & IRAM `GPIO 0` ISR; Core 0 runs a bare-metal **~100 B RAM TLS MQTT 3.1.1 stream parser** for live **Bambu Lab P2S** 3D printer telemetry.
* **Self-Healing `72×72` RGB565 Album Art over UART:** Streams live Apple Music / Spotify covers extracted via Windows WinRT GSMTC (`shcore.dll`, zero NuGet) with a 72-bit row completion bitmask & dominant-color frame accent.
* **Parametric OpenSCAD Enclosure (`v2.1`):** 3D-printed zero-support `12°` desk stand with a single-piece compliant cantilever `BOOT` lever, `11 dBm` RF brownout elimination, and a Captive Wi-Fi SoftAP web config panel (`192.168.4.1`).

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

#### 3. Enable Scoped AI Assistant (Free Gemini API Key)
1. Get a free API key from [Google AI Studio](https://aistudio.google.com/apikey).
2. Paste it in **Settings → Mail & AI Otomasyon → Gemini API Key** (encrypted locally with Windows DPAPI).
3. Open **`✦ AI Asistan`** in the sidebar and type natural commands like `"11 Ocak'ta CMPE finali var"` or `"45 dk EE 201 Pomodoro başlat"`.

### License

Licensed under the [MIT License](LICENSE) — `Copyright (c) 2026 RotaElo`.

* **GitHub Issues:** [RotaElo Issues](https://github.com/BurakKutayKuzucu/RotaElo/issues)
* **GitHub Profile:** [BurakKutayKuzucu](https://github.com/BurakKutayKuzucu)

---

<a id="türkçe"></a>

## Türkçe

**RotaElo**; sıfır harici NuGet paketiyle geliştirilmiş yerel **Windows .NET 10 WPF** masaüstü uygulamasını, yerleşik **kısıtlı Gemini 3.5 Flash-Lite AI Asistanını**, 5 sekmeli tam özellikli **iPhone Standalone PWA** arayüzünü, **Supabase Realtime** bulut senkronizasyonunu, yerel **Windows GSMTC Apple Music** takibini ve **ESP-32S USB UART** donanım köprüsünü tek bir ekosistemde birleştiren rekabetçi bir planlama ve odak platformudur.

Mühendislik öğrencileri ve disiplinli çalışanlar için tasarlanan RotaElo; günlük akademik görevleri, çok adımlı alışkanlıkları, 2 haftada bir destekli ders programını, Pomodoro seanslarını ve öz kontrol/limit takibini **FACEIT tarzı Level 1–10 ELO** sistemiyle yönetir — kaçırılan zorunlu dersler veya yapılmayan alışkanlıklar gerçek **derank (-ELO)** riski taşır.

### Kısıtlı Gemini AI Asistan & 6 Katmanlı Lacivert WARP Hareket Motoru

* **Yerleşik Kısıtlı AI Asistan (`✦ AI Asistan` — `Services/AiAssistantService.cs`):**
  * Uygulamada zaten DPAPI ile şifreli duran **ücretsiz Gemini API anahtarını** (`gemini-3.5-flash-lite`) kullanır — ekstra NuGet veya ücretli abonelik gerektirmez.
  * **Doğal Dilden Otomatik Eylem:** *"11 Ocak'ta CMPE finali var"* yazdığında yıl geçişini kendi çözer (`2027-01-11`), otomatik **`Sınav`** (`#EF4444`, Anımsatıcı) olarak takvime işler ve anında **Supabase → iPhone PWA + ESP-32S** hattına gönderir.
  * **Güvenli Beyaz Liste & `Geri Al`:** Yalnızca görev/sınav/alışkanlık ekleme, tamamlama, Lacivert WARP Pomodoro başlatma, bağımlılık/limit kaydı ve program sorgulama komutlarına izin verir; **silme işlemi kesinlikle yapmaz**, her işlem balonunda tek tık **`Geri Al`** butonu sunar ve uygulama dışı sohbetleri reddederek ücretsiz API kotasını korur (~1.2 KB kompakt bağlam, 4 tur hafıza, `1.5 sn` debounce, `429` kota koruması).
* **Google Antigravity Teması & 6 Katmanlı Lacivert Cloudflare WARP Motoru (`MainWindow.Motion.cs` & `web_pwa/`):**
  * **Mat Antigravity Koyu/Açık Tasarım:** Göz yormayan `#141518` / `#1A1C20` yüzeyler, keskin `1px` `#2E313A` çizgiler, tek renkli sade sidebar ikonları, mat `#1A73E8` Google Mavisi ana butonlar ve `Ctrl K` komut çubuğu.
  * **6 Katmanlı Lacivert WARP Odak Anahtarı (Masaüstü + iPhone PWA birebir):** (1) basılı tutunca sıvı ön-gerilim esnemesi, (2) havada sıvı uzama (`46 → 66 → 43 → 46px`) + `BackEase` elastik kilitleme, (3) aktif olunca `0ms` ve `165ms` gecikmeli 2 eş merkezli sonar şok halkası, (4) derin lacivert gradyan (`#0A193B → #14357D → #2563EB`) üstünde `24°` çapraz sıvı-cam ışık taraması, (5) `180°` dönen iç çekirdek halkası ve (6) ters fazlı çift lacivert aurora (`3.1s` / `4.3s`, duraklatınca `0%` CPU).
  * Tüm sekme ve modal geçişleri Apple/Cloudflare eğrisi `ExponentialEase (Exponent=5)` ile akar.

### Detaylı Bakış: iPhone PWA & Supabase Bulut Mimarisi

RotaElo'nun mobil tarafı (`web_pwa/`) kırpılmış bir yardımcı sayfa değildir; masaüstündeki tüm modülleri sıfır özellik kaybıyla iPhone'a taşır ve **tek gerçek kaynak (Single Source of Truth)** ELO bütünlüğünü korur:

* **5 Yerel iOS Alt Sekmesi (Sıfır Özellik Kaybı):**
  1. **Takvim:** Renkli görev noktalı aylık takvim, seçili günün görev/anımsatıcı/bonus ekleme-silme işlemleri, çok adımlı (`2/3`) sayaçlar, günlük alışkanlıklar ve açılır **Off Günü / Bonus** kartları.
  2. **Limitler (Bağımlılıklar):** Gün gezginli takip — Sigara (`+1`, `+10`, `+20`, `-1`, `Temiz` + otomatik TL gider hesabı), Alkol, **Öz Kontrol çoklu adet** (`Temiz`, `+1`, `-1`, aktif seri & rekor) ve Ekran Süresi (`+15dk`, `+30dk`, `+1s`, `-15dk`, dinamik limit çubuğu).
  3. **Dersler:** Hafta geçişi (`Önceki / Bu Hafta / Sonraki`), Pzt–Cum seçici, tam opak yüksek kontrastlı ders kartları, **2 haftada bir lab desteği** (`2H · Aktif`) ve tek dokunuşla yoklama (`✓ Katıldım +ELO` / `✕ Katılmadım -ELO` / `Geri Al`).
  4. **Odak (Pomodoro):** UTC ISO zaman damgası (`pomodoro_end_at`) sayesinde PC, iPhone ve ESP-32S arasında saniyesi saniyesine kaymasız geri sayım, 6 katmanlı Lacivert WARP kapsül anahtarı, hazır süreler (`45/15`, `25/5`, `50/10`), ders etiket chipleri ve haftalık `+100 Bonus ELO` çubuğu.
  5. **Profil:** Canlı FACEIT Level 1–10 halkası, Peak ELO & Win Streak, son 10 gün `W/L` formu, 7 günlük Pomodoro çubuk grafiği, haftalık limit & TL harcama özeti ve son ELO hareketleri. *(ESP-32S bekleme GIF seçimi `⚙` Ayarlar penceresine alınmıştır.)*
* **Tek Satır Snapshot + Çift ELO Korumalı İşlem Kuyruğu (`docs/supabase_schema.sql`):**
  * `public.app_state` (`id = 1` tekil satır): Canlı Pomodoro/FACEIT/GIF durumuyla birlikte `mobile_snapshot` (`jsonb`: 130 günlük takvim penceresi, alışkanlıklar, ders programı, limitler, grafikler) ve `mobile_actions` (`jsonb`: UUID etiketli mobil aksiyon kuyruğu) alanlarını taşır.
  * iPhone'dan yapılan her hamle telefonda anında görünür; eş zamanlı olarak PC'deki otoriter C# motoru (`Services/MobileSyncSnapshot.cs`) üzerinden **UUID tekrar korumasıyla** işlenir — çift ELO ödülü veya çift ceza kesinlikle oluşmaz.
  * `public.tasks`: Yalnızca **bugüne özel görev/teslimleri** senkronlar (günlük alışkanlık ve rutin dersleri hariç tutar); böylece ESP-32S ekranı ve iPhone **Scriptable** ana ekran widget'ı her zaman temiz kalır.
* **Güvenlik & Önbelleksiz Otomatik Güncellenen Vercel Dağıtımı:**
  * Masaüstü bilgileri **Windows DPAPI** (`secrets.dpapi`) ile şifrelenir; 4 adımlı Kurulum Sihirbazı yanlışlıkla `sb_secret_*` girilmesini otomatik engeller.
  * **Vercel** (`web_pwa/vercel.json` + `web_pwa/build-config.mjs`) anahtarları build anında Vercel Environment Variables'dan okuyup `config.js` üretir; `Cache-Control: no-cache`, sürüm etiketli varlıklar ve `controllerchange` otomatik yenileme sayesinde iPhone PWA her yeni sürümü kendisi çeker.

### İlk Sürümden Bu Yana Eklenenler (`v1.0` → `v4.3`)

| Sürüm | Öne Çıkan Mühendislik Eklemeleri |
| :--- | :--- |
| **v1.0** | Yerel .NET 10 WPF takvim ve alışkanlık widget'ı, sıfır NuGet TLS Gmail IMAP istemcisi, Gemini AI yapılandırılmış JSON mail analizi, Windows DPAPI şifreleme, atomik JSON depolama ve özel kurulum sihirbazı (`RotaEloSetup`). |
| **v2.0** | **Çok adımlı günlük hedefler** (`TargetCount > 1`, adım başı ELO + geri alma), **off günü bonus alışkanlık tamamlama**, **Google Calendar & Google Tasks çift yönlü senkronizasyon** (`HttpListener` OAuth 2.0 + 4 adımlı kurulum sihirbazı) ve **akademik öncelikli mail sıralama** (`Sınav → Quiz → Ödev → Lab/Proje → Etkinlik`, en yeni üstte). |
| **v3.0** | Sürüklenebilir `GridSplitter` düzeni, tam opak kartlı **Haftalık Ders Programı** (2 haftada bir lab desteği & yoklama ELO'su), MP3 sesli **Pomodoro Zamanlayıcı** (haftalık grafik + `+100 ELO` hedef bonusu) ve **Bağımlılıklar & Öz Kontrol Limitleri** modülü (çoklu adet sayacı, TL gider hesabı, 7 günlük Profil matrisi). |
| **v3.5** | **FACEIT ELO (Level 1–10)** rekabetçi derecelendirme motoru (Sezon 0 göçü, `100 ELO` tabanı, idempotent gün sonu cezası, 10 günlük `W/L` formu, 3+ galibiyet seri bonusu) ve SplitView kenar çubuğu mimarisi. |
| **v4.0** | **ESP-32S USB Seri Port Köprüsü** (`115200` baud Win32 P/Invoke, `DTR/RTS` kapalı, meşgul port tespiti, `< 1 KB` tek satır JSON), native **WinRT COM GSMTC Apple Music takibi** (yalnızca yerel) ve **Supabase PostgreSQL + Phoenix Realtime WebSocket** senkronizasyonu. |
| **v4.1** | 5 sekmeli tam özellikli **iPhone Standalone PWA** (`Takvim`, `Limitler`, `Dersler`, `Odak`, `Profil`), `mobile_snapshot`/`mobile_actions` otoriter çift yönlü senkron motoru, 4 adımlı **Supabase / Vercel / ESP-32S Kurulum Sihirbazı** ve `sb_publishable_*` anahtar desteği. |
| **v4.2** | Masaüstü, Sihirbazlar, Kurulum Aracı ve iPhone PWA genelinde **Google Antigravity Koyu/Açık Tema** yenilemesi + **6 Katmanlı Lacivert Cloudflare WARP Hareket Motoru** (sıvı basma/uçuş fiziği, çift sonar halkası, çapraz ışık taraması, ters fazlı aurora, `ExponentialEase` geçişleri). |
| **v4.3** | Yerleşik **Kısıtlı Gemini 3.5 Flash-Lite AI Asistanı (`AI Asistan`)** — yapılandırılmış JSON komut yönlendirici, otomatik yıl geçişi, ücretsiz API kota koruması, silmesiz tek tık **`Geri Al`** ve otomatik güncellenen iPhone PWA önbellek yönetimi. |

### Bu Projede Kullanılan Teknik Yetkinlikler (Mühendislik & Staj Portföy Özeti)

Harici kütüphanelere yaslanmak yerine temel sistem, protokol, yapay zekâ ve donanım katmanlarını derinlemesine uygulamak amacıyla proje **sıfır harici NuGet bağımlılığı** ile geliştirilmiştir:

* **Gömülü Sistemler & Donanım Haberleşmesi:**
  * Win32 `kernel32.dll` P/Invoke ile sıfırdan UART sürücüsü (`CreateFileW`, `DCB`, `COMMTIMEOUTS`), `115200 8N1` akış, ESP-32S boot-loop engelleyen `DTR/RTS` kontrolü, kablo kopmasında otomatik yeniden bağlanma, meşgul COM port hata tespiti, `< 1 KB` `\n`-sonlu JSON paketleme ve `1–2 Hz` hız sınırlama.
* **Uygulamalı Yapay Zekâ & Kısıtlı Ajan Mühendisliği:**
  * Sıfır NuGet ile **Gemini REST API** katı JSON şema (`responseSchema`) eylem yönlendiricisi, beyaz listeli silmesiz komut yürütme, ücretsiz API kotası için kompakt bağlam mühendisliği (~1.2 KB + 4 tur hafıza), otomatik tarih/yıl çözümü, `429` kota dayanıklılığı ve işlem bazlı geri alma (`Undo`) mimarisi.
* **Windows İşletim Sistemi & Düşük Seviye Interop:**
  * Sıfır NuGet ile native **WinRT COM vtable P/Invoke** (`combase.dll`, `RoGetActivationFactory`, agile `TypedEventHandler` COM sink) kullanarak Windows **GSMTC** üzerinden anlık Apple Music parça/süre takibi.
  * **Windows DPAPI** (`crypt32.dll`) ile kullanıcıya özel şifreleme, hassas bellek temizliği (`ZeroMemory`) ve sessiz v1→v2 şema göçü.
  * Win32 `user32.dll` masaüstü sabitleme, Sistem Tepsisi (Tray), Registry COM port tarama ve tekil örnek (Mutex) kilidi.
* **Ağ Protokolleri, Güvenlik & Bulut Senkronizasyonu:**
  * `ClientWebSocket` üzerinde sıfırdan **Supabase Realtime** (Phoenix Channels v1.0.0 `phx_join`, `postgres_changes`, 25 sn heartbeat, üstel geri çekilme, yankı engelleme) + PostgREST JSONB snapshot/kuyruk uzlaştırması.
  * `SslStream` ile ham **TLS IMAP4rev1** protokol istemcisi (`{N}` literal ayrıştırma ve desync koruması).
  * **Google OAuth 2.0** loopback yetkilendirme (`HttpListener`), token yenileme ve idempotent Calendar/Tasks senkronu.
* **Full-Stack Mobil PWA, Animasyon Fiziği & Dağıtım:**
  * iPhone Safari tam ekran uyumlu 5 sekmeli **PWA** (`web_pwa/`: `manifest.json`, `no-cache` + otomatik güncellenen Service Worker, Supabase JS v2 Realtime, ISO timestamp tabanlı kaymasız Pomodoro, GPU hızlandırmalı 6 katmanlı WARP animasyonları) ve anahtarsız **Vercel** dağıtım hattı.
  * **PostgreSQL** tablo tasarımı (`docs/supabase_schema.sql`), JSONB snapshot/kuyruk yapısı, `updated_at` trigger'ları, Row Level Security (RLS) ve iPhone Scriptable widget REST sorguları.
* **Yazılım Mimarisi & Test Otomasyonu:**
  * Modüler C# / .NET 10 WPF mimarisi, atomik dosya yazımı (`Flush(true)` + 7 günlük yedekleme) ve kısıtlı AI asistanı, mobil snapshot/aksiyon uzlaştırması, seri port, GSMTC, Supabase, FACEIT ELO, IMAP, DPAPI ve kurulum güvenliğini kapsayan **21 test paketinde 250+ deterministik birim testi**.

### Donanım Eşlikçi Reposu: [`RotaElo-DeskHub`](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub) (ESP-32S + OpenSCAD CAD)

RotaElo, USB (`115200 8N1`, Win32 `kernel32.dll` UART) üzerinden kendi açık kaynaklı gömülü donanım reposu olan [**`RotaElo-DeskHub`**](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub) ile doğrudan haberleşir:

* **Çift Çekirdekli FreeRTOS Yazılımı (ESP-32S):** Core 1, 5 sayfalık ST7735S TFT arayüzü + prosedürel ekran koruyucu, `8 KB` UART tamponu ve IRAM `GPIO 0` kesmesini sürerken; Core 0, canlı **Bambu Lab P2S** 3D yazıcı telemetrisi için **~100 byte RAM'de çalışan sıfırdan TLS MQTT 3.1.1 stream parser** koşturur.
* **UART Üzerinden Kendini Onaran `72×72` RGB565 Albüm Kapağı:** Windows WinRT GSMTC (`shcore.dll`, sıfır NuGet) üzerinden alınan canlı Apple Music / Spotify kapaklarını 72-bit satır bitmask'i ve baskın renk çerçevesiyle cihaza aktarır.
* **Parametrik OpenSCAD Kasa (`v2.1`):** Bambu Lab P2S'te desteksiz basılan `12°` açılı masaüstü standı, tek parça esnek `BOOT` kolu, `11 dBm` RF brownout koruması ve Wi-Fi SoftAP web ayar paneli (`192.168.4.1`).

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

#### 3. Kısıtlı AI Asistanı Aktifleştirme (Ücretsiz Gemini API)
1. [Google AI Studio](https://aistudio.google.com/apikey) üzerinden ücretsiz bir API anahtarı al.
2. **Ayarlar → Mail & AI Otomasyon → Gemini API Key** alanına kaydet (Windows DPAPI ile yerelde şifrelenir).
3. Sol menüden **`✦ AI Asistan`** sekmesini açıp *"11 Ocak'ta CMPE finali var"* veya *"45 dk EE 201 Pomodoro başlat"* yazarak doğrudan kullan.

### Lisans

[MIT Lisansı](LICENSE) altında açık kaynak olarak sunulmuştur — `Copyright (c) 2026 RotaElo`.

* **GitHub Issues:** [RotaElo Issues](https://github.com/BurakKutayKuzucu/RotaElo/issues)
* **GitHub Profili:** [BurakKutayKuzucu](https://github.com/BurakKutayKuzucu)
