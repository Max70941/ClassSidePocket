using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using ClassSidePocket.Cards;
using ClassSidePocket.Models;
using ClassSidePocket.Messaging;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Shell.Bridge;
using ClassSidePocket.Shell.DisplayPolicy;
using ClassSidePocket.Shell.Drag;
using ClassSidePocket.Shell.Layer;
using ClassSidePocket.Shell.Position;
using ClassSidePocket.Shell.Sheet;


namespace ClassSidePocket.Views;

/// <summary>
/// ClassSidePocket 主窗口：无边框、可拖动、可调整大小的桌面卡片面板。
/// 卡片内容由呈现模式填充（普通、卡包、独立窗口和侧边栏）。
/// 0.10.9-dev：实现 <see cref="IDockController"/>——上课收边（Dock.cs），由显示策略服务驱动。
/// </summary>
public partial class PocketWindow : Window, IShellSurface, IPresentationHost, IDockController
{
    // 每秒刷新卡片（时钟、AI 解锁）与 Z 序
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    // 拖动 / 缩放结束后再保存，避免频繁写文件
    private readonly DispatcherTimer _settleTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    // 动画帧（约 50ms）：通知滚动 / 打字机 + 通知条。仅在有通知事项时运行。
    private readonly DispatcherTimer _animationTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    // 启动稳定期（0.10.1，ATI 同款）：窗口打开 1s 内的位置可能是 HWND 级联位 /
    // 测量重定位 / 管理器钳制的瞬态值，期间不落盘；到点补报一次治「重启跳错位」
    private readonly DispatcherTimer _warmupTimer =
        new() { Interval = TimeSpan.FromMilliseconds(SaveGate.WarmupMilliseconds) };

    private readonly PocketPlugin _plugin;
    private readonly PocketBus _bus = new();
    private readonly CardRegistry _registry;
    private readonly Dictionary<string, ICard> _cardMap = new();

    /// <summary>
    /// 总线订阅句柄（0.10.10.0）：窗口销毁时统一退订，避免旧窗口被总线反向持有。
    /// 总线注释本来就要求「组件销毁必须退订」，之前句柄被丢弃了。
    /// </summary>
    private readonly List<IDisposable> _busSubscriptions = new();

    private readonly DisplayPolicyService _displayPolicy;

    /// <summary>显示策略服务（插件入口的托盘显示 / 隐藏通过它同步「用户手动隐藏」标志）。</summary>
    public DisplayPolicyService DisplayPolicy => _displayPolicy;
    private readonly LayerService _layer;
    private readonly PositionStore _position;

    private IPresentationMode? _presentationMode;
    private bool _ready;

    /// <summary>通用弹层服务（卡片与窗口共用）。</summary>
    public SheetService Sheets { get; }

    /// <summary>收起态小图标的手动拖动手势状态机（Pointer 三件套的纯逻辑部分）。</summary>
    private readonly CollapsedDragGesture _drag = new();

    public PocketWindow(PocketPlugin plugin) : this(plugin, null, 0) { }

    private PocketWindow(PocketPlugin plugin, ICard? single, int slot)
    {
        _plugin = plugin;
        _single = single;
        _slot = slot;
        if (single != null) ShowActivated = false;

        // 0.11.0.0-dev.1：卡片菜单要按 AIIsland 版本决定 PockAi 是否出现。
        // 启动检测被用户关掉时这里补一次只读探测（不改 AIIsland 任何东西）。
        if (AiIslandBridge.Current.Level == AiIslandLevel.Unknown)
        {
            try
            {
                AiIslandBridge.Refresh();
            }
            catch
            {
                // 探测失败按「未安装」处理，菜单只显示传统 AI 卡
            }
        }

        InitializeComponent();
        TitleBarGrid.SizeChanged += (_, e) =>
        {
            TitleIcon.IsVisible = e.NewSize.Width >= 190;
            PageArrows.IsVisible = e.NewSize.Width >= 274;
        };
        ActualThemeVariantChanged += (_, _) =>
        {
            if (!_ready) return;
            ApplyThemePalette(_plugin.Settings.Appearance.Theme);
            ApplyBackdrop();
        };
        StatusText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
                StatusText.IsVisible = !string.IsNullOrWhiteSpace(StatusText.Text);
        };

        // ---- 卡片注册：顺序即下拉框顺序，LegacyIndex 与 0.9.x 的 Mode 编号一致 ----
        var sheets = new SheetService(this);
        Sheets = sheets;
        // dock: this —— 收边控制器在 OnLoaded 之后才会被调用（轮询 / 上课事件），
        // 那时 _position / DockHandleBar 都已就绪；构造期绝不触发
        _displayPolicy = new DisplayPolicyService(
            () => _plugin.Settings, () => this,
            onShown: ApplyWindowLayer,        // 显示后当场校正层级：置底不再闪现在课件前面（0.10.3-dev）
            // 拖动 / 弹层进行中不执行上课隐藏，拖完（或关掉弹层）由轮询补上
            isBusy: () => LayoutBusy,
            dock: this);
        _layer = new LayerService(() => _plugin.Settings, () => this);
        _position = new PositionStore(() => _plugin.Settings, () => this,
            () => _plugin.SaveSettings(), _bus);

