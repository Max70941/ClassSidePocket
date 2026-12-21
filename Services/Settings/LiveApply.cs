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
    public static void Hook(Control root, Func<bool> isLoading, Action apply, Func<bool>? manualPage = null)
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
            if (isLoading() || manualPage?.Invoke() == true)
            {
                return;
            }

            debounce.Stop();
            debounce.Start();
        }

        void Now()
        {
            if (isLoading() || manualPage?.Invoke() == true)
            {
                return;
            }

            debounce.Stop();
            apply();
        }

        // TextChanging 同步触发，窗口回填坐标时仍处于同步保护范围内。
        root.AddHandler(TextBox.TextChangingEvent, (_, _) => Soon(), RoutingStrategies.Bubble);
        root.AddHandler(RangeBase.ValueChangedEvent, (_, e) => { if (e.Source is Slider) Now(); }, RoutingStrategies.Bubble);
        root.AddHandler(SelectingItemsControl.SelectionChangedEvent, (_, e) => { if (e.Source is ComboBox) Now(); }, RoutingStrategies.Bubble);
        root.AddHandler(Button.ClickEvent, (_, e) =>
        {
            // CheckBox / RadioButton 点一下会触发 Click；普通按钮由各自的事件处理
            if (e.Source is CheckBox or RadioButton or ToggleSwitch)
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

    // 输入途中不抢光标。无效字符保留上次保存值，离开字段后显示实际采用的数字。
    public static int ReadNumber(TextBox box, double previous, int min, int max)
    {
        var result = Math.Clamp(ParseInt(box.Text, (int)Math.Round(previous)), min, max);
        if (!box.IsFocused && box.Text != result.ToString()) box.Text = result.ToString();
        return result;
    }

    /// <summary>
    /// 判断某个输入框当前是否正在被编辑（避免窗口拖动同步时抢输入）。
    /// </summary>
    public static bool IsEditing(Visual root) => root.FindAncestorOfType<TextBox>(true) is not null
        || TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() is TextBox;
}
