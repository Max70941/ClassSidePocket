using System;
using System.Diagnostics;
using Avalonia;

namespace ClassSidePocket.Shell.Drag;

/// <summary>
/// 拖动位置的节拍器：事件层只记待提交位置（纯内存写，事件再密也不贵），
/// 提交层由窗口挂到渲染帧上——一次渲染周期至多一次 SetWindowPos，
/// 位置与画面同一合成帧呈现。
/// </summary>
/// <remarks>
/// 0.10.1 拖动根治：acrylic 磨砂下，位置由 Win32 <c>SetWindowPos</c> 即时提交、
/// 背景由渲染管线另一拍提交，两拍错开就是肉眼可见的背景错位抖动（ATI §4：
/// 「磨砂材质下先记 pending，由渲染帧钩子同帧提交，否则必抖」）。
/// 兜底节流用 <see cref="Stopwatch"/> 时基——<c>Environment.TickCount</c> 分辨率
/// ~15.6ms，拿来做 &lt;16ms 判断会稳定跳拍、锁 32fps（ATI 踩过的坑，红线级）。
/// </remarks>
public sealed class DragPositionPacer
{
    private PixelPoint? _pending;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _lastSubmit;
    private readonly TimeSpan _fallbackInterval;

    /// <param name="fallbackInterval">帧回调不可用时的兜底节流间隔（建议 = 所在屏帧间隔的一半，60Hz → 8.3ms）。</param>
    public DragPositionPacer(TimeSpan fallbackInterval)
    {
        _fallbackInterval = fallbackInterval;
    }

    /// <summary>记下待提交位置（同一帧内多次移动只保留最新值，天然去重）。</summary>
    public void Post(PixelPoint position)
    {
        _pending = position;
    }

    /// <summary>是否有位置等着提交。</summary>
    public bool HasPending => _pending is not null;

    /// <summary>
    /// 渲染帧回调里取走待提交位置。帧率天然就是提交上限，无需再节流。
    /// </summary>
    public PixelPoint? TakeForFrame()
    {
        if (_pending is not { } p)
        {
            return null;
        }

        _pending = null;
        _lastSubmit = _clock.Elapsed;
        return p;
    }

    /// <summary>
    /// 帧回调不可用时的兜底取法：节流窗口内不动（pending 保留，间隔到了再取）。
    /// </summary>
    public PixelPoint? TakeThrottled()
    {
        if (_pending is not { } p)
        {
            return null;
        }

        if (_clock.Elapsed - _lastSubmit < _fallbackInterval)
        {
            return null;
        }

        _pending = null;
        _lastSubmit = _clock.Elapsed;
        return p;
    }
}
