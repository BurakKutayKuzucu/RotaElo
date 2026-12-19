# RotaElo

**Competitive Planning, FACEIT ELO Progression, iPhone PWA & ESP-32S Hardware Hub**

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20%2B%20iOS%20PWA%20%2B%20ESP--32S-0A84FF?style=flat-square)
![Runtime](https://img.shields.io/badge/.NET-10%20WPF%20(Zero%20NuGet)-512BD4?style=flat-square)
![Realtime](https://img.shields.io/badge/Sync-Supabase%20Realtime%20%2B%20Google%20APIs-3ECF8E?style=flat-square)
![Tests](https://img.shields.io/badge/Unit%20Tests-230%2B%20Passing-22C55E?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-71717A?style=flat-square)

**[English](#english) · [Türkçe](#türkçe)**

---

## Screenshots / Uygulama İçi Görüntüler

| Main Dashboard (Apple HIG SplitView & FACEIT ELO) | FACEIT Level 1–10 Profile, W/L Form & ELO Ledger |
| :---: | :---: |
| ![RotaElo Dashboard](docs/screenshots/dashboard.png) | ![RotaElo FACEIT Profile](docs/screenshots/profile_elo.png) |

| Weekly Timetable (Solid Cards, Bi-Weekly Lab & Attendance ELO) | Focus Pomodoro Timer (MP3 Audio & Course Chips) |
| :---: | :---: |
| ![RotaElo Timetable](docs/screenshots/timetable.png) | ![RotaElo Pomodoro](docs/screenshots/pomodoro.png) |

---

## System Architecture / Sistem Mimarisi

```mermaid
flowchart LR
    PWA["iPhone Safari PWA<br/>(web_pwa/ · Vercel · Service Worker)"]
    SB["Supabase Cloud<br/>(PostgreSQL · RLS · Phoenix Realtime WS)"]
    PC["RotaElo Desktop<br/>(.NET 10 WPF · Zero NuGet)"]
    AM["Windows Apple Music<br/>(Native WinRT COM · GSMTC)"]
    ESP["ESP-32S Digital ID Card<br/>(Win32 UART 115200 8N1 · < 1 KB JSON)"]
    AI["Gmail TLS IMAP + Gemini AI<br/>& Google Calendar / Tasks"]

    PWA <-->|"REST + Realtime WS"| SB
    SB <-->|"ClientWebSocket + PostgREST"| PC
    AM -->|"Local-Only Media Events"| PC
    AI <-->|"TLS IMAP / OAuth 2.0 / REST"| PC
    PC -->|"1-2 Hz '\n' JSON (DTR/RTS Off)"| ESP
```

---

<a id="english"></a>

## English

**RotaElo** is a lightweight, **zero-NuGet-dependency** native Windows **.NET 10 WPF** desktop application paired with an **iPhone Standalone PWA**, **Supabase Realtime** backend, native **Windows GSMTC Apple Music** media tracker, and a live **ESP-32S USB UART** hardware bridge.

Designed for engineering students and competitive self-trackers, RotaElo combines daily academic planning, multi-step habits, bi-weekly university timetables, Pomodoro focus sessions, and self-control tracking under a **FACEIT-style Level 1–10 ELO rating engine** — with real derank risk for missed mandatory habits or skipped classes.

### Evolution Since Initial Release (`v1.0` → `v4.0`)

| Version | Major Engineering Additions |
| :--- | :--- |
| **v1.0** | Local-first .NET 10 WPF calendar & habit widget, raw zero-NuGet TLS Gmail IMAP client, Gemini AI structured JSON mail parser, Windows DPAPI credential encryption, atomic JSON persistence, and custom Windows Installer (`RotaEloSetup`). |
| **v2.0** | **Multi-step daily targets** (`TargetCount > 1` with incremental ELO & undo), **off-day bonus habit completions** without breaking recurrence streaks, **Google Calendar & Google Tasks two-way sync** (loopback OAuth 2.0 via `HttpListener` + 4-step wizard), and **academic priority mail sorting** (`Exam → Quiz → Homework → Lab/Project → Event`, newest first). |
| **v3.0** | Draggable `GridSplitter` layout, high-contrast solid-card **Weekly Timetable** with bi-weekly course anchoring & attendance tracking, customizable **MP3 Pomodoro Timer** (`45/15`, `25/5`, `50/10`) with weekly focus analytics & `+100 ELO` goal bonus, and **Addictions & Self-Control Limits** module (multi-count daily tracking, TL cost analytics, 7-day Profile matrix). |
| **v3.5** | **FACEIT ELO (Level 1–10)** competitive engine (dynamic tier arcs, compressed Season 0 migration, `100 ELO` floor, idempotent end-of-day penalties, 10-day `W/L` form, 3+ Win streak bonus) + full **Apple HIG SplitView** UI overhaul. |
| **v4.0** | **ESP-32S USB Serial Bridge** (`115200` baud Win32 P/Invoke, `DTR/RTS` disabled, port-busy detection, `< 1 KB` single-line JSON), **native WinRT COM GSMTC Apple Music tracker** (local-only), **Supabase PostgreSQL + Phoenix Realtime WebSocket** bidirectional sync, and **iPhone Safari PWA** (`web_pwa/`, Vercel-ready). |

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
  * Custom **Supabase Realtime** client built over `System.Net.WebSockets.ClientWebSocket` (Phoenix Channels v1.0.0 `phx_join`, `postgres_changes`, 25s heartbeats, exponential backoff, echo-loop suppression) paired with PostgREST upserts.
  * Raw **TLS IMAP4rev1** client (`SslStream`) with `{N}` literal block parsing, desync protection, and CRLF sanitization.
  * **Google OAuth 2.0** loopback auth flow (`HttpListener`), silent refresh-token rotation, idempotent Calendar/Tasks synchronization, and **Gemini REST API** structured JSON schema extraction.
* **Full-Stack Mobile PWA & DevOps:**
  * Mobile-first **iPhone Safari Standalone PWA** (`web_pwa/`) with `manifest.json`, offline-shell Service Worker (`sw.js`), Supabase JS v2 Realtime subscriptions, ISO-timestamp drift-free Pomodoro synchronization, and zero-secret Vercel deployment (`build-config.mjs` + `vercel.json`).
  * PostgreSQL schema design (`docs/supabase_schema.sql`) with `updated_at` triggers, `REPLICA IDENTITY FULL`, Row Level Security (RLS), and Scriptable iOS widget REST endpoints.
* **Software Architecture & Verification:**
  * Clean modular C# / .NET 10 WPF architecture, atomic crash-safe file writes (`Flush(true)` + rolling 7-day backups), and **230+ deterministic unit tests** covering serial framing, WinRT GSMTC filtering, Supabase REST/Realtime parsing, FACEIT ELO boundaries, IMAP literals, DPAPI migration, and installer safety guards.

### Quick Start

#### 1. Build Desktop App & Installer (Windows 10/11 + .NET 10 SDK)
```powershell
git clone https://github.com/BurakKutayKuzucu/RotaElo.git
cd RotaElo
dotnet build RotaElo.csproj -c Release
dotnet build Installer/RotaEloSetup.csproj -c Release
```

#### 2. Optional Supabase + iPhone PWA Setup (Guided 4-Step Wizard)
1. Open **Settings → General → Supabase & iPhone PWA → Setup Wizard (`Kurulum Sihirbazı`)**.
2. Follow the built-in 4-step wizard: one-click copy [`docs/supabase_schema.sql`](docs/supabase_schema.sql) → paste `SUPABASE_URL` & `sb_publishable_*` / `anon` key (encrypted via Windows DPAPI, with automatic `sb_secret_*` leak protection) → live REST/Realtime verification → one-click `.env` copy for **Vercel** (`Root Directory = web_pwa`).
3. Open your Vercel URL on iPhone Safari → **Share → Add to Home Screen** for fullscreen native-like bidirectional sync.

### License

Licensed under the [MIT License](LICENSE) — `Copyright (c) 2026 RotaElo`.

* **GitHub Issues:** [RotaElo Issues](https://github.com/BurakKutayKuzucu/RotaElo/issues)
* **GitHub Profile:** [BurakKutayKuzucu](https://github.com/BurakKutayKuzucu)

---

<a id="türkçe"></a>

## Türkçe

**RotaElo**; sıfır harici NuGet paketiyle geliştirilmiş yerel **Windows .NET 10 WPF** masaüstü uygulamasını, **iPhone Standalone PWA** arayüzünü, **Supabase Realtime** bulut senkronizasyonunu, yerel **Windows GSMTC Apple Music** takibini ve **ESP-32S USB UART** donanım köprüsünü tek bir ekosistemde birleştiren rekabetçi bir planlama ve odak platformudur.

Mühendislik öğrencileri ve disiplinli çalışanlar için tasarlanan RotaElo; günlük akademik görevleri, çok adımlı alışkanlıkları, 2 haftada bir destekli ders programını, Pomodoro seanslarını ve öz kontrol/limit takibini **FACEIT tarzı Level 1–10 ELO** sistemiyle yönetir — kaçırılan zorunlu dersler veya yapılmayan alışkanlıklar gerçek **derank (-ELO)** riski taşır.

### İlk Sürümden Bu Yana Eklenenler (`v1.0` → `v4.0`)

| Sürüm | Öne Çıkan Mühendislik Eklemeleri |
| :--- | :--- |
| **v1.0** | Yerel .NET 10 WPF takvim ve alışkanlık widget'ı, sıfır NuGet TLS Gmail IMAP istemcisi, Gemini AI yapılandırılmış JSON mail analizi, Windows DPAPI şifreleme, atomik JSON depolama ve özel kurulum sihirbazı (`RotaEloSetup`). |
| **v2.0** | **Çok adımlı günlük hedefler** (`TargetCount > 1`, adım başı ELO + geri alma), **off günü bonus alışkanlık tamamlama**, **Google Calendar & Google Tasks çift yönlü senkronizasyon** (`HttpListener` OAuth 2.0 + 4 adımlı kurulum sihirbazı) ve **akademik öncelikli mail sıralama** (`Sınav → Quiz → Ödev → Lab/Proje → Etkinlik`, en yeni üstte). |
| **v3.0** | Sürüklenebilir `GridSplitter` düzeni, tam opak kartlı **Haftalık Ders Programı** (2 haftada bir lab desteği & yoklama ELO'su), MP3 sesli **Pomodoro Zamanlayıcı** (haftalık grafik + `+100 ELO` hedef bonusu) ve **Bağımlılıklar & Öz Kontrol Limitleri** modülü (çoklu adet sayacı, TL gider hesabı, 7 günlük Profil matrisi). |
| **v3.5** | **FACEIT ELO (Level 1–10)** rekabetçi derecelendirme motoru (Sezon 0 göçü, `100 ELO` tabanı, idempotent gün sonu cezası, 10 günlük `W/L` formu, 3+ galibiyet seri bonusu) ve **Apple HIG SplitView** arayüz yenilemesi. |
| **v4.0** | **ESP-32S USB Seri Port Köprüsü** (`115200` baud Win32 P/Invoke, `DTR/RTS` kapalı, meşgul port tespiti, `< 1 KB` tek satır JSON), native **WinRT COM GSMTC Apple Music takibi** (yalnızca yerel), **Supabase PostgreSQL + Phoenix Realtime WebSocket** çift yönlü senkronizasyon ve **iPhone Safari PWA** (`web_pwa/`). |

### Bu Projede Kullanılan Teknik Yetkinlikler (Mühendislik & Staj Portföy Özeti)

Harici kütüphanelere yaslanmak yerine temel sistem, protokol ve donanım katmanlarını derinlemesine uygulamak amacıyla proje **sıfır harici NuGet bağımlılığı** ile geliştirilmiştir:

* **Gömülü Sistemler & Donanım Haberleşmesi:**
  * Win32 `kernel32.dll` P/Invoke ile sıfırdan UART sürücüsü (`CreateFileW`, `DCB`, `COMMTIMEOUTS`), `115200 8N1` akış, ESP-32S boot-loop engelleyen `DTR/RTS` kontrolü, kablo kopmasında otomatik yeniden bağlanma, meşgul COM port hata tespiti, `< 1 KB` `\n`-sonlu JSON paketleme ve `1–2 Hz` hız sınırlama.
* **Windows İşletim Sistemi & Düşük Seviye Interop:**
  * Sıfır NuGet ile native **WinRT COM vtable P/Invoke** (`combase.dll`, `RoGetActivationFactory`, agile `TypedEventHandler` COM sink) kullanarak Windows **GSMTC** üzerinden anlık Apple Music parça/süre takibi.
  * **Windows DPAPI** (`crypt32.dll`) ile kullanıcıya özel şifreleme, hassas bellek temizliği (`ZeroMemory`) ve sessiz v1→v2 şema göçü.
  * Win32 `user32.dll` masaüstü sabitleme, Sistem Tepsisi (Tray), Registry COM port tarama ve tekil örnek (Mutex) kilidi.
* **Ağ Protokolleri, Güvenlik & Bulut Senkronizasyonu:**
  * `ClientWebSocket` üzerinde sıfırdan **Supabase Realtime** (Phoenix Channels v1.0.0 `phx_join`, `postgres_changes`, 25 sn heartbeat, üstel geri çekilme, yankı engelleme) + PostgREST upsert entegrasyonu.
  * `SslStream` ile ham **TLS IMAP4rev1** protokol istemcisi (`{N}` literal ayrıştırma ve desync koruması).
  * **Google OAuth 2.0** loopback yetkilendirme (`HttpListener`), token yenileme, idempotent Calendar/Tasks senkronu ve **Gemini REST API** JSON şema çıkarımı.
* **Full-Stack Mobil PWA & Dağıtım:**
  * iPhone Safari tam ekran uyumlu **PWA** (`web_pwa/`: `manifest.json`, offline-shell Service Worker, Supabase JS v2 Realtime, ISO timestamp tabanlı kaymasız Pomodoro) ve anahtarsız **Vercel** dağıtım hattı.
  * **PostgreSQL** tablo tasarımı (`docs/supabase_schema.sql`), `updated_at` trigger'ları, Row Level Security (RLS) ve iPhone Scriptable widget REST sorguları.
* **Yazılım Mimarisi & Test Otomasyonu:**
  * Modüler C# / .NET 10 WPF mimarisi, atomik dosya yazımı (`Flush(true)` + 7 günlük yedekleme) ve seri port, GSMTC, Supabase, FACEIT ELO, IMAP, DPAPI ve kurulum güvenliğini kapsayan **230+ deterministik birim testi**.

### Hızlı Kurulum

#### 1. Kaynak Koddan Derleme (Windows 10/11 + .NET 10 SDK)
```powershell
git clone https://github.com/BurakKutayKuzucu/RotaElo.git
cd RotaElo
dotnet build RotaElo.csproj -c Release
dotnet build Installer/RotaEloSetup.csproj -c Release
```

#### 2. Opsiyonel Supabase + iPhone PWA Kurulumu (4 Adımlı Rehberli Sihirbaz)
1. Masaüstü uygulamada **Ayarlar → Genel → Supabase & iPhone PWA → `Kurulum Sihirbazı`** butonunu aç.
2. 4 adımlı sihirbazı takip et: tek tıkla [`docs/supabase_schema.sql`](docs/supabase_schema.sql) kopyala → `SUPABASE_URL` ve `sb_publishable_*` / `anon` anahtarını gir (Windows DPAPI ile şifrelenir; yanlışlıkla `sb_secret_*` girilirse otomatik engeller) → canlı REST/Realtime testi yap → Vercel için `.env` kopyalayıp `web_pwa` dizinini deploy et.
3. Çıkan linki iPhone Safari'de aç → **Paylaş → Ana Ekrana Ekle** ile PC ↔ iPhone ↔ ESP-32S hattını anlık kullan.

### Lisans

[MIT Lisansı](LICENSE) altında açık kaynak olarak sunulmuştur — `Copyright (c) 2026 RotaElo`.

* **GitHub Issues:** [RotaElo Issues](https://github.com/BurakKutayKuzucu/RotaElo/issues)
* **GitHub Profili:** [BurakKutayKuzucu](https://github.com/BurakKutayKuzucu)
