using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ClassSidePocket.Services.Appearance;

/// <summary>
/// 生成一张示例背景图，用来在设置页里演示“自定义背景 + 磨砂”的效果。
/// 不依赖任何绘图库，直接往 WriteableBitmap 的像素缓冲里画渐变。
/// </summary>
public static class DemoBackground
{
    private const int Width = 720;
    private const int Height = 1080;

    /// <summary>
    /// 在指定目录生成 demo-background.png，返回它的完整路径。
    /// </summary>
    public static string Create(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "demo-background.png");

        // 左上深蓝 → 右下紫，中间加一团暖色高光，形成柔和的渐变背景
        var buffer = new byte[Width * Height * 4];

        const double topR = 0x2B, topG = 0x58, topB = 0x76;
        const double bottomR = 0x4E, bottomG = 0x43, bottomB = 0x76;

        var cx = Width * 0.72;
        var cy = Height * 0.28;
        var radius = Width * 0.62;

        for (var y = 0; y < Height; y++)
        {
            var ty = (double)y / (Height - 1);

            for (var x = 0; x < Width; x++)
            {
                var tx = (double)x / (Width - 1);
                var t = Math.Clamp((tx + ty) / 2.0, 0, 1);

                var r = topR + (bottomR - topR) * t;
                var g = topG + (bottomG - topG) * t;
                var b = topB + (bottomB - topB) * t;

                // 高光：距离圆心越近越亮
                var dx = x - cx;
                var dy = y - cy;
                var distance = Math.Sqrt(dx * dx + dy * dy);
                var glow = Math.Clamp(1.0 - distance / radius, 0, 1);
                glow *= glow;

                r += (255 - r) * glow * 0.55;
                g += (210 - g) * glow * 0.45;
                b += (150 - b) * glow * 0.30;

                var i = (y * Width + x) * 4;
                buffer[i + 0] = (byte)Math.Clamp(b, 0, 255); // B
                buffer[i + 1] = (byte)Math.Clamp(g, 0, 255); // G
                buffer[i + 2] = (byte)Math.Clamp(r, 0, 255); // R
                buffer[i + 3] = 255;                         // A
            }
        }

        using (var bitmap = new WriteableBitmap(
                   new PixelSize(Width, Height),
                   new Vector(96, 96),
                   PixelFormat.Bgra8888,
                   AlphaFormat.Opaque))
        {
            using (var locked = bitmap.Lock())
            {
                Marshal.Copy(buffer, 0, locked.Address, buffer.Length);
            }

            bitmap.Save(path); // Avalonia 11 按扩展名编码为 PNG
        }

        return path;
    }
}
