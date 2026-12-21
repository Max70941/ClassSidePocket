using Avalonia.Controls;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 普通选择、滑动卡包、独立窗口和右侧边栏共用的卡片生命周期。
/// </summary>
public interface IPresentationMode
{
    /// <summary>模式 key，持久化在 PocketSettings.PresentationModeKey 里。</summary>
    string Key { get; }

    /// <summary>设置页下拉框里显示的名字。</summary>
    string DisplayName { get; }

    /// <summary>是否已实现可用。</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// 挂到窗口上：构建切换 UI、恢复上次选中的卡片。窗口 OnLoaded 调用。
    /// </summary>
    void Attach();

    /// <summary>窗口关闭时解绑（退订事件、停计时器）。</summary>
    void Detach();

    /// <summary>切换到指定卡片。</summary>
    void ShowCard(string cardId);

    /// <summary>当前激活的卡片 id；没有激活时为 null。</summary>
    string? CurrentCardId { get; }

    /// <summary>功能开关变化后刷新锁图标 / 可选列表。</summary>
    void RefreshLocks();

    /// <summary>构建模式下拉框 / 切换器的内容（由窗口 AXAML 提供容器）。</summary>
    void BuildSwitcher(ComboBox combo);
}
