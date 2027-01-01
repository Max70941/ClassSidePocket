using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Shell.Drag;
using ClassSidePocket.Shell.Geometry;

namespace ClassSidePocket.Views;

/// <summary>
/// 收起 / 展开：点标题栏的「—」缩成一个小方块。
/// 收起后：按住拖动位置（手动跟随指针，鼠标和触摸屏都能用——系统自带的
/// BeginMoveDrag 在触摸下经常不响应），双击展开；小方块的边长可以在设置里调整。
/// 开启「锁定位置」后小图标不可拖动，但双击展开仍然可用。
/// 收起期间窗口不可缩放，触摸屏上拖着拖着变大就是窗口边缘误触发缩放导致的。
/// 手势状态机在 <see cref="CollapsedDragGesture"/>（Shell/Drag），
/// 位置提交节拍在 <see cref="DragPositionPacer"/>（渲染帧同帧提交）。
/// </summary>
public partial class PocketWindow
{
    private bool _collapsed;
    private double _expandedWidth = 320;
    private double _expandedHeight = 460;

    // ---- 0.10.1 拖动根治的窗口侧状态 ----
    // 位置节拍器：PointerMoved 只记 pending，渲染帧回调统一提交（acrylic 下两拍错开必抖）
    private readonly DragPositionPacer _pacer = new(TimeSpan.FromMilliseconds(8));
    private bool _dragVisualActive; // 真的在拖（超阈值）：磨砂已降级、归位计时器已停
    private bool _frameQueued;      // 已向渲染循环排了帧回调，防重复排队
    private PixelRect _dragArea;    // 拖动中的钳制区缓存（跨屏才重查，不反复敲 Win32）

    /// <summary>收起后小方块的边长（DIP），可在设置里改。</summary>
    /// <summary>
    /// 收起态小方块边长（DIP）。存档 -1 = 跟随屏幕分辨率（0.12.0.2，BUGS-2026-12-12 #3）：
    /// 以 62 DIP 为 1080p 基准、按工作区高度等比缩放。判定必须在 Clamp 之前——Clamp 会把 -1 夹成 36。
    /// </summary>
    private double CollapsedSize
    {
        get
        {
            var raw = _plugin.Settings.CollapsedSize;
            if (raw > 0)
            {
                return Math.Clamp(raw, 36, 160);
            }

            var area = _position.GetWorkingArea();
            // 0.12.0.8：拿不到工作区（宽高 0）时按 1080p 基准算，避免算出 36 的最小值
            var heightDip = area.Height > 0
                ? area.Height / Math.Max(0.1, _position.Scaling)
                : 1080;
            return Math.Clamp(62 * heightDip / 1080, 36, 160);
        }
    }

    private void Collapse_OnClick(object? sender, RoutedEventArgs e)
    {
        SetCollapsed(true, true);
    }

    private void Collapsed_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        // 指针屏幕位 = PointToScreen(窗口内位)：与窗口矩形同源，不随窗口移动而变
        var started = _drag.Begin(
            this.PointToScreen(point.Position),
            Position,
            point.Properties.IsLeftButtonPressed);
        if (!started)
        {
            return;
        }

        // 捕获后即使手指移出小方块，Moved/Released 也还会送过来
        try
        {
            e.Pointer.Capture(CollapsedRoot);
        }
        catch
        {
            // 捕获失败也没关系，窗口内移动仍然有效
        }

