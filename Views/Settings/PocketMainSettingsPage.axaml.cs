using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Controls.Shapes;
using Avalonia.Threading;
using Path = System.IO.Path; // Avalonia.Controls.Shapes.Path 会抢走 System.IO.Path（背景图选择用到）
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassSidePocket.Models;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Services.Settings;

namespace ClassSidePocket.Views.Settings;

/// <summary>
/// ClassSidePocket 的「主界面」设置页：呈现模式、外观、窗口大小 / 位置 / 层级、字体、卡片开关。
/// 除 AI 问答之外，所有改动都是即时生效并自动保存的，不需要点保存按钮。
/// </summary>
[SettingsPageInfo(PocketPlugin.SettingsPageId, "ClassSidePocket", SettingsPageCategory.External)]
[Group(SettingsGroup.Id)]
public partial class PocketMainSettingsPage : SettingsPageBase
{
    private const string FollowHostFont = "跟随 ClassIsland";

    private bool _loading;
    // 呈现模式下拉的显示与设置互相同步时挡掉事件
    private bool _syncingMode;

    public PocketMainSettingsPage()
    {
        InitializeComponent();
        SettingsLayout.Connect(this, LayoutToggle, FeatureTimetableCheck);
        void RefreshSummary(object? sender, EventArgs e)
        {
            if (Settings is { } settings) UpdateSummaries(settings);
        }
        AttachedToVisualTree += (_, _) =>
        {
            if (PocketPlugin.Current is { } plugin) plugin.WindowBoundsChanged += RefreshSummary;
            RefreshSummary(null, EventArgs.Empty);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (PocketPlugin.Current is { } plugin) plugin.WindowBoundsChanged -= RefreshSummary;
        };
        FeatureTimetableCheck.IsCheckedChanged += (_, _) => RefreshSummary(null, EventArgs.Empty);
        ModeChoices.SizeChanged += (_, e) => ModeChoices.Columns = e.NewSize.Width switch
        {
            < 250 => 1, < 535 => 2, _ => 4
        };
        // ClassIsland 已加载原生取色器主题。普通 Avalonia 需要在首次测量之前补齐独立的取色器资源。
        if (Application.Current?.TryGetResource(typeof(ColorPicker), ActualThemeVariant, out _) != true)
        {
            Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://ClassSidePocket/"))
            {
                Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml")
            });
            if (this.TryFindResource(typeof(ColorPicker), ActualThemeVariant, out var theme)
                && theme is Avalonia.Styling.ControlTheme pickerTheme)
                InkPicker.Theme = pickerTheme;
        }
        InkPicker.ColorChanged += (_, e) =>
        {
            if (_loading || _syncingInk || PocketPlugin.Current is not { } plugin) return;
            var hex = TypographySettings.FormatFontColor(e.NewColor);
            plugin.Settings.Typography.FontColor = hex;
            InkHint.Text = hex;
            ResetInkButton.IsEnabled = true;
            plugin.MainWindow?.PreviewCardInk();
            _inkSave.Stop();
            _inkSave.Start();
        };
        _inkSave.Tick += (_, _) => FlushInk();
        DetachedFromVisualTree += (_, _) => FlushInk();
        ActualThemeVariantChanged += (_, _) =>
        {
            if (Settings is { Typography.FontColor: "" } settings) ShowInk(settings.Typography);
        };
        BuildFontList();
        WireSliders();
        InitModePreview();

        _loading = true;
        LoadValues();
        _loading = false;

