using Avalonia.Media;
using Avalonia.Styling;

namespace ClassSidePocket.Views.Settings;

/// <summary>
/// 幕布预览的主题感知配色（0.10.4-dev）：设置页"呈现模式"动画幕布与窗口设置弹窗共用。
/// 之前配色是深色系硬编码（灰屏 + 深任务栏 + 亮蓝面板），浅色主题下屏幕底几乎隐形、
/// 深任务栏突兀——现在按 <see cref="ThemeVariant"/> 分支取色。
/// </summary>
public static class CurtainPalette
{
    public sealed record Palette(
        Color ScreenFill,
        Color ScreenStroke,
        Color TaskbarFill,
        Color DesktopIconFill,
        Color PanelBase,
        Color CollapsedFill,
        Color CollapsedStroke);

    /// <summary>按主题取一套幕布配色。PanelBase 是面板基色，透明度分层由调用处拼。</summary>
    public static Palette Resolve(ThemeVariant variant)
        => variant == ThemeVariant.Light
            ? new Palette(
                ScreenFill: Color.FromArgb(0x14, 0x00, 0x00, 0x00),
                ScreenStroke: Color.FromArgb(0x45, 0x00, 0x00, 0x00),
                TaskbarFill: Color.FromArgb(0x2A, 0x30, 0x30, 0x30),
                DesktopIconFill: Color.FromArgb(0x30, 0x30, 0x30, 0x30),
                PanelBase: Color.Parse("#1B7FD4"),
                CollapsedFill: Color.FromArgb(0x3C, 0x30, 0x30, 0x30),
                CollapsedStroke: Color.FromArgb(0x66, 0x30, 0x30, 0x30))
            : new Palette(
                ScreenFill: Color.FromArgb(0x2E, 0x60, 0x60, 0x60),
                ScreenStroke: Color.FromArgb(0x80, 0x80, 0x80, 0x80),
                TaskbarFill: Color.FromArgb(0x8C, 0x18, 0x18, 0x18),
                DesktopIconFill: Color.FromArgb(0x52, 0x96, 0x96, 0x96),
                PanelBase: Color.Parse("#4CC2FF"),
                CollapsedFill: Color.FromArgb(0xB3, 0x96, 0x96, 0x96),
                CollapsedStroke: Color.Parse("#B4B4B4"));
}
