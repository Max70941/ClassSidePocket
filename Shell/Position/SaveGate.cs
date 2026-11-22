namespace ClassSidePocket.Shell.Position;

/// <summary>
/// 位置落盘的启动稳定期闸门（纯逻辑，可无头测试）。
/// </summary>
/// <remarks>
/// 0.10.1 位置根治（ATI 同款「稳定期」）：HWND 刚创建时的默认级联位、
/// <c>SizeToContent</c> 测量重定位、窗口管理器对越界位置的钳制，都是启动瞬态；
/// 此期间把位置写回设置会把存档污染成垃圾值，表现为重启后跳错位置。
/// 规则：窗口打开后 <see cref="WarmupMilliseconds"/> 毫秒内 <see cref="TryPass"/>
/// 一律拦下（只记 pending），到点 <see cref="Arm"/> 后补报一次——
/// 把系统对越界位置的钳制结果落库；用户拖动（force）不受稳定期限制。
/// </remarks>
public sealed class SaveGate
{
    /// <summary>稳定期长度（毫秒）。</summary>
    public const int WarmupMilliseconds = 1000;

    private bool _armed;
    private bool _hasPending;
    private BoundsTarget _pendingTarget;

    /// <summary>稳定期是否已过（闸门是否放行）。</summary>
    public bool IsOpen => _armed;

    /// <summary>稳定期内是否拦下过保存（到点要补报）。</summary>
    public bool HasPendingSave => _hasPending;

    /// <summary>
    /// 请求落盘。返回 true = 放行；false = 稳定期内被拦下（pending 已记录，等 Arm 后补报）。
    /// </summary>
    public bool TryPass(BoundsTarget target, bool force)
    {
        if (force || _armed)
        {
            return true;
        }

        _hasPending = true;
        _pendingTarget = target; // 多次请求只保留最后一次（最新意图）
        return false;
    }

    /// <summary>稳定期到点。返回待补报的 target（没有拦下过则返回 null）。</summary>
    public BoundsTarget? Arm()
    {
        _armed = true;
        if (!_hasPending)
        {
            return null;
        }

        _hasPending = false;
        return _pendingTarget;
    }
}
