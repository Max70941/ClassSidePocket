using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Interactivity;
using ClassSidePocket.Models;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Services.Settings;

namespace ClassSidePocket.Views.Settings;

/// <summary>
/// 窗口设置独立弹窗（0.10.2-dev 新增）：把原先散在主设置页里的
/// 尺寸 / 位置 / 层级 / 显示策略 / 收起图标等参数集中到一个自己的 Window 里，
/// 顶部带一个「小幕布」——按屏幕工作区比例实时预览面板的位置与大小，
/// 改动先在幕布上平滑移动，再反映到真实窗口。
/// </summary>
public partial class WindowSettingsWindow : Window
{
    private bool _loading;
    private bool _positionDirty;
    // 窗口拖动后的坐标回写输入框时，不当作“用户改了坐标”
    private bool _syncingText;

    // ---- 幕布预览 ----
    private readonly Rectangle _screenRect = new();
    private readonly Rectangle _panelRect = new();
    private readonly Rectangle _collapsedRect = new();
    // 0.10.3-dev 桌面装饰：底部任务栏 + 左侧一列桌面图标（随屏幕矩形等比摆放）
    private readonly Rectangle _taskbarRect = new();
    private readonly List<Rectangle> _desktopIcons = new();
    private readonly DispatcherTimer _curtainTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    // 幕布坐标系（DIP，随窗口缩放）；_panelCurrent / _collapsedCurrent 是面板 / 收起图标的当前插值位置
    // 0.10.3-dev 修复：收起图标改用自维护字段——Canvas 子元素的 Bounds.X/Y 恒为 (0,0)，
    // SetLeft/SetTop 不改变 Bounds，拿 Bounds 做插值基准会永远从屏幕左上角出发，
    // 停在目标的 35% 处，目标一变就跳位（预览图标“到处跑、跑出幕布”的根因）
    private Rect _screenBounds;
    private Rect _panelTarget;
    private Rect _panelCurrent;
    private Rect _panelFrom;
    private Rect _collapsedTarget;
    private Rect _collapsedCurrent;
    private Rect _collapsedFrom;
    private long _curtainStart;
    private bool _curtainAnimating;
    // 工作区 → 幕布缩放；几何是否已初始化
    private double _curtainScale;
    private bool _hasGeometry;
    // 当前预览对应的「真实屏幕坐标 / DIP 尺寸」，只用于文本显示（幕布坐标不能直接除缩放）
    private PixelPoint _infoPosition;
    private double _infoWidth;
    private double _infoHeight;
    private bool _infoIsDip;

    /// <summary>全局单例：重复点按钮只唤起同一个窗口，避免多份编辑器互相覆盖。</summary>
    public static WindowSettingsWindow? Instance { get; private set; }

    public WindowSettingsWindow()
    {
        Instance = this;
        InitializeComponent();
        SettingsLayout.Connect(this, LayoutToggle);

        // 0.10.9.1：豁免 ClassIsland 全局 OSK 避让（触摸键盘平移残留），同 PocketWindow
        Shell.Layer.OskShiftGuard.Attach(this);

        _loading = true;
        LoadValues();
        _loading = false;

        LiveApply.Hook(this, () => _loading || _syncingText, ApplyLive);
        PositionModeCombo.SelectionChanged += (_, _) => UpdatePositionFields();
        UpdatePositionFields();

        LeftBox.TextChanging += (_, _) =>
        {
            if (!_loading && !_syncingText)
            {
                _positionDirty = true;
            }
        };
        TopBox.TextChanging += (_, _) =>
        {
            if (!_loading && !_syncingText)
            {
                _positionDirty = true;
            }
        };

        if (PocketPlugin.Current is { } plugin)
        {
            plugin.WindowBoundsChanged += OnWindowBoundsChanged;
        }

        Closed += (_, _) =>
        {
            Instance = null;
            if (PocketPlugin.Current is { } p)
            {
                p.WindowBoundsChanged -= OnWindowBoundsChanged;
            }

            _curtainTimer.Stop();
        };

        Opened += (_, _) => _curtainTimer.Start();

        _curtainTimer.Tick += (_, _) => UpdateCurtain();

        // 弹窗本身缩放 / 改变尺寸时幕布重排（0.10.3-dev：此前只在载入和应用设置时算几何，
        // resize 后画布变了但幕布还是旧比例，装饰与面板会错位）
        CurtainCanvas.SizeChanged += (_, _) => UpdateCurtainTargets();
        SizeChanged += (_, e) =>
        {
            CurtainFrame.Height = Math.Clamp(e.NewSize.Height - 425, 60, 120);
        };
    }

