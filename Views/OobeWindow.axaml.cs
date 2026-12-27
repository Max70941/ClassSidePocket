using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassSidePocket.Models;
using ClassSidePocket.Oobe;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Shell.Layer;

namespace ClassSidePocket.Views;

/// <summary>
/// 首次启动引导（0.12.0.6 重写，参照 ZongziTEK 黑板贴的初始化向导）：
/// Splash 开场 → 顶部可点击标签条 + 「左大问题 / 右选项卡」两栏式页面
/// → 三档为主、逐项细化（呈现形态 / 卡片 / 外观 / 行为 / AI）→ 完成。
///
/// 与旧版一致：选档与微调都先落在草稿状态，点「完成」才统一写入 <see cref="PocketPlugin.Settings"/>
/// 并 SaveSettings；中途点 ✕ 不应用草稿，窗口关闭仍统一走 <see cref="PocketPlugin.CompleteOobe"/> 开主窗。
/// </summary>
public partial class OobeWindow : Window
{
    private enum Step
    {
        Welcome,
        Profile,
        Presentation,
        Cards,
        Appearance,
        Behavior,
        Ai,
        Finish
    }

    private static readonly string[] TabLabels =
        { "欢迎", "档位", "呈现", "卡片", "外观", "行为", "AI", "完成" };

    private readonly PocketPlugin _plugin;
    private readonly OobeMotion _motion = new();
    private readonly DesktopAcrylic _acrylic = new();
    private readonly List<Button> _tabButtons = new();
    private readonly List<Step> _steps = new();

    // 草稿状态：完成时才提交到 PocketSettings
    private OobeProfile _profile = OobeProfile.Standard;
    private string _presentationKey = "normal";
    private bool _sidebarEnabled;
    private readonly Dictionary<string, bool> _features = new();
    private int _theme = (int)SidebarTheme.FollowClassIsland;
    private bool _useAcrylic = true;
    private string _bgPath = "";
    private int _displayMode = 1;
    private int _layer = 3;
    private bool _compactMode = true;
    private string _aiEndpoint = "";
    private string _aiKey = "";
    private string _aiModel = "";
    private bool _aiConfigured;

    private Step _step = Step.Welcome;
    private bool _splashDone;
    private int _navGeneration;

    // 参照黑板贴的 Cubic EaseOut / EaseIn 手感；时长与基础曲线沿用 CSP 的 PocketMotion
    private static readonly Easing EaseOut = new SplineEasing { X1 = 0.215, Y1 = 0.61, X2 = 0.355, Y2 = 1 };
    private static readonly Easing EaseIn = new SplineEasing { X1 = 0.55, Y1 = 0.055, X2 = 0.675, Y2 = 0.19 };

    public OobeWindow(PocketPlugin plugin)
    {
        _plugin = plugin;
        InitializeComponent();
        ApplyTheme();

        // 0.10.9.1：豁免 ClassIsland 全局 OSK 避让（触摸键盘平移残留），同 PocketWindow
        Shell.Layer.OskShiftGuard.Attach(this);

        Opened += (_, _) => _acrylic.Apply(this, true, IsDark());
        Closed += (_, _) =>
        {
            _motion.Dispose();
            _plugin.CompleteOobe();
        };

        // 草稿以当前设置为底，再按标准档初始化，保证重走 OOBE 时只改档位语义字段
        var draft = new PocketSettings();
        OobeProfiles.Apply(OobeProfile.Standard, draft);
        CaptureFeatures(draft);
        _presentationKey = draft.PresentationModeKey;
        _displayMode = draft.DisplayMode;
        _layer = draft.Layer;
        _compactMode = draft.CompactMode;

        BuildTabs();
        SyncPages();
        ShowStep(Step.Welcome, 0);
        StartSplash();
    }

    private static bool IsDark() => Application.Current?.ActualThemeVariant != ThemeVariant.Light;

