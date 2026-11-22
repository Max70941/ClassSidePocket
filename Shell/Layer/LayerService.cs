using System;
using Avalonia.Controls;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Bridge;

namespace ClassSidePocket.Shell.Layer;

/// <summary>
/// 窗口层级服务：普通 / 置顶 / 置底三种模式的套用与校正。
/// </summary>
/// <remarks>
/// 红线（HANDOFF §2③）：置底时必须先查 Z 序、再按需压底，且锚定 ClassIsland 主窗口正后方——
/// 盲发 <c>SetWindowPos(HWND_BOTTOM)</c> 会扰动整个桌面窗口 Z 序，表现为周期性闪烁、
/// 主程序和托盘跟着被压底。Win32 细节见 <see cref="DesktopLayer"/>。
/// </remarks>
public sealed class LayerService(Func<PocketSettings?> settings, Func<Window?> window)
{
    private bool IsBottomLayer =>
        (WindowLayer)Math.Clamp(settings()?.Layer ?? 1, 0, 2) == WindowLayer.Bottom;

    /// <summary>
    /// 按设置套用窗口层级：普通 / 置顶 / 置底。
    /// 置底 = 贴在 ClassIsland 主窗口正后方，只和主窗口比 Z 序，
    /// 不去和桌面图标、任务栏抢最底位（那样会连累主程序和托盘一起被压底）。
    /// </summary>
    public void Apply()
    {
        var win = window();
        if (win is null)
        {
            return;
        }

        var layer = (WindowLayer)Math.Clamp(settings()?.Layer ?? 1, 0, 2);
        win.Topmost = layer == WindowLayer.Topmost;

        if (layer == WindowLayer.Bottom)
        {
            Reassert();
        }
    }

    /// <summary>
    /// 校正置底：查询当前 Z 序，不满足时才调一次 SetWindowPos。
    /// 主窗口拿得到就“贴主窗口正后方”，拿不到才退化为绝对置底。
    /// </summary>
    public void Reassert()
    {
        var win = window();
        if (win is null || !IsBottomLayer)
        {
            return;
        }

        var main = HostBridge.GetMainWindow();
        var mainHandle = main?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

        if (mainHandle != IntPtr.Zero)
        {
            if (!DesktopLayer.IsBehind(win, mainHandle))
            {
                DesktopLayer.SendBehind(win, mainHandle);
            }
        }
        else if (!DesktopLayer.IsAtBottom(win))
        {
            DesktopLayer.SendToBottom(win);
        }
    }
}