        PocketWindow OwnerFor(string id) => _companions.GetValueOrDefault(id) ?? this;
        CardContext MakeContext(string id) => _contexts[id] = new()
        {
            Plugin = _plugin,
            Bus = _bus,
            Sheets = sheets,
            DisplayPolicy = _displayPolicy,
            SetStatus = text => OwnerFor(id).SetStatus(text),
            GetStatus = () => OwnerFor(id).StatusText.Text ?? "",
            GetBrush = GetBrush,
            GetFontSize = GetFontSize,
            RequestCardScale = (card, expand) => OwnerFor(id).RequestCardScale(card, expand)
        };

        // 每张卡片一个上下文实例（当前字段都是静态读设置，共享也安全；留独立构造给未来多实例）
        ICard[] cards = single != null ? new[] { single } : CardCatalog.Create(MakeContext);
        _registry = new CardRegistry(cards);
        foreach (var card in cards)
        {
            _cardMap[card.Id] = card;
        }

        // ---- 订阅总线 ----
        _busSubscriptions.Add(_bus.Subscribe<FeatureTogglesChangedMessage>(_ => Dispatcher.UIThread.Post(() =>
        {
            _presentationMode?.RefreshLocks();
            ApplySizeForCurrentMode();
        })));
        _busSubscriptions.Add(_bus.Subscribe<NoticesChangedMessage>(_ => Dispatcher.UIThread.Post(() =>
        {
            UpdateAnimationTimerState();
            RefreshTickerText();
        })));
        // 几何变化广播给设置页（同步 X / Y / 宽 / 高输入框）
        _busSubscriptions.Add(_bus.Subscribe<WindowBoundsChangedMessage>(_ => Dispatcher.UIThread.Post(() =>
        {
            _plugin.SaveSettings();
            _plugin.NotifyBoundsChanged();
        })));

        ApplyWindowLayer();