    private static PocketSettings? Settings => PocketPlugin.Current?.Settings;
    private double PanelScale => PocketPlugin.Current?.MainWindow?.RenderScaling ?? LiveApply.UiScale(this);

    private void UpdatePositionFields()
    {
        var snap = PositionModeCombo.SelectedIndex == 1;
        LeftBox.IsEnabled = TopBox.IsEnabled = !snap;
        SnapOffsetXBox.IsEnabled = SnapTopBox.IsEnabled = snap;
    }

    private void OnWindowBoundsChanged(object? sender, EventArgs e)
    {
        var settings = Settings;
        if (settings is null || _loading)
        {
            return;
        }

        UpdateCurtainTargets(); // 真实窗口被拖动 / 开合收起时幕布实时跟随，别等下次改设置才跳过去

        var scale = PanelScale;
        var focused = FocusManager?.GetFocusedElement();

        _syncingText = true;
        try
        {
            if (!ReferenceEquals(focused, WindowWidthBox))
                WindowWidthBox.Text = Math.Round(settings.Width * scale).ToString("0");
            if (!ReferenceEquals(focused, WindowHeightBox))
                WindowHeightBox.Text = Math.Round(settings.Height * scale).ToString("0");
            if (!ReferenceEquals(focused, CompactWidthBox))
                CompactWidthBox.Text = Math.Round(settings.CompactWidth * scale).ToString("0");
            if (!ReferenceEquals(focused, CompactHeightBox))
                CompactHeightBox.Text = Math.Round(settings.CompactHeight * scale).ToString("0");
            if (!ReferenceEquals(focused, CollapsedSizeBox))
                CollapsedSizeBox.Text = settings.CollapsedSize > 0
                    ? Math.Round(settings.CollapsedSize * scale).ToString("0")
                    : ""; // -1 = 跟随屏幕分辨率自动，留空显示
            if (!ReferenceEquals(focused, SnapTopBox))
                SnapTopBox.Text = settings.SnapTop >= 0 ? settings.SnapTop.ToString() : "";
            if (!ReferenceEquals(focused, LeftBox))
            {
                LeftBox.Text = settings.HasSavedPosition ? settings.Left.ToString() : "";
            }

            if (!ReferenceEquals(focused, TopBox))
            {
                TopBox.Text = settings.HasSavedPosition ? settings.Top.ToString() : "";
            }
        }
        finally
        {
            _syncingText = false;
        }
    }

    #region 载入与应用

