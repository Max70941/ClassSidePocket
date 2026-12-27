using System;
using Avalonia.Controls;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;
using ClassIsland.Shared.Enums;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Bridge;
using ClassSidePocket.Shell.Position;

namespace ClassSidePocket.Shell.DisplayPolicy;

/// <summary>
/// 显示策略服务：0 = 常显（不受主程序影响），1 = 跟随主界面显隐，2 = 自定义（上课行为三选一）。
/// </summary>
/// <remarks>
/// 红线（HANDOFF §2⑦）：显示策略是三态不是布尔，退回布尔会丢掉「上课时隐藏」。
/// 「上课」判定与下课提醒一致：<see cref="TimeState.OnClass"/>；事件源 OnClass / OnBreakingTime / OnAfterSchool。
/// </remarks>
/// <remarks>
/// 0.10.9-dev 显隐根治（修「跟随主界面从不触发」）：
/// ① mode 1 读数源从 <c>mainWindow.IsVisible</c> 换成 <see cref="HostBridge.GetHostContentVisible"/>——
///    CI 2.x 隐藏主界面不 Hide() 窗口，只把内容根 GridRoot.IsVisible 置 false，窗口恒可见，
///    旧读数永远判「主界面可见」，这条策略从诞生起就没生效过；
/// ② 轮询 300ms → 60ms（只是一次属性读，与 ATI FollowHost 的 50ms 对齐）；
/// ③ mode 2 语义升级为「自定义」：<see cref="PocketSettings.ClassBehavior"/> 三选一
///    （保持显示 / 自动隐藏 / 收到屏幕右缘），收边走 <see cref="IDockController"/>；
/// ④ <see cref="ToggleMainWindow"/> 改为翻转宿主 IsMainWindowVisible 设置（CI 的正规开关路径），
///    不再硬 Hide/Show 宿主主窗。
/// </remarks>
public sealed class DisplayPolicyService(
    Func<PocketSettings?> settings,
    Func<Window?> window,
    Action? onShown = null,
    Func<bool>? isBusy = null,
    IDockController? dock = null,
    Func<(int Mode, int Behavior)>? policy = null)
{
    private ILessonsService? _lessons;
    private bool _lastMainVisible = true;
    private bool _mainVisibleInitialized;

    /// <summary>
    /// 用户通过托盘「隐藏」主动藏起了面板（0.10.6-dev）。置位后所有自动恢复路径
    /// （上课结束轮询、下课事件、提醒结束恢复、策略重评）都不再把窗口拉回来。
    /// 托盘「显示」清除该标志。
    /// </summary>
    private bool _userHidden;

    /// <summary>
    /// 本节课不再自动收边（0.10.9-dev）：用户在上课期间拖动窗口 = 明确的位置意图，
    /// 不置位的话 60ms 后轮询又会把窗口收回右缘（拖了等于白拖）。上课事件重入时重置。
    /// </summary>
    private bool _dockSuppressed;

    /// <summary>
    /// 本节课不再自动隐藏（0.12.0.2，BUGS-2026-12-26 Bug2）：上课中用户从托盘 / 把手唤醒窗口
    /// = 明确意图，不置位的话 60ms 轮询的 case 1 会立刻把窗口再藏回去。上课事件重入时重置。
    /// </summary>
    private bool _hiddenSuppressed;

    /// <summary>设置 / 清除「用户手动隐藏」标志（PocketPlugin.ShowPocket / HidePocket 调用）。</summary>
    public void SetUserHidden(bool hidden) => _userHidden = hidden;

    /// <summary>用户明确摆位（拖动收尾）后调用：本节课不再自动收边，下课 / 下次上课时重置。</summary>
    public void SuppressDockForCurrentClass() => _dockSuppressed = true;

    /// <summary>本节课是否已被用户压制自动收边（Peek 的 800ms 自动收回前要查）。</summary>
    public bool IsDockSuppressed => _dockSuppressed;

    /// <summary>用户手动唤醒（托盘「显示」/ 点击把手）后调用：本节课不再自动隐藏。</summary>
    public void SuppressHiddenForCurrentClass() => _hiddenSuppressed = true;

    // 60ms：一次属性读 + 一次枚举比较，成本可忽略；与 ATI FollowHost 的 50ms 同档
    private readonly DispatcherTimer _mainWindowTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };

    private Window? Win => window();
    private PocketSettings? S => settings();

    private int DisplayMode => policy?.Invoke().Mode is { } mode
        ? Math.Clamp(mode, 0, 2)
        : Math.Clamp(S?.DisplayMode ?? 1, 0, 2);

    /// <summary>「自定义」策略下的上课行为：0 保持显示 / 1 自动隐藏 / 2 收到屏幕右缘。默认 1 兼容老存档。</summary>
    private int ClassBehavior => policy?.Invoke().Behavior is { } behavior
        ? Math.Clamp(behavior, 0, 2)
        : Math.Clamp(S?.ClassBehavior ?? 1, 0, 2);

    /// <summary>
    /// 订阅宿主的上课 / 课间 / 放学事件，启动主界面轮询。窗口 OnLoaded 时调用。
    /// </summary>
    public void Start()
    {
        TryAttachLessons();

        _mainWindowTimer.Tick += OnDisplayTick;
        _mainWindowTimer.Start();

        Apply();
    }

    /// <summary>
    /// 尝试获取 LessonsService 并挂事件；失败（服务未注册 / 不在 CI 里）静默留给轮询重试。
    /// </summary>
    private void TryAttachLessons()
    {
        try
        {
            _lessons = IAppHost.GetService<ILessonsService>();
            _lessons.OnClass += OnClassStarted;
            _lessons.OnBreakingTime += OnClassEnded;
            _lessons.OnAfterSchool += OnClassEnded; // 放学后也恢复显示
        }
        catch
        {
            _lessons = null; // 不在 ClassIsland 里（单元测试等），忽略
        }
    }

    public void Stop()
    {
        if (_lessons is not null)
        {
            _lessons.OnClass -= OnClassStarted;
            _lessons.OnBreakingTime -= OnClassEnded;
            _lessons.OnAfterSchool -= OnClassEnded;
            _lessons = null;
        }

        _mainWindowTimer.Tick -= OnDisplayTick;
        _mainWindowTimer.Stop();
    }

    /// <summary>
    /// 60ms 轮询统一入口：按当前策略重评一次可见性。
    /// mode 1 = 主界面可见性变化检测；mode 2 = 上课时间段兜底重评。
    /// </summary>
    private void OnDisplayTick(object? sender, EventArgs e)
    {
        // LessonsService 惰性重试：Start() 时 CI 可能还没注册好服务（插件加载早于宿主），
        // 拿不到就整个会话都不显隐。轮询里持续重试，拿到即挂事件。
        if (_lessons is null)
        {
            TryAttachLessons();
        }

        switch (DisplayMode)
        {
            case 1:
                SyncWithMainWindow();
                break;
            case 2:
                SyncClassVisibility();
                break;
        }
    }

    /// <summary>
    /// 上课 / 课间 / 放学事件的即时入口。0.10.6-dev 收口：三条触发路径（事件、轮询、
    /// 策略重评）全部走 <see cref="SyncClassVisibility"/> 同一份判定——事件只负责比轮询快，
    /// 不负责另一套逻辑。
    /// </summary>
    private void OnClassStarted(object? sender, EventArgs e)
    {
        _dockSuppressed = false; // 新一节课重新允许自动收边
        _hiddenSuppressed = false; // 新一节课重新允许自动隐藏
        SyncClassVisibility();
    }

    private void OnClassEnded(object? sender, EventArgs e) => SyncClassVisibility();

    /// <summary>
    /// 当前是否处于上课时间段。
    /// 用 CI 状态机 <see cref="TimeState.OnClass"/> 判定（与上课提醒同一口径），
    /// 不读 CurrentTimeLayoutItem——空项的 TimeType 默认值恰为 0（=上课），会造成误隐藏。
    /// </summary>
    public bool IsInClassTime()
    {
        try
        {
            return _lessons?.CurrentState == TimeState.OnClass;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 「自定义」策略的唯一判定入口（事件、轮询、策略重评三条路径共用）。
    /// 期望可见 = 非上课 且 用户未手动隐藏；上课行为按 <see cref="ClassBehavior"/> 三选一。
    /// 拖动 / 弹层进行中不执行隐藏或收边（打断手势还要恢复位置），等下一轮重评。
    /// </summary>
    public void SyncClassVisibility()
    {
        if (DisplayMode != 2)
        {
            return;
        }

        var win = Win;
        if (win is null)
        {
            return;
        }

        // 用户手动隐藏期间一律不动（托盘「显示」负责恢复）
        if (_userHidden)
        {
            return;
        }

        if (!IsInClassTime())
        {
            // 非上课：回正常态——隐藏的显示、收边的还原
            if (dock is { IsDocked: true })
            {
                dock.Undock();
            }

            if (!win.IsVisible)
            {
                Restore();
            }

            return;
        }

        if (!win.IsVisible)
        {
            return; // 上课中已被用户 / 其它路径隐藏，保持
        }

        if (isBusy?.Invoke() == true)
        {
            return; // 拖动 / 弹层中不动作，拖完（或关掉弹层）由轮询补上
        }

        switch (ClassBehavior)
        {
            case 0: // 保持显示：不干预
                break;

            case 1: // 自动隐藏（0.10.8 及以前 mode 2 的原语义）
                if (win.IsVisible && !_hiddenSuppressed)
                {
                    win.Hide();
                }

                break;

            case 2: // 收到屏幕右缘（悬停把手可拉回，离开 800ms 再收）
                if (!_dockSuppressed)
                {
                    dock?.DockToEdge();
                }

                break;
        }
    }

    /// <summary>
    /// 显示面板并当场校正层级。Show() 之后窗口落在普通层，置底设置下会闪现在
    /// 课件 / 主窗口前面，靠窗口秒级 Tick 补压会有 ~1s 的错层窗口期。
    /// 用户手动隐藏期间不恢复（见 <see cref="_userHidden"/>）。
    /// </summary>
    private void Restore()
    {
        var win = Win;
        if (win is null || win.IsVisible || _userHidden)
        {
            return;
        }

        // 防御（0.10.9-dev 补缝）：隐藏期间窗口可能带着上课收边态（mode 1 下宿主隐藏
        // 会把收边中的窗口一并 Hide）。还原位置再显示，否则窗口会出现在右缘把手位。
        if (dock is { IsDocked: true })
        {
            dock.Undock(instant: true);
        }

        win.Show();
        onShown?.Invoke();
    }

    /// <summary>
    /// 按显示策略立即校正一次可见性（设置页切换策略后调用，也用于启动时的初始状态）。
    /// </summary>
    public void Apply()
    {
        var win = Win;
        if (win is null)
        {
            return;
        }

        // 离开「自定义」策略时解除上课收边（0.10.9-dev 补缝）：收边是 mode 2 独有的语义，
        // 切到常显 / 跟随主界面后没有任何路径再负责还原——SyncClassVisibility 对非 mode 2
        // 直接短路，下课事件也进不来，不处理窗口会永远停在把手位。
        if (DisplayMode != 2 && dock is { IsDocked: true })
        {
            dock.Undock(instant: true);
        }

        switch (DisplayMode)
        {
            case 0: // 常显
                if (!win.IsVisible)
                {
                    Restore();
                }

                break;

            case 1: // 跟随主界面（0.10.9-dev：读数源换成宿主内容根口径）
                var hostVisible = HostBridge.GetHostContentVisible();
                if (hostVisible is { } v)
                {
                    if (v && !win.IsVisible)
                    {
                        Restore();
                    }
                    else if (!v && win.IsVisible)
                    {
                        win.Hide();
                    }

                    _lastMainVisible = v;
                    _mainVisibleInitialized = true;
                }

                break;

            case 2: // 自定义（也走期望重评，与轮询同一份逻辑）
                SyncClassVisibility();
                break;
        }
    }

    /// <summary>
    /// 轮询宿主主界面可见性（60ms），只在「跟随主界面」策略下工作。
    /// 0.10.9-dev：读数源从 Window.IsVisible 换成内容根口径（见类注释）——
    /// CI 2.x 隐藏主界面窗口恒可见，旧读数让这条策略从未触发过。
    /// </summary>
    public void SyncWithMainWindow()
    {
        if (DisplayMode != 1)
        {
            return;
        }

        var win = Win;
        if (win is null)
        {
            return;
        }

        var visible = HostBridge.GetHostContentVisible();
        if (visible is null)
        {
            return; // 拿不到宿主主窗（早期启动 / 非 CI）：保持现状
        }

        var v = visible.Value;
        if (!_mainVisibleInitialized)
        {
            _lastMainVisible = v;
            _mainVisibleInitialized = true;
            return;
        }

        if (v == _lastMainVisible)
        {
            return;
        }

        _lastMainVisible = v;

        if (v)
        {
            if (!win.IsVisible)
            {
                Restore();
            }
        }
        else if (win.IsVisible)
        {
            win.Hide();
        }
    }

    /// <summary>
    /// 显示 / 隐藏 ClassIsland 主界面（控制面板卡的「显示 / 隐藏主界面」入口）。
    /// 0.10.9-dev：改为翻转宿主的 IsMainWindowVisible 设置——CI 2.x 自己从不 Hide 主窗，
    /// 主界面右键菜单也是翻转这个设置；硬 Hide 会把宿主的可见性绑定和置底逻辑搞乱。
    /// </summary>
    public void ToggleMainWindow(Action<string>? onMissing = null)
    {
        if (!HostBridge.ToggleHostMainWindow())
        {
            onMissing?.Invoke("当前宿主不支持切换主界面显隐");
        }

        _mainVisibleInitialized = false; // 下轮轮询重新对齐
    }

    /// <summary>
    /// 下课提醒结束后恢复显示：不抢焦点，只在被显隐策略顺带隐藏时重新显示出来。
    /// </summary>
    public void RestoreAfterReminder()
    {
        var win = Win;
        if (win is null)
        {
            return;
        }

        switch (DisplayMode)
        {
            case 1:
                _mainVisibleInitialized = false;
                SyncWithMainWindow();
                break;
            case 2:
                SyncClassVisibility();
                break;
        }

        if (!win.IsVisible && dock is not { IsDocked: true })
        {
            var hostVisible = HostBridge.GetHostContentVisible() ?? true;
            if (hostVisible)
            {
                Restore();
            }
        }
    }
}
