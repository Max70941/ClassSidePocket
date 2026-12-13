using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ClassSidePocket.Cards;
using ClassSidePocket.Messaging;

namespace ClassSidePocket.Views;

/// <summary>
/// 底部滚动通知条（ticker）：横跨所有卡片，由窗口托管。
/// 通知卡片通过 PocketBus 广播列表变化，窗口据此更新文字与可见性；
/// 动画由窗口的 50ms 动画帧驱动（同一帧也驱动当前卡片内的列表动画）。
/// </summary>
public partial class PocketWindow
{
    private readonly TranslateTransform _tickerOffset = new();
    private double _tickerX;
    private double _tickerTextWidth;

    private void InitTicker()
    {
        TickerText.RenderTransform = _tickerOffset;
        RefreshTickerText();
    }

    /// <summary>
    /// 通知条只在「非通知卡片」上显示（通知卡片自己就是列表）。
    /// </summary>
    private void UpdateTickerVisibility()
    {
        var current = CurrentCard();
        var isNoticesCard = current is NoticesCard;
        TickerHost.IsVisible = _plugin.Settings.Notice.ShowTicker
                               && !isNoticesCard
                               && _plugin.Settings.Notices.Count > 0;
    }

    /// <summary>
    /// 动画计时器只在有通知事项时运行（收起时暂停）。
    /// </summary>
    private void UpdateAnimationTimerState()
    {
        var shouldRun = _ready && !_collapsed && _plugin.Settings.Notices.Count > 0;
        if (shouldRun && !_animationTimer.IsEnabled)
        {
            _animationTimer.Start();
        }
        else if (!shouldRun && _animationTimer.IsEnabled)
        {
            _animationTimer.Stop();
        }
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        var speed = Math.Clamp(_plugin.Settings.Notice.Speed, 0.3, 3.0);

        // 当前卡片自己的列表动画（通知卡片实现打字机 / 滚动）
        CurrentCard()?.OnAnimationTick(speed);

        AnimateTicker(speed);
    }

    private void AnimateTicker(double speed)
    {
        if (!TickerHost.IsVisible)
        {
            return;
        }

        var width = TickerViewport.Bounds.Width;
        if (width <= 2 || string.IsNullOrEmpty(TickerText.Text))
        {
            return;
        }

        if (_tickerTextWidth <= 0)
        {
            TickerText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _tickerTextWidth = TickerText.DesiredSize.Width;
            _tickerX = width;
        }

        if (_tickerTextWidth <= width)
        {
            _tickerOffset.X = 0;
            return;
        }

        _tickerX -= 1.2 * speed;
        if (_tickerX < -_tickerTextWidth - 12)
        {
            _tickerX = width;
        }

        _tickerOffset.X = _tickerX;
    }

    /// <summary>
    /// 通知条内容取最新一条通知事项；列表变化后重置测量状态。
    /// </summary>
    private void RefreshTickerText()
    {
        var newest = _plugin.Settings.Notices.Count > 0 ? _plugin.Settings.Notices[0].Text : "";
        TickerText.Text = newest;
        _tickerTextWidth = 0;
        _tickerX = 0;
        _tickerOffset.X = 0;
        UpdateTickerVisibility();
    }
}
