using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;
using ClassSidePocket.Shell.Geometry;

namespace ClassSidePocket.Shell.Layer;

/// <summary>
/// 窗口层级：置底不再是“压到所有窗口的最底下”（那样会扰动桌面图标和任务栏，
/// 表现为周期性闪烁、主程序跟着被压底），而是“贴在 ClassIsland 主窗口正后方”。
/// 侧边栏永远只和主窗口比 Z 序，不碰桌面、不碰任务栏，各走各的层。
/// 非 Windows 平台全部退化为“不置顶”。
/// </summary>
/// <remarks>
/// 0.10.9-dev：① SetWindowPos 补 SWP_NOSENDCHANGING / SWP_NOOWNERZORDER——
/// 避免窗口过程收到 WM_WINDOWPOSCHANGING 后二次处理层级（ATI 同款 flags）；
/// ② 新增 <see cref="IsRaisedAboveForeignWindow"/>：沿 Z 序向下收集窗口描述，
/// 排除规则（Shell / 本进程 / 置顶带 / NOACTIVATE）抽成纯函数进 PocketGeometry 可测。
/// </remarks>
internal static class DesktopLayer
{
    private const int HwndBottom = 1;
    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly IntPtr HwndNotopmost = new(-2);

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;   // 不与所有者 Z 序联动，避免连累弹层窗口
    private const uint SwpNoSendChanging = 0x0400;  // 不发 WM_WINDOWPOSCHANGING，防止二次处理

    // GetWindow 的关系方向：NEXT 是 Z 序更低（更靠底下）的相邻窗口，PREV 是更高（更靠上面）的
    private const uint GwHwndNext = 2;
    private const uint GwHwndPrev = 3;

    private const int GwlExStyle = -20;
    private const long WsExTopmost = 0x00000080;
    private const long WsExNoActivate = 0x08000000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern long GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentProcessId();

    /// <summary>窗口的平台句柄。LayerService / 收边逻辑共用。</summary>
    public static IntPtr HandleOf(Window window)
    {
        try
        {
            return window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    /// <summary>
    /// 绝对置底（兜底用：拿不到主窗口时才走这条路）。
    /// </summary>
    public static void SendToBottom(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var handle = HandleOf(window);
        if (handle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            SetWindowPos(handle, new IntPtr(HwndBottom), 0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoActivate | SwpNoOwnerZOrder | SwpNoSendChanging);
        }
        catch
        {
            // 窗口还没显示出来时忽略，下一秒会重试
        }
    }

    /// <summary>
    /// 切换置顶带（不抢焦点、不动尺寸位置）。侧边栏的「碰到右缘浮上来 / 沉回去」用。
    /// 非 Windows 平台退化为 Avalonia 的 Topmost 属性。
    /// </summary>
    public static void SetTopmost(Window window, bool topmost)
    {
        if (!OperatingSystem.IsWindows())
        {
            window.Topmost = topmost;
            return;
        }

        var handle = HandleOf(window);
        if (handle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            SetWindowPos(handle, topmost ? HwndTopmost : HwndNotopmost, 0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoActivate | SwpNoOwnerZOrder | SwpNoSendChanging);
        }
        catch
        {
            // 窗口还没显示出来时忽略
        }
    }

    /// <summary>
    /// 把窗口放到锚点窗口（主窗口）的“正后方”：
    /// 也就是 Z 序紧挨在主窗口下面一格，不越过任何其它窗口。
    /// </summary>
    public static void SendBehind(Window window, IntPtr anchor)
    {
        if (!OperatingSystem.IsWindows() || anchor == IntPtr.Zero)
        {
            return;
        }

        var handle = HandleOf(window);
        if (handle == IntPtr.Zero || handle == anchor)
        {
            return;
        }

        try
        {
            // 直接插到主窗口正后方：self 的 Z 序上邻（PREV）= 主窗。
            // 0.10.4-dev 修层级抖动：之前插到"主窗下一格"（belowAnchor）之后，
            // 结果 self 的上邻是那一格而不是主窗，IsBehind 判定永远不满足，
            // 每秒校正都真发一次 SetWindowPos、反复扰动 Z 序（表现为周期性闪）。
            // 主窗已是最底时（下面没有别的窗口）这个写法同样成立 = 退化为绝对置底。
            SetWindowPos(handle, anchor, 0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoActivate | SwpNoOwnerZOrder | SwpNoSendChanging);
        }
        catch
        {
            // 同上，静默重试
        }
    }

    /// <summary>
    /// 查询窗口当前是否已经在锚点窗口的正后方（Z 序紧挨其下）。
    /// 纯查询、无副作用。0.10.9-dev 起置底判定改用 <see cref="IsRaisedAboveForeignWindow(IntPtr)"/>，
    /// 本方法保留给“主窗正后方”精确对齐场景。
    /// </summary>
    public static bool IsBehind(Window window, IntPtr anchor)
    {
        if (!OperatingSystem.IsWindows() || anchor == IntPtr.Zero)
        {
            return true; // 拿不到锚点时不做任何操作
        }

        var handle = HandleOf(window);
        if (handle == IntPtr.Zero)
        {
            return true;
        }

        try
        {
            return GetWindow(handle, GwHwndPrev) == anchor;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// 查询窗口是否已经在最底层（自己下面只剩桌面壁纸层）。
    /// </summary>
    public static bool IsAtBottom(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        var handle = HandleOf(window);
        if (handle == IntPtr.Zero)
        {
            return true;
        }

        try
        {
            var below = GetWindow(handle, GwHwndNext);
            return below == IntPtr.Zero || IsDesktopWindow(below);
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// 运行时置底判定：沿 Z 序向下收集窗口描述（最多 64 个防超长链），交给纯函数判定。
    /// </summary>
    /// <returns>true = 下方有外来普通窗口，需要压回；false = 没被顶起，零动作。</returns>
    public static bool IsRaisedAboveForeignWindow(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var handle = HandleOf(window);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var ownPid = GetCurrentProcessId();
            var below = GetWindow(handle, GwHwndNext);
            var infos = new List<ZOrderWindowInfo>();
            while (below != IntPtr.Zero && infos.Count < 64)
            {
                var exStyle = GetWindowLongPtrW(below, GwlExStyle);
                infos.Add(new ZOrderWindowInfo(
                    IsOwnProcess: IsOwnProcessWindow(below, ownPid),
                    IsShell: IsDesktopWindow(below),
                    IsTopmostBand: (exStyle & WsExTopmost) != 0,
                    IsNoActivate: (exStyle & WsExNoActivate) != 0));
                below = GetWindow(below, GwHwndNext);
            }

            return PocketGeometry.IsRaisedAboveForeignWindow(infos);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsOwnProcessWindow(IntPtr handle, uint ownPid)
    {
        try
        {
            GetWindowThreadProcessId(handle, out var pid);
            return pid == ownPid;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>判断句柄是否是桌面壁纸层（Progman / WorkerW），Z 序里它永远垫底。</summary>
    private static bool IsDesktopWindow(IntPtr handle)
    {
        var sb = new StringBuilder(64);
        GetClassName(handle, sb, sb.Capacity);
        var name = sb.ToString();
        return name is "Progman" or "WorkerW";
    }
}
