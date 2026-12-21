using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassSidePocket.Models;
using ClassSidePocket.Oobe;
using ClassSidePocket.PresentationModes;

namespace ClassSidePocket.Views;

/// <summary>
/// 首次启动引导 OOBE（0.10.5-dev，demo 形态）：iOS 式 Hello 开场 → 选档（轻量 / 标准 / 完整）
/// → 完整态附带 AI 设置三选一（配置 / 导入 / 先逛逛）→ 完成。
/// 窗口关闭（完成或中途点 ✕）统一走 <see cref="PocketPlugin.CompleteOobe"/> 收尾。
/// </summary>
public partial class OobeWindow : Window
{
    private enum Step
    {
        Welcome,
        Profile,
        Ai,
        Summary
    }

    /// <summary>Hello 轮播序列（iOS 开机多语言问候的简化版，末项定格中文）。</summary>
    private static readonly string[] HelloSequence =
    {
        "Hello", "你好", "Bonjour", "こんにちは", "안녕하세요", "Hola", "你好"
    };

    private readonly PocketPlugin _plugin;
    private readonly PageMotion _pageMotion = new();
    private readonly DispatcherTimer _helloTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private readonly DispatcherTimer _helloFadeTimer = new() { Interval = TimeSpan.FromMilliseconds(PocketMotion.FadeMs) };
    private readonly DispatcherTimer _navTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private int _helloIndex = -1;
    private bool _welcomeDone;
    private bool _aiConfigured;
    private Step _step = Step.Welcome;
    private OobeProfile _profile = OobeProfile.Standard;

    public OobeWindow(PocketPlugin plugin)
    {
        _plugin = plugin;
        InitializeComponent();
        ApplyTheme();

        // 0.10.9.1：豁免 ClassIsland 全局 OSK 避让（触摸键盘平移残留），同 PocketWindow
        Shell.Layer.OskShiftGuard.Attach(this);

        WelcomePage.PointerPressed += WelcomeSkip_OnPointerPressed;
        Closed += (_, _) =>
        {
            _pageMotion.Finish();
            _plugin.CompleteOobe();
        };

        StartHello();
    }

    /// <summary>OOBE 独立窗口按应用明暗主题两分支取色（demo：构造时判定一次）。</summary>
    private void ApplyTheme()
    {
        var dark = Application.Current?.ActualThemeVariant != ThemeVariant.Light;
        Foreground = new SolidColorBrush(dark ? Colors.White : Color.Parse("#1A1A1A"));
        BaseBorder.Background = new SolidColorBrush(dark ? Color.Parse("#1E1E24") : Color.Parse("#F7F7FA"));

        if (!dark)
        {
            // 浅色底：卡片底色从「白 8%」换成「黑 10%」，否则看不见
            var lightCard = new SolidColorBrush(Color.FromArgb(0x1A, 0x00, 0x00, 0x00));
            ProfileLight.Background = lightCard;
            ProfileStandard.Background = lightCard;
            ProfileFull.Background = lightCard;
        }
    }

    // ---------- 开场：Hello 轮播 → 品牌 → 开始按钮 ----------

    private void StartHello()
    {
        // 第一个字直接淡入
        _helloIndex = 0;
        HelloText.Text = HelloSequence[0];
        HelloText.Opacity = 1;

        _helloFadeTimer.Tick += (_, _) =>
        {
            _helloFadeTimer.Stop();
            HelloText.Text = HelloSequence[_helloIndex];
            HelloText.Opacity = 1;
        };

        _helloTimer.Tick += (_, _) =>
        {
            _helloIndex++;
            if (_helloIndex >= HelloSequence.Length)
            {
                FinishWelcome();
                return;
            }

            HelloText.Opacity = 0; // 触发淡出，换字定时器随后淡入
            _helloFadeTimer.Start();
        };

        _helloTimer.Start();
    }

    /// <summary>轮播结束或用户点击跳过：品牌上浮渐显，开始按钮浮现。</summary>
    private void FinishWelcome()
    {
        if (_welcomeDone)
        {
            return;
        }

        _welcomeDone = true;
        _helloTimer.Stop();
        _helloFadeTimer.Stop();

        WelcomePage.PointerPressed -= WelcomeSkip_OnPointerPressed;
        HelloText.IsVisible = false;
        BrandStack.IsVisible = true;
        BrandStack.Opacity = 1;
        BrandStack.RenderTransform = TransformOperations.Parse("translateY(0px)");

        _navTimer.Tick += NavTimer_ShowStartButton;
        _navTimer.Start();
    }

    // DispatcherTimer.Tick 是非泛型 EventHandler，参数必须是 EventArgs（XAML Click 的才是 RoutedEventArgs）
    private void NavTimer_ShowStartButton(object? sender, EventArgs e)
    {
        _navTimer.Stop();
        _navTimer.Tick -= NavTimer_ShowStartButton;
        if (_step == Step.Welcome)
        {
            NextButton.IsVisible = true;
            NextButton.Content = "开始";
        }
    }

