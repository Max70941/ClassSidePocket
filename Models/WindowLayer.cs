namespace ClassSidePocket.Models;

/// <summary>
/// 窗口在屏幕上的层级。
/// </summary>
public enum WindowLayer
{
    /// <summary>普通窗口：会和其它窗口正常抢焦点。</summary>
    Normal = 0,

    /// <summary>置顶：始终显示在最前面（旧的默认行为）。</summary>
    Topmost = 1,

    /// <summary>置底：贴在桌面层，永远待在其他窗口下面。</summary>
    Bottom = 2
}
