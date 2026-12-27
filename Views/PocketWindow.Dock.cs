using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Shell.Geometry;
using ClassSidePocket.Shell.Position;

namespace ClassSidePocket.Views;

/// <summary>
/// 上课收边（0.10.9-dev）：<see cref="ClassSidePocket.Models.PocketSettings.ClassBehavior"/> = 2 时，
/// 上课铃响把整窗滑出屏幕右缘、只留一条 6 DIP 把手；下课 / 放学 / 悬停把手时还原。
/// </summary>
/// <remarks>
/// 状态机（借 ATI 贴边状态机骨架简化）：
/// Normal →(上课, 167ms Reposition 缓动)→ Docked →(指针进入把手)→ Peek（拉回原位，仍算上课中）
///   →(指针离开 ≥ 800ms)→ Docking；拖动开始即取消收边（本节课不再自动收）。
/// 红线（0.10.8 的教训）：收边位置是临时态，<see cref="PositionStore.Save"/> 全路径短路，
/// 绝不进档——否则重启后窗口停在把手位 = 存档污染重演。
/// </remarks>
public partial class PocketWindow
{
    // 与 AIIsland 的重新定位档对齐：167ms + Reposition 曲线。
    private const int DockReturnDelayMs = 800;

    private bool _dockToEdgeDirection; // true = 正在收边，false = 正在展开
    private PixelPoint _dockFrom;
    private PixelPoint _dockTarget;
    private DateTime _dockAnimStart;
    private DispatcherTimer? _dockTimer;
    private DispatcherTimer? _dockReturnTimer;
    private bool _peeked; // 悬停拉回后的临时态（离开 800ms 自动再收）

    /// <summary>收边 / 展开动画进行中。</summary>
    private bool DockAnimActive => _position.IsDockAnimating;

    /// <summary>收边控制器（IDockController）：收边态 = 已收好或动画中。</summary>
    public bool IsDocked => _position.IsDocked || DockAnimActive;

    /// <summary>上课收边入口（DisplayPolicyService 经 IDockController 调用）。</summary>
    public void DockToEdge()
    {
        foreach (var child in _companions.Values) child.DockToEdge();
        if (_position.IsDocked && !DockAnimActive)
        {
            RefreshDockedPosition();
            return; // 已收好：只在尺寸变化后重算位置
        }

        if (DockAnimActive && _dockToEdgeDirection)
        {
            return; // 已在收边途中
        }

        _position.BeginDock(); // 记忆恢复点 + 停启动校正
        StartDockAnimation(toDock: true);
    }

    /// <summary>解除收边（下课 / 放学 / 悬停拉回 / 托盘隐藏）。</summary>
    public void Undock(bool instant = false)
    {
        foreach (var child in _companions.Values) child.Undock(instant);
        if (!_position.IsDocked && !DockAnimActive)
        {
            return;
        }

        _dockReturnTimer?.Stop();
        _peeked = false;
        _position.EndDock(); // 先清标志：轮询 / Save 不再按收边态处理

        if (instant)
        {
            StopDockAnimation();
            DockHandleBar.IsVisible = false;
            _position.SetPosition(_position.PreDockPosition);
            return;
        }

        StartDockAnimation(toDock: false);
    }

    /// <summary>收边态下窗口尺寸变化（收起 / 展开 / 紧凑切换）后重算把手位。</summary>
    public void RefreshDockedPosition()
    {
        if (!_position.IsDocked)
        {
            return;
        }

        var target = PocketGeometry.DockPosition(
            Position, Height, _position.Scaling, _position.GetWorkingArea());
        if (DockAnimActive)
        {
            _dockTarget = target; // 动画中只更新终点
        }
        else
        {
            _position.SetPosition(target);
        }
    }

    /// <summary>拖动开始：解除收边但不摆回恢复点（ATI 踩过的坑——按下瞬间摆位会让拖动偏移错位），
    /// 让用户从当前位置直接拖走；本节课不再自动收边。</summary>
    private void CancelDockForDrag()
    {
        if (!_position.IsDocked && !DockAnimActive)
        {
            _displayPolicy.SuppressDockForCurrentClass();
            return;
        }

        StopDockAnimation();
        _position.EndDock();
        _dockReturnTimer?.Stop();
        _peeked = false;
        DockHandleBar.IsVisible = false;
        _displayPolicy.SuppressDockForCurrentClass();
    }

    /// <summary>托盘「隐藏」前的收边复位：窗口要藏起来了，位置先还原（无动画），下次显示在原位。</summary>
    public void UndockForHide() => Undock(instant: true);

