using System;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 滑动切换的纯数学层（0.10.3-dev）：缓动曲线与手势判定。
/// 无 IO、无控件依赖，可无头渲染单独验证曲线与阈值。
/// </summary>
public static class SwipeMotion
{
    /// <summary>触发翻页的横向位移阈值（DIP）。</summary>
    public const double SwipeThreshold = 48;

    /// <summary>
    /// 触发翻页要求横向位移至少是纵向的这么多倍——给卡内竖向滚动让路
    /// （课表卡内容长，手指斜着滑不能误触发翻页）。
    /// </summary>
    public const double HorizontalBias = 1.2;

    /// <summary>滑入动画时长（与 AIIsland 页面进入的 250ms 对齐）。</summary>
    public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(PocketMotion.NormalMs);

    /// <summary>AIIsland 页面进入曲线（0,0,0,1）：起点快、收尾慢，t ∈ [0,1]。</summary>
    public static double Ease(double t) => PocketMotion.Entrance.Ease(Math.Clamp(t, 0, 1));

    /// <summary>
    /// 手势判定：横向位移过阈值且明显占优才算翻页。
    /// 返回 +1 = 下一张（手指向左滑，内容左移），-1 = 上一张，0 = 未触发。
    /// </summary>
    public static int JudgeSwipe(double dx, double dy)
        => Math.Abs(dx) >= SwipeThreshold && Math.Abs(dx) > Math.Abs(dy) * HorizontalBias
            ? (dx < 0 ? 1 : -1)
            : 0;

    /// <summary>滚轮方向 → 翻页方向：向下滚 = 下一张，向上滚 = 上一张。</summary>
    public static int JudgeWheel(double deltaY)
        => deltaY < 0 ? 1 : deltaY > 0 ? -1 : 0;

    /// <summary>
    /// 滑入起始偏移：下一张从右侧滑入（+width），上一张从左侧滑入（−width）。
    /// </summary>
    public static double StartOffset(int direction, double width)
        => direction >= 0 ? Math.Abs(width) : -Math.Abs(width);

    /// <summary>层级渐变的起始缩放（0.10.4-dev）：新卡从 94% 大小浮起到 100%。</summary>
    public const double GradientStartScale = 0.94;

    /// <summary>层级渐变的起始透明度：新卡从 55% 透明度淡入到 100%。</summary>
    public const double GradientStartOpacity = 0.55;

    /// <summary>
    /// 层级渐变插值（0.10.4-dev）：progress=0 返回起始值，progress=1 返回目标值。
    /// 缩放与透明度共用同一缓出曲线（<see cref="Ease"/>），与平移同帧收敛。
    /// </summary>
    public static double Gradient(double progress, double start, double target)
        => start + (target - start) * Ease(progress);
}
