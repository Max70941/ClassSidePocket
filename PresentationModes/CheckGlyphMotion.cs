using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 勾选符号从左向右「扫开」揭示，与 AIIsland 界面测试页的 CheckGlyphMotion 对齐：
/// 勾选时裁剪矩形从左向右展开，未勾选时收回到 0 宽。
/// </summary>
public sealed class CheckGlyphMotion : AvaloniaObject
{
    public static readonly AttachedProperty<double> RevealProperty =
        AvaloniaProperty.RegisterAttached<CheckGlyphMotion, Control, double>("Reveal");

    static CheckGlyphMotion()
    {
        RevealProperty.Changed.AddClassHandler<Control>((glyph, change) =>
        {
            var progress = change.GetNewValue<double>();
            var size = glyph.Bounds.Size;
            glyph.Clip = progress >= 1 || size.Width <= 0
                ? null
                : new RectangleGeometry(new Rect(0, 0, size.Width * progress, size.Height));
        });
    }

    public static double GetReveal(Control glyph) => glyph.GetValue(RevealProperty);
    public static void SetReveal(Control glyph, double value) => glyph.SetValue(RevealProperty, value);
}
