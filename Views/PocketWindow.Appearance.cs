using System;
using Avalonia;
using System.IO;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Bridge;

namespace ClassSidePocket.Views;

/// <summary>
/// 外观：主题、磨砂玻璃、透明度、自定义背景图、字体字号。
/// 所有值都来自 <see cref="AppearanceSettings"/>，设置页保存后调用 <see cref="ApplyAppearance"/> 实时生效。
/// 8 个画刷 Key 是主题系统的唯一接口面（HANDOFF §8），不能改成写死颜色。
/// </summary>
public partial class PocketWindow
{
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

        // 磨砂玻璃：走系统的亚克力模糊；非 Windows 平台会自动降级为透明
        TransparencyLevelHint = appearance.UseAcrylic
            ? new[] { WindowTransparencyLevel.AcrylicBlur }
            : new[] { WindowTransparencyLevel.Transparent };

        ApplyBackgroundImage(appearance);
        ApplyPanelBrush(appearance);
        ApplyTypography(settings);

        // 功能开关可能刚被改过：刷新锁图标，当前卡片要是被关了就先切走
        RefreshFeatureLocks();
    }

    private static ThemeVariant ResolveTheme(SidebarTheme theme) => theme switch
    {
        SidebarTheme.Black => ThemeVariant.Dark,
        SidebarTheme.White => ThemeVariant.Light,
        SidebarTheme.IslandDark => ThemeVariant.Dark,
        SidebarTheme.IslandLight => ThemeVariant.Light,
        SidebarTheme.FollowSystem => ThemeVariant.Default,
        _ => GetHostTheme()
    };

    /// <summary>
    /// “ClassIsland 深色 / 浅色”主题：面板的画刷直接引用宿主 Fluent 主题里的同名资源，
    /// 这样 ClassIsland 换主题、换强调色时侧边栏自动跟着变，观感和主程序保持一致。
    /// 其余主题下清除运行时覆盖，回落到本窗口自带的两套配色。
    /// </summary>
    private void ApplyThemePalette(SidebarTheme theme)
    {
        var island = theme is SidebarTheme.IslandDark or SidebarTheme.IslandLight;

        // 面板画刷 key → 宿主 Fluent 资源 key
        (string Ours, string Host, string Fallback)[] map =
        {
            ("SidebarBackgroundBrush", "AcrylicBackgroundFillColorDefaultBrush", "#C81C1C1C"),
            ("SidebarBorderBrush", "ControlStrokeColorDefaultBrush", "#2BFFFFFF"),
            ("SidebarForegroundBrush", "TextFillColorPrimaryBrush", "#F2FFFFFF"),
            ("SidebarSubtleBrush", "TextFillColorSecondaryBrush", "#9AFFFFFF"),
            ("SidebarHoverBrush", "ControlFillColorSecondaryBrush", "#15FFFFFF"),
            ("SidebarPressedBrush", "ControlFillColorTertiaryBrush", "#2EFFFFFF"),
            ("CardBrush", "CardBackgroundFillColorDefaultBrush", "#12FFFFFF"),
            ("AccentBrush", "AccentFillColorDefaultBrush", "#FF4CC2FF"),
        };

        if (!island)
        {
            foreach (var (ours, _, _) in map)
            {
                Resources.Remove(ours);
            }

            return;
        }

        var light = theme == SidebarTheme.IslandLight;
        foreach (var (ours, host, fallbackDark) in map)
        {
            var fallbackColor = Color.Parse(light ? LightenFallback(fallbackDark) : fallbackDark);
            IBrush brush;
            try
            {
                // 优先取宿主当前主题里的同名画刷（FluentAvalonia 提供的 WinUI 风格 token）
                if (this.TryFindResource(host, out var found) && found is IBrush hostBrush)
                {
                    brush = hostBrush;
                }
                else if (Application.Current?.Resources.TryGetValue(host, out var appFound) == true &&
                         appFound is IBrush appBrush)
                {
                    brush = appBrush;
                }
                else
                {
                    brush = new SolidColorBrush(fallbackColor);
                }
            }
            catch
            {
                brush = new SolidColorBrush(fallbackColor);
            }

            Resources[ours] = brush;
        }
    }

    /// <summary>深色兜底色改成对应的浅色版（透明度通道不动，只反转明度）。</summary>
    private static string LightenFallback(string darkHex) => darkHex[^7..] switch
    {
        "1C1C1C" => "#C8F3F3F3",
        _ => darkHex
    };

    /// <summary>
    /// 从画刷资源读取底色，按“透明程度”合成面板背景。
    /// </summary>
    private void ApplyPanelBrush(AppearanceSettings appearance)
    {
        var baseColor = Resources.TryGetValue("SidebarBackgroundBrush", out var b) && b is ISolidColorBrush solid
            ? solid.Color
            : (RequestedThemeVariant == ThemeVariant.Light ? Colors.White : Color.Parse("#1E1E1E"));

        // 0 = 完全不透明（alpha 255），100 = 只剩文字和控件
        var alpha = Math.Clamp(255.0 * (1 - appearance.Opacity / 100.0), 0, 255);
        var brush = new SolidColorBrush(Color.FromArgb((byte)alpha, baseColor.R, baseColor.G, baseColor.B));

        PanelRoot.Background = brush;
        CollapsedRoot.Background = brush;
    }

    /// <summary>
    /// 读 ClassIsland 当前使用的主题。宿主还没起来时退回跟随系统。
    /// </summary>
    private static ThemeVariant GetHostTheme()
    {
        try
        {
            return Application.Current?.ActualThemeVariant ?? ThemeVariant.Default;
        }
        catch
        {
            return ThemeVariant.Default;
        }
    }

    /// <summary>
    /// 自定义背景图：按磨砂程度做模糊，透明程度决定上方蒙版有多厚。
    /// </summary>
    private void ApplyBackgroundImage(AppearanceSettings appearance)
    {
        var path = appearance.BackgroundImagePath;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            BackgroundImage.Source = null;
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

        Resources["SidebarFontLarge"] = 13.0 * scale;
        Resources["SidebarFontNormal"] = 12.0 * scale;
        Resources["SidebarFontSmall"] = 11.0 * scale;
        Resources["SidebarFontTiny"] = 10.0 * scale;
        Resources["SidebarFontClock"] = 9.0 * scale;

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
