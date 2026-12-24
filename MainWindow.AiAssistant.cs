using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RotaElo.Services;

namespace RotaElo;

public partial class MainWindow
{
    private const string TabAiId = "__ai__";

    private readonly AiAssistantService _aiAssistant = new();
    private readonly List<AiChatTurn> _aiChatHistory = [];
    private bool _aiBusy;
    private DateTime _aiLastRequestUtc = DateTime.MinValue;
    private bool _aiInitialized;

    private void SidebarNavAi_Click(object sender, RoutedEventArgs e)
    {
        _activeTopTabId = TabAiId;
        RefreshAll();
        AiChatInputBox?.Focus();
    }

    private void RenderAiAssistantView()
    {
        var secrets = _secretStore.Load();
        var provider = AiAssistantService.ResolveProvider(_data.MailSettings, secrets);
        bool localOn = _data.MailSettings?.EnableLocalFastPath ?? true;

        if (AiModelBadgeText != null)
        {
            AiModelBadgeText.Text = localOn
                ? $"⚡ Yerel Motor (0 token) + {provider.DisplayName} ({provider.ModelId})"
                : $"{provider.DisplayName} ({provider.ModelId}) · Kısıtlı Mod";
        }

        bool hasKey = !string.IsNullOrWhiteSpace(provider.ApiKey);
        if (AiKeyWarningBanner != null)
            AiKeyWarningBanner.Visibility = (!hasKey && !localOn) ? Visibility.Visible : Visibility.Collapsed;

        if (!_aiInitialized)
        {
            _aiInitialized = true;
            string intro = localOn
                ? "Merhaba! Hibrit RotaElo Asistanı hazırım. Rutin sınav/ödev/Pomodoro/öz kontrol komutları ⚡ Yerel Motor ile 0 ms'de (0 token) işlenir; serbest/karmaşık sorular bulut AI'ya gider.\nÖrn: \"9 ocak hist 101 final\" · \"45 dk EE 201 Pomodoro başlat\""
                : "Merhaba! Ben RotaElo'nun kısıtlı planlama asistanıyım. Takvimine sınav/ödev/etkinlik ekleyebilir, alışkanlık/limit işleyebilir, Pomodoro başlatabilir veya yakın programını özetleyebilirim.";
            AppendAssistantMessage(intro, executedActions: null, animate: false);
        }
    }