    private void StartDockAnimation(bool toDock)
    {
        StopDockAnimation();

        _dockToEdgeDirection = toDock;
        _dockFrom = Position;
        _dockTarget = toDock
            ? PocketGeometry.DockPosition(Position, Height, _position.Scaling, _position.GetWorkingArea())
            : PocketGeometry.ClampToScreen(
                _position.PreDockPosition, Width, Height, _position.Scaling,
                _position.GetWorkingArea(), allowPartialEdge: _collapsed);

        _position.SetDockAnimating(true);
        DockHandleBar.IsVisible = toDock; // 收边途中就亮把手，展开途中灭掉

        _dockAnimStart = DateTime.Now;
        _dockTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _dockTimer.Tick += OnDockAnimTick;
        _dockTimer.Start();
    }

    private void OnDockAnimTick(object? sender, EventArgs e)
    {
        var elapsed = (DateTime.Now - _dockAnimStart).TotalMilliseconds;
        var progress = !PocketMotion.Enabled
            ? 1
            : PocketMotion.Reposition.Ease(PocketMotion.Progress(elapsed, PocketMotion.FastMs));
        var x = _dockFrom.X + (int)((_dockTarget.X - _dockFrom.X) * progress);
        var y = _dockFrom.Y + (int)((_dockTarget.Y - _dockFrom.Y) * progress);
        _position.SetPosition(new PixelPoint(x, y));

        if (progress >= 1)
        {
            var toDock = _dockToEdgeDirection;
            StopDockAnimation();

            if (toDock)
            {
                // 收好：把手常亮（红点提示有东西在边上），不落盘（临时态）
                DockHandleBar.IsVisible = true;
            }
            else
            {
                // 展开回原位：按正常路径落盘（尺寸可能已变）
                SaveBounds();
            }
        }
    }

    private void StopDockAnimation()
    {
        _dockTimer?.Stop();
        if (_dockTimer is not null)
        {
            _dockTimer.Tick -= OnDockAnimTick;
        }

        if (_position.IsDockAnimating)
        {
            _position.SetDockAnimating(false);
        }
    }

    // ---- Peek：悬停把手拉回，离开 800ms 自动再收 ----

    private void Root_OnPointerEntered(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (!_position.IsDocked || DockAnimActive)
        {
            return;
        }

        _dockReturnTimer?.Stop();
        Undock();
        _peeked = true; // 拉回原位（带动画），仍处于上课中
    }

    private void Root_OnPointerExited(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (!_peeked)
        {
            return;
        }

        _dockReturnTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DockReturnDelayMs) };
        _dockReturnTimer.Tick -= OnDockReturnTick;
        _dockReturnTimer.Tick += OnDockReturnTick;
        _dockReturnTimer.Start();
    }

    private void OnDockReturnTick(object? sender, EventArgs e)
    {
        _dockReturnTimer?.Stop();
        _peeked = false;

        // 仍在上课（自定义策略 + 收边行为 + 未被拖动 / 点击唤醒压制）才再收；下课了就保持拉出
        var s = _plugin.Settings;
        var stillInClass = _displayPolicy.IsInClassTime()
            && Math.Clamp(s.DisplayMode, 0, 2) == 2
            && Math.Clamp(s.ClassBehavior, 0, 2) == 2;
        if (stillInClass && !_drag.IsDragging && !_displayPolicy.IsDockSuppressed)
        {
            DockToEdge();
        }
    }

    // ---- 点击唤醒（0.12.0.2，BUGS-2026-12-26 Bug2）----

    /// <summary>
    /// 收边 / Peek 态下点击：弹出主界面并**保持**，本节课不再被自动收回。
    /// 复用拖动同款豁免（<see cref="DisplayPolicyService.SuppressDockForCurrentClass"/>），
    /// 并让 Peek 的 800ms 自动收回与 60ms 轮询都尊重该标志。
    /// </summary>
    private void WakeFromDock()
    {
        if (!_position.IsDocked && !DockAnimActive && !_peeked)
        {
            return; // 非收边 / 非 Peek：普通点击，不干预
        }

        Undock(); // 展开回原位（带动画）；内部已停 returnTimer、清 _peeked
        _displayPolicy.SuppressDockForCurrentClass();
        foreach (var child in _companions.Values)
        {
            child._displayPolicy.SuppressDockForCurrentClass();
        }
    }

    private void Root_OnPointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        WakeFromDock();
    }
}
