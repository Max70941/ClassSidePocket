namespace ClassSidePocket.Shell.Position;

/// <summary>
/// 上课收边控制器（PocketWindow 实现，DisplayPolicyService 调用）。
/// 收边 = 上课期间把整窗滑出屏幕右缘、只留一条把手，下课 / 放学 / 悬停拉回时还原。
/// </summary>
public interface IDockController
{
    /// <summary>是否处于收边态（含动画进行中）。</summary>
    bool IsDocked { get; }

    /// <summary>收边（上课触发）：滑到右缘只留把手。已在收边态则无动作。</summary>
    void DockToEdge();

    /// <summary>解除收边，恢复收边前位置。<paramref name="instant"/> = true 跳过动画（托盘隐藏等场景）。</summary>
    void Undock(bool instant = false);
}
