using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RotaElo;

/// <summary>
/// Google Antigravity + 6-Layer Deep-Navy Cloudflare WARP Motion Engine.
/// Uses ExponentialEase (exponent 5) & choreographed keyframe liquid-stretch physics at 60fps.
/// Zero idle CPU when paused/inactive.
/// </summary>
public partial class MainWindow
{
    private const double WarpThumbRestWidth = 46.0;
    private const double WarpThumbPressWidth = 58.0;
    private const double WarpThumbFlightWidth = 66.0;
    private const double WarpThumbOnX = 83.0; // Track 144 - 3 border - 12 margin - 46 thumb = 83

    private string _lastAnimatedTabId = string.Empty;
    private bool _isWarpHaloRunning;
    private bool? _lastWarpThumbOn;

    private static ExponentialEase SmoothOutEase => new() { EasingMode = EasingMode.EaseOut, Exponent = 5.0 };

    private void AnimateViewReveal(UIElement? element, double slideY = 12, int durationMs = 260)
    {
        if (element == null) return;

        var ease = SmoothOutEase;
        var duration = TimeSpan.FromMilliseconds(durationMs);

        var translate = new TranslateTransform(0, slideY);
        element.RenderTransform = translate;
        element.Opacity = 0;

        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = ease
        });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(slideY, 0, duration)
        {
            EasingFunction = ease
        });
    }

    private void AnimateOverlayOpen(Grid? overlay)
    {
        if (overlay == null) return;

        overlay.Visibility = Visibility.Visible;

        overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(210))
        {
            EasingFunction = SmoothOutEase
        });

        if (overlay.Children.Count > 0 && overlay.Children[0] is FrameworkElement card)
        {
            var scale = new ScaleTransform(0.955, 0.955);
            var translate = new TranslateTransform(0, 16);
            var group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(translate);

            card.RenderTransformOrigin = new Point(0.5, 0.5);
            card.RenderTransform = group;

            var cardEase = SmoothOutEase;
            var cardDur = TimeSpan.FromMilliseconds(290);

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.955, 1.0, cardDur) { EasingFunction = cardEase });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.955, 1.0, cardDur) { EasingFunction = cardEase });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, cardDur) { EasingFunction = cardEase });
        }
    }

    // ==================== LAYER 1: PRE-TENSION LIQUID SQUASH ON PRESS ====================

    private void PomodoroWarp_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (PomodoroWarpThumb == null || PomodoroWarpThumbTransform == null) return;

        var dur = TimeSpan.FromMilliseconds(110);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PomodoroWarpThumb.BeginAnimation(WidthProperty, new DoubleAnimation(WarpThumbPressWidth, dur) { EasingFunction = ease });

        // If ON (resting at right wall), keep right edge anchored while stretching leftwards!
        if (_pomodoro.IsRunning)
        {
            double delta = WarpThumbPressWidth - WarpThumbRestWidth;
            PomodoroWarpThumbTransform.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(WarpThumbOnX - delta, dur) { EasingFunction = ease });
        }
    }

    private void PomodoroWarp_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        // Click event immediately follows and triggers full flight; only restore if click doesn't toggle.
    }

    private void PomodoroWarp_MouseLeave(object sender, MouseEventArgs e)
    {
        if (PomodoroWarpThumb == null || PomodoroWarpThumbTransform == null) return;
        if (Mouse.LeftButton != MouseButtonState.Pressed) return;

        var dur = TimeSpan.FromMilliseconds(160);
        var ease = SmoothOutEase;
        PomodoroWarpThumb.BeginAnimation(WidthProperty, new DoubleAnimation(WarpThumbRestWidth, dur) { EasingFunction = ease });
        PomodoroWarpThumbTransform.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(_pomodoro.IsRunning ? WarpThumbOnX : 0.0, dur) { EasingFunction = ease });
    }

    // ==================== LAYERS 2–6: DEEP-NAVY WARP CHOREOGRAPHY ====================

    private void TriggerWarpSonarRipples(bool isFocus)
    {
        if (PomodoroWarpRipple1 == null || PomodoroWarpRipple2 == null) return;

        Brush ringBrush = isFocus
            ? new SolidColorBrush(Color.FromRgb(96, 165, 250))
            : new SolidColorBrush(Color.FromRgb(74, 222, 128));
        PomodoroWarpRipple1.BorderBrush = ringBrush;
        PomodoroWarpRipple2.BorderBrush = isFocus
            ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
            : new SolidColorBrush(Color.FromRgb(34, 197, 94));

        void FireRing(Border ring, ScaleTransform scale, double maxScale, int delayMs, int durMs, double startOpacity)
        {
            var delay = TimeSpan.FromMilliseconds(delayMs);
            var dur = TimeSpan.FromMilliseconds(durMs);
            var ease = SmoothOutEase;

            var opAnim = new DoubleAnimation(startOpacity, 0.0, dur) { BeginTime = delay, EasingFunction = ease };
            var sxAnim = new DoubleAnimation(0.94, maxScale, dur) { BeginTime = delay, EasingFunction = ease };
            var syAnim = new DoubleAnimation(0.94, maxScale, dur) { BeginTime = delay, EasingFunction = ease };

            ring.BeginAnimation(OpacityProperty, opAnim);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
        }

        FireRing(PomodoroWarpRipple1, PomodoroWarpRipple1Scale, 1.48, delayMs: 0, durMs: 760, startOpacity: 0.72);
        FireRing(PomodoroWarpRipple2, PomodoroWarpRipple2Scale, 1.38, delayMs: 165, durMs: 820, startOpacity: 0.52);
    }

    private void UpdateWarpPomodoroHalo(bool isRunning, bool isFocus)
    {
        bool stateChanged = _lastWarpThumbOn != isRunning;
        bool isInitialSync = _lastWarpThumbOn == null;

        // 1) Liquid-Stretch Glide + Elastic Micro-Settle (Layer 2) + Morphing Core Ring (Layer 5)
        if (PomodoroWarpThumb != null && PomodoroWarpThumbTransform != null)
        {
            double targetX = isRunning ? WarpThumbOnX : 0.0;

            if (isInitialSync)
            {
                _lastWarpThumbOn = isRunning;
                PomodoroWarpThumb.BeginAnimation(WidthProperty, null);
                PomodoroWarpThumb.Width = WarpThumbRestWidth;
                PomodoroWarpThumbTransform.BeginAnimation(TranslateTransform.XProperty, null);
                PomodoroWarpThumbTransform.X = targetX;
            }
            else if (stateChanged)
            {
                _lastWarpThumbOn = isRunning;

                // Keyframed liquid pill stretch mid-flight: 46 -> 66 -> 43 -> 46
                var widthAnim = new DoubleAnimationUsingKeyFrames();
                widthAnim.KeyFrames.Add(new EasingDoubleKeyFrame(WarpThumbFlightWidth, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                widthAnim.KeyFrames.Add(new EasingDoubleKeyFrame(43.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(290)),
                    new CubicEase { EasingMode = EasingMode.EaseInOut }));
                widthAnim.KeyFrames.Add(new EasingDoubleKeyFrame(WarpThumbRestWidth, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(410)),
                    SmoothOutEase));
                PomodoroWarpThumb.BeginAnimation(WidthProperty, widthAnim);

                // Smooth horizontal flight with subtle overshoot & elastic lock-in
                var xAnim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(390))
                {
                    EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.24 }
                };
                PomodoroWarpThumbTransform.BeginAnimation(TranslateTransform.XProperty, xAnim);

                // Rotate inner concentric thumb core 180deg cleanly
                if (PomodoroWarpCoreRotate != null)
                {
                    PomodoroWarpCoreRotate.BeginAnimation(RotateTransform.AngleProperty,
                        new DoubleAnimation(isRunning ? 180.0 : 0.0, TimeSpan.FromMilliseconds(420))
                        {
                            EasingFunction = SmoothOutEase
                        });
                }

                // Trigger dual staggered sonic ripple rings on ON! (Layer 3)
                if (isRunning)
                    TriggerWarpSonarRipples(isFocus);
            }
        }

        // Thumb core ring tint (Deep Navy when ON Focus, Emerald on Break, Slate when OFF)
        if (PomodoroWarpCoreRing != null && PomodoroWarpCoreDot != null)
        {
            Brush coreBrush = isRunning
                ? (isFocus
                    ? new SolidColorBrush(Color.FromRgb(29, 78, 216))
                    : new SolidColorBrush(Color.FromRgb(22, 163, 74)))
                : new SolidColorBrush(Color.FromRgb(100, 116, 139));
            PomodoroWarpCoreRing.Stroke = coreBrush;
            PomodoroWarpCoreDot.Fill = coreBrush;
        }

        // 2) Cross-Fading Liquid Deep-Navy Track Fill + Sweeping Diagonal Shimmer (Layer 4)
        if (PomodoroWarpActiveFill != null)
        {
            PomodoroWarpActiveFill.Background = isFocus
                ? ResBrush("WarpActiveGrad")
                : ResBrush("WarpBreakGrad");

            if (stateChanged || isInitialSync)
            {
                PomodoroWarpActiveFill.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(isRunning ? 1.0 : 0.0, TimeSpan.FromMilliseconds(isInitialSync ? 0 : 320))
                    {
                        EasingFunction = SmoothOutEase
                    });
            }
        }

        if (PomodoroWarpTrack != null)
        {
            PomodoroWarpTrack.BorderBrush = isRunning
                ? (isFocus
                    ? new SolidColorBrush(Color.FromArgb(140, 96, 165, 250))
                    : new SolidColorBrush(Color.FromArgb(140, 74, 222, 128)))
                : ResBrush("BorderBrushMain");
        }

        if (PomodoroWarpSwitchText != null)
        {
            PomodoroWarpSwitchText.Text = isRunning
                ? (isFocus ? "AKTİF" : "MOLA")
                : "BAŞLAT";
            PomodoroWarpSwitchText.Foreground = isRunning
                ? new SolidColorBrush(Color.FromRgb(224, 242, 254))
                : ResBrush("TextSecondaryBrush");
            PomodoroWarpSwitchText.HorizontalAlignment = isRunning
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Right;
            PomodoroWarpSwitchText.Margin = isRunning
                ? new Thickness(18, 0, 0, 0)
                : new Thickness(0, 0, 16, 0);
        }

        // 3) Dual Counter-Phased Deep-Navy Aurora + Sweeping Shimmer Loop (Layer 6)
        if (PomodoroWarpHalo == null) return;

        PomodoroWarpHalo.BorderBrush = isFocus
            ? new SolidColorBrush(Color.FromRgb(59, 130, 246))
            : ResBrush("SuccessBrush");

        if (PomodoroWarpGlowBg1 != null && PomodoroWarpGlowBg2 != null)
        {
            if (isFocus)
            {
                PomodoroWarpGlowBg1.Background = new RadialGradientBrush(
                    Color.FromArgb(62, 29, 78, 216),
                    Color.FromArgb(0, 10, 25, 59))
                {
                    Center = new Point(0.32, 0.20),
                    GradientOrigin = new Point(0.32, 0.20),
                    RadiusX = 0.72,
                    RadiusY = 0.78
                };
                PomodoroWarpGlowBg2.Background = new RadialGradientBrush(
                    Color.FromArgb(52, 15, 45, 117),
                    Color.FromArgb(0, 10, 25, 59))
                {
                    Center = new Point(0.72, 0.82),
                    GradientOrigin = new Point(0.72, 0.82),
                    RadiusX = 0.75,
                    RadiusY = 0.78
                };
            }
            else
            {
                PomodoroWarpGlowBg1.Background = new RadialGradientBrush(
                    Color.FromArgb(48, 22, 163, 74),
                    Color.FromArgb(0, 11, 46, 38))
                {
                    Center = new Point(0.35, 0.25),
                    GradientOrigin = new Point(0.35, 0.25),
                    RadiusX = 0.72,
                    RadiusY = 0.78
                };
                PomodoroWarpGlowBg2.Background = new RadialGradientBrush(
                    Color.FromArgb(38, 16, 185, 129),
                    Color.FromArgb(0, 11, 46, 38))
                {
                    Center = new Point(0.70, 0.80),
                    GradientOrigin = new Point(0.70, 0.80),
                    RadiusX = 0.75,
                    RadiusY = 0.78
                };
            }
        }

        if (isRunning && !_isWarpHaloRunning)
        {
            _isWarpHaloRunning = true;

            // Calm Lacivert border halo breathe
            PomodoroWarpHalo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.24, 0.78, TimeSpan.FromMilliseconds(2200))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });

            // Counter-phased aurora layers (3.1s & 4.3s -> living fluid depth!)
            PomodoroWarpGlowBg1?.BeginAnimation(OpacityProperty, new DoubleAnimation(0.40, 1.0, TimeSpan.FromMilliseconds(3100))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
            PomodoroWarpGlowBg2?.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, 0.30, TimeSpan.FromMilliseconds(4300))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });

            // Continuous silky diagonal shimmer sweep across the navy WARP capsule
            if (PomodoroWarpShimmer != null && PomodoroWarpShimmerX != null)
            {
                PomodoroWarpShimmer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.72, TimeSpan.FromMilliseconds(300)));
                PomodoroWarpShimmerX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-100, 220, TimeSpan.FromMilliseconds(2600))
                {
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
            }
        }
        else if (!isRunning && _isWarpHaloRunning)
        {
            _isWarpHaloRunning = false;
            var stopDur = TimeSpan.FromMilliseconds(260);
            PomodoroWarpHalo.BeginAnimation(OpacityProperty, new DoubleAnimation(0, stopDur));
            PomodoroWarpGlowBg1?.BeginAnimation(OpacityProperty, new DoubleAnimation(0, stopDur));
            PomodoroWarpGlowBg2?.BeginAnimation(OpacityProperty, new DoubleAnimation(0, stopDur));
            if (PomodoroWarpShimmer != null && PomodoroWarpShimmerX != null)
            {
                PomodoroWarpShimmer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, stopDur));
                PomodoroWarpShimmerX.BeginAnimation(TranslateTransform.XProperty, null);
            }
        }
    }
}