    private void LoadValues()
    {
        var settings = Settings;
        if (settings is null)
        {
            return;
        }

        var scale = PanelScale;
        WindowWidthBox.Text = Math.Round(settings.Width * scale).ToString("0");
        WindowHeightBox.Text = Math.Round(settings.Height * scale).ToString("0");
        CompactModeCheck.IsChecked = settings.CompactMode;
        CompactWidthBox.Text = Math.Round(settings.CompactWidth * scale).ToString("0");
        CompactHeightBox.Text = Math.Round(settings.CompactHeight * scale).ToString("0");
        CollapsedSizeBox.Text = settings.CollapsedSize > 0
            ? Math.Round(settings.CollapsedSize * scale).ToString("0")
            : ""; // -1 = 跟随屏幕分辨率自动

        LeftBox.Text = settings.HasSavedPosition ? settings.Left.ToString() : "";
        TopBox.Text = settings.HasSavedPosition ? settings.Top.ToString() : "";
        LayerCombo.SelectedIndex = Math.Clamp(settings.Layer, 0, (int)WindowLayer.FollowHost);
        DisplayModeCombo.SelectedIndex = Math.Clamp(settings.DisplayMode, 0, 2);
        ClassBehaviorCombo.SelectedIndex = Math.Clamp(settings.ClassBehavior, 0, 2);
        PositionModeCombo.SelectedIndex = Math.Clamp(settings.PositionMode, 0, 1);
        SnapOffsetXBox.Text = settings.SnapOffsetX.ToString("0");
        SnapTopBox.Text = settings.SnapTop >= 0 ? settings.SnapTop.ToString("0") : "";
        LockPositionCheck.IsChecked = settings.LockPosition;

        UpdateCompactFieldsEnabled();
        UpdateClassBehaviorEnabled();
        UpdateCurtainTargets();
    }

    /// <summary>「上课时」三选一仅在自定义策略下可用。</summary>
    private void UpdateClassBehaviorEnabled()
        => ClassBehaviorHost.IsEnabled = DisplayModeCombo.SelectedIndex == 2;

    private void DisplayModeCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => UpdateClassBehaviorEnabled();

    private void ApplyLive()
    {
        var plugin = PocketPlugin.Current;
        var settings = plugin?.Settings;
        if (plugin is null || settings is null)
        {
            return;
        }

        var scale = PanelScale;

        var normalWidth = LiveApply.ParseInt(WindowWidthBox.Text, (int)Math.Round(settings.Width * scale));
        var normalHeight = LiveApply.ParseInt(WindowHeightBox.Text, (int)Math.Round(settings.Height * scale));
        var compactWidth = LiveApply.ParseInt(CompactWidthBox.Text, (int)Math.Round(settings.CompactWidth * scale));
        var compactHeight = LiveApply.ParseInt(CompactHeightBox.Text, (int)Math.Round(settings.CompactHeight * scale));
        var collapsedText = CollapsedSizeBox.Text?.Trim();
        var collapsedAuto = string.IsNullOrEmpty(collapsedText); // 留空 = 跟随屏幕分辨率自动
        var collapsed = LiveApply.ParseInt(CollapsedSizeBox.Text, (int)Math.Round(settings.CollapsedSize * scale));

        settings.Width = Math.Clamp(normalWidth / scale, 240, 1200);
        settings.Height = Math.Clamp(normalHeight / scale, 260, 1600);
        settings.CompactMode = CompactModeCheck.IsChecked == true;
        settings.CompactWidth = Math.Clamp(compactWidth / scale, 160, 1200);
        settings.CompactHeight = Math.Clamp(compactHeight / scale, 120, 1600);
        settings.CollapsedSize = collapsedAuto ? -1 : Math.Clamp(collapsed / scale, 36, 160);

        // 0.12.0.8：坐标不再用 -1 当「未保存」哨兵，改由 HasSavedPosition 标记——
        // 负坐标（左 / 上方副屏）是合法值。两框都空 = 清除存档走默认位；只填一个时另一个取窗口当前位置。
        var leftText = LeftBox.Text?.Trim();
        var topText = TopBox.Text?.Trim();
        var hasLeft = !string.IsNullOrEmpty(leftText);
        var hasTop = !string.IsNullOrEmpty(topText);
        if (!hasLeft && !hasTop)
        {
            settings.HasSavedPosition = false;
        }
        else
        {
            var current = plugin.MainWindow?.Position ?? new PixelPoint(settings.Left, settings.Top);
            settings.Left = hasLeft && int.TryParse(leftText, out var left) ? left : current.X;
            settings.Top = hasTop && int.TryParse(topText, out var top) ? top : current.Y;
            settings.HasSavedPosition = true;
        }

        settings.Layer = Math.Clamp(LayerCombo.SelectedIndex < 0 ? (int)WindowLayer.FollowHost : LayerCombo.SelectedIndex, 0, (int)WindowLayer.FollowHost);
        settings.IsTopmost = settings.Layer == (int)WindowLayer.Topmost;
        settings.DisplayMode = Math.Clamp(DisplayModeCombo.SelectedIndex < 0 ? 1 : DisplayModeCombo.SelectedIndex, 0, 2);
        settings.ClassBehavior = Math.Clamp(ClassBehaviorCombo.SelectedIndex < 0 ? 1 : ClassBehaviorCombo.SelectedIndex, 0, 2);
        settings.LockPosition = LockPositionCheck.IsChecked == true;

        settings.PositionMode = Math.Clamp(PositionModeCombo.SelectedIndex < 0 ? 0 : PositionModeCombo.SelectedIndex, 0, 1);
        settings.SnapOffsetX = Math.Clamp(LiveApply.ParseInt(SnapOffsetXBox.Text, 0), 0, 400);
        var snapTopText = SnapTopBox.Text?.Trim();
        settings.SnapTop = string.IsNullOrEmpty(snapTopText) || !int.TryParse(snapTopText, out var snapTop)
            ? -1
            : Math.Max(0, snapTop);

        plugin.SaveSettings();
        plugin.NotifyBoundsChanged();
        plugin.ApplyWindowMetrics(true);
        plugin.ApplyWindowLayer();
        plugin.ApplyCollapsedSize();
        if (_positionDirty)
        {
            _positionDirty = false;
            plugin.ApplyWindowPosition();
        }
        else
        {
            plugin.ApplyWindowPositionMode();
        }

        plugin.ApplyDisplayPolicy();
        SaveStatusText.Text = "已自动保存";

        UpdateCurtainTargets();
    }

