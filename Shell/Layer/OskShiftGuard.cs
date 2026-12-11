using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Threading;

namespace ClassSidePocket.Shell.Layer;

/// <summary>
/// 触摸键盘守卫：把 CSP 的窗口从 ClassIsland 的全局 OSK 避让（OSKIntegration）里豁免出来。
/// </summary>
/// <remarks>
/// 0.10.9.1 修复。ClassIsland 2.1.0 在 Desktop 启动时注册了进程级 OSKIntegration：
/// 触摸键盘（TabTip / InputPane）弹出时，它会给「所有 TopLevel」套上
/// <c>TranslateTransform(0, diff.Y)</c>——平移的是窗口内容视觉树，不是窗口本身。
/// 而它的还原分支被前置检查「焦点必须是 TextBox」拦住：键盘收起时焦点一旦
/// 不在输入框，平移就永久残留，表现为整页内容上移、窗口底部只剩磨砂，
/// 直到下一次完整的「点击输入框 → 键盘弹出 → 收起」序列才可能复原。
///
/// CSP 的口袋窗口贴边显示、尺寸小，触摸键盘不会遮挡输入框；整窗内容平移
/// 反而会露出窗口底部的磨砂层，属于纯粹的误伤。因此本守卫不做「避让」，
/// 只保证 TopLevel 级 RenderTransform 恒为空：
/// <list type="number">
/// <item>订阅 <see cref="Visual.RenderTransformProperty"/>，任何非空写入立即清零
/// （与 OSKIntegration 的 handler 同步执行，最终写者恒为 null，不依赖事件顺序）；</item>
/// <item>订阅本窗口 InputPane.StateChanged 兜底，键盘关闭后再延迟清一次，
/// 覆盖 Dispatcher 时序上的任何残留。</item>
/// </list>
/// 注：CSP 自身的动画都使用子元素 RenderTransform（卡片滑动 / Ticker / OOBE 入场），
/// 清理 TopLevel 层不会误伤。
/// </remarks>
internal static class OskShiftGuard
{
    /// <summary>给窗口挂上守卫。重复调用无副作用（幂等由调用方保证一次）。</summary>
    public static void Attach(Window window)
    {
        // ① 属性级拦截：谁写谁被清
        var subscription = window.GetObservable(Visual.RenderTransformProperty).Subscribe(v =>
        {
            if (v is not null)
            {
                window.RenderTransform = null;
            }
        });

        // ② 事件兜底：键盘关闭后延迟再清一次
        EventHandler<InputPaneStateEventArgs>? paneHandler = null;
        try
        {
            var pane = window.InputPane;
            if (pane is not null)
            {
                paneHandler = (_, e) =>
                {
                    if (e.NewState == InputPaneState.Closed)
                    {
                        Dispatcher.UIThread.Post(
                            () => window.RenderTransform = null,
                            DispatcherPriority.Background);
                    }
                };
                pane.StateChanged += paneHandler;
            }
        }
        catch
        {
            // InputPane 在非 Windows / 老系统上可能不可用，守卫退化为仅属性拦截
        }

        window.Closed += (_, _) =>
        {
            subscription.Dispose();
            if (paneHandler is not null)
            {
                try
                {
                    var pane = window.InputPane;
                    if (pane is not null)
                    {
                        pane.StateChanged -= paneHandler;
                    }
                }
                catch
                {
                    // 窗口已销毁，InputPane 可能已失效，忽略
                }
            }
        };
    }
}
