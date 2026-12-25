# RotaElo

Windows için harici NuGet bağımlılığı olmadan (.NET 10 WPF) yazılmış masaüstü planlama ve takip uygulaması + iPhone Standalone PWA + Supabase Realtime senkronizasyonu + [RotaElo-DeskHub](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub) (ESP-32S) donanım köprüsü.

Günlük görevleri, çok adımlı alışkanlıkları, 2 haftada bir destekli ders programını, Pomodoro seanslarını ve bağımlılık/öz kontrol limitlerini FACEIT tarzı Level 1–10 ELO sistemiyle takip eder.

**[Türkçe](#türkçe) · [English](#english) · [ESP-32S Donanım (`RotaElo-DeskHub`)](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub)**

![System Architecture](docs/architecture_sketch.png)

---

### Masaüstü ve iPhone PWA Ekranları

| Masaüstü Dashboard (Koyu Tema & ELO) | FACEIT Level 1–10 Profil & ELO Defteri |
| :---: | :---: |
| ![RotaElo Dashboard](docs/screenshots/dashboard.png) | ![RotaElo FACEIT Profile](docs/screenshots/profile_elo.png) |

| Haftalık Ders Programı & Yoklama | Pomodoro Odak & Ders Etiketleri |
| :---: | :---: |
| ![RotaElo Timetable](docs/screenshots/timetable.png) | ![RotaElo Pomodoro](docs/screenshots/pomodoro.png) |

| Takvim & Alışkanlıklar | Limitler | Ders Programı | Odak (WARP) | Profil |
| :---: | :---: | :---: | :---: | :---: |
| <img src="docs/screenshots/pwa_calendar.png" width="175" alt="iPhone PWA Calendar" /> | <img src="docs/screenshots/pwa_limits.png" width="175" alt="iPhone PWA Limits" /> | <img src="docs/screenshots/pwa_timetable.png" width="175" alt="iPhone PWA Timetable" /> | <img src="docs/screenshots/pwa_focus.png" width="175" alt="iPhone PWA Focus" /> | <img src="docs/screenshots/pwa_profile.png" width="175" alt="iPhone PWA Profile" /> |

---

<a id="türkçe"></a>

## Türkçe

### Ana Modüller

- **Takvim, Görevler & Çok Adımlı Alışkanlıklar:** Aylık görünüm, görev/anımsatıcı/bonus ayrımı, gün içinde birden fazla adımlı hedefler (`2/3`), off günü bonus tamamlama ve Google Calendar / Google Tasks çift yönlü senkronu (OAuth 2.0 loopback).
- **Haftalık Ders Programı & Yoklama:** 2 haftada bir laboratuvar desteği, katıldım (`+ELO`) / katılmadım (`-ELO`) takibi.
- **Pomodoro & Limitler (Öz Kontrol):** MP3 sesli odak sayacı, haftalık odak grafiği; sigara, alkol, ekran süresi ve öz kontrol serisi + TL gider hesabı.
- **FACEIT ELO Motoru (Level 1–10):** `100 ELO` tabanı, gün sonu idempotent ceza/ödül hesabı, 10 günlük `W/L` formu ve seri bonusu.
- **Yerleşik AI Asistan (`Services/AiAssistantService.cs`):** Sıradan komutları sıfır token ile çözen yerel Türkçe Fast-Path motoru + isteğe bağlı Gemini / OpenAI / Groq / DeepSeek sağlayıcıları. Silme komutu çalıştırmaz, her işlem kartında tek tık **`Geri Al`** sunar.
- **iPhone Standalone PWA (`web_pwa/` · Vercel):** 5 sekmeli mobil arayüz, çevrimdışı destekli Service Worker (`sw.js`) ve Supabase Realtime ile çift yönlü senkron.
- **ESP-32S USB Köprüsü & Apple Music:** Win32 `kernel32.dll` üzerinden `115200 8N1` seri köprü + native WinRT COM GSMTC ile yerel Apple Music / Spotify `72×72` albüm kapağı akışı ([`RotaElo-DeskHub`](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub)).

---

### Karşılaştığımız Mühendislik Sorunları ve Çözümleri

Geliştirme ve günlük kullanım sırasında karşımıza çıkan gerçek teknik problemler ve çözümleri:

1. **iPhone PWA'nın ev dışında / arka plandan uyanınca Supabase'ten kopuk kalması**
   - **Sorun:** Telefon arka planda uyuduğunda veya Wi-Fi ↔ 5G+ geçişi yaptığında Supabase Realtime WebSocket düşüyor, `↻` (yenile) tuşuna basılsa bile kırmızı "bağlantı yok" durumunda takılı kalıyordu; zayıf mobil veride `config.js` yüklenemezse ayar ekranına düşüyordu.
   - **Çözüm (`v4.4`):** Vercel'in `config.js` çıktısı ilk başarılı yüklemede `localStorage`'a kalıcı kaydedildi ve `sw.js` hem `config.js`'i hem harici `esm.sh` Supabase SDK'sını önbelleğe alacak şekilde güncellendi. `visibilitychange`, `pageshow`, `online` ve `↻` olaylarına eski kanal korumalı otomatik WebSocket reconnect + 3 denemeli backoff retry + Realtime düşerse 20 sn'de bir sessiz REST toparlama eklendi.

2. **AI Asistan'da düşük sıcaklık başlık döngüsü, yıl geçişi hatası ve API kota/503 kesintileri**
   - **Sorun:** Aralık ayında *"11 Ocak'ta CMPE finali var"* gibi komutlarda LLM bazen yanlış yılı seçiyor, düşük `temperature` değerinde başlık tekrarına düşüyor veya ücretsiz API `429`/`503` verdiğinde basit bir görev ekleme bile aksıyordu.
   - **Çözüm:** Günlük Türkçe komutları API çağırmadan milisaniyeler içinde çözen **sıfır-token yerel Fast-Path motoru** + deterministik yıl geçişi kuralı yazıldı. LLM çağrılarına başlık döngüsü koruması, `503`/JSON fallback ve Gemini'ye ek olarak OpenAI / Groq / DeepSeek / Custom sağlayıcı desteği eklendi.

3. **Supabase'in yeni `sb_publishable_*` anahtarlarının Bearer JWT olarak reddedilmesi**
   - **Sorun:** Yeni tip opak `sb_publishable_*` anahtarları JWT olmadığı için `Authorization: Bearer ...` başlığıyla gönderildiğinde PostgREST ve Realtime istekleri yetki hatası veriyordu.
   - **Çözüm:** `SupabaseSyncService` opak anahtarları tanıyıp yalnızca `apikey` ile bağlanacak şekilde düzeltildi; 4 adımlı Kurulum Sihirbazı'na yanlışlıkla `sb_secret_*` yapıştırılmasını engelleyen güvenlik kontrolü kondu.

4. **Apple Music albüm kapağının beyaz nota ikonunda takılı kalması ve seri hatta eksik şeritler**
   - **Sorun:** Şarkı değiştiğinde Windows GSMTC ilk ~0.5–1 saniye boyunca gerçek CDN kapağı inene kadar Apple Music'in standart tek renkli nota ikonunu döndürüyordu; bu görsel önbelleğe alınınca gerçek kapak hiç yansımıyordu. Tek geçişli UART akışında bazı şeritler de düşebiliyordu.
   - **Çözüm:** `AppleMusicMediaService` içine yer tutucu görsel tespiti, `MediaPropertiesChanged` önbellek sıfırlama ve 10 sn'lik byte-fark kontrolü eklendi. `DigitalIdBridgeService` tarafına non-blocking Win32 `ClearCommError` okuyucusu konarak ESP32'den gelen `art_done` / `art_miss` ve `boot` geri bildirimleriyle eksik şeritlerin otomatik onarılması sağlandı.

5. **PC ↔ iPhone çift yönlü senkronda çift ELO ödülü / tutarsız seri riski**
   - **Sorun:** Hem telefonda hem PC'de aynı anda ELO hesabı yapmak, çevrimdışı/çevrimiçi geçişlerde çift puan veya çakışan seri üretme riski taşıyordu.
   - **Çözüm:** `public.app_state` üzerinde tek satırlı `mobile_snapshot` + UUID etiketli `mobile_actions` kuyruğu kuruldu. iPhone kullanıcıya sonucu anında (optimistik) gösterir; otoriter ELO ve seri hesabı yalnızca PC'deki C# motorunda (`MobileSyncSnapshot.cs`) UUID tekrar korumasıyla çalışır, `data.json`'a atomik yazılır ve doğrulanmış durum ~200 ms içinde telefona geri yansır.

6. **ESP-32S USB bağlantısında boot-loop ve şifre güvenliği**
   - **Sorun:** Standart seri port açılışı `DTR/RTS` hatlarını tetikleyerek ESP32'yi sürekli resetliyordu; düz metin JSON config dosyası ise API anahtarları ve tokenlar için risk oluşturuyordu.
   - **Çözüm:** Sıfır NuGet ile doğrudan Win32 `kernel32.dll` UART sürücüsü (`DTR/RTS` kapalı, meşgul COM port tespiti) yazıldı. Tüm anahtarlar ve tokenlar `secrets.dpapi` içinde kullanıcıya özel **Windows DPAPI** ile şifreleniyor; `data.json` ise `Flush(true)` atomik yazma ve 7 günlük yedeklemeyle korunuyor.

---

### Hızlı Kurulum

#### 1. Masaüstü & Kurulum Sihirbazı (Windows 10/11 + .NET 10 SDK)
```powershell
git clone https://github.com/BurakKutayKuzucu/RotaElo.git
cd RotaElo
dotnet build RotaElo.csproj -c Release
dotnet build Installer/RotaEloSetup.csproj -c Release
```

#### 2. Supabase & iPhone PWA (Vercel)
1. [supabase.com](https://supabase.com) üzerinde ücretsiz proje oluştur ve **SQL Editor**'de [`docs/supabase_schema.sql`](docs/supabase_schema.sql) dosyasını çalıştır.
2. Masaüstü uygulamada **Ayarlar → Genel → `Kurulum Sihirbazı`** ile `SUPABASE_URL` ve `sb_publishable_*` (veya `anon`) anahtarını kaydet.
3. Repoyu Vercel'e bağla, **Root Directory** olarak `web_pwa` seç, `SUPABASE_URL` ve `SUPABASE_ANON_KEY` ortam değişkenlerini ekle.
4. Çıkan linki iPhone Safari'de aç → **Paylaş → Ana Ekrana Ekle**.

---

<a id="english"></a>

## English

### Overview

A lightweight, **zero-NuGet** native Windows **.NET 10 WPF** planner and self-tracking app paired with a 5-tab **iPhone Standalone PWA** (`web_pwa/`), **Supabase Realtime** cloud sync, a **local Turkish Fast-Path + scoped LLM assistant**, native **Windows WinRT GSMTC Apple Music** tracking, and a USB UART bridge to [**`RotaElo-DeskHub`**](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub) (ESP-32S).

Organizes daily tasks, multi-step habits, bi-weekly university timetables, Pomodoro focus sessions, and self-control limits under a **FACEIT-style Level 1–10 ELO engine** backed by 250+ deterministic unit tests and Windows DPAPI credential storage.

### Engineering Problems We Hit & Fixed

1. **iPhone PWA Staying Disconnected After Background Sleep / Cellular Switch (`v4.4`):** iOS background suspension or Wi-Fi ↔ 5G+ handoffs killed the Supabase Realtime WebSocket without reconnecting on wake or `↻` refresh, and uncached `config.js` could drop to the setup banner on weak mobile data. **Fix:** Persisted build-injected `config.js` into `localStorage`, cached both `config.js` and `esm.sh` SDK in `sw.js`, and added stale-channel-safe auto-reconnect + 3x backoff retry + 20s REST self-heal across `visibilitychange`, `pageshow`, `online`, and `↻`.
2. **LLM Title Loops, Cross-Year Date Rollover & Free-Tier `429`/`503` Errors:** Low-temp Gemini calls occasionally looped on titles or picked the wrong year for cross-year dates (e.g., scheduling January exams in December), and rate limits broke quick commands. **Fix:** Built a **zero-token local Turkish Fast-Path parser** with deterministic date rollover, added title-loop guards and `503`/JSON fallbacks, plus optional OpenAI / Groq / DeepSeek / Custom providers alongside DPAPI-encrypted Gemini.
3. **Opaque `sb_publishable_*` Keys Rejected as Bearer JWT:** Sending Supabase's newer non-JWT publishable keys in `Authorization: Bearer` failed auth. **Fix:** Detected opaque keys properly (`apikey` header only) and blocked accidental `sb_secret_*` input in the Setup Wizard.
4. **Apple Music Placeholder Covers & Dropped UART Strips:** Windows GSMTC emits Apple Music's generic monochrome note icon for ~0.5–1s before CDN art arrives, caching a stale placeholder; one-way UART bursts also lost strips. **Fix:** Added placeholder detection, `MediaPropertiesChanged` invalidation, 10s byte-diff thumbnail rechecks, and a non-blocking Win32 `ClearCommError` RX reader healing ESP32's 72-bit `art_done`/`art_miss` and reboot events.
5. **Preventing Double ELO Rewards Across PC ↔ iPhone:** Independent ELO math on mobile and desktop risks race conditions. **Fix:** Single-row `app_state` (`mobile_snapshot` + UUID-tagged `mobile_actions` queue): iPhone renders optimistically while PC's C# engine deduplicates UUIDs, computes authoritative ELO/streaks, writes `data.json` atomically (`Flush(true)` + 7-day rolling backups), and syncs back in ~200 ms.
6. **ESP-32S Boot-Loop Prevention & Local Secret Protection:** Standard serial opens toggle `DTR/RTS` and reset ESP32. **Fix:** Direct Win32 `kernel32.dll` UART driver (`115200 8N1`, `DTR/RTS` disabled, busy-port detection) + per-user **Windows DPAPI** (`secrets.dpapi`) for all keys/tokens.

### Quick Start

```powershell
git clone https://github.com/BurakKutayKuzucu/RotaElo.git
cd RotaElo
dotnet build RotaElo.csproj -c Release
dotnet build Installer/RotaEloSetup.csproj -c Release
```
Run [`docs/supabase_schema.sql`](docs/supabase_schema.sql) in Supabase SQL Editor, connect via **Settings → Setup Wizard**, and deploy `web_pwa/` to Vercel with `SUPABASE_URL` and `SUPABASE_ANON_KEY`.

### License

[MIT License](LICENSE) · Hardware Companion: [BurakKutayKuzucu/RotaElo-DeskHub](https://github.com/BurakKutayKuzucu/RotaElo-DeskHub)