        LiveApply.Hook(this, () => _loading, ApplyLive);
    }

    private static PocketSettings? Settings => PocketPlugin.Current?.Settings;

    #region 载入

    private void BuildFontList()
    {
        FontFamilyCombo.Items.Clear();
        FontFamilyCombo.Items.Add(FollowHostFont);

        try
        {
            var families = FontManager.Current.SystemFonts
                .Select(x => x.Name)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(x => x, StringComparer.CurrentCulture);

            foreach (var family in families)
            {
                FontFamilyCombo.Items.Add(family);
            }
        }
        catch
        {
            // 某些平台取不到系统字体列表，保留「跟随 ClassIsland」即可
        }
    }

    private void WireSliders()
    {
        BlurSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                BlurValueText.Text = $"{BlurSlider.Value:0}%";
            }
        };
        OpacitySlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                OpacityValueText.Text = $"{OpacitySlider.Value:0}%";
            }
        };
        FontSizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                FontSizeValueText.Text = $"{FontSizeSlider.Value:0}";
            }
        };
    }

    private void LoadValues()
    {
        var settings = Settings;
        if (settings is null)
        {
            return;
        }

        var appearance = settings.Appearance;
        var typography = settings.Typography;

        _syncingMode = true;
        try
        {
            SelectModeRadio(settings.PresentationModeKey);
        }
        finally
        {
            _syncingMode = false;
        }

        _shownMode = ModeLayouts.ContainsKey(settings.PresentationModeKey)
            ? settings.PresentationModeKey
            : "normal";
        _slotCurrent = (Rect[])ModeLayouts[_shownMode].Clone();

        SidebarToggle.IsChecked = settings.Sidebar.Enabled;
        UpdateModeFields(settings.PresentationModeKey);
        ThemeCombo.SelectedIndex = (int)appearance.Theme;
        AcrylicCheck.IsChecked = appearance.UseAcrylic;
        BlurSlider.Value = appearance.BlurAmount;
        OpacitySlider.Value = appearance.Opacity;
        BackgroundPathBox.Text = appearance.BackgroundImagePath;
        HighDpiCheck.IsChecked = appearance.HighDpiProfile;
        SwipeLayeredGradientCheck.IsChecked = settings.SwipeLayeredGradient;
        TrayIconEnabledCheck.IsChecked = settings.TrayIconEnabled;

        var features = settings.Features;
        FeatureClockCheck.IsChecked = features.Clock;
        FeatureShortcutsCheck.IsChecked = features.Shortcuts;
        FeaturePanelCheck.IsChecked = features.Panel;
        FeatureAiCheck.IsChecked = features.Ai;
        FeatureNoticesCheck.IsChecked = features.Notices;
        FeatureTimetableCheck.IsChecked = features.Timetable;

        var fontName = string.IsNullOrWhiteSpace(typography.FontFamily)
            ? FollowHostFont
            : FontFamilyCombo.Items.OfType<string>().FirstOrDefault(
                x => string.Equals(x, typography.FontFamily, StringComparison.CurrentCultureIgnoreCase));

        if (fontName is null)
        {
            // 缺少原字体时保留配置，避免改动其它选项时重置字体。
            fontName = typography.FontFamily;
            FontFamilyCombo.Items.Add(fontName);
        }
        ShowInk(typography);
        FontFamilyCombo.SelectedItem = fontName;
        FontSizeSlider.Value = typography.FontSize;

        BlurValueText.Text = $"{BlurSlider.Value:0}%";
        OpacityValueText.Text = $"{OpacitySlider.Value:0}%";
        FontSizeValueText.Text = $"{FontSizeSlider.Value:0}";
        UpdateSummaries(settings);
    }

    private void UpdateSummaries(PocketSettings settings)
    {
        var enabled = new[] { FeatureClockCheck, FeatureShortcutsCheck, FeaturePanelCheck,
            FeatureAiCheck, FeatureNoticesCheck, FeatureTimetableCheck }.Count(c => c.IsChecked == true);
        FeaturesSection.Summary = $"已开启 {enabled} / 6";
        var family = string.IsNullOrWhiteSpace(settings.Typography.FontFamily) ? FollowHostFont : settings.Typography.FontFamily;
        TypographySection.Summary = $"{family} · {settings.Typography.FontSize:0}";
        AppearanceSection.Summary = (ThemeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString()?.Split('（')[0] ?? "";
        WindowSection.Summary = $"{settings.Width:0} × {settings.Height:0}";
        ExperimentalSection.Summary = "开发中";
    }

    #endregion

    #region 即时应用

    private bool _syncingInk;
    private readonly DispatcherTimer _inkSave = new() { Interval = TimeSpan.FromMilliseconds(250) };

    private void FlushInk()
    {
        if (!_inkSave.IsEnabled) return;
        _inkSave.Stop();
        PocketPlugin.Current?.SaveSettings();
        SaveStatusText.Text = "已自动保存";
    }

    private void ResetInk(object? sender, RoutedEventArgs e)
    {
        if (PocketPlugin.Current is not { } plugin) return;
        _inkSave.Stop();
        plugin.Settings.Typography.FontColor = "";
        plugin.MainWindow?.PreviewCardInk();
        ShowInk(plugin.Settings.Typography);
        plugin.SaveSettings();
        SaveStatusText.Text = "已恢复主题配色";
    }

    private void RefreshThemeInk()
    {
        // 窗口的 ApplyAppearance 在 UI 队列中执行，等它切换完画刷后再同步色块。
        Dispatcher.UIThread.Post(() =>
        {
            if (Settings is { Typography.FontColor: "" } settings) ShowInk(settings.Typography);
        });
    }

    private void ShowInk(TypographySettings typography)
    {
        var custom = TypographySettings.TryFontColor(typography.FontColor, out var color);
        if (!custom)
        {
            var brush = PocketPlugin.Current?.MainWindow?.GetBrush("SidebarForegroundBrush") as ISolidColorBrush;
            color = brush?.Color ?? (ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark ? Colors.White : Colors.Black);
        }
        _syncingInk = true;
        try { InkPicker.Color = color; }
        finally { _syncingInk = false; }
        InkHint.Text = custom ? TypographySettings.FormatFontColor(color) : "自动配色";
        ResetInkButton.IsEnabled = custom;
    }

    private void ApplyLive()
    {
        var plugin = PocketPlugin.Current;
        var settings = plugin?.Settings;
        if (plugin is null || settings is null)
        {
            return;
        }

        var appearance = settings.Appearance;
        var typography = settings.Typography;

        appearance.Theme = (SidebarTheme)Math.Clamp(ThemeCombo.SelectedIndex < 0 ? 3 : ThemeCombo.SelectedIndex, 0, 5);
        appearance.UseAcrylic = AcrylicCheck.IsChecked == true;
        appearance.BlurAmount = BlurSlider.Value;
        appearance.Opacity = OpacitySlider.Value;
        appearance.BackgroundImagePath = BackgroundPathBox.Text?.Trim() ?? "";
        appearance.HighDpiProfile = HighDpiCheck.IsChecked == true;
        settings.SwipeLayeredGradient = SwipeLayeredGradientCheck.IsChecked == true;
        if (settings.TrayIconEnabled != (TrayIconEnabledCheck.IsChecked == true))
        {
            settings.TrayIconEnabled = TrayIconEnabledCheck.IsChecked == true;
            plugin.ApplyTraySettings();
        }

        settings.Features.Clock = FeatureClockCheck.IsChecked == true;
        settings.Features.Shortcuts = FeatureShortcutsCheck.IsChecked == true;
        settings.Features.Panel = FeaturePanelCheck.IsChecked == true;
        settings.Features.Ai = FeatureAiCheck.IsChecked == true;
        settings.Features.Notices = FeatureNoticesCheck.IsChecked == true;

        var selectedFont = FontFamilyCombo.SelectedItem as string;
        typography.FontFamily = string.IsNullOrWhiteSpace(selectedFont) || selectedFont == FollowHostFont
            ? ""
            : selectedFont;
        typography.FontSize = FontSizeSlider.Value;
        // 侧边栏的细节设置在「侧边栏设置」页里（总开关在模式卡片上）
        UpdateModeFields(settings.PresentationModeKey);
        _inkSave.Stop();
        UpdateSummaries(settings);

        plugin.SaveSettings();
        plugin.ApplyAppearance();
        RefreshThemeInk();

        SaveStatusText.Text = "已自动保存";
    }

    #endregion

    /// <summary>
    /// 「打开窗口设置…」按钮：唤起独立的窗口设置弹窗（单例）。
    /// </summary>
    private void OpenWindowSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        var popup = WindowSettingsWindow.Instance;
        if (popup is null)
        {
            popup = new WindowSettingsWindow();
            popup.Show();
        }
        else
        {
            popup.Activate();
        }
    }

    /// <summary>重走 OOBE（0.10.5-dev）：重新播欢迎动画、重选档位；完成/退出都会回到主窗。</summary>
    private void RerunOobe_OnClick(object? sender, RoutedEventArgs e)
    {
        PocketPlugin.Current?.ShowOobe();
    }

    #region 呈现模式与动画预览

    // ---- 形态定义：每种模式在屏幕矩形上的槽位矩形（比例坐标 X/Y/宽/高，右侧区域） ----
    // 槽位法：normal 一个面板；swipe 主卡 + 右缘露边副卡（示意横滑翻页）；
    // multi 三张独立小窗（错落）；sidebar 贴右缘全高细长条（Windows 10 从右侧划出的样子）。
    // 宽高为 0 的槽位表示隐藏——普通模式切过去时，副槽从 0「原地长出」，天然形成分裂/展开动画。
    private static readonly Rect EmptySlot = new(0, 0, 0, 0);

    private static readonly Dictionary<string, Rect[]> ModeLayouts = new()
    {
        ["normal"] = new[] { new Rect(0.585, 0.10, 0.37, 0.80), EmptySlot, EmptySlot },
        ["swipe"] = new[] { new Rect(0.545, 0.10, 0.34, 0.80), new Rect(0.905, 0.16, 0.055, 0.68), EmptySlot },
        ["multi"] = new[]
        {
            new Rect(0.690, 0.08, 0.26, 0.76),
            new Rect(0.390, 0.25, 0.26, 0.60),
            new Rect(0.090, 0.12, 0.26, 0.49)
        },
        ["sidebar"] = new[] { new Rect(0.775, 0.02, 0.22, 0.90), EmptySlot, EmptySlot }
    };

    // ---- 动画幕布状态（与 AIIsland 页面进入一致：250ms、Entrance 曲线） ----
    private readonly Rectangle _previewScreen = new();
    private readonly Rectangle _previewTaskbar = new();
    private readonly List<Rectangle> _previewSlots = new();
    private Rect[] _slotCurrent = { EmptySlot, EmptySlot, EmptySlot };
    private Rect[] _slotFrom = { EmptySlot, EmptySlot, EmptySlot };
    private Rect[] _slotTo = { EmptySlot, EmptySlot, EmptySlot };
    private string _shownMode = "normal";
    private double _animT = 1;
    private DateTime _animStart;
    private readonly DispatcherTimer _animTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };

    private void InitModePreview()
    {
        // 0.10.4-dev：幕布配色按明暗主题分支（之前深色系硬编码，浅色主题下发怪）
        var palette = CurtainPalette.Resolve(ActualThemeVariant);
        _previewScreen.Fill = new SolidColorBrush(palette.ScreenFill);
        _previewScreen.Stroke = new SolidColorBrush(palette.ScreenStroke);
        _previewScreen.RadiusX = _previewScreen.RadiusY = 4;
        _previewTaskbar.Fill = new SolidColorBrush(palette.TaskbarFill);
        _previewTaskbar.RadiusX = _previewTaskbar.RadiusY = 2;

        // z-order：屏幕底 → 任务栏 → 面板槽位（后加在上层）
        ModePreviewCanvas.Children.Add(_previewScreen);
        ModePreviewCanvas.Children.Add(_previewTaskbar);
        for (var i = 0; i < 3; i++)
        {
            var rect = new Rectangle
            {
                Fill = new SolidColorBrush(palette.PanelBase, 0.55 - i * 0.18),
                Stroke = new SolidColorBrush(palette.PanelBase),
                RadiusX = 3,
                RadiusY = 3,
                IsVisible = false
            };
            _previewSlots.Add(rect);
            ModePreviewCanvas.Children.Add(rect);
        }

        ModePreviewCanvas.SizeChanged += (_, _) =>
        {
            LayoutModePreview();
            DrawModeThumbs();
        };
        foreach (var thumb in new[] { ThumbNormalCanvas, ThumbSwipeCanvas, ThumbMultiCanvas, ThumbSidebarCanvas })
        {
            thumb.SizeChanged += (_, _) => DrawModeThumbs();
        }

        _animTimer.Tick += (_, _) => ModeAnimTick();
    }

    /// <summary>按当前插值槽位重排动画幕布（屏幕矩形 / 任务栏 / 三个面板槽位）。</summary>
    private void LayoutModePreview()
    {
        var w = ModePreviewCanvas.Bounds.Width;
        var h = ModePreviewCanvas.Bounds.Height;
        if (w < 40 || h < 40)
        {
            return;
        }

        var width = Math.Min(w - 12, (h - 12) * 16 / 9);
        var height = width * 9 / 16;
        var screen = new Rect((w - width) / 2, (h - height) / 2, width, height);
        Canvas.SetLeft(_previewScreen, screen.X);
        Canvas.SetTop(_previewScreen, screen.Y);
        _previewScreen.Width = screen.Width;
        _previewScreen.Height = screen.Height;

        var taskH = screen.Height * 0.06;
        Canvas.SetLeft(_previewTaskbar, screen.X);
        Canvas.SetTop(_previewTaskbar, screen.Y + screen.Height - taskH);
        _previewTaskbar.Width = screen.Width;
        _previewTaskbar.Height = taskH;

        for (var i = 0; i < _previewSlots.Count && i < _slotCurrent.Length; i++)
        {
            var r = _slotCurrent[i];
            var shape = _previewSlots[i];
            if (r.Width <= 0.004 || r.Height <= 0.004)
            {
                shape.IsVisible = false;
                continue;
            }

            shape.IsVisible = true;
            Canvas.SetLeft(shape, screen.X + r.X * screen.Width);
            Canvas.SetTop(shape, screen.Y + r.Y * screen.Height);
            shape.Width = Math.Max(3, r.Width * screen.Width);
            shape.Height = Math.Max(3, r.Height * screen.Height);
        }
    }

    private void ModeAnimTick()
    {
        _animT = PocketMotion.Progress(
            (DateTime.Now - _animStart).TotalMilliseconds, PocketMotion.NormalMs);
        var ease = PocketMotion.Entrance.Ease(_animT);
        for (var i = 0; i < _slotCurrent.Length; i++)
        {
            _slotCurrent[i] = LerpSlot(_slotFrom[i], _slotTo[i], ease);
        }

        LayoutModePreview();
        if (_animT >= 1)
        {
            _animTimer.Stop();
        }
    }

    /// <summary>播放一次「从当前形态变换到目标模式」的过渡动画（250ms Entrance）。</summary>
    private void PlayModeAnimation(string key)
    {
        if (!ModeLayouts.TryGetValue(key, out var target))
        {
            return;
        }

        _slotFrom = (Rect[])_slotCurrent.Clone();
        _slotTo = (Rect[])target.Clone();
        _shownMode = key;
        _animTimer.Stop();
        if (!PocketMotion.Enabled)
        {
            _animT = 1;
            _slotCurrent = (Rect[])target.Clone();
            LayoutModePreview();
            return;
        }

        _animT = 0;
        _animStart = DateTime.Now;
        _animTimer.Start();
    }

    /// <summary>
    /// 槽位插值。长出 / 消失的槽位 XY 锚定在另一端原地伸缩，
    /// 避免空槽从屏幕左上角「飞过来」（和窗口设置幕布修过的 Bounds 基准问题同类）。
    /// </summary>
    private static Rect LerpSlot(Rect a, Rect b, double t)
    {
        var x = a.Width <= 0 && b.Width > 0 ? b.X
            : b.Width <= 0 && a.Width > 0 ? a.X
            : a.X + (b.X - a.X) * t;
        var y = a.Height <= 0 && b.Height > 0 ? b.Y
            : b.Height <= 0 && a.Height > 0 ? a.Y
            : a.Y + (b.Y - a.Y) * t;
        return new Rect(x, y, a.Width + (b.Width - a.Width) * t, a.Height + (b.Height - a.Height) * t);
    }

    /// <summary>四个选项卡里的静态缩略图：小屏幕 + 该模式的形态矩形。</summary>
    private void DrawModeThumbs()
    {
        DrawModeThumb(ThumbNormalCanvas, "normal");
        DrawModeThumb(ThumbSwipeCanvas, "swipe");
        DrawModeThumb(ThumbMultiCanvas, "multi");
        DrawModeThumb(ThumbSidebarCanvas, "sidebar");
    }

    private void DrawModeThumb(Canvas canvas, string key)
    {
        if (canvas.Bounds.Width <= 0)
        {
            return;
        }

        canvas.Children.Clear();
        var w = canvas.Bounds.Width;
        var h = canvas.Bounds.Height;
        var palette = CurtainPalette.Resolve(ActualThemeVariant);

        var border = new Rectangle
        {
            Width = w - 1,
            Height = h - 1,
            Fill = new SolidColorBrush(palette.ScreenFill, 0.55),
            Stroke = new SolidColorBrush(palette.ScreenStroke),
            RadiusX = 4,
            RadiusY = 4
        };
        Canvas.SetLeft(border, 0.5);
        Canvas.SetTop(border, 0.5);
        canvas.Children.Add(border);

        if (!ModeLayouts.TryGetValue(key, out var slots))
        {
            return;
        }

        for (var i = 0; i < slots.Length; i++)
        {
            var r = slots[i];
            if (r.Width <= 0 || r.Height <= 0)
            {
                continue;
            }

            var rect = new Rectangle
            {
                Width = Math.Max(2, r.Width * (w - 2)),
                Height = Math.Max(2, r.Height * (h - 2)),
                Fill = new SolidColorBrush(palette.PanelBase, 0.55 - i * 0.18),
                RadiusX = 2,
                RadiusY = 2
            };
            Canvas.SetLeft(rect, 1 + r.X * (w - 2));
            Canvas.SetTop(rect, 1 + r.Y * (h - 2));
            canvas.Children.Add(rect);
        }
    }

    private void UpdateModeFields(string key)
    {
        ModeSection.Summary = key switch
        {
            "multi" => "窗口模式", "swipe" => "卡包模式", _ => "普通模式"
        };
        SwipeOptions.IsVisible = key == "swipe";
        // 窗口模式独占：选它时侧边栏开关置灰并自动关掉
        SidebarToggle.IsEnabled = key != "multi";
    }

    private void SelectModeRadio(string key)
    {
        var radio = key switch
        {
            "swipe" => ModeSwipeRadio,
            "multi" => ModeMultiRadio,
            _ => ModeNormalRadio
        };
        radio.IsChecked = true;
    }

    /// <summary>
    /// 侧边栏总开关：可与普通 / 卡包模式同时开着；窗口模式独占（此时开关置灰）。
    /// </summary>
    private void SidebarToggle_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading || _syncingMode)
        {
            return;
        }

        var plugin = PocketPlugin.Current;
        var settings = Settings;
        if (plugin is null || settings is null)
        {
            return;
        }

        var want = SidebarToggle.IsChecked == true;
        if (want == settings.Sidebar.Enabled)
        {
            return; // 模式切换时连带改了开关，不要重复保存
        }

        if (want && settings.PresentationModeKey == "multi")
        {
            SidebarToggle.IsChecked = false;
            SaveStatusText.Text = "窗口模式独占侧边栏：请先切到普通或卡包模式";
            return;
        }

        settings.Sidebar.Enabled = want;
        plugin.SaveSettings();
        plugin.ApplyPresentationMode();
        SaveStatusText.Text = want ? "侧边栏已开启（细节在「侧边栏设置」页）" : "侧边栏已关闭";
    }

    /// <summary>
    /// 选择模式后保存并更新已打开的窗口。
    /// </summary>
    private void ModeRadio_OnChecked(object? sender, RoutedEventArgs e)
    {
        if (_loading || _syncingMode)
        {
            return;
        }

        if (sender is not RadioButton { IsChecked: true, Tag: string key })
        {
            return;
        }

        var plugin = PocketPlugin.Current;
        var settings = Settings;
        if (plugin is null || settings is null)
        {
            return;
        }

        if (!ModeLayouts.ContainsKey(key)) return;
        settings.PresentationModeKey = key;
        if (key == "multi" && settings.Sidebar.Enabled)
        {
            // 窗口模式独占：自动关掉侧边栏
            settings.Sidebar.Enabled = false;
            SidebarToggle.IsChecked = false;
        }

        UpdateModeFields(key);
        plugin.SaveSettings();
        plugin.ApplyPresentationMode();
        SaveStatusText.Text = key switch
        {
            "swipe" => "已切换到卡包模式",
            "multi" => "已切换到窗口模式（侧边栏已自动关闭）",
            _ => "已切换到普通模式"
        };
        PlayModeAnimation(key);
    }

    #endregion

    #region 背景图

    private async void PickBackground_OnClick(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null)
        {
            SaveStatusText.Text = "当前环境不支持选择文件";
            return;
        }

        if (!PickBackgroundButton.IsEnabled) return;
        var label = PickBackgroundButton.Content;
        var minimum = PickBackgroundButton.MinWidth;
        try
        {
            PickBackgroundButton.MinWidth = Math.Max(minimum, PickBackgroundButton.Bounds.Width);
            PickBackgroundButton.Content = new FluentAvalonia.UI.Controls.ProgressRing
                { Width = 16, Height = 16, IsActive = true };
            PickBackgroundButton.IsEnabled = false;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择背景图片",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("图片")
                    {
                        Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp" }
                    }
                }
            });

            if (files.Count == 0)
            {
                return;
            }

            var path = files[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                SaveStatusText.Text = "只支持本地图片文件";
                return;
            }

            BackgroundPathBox.Text = path;
            ApplyLive();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SaveStatusText.Text = $"选择图片失败：{ex.Message}";
        }
        finally
        {
            PickBackgroundButton.Content = label;
            PickBackgroundButton.MinWidth = minimum;
            PickBackgroundButton.IsEnabled = true;
        }
    }

    private void DemoBackground_OnClick(object? sender, RoutedEventArgs e)
    {
        var plugin = PocketPlugin.Current;
        if (plugin is null)
        {
            return;
        }

        try
        {
            var path = Services.Appearance.DemoBackground.Create(
                Path.Combine(plugin.PluginConfigFolder, "Backgrounds"));
            BackgroundPathBox.Text = path;
            ApplyLive();
        }
        catch (Exception ex)
        {
            SaveStatusText.Text = $"生成示例失败：{ex.Message}";
        }
    }

    private void ClearBackground_OnClick(object? sender, RoutedEventArgs e)
    {
        BackgroundPathBox.Text = "";
        ApplyLive();
    }

    #endregion

    #region 其它交互

    private void ResetAppearance_OnClick(object? sender, RoutedEventArgs e)
    {
        var plugin = PocketPlugin.Current;
        if (plugin is null)
        {
            return;
        }

        _inkSave.Stop();
        plugin.Settings.Appearance = new AppearanceSettings();
        plugin.Settings.Typography = new TypographySettings();

        _loading = true;
        LoadValues();
        _loading = false;

        plugin.SaveSettings();
        plugin.ApplyAppearance();
        RefreshThemeInk();
        SaveStatusText.Text = "外观已恢复默认";
    }

    #endregion
}
