using System;
using Avalonia.Controls;
using ClassSidePocket.Shell.Bridge;
using ClassSidePocket.Shell.Layer;

namespace ClassSidePocket.Shell.Sidebar;

/// <summary>
/// 侧边栏的层级控制（0.12.0.4）。
/// </summary>
/// <remarks>
/// 现状只做 A 桌面层：平时贴在 ClassIsland 主窗口正后方（桌面图标压不到它，
/// 但普通窗口会盖住它）；<see cref="Models.SidebarSettings.LayerMode"/> = 1 的
/// B 真壁纸层是预留位，运行时仍按 A 处理。
/// 「鼠标碰到右缘就浮上来」用 <see cref="Raise"/> 临时提到最顶（不抢焦点），
/// 指针离开后 <see cref="Sink"/> 沉回去。
/// </remarks>
public static class SidebarLayer
{
    /// <summary>沉回桌面层（贴主窗口正后方；拿不到主窗口时退化为绝对置底）。</summary>
    public static void Sink(Window window)
    {
        if (window is null)
        {
            return;
        }

        try
        {
            DesktopLayer.SetTopmost(window, false);

            var mainHandle = HostBridge.GetMainWindow()?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (mainHandle != IntPtr.Zero && mainHandle != DesktopLayer.HandleOf(window))
            {
                DesktopLayer.SendBehind(window, mainHandle);
            }
            else
            {
                DesktopLayer.SendToBottom(window);
            }
        }
        catch
        {
            // 窗口还没显示出来 / 非 Windows：忽略，下一轮重试
        }
    }

    /// <summary>临时浮到最上层（不抢焦点、不改尺寸位置）。</summary>
    public static void Raise(Window window)
    {
        if (window is null)
        {
            return;
        }

        try
        {
            DesktopLayer.SetTopmost(window, true);
        }
        catch
        {
            // 同上
        }
    }
}
