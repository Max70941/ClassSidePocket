
using Avalonia.Controls;
using ClassSidePocket.Cards;
using ClassSidePocket.Models;
using ClassSidePocket.Messaging;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 呈现模式挂在窗口上时依赖的最小宿主面。窗口实现这个接口；
/// 未来滑动 / 多窗口模式也通过它对接，不直接依赖 PocketWindow 类型。
/// </summary>
public interface IPresentationHost
{
    /// <summary>卡片内容的挂载点。</summary>
    ContentControl CardHost { get; }

    /// <summary>普通选择模式的切换下拉框。</summary>
    ComboBox ModeCombo { get; }

    /// <summary>滑动模式的「上一张」按钮（«，内容区左缘；由滑动模式控制显隐）。</summary>
    Control SwipePrevButton { get; }

    /// <summary>滑动模式的「下一张」按钮（»，内容区右缘；由滑动模式控制显隐）。</summary>
    Control SwipeNextButton { get; }

    PocketSettings Settings { get; }

    PocketBus Bus { get; }

    /// <summary>把设置写盘。</summary>
    void SaveSettings();

    /// <summary>设置底部状态栏文字。</summary>
    void SetStatus(string text);

    /// <summary>
    /// 卡片切换完成后窗口要做的收尾：按卡片偏好套用尺寸、更新通知条可见性、
    /// 更新动画计时器启停。
    /// </summary>
    void OnCardShown(ICard card);

    /// <summary>当前是否处于收起态（收起时不套用展开尺寸）。</summary>
    bool IsCollapsed { get; }
}