    private void WelcomeSkip_OnPointerPressed(object? sender, PointerPressedEventArgs e) => FinishWelcome();

    // ---------- 页面切换 ----------

    private void ShowStep(Step step, int direction = 0)
    {
        _step = step;
        SetPage(WelcomePage, step == Step.Welcome);
        SetPage(ProfilePage, step == Step.Profile);
        SetPage(AiPage, step == Step.Ai);
        SetPage(SummaryPage, step == Step.Summary);
        _pageMotion.Enter(step switch
        {
            Step.Welcome => WelcomePage,
            Step.Profile => ProfilePage,
            Step.Ai => AiPage,
            _ => SummaryPage
        }, direction);

        BackButton.IsVisible = step != Step.Welcome;
        switch (step)
        {
            case Step.Welcome:
                NextButton.IsVisible = _welcomeDone;
                NextButton.Content = "开始";
                break;
            case Step.Profile:
                NextButton.IsVisible = true;
                NextButton.Content = "继续";
                break;
            case Step.Ai:
                NextButton.IsVisible = true;
                NextButton.Content = "继续";
                break;
            default:
                NextButton.IsVisible = true;
                NextButton.Content = "进入 Side Pocket";
                UpdateSummary();
                break;
        }
    }

    private static void SetPage(Control page, bool visible)
    {
        page.IsVisible = visible;
    }

    private void Next_OnClick(object? sender, RoutedEventArgs e)
    {
        switch (_step)
        {
            case Step.Welcome:
                ShowStep(Step.Profile, 1);
                break;
            case Step.Profile:
                _profile = ProfileLight.IsChecked == true
                    ? OobeProfile.Light
                    : ProfileFull.IsChecked == true ? OobeProfile.Full : OobeProfile.Standard;
                ShowStep(_profile == OobeProfile.Full ? Step.Ai : Step.Summary, 1);
                break;
            case Step.Ai:
                // 没配置也没导入 = 「先逛逛」，AI 卡开着但用未配置提示兜底
                ShowStep(Step.Summary, 1);
                break;
            default:
                OobeProfiles.Apply(_profile, _plugin.Settings);
                _plugin.SaveSettings();
                Close(); // Closed → CompleteOobe → 开主窗
                break;
        }
    }

    private void Back_OnClick(object? sender, RoutedEventArgs e)
    {
        switch (_step)
        {
            case Step.Profile:
                ShowStep(Step.Welcome, -1);
                break;
            case Step.Ai:
                ShowStep(Step.Profile, -1);
                break;
            case Step.Summary:
                ShowStep(_profile == OobeProfile.Full ? Step.Ai : Step.Profile, -1);
                break;
        }
    }

    /// <summary>点 ✕ 退出引导：不应用档位，照常走 Closed → CompleteOobe 开主窗（不会没有入口）。</summary>
    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();

    // ---------- AI 设置（完整态，demo）----------

    private void AiConfigure_OnClick(object? sender, RoutedEventArgs e)
    {
        AiFormPanel.IsVisible = !AiFormPanel.IsVisible;
    }

    private void AiSkip_OnClick(object? sender, RoutedEventArgs e)
    {
        ShowStatus("好的，AI 卡先保持未配置状态，随时可以在设置里补。");
        ShowStep(Step.Summary, 1);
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
        if (file is null)
        {
            return;
        }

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
            ShowStatus("已读取配置，检查无误后点「保存并继续」");
        }
        catch (Exception ex)
        {
            ShowStatus("导入失败：" + ex.Message);
        }
    }

    private void AiSave_OnClick(object? sender, RoutedEventArgs e)
    {
        var ai = _plugin.Settings.Ai;
        if (!string.IsNullOrWhiteSpace(AiEndpointBox.Text))
        {
            ai.Endpoint = AiEndpointBox.Text.Trim();
        }

        if (!string.IsNullOrWhiteSpace(AiKeyBox.Text))
        {
            ai.ApiKey = AiKeyBox.Text.Trim();
        }

        if (!string.IsNullOrWhiteSpace(AiModelBox.Text))
        {
            ai.Model = AiModelBox.Text.Trim();
        }

        _aiConfigured = true;
        _plugin.SaveSettings();
        ShowStep(Step.Summary, 1);
    }

    private void ShowStatus(string text)
    {
        AiStatusText.Text = text;
        AiStatusText.IsVisible = true;
    }

    private void UpdateSummary()
    {
        var (name, detail) = _profile switch
        {
            OobeProfile.Light => ("轻量态", "通知 · 时间 · 控制面板；置底显示，上课自动隐藏。"),
            OobeProfile.Standard => ("标准态", "通知 · 时间 · 控制面板 · 课表；跟随主界面显隐。"),
            _ => ("完整态", "全部卡片开启（含 AI 问答）；滑动卡包、常显。"
                + (_aiConfigured ? "AI 已配置。" : "AI 未配置，可在设置里随时补。"))
        };
        SummaryProfileText.Text = "已选档位：" + name;
        SummaryDetailText.Text = detail + " 位置、尺寸、通知内容不受影响，后续都能在设置里改。";
    }
}
