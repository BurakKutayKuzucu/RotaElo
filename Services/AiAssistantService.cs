using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RotaElo.Models;

namespace RotaElo.Services;

public sealed class AiChatTurn
{
    public string Role { get; set; } = "user"; // "user" | "model"
    public string Text { get; set; } = string.Empty;
}

public sealed class AiAssistantAction
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "none"; // add_task | complete_task | add_habit | complete_habit | start_pomodoro | log_addiction | none

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("date")]
    public string? Date { get; set; } // YYYY-MM-DD

    [JsonPropertyName("startTime")]
    public string? StartTime { get; set; } // HH:mm

    [JsonPropertyName("endTime")]
    public string? EndTime { get; set; } // HH:mm

    [JsonPropertyName("location")]
    public string? Location { get; set; }

    [JsonPropertyName("category")]
    public string? Category { get; set; } // Sınav | Ödev | Lab | Proje | Event | Genel

    [JsonPropertyName("kind")]
    public string? Kind { get; set; } // task | reminder | bonus

    [JsonPropertyName("points")]
    public int? Points { get; set; }

    [JsonPropertyName("targetCount")]
    public int? TargetCount { get; set; }

    [JsonPropertyName("pomodoroMinutes")]
    public int? PomodoroMinutes { get; set; }

    [JsonPropertyName("pomodoroLabel")]
    public string? PomodoroLabel { get; set; }

    [JsonPropertyName("addictionName")]
    public string? AddictionName { get; set; }

    [JsonPropertyName("addictionDelta")]
    public int? AddictionDelta { get; set; }

    [JsonPropertyName("addictionClean")]
    public bool? AddictionClean { get; set; }
}

public sealed class AiAssistantResponse
{
    [JsonPropertyName("reply")]
    public string Reply { get; set; } = string.Empty;

    [JsonPropertyName("actions")]
    public List<AiAssistantAction> Actions { get; set; } = [];
}

public sealed record ExecutedAiAction(
    string Summary,
    string Detail,
    string AccentHex,
    Action? UndoCallback);

/// <summary>
/// Strictly scoped RotaElo AI Assistant powered by Gemini REST API (default: gemini-3.5-flash-lite).
/// Zero external NuGet packages, compact token budget for Free-Tier API keys, structured JSON action router,
/// and non-destructive execution with full Undo support.
/// </summary>
public class AiAssistantService
{
    private static readonly HttpClient SharedHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(40)
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly CultureInfo TrCulture = new("tr-TR");

    private readonly HttpClient _http;