    /// <summary>OOBE 独立窗口沿用主窗口的明暗色板（构造时判定一次）。</summary>
    private void ApplyTheme()
    {
        var dark = IsDark();
        Resources["OobeSurface"] = new SolidColorBrush(Color.Parse(dark ? "#171B21" : "#FAF9F7"));
        Resources["OobeStroke"] = new SolidColorBrush(
            dark ? Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x25, 0x00, 0x00, 0x00));
        Resources["OobeCardFill"] = new SolidColorBrush(
            dark ? Color.FromArgb(0x19, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x58, 0xFF, 0xFF, 0xFF));
        Resources["OobeCardHover"] = new SolidColorBrush(
            dark ? Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
        Resources["OobeCardSelected"] = new SolidColorBrush(
            dark ? Color.FromArgb(0x22, 0x60, 0xCD, 0xFF) : Color.FromArgb(0x26, 0x00, 0x67, 0xC0));
        Resources["OobeAccent"] = new SolidColorBrush(Color.Parse(dark ? "#60CDFF" : "#0067C0"));
        Resources["OobeAccentText"] = new SolidColorBrush(dark ? Color.Parse("#101010") : Colors.White);
        Resources["OobeSubtle"] = new SolidColorBrush(
            dark ? Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xCF, 0x10, 0x10, 0x10));
        Foreground = new SolidColorBrush(dark ? Colors.White : Color.Parse("#101010"));
    }

    // ---------- Splash：浮入淡入 1s → 停留 2s → 放大淡出 0.5s ----------

    private void StartSplash()
    {
        SplashLayer.IsVisible = true;
        SplashLayer.Opacity = 1;
        SplashIcon.Opacity = 0;
        SplashIcon.RenderTransform = null;

        if (!PocketMotion.Enabled)
        {
            FinishSplash();
            return;
        }

        _motion.Play("splash",
            new OobeMotion.Clip
            {
                Target = SplashIcon,
                DelayMs = 0,
                DurationMs = 1000,
                Easing = PocketMotion.Entrance,
                Apply = t =>
                {
                    SplashIcon.Opacity = t;
                    SplashIcon.RenderTransform = new TranslateTransform { Y = 44 * (1 - t) };
                }
            },
            new OobeMotion.Clip
            {
                Target = SplashLayer,
                DelayMs = 3000,
                DurationMs = 500,
                Easing = EaseOut,
                Apply = t =>
                {
                    SplashLayer.Opacity = 1 - t;
                    var scale = 1 + 0.16 * t;
                    SplashIcon.RenderTransform = new ScaleTransform(scale, scale);
                },
                HideAfter = true,
                Done = () => FinishSplash()
            });
    }

    private void FinishSplash()
    {
        _motion.Cancel("splash");
        SplashLayer.IsVisible = false;
        SplashLayer.Opacity = 1;
        SplashIcon.Opacity = 1;
        SplashIcon.RenderTransform = null;
        if (!_splashDone)
        {
            _splashDone = true;
            UpdateNav();
        }
    }

    private void Splash_OnPointerPressed(object? sender, PointerPressedEventArgs e) => FinishSplash();

    // ---------- 标签条与导航 ----------

    private void BuildTabs()
    {
        _steps.Clear();
        _tabButtons.Clear();
        StepTabHost.Children.Clear();

        foreach (Step step in Enum.GetValues<Step>())
        {
            if (step == Step.Ai && !_features.GetValueOrDefault("Ai"))
            {
                continue;
            }

            _steps.Add(step);
            var idx = (int)step;
            var button = new Button
            {
                Classes = { "stepTab" },
                Content = TabLabels[idx],
                Tag = step
            };
            button.Click += Tab_OnClick;
            StepTabHost.Children.Add(button);
            _tabButtons.Add(button);
        }
    }

    private void Tab_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Step target })
        {
            ShowStep(target, Math.Sign(_steps.IndexOf(target) - _steps.IndexOf(_step)));
        }
    }

    private Control PageOf(Step step) => step switch
    {
        Step.Welcome => PageWelcome,
        Step.Profile => PageProfile,
        Step.Presentation => PagePresentation,
        Step.Cards => PageCards,
        Step.Appearance => PageAppearance,
        Step.Behavior => PageBehavior,
        Step.Ai => PageAi,
        _ => PageFinish
    };

    private IEnumerable<Control> Pages => new Control[]
    {
        PageWelcome, PageProfile, PagePresentation, PageCards,
        PageAppearance, PageBehavior, PageAi, PageFinish
    };

    /// <summary>参照黑板贴的 SlideNavigationTransition：前进从右入、旧页向左出，后退相反。</summary>
    private void ShowStep(Step step, int direction = 0)
    {
        var old = _step == step ? null : PageOf(_step);
        _step = step;
        var next = PageOf(step);

        foreach (var page in Pages)
            page.IsVisible = false;
        if (old != null && !ReferenceEquals(old, next))
            old.IsVisible = true;

        _motion.Cancel("page");
        ResetPage(old);
        ResetPage(next);

        if (old != null && !ReferenceEquals(old, next) && PocketMotion.Enabled)
        {
            var sign = direction >= 0 ? 1 : -1;
            _motion.Play("page",
                new OobeMotion.Clip
                {
                    Target = old,
                    DelayMs = 0,
                    DurationMs = PocketMotion.NormalMs,
                    Easing = EaseIn,
                    Apply = t =>
                    {
                        old.Opacity = 1 - t;
                        old.RenderTransform = new TranslateTransform { X = -sign * PocketMotion.Slide * t };
                    },
                    HideAfter = true,
                    Done = () => ResetPage(old)
                },
                new OobeMotion.Clip
                {
                    Target = next,
                    DelayMs = 0,
                    DurationMs = PocketMotion.NormalMs,
                    Easing = PocketMotion.Entrance,
                    Apply = t =>
                    {
                        next.Opacity = t;
                        next.RenderTransform = new TranslateTransform { X = sign * PocketMotion.Slide * (1 - t) };
                    },
                    ShowBefore = true,
                    Done = () => ResetPage(next)
                });
        }
        else
        {
            ResetPage(old);
            next.IsVisible = true;
            ResetPage(next);
        }

        UpdateNav();
        if (step == Step.Finish)
        {
            UpdateSummary();
        }
    }

    private static void ResetPage(Control? page)
    {
        if (page == null) return;
        page.Opacity = 1;
        page.RenderTransform = null;
    }

    /// <summary>参照黑板贴的 CheckButtonState：返回/继续/完成 250ms 淡入淡出，继续与完成错开切换。</summary>
    private async void UpdateNav()
    {
        var gen = ++_navGeneration;
        var index = Math.Max(0, _steps.IndexOf(_step));
        for (var i = 0; i < _tabButtons.Count; i++)
        {
            _tabButtons[i].Classes.Set("current", i == index);
        }

        StepHint.Text = $"第 {index + 1} / {_steps.Count} 步";
        var showBack = index > 0;
        var showNext = _splashDone && index < _steps.Count - 1;
        var showFinish = _splashDone && index == _steps.Count - 1;

        if (!PocketMotion.Enabled)
        {
            SetNav(BackButton, showBack, 1);
            SetNav(NextButton, showNext, 1);
            SetNav(FinishButton, showFinish, 1);
            return;
        }

        var backTask = FadeNav(BackButton, showBack);
        if (showNext && !NextButton.IsVisible)
        {
            await FadeNav(FinishButton, false);
            if (gen != _navGeneration) return;
            await FadeNav(NextButton, true);
        }
        else if (showFinish && !FinishButton.IsVisible)
        {
            await FadeNav(NextButton, false);
            if (gen != _navGeneration) return;
            await FadeNav(FinishButton, true);
        }
        else
        {
            var nextTask = FadeNav(NextButton, showNext);
            var finishTask = FadeNav(FinishButton, showFinish);
            await Task.WhenAll(backTask, nextTask, finishTask);
        }
    }

    private static void SetNav(Control target, bool visible, double opacity)
    {
        target.Opacity = opacity;
        target.IsVisible = visible;
    }

    private Task FadeNav(Control target, bool visible)
    {
        if (visible && target.IsVisible && target.Opacity >= 1) return Task.CompletedTask;
        if (!visible && !target.IsVisible) return Task.CompletedTask;

        var tcs = new TaskCompletionSource();
        _motion.Play("nav:" + target.Name, new OobeMotion.Clip
        {
            Target = target,
            DelayMs = 0,
            DurationMs = PocketMotion.NormalMs,
            Easing = visible ? PocketMotion.Entrance : EaseIn,
            Apply = t => target.Opacity = visible ? t : 1 - t,
            ShowBefore = visible,
            HideAfter = !visible,
            Done = () => tcs.TrySetResult()
        });
        return tcs.Task;
    }

    private void Next_OnClick(object? sender, RoutedEventArgs e)
    {
        var index = _steps.IndexOf(_step);
        if (index < 0 || index >= _steps.Count)
        {
            return;
        }

        if (index == _steps.Count - 1)
        {
            CommitAndClose();
            return;
        }

        // 从 AI 页点「继续」等同于「先逛逛」
        ShowStep(_steps[index + 1], 1);
    }

    private void Back_OnClick(object? sender, RoutedEventArgs e)
    {
        var index = _steps.IndexOf(_step);
        if (index > 0)
        {
            ShowStep(_steps[index - 1], -1);
        }
    }

    private void Finish_OnClick(object? sender, RoutedEventArgs e) => CommitAndClose();

    /// <summary>点 ✕ 退出引导：不应用草稿，照常走 Closed → CompleteOobe 开主窗。</summary>
    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();

    private void CommitAndClose()
    {
        var s = _plugin.Settings;
        OobeProfiles.Apply(_profile, s);
        s.ProfileKey = OobeProfiles.KeyOf(_profile);
        s.PresentationModeKey = _presentationKey;
        s.Sidebar.Enabled = _sidebarEnabled && _presentationKey != "multi";

        ApplyFeatures(s);
        s.Appearance.Theme = (SidebarTheme)_theme;
        s.Appearance.UseAcrylic = _useAcrylic;
        s.Appearance.BackgroundImagePath = _bgPath;
        s.DisplayMode = _displayMode;
        if (_displayMode == 2)
        {
            s.ClassBehavior = 1;
        }

        s.Layer = _layer;
        s.CompactMode = _compactMode;
        if (_aiConfigured)
        {
            if (!string.IsNullOrWhiteSpace(_aiEndpoint)) s.Ai.Endpoint = _aiEndpoint;
            if (!string.IsNullOrWhiteSpace(_aiKey)) s.Ai.ApiKey = _aiKey;
            if (!string.IsNullOrWhiteSpace(_aiModel)) s.Ai.Model = _aiModel;
        }

        _plugin.SaveSettings();
        Close();
    }

    // ---------- 档位（三档为主） ----------

    private void SelectProfile(OobeProfile profile)
    {
        _profile = profile;
        ProfileLight.Classes.Set("selected", profile == OobeProfile.Light);
        ProfileStandard.Classes.Set("selected", profile == OobeProfile.Standard);
        ProfileFull.Classes.Set("selected", profile == OobeProfile.Full);

        // 用独立的预设副本读取档位语义，再同步到草稿，避免改动用户当前设置
        var preset = new PocketSettings();
        OobeProfiles.Apply(profile, preset);
        CaptureFeatures(preset);
        _presentationKey = preset.PresentationModeKey;
        _sidebarEnabled = false; // 侧边栏由用户在「呈现」页显式打开
        _displayMode = preset.DisplayMode;
        _layer = preset.Layer;
        _compactMode = preset.CompactMode;
        _aiConfigured = false;

        BuildTabs();
        SyncPages();
    }

    private void CaptureFeatures(PocketSettings s)
    {
        _features["Clock"] = s.Features.Clock;
        _features["Notices"] = s.Features.Notices;
        _features["Timetable"] = s.Features.Timetable;
        _features["Shortcuts"] = s.Features.Shortcuts;
        _features["Panel"] = s.Features.Panel;
        _features["Duty"] = s.Features.Duty;
        _features["Ai"] = s.Features.Ai;
    }

    private void ApplyFeatures(PocketSettings s)
    {
        s.Features.Clock = _features.GetValueOrDefault("Clock");
        s.Features.Notices = _features.GetValueOrDefault("Notices");
        s.Features.Timetable = _features.GetValueOrDefault("Timetable");
        s.Features.Shortcuts = _features.GetValueOrDefault("Shortcuts");
        s.Features.Panel = _features.GetValueOrDefault("Panel");
        s.Features.Duty = _features.GetValueOrDefault("Duty");
        s.Features.Ai = _features.GetValueOrDefault("Ai");
    }

    // ---------- 逐项细化 ----------

    private void SyncPages()
    {
        ModeNormal.Classes.Set("selected", _presentationKey == "normal");
        ModeSwipe.Classes.Set("selected", _presentationKey == "swipe");
        ModeMulti.Classes.Set("selected", _presentationKey == "multi");
        ModeSidebar.Classes.Set("selected", _sidebarEnabled);

        CardClock.Classes.Set("selected", _features.GetValueOrDefault("Clock"));
        CardNotices.Classes.Set("selected", _features.GetValueOrDefault("Notices"));
        CardTimetable.Classes.Set("selected", _features.GetValueOrDefault("Timetable"));
        CardShortcuts.Classes.Set("selected", _features.GetValueOrDefault("Shortcuts"));
        CardPanel.Classes.Set("selected", _features.GetValueOrDefault("Panel"));
        CardDuty.Classes.Set("selected", _features.GetValueOrDefault("Duty"));
        CardAi.Classes.Set("selected", _features.GetValueOrDefault("Ai"));

        ThemeDark.Classes.Set("selected", _theme == (int)SidebarTheme.Black);
        ThemeLight.Classes.Set("selected", _theme == (int)SidebarTheme.White);
        ThemeIsland.Classes.Set("selected", _theme == (int)SidebarTheme.FollowClassIsland);
        AcrylicCheck.IsChecked = _useAcrylic;
        BgPathText.Text = string.IsNullOrWhiteSpace(_bgPath) ? "未设置" : Path.GetFileName(_bgPath);

        DisplayAlways.Classes.Set("selected", _displayMode == 0);
        DisplayFollow.Classes.Set("selected", _displayMode == 1);
        DisplayHide.Classes.Set("selected", _displayMode == 2);
        LayerFollow.Classes.Set("selected", _layer == (int)WindowLayer.FollowHost);
        LayerTop.Classes.Set("selected", _layer == (int)WindowLayer.Topmost);
        LayerBottom.Classes.Set("selected", _layer == (int)WindowLayer.Bottom);
        CompactCheck.IsChecked = _compactMode;
        UpdateNav();
    }

    private void ProfileCard_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: string key }) return;
        SelectProfile(key switch
        {
            "light" => OobeProfile.Light,
            "full" => OobeProfile.Full,
            _ => OobeProfile.Standard
        });
    }

    private void ModeCard_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: string key }) return;
        if (key == "sidebar")
        {
            if (!_sidebarEnabled && _presentationKey == "multi")
            {
                _presentationKey = "normal";
            }

            _sidebarEnabled = !_sidebarEnabled;
        }
        else
        {
            _presentationKey = key;
            if (key == "multi")
            {
                _sidebarEnabled = false;
            }
        }

        SyncPages();
    }

    private void CardTile_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border b) return;
        var key = b.Name switch
        {
            "CardClock" => "Clock",
            "CardNotices" => "Notices",
            "CardTimetable" => "Timetable",
            "CardShortcuts" => "Shortcuts",
            "CardPanel" => "Panel",
            "CardDuty" => "Duty",
            "CardAi" => "Ai",
            _ => ""
        };
        if (key.Length == 0) return;

        _features[key] = !_features.GetValueOrDefault(key);
        BuildTabs();
        SyncPages();
    }

    private void ThemeCard_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border b) return;
        _theme = b.Name switch
        {
            "ThemeDark" => (int)SidebarTheme.Black,
            "ThemeLight" => (int)SidebarTheme.White,
            _ => (int)SidebarTheme.FollowClassIsland
        };
        SyncPages();
    }

    private void DisplayCard_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border b) return;
        _displayMode = b.Name switch
        {
            "DisplayAlways" => 0,
            "DisplayHide" => 2,
            _ => 1
        };
        SyncPages();
    }

    private void LayerCard_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border b) return;
        _layer = b.Name switch
        {
            "LayerTop" => (int)WindowLayer.Topmost,
            "LayerBottom" => (int)WindowLayer.Bottom,
            _ => (int)WindowLayer.FollowHost
        };
        SyncPages();
    }

    private void AcrylicCheck_OnChanged(object? sender, RoutedEventArgs e)
        => _useAcrylic = AcrylicCheck.IsChecked == true;

    private void CompactCheck_OnChanged(object? sender, RoutedEventArgs e)
        => _compactMode = CompactCheck.IsChecked == true;

    private async void BgPick_OnClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择背景图片",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("图片") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" } }
            }
        });
        var file = files.FirstOrDefault();
        if (file is null) return;
        _bgPath = file.TryGetLocalPath() ?? "";
        BgPathText.Text = string.IsNullOrWhiteSpace(_bgPath) ? "未设置" : Path.GetFileName(_bgPath);
    }

    private void BgClear_OnClick(object? sender, RoutedEventArgs e)
    {
        _bgPath = "";
        BgPathText.Text = "未设置";
    }

    // ---------- AI 设置 ----------

    private void AiConfigure_OnClick(object? sender, RoutedEventArgs e)
        => AiFormPanel.IsVisible = !AiFormPanel.IsVisible;

    private void AiSkip_OnClick(object? sender, RoutedEventArgs e)
    {
        var index = _steps.IndexOf(Step.Ai);
        if (index >= 0 && index + 1 < _steps.Count)
        {
            ShowStep(_steps[index + 1], 1);
        }
    }

    private async void AiImport_OnClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入 AI 配置（JSON）",
            AllowMultiple = false,
            FileTypeFilter = new FilePickerFileType[] { new("JSON 配置") { Patterns = new[] { "*.json" } } }
        });
        var file = files.FirstOrDefault();
        if (file is null) return;

        try
        {
            await using var stream = await file.OpenReadAsync();
            var root = (await JsonDocument.ParseAsync(stream)).RootElement;
            JsonElement ai;
            if (root.TryGetProperty("Ai", out var nested))
            {
                ai = nested; // 完整 Settings.json：取 Ai 段
            }
            else if (root.TryGetProperty("Endpoint", out _))
            {
                ai = root; // 纯 AiConfig JSON
            }
            else
            {
                throw new InvalidDataException("没找到 AI 配置字段（需要 Ai 段或 Endpoint）");
            }

            AiEndpointBox.Text = ai.TryGetProperty("Endpoint", out var ep) ? ep.GetString() ?? "" : "";
            AiKeyBox.Text = ai.TryGetProperty("ApiKey", out var key) ? key.GetString() ?? "" : "";
            AiModelBox.Text = ai.TryGetProperty("Model", out var model) ? model.GetString() ?? "" : "";
            AiFormPanel.IsVisible = true;
            ShowAiStatus("已读取配置，检查无误后点「保存并继续」");
        }
        catch (Exception ex)
        {
            ShowAiStatus("导入失败：" + ex.Message);
        }
    }

    private void AiSave_OnClick(object? sender, RoutedEventArgs e)
    {
        _aiEndpoint = AiEndpointBox.Text?.Trim() ?? "";
        _aiKey = AiKeyBox.Text?.Trim() ?? "";
        _aiModel = AiModelBox.Text?.Trim() ?? "";
        _aiConfigured = true;
        AiSkip_OnClick(sender, e);
    }

    private void ShowAiStatus(string text)
    {
        AiStatusText.Text = text;
        AiStatusText.IsVisible = true;
    }

    private void UpdateSummary()
    {
        var profileName = _profile switch
        {
            OobeProfile.Light => "轻量态",
            OobeProfile.Standard => "标准态",
            _ => "完整态"
        };
        var enabled = _features.Count(kv => kv.Value);
        var parts = new List<string> { $"起始档位：{profileName}", $"已开 {enabled} 张卡片" };
        if (_sidebarEnabled) parts.Add("含侧边栏");
        if (_features.GetValueOrDefault("Ai"))
        {
            parts.Add(_aiConfigured ? "AI 已配置" : "AI 待配置");
        }

        SummaryText.Text = string.Join(" · ", parts) + "。位置、尺寸与通知内容不受影响，之后都能在设置里改。";
    }
}

