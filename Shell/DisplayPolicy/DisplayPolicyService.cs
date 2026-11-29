using System;
using Avalonia.Controls;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;
using ClassIsland.Shared.Enums;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Bridge;

namespace ClassSidePocket.Shell.DisplayPolicy;

/// <summary>
/// 显示策略服务：0 = 常显（不受主程序影响），1 = 跟随主界面显隐，2 = 上课时自动隐藏。
/// </summary>
/// <remarks>
/// 红线（HANDOFF §2⑦）：显示策略是三态不是布尔，退回布尔会丢掉「上课时隐藏」。
/// 「上课」判定与下课提醒一致：TimeType == 0；事件源 OnClass / OnBreakingTime / OnAfterSchool。
/// </remarks>
/// <remarks>
/// 0.10.4-dev 显隐修正：①「上课」判定改用 <c>CurrentState == TimeState.OnClass</c>——
/// 之前用 <c>CurrentTimeLayoutItem?.TimeType == 0</c>，CI 在边界时刻可能返回空项
/// （Empty 的 TimeType 默认枚举值恰好是 0 = 上课），导致放学后/无课时段被误判为
/// "正在上课"而隐藏；②LessonsService 获取失败不再永远放弃，轮询里惰性重试——
/// 插件加载早于 CI 服务注册时，之前整个会话都不会再拿到服务（表现为上课从不隐藏）。
/// </remarks>
public sealed class DisplayPolicyService(
    Func<PocketSettings?> settings,
    Func<Window?> window,
    Action? onShown = null,
    Func<bool>? isBusy = null)
{
    private ILessonsService? _lessons;
    private bool _lastMainVisible = true;
    private bool _mainVisibleInitialized;

    /// <summary>
    /// 用户通过托盘「隐藏」主动藏起了面板（0.10.6-dev）。置位后所有自动恢复路径
    /// （上课结束轮询、下课事件、提醒结束恢复、策略重评）都不再把窗口拉回来——
    /// 之前「上课时隐藏」模式每 300ms 重评「非上课就该显示」，托盘刚藏掉立刻被 Restore，
    /// 表现为手动隐藏失效 / 窗口自己弹回来。托盘「显示」清除该标志。
    /// </summary>
    private bool _userHidden;

    /// <summary>设置 / 清除「用户手动隐藏」标志（PocketPlugin.ShowPocket / HidePocket 调用）。</summary>
    public void SetUserHidden(bool hidden) => _userHidden = hidden;

    private readonly DispatcherTimer _mainWindowTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };

    private Window? Win => window();
    private PocketSettings? S => settings();

    private int DisplayMode => Math.Clamp(S?.DisplayMode ?? 1, 0, 2);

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
    /// 300ms 轮询统一入口：按当前策略重评一次可见性。
    /// mode 1 = 主界面可见性变化检测；mode 2 = 上课时间段兜底重评。
    /// </summary>
    private void OnDisplayTick(object? sender, EventArgs e)
    {
        // LessonsService 惰性重试：Start() 时 CI 可能还没注册好服务（插件加载早于宿主），
        // 拿不到就整个会话都不显隐。每 300ms 再试一次，拿到即挂事件。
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
    /// 上课 / 课间 / 放学事件的即时入口。0.10.6-dev 收口：三条触发路径（事件、300ms 轮询、
    /// 策略重评）全部走 <see cref="SyncClassVisibility"/> 同一份「期望可见性」判定——
    /// 之前事件路径直接 Hide/Restore，绕过了「拖动中不隐藏」和「用户手动隐藏」两条保护，
    /// 上课铃响时正在拖窗口会被硬藏、手动藏掉的窗口下课又被拉回来。
    /// 事件只负责比轮询快，不负责另一套逻辑。
    /// </summary>
    private void OnClassStarted(object? sender, EventArgs e) => SyncClassVisibility();

    private void OnClassEnded(object? sender, EventArgs e) => SyncClassVisibility();

    /// <summary>
    /// 当前是否处于上课时间段。
    /// 0.10.4-dev：改用 CI 状态机 <see cref="TimeState.OnClass"/> 判定（与上课提醒同一口径），
    /// 不再读 CurrentTimeLayoutItem——空项的 TimeType 默认值恰为 0（=上课），会造成误隐藏。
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
    /// 「上课时隐藏」的唯一判定入口（事件、轮询、策略重评三条路径共用）：
    /// 期望可见 = 非上课 且 用户未手动隐藏；期望 ≠ 实际才动作。
    /// 拖动 / 弹层进行中不执行隐藏（打断手势还要恢复位置），等下一轮重评。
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

        var desiredVisible = !IsInClassTime() && !_userHidden;
        if (win.IsVisible == desiredVisible)
        {
            return; // 期望与实际一致，零动作（这是「不闪」的关键：不做无谓的 Show/Hide）
        }

        if (!desiredVisible && isBusy?.Invoke() == true)
        {
            return; // 拖动中不藏窗口，拖完 300ms 内会被本轮重评补上
        }

        if (desiredVisible)
        {
            Restore();
        }
        else
        {
            win.Hide();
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

        switch (DisplayMode)
        {
            case 0: // 常显
                if (!win.IsVisible)
                {
                    Restore();
                }
                break;

            case 1: // 跟随主界面
                var main = HostBridge.GetMainWindow();
                if (main is not null)
                {
                    if (main.IsVisible && !win.IsVisible)
                    {
                        Restore();
                    }
                    else if (!main.IsVisible && win.IsVisible)
                    {
                        win.Hide();
                    }

                    _lastMainVisible = main.IsVisible;
                    _mainVisibleInitialized = true;
                }
                break;

            case 2: // 上课时隐藏（也走期望重评，与轮询同一份逻辑）
                SyncClassVisibility();
                break;
        }
    }

    /// <summary>
    /// 轮询主界面可见性（300ms），只在「跟随主界面」策略下工作。
    /// </summary>
    public void SyncWithMainWindow()
    {
        if (DisplayMode != 1)
        {
            return;
        }

        var win = Win;
        var mainWindow = HostBridge.GetMainWindow();
        if (win is null || mainWindow is null)
        {
            return;
        }

        var visible = mainWindow.IsVisible;
        if (!_mainVisibleInitialized)
        {
            _lastMainVisible = visible;
            _mainVisibleInitialized = true;
            return;
        }

        if (visible == _lastMainVisible)
        {
            return;
        }

        _lastMainVisible = visible;

        if (visible)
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
    /// </summary>
    public void ToggleMainWindow(Action<string>? onMissing = null)
    {
        var mainWindow = HostBridge.GetMainWindow();
        if (mainWindow is null)
        {
            onMissing?.Invoke("找不到主窗口");
            return;
        }

        if (mainWindow.IsVisible)
        {
            mainWindow.Hide();
        }
        else
        {
            mainWindow.Show();
            mainWindow.Activate();
        }

        _lastMainVisible = mainWindow.IsVisible;
        _mainVisibleInitialized = true;
    }

    /// <summary>
    /// 下课提醒结束后恢复显示：不抢焦点，只在被「跟随主界面」顺带隐藏时重新显示出来。
    /// </summary>
    public void RestoreAfterReminder()
    {
        var win = Win;
        if (win is null)
        {
            return;
        }

        _mainVisibleInitialized = false;
        SyncWithMainWindow();

        if (!win.IsVisible)
        {
            var mainWindow = HostBridge.GetMainWindow();
            if (mainWindow is null || mainWindow.IsVisible)
            {
                Restore();
            }
        }
    }
}