    public AiAssistantService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? SharedHttp;
    }

    public async Task<AiAssistantResponse> SendMessageAsync(
        string userMessage,
        IReadOnlyList<AiChatTurn> recentTurns,
        AppData data,
        PomodoroService pomodoro,
        string geminiApiKey,
        DateOnly? todayOverride = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userMessage))
            throw new ArgumentException("Mesaj boş olamaz.", nameof(userMessage));
        if (string.IsNullOrWhiteSpace(geminiApiKey))
            throw new InvalidOperationException("Gemini API anahtarı bulunamadı. Ayarlar → Mail & AI Otomasyon bölümünden ücretsiz API anahtarını ekleyebilirsin.");

        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        string modelId = MailAnalyzerService.ResolveModelId(data.MailSettings?.GeminiModel);
        string endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{modelId}:generateContent";

        string systemPrompt = BuildScopedSystemInstruction(today, data, pomodoro);

        // Keep only the last 4 turns to stay super light on Free-Tier token quota
        var contents = new List<object>();
        int startIdx = Math.Max(0, recentTurns.Count - 4);
        for (int i = startIdx; i < recentTurns.Count; i++)
        {
            var turn = recentTurns[i];
            if (string.IsNullOrWhiteSpace(turn.Text)) continue;
            contents.Add(new
            {
                role = turn.Role == "model" ? "model" : "user",
                parts = new[] { new { text = turn.Text.Length > 400 ? turn.Text[..400] : turn.Text } }
            });
        }

        contents.Add(new
        {
            role = "user",
            parts = new[] { new { text = userMessage.Trim() } }
        });

        var payload = new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = systemPrompt } }
            },
            contents,
            generationConfig = new
            {
                temperature = 0.1,
                maxOutputTokens = 700,
                responseMimeType = "application/json",
                responseSchema = new
                {
                    type = "OBJECT",
                    properties = new
                    {
                        reply = new { type = "STRING" },
                        actions = new
                        {
                            type = "ARRAY",
                            items = new
                            {
                                type = "OBJECT",
                                properties = new
                                {
                                    type = new
                                    {
                                        type = "STRING",
                                        @enum = new[]
                                        {
                                            "add_task",
                                            "complete_task",
                                            "add_habit",
                                            "complete_habit",
                                            "start_pomodoro",
                                            "log_addiction",
                                            "none"
                                        }
                                    },
                                    title = new { type = "STRING", nullable = true },
                                    date = new { type = "STRING", nullable = true },
                                    startTime = new { type = "STRING", nullable = true },
                                    endTime = new { type = "STRING", nullable = true },
                                    location = new { type = "STRING", nullable = true },
                                    category = new { type = "STRING", nullable = true },
                                    kind = new { type = "STRING", nullable = true },
                                    points = new { type = "INTEGER", nullable = true },
                                    targetCount = new { type = "INTEGER", nullable = true },
                                    pomodoroMinutes = new { type = "INTEGER", nullable = true },
                                    pomodoroLabel = new { type = "STRING", nullable = true },
                                    addictionName = new { type = "STRING", nullable = true },
                                    addictionDelta = new { type = "INTEGER", nullable = true },
                                    addictionClean = new { type = "BOOLEAN", nullable = true }
                                },
                                required = new[] { "type" }
                            }
                        }
                    },
                    required = new[] { "reply", "actions" }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-goog-api-key", geminiApiKey.Trim());

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException("Ücretsiz Gemini API dakika/gün kotasına ulaşıldı (429). ~30 saniye sonra tekrar dene.");
        if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Gemini API anahtarı geçersiz veya yetkisiz. Ayarlar'dan anahtarını kontrol et.");
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Gemini API hatası ({(int)resp.StatusCode}): {ExtractErrorMessage(body)}");

        return ParseGeminiResponse(body);
    }

    public static string BuildScopedSystemInstruction(DateOnly today, AppData data, PomodoroService pomodoro)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sen RotaElo masaüstü/mobil uygulamasının KISITLI yerleşik asistanısın. Daima kısa, net ve samimi Türkçe yanıt ver.");
        sb.AppendLine($"BUGÜN: {today:yyyy-MM-dd} ({today.ToString("dddd", TrCulture)}).");
        sb.AppendLine("KAPSAM KURALI (SERT): Yalnızca RotaElo görev/sınav/etkinlik/alışkanlık ekleme, tamamlama, Pomodoro başlatma, bağımlılık/limit kaydı ve kullanıcının takvim/ELO durumunu özetleme işlerini yap. Kod yazma, genel sohbet, ödev çözme gibi uygulama dışı isteklerde actions=[] döndür ve kısaca yalnızca RotaElo planlama komutlarına yardımcı olduğunu söyle.");
        sb.AppendLine("TARİH KURALI: Kullanıcı yıl belirtmeden bir gün/ay söylerse (örn. '11 Ocak'ta CMPE finali var') ve o tarih BUGÜN'den önce kalıyorsa BİR SONRAKİ YILI seç (örn. bugün 2026-12-23 ise '11 Ocak' -> '2027-01-11'). 'yarın', 'pazartesi', 'bu cuma' gibi ifadeleri BUGÜN'e göre YYYY-MM-DD hesapla.");
        sb.AppendLine("SINAV / QUIZ / FİNAL / VİZE / MİDTERM KURALI: category='Sınav', kind='reminder', points=60. Ödev/HW/Teslim: category='Ödev', kind='task', points=50. Lab/Prelab: category='Lab', kind='task', points=40. Proje: category='Proje', kind='task', points=50. Seminer/Kulüp/Sosyal: category='Event', kind='bonus', points=50.");
        sb.AppendLine("SİLME YASAK: Hiçbir zaman kayıt silme komutu üretme.");

        // Compact live state snapshot (low token footprint for Free Tier!)
        var eloInfo = EloService.GetCurrentLevelInfo(data, today);
        sb.AppendLine($"DURUM: FACEIT {eloInfo.Elo} ELO (Level {eloInfo.Level}), Pomodoro={(pomodoro.IsRunning ? $"Aktif {pomodoro.FormattedRemaining} ({pomodoro.SessionLabel})" : "Hazır")}.");

        DateOnly windowEnd = today.AddDays(30);
        var upcoming = data.Tasks
            .Where(t => DateOnly.TryParseExact(t.DateKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d >= today && d <= windowEnd)
            .OrderBy(t => t.DateKey, StringComparer.Ordinal)
            .Take(20)
            .ToList();

        if (upcoming.Count > 0)
        {
            sb.Append("YAKLAŞAN KAYITLAR (30 gün): ");
            sb.AppendLine(string.Join(" | ", upcoming.Select(t =>
                $"{t.DateKey} [{t.Category}] {t.Title}{(string.IsNullOrWhiteSpace(t.StartTime) ? "" : " " + t.StartTime)}{(t.IsCompleted ? " (Bitti)" : "")}")));
        }

        if (data.Habits.Count > 0)
        {
            sb.Append("ALIŞKANLIKLAR: ");
            sb.AppendLine(string.Join(", ", data.Habits.Take(12).Select(h => $"{h.Title} ({RpgEngine.GetHabitCompletedCount(data, h, today)}/{h.TargetCount})")));
        }

        if (data.AddictionItems != null && data.AddictionItems.Count > 0)
        {
            sb.Append("LİMİTLER: ");
            sb.AppendLine(string.Join(", ", data.AddictionItems.Take(8).Select(a => $"{a.Name}({a.UnitName})")));
        }

        return sb.ToString();
    }

    public static AiAssistantResponse ParseGeminiResponse(string rawApiBody)
    {
        using var doc = JsonDocument.Parse(rawApiBody);
        string? innerText = null;
        if (doc.RootElement.TryGetProperty("candidates", out var cands) && cands.GetArrayLength() > 0)
        {
            var first = cands[0];
            if (first.TryGetProperty("content", out var content) &&
                content.TryGetProperty("parts", out var parts) &&
                parts.GetArrayLength() > 0 &&
                parts[0].TryGetProperty("text", out var txt))
            {
                innerText = txt.GetString();
            }
        }

        if (string.IsNullOrWhiteSpace(innerText))
            return new AiAssistantResponse { Reply = "Yanıt alınamadı, lütfen tekrar dene." };

        string cleaned = innerText.Trim();
        if (cleaned.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNl = cleaned.IndexOf('\n');
            if (firstNl > 0) cleaned = cleaned[(firstNl + 1)..];
            int lastFence = cleaned.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) cleaned = cleaned[..lastFence];
            cleaned = cleaned.Trim();
        }

        var parsed = JsonSerializer.Deserialize<AiAssistantResponse>(cleaned, JsonOpts);
        if (parsed == null)
            return new AiAssistantResponse { Reply = cleaned };

        parsed.Actions ??= [];
        return parsed;
    }

    /// <summary>
    /// Resolves an AI-provided date safely; if month/day is given without future rollover, guarantees valid YYYY-MM-DD.
    /// </summary>
    public static DateOnly ResolveActionDate(string? rawDate, DateOnly today)
    {
        if (!string.IsNullOrWhiteSpace(rawDate) &&
            DateOnly.TryParseExact(rawDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return parsed;
        return today;
    }

    public static string CategoryToColorHex(string? category, EntryKind kind)
    {
        if (kind == EntryKind.BonusEvent) return RpgEngine.BonusEventColorHex;
        return (category ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "sınav" or "sinav" or "exam" or "quiz" => "#EF4444",
            "ödev" or "odev" or "homework" => "#F97316",
            "lab" => "#8B5CF6",
            "proje" or "project" => "#EC4899",
            "event" or "etkinlik" => RpgEngine.BonusEventColorHex,
            _ => "#1A73E8"
        };
    }

    public static ExecutedAiAction? ExecuteAction(
        AiAssistantAction action,
        AppData data,
        PomodoroService pomodoro,
        DateOnly today,
        Action<int, string>? onStartPomodoro = null)
    {
        string type = (action.Type ?? "none").Trim().ToLowerInvariant();
        if (type == "none") return null;

        switch (type)
        {
            case "add_task":
            {
                string title = (action.Title ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(title)) return null;

                DateOnly targetDate = ResolveActionDate(action.Date, today);
                string kindRaw = (action.Kind ?? "task").Trim().ToLowerInvariant();
                EntryKind kind = kindRaw switch
                {
                    "reminder" or "event" => EntryKind.Reminder,
                    "bonus" => EntryKind.BonusEvent,
                    _ => EntryKind.Task
                };

                string category = string.IsNullOrWhiteSpace(action.Category)
                    ? (kind == EntryKind.BonusEvent ? "Event" : (kind == EntryKind.Reminder ? "Sınav" : "Genel"))
                    : action.Category.Trim();

                // Auto-promote exam/quiz titles to Sınav if category fell back to Genel
                string lowTitle = title.ToLowerInvariant();
                if (category.Equals("Genel", StringComparison.OrdinalIgnoreCase) &&
                    (lowTitle.Contains("final") || lowTitle.Contains("vize") || lowTitle.Contains("midterm") ||
                     lowTitle.Contains("sınav") || lowTitle.Contains("sinav") || lowTitle.Contains("quiz")))
                {
                    category = "Sınav";
                    kind = EntryKind.Reminder;
                }

                int points = kind == EntryKind.BonusEvent
                    ? RpgEngine.BonusEventPoints
                    : Math.Clamp(action.Points ?? (category.Equals("Sınav", StringComparison.OrdinalIgnoreCase) ? 60 : 50), 0, 200);
                int targetCount = Math.Clamp(action.TargetCount ?? 1, 1, 20);
                string colorHex = CategoryToColorHex(category, kind);

                string desc = string.Empty;
                if (!string.IsNullOrWhiteSpace(action.StartTime) || !string.IsNullOrWhiteSpace(action.Location))
                {
                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(action.StartTime))
                        parts.Add(string.IsNullOrWhiteSpace(action.EndTime) ? action.StartTime.Trim() : $"{action.StartTime.Trim()}–{action.EndTime.Trim()}");
                    if (!string.IsNullOrWhiteSpace(action.Location))
                        parts.Add(action.Location.Trim());
                    desc = string.Join(" · ", parts);
                }

                var task = new ScheduledTask
                {
                    Title = title,
                    Description = desc,
                    DateKey = RpgEngine.ToDateKey(targetDate),
                    Kind = kind,
                    Category = category,
                    ColorHex = colorHex,
                    Points = points,
                    TargetCount = targetCount,
                    StartTime = action.StartTime?.Trim() ?? string.Empty,
                    EndTime = action.EndTime?.Trim() ?? string.Empty,
                    Location = action.Location?.Trim() ?? string.Empty,
                    Priority = category.Equals("Sınav", StringComparison.OrdinalIgnoreCase) ? TaskPriority.High : TaskPriority.Medium,
                    Source = "AiAssistant"
                };

                data.Tasks.Add(task);

                string dateLabel = targetDate.ToString("d MMMM yyyy, ddd", TrCulture);
                string extra = string.IsNullOrWhiteSpace(desc) ? $"{category} · +{points} ELO" : $"{category} · {desc} · +{points} ELO";
                if (targetCount > 1) extra += $" · {targetCount} adım";

                return new ExecutedAiAction(
                    $"Takvime Eklendi: {title}",
                    $"{dateLabel} · {extra}",
                    colorHex,
                    UndoCallback: () => data.Tasks.RemoveAll(t => t.Id == task.Id));
            }

            case "complete_task":
            {
                string query = (action.Title ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(query)) return null;

                var match = data.Tasks
                    .Where(t => !t.IsCompleted && t.Kind != EntryKind.Reminder)
                    .OrderBy(t => t.DateKey, StringComparer.Ordinal)
                    .FirstOrDefault(t => t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                         query.Contains(t.Title, StringComparison.OrdinalIgnoreCase));
                if (match == null) return null;

                int prev = RpgEngine.GetTaskEarnedPoints(match);
                if (!RpgEngine.TryStepTask(match, 1, today)) return null;
                int delta = RpgEngine.GetTaskEarnedPoints(match) - prev;
                if (delta != 0) EloService.ApplyEloDelta(data, delta, match.Title, today);

                return new ExecutedAiAction(
                    $"Tamamlandı: {match.Title}",
                    $"{match.CompletedCount}/{match.TargetCount} · +{delta} ELO",
                    "#34A853",
                    UndoCallback: () =>
                    {
                        int before = RpgEngine.GetTaskEarnedPoints(match);
                        if (RpgEngine.TryStepTask(match, -1, today))
                        {
                            int diff = RpgEngine.GetTaskEarnedPoints(match) - before;
                            if (diff != 0) EloService.ApplyEloDelta(data, diff, $"{match.Title} (Geri Al)", today);
                        }
                    });
            }

            case "add_habit":
            {
                string title = (action.Title ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(title)) return null;

                var habit = new DailyHabit
                {
                    Title = title,
                    Points = Math.Clamp(action.Points ?? 30, 5, 150),
                    TargetCount = Math.Clamp(action.TargetCount ?? 1, 1, 20)
                };
                data.Habits.Add(habit);

                return new ExecutedAiAction(
                    $"Alışkanlık Eklendi: {habit.Title}",
                    $"Her gün · +{habit.Points} ELO" + (habit.TargetCount > 1 ? $" × {habit.TargetCount}" : ""),
                    "#1A73E8",
                    UndoCallback: () => data.Habits.RemoveAll(h => h.Id == habit.Id));
            }

            case "complete_habit":
            {
                string query = (action.Title ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(query)) return null;

                var match = data.Habits.FirstOrDefault(h =>
                    h.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    query.Contains(h.Title, StringComparison.OrdinalIgnoreCase));
                if (match == null) return null;

                int prev = RpgEngine.GetHabitEarnedPointsOn(data, match, today);
                if (!RpgEngine.TryStepHabit(data, match, today, 1, today)) return null;
                int delta = RpgEngine.GetHabitEarnedPointsOn(data, match, today) - prev;
                if (delta != 0) EloService.ApplyEloDelta(data, delta, match.Title, today);

                return new ExecutedAiAction(
                    $"Alışkanlık İşaretlendi: {match.Title}",
                    $"{RpgEngine.GetHabitCompletedCount(data, match, today)}/{match.TargetCount} · +{delta} ELO",
                    "#34A853",
                    UndoCallback: () =>
                    {
                        int before = RpgEngine.GetHabitEarnedPointsOn(data, match, today);
                        if (RpgEngine.TryStepHabit(data, match, today, -1, today))
                        {
                            int diff = RpgEngine.GetHabitEarnedPointsOn(data, match, today) - before;
                            if (diff != 0) EloService.ApplyEloDelta(data, diff, $"{match.Title} (Geri Al)", today);
                        }
                    });
            }

            case "start_pomodoro":
            {
                int mins = Math.Clamp(action.PomodoroMinutes ?? pomodoro.FocusMinutes, 5, 120);
                string label = string.IsNullOrWhiteSpace(action.PomodoroLabel)
                    ? (string.IsNullOrWhiteSpace(action.Title) ? $"{mins}/15" : action.Title.Trim())
                    : action.PomodoroLabel.Trim();

                onStartPomodoro?.Invoke(mins, label);

                return new ExecutedAiAction(
                    $"Pomodoro Başlatıldı: {mins} dk",
                    $"Etiket: {label} · Lacivert WARP odak aktif",
                    "#1E40AF",
                    UndoCallback: null);
            }

            case "log_addiction":
            {
                string query = (action.AddictionName ?? action.Title ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(query)) return null;

                var item = (data.AddictionItems ?? []).FirstOrDefault(a =>
                    a.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    query.Contains(a.Name, StringComparison.OrdinalIgnoreCase));
                if (item == null) return null;

                DateOnly targetDate = ResolveActionDate(action.Date, today);
                if (action.AddictionClean == true)
                {
                    var res = AddictionService.MarkClean(data, item, targetDate, resetValueToZero: item.TrackerType != AddictionTrackerType.Duration);
                    string eloStr = res.EloDiff >= 0 ? $"+{res.EloDiff} ELO" : $"{res.EloDiff} ELO";
                    return new ExecutedAiAction(
                        $"{item.Name}: Temiz İşaretlendi",
                        $"{targetDate:d MMM} · {eloStr}",
                        "#34A853",
                        UndoCallback: () => AddictionService.UndoDay(data, item, targetDate, resetValue: true));
                }
                else
                {
                    int deltaVal = action.AddictionDelta ?? 1;
                    var res = AddictionService.AdjustValue(data, item, targetDate, deltaVal);
                    string eloStr = res.EloDiff >= 0 ? $"+{res.EloDiff} ELO" : $"{res.EloDiff} ELO";
                    return new ExecutedAiAction(
                        $"{item.Name}: {(deltaVal >= 0 ? "+" : "")}{deltaVal} {item.UnitName}",
                        $"{targetDate:d MMM} · ELO etkisi: {eloStr}",
                        res.EloDiff < 0 ? "#EA4335" : "#1A73E8",
                        UndoCallback: () => AddictionService.AdjustValue(data, item, targetDate, -deltaVal));
                }
            }

            default:
                return null;
        }
    }

    private static string ExtractErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err) &&
                err.TryGetProperty("message", out var msg))
            {
                return msg.GetString() ?? body;
            }
        }
        catch { }
        return body.Length > 180 ? body[..180] : body;
    }
}