    private void UpdateCompactFieldsEnabled()
    {
        var on = CompactModeCheck.IsChecked == true;
        CompactWidthBox.IsEnabled = on;
        CompactHeightBox.IsEnabled = on;
    }

    #endregion

    #region 小幕布

    /// <summary>从真实窗口 / 设置值计算幕布目标矩形（像素 → 幕布比例坐标）。</summary>
    private void UpdateCurtainTargets()
    {
        var plugin = PocketPlugin.Current;
        var settings = plugin?.Settings;
        if (plugin is null || settings is null || CurtainCanvas.Bounds.Width <= 0)
        {
            return;
        }

        var win = plugin.MainWindow;
        PixelRect area;
        PixelPoint panelPos;
        double panelW, panelH;
        var collapsed = settings.IsCollapsed;

        if (win is { IsVisible: true })
        {
            var screen = win.Screens.ScreenFromPoint(new PixelPoint(win.Position.X + 10, win.Position.Y + 10))
                         ?? win.Screens.Primary;
            if (screen is null)
            {
                return;
            }

            area = screen.WorkingArea;
            panelPos = win.Position;
            panelW = win.Width * screen.Scaling;
            panelH = win.Height * screen.Scaling;
            _infoIsDip = false;
        }
        else
        {
            // 窗口还没显示：用 1920×1040 兜底画布 + 设置值
            area = new PixelRect(0, 0, 1920, 1040);
            panelPos = settings.HasSavedPosition
                ? new PixelPoint(settings.Left, settings.Top)
                : new PixelPoint(1920 - (int)(settings.Width * 1.25) - 12, (int)((1040 - settings.Height * 1.25) / 2));
            panelW = settings.Width * 1.25;
            panelH = settings.Height * 1.25;
            _infoIsDip = true;
        }

        // 文本显示用真实屏幕坐标与尺寸：幕布坐标含工作区留白，不能直接除缩放反推
        _infoPosition = panelPos;
        _infoWidth = _infoIsDip ? settings.Width : panelW;
        _infoHeight = _infoIsDip ? settings.Height : panelH;

        // 工作区 → 幕布：保持纵横比铺满画布
        var canvasW = CurtainCanvas.Bounds.Width;
        var canvasH = CurtainCanvas.Bounds.Height;
        var fit = Math.Min(canvasW / area.Width, canvasH / area.Height);
        _curtainScale = fit;

        _screenBounds = new Rect(
            (canvasW - area.Width * fit) / 2,
            (canvasH - area.Height * fit) / 2,
            area.Width * fit, area.Height * fit);

        var x = _screenBounds.X + (panelPos.X - area.X) * fit;
        var y = _screenBounds.Y + (panelPos.Y - area.Y) * fit;
        var nextPanel = new Rect(x, y, Math.Max(6, panelW * fit), Math.Max(6, panelH * fit));

        var iconSize = Math.Clamp(settings.CollapsedSize * 1.25, 36, 160) * fit;
        var nextCollapsed = new Rect(x, y, iconSize, iconSize);

        if (!_hasGeometry)
        {
            _panelCurrent = _panelFrom = _panelTarget = nextPanel;
            _collapsedCurrent = _collapsedFrom = _collapsedTarget = nextCollapsed;
            _curtainAnimating = false;
        }
        else if (nextPanel != _panelTarget || nextCollapsed != _collapsedTarget)
        {
            // 与 AIIsland 的重新定位档对齐：167ms + Reposition 曲线；关闭动画时直接到位。
            _panelFrom = _panelCurrent;
            _collapsedFrom = _collapsedCurrent;
            _panelTarget = nextPanel;
            _collapsedTarget = nextCollapsed;
            _curtainStart = System.Diagnostics.Stopwatch.GetTimestamp();
            _curtainAnimating = PocketMotion.Enabled;
            if (!_curtainAnimating)
            {
                _panelCurrent = _panelTarget;
                _collapsedCurrent = _collapsedTarget;
            }
        }

        _hasGeometry = true;
        EnsureCurtainShapes();
    }

