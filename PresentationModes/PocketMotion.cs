using System.Diagnostics;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Services;

namespace ClassSidePocket.PresentationModes;

/// <summary>与 AIIsland 的 WindowsMotion 对齐。只读取宿主的动画偏好，无需加载 AIIsland。</summary>
public static class PocketMotion
{
    public const int FadeMs = 83;
    public const int FastMs = 167;
    public const int NormalMs = 250;
    public const int SlowMs = 333;
    public const int Rise = 16;
    public const int Slide = 32;
    public static int Level => IThemeService.IsTransientDisabled ? 0 : Math.Clamp(IThemeService.AnimationLevel, 0, 2);
    public static bool Enabled => Level > 0;
    public static bool SettingsIntro => Level == 2;
    public static TimeSpan FadeDuration => TimeSpan.FromMilliseconds(Enabled ? FadeMs : 0);
    public static TimeSpan FastDuration => TimeSpan.FromMilliseconds(Enabled ? FastMs : 0);
    public static TimeSpan NormalDuration => TimeSpan.FromMilliseconds(Enabled ? NormalMs : 0);
    public static TimeSpan SlowDuration => TimeSpan.FromMilliseconds(Enabled ? SlowMs : 0);
    public static SplineEasing Entrance { get; } = new() { X1 = 0, Y1 = 0, X2 = 0, Y2 = 1 };
    public static SplineEasing Reposition { get; } = new() { X1 = .55, Y1 = .55, X2 = 0, Y2 = 1 };
    public static double Progress(double elapsedMs, double durationMs) =>
        !Enabled || durationMs <= 0 ? 1 : Math.Clamp(elapsedMs / durationMs, 0, 1);
}

// 只作用于插件自己的内容容器，避免改动宿主导航、窗口拖动或系统键盘避让的变换。
internal sealed class PageMotion
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly TranslateTransform _offset = new();
    private Control? _target;
    private long _started;
    private int _direction;

    public PageMotion() => _timer.Tick += (_, _) => Draw(Stopwatch.GetElapsedTime(_started).TotalMilliseconds);

    public void Enter(Control content, int direction = 0)
    {
        Finish();
        if (!PocketMotion.Enabled || content.RenderTransform != null) return;
        _direction = direction;
        _target = content;
        _started = Stopwatch.GetTimestamp();
        content.RenderTransform = _offset;
        Draw(0);
        _timer.Start();
    }

    private void Draw(double elapsed)
    {
        var t = PocketMotion.Progress(elapsed, PocketMotion.NormalMs);
        if (_target == null || t >= 1)
        {
            Finish();
            return;
        }
        var remaining = 1 - PocketMotion.Entrance.Ease(t);
        _target.Opacity = PocketMotion.Progress(elapsed, PocketMotion.FadeMs);
        _offset.X = _direction * PocketMotion.Slide * remaining;
        _offset.Y = _direction == 0 ? PocketMotion.Rise * remaining : 0;
    }

    public void Finish()
    {
        _timer.Stop();
        if (_target == null) return;
        _target.Opacity = 1;
        _target.RenderTransform = null;
        _target = null;
    }
}
