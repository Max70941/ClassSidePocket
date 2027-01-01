using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassSidePocket.Cards;
using ClassSidePocket.Messaging;
using ClassSidePocket.Models;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Services.Shortcuts;
using ClassSidePocket.Shell.Bridge;
using ClassSidePocket.Shell.DisplayPolicy;
using ClassSidePocket.Shell.Layer;
using ClassSidePocket.Shell.Sheet;
using ClassSidePocket.Shell.Sidebar;
using Path = System.IO.Path;

namespace ClassSidePocket.Views;

/// <summary>
/// 侧边栏盒子（0.12.0.4）：独立的窗口、独立的层级、独立的上课行为，
/// 底层是自己的一层盒子，上层挂卡片槽位；不再复用主窗口的「普通模式 + 收边外壳」。
/// </summary>
/// <remarks>
/// 结构：
/// <list type="bullet">
/// <item>状态机 <see cref="SidebarState"/>：所有入口只改状态，控件由 <see cref="Layout"/> 统一摆。</item>
/// <item>几何走 <see cref="SidebarGeometry"/> 纯函数，永远贴工作区右缘，位置从不存档。</item>
/// <item>上课行为走 <see cref="SidebarPolicy.ResolveRestingState"/>，读侧边栏自己的设置。</item>
/// <item>层级走 <see cref="SidebarLayer"/>：A 桌面层 + 鼠标碰右缘临时浮起。</item>
/// <item>卡片布局走 <see cref="SidebarPolicy.ResolveCards"/>：上面固定几张展开，其余折叠。</item>
/// </list>
/// </remarks>
public partial class SidebarWindow : Window, IShellSurface
{
    /// <summary>展开槽位的内容高度（DIP）。</summary>
    private const double SlotHeight = 320;

    private readonly PocketPlugin _plugin;
    private readonly PocketBus _bus = new();
    private readonly CardRegistry _registry;
    private readonly Dictionary<string, ICard> _cardMap = new();
    private readonly Dictionary<string, SolidColorBrush> _brushes = new();
    private readonly List<IDisposable> _busSubscriptions = new();
    private readonly List<Slot> _slots = new();

    // 与主窗口 / 卡片同一套系统级磨砂与切角处理（Windows 11 用合成器，Win10 与其它系统自动降级）
    private readonly DesktopAcrylic _desktopAcrylic = new();
    private static readonly WindowTransparencyLevel[] TransparentLevels = { WindowTransparencyLevel.Transparent };
    private static readonly WindowTransparencyLevel[] BlurLevels =
        { WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.Transparent };

    private readonly SheetService _sheets;
    private readonly DisplayPolicyService _displayPolicy;

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _animation = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer _motion = new() { Interval = TimeSpan.FromMilliseconds(16) };
    // 卡片折叠 / 展开单独一个定时器：侧边栏整体状态变化（收边探测、设置变更）不会打断它
    private readonly DispatcherTimer _slotMotion = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _autoClose = new();
    private readonly DispatcherTimer _edge = new() { Interval = TimeSpan.FromMilliseconds(120) };

    private SidebarState _state = SidebarState.Open;
    private double _amount = 1;
    private double _amountFrom;
    private double _amountTarget = 1;
    private double _velocity0;
    private double _velocity;
    private bool _animating;
    private long _animStart;
    private PixelRect _area;
    private bool _ready;
    private bool _userHidden;
    private bool _wokenThisClass;
    private bool _wasInClass;
    private bool _raised;
    private DateTime _handleLastTap;

    public SidebarWindow(PocketPlugin plugin)
    {
        _plugin = plugin;

        // 与主窗口一致：AIIsland 状态未知时补一次只读探测（不改 AIIsland 任何东西）。
        if (AiIslandBridge.Current.Level == AiIslandLevel.Unknown)
        {
            try
            {
                AiIslandBridge.Refresh();
            }
            catch
            {
                // 探测失败按「未安装」处理
            }
        }

        InitializeComponent();

        _sheets = new SheetService(this);
        // 侧边栏的显隐完全由自己的状态机负责（policy 固定「自定义 + 保持显示」，
        // 服务只负责订阅上课事件、供卡片调用 ToggleMainWindow / RestoreAfterReminder）。
        _displayPolicy = new DisplayPolicyService(
            () => _plugin.Settings,
            () => this,
            onShown: ApplyLayer,
            isBusy: () => Busy,
            dock: null,
            policy: () => (2, 0));

        CardContext MakeContext(string id) => new()
        {
            Plugin = _plugin,
            Bus = _bus,
            Sheets = _sheets,
            DisplayPolicy = _displayPolicy,
            SetStatus = SetStatus,
            GetStatus = () => StatusText.Text ?? "",
            GetBrush = GetBrush,
            GetFontSize = GetFontSize,
            RequestCardScale = null // 侧边栏不做窗口放大
        };

        var cards = CardCatalog.Create(MakeContext);
        _registry = new CardRegistry(cards);
        foreach (var card in cards)
        {
            _cardMap[card.Id] = card;
        }

        _busSubscriptions.Add(_bus.Subscribe<FeatureTogglesChangedMessage>(_ =>
            Dispatcher.UIThread.Post(RebuildSlots)));

        StatusText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
            {
                StatusText.IsVisible = !string.IsNullOrWhiteSpace(StatusText.Text);
            }
        };

        _tick.Tick += (_, _) => OnTick();
        _animation.Tick += (_, _) => OnAnimationTick();
        _motion.Tick += OnMotionTick;
        _slotMotion.Tick += OnSlotMotionTick;
        _autoClose.Tick += OnAutoCloseTick;
        _edge.Tick += (_, _) => OnEdgeTick();

        PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty)
            {
                _plugin.NotifyMainWindowVisibilityChanged();
            }
        };

        AiIslandBridge.Changed += OnAiIslandChanged;
    }

    private void OnAiIslandChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!_ready) return;
        foreach (var card in _registry.Cards) card.ReloadSettings();
        RebuildSlots();
    });

    #region 生命周期

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_ready) return;

        ApplyAppearance();
        RebuildSlots();
        Layout();
        ApplyLayer();

        _ready = true;
        _displayPolicy.Start();

        _tick.Start();
        _animation.Start();
        _edge.Start();
        RestartAutoClose();
    }

    protected override void OnClosed(EventArgs e)
    {
        _tick.Stop();
        _animation.Stop();
        _motion.Stop();
        _slotMotion.Stop();
        _slotAnims.Clear();
        _autoClose.Stop();
        _edge.Stop();
        _displayPolicy.Stop();
        _sheets.Reset();

        foreach (var subscription in _busSubscriptions)
        {
            try
            {
                subscription.Dispose();
            }
            catch
            {
                // 总线已回收：忽略
            }
        }

        _busSubscriptions.Clear();
        AiIslandBridge.Changed -= OnAiIslandChanged;

        // 与主窗口一致：全部卡片都要收尾（含没放进侧边栏的，构造期可能已订阅服务）。
        foreach (var card in _registry.Cards)
        {
            card.OnShutdown();
        }

        _slots.Clear();
        _ready = false;
        base.OnClosed(e);
    }

    #endregion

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

    IBrush IShellSurface.GetBrush(string key) => GetBrush(key);

    double IShellSurface.GetFontSize(string key) => GetFontSize(key);

    /// <summary>解析主题画刷：先查窗口自己的资源，再退回应用级资源。</summary>
    public IBrush GetBrush(string key)
    {
        if (_brushes.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (this.TryGetResource(key, ActualThemeVariant, out var local) && local is IBrush localBrush)
        {
            if (localBrush is ISolidColorBrush solid)
            {
                return _brushes[key] = new SolidColorBrush(solid.Color);
            }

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

    public double GetFontSize(string key)
        => Resources.TryGetValue(key, out var value) && value is double d ? d : 12;

    public void SetStatus(string text) => StatusText.Text = text;

    #endregion

    #region 外观

    /// <summary>把主题 / 字号设置套到盒子上，并让卡片按新配置重建内容。</summary>
    public void ApplyAppearance()
    {
        var settings = _plugin.Settings;
        // 侧边栏可以有自己的主题（-1 = 跟随主设置）
        var theme = SidebarOptions.NormalizeTheme(S.Theme) switch
        {
            0 => SidebarTheme.White,
            1 => SidebarTheme.Black,
            2 => SidebarTheme.FollowSystem,
            _ => settings.Appearance.Theme
        };

        RequestedThemeVariant = ResolveTheme(theme);
        ApplyThemePalette(theme);
        ApplyBackgroundImage();
        ApplyBackdrop();
        ApplyTypography(settings);

        foreach (var slot in _slots)
        {
            slot.Card.ReloadSettings();
        }

        RebuildBottom();
    }

    private static ThemeVariant ResolveTheme(SidebarTheme theme) => theme switch
    {
        SidebarTheme.Black => ThemeVariant.Dark,
        SidebarTheme.White => ThemeVariant.Light,
        SidebarTheme.IslandDark => ThemeVariant.Dark,
        SidebarTheme.IslandLight => ThemeVariant.Light,
        SidebarTheme.FollowSystem => Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant
            == PlatformThemeVariant.Dark ? ThemeVariant.Dark : ThemeVariant.Light,
        _ => ThemeVariant.Default
    };

    /// <summary>
    /// 磨砂与底色：与主窗口同一套按系统分级处理——
    /// Windows 11（22H2+）用合成器材质并交给系统裁圆角，Win10 / 其它系统退回兼容材质或纯色。
    /// 全部读侧边栏自己的设置，不跟卡片共用。
    /// </summary>
    private void ApplyBackdrop()
    {
        var frost = S.UseAcrylic;
        var dark = ActualThemeVariant == ThemeVariant.Dark;

        if (!frost)
        {
            _desktopAcrylic.Apply(this, false, dark);
        }

        TransparencyLevelHint = frost ? BlurLevels : TransparentLevels;
        var level = ActualTransparencyLevel;
        var composed = level == WindowTransparencyLevel.AcrylicBlur || level == WindowTransparencyLevel.Blur;
        var native = frost && _desktopAcrylic.Apply(this, !composed && level == WindowTransparencyLevel.Transparent, dark);

        var color = GetBrush("SidebarBackgroundBrush") is ISolidColorBrush solid
            ? solid.Color
            : dark ? Color.FromRgb(32, 32, 32) : Color.FromRgb(243, 243, 243);
        var amount = 1 - Math.Clamp(SidebarOptions.NormalizeOpacity(S.Opacity) / 100.0, 0, 1);
        var glass = !frost ? amount
            : native ? amount * amount
            : composed ? Math.Pow(amount, dark ? 0.49 : 0.70)
            : 1;

        IBrush Tint(double opacity) => new SolidColorBrush(Color.FromArgb(
            (byte)Math.Round(255 * opacity), color.R, color.G, color.B));

        TransparencyBackgroundFallback = Tint(1);
        BoxRoot.Background = SidebarImage.Source is null ? Tint(glass) : Tint(amount);
    }

    /// <summary>侧边栏自定义背景图：按自己的模糊程度处理，读不到就当没设置过。</summary>
    private void ApplyBackgroundImage()
    {
        var path = S.BackgroundImagePath;
        var oldImage = SidebarImage.Source as Bitmap;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SidebarImage.Source = null;
            oldImage?.Dispose();
            SidebarImageHost.IsVisible = false;
            return;
        }

        try
        {
            SidebarImage.Source = new Bitmap(path);
            SidebarImage.Effect = new BlurEffect { Radius = Math.Clamp(S.BlurAmount, 0, 100) * 0.4 };
            SidebarImageHost.IsVisible = true;
        }
        catch
        {
            SidebarImage.Source = null;
            SidebarImageHost.IsVisible = false;
        }
        finally
        {
            oldImage?.Dispose();
        }
    }

    /// <summary>「ClassIsland 深色 / 浅色」主题：画刷直接引用宿主的同名资源，其余主题回落自带配色。</summary>
    private void ApplyThemePalette(SidebarTheme theme)
    {
        (string Ours, string Host)[] map =
        {
            ("SidebarBackgroundBrush", "SolidBackgroundFillColorBaseBrush"),
            ("SidebarBorderBrush", "ControlStrokeColorDefaultBrush"),
            ("SidebarForegroundBrush", "TextFillColorPrimaryBrush"),
            ("SidebarSubtleBrush", "TextFillColorSecondaryBrush"),
            ("SidebarHoverBrush", "ControlFillColorSecondaryBrush"),
            ("SidebarPressedBrush", "ControlFillColorTertiaryBrush"),
            ("CardBrush", "CardBackgroundFillColorDefaultBrush"),
            ("AccentBrush", "AccentFillColorDefaultBrush"),
            ("OnAccentBrush", "TextOnAccentFillColorPrimaryBrush"),
        };

        foreach (var (ours, host) in map)
        {
            Resources.Remove(ours);
            if (theme is SidebarTheme.IslandDark or SidebarTheme.IslandLight &&
                this.TryFindResource(host, ActualThemeVariant, out var value) && value is ISolidColorBrush brush)
            {
                Resources[ours] = brush;
            }
        }

        // 卡片代码生成的控件持有画刷引用：原地更新，保留聊天记录与输入状态。
        foreach (var (key, brush) in _brushes)
        {
            if (this.TryGetResource(key, ActualThemeVariant, out var resource) && resource is ISolidColorBrush solid)
            {
                brush.Color = solid.Color;
            }
        }
    }

    private void ApplyTypography(PocketSettings settings)
    {
        var typography = settings.Typography;
        var clock = settings.Clock;

        var baseSize = Math.Clamp(typography.FontSize, 10, 22);
        var scale = baseSize / 13.0 * (settings.Appearance.HighDpiProfile ? 1.5 : 1.0)
                    * SidebarOptions.NormalizeFontScale(S.FontScale);

        Resources["SidebarFontGreeting"] = Math.Clamp(19.5 * scale, 18, 29);
        Resources["SidebarFontLarge"] = 14.0 * scale;
        Resources["SidebarFontNormal"] = 13.0 * scale;
        Resources["SidebarFontSmall"] = 12.0 * scale;
        Resources["SidebarFontTiny"] = 11.0 * scale;
        Resources["SidebarFontClock"] = 11.0 * scale;
        Resources["SidebarFontClockTime"] = Math.Clamp(clock.FontSize, 16, 96);
        Resources["SidebarFontClockDate"] = Math.Clamp(clock.DateFontSize, 8, 32);
        Resources["SidebarFontClockWeather"] = Math.Clamp(clock.WeatherFontSize, 8, 32);

        FontSize = 13.0 * scale;
        FontFamily = ResolveFontFamily(typography.FontFamily);
    }

    private static FontFamily ResolveFontFamily(string name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            try
            {
                return new FontFamily(name);
            }
            catch
            {
                return FontFamily.Default;
            }
        }

        try
        {
            if (HostBridge.GetMainWindow()?.FontFamily is { } hostFont)
            {
                return hostFont;
            }
        }
        catch
        {
            // 宿主不可用时退回系统默认
        }

        return FontFamily.Default;
    }

    #endregion

    #region 卡片槽位

    private sealed class Slot
    {
        public required string Id { get; init; }
        public required ICard Card { get; init; }
        public required Border Root { get; init; }
        public required ContentControl Host { get; init; }
        public required Border Clip { get; init; }
        public required Button FoldButton { get; init; }
        public required Button SwapButton { get; init; }
        public required TextBlock Title { get; init; }
    }

    /// <summary>卡片折叠 / 展开的弹簧状态。放在窗口级：槽位重建（AI 状态变化、设置改动）时动画不会被清掉。</summary>
    private sealed class SlotAnim
    {
        public bool Target;
        public double From;
        public double Velocity0;
        public long Start;
    }

    private readonly Dictionary<string, SlotAnim> _slotAnims = new();

    private SidebarSettings S => _plugin.Settings.Sidebar;

    /// <summary>可以在侧边栏里出现的卡片（隐藏卡不进，已关掉的功能卡也不进）。</summary>
    private List<ICard> AvailableCards()
    {
        var cards = _registry.Cards.Where(c => !c.IsHidden).ToList();
        var enabled = cards.Where(c => c.IsEnabled).ToList();
        return enabled.Count > 0 ? enabled : cards;
    }

    private IReadOnlyList<string> CurrentIds()
        => SidebarPolicy.ResolveCards(AvailableCards().Select(c => c.Id), S.CardOrder, S.RemovedCards);

    /// <summary>按当前设置重拼全部槽位（顺序 / 展开 / 已拿掉）。</summary>
    private void RebuildSlots()
    {
        if (!_ready && CardStack is null)
        {
            return;
        }

        var ids = CurrentIds();
        var expanded = new HashSet<string>(SidebarPolicy.ResolveExpanded(ids, S.ExpandedCards));

        foreach (var slot in _slots)
        {
            slot.Host.Content = null;
            slot.Card.OnDeactivated();
        }

        _slots.Clear();
        CardStack.Children.Clear();

        foreach (var id in ids)
        {
            if (!_cardMap.TryGetValue(id, out var card))
            {
                continue;
            }

            var slot = BuildSlot(card, expanded.Contains(id));
            _slots.Add(slot);
            CardStack.Children.Add(slot.Root);
            card.OnActivated();
        }

        ResumeSlotAnims();
        RebuildBottom();
    }

    private Slot BuildSlot(ICard card, bool expanded)
    {
        var title = new TextBlock
        {
            Text = card.Title,
            FontSize = GetFontSize("SidebarFontNormal"),
            Foreground = GetBrush("SidebarForegroundBrush"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var fold = SlotButton(expanded ? "折叠" : "展开", expanded ? UiIcons.Fold : UiIcons.Unfold, () => ToggleFold(card.Id));
        var swap = SlotButton("切换卡片", UiIcons.Swap, () => SwapCard(card.Id));
        var remove = SlotButton("从侧边栏拿掉（可在控制台加回）", UiIcons.Remove, () => RemoveCard(card.Id));

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        header.Children.Add(title);
        Grid.SetColumn(fold, 1);
        Grid.SetColumn(swap, 2);
        Grid.SetColumn(remove, 3);
        header.Children.Add(fold);
        header.Children.Add(swap);
        header.Children.Add(remove);

        var host = new ContentControl
        {
            Content = card.Content,
            Height = SlotHeight,
            IsVisible = expanded,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch
        };

        // 展开 / 收起动画只动这层空壳的高度：动画期间卡片内容不参与布局和绘制，
        // 动画结束后才把内容显示出来并重载一遍，所以不会因为卡片太重而卡顿。
        var clip = new Border
        {
            Height = expanded ? SlotHeight : 0,
            ClipToBounds = true,
            IsVisible = true,
            Child = host
        };

        var body = new StackPanel { Spacing = 2, Margin = new Thickness(8, 6, 8, 8) };
        body.Children.Add(header);
        body.Children.Add(clip);

        var root = new Border { Child = body };
        root.Classes.Add("card");

        return new Slot
        {
            Id = card.Id,
            Card = card,
            Root = root,
            Host = host,
            Clip = clip,
            FoldButton = fold,
            SwapButton = swap,
            Title = title
        };
    }

    private Button SlotButton(string tip, string data, Action onClick)
    {
        // 与卡片内部的按钮图标同一套：实心 Material 路径，16px
        var icon = new PathIcon
        {
            Data = Geometry.Parse(data),
            Width = 16,
            Height = 16,
            Foreground = GetBrush("SidebarForegroundBrush")
        };

        var button = new Button { Content = icon };
        button.Classes.Add("slot");
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>表头「折叠 / 展开」：只动这一张卡，并记住状态。</summary>
    private void ToggleFold(string id)
    {
        var ids = CurrentIds();
        var expanded = new HashSet<string>(SidebarPolicy.ResolveExpanded(ids, S.ExpandedCards));
        if (!expanded.Remove(id))
        {
            expanded.Add(id);
        }

        S.ExpandedCards = ids.Where(expanded.Contains).ToList();
        _plugin.SaveSettings();

        var slot = _slots.FirstOrDefault(x => x.Id == id);
        if (slot is null)
        {
            return;
        }

        var open = expanded.Contains(id);
        ToolTip.SetTip(slot.FoldButton, open ? "折叠" : "展开");
        if (slot.FoldButton.Content is PathIcon icon)
        {
            icon.Data = Geometry.Parse(open ? UiIcons.Fold : UiIcons.Unfold);
        }

        AnimateSlot(slot, open);
    }

    /// <summary>
    /// 单张卡片的展开 / 收起：弹簧动画驱动高度。
    /// 动画期间不显示卡片内容；展开到位后才显示并重载，避免重内容拖慢动画。
    /// </summary>
    private void AnimateSlot(Slot slot, bool open)
    {
        slot.Host.IsVisible = false; // 动画期间内容不显示

        if (!PocketMotion.Enabled)
        {
            _slotAnims.Remove(slot.Id);
            slot.Clip.Height = open ? SlotHeight : 0;
            slot.Host.IsVisible = open;
            if (open)
            {
                slot.Card.ReloadSettings();
            }

            return;
        }

        _slotAnims[slot.Id] = new SlotAnim
        {
            Target = open,
            From = slot.Clip.Height,
            Velocity0 = 0,
            Start = Stopwatch.GetTimestamp()
        };
        _slotMotion.Start();
    }

    /// <summary>推进一张卡的弹簧；返回是否还在动。</summary>
    private bool StepSlot(Slot slot, SlotAnim anim)
    {
        var elapsed = Stopwatch.GetElapsedTime(anim.Start).TotalSeconds;
        var target = anim.Target ? SlotHeight : 0;
        // 解析解只认「起点 + 初速度 + 已过时间」，每帧都用同一组初值，不会累积误差
        var (position, velocity) = SidebarSpring.Evaluate(anim.From, target, anim.Velocity0, elapsed);
        slot.Clip.Height = Math.Max(0, position);
        slot.Host.IsVisible = false; // 动画期间内容始终不显示

        if (!SidebarSpring.IsSettled(position, velocity, target))
        {
            return true;
        }

        slot.Clip.Height = target;
        slot.Host.IsVisible = anim.Target;
        if (anim.Target)
        {
            slot.Card.ReloadSettings(); // 展开到位后重载，动画期间的数据不过期
        }

        return false;
    }

    /// <summary>槽位重建后，把还在跑的动画接回去（按当前经过的时间续上，不会跳变）。</summary>
    private void ResumeSlotAnims()
    {
        foreach (var slot in _slots)
        {
            if (_slotAnims.TryGetValue(slot.Id, out var anim))
            {
                StepSlot(slot, anim);
            }
        }
    }

    /// <summary>表头「切换卡片」：把这张卡换成下一张还没放进侧边栏的卡（位置不变）。</summary>
    private void SwapCard(string id)
    {
        var ids = CurrentIds().ToList();
        var available = _registry.Cards.Where(c => !c.IsHidden).Select(c => c.Id).ToList();
        var next = SidebarPolicy.NextCardId(id, available, ids, S.RemovedCards);
        if (next is null)
        {
            SetStatus("没有可替换的卡片了");
            return;
        }

        var expanded = new HashSet<string>(SidebarPolicy.ResolveExpanded(ids, S.ExpandedCards));
        S.CardOrder = ids.Select(x => x == id ? next : x).ToList();
        if (expanded.Contains(id))
        {
            S.ExpandedCards = S.CardOrder.Where(expanded.Contains).ToList();
            if (!S.ExpandedCards.Contains(next))
            {
                S.ExpandedCards.Add(next);
            }
        }

        _plugin.SaveSettings();
        RebuildSlots();
    }

    /// <summary>表头「删除」：从侧边栏拿掉并记住（其它模式不受影响，控制台可加回）。</summary>
    private void RemoveCard(string id)
    {
        var ids = CurrentIds().ToList();
        if (ids.Count <= 1)
        {
            SetStatus("侧边栏至少保留一张卡片");
            return;
        }

        // 先把当前解析结果落成顺序，否则「默认顺序」下的删除不会生效。
        S.CardOrder = ids;
        S.ExpandedCards = SidebarPolicy.ResolveExpanded(ids, S.ExpandedCards).ToList();
        SidebarPolicy.RemoveCard(S, id);
        _plugin.SaveSettings();
        RebuildSlots();
        SetStatus("已从侧边栏拿掉，可在控制台加回");
    }

    #endregion

    #region 控制台

    /// <summary>重建控制台：启动程序（与快捷方式卡共用同一份数据）+ 三个管理动作。</summary>
    // 与「快捷方式」卡片同一套磁贴配色，保证侧边栏里的图标和其它模式长得一样
    private static readonly Color[] ShortcutColors =
    {
        Color.Parse("#FF4A90D9"), Color.Parse("#FF37A26B"), Color.Parse("#FFD9822B"),
        Color.Parse("#FF8E6BD1"), Color.Parse("#FFCC4B4B"), Color.Parse("#FF2F9E9E"),
        Color.Parse("#FFB8860B"), Color.Parse("#FF5B7BC4")
    };

    private static Color ColorFromName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return ShortcutColors[0];
        }

        var hash = 0;
        foreach (var c in name)
        {
            hash = hash * 31 + c;
        }

        return ShortcutColors[(hash & 0x7FFFFFFF) % ShortcutColors.Length];
    }

    private string IconFolder => Path.Combine(_plugin.PluginConfigFolder, "Icons");

    /// <summary>底部整体重建：控制台 / 启动台 + 三种排列 + 工具条。</summary>
    private void RebuildBottom()
    {
        if (LauncherHost is null || ConsoleActions is null)
        {
            return;
        }

        var view = SidebarOptions.NormalizeView(S.BottomView);
        var layout = SidebarOptions.NormalizeLayout(S.LaunchLayout);
        var launchpad = view == SidebarOptions.ViewLaunchpad;

        BottomTitle.Text = launchpad ? "启动台" : "控制台";
        ConsoleActions.IsVisible = !launchpad;
        BottomBar.IsVisible = launchpad && S.ShowBottomBar;
        MoreButton.IsVisible = launchpad;

        LauncherHost.Children.Clear();
        ConsoleActions.Children.Clear();

        var shortcuts = _plugin.Settings.Shortcuts;
        if (shortcuts.Count == 0)
        {
            LauncherHost.Children.Add(new TextBlock
            {
                Text = "还没有启动项（在「快捷方式」卡里添加）",
                FontSize = GetFontSize("SidebarFontTiny"),
                Foreground = GetBrush("SidebarSubtleBrush"),
                Margin = new Thickness(0, 4, 0, 4)
            });
        }
        else if (layout == SidebarOptions.LayoutRows)
        {
            var rows = new StackPanel { Spacing = 2 };
            foreach (var item in shortcuts)
            {
                rows.Children.Add(CreateLauncherRow(item));
            }

            LauncherHost.Children.Add(rows);
        }
        else if (layout == SidebarOptions.LayoutGrid)
        {
            var grid = new WrapPanel { ItemWidth = 76, ItemHeight = 78, Orientation = Avalonia.Layout.Orientation.Horizontal };
            foreach (var item in shortcuts)
            {
                grid.Children.Add(CreateLauncherTile(item));
            }

            LauncherHost.Children.Add(grid);
        }
        else
        {
            var chips = new WrapPanel { ItemHeight = 34, Orientation = Avalonia.Layout.Orientation.Horizontal };
            foreach (var item in shortcuts)
            {
                chips.Children.Add(CreateLauncherChip(item));
            }

            LauncherHost.Children.Add(chips);
        }

        // 控制台视图：管理卡片 / 恢复默认布局 / 关闭侧边栏（自带功能用真实图标，不写首字）
        ConsoleActions.Children.Add(ConsoleButton(UiIcons.Apps, "管理卡片", OpenManageCards));
        ConsoleActions.Children.Add(ConsoleButton(UiIcons.Restore, "恢复默认布局", ResetLayout));
        ConsoleActions.Children.Add(ConsoleButton(UiIcons.Logout, "关闭侧边栏", ExitSidebarMode));
    }

    /// <summary>启动项图标：样式与「快捷方式」卡一致——有系统/自定义图标直接显示，没有才用首字色块。</summary>
    private Control CreateLauncherIcon(ShortcutItem item, double size)
    {
        var name = string.IsNullOrWhiteSpace(item.Name) ? item.Path : item.Name;
        var bitmap = ShortcutIconLoader.TryLoad(item, IconFolder);

        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size <= 22 ? 5 : 10),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            Background = bitmap is null ? new SolidColorBrush(ColorFromName(name)) : Brushes.Transparent,
            Child = bitmap is null
                ? new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(name) ? "?" : name[..1].ToUpperInvariant(),
                    FontSize = size <= 22 ? 11 : 18,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                }
                : new Image { Source = bitmap, Width = size - 2, Height = size - 2, Stretch = Stretch.Uniform }
        };
    }

    private void Launch(ShortcutItem item)
    {
        try
        {
            ShortcutLauncher.Launch(item);
        }
        catch (Exception ex)
        {
            SetStatus($"启动失败：{ex.Message}");
        }
    }

    /// <summary>大行列表：每行一个程序（图标 + 名字），整行可点。</summary>
    private Control CreateLauncherRow(ShortcutItem item)
    {
        var name = string.IsNullOrWhiteSpace(item.Name) ? item.Path : item.Name;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var icon = CreateLauncherIcon(item, 24);
        row.Children.Add(icon);
        Grid.SetColumn(icon, 0);

        var label = new TextBlock
        {
            Text = name,
            FontSize = GetFontSize("SidebarFontSmall"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(10, 0, 0, 0),
            Foreground = GetBrush("SidebarForegroundBrush")
        };
        row.Children.Add(label);
        Grid.SetColumn(label, 1);

        var button = new Button
        {
            Content = row,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            Padding = new Thickness(8, 6),
            Margin = new Thickness(0, 0, 0, 2),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8)
        };
        ToolTip.SetTip(button, ShortcutLauncher.Describe(item));
        button.Click += (_, _) => Launch(item);
        return button;
    }

    /// <summary>图标网格：图标在上、名字在下。</summary>
    private Control CreateLauncherTile(ShortcutItem item)
    {
        var name = string.IsNullOrWhiteSpace(item.Name) ? item.Path : item.Name;
        var content = new StackPanel { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, Spacing = 5 };
        content.Children.Add(CreateLauncherIcon(item, 38));
        content.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = GetFontSize("SidebarFontTiny"),
            MaxWidth = 70,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            Foreground = GetBrush("SidebarForegroundBrush")
        });

        var button = new Button
        {
            Content = content,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2),
            CornerRadius = new CornerRadius(8)
        };
        ToolTip.SetTip(button, ShortcutLauncher.Describe(item));
        button.Click += (_, _) => Launch(item);
        return button;
    }

    /// <summary>胶囊小按钮（0.12.0.4 的样子）。</summary>
    private Control CreateLauncherChip(ShortcutItem item)
    {
        var name = string.IsNullOrWhiteSpace(item.Name) ? item.Path : item.Name;
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(CreateLauncherIcon(item, 20));
        row.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = GetFontSize("SidebarFontSmall"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = GetBrush("SidebarForegroundBrush")
        });

        var button = new Button
        {
            Content = row,
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(8, 4)
        };
        button.Classes.Add("pill");
        ToolTip.SetTip(button, ShortcutLauncher.Describe(item));
        button.Click += (_, _) => Launch(item);
        return button;
    }

    private Button ConsoleButton(string icon, string text, Action onClick)
    {
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new PathIcon
        {
            Width = 16,
            Height = 16,
            Data = Geometry.Parse(icon),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = GetBrush("SidebarSubtleBrush")
        });
        row.Children.Add(new TextBlock
        {
            Text = text,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            FontSize = GetFontSize("SidebarFontSmall")
        });

        var button = new Button
        {
            Content = row,
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(10, 4)
        };
        button.Classes.Add("pill");
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>排列方式下拉项：图标 + 文字，和卡片里的选项同一套图标风格。</summary>
    private ComboBoxItem LayoutItem(string icon, string text, int tag)
    {
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new PathIcon
        {
            Width = 16,
            Height = 16,
            Data = Geometry.Parse(icon),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = GetBrush("SidebarSubtleBrush")
        });
        row.Children.Add(new TextBlock
        {
            Text = text,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        });

        return new ComboBoxItem { Content = row, Tag = tag };
    }

    /// <summary>切换底部视图（控制台 ↔ 启动台），立即落档。</summary>
    private void SwitchView_OnClick(object? sender, RoutedEventArgs e)
    {
        S.BottomView = SidebarOptions.NormalizeView(S.BottomView) == SidebarOptions.ViewLaunchpad
            ? SidebarOptions.ViewConsole
            : SidebarOptions.ViewLaunchpad;
        _plugin.SaveSettings();
        RebuildBottom();
    }

    /// <summary>启动台「…」：排列方式 / 工具条。</summary>
    private void More_OnClick(object? sender, RoutedEventArgs e)
    {
        var body = new StackPanel { Spacing = 8 };

        body.Children.Add(new TextBlock
        {
            Text = "排列方式",
            FontSize = GetFontSize("SidebarFontSmall"),
            Foreground = GetBrush("SidebarSubtleBrush")
        });

        var layouts = new ComboBox { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        layouts.Items.Add(new ComboBoxItem { Content = "大行列表（每行一个）" });
        layouts.Items.Add(new ComboBoxItem { Content = "图标网格" });
        layouts.Items.Add(new ComboBoxItem { Content = "胶囊小按钮" });
        layouts.SelectedIndex = SidebarOptions.NormalizeLayout(S.LaunchLayout);
        body.Children.Add(layouts);

        var bar = new CheckBox { Content = "显示底部工具条（时钟 / 启动项 / 设置 / 收回）", IsChecked = S.ShowBottomBar };
        body.Children.Add(bar);

        body.Children.Add(new TextBlock
        {
            Text = "启动台只启动程序；要管理卡片请切回「控制台」。",
            FontSize = GetFontSize("SidebarFontTiny"),
            Foreground = GetBrush("SidebarSubtleBrush"),
            TextWrapping = TextWrapping.Wrap
        });

        _sheets.Open("启动台设置", body, onOk: () =>
        {
            S.LaunchLayout = SidebarOptions.NormalizeLayout(layouts.SelectedIndex);
            S.ShowBottomBar = bar.IsChecked == true;
            _plugin.SaveSettings();
            RebuildBottom();
            SetStatus("启动台已更新");
        }, okText: "应用");
    }

    /// <summary>工具条「时钟」：把时钟卡片放进侧边栏并展开。</summary>
    private void Clock_OnClick(object? sender, RoutedEventArgs e) => FocusCard("time");

    /// <summary>工具条「启动项」：把快捷方式卡片放进侧边栏并展开。</summary>
    private void Shortcuts_OnClick(object? sender, RoutedEventArgs e) => FocusCard("shortcuts");

    private void FocusCard(string id)
    {
        if (!CurrentIds().Contains(id))
        {
            SidebarPolicy.RestoreCard(S, id);
        }

        if (!S.ExpandedCards.Contains(id))
        {
            S.ExpandedCards.Add(id);
        }

        _plugin.SaveSettings();
        RebuildSlots();
        SetStatus("已展开卡片");
    }

    /// <summary>工具条「设置」：侧边栏最常用的几项，改完立即生效。</summary>
    private void QuickSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        var body = new StackPanel { Spacing = 8 };

        TextBlock Row(string label) => new()
        {
            Text = label,
            FontSize = GetFontSize("SidebarFontSmall"),
            Foreground = GetBrush("SidebarSubtleBrush")
        };

        body.Children.Add(Row("上课时"));
        var classCombo = new ComboBox { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        classCombo.Items.Add(new ComboBoxItem { Content = "保持把手（推荐）" });
        classCombo.Items.Add(new ComboBoxItem { Content = "完全隐藏" });
        classCombo.Items.Add(new ComboBoxItem { Content = "不受上课影响，照常展开" });
        classCombo.SelectedIndex = SidebarPolicy.NormalizeClassBehavior(S.ClassBehavior);
        body.Children.Add(classCombo);

        body.Children.Add(Row("层级"));
        var layerCombo = new ComboBox { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        layerCombo.Items.Add(new ComboBoxItem { Content = "桌面层（默认）" });
        layerCombo.Items.Add(new ComboBoxItem { Content = "壁纸层（预留，同桌面层）" });
        layerCombo.Items.Add(new ComboBoxItem { Content = "普通层" });
        layerCombo.Items.Add(new ComboBoxItem { Content = "始终置顶" });
        layerCombo.SelectedIndex = SidebarOptions.NormalizeLayer(S.LayerMode);
        body.Children.Add(layerCombo);

        var widthLabel = Row($"宽度 {SidebarOptions.NormalizeWidth(S.Width):0} DIP");
        body.Children.Add(widthLabel);
        var width = new Slider
        {
            Minimum = SidebarGeometry.MinWidth,
            Maximum = SidebarGeometry.MaxWidth,
            TickFrequency = 10,
            IsSnapToTickEnabled = true,
            Value = SidebarOptions.NormalizeWidth(S.Width)
        };
        width.PropertyChanged += (_, args) =>
        {
            if (args.Property == Slider.ValueProperty)
            {
                widthLabel.Text = $"宽度 {width.Value:0} DIP";
            }
        };
        body.Children.Add(width);

        var raise = new CheckBox { Content = "鼠标碰到屏幕右缘时临时浮到最上层", IsChecked = S.RaiseOnEdgeHover };
        body.Children.Add(raise);

        _sheets.Open("侧边栏设置", body, onOk: () =>
        {
            S.ClassBehavior = SidebarPolicy.NormalizeClassBehavior(classCombo.SelectedIndex);
            S.LayerMode = SidebarOptions.NormalizeLayer(layerCombo.SelectedIndex);
            S.Width = SidebarOptions.NormalizeWidth(width.Value);
            S.RaiseOnEdgeHover = raise.IsChecked == true;
            _plugin.SaveSettings();
            ApplySidebarSettings();
            SetStatus("侧边栏设置已更新");
        }, okText: "应用");
    }

    /// <summary>控制台「管理卡片」：勾选要在侧边栏里出现的卡片（拿掉的会被记住）。</summary>
    private void OpenManageCards()
    {
        var ids = CurrentIds();
        var body = new StackPanel { Spacing = 6 };
        var checks = new List<(string Id, CheckBox Box)>();

        foreach (var card in _registry.Cards.Where(c => !c.IsHidden))
        {
            var box = new CheckBox
            {
                Content = string.IsNullOrEmpty(card.Subtitle) ? card.Title : $"{card.Title}（{card.Subtitle}）",
                IsChecked = ids.Contains(card.Id)
            };
            body.Children.Add(box);
            checks.Add((card.Id, box));
        }

        body.Children.Add(new TextBlock
        {
            Text = "取消勾选 = 从侧边栏拿掉并记住；其它呈现模式不受影响。",
            FontSize = GetFontSize("SidebarFontTiny"),
            Foreground = GetBrush("SidebarSubtleBrush"),
            TextWrapping = TextWrapping.Wrap
        });

        _sheets.Open("管理侧边栏卡片", body, onOk: () =>
        {
            var order = CurrentIds().ToList();
            S.CardOrder = order;
            foreach (var (id, box) in checks)
            {
                var want = box.IsChecked == true;
                var present = order.Contains(id);
                if (want && !present)
                {
                    SidebarPolicy.RestoreCard(S, id);
                }
                else if (!want && present)
                {
                    if (order.Count <= 1)
                    {
                        continue; // 至少留一张
                    }

                    SidebarPolicy.RemoveCard(S, id);
                }
            }

            S.ExpandedCards = SidebarPolicy.ResolveExpanded(CurrentIds(), S.ExpandedCards).ToList();
            _plugin.SaveSettings();
            RebuildSlots();
            SetStatus("侧边栏卡片已更新");
        }, okText: "应用");
    }

    /// <summary>控制台「恢复默认布局」：顺序、展开、已拿掉清单全部回到默认。</summary>
    private void ResetLayout()
    {
        SidebarPolicy.ResetLayout(S);
        _plugin.SaveSettings();
        RebuildSlots();
        SetStatus("已恢复默认布局");
    }

    /// <summary>控制台「关闭侧边栏」：关掉侧边栏总开关（主窗口 / 其它模式不受影响）。</summary>
    private void ExitSidebarMode()
    {
        S.Enabled = false;
        _plugin.SaveSettings();
        _plugin.ApplyPresentationMode();
    }

    #endregion

    #region 状态机与几何

    private bool Busy => _sheets.IsOpen || FocusManager?.GetFocusedElement() is TextBox;

    /// <summary>上课 / 托盘隐藏决定的静止态：指针悬停时临时展开，离开后回到这里。</summary>
    private SidebarState RestingState
    {
        get
        {
            if (_userHidden)
            {
                return SidebarState.Hidden;
            }

            return SidebarPolicy.ResolveRestingState(
                S.ClassBehavior, _displayPolicy.IsInClassTime(), _wokenThisClass);
        }
    }

    private PixelRect GetWorkingArea()
    {
        try
        {
            if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
            {
                return screen.WorkingArea;
            }
        }
        catch
        {
            // 屏幕信息还没就绪
        }

        return new PixelRect(0, 0, 1920, 1040);
    }

    private double Scaling
    {
        get
        {
            try
            {
                var scale = (Screens.ScreenFromWindow(this) ?? Screens.Primary)?.Scaling ?? 1.0;
                return scale <= 0 ? 1.0 : scale;
            }
            catch
            {
                return 1.0;
            }
        }
    }

    /// <summary>按设置套层级：桌面层 / 壁纸层（按桌面层）沉底，普通层不动，始终置顶。</summary>
    /// <remarks>把手态例外：始终置顶，保证梯形把手可见可点（不依赖碰右缘浮起）。</remarks>
    private void ApplyLayer()
    {
        if (_state == SidebarState.Handle)
        {
            Topmost = true;
            return;
        }

        var layer = SidebarOptions.NormalizeLayer(S.LayerMode);
        Topmost = layer == SidebarOptions.LayerTopmost;
        if (layer is SidebarOptions.LayerDesktop or SidebarOptions.LayerWallpaper)
        {
            SidebarLayer.Sink(this);
        }
    }

    /// <summary>按当前展开进度摆窗口：永远贴右缘，位置从不存档。</summary>
    private void Layout()
    {
        _area = GetWorkingArea();
        var scale = Scaling;
        var full = SidebarGeometry.ClampWidth(SidebarOptions.NormalizeWidth(S.Width), _area, scale);

        Height = SidebarOptions.Height(_area, scale, S.FillHeight, S.Height, S.TopMargin, S.BottomMargin);
        BoxRoot.Width = full;
        BoxRoot.CornerRadius = new CornerRadius(SidebarOptions.NormalizeCornerRadius(S.CornerRadius));
        Width = SidebarGeometry.Width(full, _amount);

        BoxRoot.IsVisible = _amount > 0;
        BoxRoot.IsHitTestVisible = _amount >= 0.98;
        SidebarHandleBar.IsVisible = _amount <= 0.02;

        var right = SidebarGeometry.Position(_area, scale, Width);
        Position = new PixelPoint(right.X, SidebarOptions.Top(_area, scale, S.TopMargin));
    }

    private void SetState(SidebarState target, bool animate = true)
    {
        if (target == SidebarState.Hidden)
        {
            _state = SidebarState.Hidden;
            _autoClose.Stop();
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        _state = target;
        if (!IsVisible)
        {
            Show();
        }

        ApplyLayer();

        AnimateTo(target == SidebarState.Open ? 1 : 0, animate);
    }

    private void AnimateTo(double target, bool animate)
    {
        _autoClose.Stop();
        _amountTarget = target;

        if (!animate || !PocketMotion.Enabled)
        {
            _motion.Stop();
            _animating = false;
            _velocity0 = 0;
            _velocity = 0;
            _amount = target;
            Layout();
            if (target >= 1)
            {
                FinishExpand();
            }

            return;
        }

        // 动画期间整盒内容不显示：只动盒子的宽度，帧里没有卡片布局和绘制，自然不卡。
        SetContentVisible(false);

        _amountFrom = _amount;
        _velocity0 = 0;
        _velocity = 0;
        _animStart = Stopwatch.GetTimestamp();
        _animating = true;
        _motion.Start();
    }

    private void OnMotionTick(object? sender, EventArgs e)
    {
        var busy = false;

        if (_animating)
        {
            var elapsed = Stopwatch.GetElapsedTime(_animStart).TotalSeconds;
            var (position, velocity) = SidebarSpring.Evaluate(_amountFrom, _amountTarget, _velocity0, elapsed);
            _velocity = velocity;
            _amount = SidebarSpring.ToProgress(position);
            Layout();

            if (SidebarSpring.IsSettled(position, velocity, _amountTarget))
            {
                _animating = false;
                _velocity = 0;
                _amount = _amountTarget;
                Layout();
                if (_amountTarget >= 1)
                {
                    FinishExpand();
                }
            }
            else
            {
                busy = true;
            }
        }

        if (!busy)
        {
            _motion.Stop();
        }
    }

    private void OnSlotMotionTick(object? sender, EventArgs e)
    {
        if (_slotAnims.Count == 0)
        {
            _slotMotion.Stop();
            return;
        }

        foreach (var id in _slotAnims.Keys.ToList())
        {
            var slot = _slots.FirstOrDefault(x => x.Id == id);
            if (slot is null || !StepSlot(slot, _slotAnims[id]))
            {
                _slotAnims.Remove(id);
            }
        }

        if (_slotAnims.Count == 0)
        {
            _slotMotion.Stop();
        }
    }

    /// <summary>动画期间隐藏标题、卡片区与底部面板（背景图与把手照常显示）。</summary>
    private void SetContentVisible(bool visible)
    {
        HeaderBar.IsVisible = visible;
        CardsScroll.IsVisible = visible;
        ConsolePanel.IsVisible = visible;
    }

    /// <summary>展开到位：内容显示出来，并把卡片与底部重载一遍，保证动画期间的数据不过期。</summary>
    private void FinishExpand()
    {
        SetContentVisible(true);
        foreach (var slot in _slots)
        {
            if (slot.Host.IsVisible)
            {
                slot.Card.ReloadSettings();
            }
        }

        RebuildBottom();
        RestartAutoClose();
    }

    private void RestartAutoClose()
    {
        _autoClose.Interval = TimeSpan.FromMilliseconds(SidebarPolicy.NormalizeAutoCloseDelay(S.AutoCloseDelayMs));
        _autoClose.Stop();
        if (_state == SidebarState.Open)
        {
            _autoClose.Start();
        }
    }

    private void OnAutoCloseTick(object? sender, EventArgs e)
    {
        if (!SidebarPolicy.ShouldAutoClose(IsPointerOver, Busy))
        {
            _autoClose.Stop();
            return; // 还在操作：等指针离开时再重新计时
        }

        _autoClose.Stop();
        SetState(RestingState == SidebarState.Hidden ? SidebarState.Handle : RestingState);
    }

    private void Root_OnPointerEntered(object? sender, PointerEventArgs e)
    {
        _autoClose.Stop();
        // 隐藏态不再悬停自动展开（0.12.0.6：改为双击梯形把手呼出，避免与系统右缘手势冲突）
    }

    private void Root_OnPointerExited(object? sender, PointerEventArgs e) => RestartAutoClose();

    private void Root_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // 保留作兜底：把手双击呼出是主路径，这里只在把手没拦截到时（理论上不会）兜底展开
        if (_state != SidebarState.Open)
        {
            _wokenThisClass = true;
            SetState(SidebarState.Open);
        }
    }

    /// <summary>梯形把手：单击拦截（不冒泡成 RootGrid 单击呼出），双击呼出。</summary>
    private void HandleBar_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true; // 单击不呼出：只认双击，避免与 Win10 通知中心的右缘手势抢

        var now = DateTime.Now;
        var isDouble = (now - _handleLastTap).TotalMilliseconds < 450;
        _handleLastTap = now;

        if (isDouble)
        {
            _wokenThisClass = true; // 双击呼出 = 本节课不再自动隐藏
            SetState(SidebarState.Open);
        }
    }

    private void Collapse_OnClick(object? sender, RoutedEventArgs e) => SetState(SidebarState.Handle);

    #endregion

    #region 周期任务

    private void OnTick()
    {
        var inClass = _displayPolicy.IsInClassTime();
        if (inClass != _wasInClass)
        {
            if (inClass)
            {
                _wokenThisClass = false; // 新一节课重新允许自动隐藏
            }

            _wasInClass = inClass;
        }

        var resting = RestingState;
        if (resting == SidebarState.Hidden)
        {
            if (IsVisible)
            {
                _state = SidebarState.Hidden;
                Hide();
            }
        }
        else
        {
            if (!IsVisible)
            {
                Show();
            }

            if (_state == SidebarState.Hidden)
            {
                // 层级由 SetState 统一处理（Handle 置顶 / Open 按层级沉底）
                SetState(resting, animate: false);
            }
        }

        foreach (var slot in _slots)
        {
            slot.Card.OnTick();
        }

        if (_area != GetWorkingArea())
        {
            Layout();
        }
    }

    private void OnAnimationTick()
    {
        foreach (var slot in _slots)
        {
            if (slot.Host.IsVisible)
            {
                slot.Card.OnAnimationTick(1);
            }
        }
    }

    /// <summary>鼠标碰到右缘 / 指针在侧边栏里时临时浮到最上层，否则沉回桌面层。</summary>
    private void OnEdgeTick()
    {
        if (!IsVisible)
        {
            return;
        }

        // 把手态不参与碰右缘浮起 / 沉回：梯形把手始终置顶（SetState 里设的），
        // 让它保持可点，否则又退回「碰右缘才浮起、和系统通知中心抢」的老路。
        if (_state == SidebarState.Handle)
        {
            return;
        }

        var layer = SidebarOptions.NormalizeLayer(S.LayerMode);
        if (layer == SidebarOptions.LayerTopmost)
        {
            _raised = false;
            return; // 始终置顶：不用再浮起 / 沉回
        }

        var near = CursorProbe.TryGetCursor(out var cursor) && SidebarGeometry.IsNearRightEdge(cursor, _area);
        var raise = SidebarPolicy.ShouldRaise(S.RaiseOnEdgeHover, near, IsPointerOver);
        if (raise == _raised)
        {
            return;
        }

        _raised = raise;
        if (layer is SidebarOptions.LayerDesktop or SidebarOptions.LayerWallpaper)
        {
            if (raise)
            {
                SidebarLayer.Raise(this);
            }
            else
            {
                SidebarLayer.Sink(this);
            }
        }
        else
        {
            Topmost = raise; // 普通层：只在碰右缘 / 悬停时临时置顶
        }
    }

    #endregion

    #region 弹层转发

    private void SheetHost_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.Handled)
        {
            return;
        }

        _sheets.Close();
        e.Handled = true;
    }

    private void SheetOk_OnClick(object? sender, RoutedEventArgs e) => _sheets.Ok_OnClick();

    private void SheetCancel_OnClick(object? sender, RoutedEventArgs e) => _sheets.Cancel_OnClick();

    private void SheetExtra_OnClick(object? sender, RoutedEventArgs e) => _sheets.Extra_OnClick();

    private void SheetBackdrop_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        => _sheets.Backdrop_OnPointerPressed(e.Source);

    #endregion

    #region 对外接口（插件 / 设置页）

    /// <summary>当前状态（Hidden / Handle / Open），0.12.0.8：供插件区分「把手态不打扰」。</summary>
    public SidebarState State => _state;

    /// <summary>托盘「隐藏 / 显示」同步用户手动隐藏标志。</summary>
    public void SetUserHidden(bool hidden)
    {
        _userHidden = hidden;
        _displayPolicy.SetUserHidden(hidden);
    }

    /// <summary>托盘「显示」/ 上课中手动唤醒：展开并保持，本节课不再自动隐藏。</summary>
    public void Wake()
    {
        SetUserHidden(false);
        _wokenThisClass = true;
        SetState(SidebarState.Open);
    }

    /// <summary>设置页改了侧边栏选项后立即套用。</summary>
    public void ApplySidebarSettings()
    {
        if (!_ready)
        {
            return;
        }

        ApplyAppearance();
        ApplyLayer();
        RestartAutoClose();
        Layout();
        RebuildSlots();
        RebuildBottom();
    }

    /// <summary>设置页切换呈现模式时由插件调用（侧边栏没有「模式内切换」）。</summary>
    public void ReloadSettings() => ApplySidebarSettings();

    #endregion
}