    /// <summary>每 16ms 按 AIIsland 的 167ms Reposition 曲线把当前矩形过渡到目标。</summary>
    private void UpdateCurtain()
    {
        if (!_hasGeometry)
        {
            UpdateCurtainTargets();
            if (!_hasGeometry)
            {
                return;
            }
        }

        if (_curtainAnimating)
        {
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(_curtainStart).TotalMilliseconds;
            var t = PocketMotion.Progress(elapsed, PocketMotion.FastMs);
            var eased = PocketMotion.Reposition.Ease(t);
            _panelCurrent = LerpRect(_panelFrom, _panelTarget, eased);
            _collapsedCurrent = LerpRect(_collapsedFrom, _collapsedTarget, eased);
            if (t >= 1)
            {
                _panelCurrent = _panelTarget;
                _collapsedCurrent = _collapsedTarget;
                _curtainAnimating = false;
            }
        }
        else
        {
            _panelCurrent = _panelTarget;
            _collapsedCurrent = _collapsedTarget;
        }

        Canvas.SetLeft(_screenRect, _screenBounds.X);
        Canvas.SetTop(_screenRect, _screenBounds.Y);
        _screenRect.Width = _screenBounds.Width;
        _screenRect.Height = _screenBounds.Height;
        LayoutDesktopProps(); // 任务栏 / 桌面图标跟随屏幕矩形重排

        var collapsed = Settings?.IsCollapsed == true;
        _panelRect.IsVisible = !collapsed;
        _collapsedRect.IsVisible = collapsed;

        Canvas.SetLeft(_panelRect, _panelCurrent.X);
        Canvas.SetTop(_panelRect, _panelCurrent.Y);
        _panelRect.Width = _panelCurrent.Width;
        _panelRect.Height = _panelCurrent.Height;

        Canvas.SetLeft(_collapsedRect, _collapsedCurrent.X);
        Canvas.SetTop(_collapsedRect, _collapsedCurrent.Y);
        _collapsedRect.Width = _collapsedCurrent.Width;
        _collapsedRect.Height = _collapsedCurrent.Height;

        if (Settings is { } s)
        {
            CurtainInfoText.Text = collapsed
                ? $"收起中 · 图标 {Math.Round(s.CollapsedSize):0}px"
                : $"{Math.Round(_infoWidth):0} × {Math.Round(_infoHeight):0}{(_infoIsDip ? " DIP" : "px")} @ {_infoPosition.X},{_infoPosition.Y}";
        }
    }

