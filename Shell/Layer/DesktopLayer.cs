using System;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;

namespace ClassSidePocket.Shell.Layer;

/// <summary>
/// 窗口层级：置底不再是“压到所有窗口的最底下”（那样会扰动桌面图标和任务栏，
/// 表现为周期性闪烁、主程序跟着被压底），而是“贴在 ClassIsland 主窗口正后方”。
/// 侧边栏永远只和主窗口比 Z 序，不碰桌面、不碰任务栏，各走各的层。
/// 非 Windows 平台全部退化为“不置顶”。
/// </summary>
internal static class DesktopLayer
{
    private const int HwndBottom = 1;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;

    // GetWindow 的关系方向：NEXT 是 Z 序更低（更靠底下）的相邻窗口，PREV 是更高（更靠上面）的
    private const uint GwHwndNext = 2;
    private const uint GwHwndPrev = 3;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    private static IntPtr HandleOf(Window window)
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
                SwpNoSize | SwpNoMove | SwpNoActivate);
        }
        catch
        {
            // 窗口还没显示出来时忽略，下一秒会重试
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
                SwpNoSize | SwpNoMove | SwpNoActivate);
        }
        catch
        {
            // 同上，静默重试
        }
    }

    /// <summary>
    /// 查询窗口当前是否已经在锚点窗口的正后方（Z 序紧挨其下）。
    /// 纯查询、无副作用——每秒 Tick 先查再决定要不要动，避免盲目 SetWindowPos 扰动全局 Z 序。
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

    /// <summary>判断句柄是否是桌面壁纸层（Progman / WorkerW），Z 序里它永远垫底。</summary>
    private static bool IsDesktopWindow(IntPtr handle)
    {
        var sb = new StringBuilder(64);
        GetClassName(handle, sb, sb.Capacity);
        var name = sb.ToString();
        return name is "Progman" or "WorkerW";
    }
}
