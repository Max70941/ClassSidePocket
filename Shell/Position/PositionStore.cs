
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Geometry;
using ClassSidePocket.Messaging;

namespace ClassSidePocket.Shell.Position;

/// <summary>
/// 位置与尺寸的读写中枢：恢复存档、保存存档、磁吸 / 钳制、位置模式。
/// </summary>
/// <remarks>
/// 红线（HANDOFF §2①）：窗口管理器可能在 <c>OnLoaded</c> 之后覆盖窗口位置，
/// 所以恢复后要二次校验（<see cref="EnsureRestoredPosition"/>），删了就跳左上角。
/// </remarks>
public sealed class PositionStore(
    Func<PocketSettings?> settings,
    Func<Window?> window,
    Action persist,                  // 把设置写盘（PocketPlugin.SaveSettings）
    PocketBus bus)
{
    private bool _snapping;          // 程序主动摆位中：位置事件不触发保存
    private readonly SaveGate _saveGate = new(); // 启动稳定期（ATI 同款，防瞬态污染存档）

    private Window? Win => window();
    private PocketSettings? S => settings();

    /// <summary>当前窗口的缩放比（所在屏幕优先，取不到退主屏 / 1.0）。</summary>
    public double Scaling
    {
        get
        {
            var win = Win;
            var screen = win is null
                ? null
                : win.Screens.ScreenFromPoint(new PixelPoint(win.Position.X + 10, win.Position.Y + 10)) ?? win.Screens.Primary;
            var scale = screen?.Scaling ?? 1.0;
            return scale <= 0 ? 1.0 : scale;
        }
    }

    /// <summary>程序正在摆位（磁吸 / 恢复存档），外部看到的 PositionChanged 不要当成用户拖动。</summary>
    public bool IsSnapping => _snapping;

    /// <summary>按存档恢复尺寸与位置。启动时（OnLoaded）调用一次。</summary>
    /// <remarks>
    /// 0.10.4-dev 修「重启回左上角」：摆位一律走 <see cref="SetPosition"/>（程序摆位语义，
    /// PositionChanged 不触发保存）。之前直接给 win.Position 赋值，启动摆位被当成用户拖动
    /// → SaveGate 记 pending → 稳定期结束补报时把 WM 尚未稳定的瞬态位置写进存档，
    /// 一次污染之后每次重启都恢复到错位。
    /// </remarks>
    public void Restore(bool collapsed, double collapsedSize)
    {
        var win = Win;
        var s = S;
        if (win is null || s is null)
        {
            return;
        }

        if (collapsed)
        {
            // 收起状态：窗口本身就是小方块，记住的展开尺寸留给展开时用
            win.MinWidth = 0;
            win.MinHeight = 0;
            win.Width = collapsedSize;
            win.Height = collapsedSize;
        }
        else
        {
            var w = Math.Max(240, s.Width);
            var h = Math.Max(260, s.Height);
            win.Width = w;
            win.Height = h;
        }

        var screen = win.Screens.Primary;
        if (screen is null)
        {
            return;
        }

        if (s.Left >= 0 && s.Top >= 0)
        {
            SetPosition(new PixelPoint(s.Left, s.Top));
            // 展开态整窗可见（存档可能来自别的屏幕 / 更旧的钳制口径）；
            // 收起态保留 40px 半露手感
            EnsureOnScreen(fullyVisible: !collapsed);
            return;
        }

        SetPosition(PocketGeometry.DefaultPosition(win.Width, win.Height, screen.Scaling, screen.WorkingArea));
    }

    /// <summary>
    /// 启动位置校正（ATI「周期重评」思路，0.10.4-dev 新增）：
    /// 窗口打开后的前几秒里，窗口管理器 / 宿主主窗口可能在多个时机覆盖启动位置
    /// （Opened 一次校正挡不住全部）。稳定期内每 500ms 校正一次、共 8 次，
    /// 把窗口拉回存档位置；稳定期结束（<see cref="ArmAfterWarmup"/>）即停。
    /// </summary>
    public void BeginStartupCorrection()
    {
        if (_startupCorrection is not null)
        {
            return;
        }

        var remain = StartupCorrectionTimes;
        _startupCorrection = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _startupCorrection.Tick += (_, _) =>
        {
            remain--;
            // 稳定期已结束（开闸落盘）或次数用完：停止校正
            if (remain <= 0 || _saveGate.IsOpen)
            {
                _startupCorrection!.Stop();
                _startupCorrection = null;
                return;
            }

            EnsureRestoredPosition();
        };
        _startupCorrection.Start();
    }

    private DispatcherTimer? _startupCorrection;

    /// <summary>启动位置校正次数（500ms × 8 = 前 4 秒兜底）。</summary>
    private const int StartupCorrectionTimes = 8;

    /// <summary>
    /// 窗口打开后校验一次位置：若启动时设置的位置被窗口管理器覆盖了，再拉回来。
    /// （红线 §2①：删掉这步，插件 / 宿主重启后窗口跳屏幕左上角。）
    /// </summary>
    public void EnsureRestoredPosition()
    {
        var win = Win;
        var s = S;
        if (win is null || s is null || s.Left < 0 || s.Top < 0)
        {
            return;
        }

        var expected = new PixelPoint(s.Left, s.Top);
        if (win.Position != expected)
        {
            SetPosition(PocketGeometry.ClampToScreen(expected, win.Width, win.Height, Scaling, WorkingArea()));
        }
    }

    /// <summary>设置页改了 X / Y 之后，把窗口挪过去。</summary>
    public void ApplyFromSettings()
    {
        var s = S;
        if (s is null || s.Left < 0 || s.Top < 0)
        {
            return;
        }

        SetPosition(PocketGeometry.ClampToScreen(new PixelPoint(s.Left, s.Top), Win?.Width ?? 320, Win?.Height ?? 240, Scaling, WorkingArea()));
    }

    /// <summary>
    /// 按位置模式摆放窗口：自由 = 只保证不出屏；磁吸右侧 = 贴右缘 + 像素微调。
    /// <paramref name="save"/> 为 true 时顺手把几何写回配置。
    /// </summary>
    public void ApplyPositionMode(bool save = false)
    {
        var s = S;
        var win = Win;
        if (s is null || win is null)
        {
            return;
        }

        if (s.PositionMode == 1)
        {
            SetPosition(PocketGeometry.SnapRight(
                win.Position, win.Width, Scaling, WorkingArea(), s.SnapOffsetX, s.SnapTop));
        }
        else
        {
            EnsureOnScreen();
        }

        if (save)
        {
            Save();
        }
    }

    /// <summary>设置页改了磁吸参数后立即套用（不落盘，由调用方决定）。</summary>
    public void ApplyPositionFromSettings()
    {
        var s = S;
        if (s is not null && s.PositionMode == 1)
        {
            ApplyPositionMode();
        }
        else
        {
            EnsureOnScreen();
        }
    }

    /// <summary>
    /// 确保窗口不出工作区。
    /// <paramref name="fullyVisible"/> = false（默认）：至少 40px 在工作区内（收起态口径，允许半露）；
    /// true：整窗可见（正常态口径，见 <see cref="PocketGeometry.ClampToScreen"/>）。
    /// </summary>
    public void EnsureOnScreen(bool fullyVisible = false)
    {
        var win = Win;
        if (win is null)
        {
            return;
        }

        var clamped = PocketGeometry.ClampToScreen(win.Position, win.Width, win.Height, Scaling, WorkingArea(), allowPartialEdge: !fullyVisible);
        if (clamped != win.Position)
        {
            SetPosition(clamped);
        }
    }

    /// <summary>保持右缘不动套用新尺寸（收起 / 展开 / 紧凑切换共用）。</summary>
    public void ApplySizeKeepingRightEdge(double newWidth, double newHeight)
    {
        var win = Win;
        if (win is null)
        {
            return;
        }

        var scale = Scaling;
        var target = PocketGeometry.KeepRightEdge(win.Position, win.Width, newWidth, scale);
        win.Width = newWidth;
        win.Height = newHeight;
        SetPosition(target);
        EnsureOnScreen();
    }

    /// <summary>本次保存要把当前几何写进哪一组尺寸字段（枚举本体见 <see cref="BoundsTarget"/>）。</summary>
    /// <summary>
    /// 把当前几何写回配置并广播（拖动 / 缩放结束、收起展开、重启前）。
    /// </summary>
    /// <param name="target">写哪一组尺寸字段。</param>
    /// <param name="force">true = 绕过启动稳定期立即落盘（用户拖动等明确意图）。</param>
    public void Save(BoundsTarget target = BoundsTarget.Normal, bool force = false)
    {
        // 启动稳定期：HWND 刚创建的级联位 / 测量重定位 / 管理器钳制都是瞬态值，
        // 此时落盘会污染存档（重启跳错位）。拦下只记 pending，到点补报一次。
        if (!_saveGate.TryPass(target, force))
        {
            return;
        }

        var win = Win;
        var s = S;
        if (win is null || s is null)
        {
            return;
        }

        s.Left = win.Position.X;
        s.Top = win.Position.Y;
        s.SnapTop = s.PositionMode == 1 ? win.Position.Y : -1;

        switch (target)
        {
            case BoundsTarget.Normal:
                s.Width = win.Width;
                s.Height = win.Height;
                break;
            case BoundsTarget.Compact:
                s.CompactWidth = win.Width;
                s.CompactHeight = win.Height;
                break;
        }

        persist();
        bus.Publish(new WindowBoundsChangedMessage());
    }

    /// <summary>程序主动摆位（不触发保存语义）。</summary>
    public void SetPosition(PixelPoint position)
    {
        var win = Win;
        if (win is null)
        {
            return;
        }

        _snapping = true;
        try
        {
            win.Position = position;
        }
        finally
        {
            _snapping = false;
        }
    }

    /// <summary>窗口的 PositionChanged 是否代表用户拖动（程序摆位时为 false）。</summary>
    public bool IsUserMove => !_snapping;

    private PixelRect WorkingArea()
    {
        var win = Win;
        var screen = win is null
            ? null
            : win.Screens.ScreenFromPoint(new PixelPoint(win.Position.X + 20, win.Position.Y + 20)) ?? win.Screens.Primary;
        return screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1040);
    }

    /// <summary>拖动结束后按位置模式归位并落盘（拖动 / 缩放的统一收尾）。</summary>
    public void Settle()
    {
        ApplyPositionMode(save: true);
    }

    /// <summary>
    /// 启动稳定期到点（窗口打开 <see cref="SaveGate.WarmupMilliseconds"/>ms 后由窗口调用）：
    /// 放行落盘，并把稳定期内拦下的最后一次位置补报一次——
    /// 把窗口管理器对越界位置的钳制结果落库（ATI 同款「到点补报」）。
    /// </summary>
    public void ArmAfterWarmup()
    {
        if (_saveGate.IsOpen)
        {
            return;
        }

        var pending = _saveGate.Arm();
        if (pending is not null)
        {
            Save(pending.Value);
        }
    }

    /// <summary>当前是否还在启动稳定期内（稳定期内 Save 只记 pending 不落盘）。</summary>
    public bool IsInWarmup => !_saveGate.IsOpen;

    /// <summary>
    /// 当前屏幕工作区（物理像素）。拖动手势用它做拖动中的位置钳制；
    /// 跨屏拖动时由调用方在指针滑出已记录区域后重新取一次。
    /// </summary>
    public PixelRect GetWorkingArea() => WorkingArea();
}
