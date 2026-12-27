using System;
using System.Runtime.InteropServices;
using Avalonia;

namespace ClassSidePocket.Shell.Layer;

/// <summary>
/// 读鼠标指针的屏幕位置（物理像素）。只在 Windows 上有效，其它平台一律返回 false。
/// 侧边栏的「鼠标碰到右缘就浮上来」靠它判定——窗口被压在桌面层时收不到指针事件。
/// </summary>
internal static class CursorProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point32 point);

    public static bool TryGetCursor(out PixelPoint cursor)
    {
        cursor = default;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            if (!GetCursorPos(out var p))
            {
                return false;
            }

            cursor = new PixelPoint(p.X, p.Y);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