    private void AiOpenSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenSettingsModal(openMailTab: true);
    }

    private void AiClearChat_Click(object sender, RoutedEventArgs e)
    {
        _aiChatHistory.Clear();
        AiMessagesPanel.Children.Clear();
        _aiInitialized = false;
        RenderAiAssistantView();
    }

    private void AiQuickPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string prompt && !string.IsNullOrWhiteSpace(prompt))
        {
            AiChatInputBox.Text = prompt;
            _ = SendAiPromptAsync();
        }
    }

    private void AiSendButton_Click(object sender, RoutedEventArgs e)
    {
        _ = SendAiPromptAsync();
    }

    private void AiChatInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            _ = SendAiPromptAsync();
        }
    }

    private async Task SendAiPromptAsync()
    {
        if (_aiBusy) return;

        string prompt = (AiChatInputBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(prompt)) return;

        var secrets = _secretStore.Load();
        bool localOn = _data.MailSettings?.EnableLocalFastPath ?? true;
        bool willHandleLocally = localOn && AiAssistantService.TryHandleLocally(prompt, _data, _pomodoro, _today) != null;

        // Only enforce cloud API RPM debounce when a cloud call is actually needed (local commands run at 0 ms!)
        if (!willHandleLocally && (DateTime.UtcNow - _aiLastRequestUtc).TotalMilliseconds < 1500)
        {
            AiStatusHintText.Text = "Bulut API kotasını korumak için 1 saniye bekle...";
            return;
        }

        _aiBusy = true;
        if (!willHandleLocally) _aiLastRequestUtc = DateTime.UtcNow;
        AiChatInputBox.Text = string.Empty;
        AiSendButton.IsEnabled = false;
        AiStatusHintText.Text = willHandleLocally ? "⚡ Yerel motor işliyor..." : "Bulut AI düşünüyor...";

        AppendUserMessage(prompt);
        Border? thinkingBubble = willHandleLocally ? null : AppendThinkingBubble();

        try
        {
            var response = await _aiAssistant.SendMessageAsync(
                prompt,
                _aiChatHistory,
                _data,
                _pomodoro,
                secrets,
                _today);

            if (thinkingBubble != null)
                AiMessagesPanel.Children.Remove(thinkingBubble);

            var executed = new List<ExecutedAiAction>();
            bool dataMutated = false;
            bool openedPomodoro = false;

            foreach (var act in response.Actions)
            {
                var res = AiAssistantService.ExecuteAction(
                    act,
                    _data,
                    _pomodoro,
                    _today,
                    onStartPomodoro: (mins, label) =>
                    {
                        _pomodoroTimer?.Stop();
                        _pomodoro.ApplyPreset(mins, _pomodoro.BreakMinutes);
                        _pomodoro.SessionLabel = label;
                        _pomodoro.Start();
                        _pomodoroTimer?.Start();
                        openedPomodoro = true;
                    },
                    userPromptFallback: prompt);

                if (res != null)
                {
                    executed.Add(res);
                    dataMutated = true;
                }
            }

            if (dataMutated)
            {
                _storage.Save(_data);
                RefreshAll(checkLevelUp: true);
                if (openedPomodoro)
                {
                    UpdatePomodoroUi();
                    SyncPomodoroSettingsInputs();
                }
            }

            _aiChatHistory.Add(new AiChatTurn { Role = "user", Text = prompt });
            _aiChatHistory.Add(new AiChatTurn { Role = "model", Text = response.Reply });
            while (_aiChatHistory.Count > 12)
                _aiChatHistory.RemoveAt(0);

            AppendAssistantMessage(
                string.IsNullOrWhiteSpace(response.Reply) ? "İşlem tamamlandı." : response.Reply,
                executed,
                animate: true);

            string engineTag = response.HandledLocally
                ? "⚡ Yerel Motor (0 token · 0 ms)"
                : $"☁ {response.UsedModelId ?? "Bulut AI"}";
            AiStatusHintText.Text = executed.Count > 0
                ? $"✓ {executed.Count} işlem uygulandı · {engineTag} · Takvim, iPhone PWA ve ESP-32S senkronlandı"
                : $"Hazır · {engineTag}";
        }
        catch (Exception ex)
        {
            if (thinkingBubble != null)
                AiMessagesPanel.Children.Remove(thinkingBubble);
            AppendAssistantMessage($"⚠ {ex.Message}", executedActions: null, animate: true, isError: true);
            AiStatusHintText.Text = "İstek tamamlanamadı.";
        }
        finally
        {
            _aiBusy = false;
            AiSendButton.IsEnabled = true;
            AiChatInputBox.Focus();
            AiMessagesScroll?.ScrollToEnd();
        }
    }

    private void AppendUserMessage(string text)
    {
        var bubble = new Border
        {
            Background = ResBrush("PrimaryBtnBgBrush"),
            CornerRadius = new CornerRadius(13, 13, 4, 13),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(64, 4, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 520
        };

        bubble.Child = new TextBlock
        {
            Text = text,
            Foreground = Brushes.White,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };

        AiMessagesPanel.Children.Add(bubble);
        AnimateBubbleIn(bubble);
        AiMessagesScroll?.ScrollToEnd();
    }

    private Border AppendThinkingBubble()
    {
        var bubble = new Border
        {
            Background = ResBrush("SubtleSurfaceBrush"),
            BorderBrush = ResBrush("BorderBrushSoft"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13, 13, 13, 4),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 4, 64, 6),
            HorizontalAlignment = HorizontalAlignment.Left
        };

        bubble.Child = new TextBlock
        {
            Text = "Analiz ediliyor…",
            Foreground = ResBrush("TextSecondaryBrush"),
            FontSize = 12,
            FontStyle = FontStyles.Italic
        };

        AiMessagesPanel.Children.Add(bubble);
        AnimateBubbleIn(bubble);
        AiMessagesScroll?.ScrollToEnd();
        return bubble;
    }

    private void AppendAssistantMessage(
        string text,
        IReadOnlyList<ExecutedAiAction>? executedActions,
        bool animate,
        bool isError = false)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = isError ? ResBrush("DangerTextBrush") : ResBrush("TextPrimaryBrush"),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18.5
        });

        if (executedActions != null && executedActions.Count > 0)
        {
            foreach (var act in executedActions)
            {
                Color accent = ParseHexColor(act.AccentHex);
                var card = new Border
                {
                    Background = ResBrush("PanelBgBrush"),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(120, accent.R, accent.G, accent.B)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 8, 0, 0)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var titleTb = new TextBlock
                {
                    Text = $"✓ {act.Summary}",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ResBrush("TextPrimaryBrush"),
                    TextWrapping = TextWrapping.Wrap
                };
                var detailTb = new TextBlock
                {
                    Text = act.Detail,
                    FontSize = 11,
                    Foreground = ResBrush("TextSecondaryBrush"),
                    Margin = new Thickness(0, 2, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                };
                info.Children.Add(titleTb);
                info.Children.Add(detailTb);
                Grid.SetColumn(info, 0);
                grid.Children.Add(info);

                if (act.UndoCallback != null)
                {
                    var undoBtn = new Button
                    {
                        Style = (Style)FindResource("GhostButtonStyle"),
                        Content = "Geri Al",
                        FontSize = 11,
                        Padding = new Thickness(9, 4, 9, 4),
                        Margin = new Thickness(10, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    bool undone = false;
                    undoBtn.Click += (_, _) =>
                    {
                        if (undone) return;
                        undone = true;
                        act.UndoCallback();
                        _storage.Save(_data);
                        RefreshAll();
                        undoBtn.Content = "Geri Alındı";
                        undoBtn.IsEnabled = false;
                        titleTb.TextDecorations = TextDecorations.Strikethrough;
                        titleTb.Foreground = ResBrush("TextMutedBrush");
                        AiStatusHintText.Text = "İşlem geri alındı ve senkronlandı.";
                    };
                    Grid.SetColumn(undoBtn, 1);
                    grid.Children.Add(undoBtn);
                }

                card.Child = grid;
                stack.Children.Add(card);
            }
        }

        var bubble = new Border
        {
            Background = isError ? ResBrush("DangerSoftBgBrush") : ResBrush("SubtleSurfaceBrush"),
            BorderBrush = isError ? ResBrush("DangerSoftBorderBrush") : ResBrush("BorderBrushSoft"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13, 13, 13, 4),
            Padding = new Thickness(13, 9, 13, 9),
            Margin = new Thickness(0, 4, 48, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 600,
            Child = stack
        };

        AiMessagesPanel.Children.Add(bubble);
        if (animate) AnimateBubbleIn(bubble);
        AiMessagesScroll?.ScrollToEnd();
    }

    private void AnimateBubbleIn(UIElement el)
    {
        var tr = new TranslateTransform(0, 8);
        el.RenderTransform = tr;
        el.Opacity = 0;
        var ease = SmoothOutEase;
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
        tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }
}
