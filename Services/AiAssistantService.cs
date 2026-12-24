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

    [JsonIgnore]
    public string? UsedModelId { get; set; }

    [JsonIgnore]
    public bool HandledLocally { get; set; }
}

public sealed record ResolvedAiProvider(
    string ProviderId,
    string DisplayName,
    string EndpointUrl,
    string ModelId,
    string ApiKey,
    bool IsOpenAiCompatible);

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

    public static ResolvedAiProvider ResolveProvider(MailAutomationSettings? settings, SecretBundle secrets)
    {
        string provider = (settings?.AiProvider ?? "gemini").Trim().ToLowerInvariant();
        string customModel = (settings?.AiCustomModel ?? string.Empty).Trim();
        string customBase = (settings?.AiCustomBaseUrl ?? string.Empty).Trim().TrimEnd('/');

        return provider switch
        {
            "openai" => new ResolvedAiProvider(
                "openai",
                "OpenAI",
                "https://api.openai.com/v1/chat/completions",
                string.IsNullOrWhiteSpace(customModel) ? "gpt-5-nano" : customModel,
                (secrets.AiProviderApiKey ?? string.Empty).Trim(),
                IsOpenAiCompatible: true),

            "groq" => new ResolvedAiProvider(
                "groq",
                "Groq",
                "https://api.groq.com/openai/v1/chat/completions",
                string.IsNullOrWhiteSpace(customModel) ? "openai/gpt-oss-20b" : customModel,
                (secrets.AiProviderApiKey ?? string.Empty).Trim(),
                IsOpenAiCompatible: true),

            "deepseek" => new ResolvedAiProvider(
                "deepseek",
                "DeepSeek",
                "https://api.deepseek.com/chat/completions",
                string.IsNullOrWhiteSpace(customModel) ? "deepseek-chat" : customModel,
                (secrets.AiProviderApiKey ?? string.Empty).Trim(),
                IsOpenAiCompatible: true),

            "custom" => new ResolvedAiProvider(
                "custom",
                "Özel API",
                NormalizeOpenAiEndpoint(customBase),
                string.IsNullOrWhiteSpace(customModel) ? "gpt-5-nano" : customModel,
                (secrets.AiProviderApiKey ?? string.Empty).Trim(),
                IsOpenAiCompatible: true),

            _ => new ResolvedAiProvider(
                "gemini",
                "Gemini",
                string.Empty,
                MailAnalyzerService.ResolveModelId(settings?.GeminiModel),
                (secrets.GeminiApiKey ?? string.Empty).Trim(),
                IsOpenAiCompatible: false)
        };
    }

    public static string NormalizeOpenAiEndpoint(string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            return "https://api.openai.com/v1/chat/completions";
        string trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return trimmed;
        return trimmed + "/chat/completions";
    }

    /// <summary>
    /// Unified entry point:
    /// 1) Runs zero-token, 0 ms Local Turkish Fast-Path first (if enabled) for routine scheduling/pomodoro/habit/addiction/query commands.
    /// 2) Falls back seamlessly to Gemini or optional OpenAI-compatible provider (OpenAI gpt-5-nano, Groq, DeepSeek, Custom) for complex/free-form prompts.
    /// </summary>
    public async Task<AiAssistantResponse> SendMessageAsync(
        string userMessage,
        IReadOnlyList<AiChatTurn> recentTurns,
        AppData data,
        PomodoroService pomodoro,
        SecretBundle secrets,
        DateOnly? todayOverride = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userMessage))
            throw new ArgumentException("Mesaj boş olamaz.", nameof(userMessage));

        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);

        // Move 1: Zero-token, 0 ms offline Turkish Fast-Path
        bool fastPathEnabled = data.MailSettings?.EnableLocalFastPath ?? true;
        if (fastPathEnabled)
        {
            var local = TryHandleLocally(userMessage, data, pomodoro, today);
            if (local != null)
                return local;
        }

        // Move 2: Cloud LLM (Gemini default OR optional OpenAI / Groq / DeepSeek / Custom)
        var provider = ResolveProvider(data.MailSettings, secrets);
        if (string.IsNullOrWhiteSpace(provider.ApiKey))
        {
            throw new InvalidOperationException(
                $"Bu serbest/karmaşık soru için bulut AI anahtarı gerekiyor ({provider.DisplayName}). Basit ekleme/Pomodoro/öz kontrol komutları anahtarsız da çalışır; bulut sohbeti için Ayarlar → Mail & AI bölümünden API anahtarı ekle.");
        }

        if (provider.IsOpenAiCompatible)
            return await SendOpenAiCompatibleAsync(userMessage, recentTurns, data, pomodoro, provider, today, ct).ConfigureAwait(false);

        return await SendGeminiAsync(userMessage, recentTurns, data, pomodoro, provider.ApiKey, today, ct).ConfigureAwait(false);
    }

    // Backward-compatible overload used by unit tests
    public Task<AiAssistantResponse> SendMessageAsync(
        string userMessage,
        IReadOnlyList<AiChatTurn> recentTurns,
        AppData data,
        PomodoroService pomodoro,
        string geminiApiKey,
        DateOnly? todayOverride = null,
        CancellationToken ct = default)
    {
        var bundle = new SecretBundle(geminiApiKey, string.Empty);
        return SendMessageAsync(userMessage, recentTurns, data, pomodoro, bundle, todayOverride, ct);
    }

    private async Task<AiAssistantResponse> SendOpenAiCompatibleAsync(
        string userMessage,
        IReadOnlyList<AiChatTurn> recentTurns,
        AppData data,
        PomodoroService pomodoro,
        ResolvedAiProvider provider,
        DateOnly today,
        CancellationToken ct)
    {
        string systemPrompt = BuildScopedSystemInstruction(today, data, pomodoro) +
            "\nJSON FORMATI (ZORUNLU): Yanıtını yalnızca geçerli bir JSON nesnesi olarak döndür: " +
            "{\"reply\":\"kısa Türkçe yanıt\",\"actions\":[{\"type\":\"add_task|complete_task|add_habit|complete_habit|start_pomodoro|log_addiction|none\",\"title\":null,\"date\":\"YYYY-MM-DD\",\"startTime\":null,\"endTime\":null,\"location\":null,\"category\":\"Sınav|Ödev|Lab|Proje|Event|Genel\",\"kind\":\"task|reminder|bonus\",\"points\":60,\"targetCount\":1,\"pomodoroMinutes\":null,\"pomodoroLabel\":null,\"addictionName\":null,\"addictionDelta\":null,\"addictionClean\":null}]}";

        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };

        int startIdx = Math.Max(0, recentTurns.Count - 4);
        for (int i = startIdx; i < recentTurns.Count; i++)
        {
            var turn = recentTurns[i];
            if (string.IsNullOrWhiteSpace(turn.Text)) continue;
            messages.Add(new
            {
                role = turn.Role == "model" ? "assistant" : "user",
                content = turn.Text.Length > 400 ? turn.Text[..400] : turn.Text
            });
        }
        messages.Add(new { role = "user", content = userMessage.Trim() });

        // Omit temperature on gpt-5* models (OpenAI reasoning models enforce default temperature)
        bool isGpt5 = provider.ModelId.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase) ||
                      provider.ModelId.StartsWith("o1", StringComparison.OrdinalIgnoreCase) ||
                      provider.ModelId.StartsWith("o3", StringComparison.OrdinalIgnoreCase) ||
                      provider.ModelId.StartsWith("o4", StringComparison.OrdinalIgnoreCase);

        object payload = isGpt5
            ? new
            {
                model = provider.ModelId,
                messages,
                max_completion_tokens = 1200,
                response_format = new { type = "json_object" }
            }
            : new
            {
                model = provider.ModelId,
                messages,
                max_tokens = 1200,
                response_format = new { type = "json_object" }
            };

        using var req = new HttpRequestMessage(HttpMethod.Post, provider.EndpointUrl)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", provider.ApiKey);

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            throw new InvalidOperationException($"{provider.DisplayName} API anahtarı geçersiz veya yetkisiz. Ayarlar'dan kontrol et.");
        if (resp.StatusCode == HttpStatusCode.PaymentRequired)
            throw new InvalidOperationException($"{provider.DisplayName} hesabında yeterli bakiye yok (402).");
        if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException($"{provider.DisplayName} hız/kota sınırına ulaşıldı (429). Kısa süre sonra tekrar dene.");
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"{provider.DisplayName} API hatası ({(int)resp.StatusCode}): {ExtractErrorMessage(body)}");

        var parsed = ParseOpenAiCompatibleResponse(body);
        parsed.UsedModelId = $"{provider.DisplayName}:{provider.ModelId}";
        return parsed;
    }

    public static AiAssistantResponse ParseOpenAiCompatibleResponse(string rawApiBody)
    {
        using var doc = JsonDocument.Parse(rawApiBody);
        string? content = null;
        if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
        {
            var first = choices[0];
            if (first.TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var c))
            {
                content = c.GetString();
            }
        }

        if (string.IsNullOrWhiteSpace(content))
            return new AiAssistantResponse { Reply = "Yanıt alınamadı, lütfen tekrar dene." };

        string cleaned = StripMarkdownCodeFence(content);
        var parsed = JsonSerializer.Deserialize<AiAssistantResponse>(cleaned, JsonOpts);
        if (parsed == null)
            return new AiAssistantResponse { Reply = cleaned };

        parsed.Actions ??= [];
        return parsed;
    }

    private static string StripMarkdownCodeFence(string text)
    {
        string cleaned = text.Trim();
        if (cleaned.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNl = cleaned.IndexOf('\n');
            if (firstNl > 0) cleaned = cleaned[(firstNl + 1)..];
            int lastFence = cleaned.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) cleaned = cleaned[..lastFence];
            cleaned = cleaned.Trim();
        }
        return cleaned;
    }

    private async Task<AiAssistantResponse> SendGeminiAsync(
        string userMessage,
        IReadOnlyList<AiChatTurn> recentTurns,
        AppData data,
        PomodoroService pomodoro,
        string geminiApiKey,
        DateOnly today,
        CancellationToken ct)
    {
        string primaryModel = MailAnalyzerService.ResolveModelId(data.MailSettings?.GeminiModel);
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

        // NOTE: Do NOT set low temperature (e.g. 0.1) on Gemini 3.5+ / Helium models — it causes
        // string repetition/self-talk loops in structured JSON. Keep default temperature + minimal thinking.
        var payload = new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = systemPrompt } }
            },
            contents,
            generationConfig = new
            {
                maxOutputTokens = 2048,
                thinkingConfig = new
                {
                    thinkingLevel = "low"
                },
                responseMimeType = "application/json",
                responseSchema = new
                {
                    type = "OBJECT",
                    properties = new
                    {
                        reply = new
                        {
                            type = "STRING",
                            description = "Kullanıcıya 1-2 cümlelik kısa, net Türkçe yanıt."
                        },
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
                                    title = new
                                    {
                                        type = "STRING",
                                        nullable = true,
                                        description = "Sadece kısa ve temiz başlık (maks 50 karakter, sohbet/emoji/açıklama yazma, örn: 'HIST 101 Finali')."
                                    },
                                    date = new
                                    {
                                        type = "STRING",
                                        nullable = true,
                                        description = "YYYY-MM-DD formatında hedef tarih (örn: '2027-01-09'). Kullanıcı gün/ay verdiyse mutlaka doldur."
                                    },
                                    startTime = new { type = "STRING", nullable = true, description = "HH:mm başlangıç saati" },
                                    endTime = new { type = "STRING", nullable = true, description = "HH:mm bitiş saati" },
                                    location = new { type = "STRING", nullable = true, description = "Kısa yer/salon bilgisi" },
                                    category = new
                                    {
                                        type = "STRING",
                                        nullable = true,
                                        @enum = new[] { "Sınav", "Ödev", "Lab", "Proje", "Event", "Genel" }
                                    },
                                    kind = new
                                    {
                                        type = "STRING",
                                        nullable = true,
                                        @enum = new[] { "task", "reminder", "bonus" }
                                    },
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

        string serializedPayload = JsonSerializer.Serialize(payload);
        var modelCandidates = BuildModelFallbackChain(primaryModel);
        Exception? lastTransientError = null;
        bool sawQuotaLimit = false;

        for (int i = 0; i < modelCandidates.Count; i++)
        {
            string candidateModel = modelCandidates[i];
            string endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{candidateModel}:generateContent";

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new StringContent(serializedPayload, Encoding.UTF8, "application/json")
                };
                req.Headers.Add("x-goog-api-key", geminiApiKey.Trim());

                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                    throw new InvalidOperationException("Gemini API anahtarı geçersiz veya yetkisiz. Ayarlar'dan anahtarını kontrol et.");

                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    sawQuotaLimit = true;
                    lastTransientError = new InvalidOperationException("Ücretsiz Gemini API dakika/gün kotasına ulaşıldı (429). ~30 saniye sonra tekrar dene.");
                    if (i + 1 < modelCandidates.Count)
                    {
                        await Task.Delay(350, ct).ConfigureAwait(false);
                        continue;
                    }
                    throw lastTransientError;
                }

                int code = (int)resp.StatusCode;
                if (code == 503 || code == 500 || code == 502 || code == 504 || code == 404)
                {
                    lastTransientError = new InvalidOperationException($"Gemini sunucusu geçici olarak yoğun ({code}). Birkaç saniye sonra tekrar dene.");
                    if (i + 1 < modelCandidates.Count)
                    {
                        await Task.Delay(450, ct).ConfigureAwait(false);
                        continue;
                    }
                    throw lastTransientError;
                }

                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Gemini API hatası ({code}): {ExtractErrorMessage(body)}");

                var parsed = ParseGeminiResponse(body);
                if (IsGlitchedResponse(parsed) && i + 1 < modelCandidates.Count)
                {
                    lastTransientError = new InvalidOperationException("Model yanıtı tutarsız üretildi, yedek model deneniyor.");
                    await Task.Delay(250, ct).ConfigureAwait(false);
                    continue;
                }

                parsed.UsedModelId = candidateModel;
                return parsed;
            }
            catch (JsonException jex)
            {
                // Truncated/malformed JSON from a lite model -> automatically retry on fallback model
                lastTransientError = new InvalidOperationException("Model yanıtı yarım kaldı (JSON kesildi). Lütfen tekrar dene.", jex);
                if (i + 1 < modelCandidates.Count)
                {
                    await Task.Delay(250, ct).ConfigureAwait(false);
                    continue;
                }
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                lastTransientError = new InvalidOperationException("Gemini yanıtı zaman aşımına uğradı. Tekrar dene.");
                if (i + 1 < modelCandidates.Count)
                    continue;
            }
        }

        if (sawQuotaLimit && lastTransientError != null)
            throw lastTransientError;

        throw lastTransientError ?? new InvalidOperationException("Gemini servisine şu an ulaşılamıyor. Birkaç saniye sonra tekrar dene.");
    }

    public static List<string> BuildModelFallbackChain(string primaryModel)
    {
        var list = new List<string>();
        void AddUnique(string m)
        {
            if (!string.IsNullOrWhiteSpace(m) && !list.Contains(m, StringComparer.OrdinalIgnoreCase))
                list.Add(m);
        }

        AddUnique(primaryModel);
        AddUnique("gemini-helium");
        AddUnique("gemini-3.1-flash-lite");
        return list;
    }

    public static bool IsGlitchedResponse(AiAssistantResponse response)
    {
        if (response.Actions == null) return false;
        foreach (var a in response.Actions)
        {
            if (!string.IsNullOrWhiteSpace(a.Title))
            {
                if (a.Title.Length > 95 ||
                    a.Title.Contains("title='", StringComparison.OrdinalIgnoreCase) ||
                    a.Title.Contains("category='", StringComparison.OrdinalIgnoreCase) ||
                    a.Title.Contains("->", StringComparison.Ordinal) ||
                    a.Title.Contains(":)", StringComparison.Ordinal) ||
                    a.Title.Contains("?", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static string BuildScopedSystemInstruction(DateOnly today, AppData data, PomodoroService pomodoro)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sen RotaElo masaüstü/mobil uygulamasının KISITLI yerleşik asistanısın. Daima kısa, net ve samimi Türkçe yanıt ver.");
        sb.AppendLine($"BUGÜN: {today:yyyy-MM-dd} ({today.ToString("dddd", TrCulture)}).");
        sb.AppendLine("KAPSAM KURALI (SERT): Yalnızca RotaElo görev/sınav/etkinlik/alışkanlık ekleme, tamamlama, Pomodoro başlatma, bağımlılık/limit kaydı ve kullanıcının takvim/ELO durumunu özetleme işlerini yap. Kod yazma, genel sohbet, ödev çözme gibi uygulama dışı isteklerde actions=[] döndür ve kısaca yalnızca RotaElo planlama komutlarına yardımcı olduğunu söyle.");
        sb.AppendLine("BAŞLIK KURALI: actions[].title alanına YALNIZCA 2-6 kelimelik temiz görev/sınav adı yaz (örn: 'HIST 101 Finali', 'LIBE 140 Finali'). Asla sohbet, tebrik, emoji veya açıklama yazma; sohbet sadece reply alanına yazılır.");
        sb.AppendLine("TARİH KURALI: actions[].date alanını ZORUNLU YYYY-MM-DD yaz. Kullanıcı yıl belirtmeden gün/ay söylerse (örn. '9 ocak', '11 Ocak') ve o tarih BUGÜN'den önce kalıyorsa BİR SONRAKİ YILI seç (örn. bugün 2026-12-24 ise '9 ocak' -> '2027-01-09'). 'yarın', 'pazartesi', 'bu cuma' gibi ifadeleri BUGÜN'e göre YYYY-MM-DD hesapla.");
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
                content.TryGetProperty("parts", out var parts))
            {
                // Skip hidden reasoning/thought parts (thought: true) and pick the final non-thought text part
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True)
                        continue;
                    if (part.TryGetProperty("text", out var txt))
                    {
                        string? s = txt.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                            innerText = s;
                    }
                }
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
    /// Move 1: Zero-token, 0 ms offline Turkish Fast-Path command engine.
    /// Handles routine scheduling, Pomodoro, habits, addictions, and calendar/ELO queries deterministically
    /// without spending cloud API quota. Returns null for open-ended/complex prompts so Cloud AI handles them.
    /// </summary>
    public static AiAssistantResponse? TryHandleLocally(
        string userMessage,
        AppData data,
        PomodoroService pomodoro,
        DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(userMessage)) return null;
        string raw = userMessage.Trim();
        string lower = raw.ToLower(TrCulture);

        // Guard: multi-sentence analytical/planning requests should go to Cloud LLM
        if (raw.Length > 150 ||
            System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(nasıl|neden|niye|öner|tavsiye|planla|yoğun|sıkışık|hangi gün.*çalış|karşılaştır|açıkla)\b"))
        {
            return null;
        }

        // 1. POMODORO START ("45 dk EE 201 pomodoro başlat", "25 dk odak başlat", "pomodoro başlat")
        if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(pomodoro|odak)\b") &&
            (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(başlat|baslat|aç|ac|kur|çalış|calis)\b") ||
             System.Text.RegularExpressions.Regex.IsMatch(lower, @"\d+\s*(dk|dakika)")))
        {
            var minMatch = System.Text.RegularExpressions.Regex.Match(lower, @"\b(\d{1,3})\s*(?:dk|dakika|min)\b");
            int mins = minMatch.Success && int.TryParse(minMatch.Groups[1].Value, out int parsedMin)
                ? Math.Clamp(parsedMin, 5, 120)
                : pomodoro.FocusMinutes;

            string label = raw;
            label = System.Text.RegularExpressions.Regex.Replace(label, @"\b\d{1,3}\s*(?:dk|dakika|min)\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            label = System.Text.RegularExpressions.Regex.Replace(label, @"\b(pomodoro|odak|zamanlayıcı|zamanlayici|başlat|baslat|aç|ac|kur|çalış|calis|için|icin|lütfen|lutfen|bana|bir)\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            label = System.Text.RegularExpressions.Regex.Replace(label, @"[\s,.;:!?-]+", " ").Trim();
            if (string.IsNullOrWhiteSpace(label)) label = $"{mins}/15";
            else label = NormalizeCourseCodes(label);

            return new AiAssistantResponse
            {
                Reply = $"{mins} dakikalık {label} Pomodoro oturumunu başlattım.",
                Actions = [new AiAssistantAction { Type = "start_pomodoro", PomodoroMinutes = mins, PomodoroLabel = label }],
                HandledLocally = true,
                UsedModelId = "Yerel Motor · 0 token"
            };
        }

        // 2. READ-ONLY QUERIES ("bu hafta hangi sınavlarım var?", "yaklaşan sınavlar", "bugün ne var?", "yarın ne var?", "elo durumum")
        bool isQuery = raw.Contains('?') ||
                       System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(hangi|neler|ne var|kaç|kac|durumum|özet|ozet|listele|göster|goster)\b");
        if (isQuery)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(sınav|sinav|final|vize|quiz|midterm)"))
            {
                int days = lower.Contains("bu hafta") || lower.Contains("hafta") ? 7 : 30;
                DateOnly end = today.AddDays(days);
                var exams = data.Tasks
                    .Where(t => DateOnly.TryParseExact(t.DateKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                                && d >= today && d <= end
                                && (t.Category.Equals("Sınav", StringComparison.OrdinalIgnoreCase)
                                    || t.Title.Contains("final", StringComparison.OrdinalIgnoreCase)
                                    || t.Title.Contains("vize", StringComparison.OrdinalIgnoreCase)
                                    || t.Title.Contains("quiz", StringComparison.OrdinalIgnoreCase)
                                    || t.Title.Contains("sınav", StringComparison.OrdinalIgnoreCase)
                                    || t.Title.Contains("midterm", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(t => t.DateKey, StringComparer.Ordinal)
                    .ToList();

                string period = days == 7 ? "Önümüzdeki 7 günde" : "Önümüzdeki 30 günde";
                string reply = exams.Count == 0
                    ? $"{period} kayıtlı sınav görünmüyor."
                    : $"{period} {exams.Count} sınavın var:\n" + string.Join("\n", exams.Select(e =>
                    {
                        var d = DateOnly.ParseExact(e.DateKey, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                        string timePart = string.IsNullOrWhiteSpace(e.StartTime) ? "" : $" ({e.StartTime})";
                        return $"• {d.ToString("d MMM ddd", TrCulture)}: {e.Title}{timePart}";
                    }));

                return new AiAssistantResponse { Reply = reply, Actions = [], HandledLocally = true, UsedModelId = "Yerel Motor · 0 token" };
            }

            if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(elo|seviye|level|puan|faceit)\b"))
            {
                var info = EloService.GetCurrentLevelInfo(data, today);
                return new AiAssistantResponse
                {
                    Reply = $"Şu an {info.Elo:N0} ELO (FACEIT Level {info.Level}) seviyesindesin. Zirve: {data.PeakElo:N0} ELO.",
                    Actions = [],
                    HandledLocally = true,
                    UsedModelId = "Yerel Motor · 0 token"
                };
            }

            if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(bugün|bugun|yarın|yarin)\b") &&
                System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(ne var|neler|program|görev|gorev|plan)\b"))
            {
                DateOnly qDate = lower.Contains("yarın") || lower.Contains("yarin") ? today.AddDays(1) : today;
                string key = RpgEngine.ToDateKey(qDate);
                var items = data.Tasks.Where(t => t.DateKey == key).ToList();
                string label = qDate == today ? "Bugün" : "Yarın";
                string reply = items.Count == 0
                    ? $"{label} ({qDate.ToString("d MMM", TrCulture)}) için kayıtlı görev/etkinlik yok."
                    : $"{label} ({qDate.ToString("d MMM", TrCulture)}) kayıtları:\n" + string.Join("\n", items.Select(t =>
                        $"• [{t.Category}] {t.Title}{(t.IsCompleted ? " ✓" : "")}"));
                return new AiAssistantResponse { Reply = reply, Actions = [], HandledLocally = true, UsedModelId = "Yerel Motor · 0 token" };
            }

            // Other open-ended questions -> Cloud AI
            return null;
        }

        // 3. ADDICTION / SELF-CONTROL ("bugün öz kontrol temiz", "sigara temiz", "sigara +1")
        if (data.AddictionItems != null && data.AddictionItems.Count > 0)
        {
            bool isCleanCmd = System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(temiz|temizdi|bozmadım|bozmadim|içmedim|icmedim)\b");
            if (isCleanCmd && (lower.Contains("öz kontrol") || lower.Contains("oz kontrol") || lower.Contains("limit") || lower.Contains("hepsi")))
            {
                var targets = data.AddictionItems.Where(a => a.TrackerType == AddictionTrackerType.CleanStreak).ToList();
                if (targets.Count == 0) targets = data.AddictionItems.Take(1).ToList();
                DateOnly targetDate = TryExtractTurkishDateFromText(raw, today, out var d, out _) ? d : today;
                return new AiAssistantResponse
                {
                    Reply = $"{targetDate.ToString("d MMM", TrCulture)} için öz kontrol kayıtlarını temiz olarak işaretledim.",
                    Actions = targets.Select(a => new AiAssistantAction
                    {
                        Type = "log_addiction",
                        AddictionName = a.Name,
                        AddictionClean = true,
                        Date = RpgEngine.ToDateKey(targetDate)
                    }).ToList(),
                    HandledLocally = true,
                    UsedModelId = "Yerel Motor · 0 token"
                };
            }

            var matchedAddiction = data.AddictionItems.FirstOrDefault(a =>
                !string.IsNullOrWhiteSpace(a.Name) &&
                lower.Contains(a.Name.ToLower(TrCulture), StringComparison.Ordinal));
            if (matchedAddiction != null)
            {
                DateOnly targetDate = TryExtractTurkishDateFromText(raw, today, out var d, out _) ? d : today;
                if (isCleanCmd)
                {
                    return new AiAssistantResponse
                    {
                        Reply = $"{matchedAddiction.Name} kaydını temiz olarak işaretledim.",
                        Actions = [new AiAssistantAction { Type = "log_addiction", AddictionName = matchedAddiction.Name, AddictionClean = true, Date = RpgEngine.ToDateKey(targetDate) }],
                        HandledLocally = true,
                        UsedModelId = "Yerel Motor · 0 token"
                    };
                }
                var deltaMatch = System.Text.RegularExpressions.Regex.Match(lower, @"([+-]?\d+)");
                if (deltaMatch.Success && int.TryParse(deltaMatch.Groups[1].Value, out int deltaVal) && deltaVal != 0)
                {
                    return new AiAssistantResponse
                    {
                        Reply = $"{matchedAddiction.Name} için {(deltaVal > 0 ? "+" : "")}{deltaVal} {matchedAddiction.UnitName} işledim.",
                        Actions = [new AiAssistantAction { Type = "log_addiction", AddictionName = matchedAddiction.Name, AddictionDelta = deltaVal, Date = RpgEngine.ToDateKey(targetDate) }],
                        HandledLocally = true,
                        UsedModelId = "Yerel Motor · 0 token"
                    };
                }
            }
        }

        // 4. ADD NEW HABIT ("alışkanlık ekle: 20 dk ingilizce")
        var addHabitMatch = System.Text.RegularExpressions.Regex.Match(
            raw,
            @"^(?:yeni\s+)?alışkanlık\s+(?:ekle|oluştur|olustur)\s*[:\-]?\s*(.+)$|^aliskanlik\s+(?:ekle|olustur)\s*[:\-]?\s*(.+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (addHabitMatch.Success)
        {
            string hTitle = (addHabitMatch.Groups[1].Success ? addHabitMatch.Groups[1].Value : addHabitMatch.Groups[2].Value).Trim();
            if (!string.IsNullOrWhiteSpace(hTitle))
            {
                return new AiAssistantResponse
                {
                    Reply = $"\"{hTitle}\" günlük alışkanlık olarak eklendi.",
                    Actions = [new AiAssistantAction { Type = "add_habit", Title = hTitle, Points = 30, TargetCount = 1 }],
                    HandledLocally = true,
                    UsedModelId = "Yerel Motor · 0 token"
                };
            }
        }

        // 5. COMPLETE EXISTING HABIT OR TASK ("2L su yaptım", "diş fırçala tamam", "ee201 ödev bitti")
        bool isCompleteVerb = System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b(yaptım|yaptim|tamam|tamamladım|tamamladim|bitti|bitirdim|içtim|ictim|işaretle|isaretle|hallettim)\b");
        if (isCompleteVerb)
        {
            var matchedHabit = data.Habits.FirstOrDefault(h =>
                !string.IsNullOrWhiteSpace(h.Title) &&
                lower.Contains(h.Title.ToLower(TrCulture), StringComparison.Ordinal));
            if (matchedHabit != null)
            {
                return new AiAssistantResponse
                {
                    Reply = $"\"{matchedHabit.Title}\" alışkanlığını işaretledim.",
                    Actions = [new AiAssistantAction { Type = "complete_habit", Title = matchedHabit.Title }],
                    HandledLocally = true,
                    UsedModelId = "Yerel Motor · 0 token"
                };
            }

            var matchedTask = data.Tasks
                .Where(t => !t.IsCompleted && t.Kind != EntryKind.Reminder && !string.IsNullOrWhiteSpace(t.Title))
                .OrderBy(t => t.DateKey, StringComparer.Ordinal)
                .FirstOrDefault(t => lower.Contains(t.Title.ToLower(TrCulture), StringComparison.Ordinal));
            if (matchedTask != null)
            {
                return new AiAssistantResponse
                {
                    Reply = $"\"{matchedTask.Title}\" görevini tamamladım.",
                    Actions = [new AiAssistantAction { Type = "complete_task", Title = matchedTask.Title }],
                    HandledLocally = true,
                    UsedModelId = "Yerel Motor · 0 token"
                };
            }
        }

        // 6. SCHEDULED TASK / EXAM / LAB / HW / EVENT ADD ("9 ocak hist 101 final", "4 ocak libe 140 finaLİ", "11 Ocak 14:00 D230'da CMPE finali var")
        if (TryExtractLocalScheduleDate(raw, today, out DateOnly schedDate, out string dateRemovedText))
        {
            // Extract optional time (e.g. "14:00-16:00" or "14:00")
            string? startTime = null;
            string? endTime = null;
            var timeMatch = System.Text.RegularExpressions.Regex.Match(
                dateRemovedText,
                @"(?:saat\s+)?(\d{1,2}[:.]\d{2})(?:\s*[-–]\s*(\d{1,2}[:.]\d{2}))?",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (timeMatch.Success)
            {
                startTime = NormalizeClock(timeMatch.Groups[1].Value);
                if (timeMatch.Groups[2].Success)
                    endTime = NormalizeClock(timeMatch.Groups[2].Value);
                dateRemovedText = dateRemovedText.Remove(timeMatch.Index, timeMatch.Length);
            }

            // Extract optional room/location (e.g. "D230'da", "A116", "Amfi", "Online")
            string? location = null;
            var locMatch = System.Text.RegularExpressions.Regex.Match(
                dateRemovedText,
                @"\b([A-Za-z]\s?\d{3}|[A-Za-z]\d{2,3}|amfi\s*\d*|online|zoom)(?:'?(?:da|de|ta|te))?\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (locMatch.Success)
            {
                location = locMatch.Groups[1].Value.Trim().ToUpperInvariant();
                if (location == "AMFI") location = "Amfi";
                else if (location == "ONLINE") location = "Online";
                dateRemovedText = dateRemovedText.Remove(locMatch.Index, locMatch.Length);
            }

            // Strip filler words
            string cleanedTitle = System.Text.RegularExpressions.Regex.Replace(
                dateRemovedText,
                @"\b(tarihinde|tarihine|günü|gunu|saat|var|ekle|ekler misin|koy|kaydet|not al|olacak|yapılacak|yapilacak|gireceğim|girecegim)\b",
                " ",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            cleanedTitle = System.Text.RegularExpressions.Regex.Replace(cleanedTitle, @"^[\s'’.,:\-–]+|[\s'’.,:\-–]+$", "");
            cleanedTitle = System.Text.RegularExpressions.Regex.Replace(cleanedTitle, @"\s{2,}", " ").Trim();

            if (cleanedTitle.Length >= 2)
            {
                string lowTitle = cleanedTitle.ToLower(TrCulture);
                string category;
                string kind;
                int points;

                if (System.Text.RegularExpressions.Regex.IsMatch(lowTitle, @"\b(final\w*|vize\w*|midterm\w*|sınav\w*|sinav\w*|quiz\w*|exam\w*)\b"))
                {
                    category = "Sınav";
                    kind = "reminder";
                    points = 60;
                }
                else if (System.Text.RegularExpressions.Regex.IsMatch(lowTitle, @"\b(lab\w*|prelab\w*|deney\w*)\b"))
                {
                    category = "Lab";
                    kind = "task";
                    points = 40;
                }
                else if (System.Text.RegularExpressions.Regex.IsMatch(lowTitle, @"\b(ödev\w*|odev\w*|hw\w*|homework|teslim\w*)\b"))
                {
                    category = "Ödev";
                    kind = "task";
                    points = 50;
                }
                else if (System.Text.RegularExpressions.Regex.IsMatch(lowTitle, @"\b(proje\w*|project|sunum\w*)\b"))
                {
                    category = "Proje";
                    kind = "task";
                    points = 50;
                }
                else if (System.Text.RegularExpressions.Regex.IsMatch(lowTitle, @"\b(etkinlik|seminer|kulüp|kulup|konferans|bonus|event)\b"))
                {
                    category = "Event";
                    kind = "bonus";
                    points = RpgEngine.BonusEventPoints;
                }
                else
                {
                    category = "Genel";
                    kind = "task";
                    points = 50;
                }

                string prettyTitle = FormatLocalTaskTitle(cleanedTitle);

                return new AiAssistantResponse
                {
                    Reply = $"{schedDate.ToString("d MMMM yyyy", TrCulture)} tarihine \"{prettyTitle}\" ({category}) olarak ekledim.",
                    Actions =
                    [
                        new AiAssistantAction
                        {
                            Type = "add_task",
                            Title = prettyTitle,
                            Date = RpgEngine.ToDateKey(schedDate),
                            StartTime = startTime,
                            EndTime = endTime,
                            Location = location,
                            Category = category,
                            Kind = kind,
                            Points = points,
                            TargetCount = 1
                        }
                    ],
                    HandledLocally = true,
                    UsedModelId = "Yerel Motor · 0 token"
                };
            }
        }

        return null;
    }

    private static bool TryExtractLocalScheduleDate(string raw, DateOnly today, out DateOnly date, out string remaining)
    {
        date = today;
        remaining = raw;
        string lower = raw.ToLower(TrCulture);

        // 1. "9 ocak", "4 ocak", "11 ocak'ta", "15 şubat 2027"
        foreach (var (token, month) in TurkishMonths)
        {
            var m = System.Text.RegularExpressions.Regex.Match(
                lower,
                $@"(?<!\d)(\d{{1,2}})\s+{System.Text.RegularExpressions.Regex.Escape(token)}(?:'?[a-zçğıöşü]*)?(?:\s+(20\d{{2}}))?(?![a-zçğıöşü])");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int day) && day >= 1 && day <= 31)
            {
                int year = m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out int ey) ? ey : today.Year;
                if (!m.Groups[2].Success)
                {
                    int clamped = Math.Min(day, DateTime.DaysInMonth(year, month));
                    if (new DateOnly(year, month, clamped) < today) year++;
                }
                if (day <= DateTime.DaysInMonth(year, month))
                {
                    date = new DateOnly(year, month, day);
                    remaining = raw.Remove(m.Index, m.Length);
                    return true;
                }
            }
        }

        // 2. Numeric dd.MM(.yyyy) or dd/MM(/yyyy)
        var numMatch = System.Text.RegularExpressions.Regex.Match(lower, @"(?<!\d)(\d{1,2})[./](\d{1,2})(?:[./](20\d{2}))?(?!\d)");
        if (numMatch.Success &&
            int.TryParse(numMatch.Groups[1].Value, out int nDay) &&
            int.TryParse(numMatch.Groups[2].Value, out int nMonth) &&
            nMonth >= 1 && nMonth <= 12 && nDay >= 1 && nDay <= 31)
        {
            int year = numMatch.Groups[3].Success && int.TryParse(numMatch.Groups[3].Value, out int ey) ? ey : today.Year;
            if (!numMatch.Groups[3].Success)
            {
                int clamped = Math.Min(nDay, DateTime.DaysInMonth(year, nMonth));
                if (new DateOnly(year, nMonth, clamped) < today) year++;
            }
            if (nDay <= DateTime.DaysInMonth(year, nMonth))
            {
                date = new DateOnly(year, nMonth, nDay);
                remaining = raw.Remove(numMatch.Index, numMatch.Length);
                return true;
            }
        }

        // 3. Relative Turkish dates: öbür gün, yarın, bugün
        var relMatch = System.Text.RegularExpressions.Regex.Match(lower, @"\b(öbür\s+gün|obur\s+gun|yarın|yarin|bugün|bugun)(?:'?(?:a|e|da|de|ta|te))?\b");
        if (relMatch.Success)
        {
            string tok = relMatch.Groups[1].Value;
            date = tok.StartsWith("öb") || tok.StartsWith("ob") ? today.AddDays(2)
                 : tok.StartsWith("yar") ? today.AddDays(1)
                 : today;
            remaining = raw.Remove(relMatch.Index, relMatch.Length);
            return true;
        }

        // 4. Turkish weekdays ("pazartesi", "bu cuma", "salı günü")
        (string Word, DayOfWeek Dow)[] days =
        [
            ("pazartesi", DayOfWeek.Monday),
            ("salı", DayOfWeek.Tuesday), ("sali", DayOfWeek.Tuesday),
            ("çarşamba", DayOfWeek.Wednesday), ("carsamba", DayOfWeek.Wednesday),
            ("perşembe", DayOfWeek.Thursday), ("persembe", DayOfWeek.Thursday),
            ("cuma", DayOfWeek.Friday),
            ("cumartesi", DayOfWeek.Saturday),
            ("pazar", DayOfWeek.Sunday)
        ];
        foreach (var (word, dow) in days)
        {
            var dm = System.Text.RegularExpressions.Regex.Match(lower, $@"\b(?:bu\s+|gelecek\s+)?{word}(?:'?(?:ye|ya|da|de|ta|te|si|sı))?\b");
            if (dm.Success)
            {
                int diff = ((int)dow - (int)today.DayOfWeek + 7) % 7;
                if (diff == 0) diff = 7;
                date = today.AddDays(diff);
                remaining = raw.Remove(dm.Index, dm.Length);
                return true;
            }
        }

        return false;
    }

    private static string NormalizeClock(string raw)
    {
        string s = raw.Replace('.', ':');
        var parts = s.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m) && h >= 0 && h <= 23 && m >= 0 && m <= 59)
            return $"{h:00}:{m:00}";
        return raw;
    }

    private static string NormalizeCourseCodes(string text)
    {
        // Uppercase course codes like "ee 201", "hist 101", "libe 140", "cmpe113", "math 203", "phys 102"
        return System.Text.RegularExpressions.Regex.Replace(
            text,
            @"\b([a-zA-Z]{2,5})\s?(\d{3})\b",
            m => $"{m.Groups[1].Value.ToUpperInvariant()} {m.Groups[2].Value}");
    }

    private static string FormatLocalTaskTitle(string cleaned)
    {
        string s = NormalizeCourseCodes(cleaned);

        // Fix common exam casing typos like "finaLİ" -> "Finali", "final" -> "Finali", "vize" -> "Vizesi"
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\bfinal[iıİI]?\b", "Finali", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\bvize(?:si)?\b", "Vizesi", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\bquiz\b", "Quiz", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\bmidterm\b", "Midterm", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\blab\b", "Lab", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\bödev\b|\bodev\b", "Ödev", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\bproje\b", "Proje", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // Uppercase standalone known department acronyms (CMPE, EE, PHYS, MATH, HIST, LIBE, ENG, TUR)
        s = System.Text.RegularExpressions.Regex.Replace(
            s,
            @"\b(cmpe|ee|phys|math|mat|hist|libe|eng|tur|cs|me|ie|ce)\b",
            m => m.Value.ToUpperInvariant(),
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        if (s.Length > 0 && char.IsLower(s[0]))
            s = char.ToUpper(s[0], TrCulture) + s[1..];

        return SanitizeActionTitle(s);
    }

    /// <summary>
    /// Resolves an AI-provided date safely; accepts ISO/Turkish formats and falls back to deterministic
    /// Turkish date extraction from the user's message with cross-year future rollover.
    /// </summary>
    public static DateOnly ResolveActionDate(string? rawDate, DateOnly today, string? userPromptFallback = null)
    {
        bool promptHasExplicitDate = TryExtractTurkishDateFromText(userPromptFallback, today, out DateOnly promptDate, out bool promptHadYear);

        if (TryParseFlexibleDate(rawDate, today, out DateOnly parsed, out bool rawHadYear))
        {
            // If user wrote e.g. "9 ocak hist 101 final" without a year, and the model either fell back to today
            // or returned the past year (2026-01-09 instead of 2027-01-09), trust the deterministic Turkish date!
            if (promptHasExplicitDate && !promptHadYear)
            {
                if (parsed == today && promptDate != today)
                    return promptDate;
                if (parsed < today && parsed.Month == promptDate.Month && parsed.Day == promptDate.Day)
                    return promptDate;
            }
            if (!rawHadYear && parsed < today)
                return parsed.AddYears(1);
            return parsed;
        }

        if (promptHasExplicitDate)
            return promptDate;

        return today;
    }

    public static bool TryParseFlexibleDate(string? rawDate, DateOnly today, out DateOnly result, out bool hadExplicitYear)
    {
        result = today;
        hadExplicitYear = false;
        if (string.IsNullOrWhiteSpace(rawDate)) return false;

        string s = rawDate.Trim();
        if (s.Length >= 10 && s[4] == '-' && s[7] == '-' &&
            DateOnly.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
        {
            hadExplicitYear = true;
            return true;
        }

        string[] formats = ["yyyy-M-d", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy/MM/dd"];
        if (DateOnly.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
        {
            hadExplicitYear = true;
            return true;
        }

        return TryExtractTurkishDateFromText(s, today, out result, out hadExplicitYear);
    }

    private static readonly (string Token, int Month)[] TurkishMonths =
    [
        ("ocak", 1),
        ("şubat", 2), ("subat", 2),
        ("mart", 3),
        ("nisan", 4),
        ("mayıs", 5), ("mayis", 5),
        ("haziran", 6),
        ("temmuz", 7),
        ("ağustos", 8), ("agustos", 8),
        ("eylül", 9), ("eylul", 9),
        ("ekim", 10),
        ("kasım", 11), ("kasim", 11),
        ("aralık", 12), ("aralik", 12)
    ];

    public static bool TryExtractTurkishDateFromText(string? text, DateOnly today, out DateOnly result, out bool hadExplicitYear)
    {
        result = today;
        hadExplicitYear = false;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string lower = text.ToLower(TrCulture);

        // 1. Explicit "9 ocak", "09 ocak 2027", "11 ocak'ta", "4 şubat"
        foreach (var (token, month) in TurkishMonths)
        {
            var m = System.Text.RegularExpressions.Regex.Match(
                lower,
                $@"(?<!\d)(\d{{1,2}})\s+{System.Text.RegularExpressions.Regex.Escape(token)}(?:'?[a-zçğıöşü]*)?(?:\s+(20\d{{2}}))?(?![a-zçğıöşü])");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int day) && day >= 1 && day <= 31)
            {
                int year;
                if (m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out int explicitYear))
                {
                    year = explicitYear;
                    hadExplicitYear = true;
                }
                else
                {
                    year = today.Year;
                    int clampedDay = Math.Min(day, DateTime.DaysInMonth(year, month));
                    var candidate = new DateOnly(year, month, clampedDay);
                    if (candidate < today)
                        year++;
                }

                int maxDay = DateTime.DaysInMonth(year, month);
                if (day <= maxDay)
                {
                    result = new DateOnly(year, month, day);
                    return true;
                }
            }
        }

        // 2. Numeric dd.MM(.yyyy) or dd/MM(/yyyy)
        var numMatch = System.Text.RegularExpressions.Regex.Match(lower, @"(?<!\d)(\d{1,2})[./](\d{1,2})(?:[./](20\d{2}))?(?!\d)");
        if (numMatch.Success &&
            int.TryParse(numMatch.Groups[1].Value, out int nDay) &&
            int.TryParse(numMatch.Groups[2].Value, out int nMonth) &&
            nMonth >= 1 && nMonth <= 12 && nDay >= 1 && nDay <= 31)
        {
            int year;
            if (numMatch.Groups[3].Success && int.TryParse(numMatch.Groups[3].Value, out int y))
            {
                year = y;
                hadExplicitYear = true;
            }
            else
            {
                year = today.Year;
                int clamped = Math.Min(nDay, DateTime.DaysInMonth(year, nMonth));
                if (new DateOnly(year, nMonth, clamped) < today)
                    year++;
            }

            if (nDay <= DateTime.DaysInMonth(year, nMonth))
            {
                result = new DateOnly(year, nMonth, nDay);
                return true;
            }
        }

        // 3. Relative Turkish keywords
        if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\böbür\s+gün\b|\bobur\s+gun\b"))
        {
            result = today.AddDays(2);
            return true;
        }
        if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\byarın\b|\byarin\b"))
        {
            result = today.AddDays(1);
            return true;
        }

        return false;
    }

    public static string SanitizeActionTitle(string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle)) return string.Empty;

        string s = rawTitle.Replace('\r', ' ').Replace('\n', ' ').Trim();

        // If a lite model accidentally leaked self-talk like "... title='HIST 101 Finali' oldu :)"
        var quotedTitle = System.Text.RegularExpressions.Regex.Match(s, @"title\s*=\s*['""]([^'""]{2,70})['""]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (quotedTitle.Success)
            s = quotedTitle.Groups[1].Value.Trim();

        int arrowIdx = s.IndexOf("->", StringComparison.Ordinal);
        if (arrowIdx > 2)
            s = s[..arrowIdx].Trim();

        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s{2,}", " ").Trim();
        if (s.Length > 72)
            s = s[..72].TrimEnd();
        return s;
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
        Action<int, string>? onStartPomodoro = null,
        string? userPromptFallback = null)
    {
        string type = (action.Type ?? "none").Trim().ToLowerInvariant();
        if (type == "none") return null;

        switch (type)
        {
            case "add_task":
            {
                string title = SanitizeActionTitle(action.Title);
                if (string.IsNullOrWhiteSpace(title)) return null;

                DateOnly targetDate = ResolveActionDate(action.Date, today, userPromptFallback);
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
                string title = SanitizeActionTitle(action.Title);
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

                DateOnly targetDate = ResolveActionDate(action.Date, today, userPromptFallback);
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
