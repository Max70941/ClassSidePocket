using System;
using Avalonia;
using System.IO;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Platform;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Sheet;
using ClassSidePocket.Shell.Layer;
using ClassSidePocket.Shell.Bridge;

namespace ClassSidePocket.Views;

/// <summary>
/// 外观：主题、磨砂玻璃、透明度、自定义背景图、字体字号。
/// 所有值都来自 <see cref="AppearanceSettings"/>，设置页保存后调用 <see cref="ApplyAppearance"/> 实时生效。
/// 文字、表面和强调色统一使用随主题变化的资源。
/// </summary>
public partial class PocketWindow
{
    private readonly DesktopAcrylic _desktopAcrylic = new();
    private static readonly WindowTransparencyLevel[] TransparentLevels = { WindowTransparencyLevel.Transparent };
    private static readonly WindowTransparencyLevel[] BlurLevels =
        { WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.Transparent };

    /// <summary>
    /// 把当前设置应用到窗口。
    /// </summary>
    public void ApplyAppearance()
    {
        var settings = _plugin.Settings;
        var appearance = settings.Appearance;

        var variant = ResolveTheme(appearance.Theme);
        RequestedThemeVariant = variant;
        ApplyThemePalette(appearance.Theme);
        ApplyBackgroundImage(appearance);
        ApplyBackdrop();
        ApplyTypography(settings);

        // 功能开关可能刚被改过：刷新锁图标，当前卡片要是被关了就先切走
        RefreshFeatureLocks();
        foreach (var child in _companions.Values) child.ApplyAppearance();
    }

    private void OnPlatformColorsChanged(object? sender, PlatformColorValues colors)
    {
        if (_plugin.Settings.Appearance.Theme == SidebarTheme.FollowSystem)
            RequestedThemeVariant = colors.ThemeVariant == PlatformThemeVariant.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    private static ThemeVariant ResolveTheme(SidebarTheme theme) => theme switch
    {
        SidebarTheme.Black => ThemeVariant.Dark,
        SidebarTheme.White => ThemeVariant.Light,
        SidebarTheme.IslandDark => ThemeVariant.Dark,
        SidebarTheme.IslandLight => ThemeVariant.Light,
        SidebarTheme.FollowSystem => Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant
            == PlatformThemeVariant.Dark ? ThemeVariant.Dark : ThemeVariant.Light,
        _ => ThemeVariant.Default
    };

    /// <summary>
    /// “ClassIsland 深色 / 浅色”主题：面板的画刷直接引用宿主 Fluent 主题里的同名资源，
    /// 这样 ClassIsland 换主题、换强调色时侧边栏自动跟着变，观感和主程序保持一致。
    /// 其余主题下清除运行时覆盖，回落到本窗口自带的两套配色。
    /// </summary>
    private void ApplyThemePalette(SidebarTheme theme)
    {
        (string Ours, string Host)[] map =
        {
            ("SidebarBackgroundBrush", "SolidBackgroundFillColorBaseBrush"),
            ("SidebarBorderBrush", "ControlStrokeColorDefaultBrush"),
            ("SidebarForegroundBrush", "TextFillColorPrimaryBrush"),
            ("SidebarSubtleBrush", "TextFillColorSecondaryBrush"),
            ("SidebarHoverBrush", "ControlFillColorSecondaryBrush"),
            ("SidebarPressedBrush", "ControlFillColorTertiaryBrush"),
            ("CardBrush", "CardBackgroundFillColorDefaultBrush"),
            ("AccentBrush", "AccentFillColorDefaultBrush"),
            ("OnAccentBrush", "TextOnAccentFillColorPrimaryBrush"),
        };

        foreach (var (ours, host) in map)
        {
            // 缺少宿主资源时直接回到对应主题字典，避免浅色主题误用白字。
            Resources.Remove(ours);
            if (theme is SidebarTheme.IslandDark or SidebarTheme.IslandLight &&
                this.TryFindResource(host, ActualThemeVariant, out var value) && value is ISolidColorBrush brush)
                Resources[ours] = brush;
        }

        // 卡片代码生成的控件持有画刷引用。原地更新，保留聊天记录和输入状态。
        foreach (var (key, brush) in _cardBrushes)
            if (this.TryGetResource(key, ActualThemeVariant, out var resource) && resource is ISolidColorBrush solid)
                brush.Color = solid.Color;

        ApplyCardInk();
    }

    // 拖动色谱时只更新文字画刷，避免重载背景图、重建亚克力或改变窗口布局。
    internal void PreviewCardInk()
    {
        ApplyCardInk();
        foreach (var child in _companions.Values) child.ApplyCardInk();
    }

    private void ApplyCardInk()
    {
        // 仅覆盖卡片区域。弹层、错误信息及强调色上的文字保留主题对比度。
        var custom = TypographySettings.TryFontColor(_plugin.Settings.Typography.FontColor, out var ink);
        foreach (var key in new[] { "SidebarForegroundBrush", "SidebarSubtleBrush" })
        {
            if (GetBrush(key) is not SolidColorBrush brush) continue;
            if (custom)
                brush.Color = key == "SidebarForegroundBrush" ? ink
                    : Color.FromArgb((byte)Math.Round(ink.A * 222d / 255), ink.R, ink.G, ink.B);
            else if (this.TryGetResource(key, ActualThemeVariant, out var value) && value is ISolidColorBrush original)
                brush.Color = original.Color;
            PanelRoot.Resources[key] = brush;
        }
    }

    IBrush IShellSurface.GetBrush(string key) =>
        this.TryGetResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : GetBrush(key);

    private void ApplyBackdrop()
    {
        var appearance = _plugin.Settings.Appearance;
        var frost = appearance.UseAcrylic && !_dragVisualActive;
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        // 桌面卡片常驻后台。优先使用由 Windows 合成器采样的 HostBackdropBrush，
        // DWM 的 transient backdrop 可能在失焦时失去透明度，只在前者不可用时启用。
        if (!frost)
            _desktopAcrylic.Apply(this, false, dark);
        TransparencyLevelHint = frost ? BlurLevels : TransparentLevels;
        var level = ActualTransparencyLevel;
        var composed = level == WindowTransparencyLevel.AcrylicBlur || level == WindowTransparencyLevel.Blur;
        var native = frost && _desktopAcrylic.Apply(this, !composed && level == WindowTransparencyLevel.Transparent, dark);

        var color = GetBrush("SidebarBackgroundBrush") is ISolidColorBrush solid
            ? solid.Color : dark ? Color.FromRgb(32, 32, 32) : Color.FromRgb(243, 243, 243);
        var amount = 1 - Math.Clamp(appearance.Opacity / 100.0, 0, 1);
        // 75% 透明度时浅色约 38% 着色、深色约 51%，保留壁纸色彩和文字对比。
        var glass = !appearance.UseAcrylic ? amount
            : native ? amount * amount
            : frost && composed ? Math.Pow(amount, dark ? 0.49 : 0.70)
            : _dragVisualActive ? 0.82 : 1;

        IBrush Tint(double opacity) => new SolidColorBrush(Color.FromArgb(
            (byte)Math.Round(255 * opacity), color.R, color.G, color.B));
        TransparencyBackgroundFallback = Tint(1);
        CollapsedRoot.Background = Tint(glass);
        PanelRoot.Background = BackgroundImage.Source is null ? CollapsedRoot.Background : Tint(amount);
    }

    /// <summary>
    /// 自定义背景图：按磨砂程度做模糊，透明程度决定上方蒙版有多厚。
    /// </summary>
    private void ApplyBackgroundImage(AppearanceSettings appearance)
    {
        var path = appearance.BackgroundImagePath;
        var oldImage = BackgroundImage.Source as Bitmap;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            BackgroundImage.Source = null;
            oldImage?.Dispose();
            BackgroundImageHost.IsVisible = false;
            return;
        }

        try
        {
            BackgroundImage.Source = new Bitmap(path);

            // 0-100 映射到 0-40 像素的模糊半径，磨砂程度拉满时几乎看不清原图
            BackgroundImage.Effect = new BlurEffect { Radius = Math.Clamp(appearance.BlurAmount, 0, 100) * 0.4 };
            BackgroundImageHost.IsVisible = !_collapsed;
        }
        catch
        {
            // 图片读不出来就当没设置过，不要影响窗口显示
            BackgroundImage.Source = null;
            BackgroundImageHost.IsVisible = false;
        }
        finally
        {
            oldImage?.Dispose();
        }
    }

