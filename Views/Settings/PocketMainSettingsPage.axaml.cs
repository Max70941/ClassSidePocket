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

        // 呈现模式（0.10.3-dev）：radio 卡片同步；multi / sidebar 不会出现在持久化 key 里
        // （Migrator 消毒 + UI 上 multi 只演示、sidebar 禁用），见下方「呈现模式」region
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

        FontFamilyCombo.SelectedItem = fontName ?? FollowHostFont;
        FontSizeSlider.Value = typography.FontSize;

        BlurValueText.Text = $"{BlurSlider.Value:0}%";
        OpacityValueText.Text = $"{OpacitySlider.Value:0}%";
        FontSizeValueText.Text = $"{FontSizeSlider.Value:0}";
    }

    #endregion

    #region 即时应用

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
        settings.TrayIconEnabled = TrayIconEnabledCheck.IsChecked == true;
        plugin.ApplyTraySettings();

        settings.Features.Clock = FeatureClockCheck.IsChecked == true;
        settings.Features.Shortcuts = FeatureShortcutsCheck.IsChecked == true;
        settings.Features.Panel = FeaturePanelCheck.IsChecked == true;
        settings.Features.Ai = FeatureAiCheck.IsChecked == true;
        settings.Features.Notices = FeatureNoticesCheck.IsChecked == true;
        settings.Features.Timetable = FeatureTimetableCheck.IsChecked == true;

        var selectedFont = FontFamilyCombo.SelectedItem as string;
        typography.FontFamily = string.IsNullOrWhiteSpace(selectedFont) || selectedFont == FollowHostFont
            ? ""
            : selectedFont;
        typography.FontSize = FontSizeSlider.Value;

        plugin.SaveSettings();
        plugin.ApplyAppearance();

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

    #region 呈现模式（0.10.3-dev：动画幕布 + 三选一 + 侧边栏占位）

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
            new Rect(0.585, 0.05, 0.37, 0.42),
            new Rect(0.560, 0.51, 0.35, 0.28),
            new Rect(0.620, 0.81, 0.29, 0.13)
        },
        ["sidebar"] = new[] { new Rect(0.885, 0.02, 0.10, 0.96), EmptySlot, EmptySlot }
    };

    private const double ModeAnimSeconds = 0.55;

    // ---- 动画幕布状态 ----
    private readonly Rectangle _previewScreen = new();
    private readonly Rectangle _previewTaskbar = new();
    private readonly List<Rectangle> _previewSlots = new();
    private Rect[] _slotCurrent = { EmptySlot, EmptySlot, EmptySlot };
    private Rect[] _slotFrom = { EmptySlot, EmptySlot, EmptySlot };
    private Rect[] _slotTo = { EmptySlot, EmptySlot, EmptySlot };
    private string _shownMode = "normal";
    private double _animT = 1;
    private readonly DispatcherTimer _animTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };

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

        var screen = new Rect(10, 6, w - 20, h - 12);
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
        _animT = Math.Min(1, _animT + _animTimer.Interval.TotalMilliseconds / (ModeAnimSeconds * 1000));
        var ease = EaseOutCubic(_animT);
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

    /// <summary>播放一次「从当前形态变换到目标模式」的过渡动画。</summary>
    private void PlayModeAnimation(string key)
    {
        if (!ModeLayouts.TryGetValue(key, out var target))
        {
            return;
        }

        _slotFrom = (Rect[])_slotCurrent.Clone();
        _slotTo = (Rect[])target.Clone();
        _shownMode = key;
        _animT = 0;
        _animTimer.Stop();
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

    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);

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
    /// 模式卡片选中：normal / swipe 写入配置并即时切换主窗呈现模式；
    /// multi 尚未实装——只播放形态演示动画、不写配置，选择弹回当前实际模式；
    /// sidebar 禁用（只留占位，不大改内核）。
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

        if (key is "normal" or "swipe")
        {
            settings.PresentationModeKey = key;
            plugin.SaveSettings();
            plugin.ApplyPresentationMode(); // 主窗口解除旧模式、挂新模式（内部已 Post 到 UI 线程）
            SaveStatusText.Text = key == "swipe"
                ? "已切换到卡包模式：滚轮 / 触摸横滑翻卡"
                : "已切换到普通模式：右上角下拉框切卡";
        }
        else if (key == "multi")
        {
            // 窗口模式还没实装：弹回当前实际模式，动画只做形态演示
            _syncingMode = true;
            try
            {
                SelectModeRadio(settings.PresentationModeKey);
            }
            finally
            {
                _syncingMode = false;
            }

            SaveStatusText.Text = "窗口模式还在规划中——刚才只是形态演示，当前仍是普通模式";
        }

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

        plugin.Settings.Appearance = new AppearanceSettings();
        plugin.Settings.Typography = new TypographySettings();

        _loading = true;
        LoadValues();
        _loading = false;

        plugin.SaveSettings();
        plugin.ApplyAppearance();
        SaveStatusText.Text = "外观已恢复默认";
    }

    #endregion
}