        // 0.10.6-dev 修托盘状态：可见性任何路径变化（托盘隐藏、上课自动隐藏、关闭等）
        // 都广播给插件，托盘菜单的「显示 / 隐藏」随即重读真实状态，而不是停留在旧值
        PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty)
            {
                if (_single == null)
                {
                    SyncCompanionVisibility();
                    _plugin.NotifyMainWindowVisibilityChanged();
                }
            }
        };

        // OnLoaded 里设置的位置在某些情况下会被窗口管理器覆盖（表现为重启后跳到左上角），
        // 窗口真正打开后再补一次，双保险
        Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (_ready && !SpecialLayout) _position.EnsureRestoredPosition();
        }, DispatcherPriority.Loaded);
        Resized += OnResized;
        PositionChanged += OnPositionChanged;
        _settleTimer.Tick += OnSettleTimerTick;
        _warmupTimer.Tick += OnWarmupTimerTick;
        _clockTimer.Tick += OnClockTick;
        _animationTimer.Tick += OnAnimationTick;
        _transitionTimer.Tick += (_, _) => AnimateCardTransition();

        // 0.10.9.1：豁免 ClassIsland 全局 OSK 避让——触摸键盘弹出/收起时
        // OSKIntegration 会平移 TopLevel 内容且可能在收起后残留（详见 OskShiftGuard）
        OskShiftGuard.Attach(this);

        // 渐显动画（0.10.5-dev）：启用时构造期就压到 0，避免 Show 首帧闪白再跳回
        if (_plugin.Settings.EnableShowAnimation)
        {
            Opacity = 0;
        }

        InitTicker();

        // 0.11.0.0-dev.1：AIIsland 状态变化（重新读取 / 装好新版）时刷新卡片菜单显隐
        if (_single == null) AiIslandBridge.Changed += OnAiIslandChanged;
    }

    private void OnAiIslandChanged()
        => Dispatcher.UIThread.Post(() =>
        {
            if (!_ready) return;
            if (Multi) SyncCompanions();
            if (_presentationMode is NormalStackMode normal)
            {
                normal.RefreshCards();
            }

            foreach (var card in _registry.Cards)
            {
                card.ReloadSettings();
            }

            ApplySizeForCurrentMode();
        });

    private void OnClockTick(object? sender, EventArgs e) => Tick();

    private void OnWarmupTimerTick(object? sender, EventArgs e)
    {
        _warmupTimer.Stop();
        _position.ArmAfterWarmup();
    }

    #region IShellSurface

    Grid IShellSurface.SheetHost => SheetHost;
    Border IShellSurface.SheetCard => SheetCard;
    ScrollViewer IShellSurface.SheetScroll => SheetScroll;
    TextBlock IShellSurface.SheetTitle => SheetTitle;
    StackPanel IShellSurface.SheetBody => SheetBody;
    Button IShellSurface.SheetOkButton => SheetOkButton;
    Button IShellSurface.SheetCancelButton => SheetCancelButton;
    Button IShellSurface.SheetExtraButton => SheetExtraButton;
    TextBlock IShellSurface.StatusText => StatusText;

    /// <summary>
    /// 解析主题画刷：先查窗口自己的资源（主题画刷都定义在这里），再退回应用级资源。
    /// </summary>
    public IBrush GetBrush(string key)
    {
        if (_cardBrushes.TryGetValue(key, out var cached))
            return cached;
        if (this.TryGetResource(key, ActualThemeVariant, out var local) && local is IBrush localBrush)
        {
            if (localBrush is ISolidColorBrush solid)
                return _cardBrushes[key] = new SolidColorBrush(solid.Color);
            return localBrush;
        }

        var app = Application.Current;
        if (app is not null &&
            app.TryGetResource(key, app.ActualThemeVariant, out var value) &&
            value is IBrush brush)
        {
            return brush;
        }

        return Brushes.Gray;
    }

    private readonly Dictionary<string, SolidColorBrush> _cardBrushes = new();

    public double GetFontSize(string key)
        => Resources.TryGetValue(key, out var value) && value is double d ? d : 12;

    public void SetStatus(string text) => StatusText.Text = text;

    #endregion

    #region IPresentationHost

    ContentControl IPresentationHost.CardHost => CardHost;
    ComboBox IPresentationHost.ModeCombo => ModeCombo;
    Control IPresentationHost.SwipePrevButton => SwipePrevButton;
    Control IPresentationHost.SwipeNextButton => SwipeNextButton;
    PocketSettings IPresentationHost.Settings => _plugin.Settings;
    PocketBus IPresentationHost.Bus => _bus;
    bool IPresentationHost.IsCollapsed => _collapsed;

    void IPresentationHost.SaveSettings() => _plugin.SaveSettings();

    void IPresentationHost.SetStatus(string text) => SetStatus(text);

    void IPresentationHost.OnCardShown(ICard card)
    {
        var changed = _shownCardId != null && _shownCardId != card.Id;
        _shownCardId = card.Id;
        TitleTextBlock.Text = card.Title;
        TitleIcon.Data = Geometry.Parse(card.Id switch
        {
            "panel" => "M2 5H5M10 5H18M2 15H10M15 15H18 M10 5A2.5 2.5 0 1 1 9.99 4.98 M15 15A2.5 2.5 0 1 1 14.99 14.98",
            "shortcuts" => "M2 16V5Q2 3 4 3H8L10 5H16Q18 5 18 7V15Q18 17 16 17H4Q2 17 2 16ZM2 8H18",
            "notices" => "M3 14L4.5 11V8A5.5 5.5 0 0 1 15.5 8V11L17 14Q17 15 16 15H4Q3 15 3 14ZM8 17Q10 19 12 17",
            "timetable" => "M4 4H16Q18 4 18 6V16Q18 18 16 18H4Q2 18 2 16V6Q2 4 4 4ZM6 2V6M14 2V6M2 8H18M6 12H8M12 12H14",
            "ai" or "pockai" => "M8 3Q9 10 15 11Q9 12 8 18Q7 12 1 11Q7 10 8 3ZM15 1V7M12 4H18",
            _ => "M10 2A8 8 0 1 1 9.99 2M10 5V10L13 12"
        });
        ApplySizeForCurrentMode();
        UpdateTickerVisibility();
        UpdateAnimationTimerState();
        if (changed && !_collapsed && _presentationMode is NormalStackMode)
            PlayCardTransition();
    }

    private string? _shownCardId;
    private readonly Stopwatch _transitionClock = new();
    private readonly DispatcherTimer _transitionTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly TranslateTransform _cardOffset = new();

    // 只让新内容向上浮入，不复制旧卡片（旧卡可能含有已加锁的聊天内容）。
    // 与 AIIsland 页面进入一致：位移走 250ms Entrance、透明度走 83ms 淡入。
    private void PlayCardTransition()
    {
        if (!PocketMotion.Enabled)
        {
            ResetCardTransition();
            return;
        }

        _transitionClock.Restart();
        CardMotionLayer.RenderTransform = _cardOffset;
        ApplyCardTransitionFrame(0);
        _transitionTimer.Start();
    }

    private void AnimateCardTransition()
    {
        var elapsed = _transitionClock.Elapsed.TotalMilliseconds;
        if (!PocketMotion.Enabled || elapsed >= PocketMotion.NormalMs)
        {
            ResetCardTransition();
            return;
        }

        ApplyCardTransitionFrame(elapsed / PocketMotion.NormalMs);
    }

    private void ApplyCardTransitionFrame(double fraction)
    {
        var t = Math.Clamp(fraction, 0, 1);
        var progress = PocketMotion.Entrance.Ease(t);
        var fade = PocketMotion.Progress(t * PocketMotion.NormalMs, PocketMotion.FadeMs);
        _cardOffset.Y = PocketMotion.Rise * (1 - progress);
        CardMotionLayer.Opacity = fade;
        TitleLeftHost.Opacity = 0.55 + 0.45 * fade;
    }

    private void ResetCardTransition()
    {
        _transitionTimer.Stop();
        _transitionClock.Reset();
        ApplyCardTransitionFrame(1);
    }

    #endregion

    #region 生命周期

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_ready) return;

        // 先还原收起状态与尺寸，再套用外观（背景图层要根据收起状态决定显不显示）
        _collapsed = !SpecialLayout && _plugin.Settings.IsCollapsed;
        if (_single == null) _position.Restore(_collapsed, CollapsedSize);
        RestoreExpandedBounds();
        ApplyAppearance();
        ApplyCollapsedVisual();

        // 显示渐显动画（0.10.5-dev）：构造时置 0，加载完淡入；托盘「显示」复用窗口时也会再放
        PlayShowFade();

        // 启动位置周期校正（0.10.4-dev，ATI 思路）：前几秒 WM/宿主可能多次覆盖启动位置
        if (!SpecialLayout) _position.BeginStartupCorrection();

        _ready = true;
        if (Application.Current?.PlatformSettings is { } platform)
            platform.ColorValuesChanged += OnPlatformColorsChanged;

        AttachPresentationMode();
        if (_single == null) _displayPolicy.Start();

        _clockTimer.Start();
        _animationTimer.Start();
        UpdateAnimationTimerState();
        _warmupTimer.Start();

        Tick();
    }

    // 显示淡入：透明度 0 → 1，使用 AIIsland 的 83ms 淡入档；设置里可关。
    // Avalonia 11 没有 IsVisibleChanged 事件，重新显示由 PocketPlugin.ShowPocket 显式触发。
    public void PlayShowFade()
    {
        if (!_plugin.Settings.EnableShowAnimation || !PocketMotion.Enabled)
        {
            _showFadeTimer?.Stop();
            Opacity = 1;
            return;
        }

        _showFadeStart = DateTime.Now;
        if (_showFadeTimer is null)
        {
            _showFadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _showFadeTimer.Tick += (_, _) =>
            {
                if (_showFadeTimer is null)
                {
                    return;
                }

                var elapsed = (DateTime.Now - _showFadeStart).TotalMilliseconds;
                var progress = PocketMotion.Progress(elapsed, PocketMotion.FadeMs);
                Opacity = progress;
                if (progress >= 1)
                {
                    Opacity = 1;
                    _showFadeTimer.Stop();
                }
            };
        }

        Opacity = 0;
        _showFadeTimer.Start();
    }

    private DispatcherTimer? _showFadeTimer;
    private DateTime _showFadeStart;

    protected override void OnClosed(EventArgs e)
    {
        if (Application.Current?.PlatformSettings is { } platform)
            platform.ColorValuesChanged -= OnPlatformColorsChanged;
        _position.StopStartupCorrection();
        _showFadeTimer?.Stop();
        _scaleAnimVersion++;
        Sheets.Reset();
        ResetCardTransition();
        _clockTimer.Stop();
        _settleTimer.Stop();
        _animationTimer.Stop();
        _warmupTimer.Stop();
        _displayPolicy.Stop();
        Undock(instant: true); // 收边动画 / 再收计时器一并停掉（0.10.9-dev）

        // 0.10.10.0：先退订总线，再让卡片收尾——窗口销毁后不应再被任何消息回调到
        foreach (var subscription in _busSubscriptions)
        {
            try
            {
                subscription.Dispose();
            }
            catch
            {
                // 重复退订 / 总线已回收：忽略
            }
        }

        _busSubscriptions.Clear();

        AiIslandBridge.Changed -= OnAiIslandChanged;

        if (_ready) _position.ArmAfterWarmup();
        SaveBounds();
        _ready = false;
        CloseCompanions();
        _presentationMode?.Detach();
        if (_single == null)
        {
            foreach (var card in _registry.Cards) card.OnShutdown();
        }


        base.OnClosed(e);
    }

    private void Tick()
    {
        // 置底模式：先查 Z 序，只有被顶上来了才压回去（盲发 SetWindowPos 会扰动
        // 桌面图标和主程序，表现为周期性闪烁）。
        // 拖动中跳过：拖动会激活窗口被 OS 提前，每秒压回一次 = 图标和桌面跟着
        // 一起闪（0.10.1 修「拖动时闪」的关键一行）；松手 EndDragVisual 里补一次。
        if (!_drag.IsDragging)
        {
            _layer.Reassert();
        }

        CurrentCard()?.OnTick();
    }

    #endregion

    private ICard? CurrentCard()
        => _presentationMode?.CurrentCardId is { } id && _cardMap.TryGetValue(id, out var card) ? card : null;

    /// <summary>
    /// 按 Settings.PresentationModeKey 挂载呈现模式。
    /// </summary>
    private void AttachPresentationMode()
    {
        var key = _single == null ? _plugin.Settings.PresentationModeKey : "multi";
        IPresentationMode mode = key switch
        {
            "swipe" => new SwipeCardsMode(this, _registry),
            "multi" => new MultiWindowMode(this, _single ?? EnabledCards()[0]),
            _ => new NormalStackMode(this, _registry)
        };

        if (!mode.IsAvailable)
        {
            // 预留模式还没实现：回落 normal，并把非法 / 超前的 key 修正回可用的
            mode = new NormalStackMode(this, _registry);
            _plugin.Settings.PresentationModeKey = "normal";
            _plugin.SaveSettings();
        }

        _presentationMode = mode;
        if (Multi) RestoreCardPlacement(mode.CurrentCardId!);
        mode.Attach();
        if (Multi) SyncCompanions();
    }

    /// <summary>
    /// 设置页切换呈现模式后调用：解除旧模式、挂新模式。
    /// </summary>
    public void ApplyPresentationMode()
    {
        if (!_ready || _single != null) return;
        if (_presentationMode is { } current && current.Key == _plugin.Settings.PresentationModeKey)
        {
            return;
        }

        Undock(instant: true);
        // 在旧布局上释放待保存的坐标，避免启动期的延迟保存覆盖独立窗口或侧边栏尺寸。
        _position.ArmAfterWarmup();
        SaveBounds();
        _settleTimer.Stop();
        _position.StopStartupCorrection();
        Sheets.Reset();
        CloseCompanions();
        RescaleOff();
        _scaleAnimVersion++;
        _springAnimating = false;
        CardHost.Opacity = 1;
        ResetCardTransition();
        _shownCardId = null;
        _presentationMode?.Detach();
        CardHost.Content = null;
        _presentationMode = null;
        _compactActive = _timetableSizeActive = false;
        _collapsed = !SpecialLayout && _plugin.Settings.IsCollapsed;
        _editMode = false;
        UpdateEditModeVisual();
        MinWidth = 240;
        MinHeight = 260;
        TitleBarGrid.Height = 44;
        _position.Restore(_collapsed, CollapsedSize);
        RestoreExpandedBounds();
        ToolTip.SetTip(CollapsedRoot, "双击展开");
        ApplyCollapsedVisual();
        AttachPresentationMode();
        UpdateTickerVisibility();
        UpdateAnimationTimerState();
    }

    #region 尺寸（紧凑 / 正常）

    /// <summary>
    /// 按当前卡片套用窗口尺寸。
    /// 开了「最简大小模式」时，偏好紧凑的卡片（时间 / 通知）用 CompactWidth/CompactHeight，
    /// 其它卡片始终用 Width/Height。
    /// </summary>
    /// <param name="force">
    /// true = 设置页显式应用，跳过“不打断用户拖拽”的保护
    /// （那个保护会连设置页改的尺寸一起挡掉，表现为改了数字窗口不动）。
    /// </param>
    public void ApplySizeForCurrentMode(bool force = false)
    {
        if (Multi) return;
        var card = CurrentCard();
        if (_collapsed || !_ready || card is null)
        {
            return;
        }

        var settings = _plugin.Settings;
        var compact = settings.CompactMode && card.PreferCompact;
        // 完整课表卡：用课表专用尺寸（0.10-dev；简洁课表卡跟随主设置 / 最简大小）
        var timetableFull = card.Id == "timetable";

        // 0.11.0.0-dev.1：切卡 / 重算尺寸时，PockAi 的放大态一律取消（用户要求切卡即还原）
        var wasScaled = RescaleOff();

        // 窗口本身有 240×260 的下限，紧凑模式要放开
        MinWidth = compact ? 160 : 240;
        MinHeight = compact ? 120 : 260;

        TitleBarGrid.Height = compact ? 36 : 44;

        // 本来就不是紧凑态、目标也不是紧凑态、上次也不是课表专用尺寸时什么都不做，
        // 避免打断用户刚拖出来的尺寸（此时还没写入配置）。
        // 设置页显式应用（force）时必须跳过这层保护；
        // 完整课表卡有自己的专用尺寸，切卡进入时也要应用；
        // 从课表卡切回普通卡时（_timetableSizeActive = true）也要恢复主尺寸——
        // 0.10.1 及以前这里早退，表现为「切到课表变大、切回来不缩回」。
        if (!force && !compact && !timetableFull && !_compactActive && !_timetableSizeActive && !wasScaled)
        {
            return;
        }

        _compactActive = compact;
        _timetableSizeActive = timetableFull;

        var targetWidth = timetableFull
            ? Math.Clamp(settings.Timetable.TimetableWidth, 240, 1200)
            : compact
                ? Math.Clamp(settings.CompactWidth, 160, 1200)
                : Math.Clamp(settings.Width, 240, 1200);
        var targetHeight = timetableFull
            ? Math.Clamp(settings.Timetable.TimetableHeight, 260, 1600)
            : compact
                ? Math.Clamp(settings.CompactHeight, 120, 1600)
                : Math.Clamp(settings.Height, 260, 1600);

        if (Math.Abs(Width - targetWidth) < 0.5 && Math.Abs(Height - targetHeight) < 0.5)
        {
            return;
        }

        // 右边缘保持不动，缩小后不会突然往屏幕中间跳
        _position.ApplySizeKeepingRightEdge(targetWidth, targetHeight);

        // 0.10.2：右缘保持策略可能把窗口留在屏外（变宽 / 从屏外缩小都可能），整窗拉回
        _position.EnsureOnScreen(fullyVisible: true);

        // 收边态改尺寸后把手位跟随重算（0.10.9-dev）
        if (_position.IsDocked)
        {
            RefreshDockedPosition();
        }
    }

    private bool _compactActive;

    /// <summary>当前是否正在使用完整课表卡的专用尺寸（切回普通卡时要恢复主尺寸）。</summary>
    private bool _timetableSizeActive;

    #endregion

    #region PockAi 放大（0.11.0.0-dev.1）

    /// <summary>当前卡片是否处于放大态（临时，不写设置）。</summary>
    private Size _scaleBase;
    private bool _cardScaled;

    /// <summary>尺寸弹簧动画进行中（期间不落盘、不重算尺寸）。</summary>
    private bool _springAnimating;

    /// <summary>动画版本号：连点放大 / 还原时旧动画自行退出。</summary>
    private int _scaleAnimVersion;

    /// <summary>
    /// 卡片请求放大 / 还原。只有当前激活的卡片才受理；
    /// 返回 true 表示动画已接受（卡片据此切换按钮状态）。
    /// </summary>
    private bool RequestCardScale(ICard card, bool scale)
    {
        if (_collapsed || !_ready || !ReferenceEquals(CurrentCard(), card))
        {
            return false;
        }

        if (scale == _cardScaled)
        {
            return true;
        }

        _cardScaled = scale;
        _ = AnimateCardScaleAsync(scale);
        return true;
    }

    /// <summary>
    /// 放大 / 还原的完整动作：内容淡出 → 窗口弹簧缩放 → 内容淡入。
    /// 尺寸只按比例算（默认 1.5，可设置），并钳制在屏幕工作区内。
    /// </summary>
    private async Task AnimateCardScaleAsync(bool expand)
    {
        var version = ++_scaleAnimVersion;
        var settings = _plugin.Settings;

        if (expand) _scaleBase = new Size(Width, Height);
        var baseWidth = _scaleBase.Width;
        var baseHeight = _scaleBase.Height;
        var scale = Math.Clamp(settings.Ai.PockAi.ExpandScale, 1.2, 2.5);

        var targetWidth = expand ? baseWidth * scale : baseWidth;
        var targetHeight = expand ? baseHeight * scale : baseHeight;

        // 屏幕工作区钳制：放大不能长出屏幕
        try
        {
            if (Screens.ScreenFromWindow(this) is { } screen)
            {
                var factor = screen.Scaling <= 0 ? 1 : screen.Scaling;
                var maxWidth = screen.WorkingArea.Width / factor - 12;
                var maxHeight = screen.WorkingArea.Height / factor - 12;
                targetWidth = Math.Min(targetWidth, Math.Max(maxWidth, 240));
                targetHeight = Math.Min(targetHeight, Math.Max(maxHeight, 260));
            }
        }
        catch
        {
            // 屏幕信息拿不到时按比例值直接用
        }

        _springAnimating = true;
        try
        {
            // 1) 内容与输入框先消失
            await FadeCardHostAsync(0, SpringMotion.FadeDuration);
            if (version != _scaleAnimVersion)
            {
                return;
            }

            // 2) 窗口弹簧缩放（右缘保持不动）
            await AnimateWindowSizeAsync(Width, Height, targetWidth, targetHeight, version);
            if (version != _scaleAnimVersion)
            {
                return;
            }

            // 3) 变大后内容重新出现（布局按新尺寸重排）
            await FadeCardHostAsync(1, SpringMotion.FadeDuration);
        }
        finally
        {
            if (version == _scaleAnimVersion)
            {
                _springAnimating = false;
                CardHost.Opacity = 1;
            }
        }
    }

    /// <summary>
    /// 卡片内容淡出 / 淡入（只动 CardHost 的 Opacity，不碰窗口本体）。
    /// </summary>
    private Task FadeCardHostAsync(double target, TimeSpan duration)
    {
        if (!PocketMotion.Enabled || duration <= TimeSpan.Zero)
        {
            CardHost.Opacity = target;
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource();
        var version = _scaleAnimVersion;
        var start = CardHost.Opacity;
        var stopwatch = Stopwatch.StartNew();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            if (version != _scaleAnimVersion)
            {
                timer.Stop();
                completion.TrySetResult();
                return;
            }

            var progress = Math.Clamp(
                stopwatch.Elapsed.TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
            CardHost.Opacity = start + (target - start) * progress;

            if (progress >= 1)
            {
                timer.Stop();
                completion.TrySetResult();
            }
        };
        timer.Start();
        return completion.Task;
    }

    /// <summary>
    /// 窗口尺寸弹簧插值：每帧用右缘保持策略套用尺寸，过冲回弹后精确落到目标值。
    /// </summary>
    private Task AnimateWindowSizeAsync(
        double fromWidth, double fromHeight,
        double toWidth, double toHeight,
        int version)
    {
        if (!PocketMotion.Enabled)
        {
            _position.ApplySizeKeepingRightEdge(toWidth, toHeight);
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource();
        var stopwatch = Stopwatch.StartNew();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            if (version != _scaleAnimVersion || !_ready)
            {
                timer.Stop();
                completion.TrySetResult();
                return;
            }

            var progress = PocketMotion.Progress(
                stopwatch.Elapsed.TotalMilliseconds, SpringMotion.Duration.TotalMilliseconds);
            var eased = SpringMotion.Ease(progress);

            var width = fromWidth + (toWidth - fromWidth) * eased;
            var height = fromHeight + (toHeight - fromHeight) * eased;
            _position.ApplySizeKeepingRightEdge(width, height);

            if (progress >= 1)
            {
                timer.Stop();
                _position.ApplySizeKeepingRightEdge(toWidth, toHeight);
                completion.TrySetResult();
            }
        };
        timer.Start();
        return completion.Task;
    }

    /// <summary>
    /// 取消放大态（切卡 / 重算尺寸时调用）。返回刚才是否处于放大态，
    /// 供 <see cref="ApplySizeForCurrentMode"/> 判断是否需要强制重算。
    /// </summary>
    private bool RescaleOff()
    {
        if (!_cardScaled)
        {
            return false;
        }

        _cardScaled = false;
        _scaleAnimVersion++;
        _springAnimating = false;
        CardHost.Opacity = 1;

        // 卡片按钮状态同步（PockAi 卡）
        if (_cardMap.TryGetValue("pockai", out var pock))
        {
            pock.OnDeactivated();
        }

        return true;
    }

    #endregion

    #region 窗口层级

    /// <summary>
    /// 按设置套用窗口层级：普通 / 置顶 / 置底。
    /// </summary>
    public void ApplyWindowLayer()
    {
        _layer.Apply();
        foreach (var window in _companions.Values) window.ApplyWindowLayer();
    }

    #endregion

    #region 窗口位置与大小

    /// <summary>设置页改了 X / Y 之后，把窗口挪过去。</summary>
    public void ApplyPositionFromSettings() { if (!SpecialLayout) _position.ApplyFromSettings(); }

    /// <summary>设置页改了位置模式 / 磁吸坐标后立即套用。</summary>
    public void ApplyPositionMode() { if (!SpecialLayout) _position.ApplyPositionFromSettings(); }

    private void OnPositionChanged(object? sender, PixelPointEventArgs e)
    {
        // 0.10.2 正常态位置保险：窗口被外部 / 程序摆到屏外时整窗拉回
        // （正常态标题栏不可拖，一旦出屏就再也拉不回来——「卡在右边」的来源）。
        // 收起态有自己的拖动钳制（允许半露 40px），这里不管；拖动期也不管（0.10.1 抑制）。
        // EnsureOnScreen 内部 SetPosition 会再触发本事件，第二次已在界内 no-op，无死循环。
        if (_ready && !_collapsed && !_resizing && !_drag.IsDragging && !_position.IsSnapping && !_springAnimating)
        {
            _position.EnsureOnScreen(fullyVisible: true);
        }

        ScheduleSave();
    }

    private void OnResized(object? sender, WindowResizedEventArgs e)
    {
        // 0.12.0.8：编辑模式圆钮缩放走系统模态循环（BeginResizeDrag），
        // 期间轮询到的尺寸是中间态——不排保存、不钳位置，松手后统一收尾。
        if (_resizing)
        {
            return;
        }

        ScheduleSave();
    }

    private void ScheduleSave()
    {
        // 拖动中不启动归位计时器：拖一半慢下来 250ms 就会把窗口吸到右缘，
        // 继续拖又跳回（0.10.1 修「停一下就跳」）；松手 SaveBounds 统一收尾
        // 0.11.0.0-dev.1：PockAi 放大是临时态，动画中 / 放大中都不落盘
        if (!_ready || _resizing || _position.IsSnapping || _drag.IsDragging || _cardScaled || _springAnimating)
        {
            return;
        }

        _settleTimer.Stop();
        _settleTimer.Start();
    }

    private void OnSettleTimerTick(object? sender, EventArgs e)
    {
        _settleTimer.Stop();
        SaveBounds();
    }

    /// <summary>
    /// 按位置模式归位并落盘。收起态不写尺寸；紧凑态下拖拽的是「最简尺寸」，别覆盖正常尺寸。
    /// </summary>
    /// <param name="force">true = 用户拖动收尾，绕过启动稳定期立即落盘。</param>
    public void SaveBounds(bool force = false)
    {
        // 0.11.0.0-dev.1：放大态是临时尺寸，绝不写进配置（否则下次启动窗口变大）
        if (_cardScaled || _springAnimating || !_ready) return;
        if (Multi)
        {
            // 0.12.0.2（BUGS-2026-12-26 Bug1）：force（用户拖动收尾）要停掉启动校正，
            // 否则前 5 秒内摆好的位置会被校正弹回存档点（对应普通模式的 StopStartupCorrection）。
            if (force) StopPlacementCorrection();
            SaveCardPlacement(force);
            return;
        }

        // 0.10.7-dev：用户明确摆位 = 启动校正退场，否则前 5 秒内拖完会被校正弹回存档点
        if (force)
        {
            _position.StopStartupCorrection();
        }

        _position.ApplyPositionMode();
        // 0.10.6-dev 补：ApplyPositionMode 的两种模式都只保证 40px 半露口径——
        // 自由模式 EnsureOnScreen 默认 fullyVisible=false，磁吸模式 SnapRight 的 y 上限
        // 是 Bottom-40。展开态拖动松手若停在这两个口径上，窗口大半出屏且标题栏热区
        // 跟着出屏，用户拖不回来。这里按形态二次钳制：展开整窗可见，收起保留半露手感。
        _position.EnsureOnScreen(fullyVisible: !_collapsed);
        if (_collapsed)
        {
            _position.Save(BoundsTarget.Skip, force);
            return;
        }

        var compact = _compactActive && CurrentCard() is not null;
        // 0.12.0.2（BUGS-2026-12-12 #1）：课表态优先于紧凑态——课表卡下保存链路以前走 Normal，
        // 把课表尺寸写进主尺寸，切回普通卡就缩不回去。
        var target = _timetableSizeActive
            ? BoundsTarget.Timetable
            : compact ? BoundsTarget.Compact : BoundsTarget.Normal;
        _position.Save(target, force);
    }

    /// <summary>从存档恢复展开态尺寸记录（启动时）。</summary>
    private void RestoreExpandedBounds()
    {
        var s = _plugin.Settings;
        _expandedWidth = Math.Max(240, s.IsCollapsed ? s.ExpandedWidth : s.Width);
        _expandedHeight = Math.Max(260, s.IsCollapsed ? s.ExpandedHeight : s.Height);
    }

    /// <summary>
    /// 显示策略三态的立即校正入口（设置页切换策略后调用）。
    /// </summary>
    public void ApplyDisplayPolicy() => _displayPolicy.Apply();

    #endregion

    #region 手势与弹层转发

    /// <summary>
    /// 标题栏不再用于拖动窗口（0.9.5 起位置由收起小图标拖动决定），
    /// 右键任意位置打开模式下拉框。
    /// </summary>
    private void TitleBar_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!Multi && e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            ModeCombo.IsDropDownOpen = true;
            e.Handled = true;
        }
    }

    private bool _editMode;

    /// <summary>编辑模式圆钮缩放进行中（0.12.0.8）：期间不保存、不钳制，避免磁吸和系统缩放互相拽。</summary>
    private bool _resizing;

    /// <summary>标题栏「编辑模式」按钮：切换四边圆钮显隐。</summary>
    private void EditMode_OnClick(object? sender, RoutedEventArgs e)
    {
        _editMode = !_editMode;
        UpdateEditModeVisual();
    }

    /// <summary>按编辑模式状态刷新圆钮显隐与按钮配色。</summary>
    private void UpdateEditModeVisual()
    {
        var show = _editMode && !_collapsed;
        EditKnobNorth.IsVisible = show;
        EditKnobSouth.IsVisible = show;
        EditKnobWest.IsVisible = show;
        EditKnobEast.IsVisible = show;
        if (EditModeIcon is { } icon)
        {
            icon.Foreground = GetBrush(_editMode ? "AccentBrush" : "SidebarForegroundBrush");
        }
    }

    /// <summary>编辑模式圆钮：拖动四边调整窗口大小（只有编辑模式 + 展开态才响应）。</summary>
    private void EditKnob_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_editMode || _collapsed ||
            sender is not Control { Tag: string tag } ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var edge = tag switch
        {
            "West" => WindowEdge.West,
            "East" => WindowEdge.East,
            "North" => WindowEdge.North,
            _ => WindowEdge.South
        };

        if (_cardScaled || _springAnimating || _resizing) return;

        // 0.12.0.8：BeginResizeDrag 在 Win32 上是模态循环，期间 Resized / PositionChanged 会连续触发；
        // 用 _resizing 压住保存与钳制防抖，松手（调用返回）后统一归位 + 落盘一次。
        _settleTimer.Stop();
        _resizing = true;
        try
        {
            BeginResizeDrag(edge, e);
        }
        finally
        {
            _resizing = false;
        }

        SaveBounds(force: true);
        e.Handled = true;
    }

    private void ModeCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        switch (_presentationMode)
        {
            case NormalStackMode normal:
                normal.Combo_OnSelectionChanged(sender, e);
                break;
            case SwipeCardsMode swipe: // 0.10.3-dev：滑动模式下拉框同样可切卡（带滑入动画）
                swipe.Combo_OnSelectionChanged(sender, e);
                break;
        }
    }

    /// <summary>滑动模式的 « / » 翻页按钮（0.10.4-dev），转发给当前滑动模式。</summary>
    private void SwipeNav_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && int.TryParse(raw, out var direction))
        {
            (_presentationMode as SwipeCardsMode)?.NavStep(direction);
        }
    }

    private void SheetHost_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.Handled) return;
        Sheets.Close();
        e.Handled = true;
    }

    private void SheetOk_OnClick(object? sender, RoutedEventArgs e) => Sheets.Ok_OnClick();

    private void SheetCancel_OnClick(object? sender, RoutedEventArgs e) => Sheets.Cancel_OnClick();

    private void SheetExtra_OnClick(object? sender, RoutedEventArgs e) => Sheets.Extra_OnClick();

    private void SheetBackdrop_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        => Sheets.Backdrop_OnPointerPressed(e.Source);

    #endregion

    /// <summary>
    /// 设置页改了面板 / 通知 / 时间等选项后，让卡片按新配置重建内容（立即生效）。
    /// </summary>
    public void ReloadSettings()
    {
        ApplyAppearance();
        // 0.10.6-dev：重置通知失败冷却，让设置变更后立即重试（此前失败状态全无出口）
        Services.Notifications.ClassIslandNotifier.Reset();
        foreach (var card in _registry.Cards)
        {
            card.ReloadSettings();
        }

        UpdateTickerVisibility();
        UpdateAnimationTimerState();

        // 0.11.0.0-dev.1：PockAi 开关 / 数据源可能改变卡片显隐，菜单要跟着重建
        if (_presentationMode is NormalStackMode normal)
        {
            normal.RefreshCards();
        }

        ApplySizeForCurrentMode();
    }

    /// <summary>设置页切换功能开关后刷新锁图标。</summary>
    public void RefreshFeatureLocks()
    {
        if (Multi) SyncCompanions();
        else _presentationMode?.RefreshLocks();
    }
}
