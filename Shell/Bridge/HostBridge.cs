using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;

namespace ClassSidePocket.Shell.Bridge;

/// <summary>
/// 对 ClassIsland 宿主能力的封装：取主窗口、走 URI 导航、重启本体、打开外部目标。
/// 这些调用都要考虑“不在 ClassIsland 里”（例如单元测试）的情况，所以全部做了空值保护。
/// </summary>
public static class HostBridge
{
    /// <summary>
    /// 取 ClassIsland 主窗口。宿主还没初始化好时返回 null。
    /// </summary>
    public static Window? GetMainWindow()
    {
        try
        {
            return AppBase.Current?.MainWindow;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 用 ClassIsland 自己的 URI 路由打开窗口 / 设置页。
    /// </summary>
    public static void Navigate(string uri)
    {
        IAppHost.GetService<IUriNavigationService>().NavigateWrapped(new Uri(uri));
    }

    /// <summary>
    /// 重启 ClassIsland。
    /// </summary>
    public static void Restart()
    {
        var app = AppBase.Current;
        if (app is null)
        {
            throw new InvalidOperationException("不在 ClassIsland 里，无法重启。");
        }

        app.Restart();
    }

    /// <summary>
    /// 打开任意目标：ClassIsland URI、网址、本机文件或目录。
    /// 返回 false 表示这个目标无法识别。
    /// </summary>
    public static bool OpenTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        if (target.StartsWith("classisland://", StringComparison.OrdinalIgnoreCase))
        {
            Navigate(target);
            return true;
        }

        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }

        if (File.Exists(target) || Directory.Exists(target))
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }

        return false;
    }
}
