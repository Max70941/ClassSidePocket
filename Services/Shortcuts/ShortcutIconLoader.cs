using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Shortcuts;

/// <summary>
/// 快捷方式图标：优先用自定义图标文件（.ico / .png），否则读取目标程序或文件类型
/// 在系统里的关联图标（例如 .doc、.xlsx、.exe 自带图标）。
/// 读到的图标会转成 PNG 缓存到插件目录，避免每次重建界面都去问系统。
/// </summary>
public static class ShortcutIconLoader
{
    // 内存缓存上限：超过就整体清空重来（磁盘 PNG 缓存仍在，重建只读文件不问系统）。
    // 图标条目是用户配置的磁贴，正常量级几十个；上限只是防异常数据把长会话内存拖垮。
    private const int MaxCacheEntries = 128;

    private static readonly Dictionary<string, Bitmap?> Cache = new();

    /// <summary>
    /// 尝试拿到快捷方式的图标；取不到返回 null，界面会退回显示首字母。
    /// </summary>
    public static Bitmap? TryLoad(ShortcutItem item, string cacheFolder)
    {
        var key = string.IsNullOrWhiteSpace(item.IconPath) ? item.Path : item.IconPath;
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        Bitmap? bitmap = null;
        try
        {
            // 1) 用户指定了图标文件，直接按图片/图标打开
            if (!string.IsNullOrWhiteSpace(item.IconPath) && File.Exists(item.IconPath))
            {
                bitmap = LoadIconFile(item.IconPath, cacheFolder);
            }

            // 2) 没有自定义图标：程序 / 文件走系统关联图标
            if (bitmap is null && !string.IsNullOrWhiteSpace(item.Path) && File.Exists(item.Path))
            {
                bitmap = LoadShellIcon(item.Path, cacheFolder);
            }
        }
        catch
        {
            bitmap = null;
        }

        if (Cache.Count >= MaxCacheEntries)
        {
            Cache.Clear();
        }

        Cache[key] = bitmap;
        return bitmap;
    }

    private static Bitmap? LoadIconFile(string path, string cacheFolder)
    {
        if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            return ConvertWithSystemDrawing(path, cacheFolder, ico: true);
        }

        return new Bitmap(path);
    }

    private static Bitmap? LoadShellIcon(string path, string cacheFolder)
    {
        // System.Drawing 的图标 API 只有 Windows 支持
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return ConvertWithSystemDrawing(path, cacheFolder, ico: false);
    }

    private static Bitmap? ConvertWithSystemDrawing(string path, string cacheFolder, bool ico)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(cacheFolder);
            var name = Hash(path) + ".png";
            var target = Path.Combine(cacheFolder, name);
            var stamp = Path.Combine(cacheFolder, name + ".stamp");

            var sourceTime = File.GetLastWriteTimeUtc(path).Ticks.ToString();
            if (File.Exists(target) && File.Exists(stamp) && File.ReadAllText(stamp) == sourceTime)
            {
                return new Bitmap(target);
            }

            using var source = ico
                ? new System.Drawing.Icon(path)
                : System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (source is null)
            {
                return null;
            }

            using var bmp = source.ToBitmap();
            bmp.Save(target, System.Drawing.Imaging.ImageFormat.Png);
            File.WriteAllText(stamp, sourceTime);

            return new Bitmap(target);
        }
        catch
        {
            return null;
        }
    }

    private static string Hash(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }
}