/// <summary>OOBE 轻量动画驱动：按分组并行推进片段；时长与开关统一走 <see cref="PocketMotion"/>。</summary>
internal sealed class OobeMotion
{
    internal sealed class Clip
    {
        public required Control Target { get; init; }
        public required int DelayMs { get; init; }
        public required int DurationMs { get; init; }
        public required Easing Easing { get; init; }
        public required Action<double> Apply { get; init; }
        public Action? Done { get; init; }
        public bool ShowBefore { get; init; }
        public bool HideAfter { get; init; }
    }

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Dictionary<string, List<Clip>> _groups = new();
    private long _started;

    public OobeMotion() => _timer.Tick += (_, _) => Tick();

    public void Play(string group, params Clip[] clips)
    {
        Cancel(group);
        if (!PocketMotion.Enabled)
        {
            foreach (var c in clips)
            {
                if (c.ShowBefore) c.Target.IsVisible = true;
                c.Apply(1);
                if (c.HideAfter) c.Target.IsVisible = false;
            }

            foreach (var c in clips) c.Done?.Invoke();
            return;
        }

        var list = clips.ToList();
        foreach (var c in list)
            if (c.ShowBefore) c.Target.IsVisible = true;

        _groups[group] = list;
        _started = Stopwatch.GetTimestamp();
        if (!_timer.IsEnabled) _timer.Start();
    }

    public void Cancel(string group)
    {
        if (!_groups.Remove(group, out var clips)) return;
        foreach (var c in clips) c.Done?.Invoke(); // 被取消也通知等待方，避免 await 挂起
        if (_groups.Count == 0) _timer.Stop();
    }

    public void Dispose()
    {
        foreach (var clips in _groups.Values)
            foreach (var c in clips) c.Done?.Invoke();
        _groups.Clear();
        _timer.Stop();
    }

    private void Tick()
    {
        var ms = Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
        foreach (var group in _groups.Keys.ToList())
        {
            if (!_groups.TryGetValue(group, out var clips)) continue;
            foreach (var c in clips)
            {
                var t = c.DurationMs <= 0 ? 1 : Math.Clamp((ms - c.DelayMs) / c.DurationMs, 0, 1);
                c.Apply(c.Easing.Ease(t));
            }

            if (ms < clips.Max(c => c.DelayMs + c.DurationMs)) continue;
            _groups.Remove(group);
            foreach (var c in clips)
            {
                if (c.HideAfter) c.Target.IsVisible = false;
                c.Done?.Invoke();
            }
        }

        if (_groups.Count == 0) _timer.Stop();
    }
}
