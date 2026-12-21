using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// Flyout / MenuFlyout 弹出时淡入，与 AIIsland 界面测试页的 FlyoutMotion 对齐：
/// presenter 进入视觉树时从透明过渡到不透明，移除时复位。
/// </summary>
public sealed class FlyoutMotion : AvaloniaObject
{
    public static readonly AttachedProperty<bool> FadeInProperty =
        AvaloniaProperty.RegisterAttached<FlyoutMotion, Control, bool>("FadeIn");

    static FlyoutMotion()
    {
        FadeInProperty.Changed.AddClassHandler<Control>((presenter, change) =>
        {
            if (change.GetNewValue<bool>())
            {
                presenter.AttachedToVisualTree += OnAttached;
                presenter.DetachedFromVisualTree += OnDetached;
                if (presenter.IsAttachedToVisualTree()) BeginFade(presenter);
                else Reset(presenter);
            }
            else
            {
                presenter.AttachedToVisualTree -= OnAttached;
                presenter.DetachedFromVisualTree -= OnDetached;
                presenter.SetCurrentValue(Visual.OpacityProperty, 1d);
            }
        });
    }

    public static bool GetFadeIn(Control presenter) => presenter.GetValue(FadeInProperty);
    public static void SetFadeIn(Control presenter, bool value) => presenter.SetValue(FadeInProperty, value);

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e) => BeginFade((Control)sender!);
    private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e) => Reset((Control)sender!);

    private static void Reset(Control presenter) =>
        presenter.SetCurrentValue(Visual.OpacityProperty, PocketMotion.Enabled ? 0d : 1d);

    private static void BeginFade(Control presenter)
    {
        // 等 presenter 拿到过渡时钟后再改目标值，保证淡入动画播放。
        Dispatcher.UIThread.Post(() =>
        {
            if (presenter.IsAttachedToVisualTree() && GetFadeIn(presenter))
                presenter.SetCurrentValue(Visual.OpacityProperty, 1d);
        }, DispatcherPriority.Render);
    }
}