    /// <summary>
    /// 字体与字号：基准字号按比例缩放窗口里所有文字，高分辨率适配再额外放大 1.5 倍。
    /// </summary>
    private void ApplyTypography(PocketSettings settings)
    {
        var typography = settings.Typography;
        var clock = settings.Clock;

        var baseSize = Math.Clamp(typography.FontSize, 10, 22);
        var ratio = baseSize / 13.0;
        var scale = ratio * (settings.Appearance.HighDpiProfile ? 1.5 : 1.0);

        Resources["SidebarFontGreeting"] = Math.Clamp(19.5 * scale, 18, 29);
        Resources["SidebarFontLarge"] = 14.0 * scale;
        Resources["SidebarFontNormal"] = 13.0 * scale;
        Resources["SidebarFontSmall"] = 12.0 * scale;
        Resources["SidebarFontTiny"] = 11.0 * scale;
        Resources["SidebarFontClock"] = 11.0 * scale;

        // 时间卡片的字号是独立设置的，不再跟着基准字号缩放
        Resources["SidebarFontClockTime"] = Math.Clamp(clock.FontSize, 16, 96);
        Resources["SidebarFontClockDate"] = Math.Clamp(clock.DateFontSize, 8, 32);
        Resources["SidebarFontClockWeather"] = Math.Clamp(clock.WeatherFontSize, 8, 32);

        FontSize = 13.0 * scale;
        FontFamily = ResolveFontFamily(typography.FontFamily);
    }

    /// <summary>
    /// 字体留空时跟随 ClassIsland 主界面使用的字体；取不到就用系统默认字体。
    /// </summary>
    private static FontFamily ResolveFontFamily(string name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            try
            {
                return new FontFamily(name);
            }
            catch
            {
                return FontFamily.Default;
            }
        }

        try
        {
            var mainWindow = HostBridge.GetMainWindow();
            if (mainWindow?.FontFamily is { } hostFont)
            {
                return hostFont;
            }
        }
        catch
        {
            // 宿主不可用时退回系统默认
        }

        return FontFamily.Default;
    }
}
