using System;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 窗口放大的弹簧缓动（0.11.0.0-dev.1）：ease-out-back 曲线，
/// 终点前轻微过冲再回落，视觉上就是「弹一下」。
/// 无控件依赖的纯函数，可无头测试。
/// </summary>
public static class SpringMotion
{
    /// <summary>缩放动画时长。</summary>
    public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(420);

    /// <summary>内容淡出 / 淡入时长。</summary>
    public static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(120);

    /// <summary>
    /// ease-out-back：t ∈ [0,1] → 进度（中途会略超 1，形成过冲回弹）。
    /// t=0 → 0，t=1 → 1。
    /// </summary>
    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        const double c1 = 1.70158;
        const double c3 = c1 + 1;
        return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
    }
}
