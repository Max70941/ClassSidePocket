using System;
using Avalonia;
using ClassSidePocket.Models;

namespace ClassSidePocket.Shell.Sidebar;

/// <summary>
/// 侧边栏专属设置的口径（纯函数，pockettest 锁住）：
/// 取值夹取、外壳共存判定、几何换算、恢复默认。
/// </summary>
public static class SidebarOptions
{
    /// <summary>底部视图：控制台（小按钮）。</summary>
    public const int ViewConsole = 0;

    /// <summary>底部视图：启动台（简约模式，只启动程序）。</summary>
    public const int ViewLaunchpad = 1;

    /// <summary>启动项排列：大行列表（每行一个）。</summary>
    public const int LayoutRows = 0;

    /// <summary>启动项排列：图标网格。</summary>
    public const int LayoutGrid = 1;

    /// <summary>启动项排列：胶囊小按钮（0.12.0.4 的样子）。</summary>
    public const int LayoutChips = 2;

    /// <summary>层级：A 桌面层。</summary>
    public const int LayerDesktop = 0;

    /// <summary>层级：B 真壁纸层（预留，运行时按 A 处理）。</summary>
    public const int LayerWallpaper = 1;

    /// <summary>层级：普通层。</summary>
    public const int LayerNormal = 2;

    /// <summary>层级：始终置顶。</summary>
    public const int LayerTopmost = 3;

    /// <summary>宽度夹取（与设置页滑条同一个口径）。</summary>
    public static double NormalizeWidth(double width)
        => double.IsFinite(width) ? Math.Clamp(width, SidebarGeometry.MinWidth, SidebarGeometry.MaxWidth) : 340;

    /// <summary>自定义高度夹取。</summary>
    public static double NormalizeHeight(double height)
        => double.IsFinite(height) ? Math.Clamp(height, SidebarGeometry.MinHeight, 2400) : 720;

    /// <summary>上下留白夹取（0~160 DIP）。</summary>
    public static double NormalizeMargin(double margin)
        => double.IsFinite(margin) ? Math.Clamp(margin, 0, 160) : SidebarGeometry.VerticalMargin;

    /// <summary>圆角夹取（0~28 DIP）。</summary>
    public static double NormalizeCornerRadius(double radius)
        => double.IsFinite(radius) ? Math.Clamp(radius, 0, 28) : 8;

    /// <summary>不透明度夹取（20~100）。</summary>
    public static double NormalizeOpacity(double opacity)
        => double.IsFinite(opacity) ? Math.Clamp(opacity, 20, 100) : 100;

    /// <summary>字号缩放夹取（0.8~1.4）。</summary>
    public static double NormalizeFontScale(double scale)
        => double.IsFinite(scale) ? Math.Clamp(scale, 0.8, 1.4) : 1.0;

    /// <summary>主题夹取（-1 跟随主设置 / 0 浅色 / 1 深色 / 2 跟随系统）。</summary>
    public static int NormalizeTheme(int theme) => Math.Clamp(theme, -1, 2);

    /// <summary>层级夹取。</summary>
    public static int NormalizeLayer(int layer) => Math.Clamp(layer, LayerDesktop, LayerTopmost);

    /// <summary>底部视图夹取。</summary>
    public static int NormalizeView(int view) => Math.Clamp(view, ViewConsole, ViewLaunchpad);

    /// <summary>启动项排列夹取。</summary>
    public static int NormalizeLayout(int layout) => Math.Clamp(layout, LayoutRows, LayoutChips);

    /// <summary>
    /// 外壳共存判定：主窗口模式 + 侧边栏开关 → 该开哪些外壳。
    /// 窗口模式（multi）独占：开它就关侧边栏；其它模式都能和侧边栏一起开。
    /// </summary>
    public static (bool Main, bool Sidebar) ResolveShells(string? modeKey, bool sidebarEnabled)
        => modeKey == "multi" ? (true, false) : (true, sidebarEnabled);

    /// <summary>
    /// 旧存档迁移：0.12.0.4 之前「侧边栏」是呈现模式里的一个选项，
    /// 现在它是独立开关——模式回落普通模式，开关打开。
    /// </summary>
    public static (string Mode, bool Enabled) MigrateMode(string? modeKey, bool sidebarEnabled)
        => modeKey == "sidebar" ? ("normal", true) : (modeKey is "swipe" or "multi" ? modeKey : "normal", sidebarEnabled);

    /// <summary>窗口高度（DIP）：撑满工作区（扣上下留白）或用自定义高度。</summary>
    public static double Height(PixelRect area, double scale, bool fill, double custom, double top, double bottom)
    {
        var s = scale <= 0 ? 1 : scale;
        var margin = NormalizeMargin(top) + NormalizeMargin(bottom);
        var available = area.Height / s - margin;
        var wanted = fill ? available : NormalizeHeight(custom);
        return Math.Max(SidebarGeometry.MinHeight, Math.Min(wanted, Math.Max(SidebarGeometry.MinHeight, available)));
    }

    /// <summary>窗口顶端位置（物理像素）：贴工作区顶部 + 上留白。</summary>
    public static int Top(PixelRect area, double scale, double top)
        => area.Y + (int)Math.Round(NormalizeMargin(top) * (scale <= 0 ? 1 : scale));

    /// <summary>
    /// 恢复侧边栏默认设置（总开关不动——它是「用不用侧边栏」，不属于细节设置）。
    /// </summary>
    public static void ResetAll(SidebarSettings s)
    {
        s.ClassBehavior = SidebarSettings.ClassKeepHandle;
        s.AutoCloseDelayMs = 850;
        s.RaiseOnEdgeHover = true;
        s.LayerMode = LayerDesktop;
        s.Width = 340;
        s.FillHeight = true;
        s.Height = 720;
        s.TopMargin = SidebarGeometry.VerticalMargin;
        s.BottomMargin = SidebarGeometry.VerticalMargin;
        s.CornerRadius = 8;
        s.Opacity = 100;
        s.Theme = -1;
        s.FontScale = 1.0;
        s.UseAcrylic = true;
        s.BlurAmount = 60;
        s.BackgroundImagePath = "";
        s.BottomView = ViewConsole;
        s.LaunchLayout = LayoutRows;
        s.ShowBottomBar = true;
        SidebarPolicy.ResetLayout(s);
    }
}