    private static Rect LerpRect(Rect a, Rect b, double t)
        => new(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Width + (b.Width - a.Width) * t,
            a.Height + (b.Height - a.Height) * t);

    private void EnsureCurtainShapes()
    {
        if (_screenRect.Parent is not null)
        {
            return;
        }

        // 0.10.4-dev：幕布配色按明暗主题分支（与设置页动画幕布共用 CurtainPalette）
        var palette = CurtainPalette.Resolve(ActualThemeVariant);
        _screenRect.Fill = new SolidColorBrush(palette.ScreenFill);
        _screenRect.Stroke = new SolidColorBrush(palette.ScreenStroke);
        _screenRect.RadiusX = _screenRect.RadiusY = 4;

        _panelRect.Fill = new SolidColorBrush(palette.PanelBase, 0.55);
        _panelRect.Stroke = new SolidColorBrush(palette.PanelBase);
        _panelRect.RadiusX = _panelRect.RadiusY = 3;

        _collapsedRect.Fill = new SolidColorBrush(palette.CollapsedFill);
        _collapsedRect.Stroke = new SolidColorBrush(palette.CollapsedStroke);
        _collapsedRect.RadiusX = _collapsedRect.RadiusY = 3;

        // z-order：屏幕底 → 任务栏/桌面图标 → 面板 → 收起图标（后加的在上层）
        CurtainCanvas.Children.Add(_screenRect);

        _taskbarRect.Fill = new SolidColorBrush(palette.TaskbarFill);
        _taskbarRect.RadiusX = _taskbarRect.RadiusY = 2;
        CurtainCanvas.Children.Add(_taskbarRect);

        for (var i = 0; i < 4; i++)
        {
            var icon = new Rectangle
            {
                Fill = new SolidColorBrush(palette.DesktopIconFill),
                RadiusX = 3,
                RadiusY = 3
            };
            _desktopIcons.Add(icon);
            CurtainCanvas.Children.Add(icon);
        }

        CurtainCanvas.Children.Add(_panelRect);
        CurtainCanvas.Children.Add(_collapsedRect);
    }

    /// <summary>
    /// 桌面装饰摆位：任务栏贴屏幕矩形底边（约 4.5% 高，对齐 Win11 默认 48px/1080p），
    /// 左侧一列 4 个圆角方框代表桌面图标（约 4.6% 见方，48px/1080p 比例）。
    /// 屏幕矩形每帧都可能变（窗口尺寸改动），所以跟着每帧重排。
    /// </summary>
    private void LayoutDesktopProps()
    {
        var s = _screenBounds;

        var taskH = Math.Max(4, s.Height * 0.045);
        Canvas.SetLeft(_taskbarRect, s.X);
        Canvas.SetTop(_taskbarRect, s.Y + s.Height - taskH);
        _taskbarRect.Width = s.Width;
        _taskbarRect.Height = taskH;

        var icon = Math.Max(6, s.Height * 0.046);
        var gap = icon * 0.3;
        var left = s.X + gap;
        var top = s.Y + gap;
        for (var i = 0; i < _desktopIcons.Count; i++)
        {
            var r = _desktopIcons[i];
            Canvas.SetLeft(r, left);
            Canvas.SetTop(r, top + i * (icon + gap));
            r.Width = icon;
            r.Height = icon;
        }
    }

    #endregion

    #region 交互

    private void ApplyBounds_OnClick(object? sender, RoutedEventArgs e)
    {
        _positionDirty = true;
        ApplyLive();
        SaveStatusText.Text = "已应用";
    }

    private void CompactMode_OnClick(object? sender, RoutedEventArgs e)
        => UpdateCompactFieldsEnabled();

    #endregion
}
