using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ClassSidePocket.Services.Settings;

/// <summary>
/// 设置页的「即时生效」钩子：滑杆 / 下拉框 / 勾选框改完立即回调，
/// 输入框停顿 400ms 再回调，避免每敲一个字符就写一次配置。
/// </summary>
internal static class LiveApply
{
    public static void Hook(Control root, Func<bool> isLoading, Action apply)
    {
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            if (!isLoading())
            {
                apply();
            }
        };

        void Soon()
        {
            if (isLoading())
            {
                return;
            }

            debounce.Stop();
            debounce.Start();
        }

        void Now()
        {
            if (isLoading())
            {
                return;
            }

            debounce.Stop();
            apply();
        }

        root.AddHandler(TextBox.TextChangedEvent, (_, _) => Soon(), RoutingStrategies.Bubble);
        root.AddHandler(RangeBase.ValueChangedEvent, (_, _) => Now(), RoutingStrategies.Bubble);
        root.AddHandler(SelectingItemsControl.SelectionChangedEvent, (_, _) => Now(), RoutingStrategies.Bubble);
        root.AddHandler(Button.ClickEvent, (_, e) =>
        {
            // CheckBox / RadioButton 点一下会触发 Click；普通按钮由各自的事件处理
            if (e.Source is ToggleButton)
            {
                Now();
            }
        }, RoutingStrategies.Bubble);
    }

    /// <summary>
    /// 屏幕缩放，用来在「像素」和 DIP 之间换算。
    /// </summary>
    public static double UiScale(Visual visual)
    {
        var scale = TopLevel.GetTopLevel(visual)?.Screens?.Primary?.Scaling ?? 1.0;
        return scale <= 0 ? 1.0 : scale;
    }

    public static int ParseInt(string? text, int fallback)
        => int.TryParse(text, out var value) ? value : fallback;

    public static int ParseLimit(string? text)
        => int.TryParse(text, out var value) && value > 0 ? value : 0;

    /// <summary>
    /// 判断某个输入框当前是否正在被编辑（避免窗口拖动同步时抢输入）。
    /// </summary>
    public static bool IsEditing(Visual root) => root.FindAncestorOfType<TextBox>(true) is not null
        || TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() is TextBox;
}