        e.Handled = true;
    }

    private void Collapsed_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_drag.IsDragging)
        {
            return;
        }

        var pointerScreen = this.PointToScreen(e.GetCurrentPoint(this).Position);

        // 屏幕区缓存：指针滑出已记录的工作区（跨屏）才重查一次，拖动中不反复枚举屏幕
        if (!_dragArea.Contains(pointerScreen))
        {
            _dragArea = _position.GetWorkingArea();
        }

        var scale = _position.Scaling;
        var target = _drag.Move(
            pointerScreen, scale, _plugin.Settings.LockPosition, _dragArea,
            Width, Height); // 0.10.3-dev：传 DIP 宽，ClampToScreen 内部自行换算（修 scale 二次相乘）
        if (target is not { } position)
        {
            return;
        }

        if (!_dragVisualActive)
        {
            BeginDragVisual();
        }

        // 事件层只记 pending；提交由渲染帧回调限流（一次渲染周期至多一次 SetWindowPos）
        _pacer.Post(position);
        QueueFrameSubmit();
    }

    private void Collapsed_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var result = _drag.End();

        try
        {
            e.Pointer.Capture(null);
        }
        catch
        {
            // 忽略
        }

        EndDragVisual();

        switch (result)
        {
            case CollapsedDragResult.Dragged:
                // 拖动结束：按位置模式归位（磁吸右侧会自动贴过去），再保存坐标。
                // 拖动是明确的位置意图，绕过启动稳定期（ATI 同款语义）
                SaveBounds(force: true);
                break;
            case CollapsedDragResult.DoubleClicked:
                SetCollapsed(false, true);
                break;
        }

        e.Handled = true;
    }

    /// <summary>指针捕获丢失（手指划出窗口 / 系统打断）时的兜底收尾。</summary>
    private void Collapsed_OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _drag.Cancel();
        EndDragVisual();
    }

    // ---- 0.10.3-dev 展开态标题栏拖动 ----
    // 之前展开态左键完全没有拖动逻辑（标题栏只处理右键开下拉框），窗口一旦卡在
    // 屏幕边缘就只能收起后拖——「展开态卡在屏里无法拖动」的直接原因。
    // 热区 = 标题栏左侧 DragHandle（AXAML 列 0，约窗口宽 1/3~1/2）。
    // 手势状态机 / 位置节拍器 / 磨砂降级 / 拖动期抑制 全部复用收起态那一套：
    // 收起态与展开态互斥可见，同一个 _drag 实例不会并发使用。
    // 拖动公式对展开态同样成立：target = 指针屏幕位 − 按下偏移，
    // 按在标题栏左侧何处，窗口就保持该相对位置跟随指针，手感与收起态一致。

    private void DragHandle_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (_collapsed || !point.Properties.IsLeftButtonPressed)
        {
            return; // 右键放行冒泡给 TitleBar_OnPointerPressed（开模式下拉框）
        }

        var started = _drag.Begin(
            this.PointToScreen(point.Position),
            Position,
            point.Properties.IsLeftButtonPressed);
        if (!started)
        {
            return;
        }

        try
        {
            e.Pointer.Capture(DragHandle);
        }
        catch
        {
            // 捕获失败也不影响窗口内移动
        }

        e.Handled = true;
    }

    private void DragHandle_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_drag.IsDragging)
        {
            return;
        }

        var pointerScreen = this.PointToScreen(e.GetCurrentPoint(this).Position);

        // 屏幕区缓存：跨屏才重查（与收起态一致，拖动中不反复枚举屏幕）
        if (!_dragArea.Contains(pointerScreen))
        {
            _dragArea = _position.GetWorkingArea();
        }

        var scale = _position.Scaling;
        var target = _drag.Move(
            pointerScreen, scale, _plugin.Settings.LockPosition, _dragArea,
            Width, Height); // 0.10.3-dev：传 DIP 宽，ClampToScreen 内部自行换算（修 scale 二次相乘）
        if (target is not { } position)
        {
            return;
        }

        if (!_dragVisualActive)
        {
            BeginDragVisual();
        }

        _pacer.Post(position);
        QueueFrameSubmit();
    }

    private void DragHandle_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var result = _drag.End();

        try
        {
            e.Pointer.Capture(null);
        }
        catch
        {
            // 忽略
        }

        EndDragVisual();

        if (result == CollapsedDragResult.Dragged)
        {
            // 拖动是明确的位置意图：绕过启动稳定期直接落盘（与收起态同语义）
            SaveBounds(force: true);
        }

        if (result != CollapsedDragResult.None)
        {
            e.Handled = true;
        }
    }

    private void DragHandle_OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_drag.IsDragging)
        {
            return;
        }

        _drag.Cancel();
        EndDragVisual();
    }

    /// <summary>
    /// 第一次真的拖动（超阈值）：降级磨砂 + 停归位计时器。
    /// </summary>
    /// <remarks>
    /// ① acrylic 磨砂的重采样跟不上逐事件的位置提交，背景错位抖动——拖动期间
    /// 临时使用无模糊底色，松手恢复（按下不动 / 单击不切换，避免无谓的窗口属性重设）；
    /// ② 归位计时器不停的话，拖动中慢下来 250ms 就会被磁吸拉到右缘，
    /// 继续拖又按屏幕基准跳回——就是「停一下就跳」。
    /// </remarks>
    private void BeginDragVisual()
    {
        CancelDockForDrag(); // 拖动 = 明确位置意图：解除收边（不摆回恢复点），本节课不再自动收（0.10.9-dev）
        _dragVisualActive = true;
        _settleTimer.Stop();
        _dragArea = _position.GetWorkingArea();

        ApplyBackdrop();
    }

    /// <summary>拖动收尾：提交最后的 pending、恢复磨砂、补一次层级校正（拖动中被抑制）。</summary>
    private void EndDragVisual()
    {
        if (!_dragVisualActive)
        {
            return;
        }

        _dragVisualActive = false;
        FlushPendingPosition();

        ApplyBackdrop();

        _layer.Reassert();
    }

    /// <summary>不等渲染帧，立即提交剩余的 pending（松手 / 收尾兜底，保证最终位置落地）。</summary>
    private void FlushPendingPosition()
    {
        if (_pacer.TakeForFrame() is { } p)
        {
            _position.SetPosition(p);
        }
    }

    /// <summary>
    /// 向渲染循环排一次帧回调（<see cref="TopLevel.RequestAnimationFrame"/>，下一次动画 tick 触发）。
    /// </summary>
    private void QueueFrameSubmit()
    {
        if (_frameQueued)
        {
            return;
        }

        _frameQueued = true;
        RequestAnimationFrame(OnDragFrame);
    }

    private void OnDragFrame(TimeSpan _)
    {
        _frameQueued = false;
        if (_pacer.TakeForFrame() is { } p)
        {
            _position.SetPosition(p);
        }

        // 两次事件夹在同一帧之间时还有存货：再排一帧
        if (_pacer.HasPending)
        {
            QueueFrameSubmit();
        }
    }

    /// <summary>
    /// 切换收起状态。
    /// </summary>
    /// <param name="collapsed">是否收起。</param>
    /// <param name="save">是否把状态写回配置（启动还原时传 false）。</param>
    private void SetCollapsed(bool collapsed, bool save)
    {
        if (_collapsed == collapsed)
        {
            ApplyCollapsedVisual();
            return;
        }

        var size = CollapsedSize;

        if (collapsed)
        {
            // 保持右边缘不动，视觉上像是往右边缩进去
            var oldWidth = Width;
            _expandedWidth = oldWidth;
            _expandedHeight = Height;

            MinWidth = 0;
            MinHeight = 0;
            Width = size;
            Height = size;
            // 收起后禁止缩放：固定大小的小图标，拖动时不会被误拉伸
            CanResize = false;

            SetPositionKeepingRightEdge(oldWidth, size);
        }
        else
        {
            var oldWidth = Width;
            Width = Math.Max(240, _expandedWidth);
            Height = Math.Max(260, _expandedHeight);
            MinWidth = 240;
            MinHeight = 260;
            CanResize = true;

            // 展开后窗口就在小图标附近（右对齐展开），符合“从图标放大”的直觉
            SetPositionKeepingRightEdge(oldWidth, Width);
        }

        _collapsed = collapsed;
        if (collapsed)
        {
            _editMode = false; // 收起态不编辑
        }
        UpdateEditModeVisual();
        ResetCardTransition();

        // 收边态下切换收起 / 展开：尺寸变了，把手位要重算（0.10.9-dev）
        if (_position.IsDocked)
        {
            RefreshDockedPosition();
        }

        // 展开后按当前卡片重新套用尺寸（收起前可能是紧凑尺寸）
        if (!collapsed)
        {
            ApplySizeForCurrentMode();
            PlayCardTransition();
        }

        if (save && Multi) SaveBounds();
        else if (save)
        {
            var settings = _plugin.Settings;
            settings.IsCollapsed = collapsed;
            settings.ExpandedWidth = _expandedWidth;
            settings.ExpandedHeight = _expandedHeight;
            _plugin.SaveSettings();
        }

        ApplyCollapsedVisual();
        UpdateAnimationTimerState();
        UpdateSwipeNavVisibility();
        CurrentCard()?.OnTick();
    }

    /// <summary>滑动模式的 « » 按钮跟随收起 / 展开显隐（0.10.4-dev）。</summary>
    private void UpdateSwipeNavVisibility()
    {
        if (_presentationMode is SwipeCardsMode swipe)
        {
            swipe.RefreshNavButtons();
        }
        else
        {
            SwipePrevButton.IsVisible = false;
            SwipeNextButton.IsVisible = false;
        }
    }

    /// <summary>收起 / 展开后的右缘对齐摆位（先记旧宽再改尺寸，才能算对基准）。</summary>
    private void SetPositionKeepingRightEdge(double oldWidthDip, double newWidthDip)
        => _position.SetPosition(PocketGeometry.KeepRightEdge(Position, oldWidthDip, newWidthDip, _position.Scaling));

    /// <summary>
    /// 只更新显示状态，不改尺寸（启动还原时用）。
    /// </summary>
    private void ApplyCollapsedVisual()
    {
        PanelRoot.IsVisible = !_collapsed;
        CollapsedRoot.IsVisible = _collapsed;

        var hasImage = BackgroundImage.Source is not null;
        BackgroundImageHost.IsVisible = !_collapsed && hasImage;

        // 收起状态下窗口不能缩放
        CanResize = !_collapsed;

        // 小方块里的图标跟着边长缩放，且不再显示时间
        var glyph = Math.Clamp(CollapsedSize * 0.34, 12, 40);
        CollapsedGlyph.Width = glyph;
        CollapsedGlyph.Height = glyph;
        ApplyBackdrop();
    }

    /// <summary>
    /// 设置页改了收起尺寸后立即套用。
    /// </summary>
    public void ApplyCollapsedSizeImpl()
    {
        foreach (var child in _companions.Values) child.ApplyCollapsedSizeImpl();
        if (!_collapsed)
        {
            ApplyCollapsedVisual();
            return;
        }

        var oldWidth = Width;
        Width = CollapsedSize;
        Height = CollapsedSize;
        SetPositionKeepingRightEdge(oldWidth, CollapsedSize);
        ApplyCollapsedVisual();
        RefreshDockedPosition(); // 收边态改图标边长：把手位跟随重算（0.10.9-dev）
    }
}
