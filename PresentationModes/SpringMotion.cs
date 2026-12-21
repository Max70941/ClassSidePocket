using System;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 窗口放大的动画参数（0.11.0.0-dev.1）：与 AIIsland 的 WindowsMotion 对齐，
/// 窗口尺寸用 333ms 的 Entrance 曲线（0,0,0,1），内容淡出 / 淡入用 83ms。
/// 无控件依赖的纯函数，可无头测试。
/// </summary>
public static class SpringMotion
{
    /// <summary>缩放动画时长（AIIsland 的 333ms 慢速档）。</summary>
    public static TimeSpan Duration => PocketMotion.SlowDuration;

    /// <summary>内容淡出 / 淡入时长（AIIsland 的 83ms 淡入淡出档）。</summary>
    public static TimeSpan FadeDuration => PocketMotion.FadeDuration;

    /// <summary>
    /// AIIsland Entrance 曲线：t ∈ [0,1] 单调加快到 1，无过冲。
    /// t=0 → 0，t=1 → 1。
    /// </summary>
    public static double Ease(double t) => PocketMotion.Entrance.Ease(Math.Clamp(t, 0, 1));
}
