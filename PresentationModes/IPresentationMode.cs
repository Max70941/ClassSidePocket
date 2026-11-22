using Avalonia.Controls;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 呈现模式的抽象。0.10-dev 提供三种：
/// <list type="bullet">
/// <item><c>normal</c> — 普通卡片选择（下拉框切换），行为与 0.9.6 等价，已实现；</item>
/// <item><c>swipe</c> — 单窗口滑动切换卡片（上下 / 左右滑改变卡片大小与层级），预留；</item>
/// <item><c>multi</c> — 每张卡片一个独立窗口，预留（每卡一 HWND 会正面撞上全部 Win32 坑，明确不实现）。</item>
/// </list>
/// 框架与接口在此预留，只有 normal 被激活；切换到未实现模式会被守住并回落。
/// </summary>
public interface IPresentationMode
{
    /// <summary>模式 key，持久化在 PocketSettings.PresentationModeKey 里。</summary>
    string Key { get; }

    /// <summary>设置页下拉框里显示的名字。</summary>
    string DisplayName { get; }

    /// <summary>是否已实现可用（swipe / multi 在 0.10-dev 为 false）。</summary>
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
