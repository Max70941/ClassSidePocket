
using System;
using System.Linq;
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

    // 屏幕 / 分辨率变化后的位置重校（0.12.0.2，BUGS-2026-12-12 #2）
    private bool _screensHooked;
    private DispatcherTimer? _screensDebounce;

    // ---- 上课收边（0.10.9-dev）----
    private bool _docked;                     // 当前处于收边态（把手露在屏内）
    private bool _dockAnimating;              // 收边 / 展开动画进行中
    private PixelPoint _preDockPosition;      // 收边前的位置（Undock 回这里）

    private Window? Win => window();
    private PocketSettings? S => settings();

    /// <summary>当前是否处于上课收边态（收边期间禁止写档——0.10.8 的教训：临时态位置进存档 = 污染）。</summary>
    public bool IsDocked => _docked;

    /// <summary>收边 / 展开动画是否进行中（同样禁止写档与钳制拉回）。</summary>
    public bool IsDockAnimating => _dockAnimating;

    /// <summary>收边前的位置（Undock 的恢复点）。</summary>
    public PixelPoint PreDockPosition => _preDockPosition;

    /// <summary>
    /// 进入收边流程：记住当前位置作为恢复点（重复收边不覆盖首次记录），
    /// 停掉启动位置校正（收边是程序主动摆位，不与启动校正抢窗口）。
    /// 目标位与动画由窗口侧驱动（<see cref="PocketGeometry.DockPosition"/>）。
    /// </summary>
    public void BeginDock()
    {
        if (!_docked)
        {
            var win = Win;
            _preDockPosition = win is null ? new PixelPoint(0, 0) : win.Position;
        }

        _docked = true;
        StopStartupCorrection();
    }

    /// <summary>动画步进时更新动画标志（由窗口侧收边动画驱动）。</summary>
    public void SetDockAnimating(bool animating) => _dockAnimating = animating;

    /// <summary>离开收边态（Undock 已开始，恢复点保留给下次收边）。</summary>
    public void EndDock() => _docked = false;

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
    /// <para>
    /// 0.10.7-dev 追加存档有效性防线（「一直没修好」的根治）：
    /// ① 存档位置不在任何屏幕工作区内 → 视为无效档走默认位置；
    /// ② 磁吸模式下存档 X 恒为「右缘 − 宽 − 边距」的算式结果，(0,0) 只能是启动期污染
    ///    （一体机开机分辨率切换窗口期，Screens 未就绪时钳制把窗口压到原点后落盘），
    ///    直接判废——用户把窗口精确拖到 (0,0) 只可能发生在自由模式。
    /// </para>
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

        // 0.12.0.2（BUGS-2026-12-12 #2）：屏幕枚举未就绪不再直接放弃恢复——
        // 原实现 Primary 为 null 就 return，窗口留在 WM 默认位（收起浮窗重启后跑到右上角）。
        // 退用任一可用工作区 / 1920×1040 兜底，照常恢复存档位。
        HookScreensChanged(win);
        var screen = win.Screens.Primary;
        var fallbackArea = AllWorkingAreas().FirstOrDefault();
        if (screen is null && fallbackArea == default)
        {
            fallbackArea = new PixelRect(0, 0, 1920, 1040);
        }

        // 0.12.0.8：负坐标副屏（左侧 / 上方）合法——不再用 Left/Top >= 0 判存档，
        // 改用独立标记 HasSavedPosition（v12 迁移自旧档）。
        var archiveValid = s.HasSavedPosition;
        if (archiveValid)
        {
            var areas = AllWorkingAreas();
            // 拿不到屏幕信息（areas 为空）时放行旧档，不误伤正常路径
            archiveValid = areas.Length == 0
                || PocketGeometry.IsPositionOnAnyScreen(new PixelPoint(s.Left, s.Top), areas);
            if (archiveValid && s.PositionMode == 1 && s.Left == 0 && s.Top == 0)
            {
                archiveValid = false; // 磁吸模式下 (0,0) 必为污染档
            }
        }

        if (archiveValid)
        {
            SetPosition(new PixelPoint(s.Left, s.Top));
            // 展开态整窗可见（存档可能来自别的屏幕 / 更旧的钳制口径）；
            // 收起态保留 40px 半露手感
            EnsureOnScreen(fullyVisible: !collapsed);
            return;
        }

        SetPosition(PocketGeometry.DefaultPosition(
            win.Width, win.Height, screen?.Scaling ?? 1.0, screen?.WorkingArea ?? fallbackArea));
    }

    /// <summary>
    /// 屏幕 / 分辨率变化后重跑一次位置校验（0.12.0.2，BUGS-2026-12-12 #2）：
    /// 覆盖「启动 5 秒校正期之后才发生分辨率切换」的时序——原实现只有 Restore 一次性恢复，
    /// 校正期一过就无人纠正。防抖 400ms：Screens.Changed 在多屏插拔 / 缩放变更时会连发。
    /// </summary>
    private void HookScreensChanged(Window win)
    {
        if (_screensHooked)
        {
            return;
        }

        _screensHooked = true;
        win.Screens.Changed += (_, _) =>
        {
            if (Win is null)
            {
                return;
            }

            _screensDebounce ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _screensDebounce.Stop();
            _screensDebounce.Tick -= OnScreensSettled;
            _screensDebounce.Tick += OnScreensSettled;
            _screensDebounce.Start();
        };
    }

    private void OnScreensSettled(object? sender, EventArgs e)
    {
        _screensDebounce?.Stop();
        if (IsDocked || _dockAnimating)
        {
            return; // 收边态的位置是临时的，不校正（EnsureRestoredPosition 内部也有同款保护）
        }

        EnsureRestoredPosition();
    }

    /// <summary>
    /// 启动位置校正（ATI「周期重评」思路，0.10.4-dev 新增）：
    /// 窗口打开后的前几秒里，窗口管理器 / 宿主主窗口可能在多个时机覆盖启动位置
    /// （Opened 一次校正挡不住全部）。稳定期内每 500ms 校正一次、共 <see cref="StartupCorrectionTimes"/> 次，
    /// 把窗口拉回存档位置。
    /// <para>
    /// 0.10.7-dev 修两点：
    /// ① 之前「稳定期结束（Arm）即停」导致校正窗口实际只有 0.5~1 秒——宿主更晚的覆盖
    ///    （主窗口重排、主题加载后的重摆）无人纠正；现在跑满全程，不再被 Arm 掐断；
    /// ② 用户新增 <see cref="StopStartupCorrection"/>：拖动收尾 / 设置页改坐标时停止校正，
    ///    防止校正把用户刚摆好的位置又弹回存档点。
    /// </para>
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
            // 次数用完（或中途被用户动作停止）：结束校正
            if (remain <= 0 || _startupCorrection is null)
            {
                _startupCorrection?.Stop();
                _startupCorrection = null;
                return;
            }

            EnsureRestoredPosition();
        };
        _startupCorrection.Start();
    }

    /// <summary>用户明确摆位（拖动收尾 / 设置页改坐标）后调用：校正立即停止，不与用户抢窗口。</summary>
    public void StopStartupCorrection()
    {
        _startupCorrection?.Stop();
        _startupCorrection = null;
    }

    private DispatcherTimer? _startupCorrection;

    /// <summary>启动位置校正次数（500ms × 10 = 前 5 秒兜底）。</summary>
    private const int StartupCorrectionTimes = 10;

    /// <summary>
    /// 窗口打开后校验一次位置：若启动时设置的位置被窗口管理器覆盖了，再拉回来。
    /// （红线 §2①：删掉这步，插件 / 宿主重启后窗口跳屏幕左上角。）
    /// </summary>
    public void EnsureRestoredPosition()
    {
        // 收边态的位置不是存档位置（整窗故意滑出屏），启动校正不得拉回
        if (_docked || _dockAnimating)
        {
            return;
        }

        var win = Win;
        var s = S;
        if (win is null || s is null || !s.HasSavedPosition)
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
    /// <remarks>0.10.7-dev：先停启动校正，否则前 5 秒内在设置页改坐标会被校正弹回存档点。</remarks>
    public void ApplyFromSettings()
    {
        StopStartupCorrection();

        var s = S;
        var win = Win;
        if (s is null || win is null || _docked || _dockAnimating) return;
        if (s.PositionMode == 1)
        {
            ApplyPositionMode();
            return;
        }

        var area = WorkingArea();
        if (area.Width <= 0 || area.Height <= 0)
        {
            // 0.12.0.8：屏幕枚举未就绪（拿不到工作区）时不拿假工作区算默认位；
            // 有存档就先按存档位摆，其余等启动校 / 屏幕变化重校再处理。
            if (s.HasSavedPosition)
            {
                SetPosition(new PixelPoint(s.Left, s.Top));
            }

            return;
        }

        var auto = PocketGeometry.DefaultPosition(win.Width, win.Height, Scaling, area);
        var target = s.HasSavedPosition ? new PixelPoint(s.Left, s.Top) : auto;
        SetPosition(PocketGeometry.ClampToScreen(target, win.Width, win.Height, Scaling, area));
    }

    /// <summary>
    /// 按位置模式摆放窗口：自由 = 只保证不出屏；磁吸右侧 = 贴右缘 + 像素微调。
    /// <paramref name="save"/> 为 true 时顺手把几何写回配置。
    /// </summary>
    public void ApplyPositionMode(bool save = false)
    {
        // 收边态不参与位置模式归位：磁吸会把收边的窗口拉回屏内，与收边语义冲突
        if (_docked || _dockAnimating)
        {
            return;
        }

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
        // 收边态主体故意出屏（只留把手），钳制会把它拉回屏内、毁掉收边
        if (_docked || _dockAnimating)
        {
            return;
        }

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
        // 上课收边是临时态：收边中的位置（含动画中间值）绝不进档，
        // 恢复点在 BeginDock 时已记住，下课 / 悬停拉回后由正常路径落盘
        if (_docked || _dockAnimating)
        {
            return;
        }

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

        // 0.10.7-dev 落盘防线：当前位置与所有屏幕工作区都无交集 = 瞬态垃圾
        // （屏幕枚举异常 / 宿主干扰期的钳制产物），绝不能进档——一次污染
        // 会让之后每次重启都恢复到错位（「重启跳左上角一直没修好」的根因链）。
        // 用户拖动路径有拖动期钳制兜底，不会走到这里被误拦。
        var areas = AllWorkingAreas();
        if (areas.Length > 0 && !PocketGeometry.IsPositionOnAnyScreen(win.Position, areas))
        {
            return;
        }

        s.Left = win.Position.X;
        s.Top = win.Position.Y;
        s.HasSavedPosition = true;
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
            case BoundsTarget.Timetable:
                // 0.12.0.2（BUGS-2026-12-12 #1）：课表专用尺寸写自己的设置组，不污染主尺寸
                if (s.Timetable is not null)
                {
                    s.Timetable.TimetableWidth = win.Width;
                    s.Timetable.TimetableHeight = win.Height;
                }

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

    /// <summary>
    /// 当前屏幕工作区（物理像素）。拿不到 / 尺寸异常时返回 <c>default</c>（宽高 0），
    /// 由 <see cref="PocketGeometry.ClampToScreen"/> 等纯函数按「无法判定，不摆位」处理。
    /// <para>
    /// 0.12.0.8：这里以前兜底成 1920×1040，导致 <see cref="PocketGeometry.ClampToScreen"/>
    /// 的「工作区无效不钳制」保护永远收不到 0；2560 宽的屏上会被假 1920 区域钳回左边。
    /// 需要 1920 画布的纯布局计算（如多窗口网格）在各自调用处单独兜底。
    /// </para>
    /// </summary>
    private PixelRect WorkingArea()
    {
        var win = Win;
        var screen = win is null
            ? null
            : win.Screens.ScreenFromPoint(new PixelPoint(win.Position.X + 20, win.Position.Y + 20)) ?? win.Screens.Primary;
        if (screen is null)
        {
            return default;
        }

        var area = screen.WorkingArea;
        return area.Width <= 0 || area.Height <= 0 ? default : area;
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

    /// <summary>所有屏幕的工作区（物理像素）。拿不到时返回空数组，调用方按「无法判定」放行。</summary>
    private PixelRect[] AllWorkingAreas() =>
        Win?.Screens.All.Select(a => a.WorkingArea).ToArray() ?? Array.Empty<PixelRect>();

    /// <summary>
    /// 所有屏幕的工作区（物理像素）。0.12.0.2 暴露给多窗口布局复用落盘防线与存档判废
    /// （BUGS-2026-12-26 Bug1：multi 模式以前完全没有这两道防线）。
    /// 拿不到时返回空数组，调用方按「无法判定」放行。
    /// </summary>
    public PixelRect[] GetAllWorkingAreas() => AllWorkingAreas();

    /// <summary>
    /// 当前屏幕工作区（物理像素）。拖动手势用它做拖动中的位置钳制；
    /// 跨屏拖动时由调用方在指针滑出已记录区域后重新取一次。
    /// </summary>
    public PixelRect GetWorkingArea() => WorkingArea();
}
