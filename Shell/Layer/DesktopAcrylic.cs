using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace ClassSidePocket.Shell.Layer;

/// <summary>只修改口袋自身的 HWND。系统接管桌面亚克力的模糊、着色和降级。</summary>
internal sealed class DesktopAcrylic
{
    private const int ImmersiveDarkMode = 20;
    private const int CornerPreference = 33;
    private const int SystemBackdropType = 38;
    private const int NoBackdrop = 1;
    private const int TransientWindow = 3;

    private nint _activeWindow;

    public bool Apply(Window window, bool enabled, bool dark)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ||
            window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd } ||
            hwnd == 0)
            return false;

        // 无边框窗口的圆角也要裁掉系统背景，否则四角会漏出矩形。
        Set(hwnd, CornerPreference, 2);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
            return false;

        if (enabled)
        {
            Set(hwnd, ImmersiveDarkMode, dark ? 1 : 0);
            if (_activeWindow == hwnd)
                return true;

            // 无标题栏窗口需要把 DWM 绘制范围扩展到客户区。
            var margins = new Margins(-1, -1, -1, -1);
            if (DwmExtendFrameIntoClientArea(hwnd, ref margins) < 0)
                return false;

            if (Set(hwnd, SystemBackdropType, TransientWindow))
            {
                _activeWindow = hwnd;
                return true;
            }
        }
        else if (_activeWindow != hwnd)
        {
            return false;
        }

        Set(hwnd, SystemBackdropType, NoBackdrop);
        var reset = default(Margins);
        DwmExtendFrameIntoClientArea(hwnd, ref reset);
        _activeWindow = 0;
        return false;
    }

    private static bool Set(nint hwnd, int attribute, int value) =>
        DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)) >= 0;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Margins(int Left, int Right, int Top, int Bottom);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref Margins margins);
}
