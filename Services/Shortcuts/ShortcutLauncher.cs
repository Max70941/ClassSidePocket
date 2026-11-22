using System;
using System.Diagnostics;
using System.IO;
using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Shortcuts;

/// <summary>
/// 按快捷方式的类型用系统默认方式打开它。
/// </summary>
public static class ShortcutLauncher
{
    /// <summary>
    /// 打开快捷方式。目标不存在或启动失败时抛出异常，由调用方展示给用户。
    /// </summary>
    public static void Launch(ShortcutItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Path))
        {
            throw new InvalidOperationException("这个快捷方式还没有设置目标。");
        }

        // 网址不检查文件是否存在，直接交给 shell
        if (item.Kind == ShortcutKind.Url)
        {
            Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true });
            return;
        }

        if (!File.Exists(item.Path) && !Directory.Exists(item.Path))
        {
            throw new FileNotFoundException("目标已不存在", item.Path);
        }

        var startInfo = new ProcessStartInfo(item.Path) { UseShellExecute = true };

        if (item.Kind == ShortcutKind.App)
        {
            startInfo.Arguments = item.Arguments;
            if (!string.IsNullOrWhiteSpace(item.WorkingDirectory))
            {
                startInfo.WorkingDirectory = item.WorkingDirectory;
            }
        }

        Process.Start(startInfo);
    }

    /// <summary>
    /// 生成用于提示的说明文字。
    /// </summary>
    public static string Describe(ShortcutItem item) => item.Kind switch
    {
        ShortcutKind.Url => item.Path,
        ShortcutKind.App => string.IsNullOrWhiteSpace(item.Arguments)
            ? item.Path
            : $"{item.Path} {item.Arguments}",
        _ => item.Path
    };
}
