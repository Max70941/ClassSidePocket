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
    Bottom = 2,

    /// <summary>
    /// 跟随主窗口（0.10.9-dev 新增默认档）：镜像 ClassIsland 主窗口的层级设置
    /// （宿主 Settings.WindowLayer：0 置底 / 1 置顶）。宿主置底插件就跟着置底、
    /// 宿主置顶就置顶——不再“永远顶层”压在课件和主界面之上。
    /// 只读宿主设置字段，不镜像通知时的临时置顶（ExplicitShowed）。
    /// </summary>
    FollowHost = 3
}
