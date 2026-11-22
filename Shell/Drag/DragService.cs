using System;
using Avalonia;
using ClassSidePocket.Shell.Geometry;

namespace ClassSidePocket.Shell.Drag;

/// <summary>
/// 收起态小图标的手动拖动手势状态机（Pointer 三件套背后的纯逻辑）。
/// </summary>
/// <remarks>
/// 红线（HANDOFF §2④）：不用 <c>BeginMoveDrag</c>——它在触摸屏上经常不响应，
/// 且双击判定放 <c>PointerPressed</c> 会与拖动冲突。
/// 正确形态：Pressed 记起点 + Capture → Moved 超过 <see cref="DragThreshold"/> 才算拖动
/// → Released 判 &lt;<see cref="DoubleClickWindow"/>ms 且没拖动过才算双击。
/// </remarks>
/// <remarks>
/// 0.10.1 拖动根治：位移基准从「窗口内坐标 + 按下窗口位快照」换成「指针屏幕像素 − 按下偏移」。
/// 窗口一移动，指针的窗口内坐标就跟着变（它相对的是当前窗口矩形），于是
/// 「按下窗口位 + 窗口内位移」算出的目标会多加或少加一份已跟随量，形成正反馈振荡——
/// 表现为小图标在指针两侧来回跳、越拖越抖。屏幕坐标 = PointToScreen(窗口内坐标)，
/// 与窗口矩形同源相减，恒等于指针真实屏幕位置，与窗口自身位置彻底解耦：
/// 目标位 = 指针屏幕位 − 按下偏移，零滞后、零振荡、不依赖窗口矩形更新时机。
/// 窗口内坐标是 DIP、屏幕/窗口位置是物理像素，换算必须过缩放（红线 §2⑤）。
/// </remarks>
public sealed class CollapsedDragGesture
{
    /// <summary>双击展开的判定窗口（毫秒）。</summary>
    public const int DoubleClickWindow = 450;

    /// <summary>拖动超过这个距离才算“真的在拖”，否则视为点击（DIP）。</summary>
    public const double DragThreshold = 4;

    private bool _dragging;
    private bool _dragMoved;
    private PixelPoint _originScreen;  // 按下时指针的屏幕位置（阈值判定基准）
    private PixelPoint _pressOffset;   // 按下时指针相对窗口左上角的偏移（物理像素）
    private DateTime _lastClick;

    public bool IsDragging => _dragging;
    public bool HasMoved => _dragMoved;

    /// <summary>
    /// 按下：记录指针屏幕位置与按下偏移。返回 false 表示本次按下不启动手势（非左键）。
    /// </summary>
    public bool Begin(PixelPoint pointerScreen, PixelPoint windowPosition, bool isLeftButton)
    {
        if (!isLeftButton)
        {
            return false;
        }

        _dragging = true;
        _dragMoved = false;
        _originScreen = pointerScreen;
        _pressOffset = new PixelPoint(pointerScreen.X - windowPosition.X, pointerScreen.Y - windowPosition.Y);
        return true;
    }

    /// <summary>
    /// 移动：返回新的窗口位置；null 表示还在点击抖动范围内、或被锁定位置、或没在拖。
    /// </summary>
    /// <param name="pointerScreen">指针的屏幕位置（物理像素，调用方用 PointToScreen 换算）。</param>
    /// <param name="scale">当前屏幕缩放（DIP 阈值 → 物理像素）。</param>
    /// <param name="lockPosition">设置里的「锁定位置」。</param>
    /// <param name="workingArea">当前屏幕工作区（物理像素）。</param>
    /// <param name="widthDip">
    /// 窗口当前宽度（<b>DIP</b>），钳制按整窗不出屏算。
    /// 0.10.3-dev 修复：0.10.1 这里收的是物理像素却又被 <see cref="PocketGeometry.ClampToScreen"/>
    /// 再乘一次 scale，缩放 ≠100% 的机器上「左缘半露 40px」口径被放大 scale 倍。
    /// </param>
    /// <param name="heightDip">窗口当前高度（DIP），0.10.6-dev 随钳制口径修复一并提供。</param>
    public PixelPoint? Move(
        PixelPoint pointerScreen, double scale, bool lockPosition, PixelRect workingArea, double widthDip, double heightDip)
    {
        if (!_dragging)
        {
            return null;
        }

        var dx = pointerScreen.X - _originScreen.X;
        var dy = pointerScreen.Y - _originScreen.Y;

        if (!_dragMoved && Math.Abs(dx) < PocketGeometry.ToPixels(DragThreshold, scale)
                       && Math.Abs(dy) < PocketGeometry.ToPixels(DragThreshold, scale))
        {
            return null; // 还在“点击”的抖动范围内，不算拖动
        }

        // 锁定位置：允许按住（为了双击），但不移动
        if (lockPosition)
        {
            return null;
        }

        _dragMoved = true;

        // 目标位只由「指针屏幕位 − 按下偏移」决定，不读窗口当前位置——
        // 这是消除振荡的关键（读窗口位就会把已跟随量重复算进去）
        var target = new PixelPoint(pointerScreen.X - _pressOffset.X, pointerScreen.Y - _pressOffset.Y);

        // 拖动中就钳制到工作区，别等松手（ATI 同款）；口径与磁吸一致：允许左缘出屏 40px
        return PocketGeometry.ClampToScreen(target, widthDip, heightDip, scale, workingArea);
    }

    /// <summary>
    /// 松开。返回手势结论：双击展开 / 拖动完成 / 普通点击。
    /// </summary>
    public CollapsedDragResult End()
    {
        var wasDragging = _dragging;
        _dragging = false;

        if (!wasDragging)
        {
            return CollapsedDragResult.None;
        }

        if (_dragMoved)
        {
            _lastClick = default;
            return CollapsedDragResult.Dragged;
        }

        // 没拖动 = 一次点击。短时间内连点两次 = 双击展开。
        var now = DateTime.Now;
        if ((now - _lastClick).TotalMilliseconds <= DoubleClickWindow)
        {
            _lastClick = default;
            return CollapsedDragResult.DoubleClicked;
        }

        _lastClick = now;
        return CollapsedDragResult.Clicked;
    }

    /// <summary>
    /// 指针捕获丢失（手指划出窗口 / 系统打断）时的兜底收尾。
    /// </summary>
    public void Cancel()
    {
        _dragging = false;
    }
}

/// <summary>一次收起态指针交互的结论。</summary>
public enum CollapsedDragResult
{
    /// <summary>没有进行中的手势。</summary>
    None,

    /// <summary>发生了拖动（调用方随后按位置模式归位并落盘）。</summary>
    Dragged,

    /// <summary>单击（等待可能的第二次点击）。</summary>
    Clicked,

    /// <summary>双击（展开）。</summary>
    DoubleClicked
}
