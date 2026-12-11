using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Ai;

namespace ClassSidePocket.Cards;

/// <summary>
/// AI 问答卡片。兼容 OpenAI Chat Completions，支持跟随 AIIsland、token 限额、
/// 可配置提示词、停止生成，以及按 PIN 解锁后限时使用。
/// </summary>
public partial class AiCard : UserControl, ICard
{
    private static readonly IBrush UserBubbleBrush = new SolidColorBrush(Color.Parse("#FF0067C0"));
    private static readonly IBrush AiBubbleBrush = new SolidColorBrush(Color.Parse("#22808080"));

    private readonly CardContext _ctx;
    private readonly List<(string Role, string Content)> _chatHistory = new();
    private bool _aiBusy;
    private bool _welcomeShown;

    /// <summary>正在进行的请求，用来实现「停止」。</summary>
    private CancellationTokenSource? _aiCts;

    public AiCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();
    }

    public string Id => "ai";
    public int LegacyIndex => 3;
    public string Title => "AI 问答";
    public string Subtitle => "尝鲜demo";
    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Ai;
    bool ICard.PreferCompact => false;
    Control ICard.Content => this;

    public string? StatusHint => AiGuard.DescribeUsage(_ctx.Plugin.Settings);

    public void OnActivated()
    {
        // 0.10.10.0：AI 面板打开时做一次只读检测（同一会话只自动检测一次，
        // 之后靠各处的「重新读取」按钮；启动时检测可在设置里关掉）。
        if (AiIslandBridge.Current.Level == AiIslandLevel.Unknown)
        {
            try
            {
                AiIslandBridge.Refresh();
            }
            catch
            {
                // 检测失败不影响聊天
            }
        }

        UpdateAiStatus();
        UpdateAiLockState();
        ShowWelcomeMessage();
    }

    public void OnDeactivated()
    {
    }

    public void OnTick() => UpdateAiLockState();

    public void OnAnimationTick(double speed)
    {
    }

    public void ReloadSettings()
    {
        UpdateAiStatus();
        UpdateAiLockState();
    }

    public void OnShutdown()
    {
        _aiCts?.Cancel();
        _aiCts?.Dispose();
        _aiCts = null;
    }

    private void UpdateAiStatus()
    {
        var config = _ctx.Plugin.Settings.Ai;
        var usage = AiGuard.DescribeUsage(_ctx.Plugin.Settings);

        switch (config.EffectiveBackend)
        {
            case AiBackend.FollowConfig:
                AiStatusText.Text = $"跟随 AIIsland · {usage}";
                return;

            case AiBackend.AiIslandApi:
                var island = AiIslandBridge.Current;
                AiStatusText.Text = island.Usable
                    ? $"AIIsland API · v{island.VersionText} · {usage}"
                    : $"AIIsland 不可用 · {usage}";
                return;
        }

        AiStatusText.Text = string.IsNullOrWhiteSpace(config.ApiKey)
            ? "未配置 API Key"
            : $"{config.Model} · {usage}";
    }

    private void ToggleAiConfig_OnClick(object? sender, RoutedEventArgs e) => OpenAiSettings();

    #region 解锁

    /// <summary>
    /// 按当前设置刷新锁定状态。聊天区被锁住时盖一层 PIN 面板。
    /// 每秒随时钟一起调用，顺便处理解锁超时。
    /// </summary>
    private void UpdateAiLockState()
    {
        var config = _ctx.Plugin.Settings.Ai;
        var locked = AiGuard.AiNeedsUnlock(config) && !AiUnlockSession.IsUnlocked;

        AiLockPanel.IsVisible = locked;
        AiChatScroll.IsVisible = !locked;

        AiInputBox.IsEnabled = !locked;
        AiSendButton.IsVisible = !locked && !_aiBusy;
        AiStopButton.IsVisible = _aiBusy;

        if (locked)
        {
            AiLockHintText.Text = config.UnlockMode == AiUnlockMode.CustomPin
                ? "输入六位 PIN 后使用"
                : "输入管理密码（六位）后使用";
        }
    }

    private void AiPinBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        TryUnlockAi();
    }

    private void AiUnlock_OnClick(object? sender, RoutedEventArgs e) => TryUnlockAi();

    private void TryUnlockAi()
    {
        var settings = _ctx.Plugin.Settings;
        var pin = AiPinBox.Text?.Trim() ?? "";

        if (!AiGuard.VerifyUnlockPin(settings, pin))
        {
            AiLockErrorText.Text = "PIN 不对";
            AiPinBox.Text = "";
            return;
        }

        AiUnlockSession.Unlock(settings.Ai.UnlockMinutes);
        AiPinBox.Text = "";
        AiLockErrorText.Text = "";
        UpdateAiLockState();
        UpdateAiStatus();
        _ctx.SetStatus(DescribeUnlockDuration(settings.Ai.UnlockMinutes));
    }

    private static string DescribeUnlockDuration(int minutes)
        => minutes > 0
            ? $"已解锁，{minutes} 分钟内有效"
            : "已解锁，本次运行内有效";

    #endregion

    #region 设置页

    private void OpenAiSettings()
    {
        // 管理密码保护接口、Key、限额、PIN 这些敏感项
        if (AiGuard.HasAdminPassword(_ctx.Plugin.Settings) && !AdminUnlockSession.IsUnlocked)
        {
            OpenAdminPasswordSheet();
            return;
        }

        ShowAiSettingsSheet();
    }

    private void OpenAdminPasswordSheet()
    {
        var (field, getPassword) = _ctx.Sheets.TextField("AI 管理密码", "", "••••••", password: true, numeric: true);

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(_ctx.Sheets.Hint("只有 AI 设置被锁住了，输入 AI 管理密码后才能修改接口、Key 和限额；其它功能不受影响。"));
        body.Children.Add(field);

        _ctx.Sheets.Open("解锁 AI 设置", body, () =>
        {
            if (!AiGuard.VerifyAdminPassword(_ctx.Plugin.Settings, getPassword()))
            {
                _ctx.SetStatus("密码不对");
                return;
            }

            AdminUnlockSession.Unlock();
            ShowAiSettingsSheet();
        }, "解锁");
    }

    private void ShowAiSettingsSheet()
    {
        var config = _ctx.Plugin.Settings.Ai;
        var body = new StackPanel { Spacing = 6 };

        body.Children.Add(_ctx.Sheets.Section("数据来源"));

        // 0.10.10.0：三轨数据源（自定义 API / 跟随 AIIsland 配置 / 直连 AIIsland 公开 API）
        var backendCombo = new ComboBox
        {
            FontSize = 12,
            MinHeight = 30,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = Math.Clamp((int)config.EffectiveBackend, 0, 2)
        };
        backendCombo.Items.Add(new ComboBoxItem { Content = "自定义 API（用下面填写的接口和 Key）" });
        backendCombo.Items.Add(new ComboBoxItem { Content = "跟随 AIIsland 配置（实时读 aisettings.json）" });
        // 未安装 / 版本过低时不可选（0.10.10.0）
        var islandBackendItem = new ComboBoxItem
        {
            Content = "直连 AIIsland 公开 API（需 1.9.0.0+）",
            IsEnabled = AiIslandBridge.Current.Usable
        };
        backendCombo.Items.Add(islandBackendItem);
        body.Children.Add(backendCombo);

        var islandStatusText = new TextBlock
        {
            Text = $"AIIsland：{AiIslandBridge.Current.Summary}",
            FontSize = 11,
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };

        // 2.0.0.0+ 的快捷入口：设置页真实可用；独立窗口等 AIIsland 开放外部唤起接口
        var islandLinks = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            IsVisible = AiIslandBridge.Current.Level == AiIslandLevel.Deep
        };

        var refreshIslandButton = new Button
        {
            Content = "重新读取",
            FontSize = 11,
            Padding = new Avalonia.Thickness(8, 2)
        };
        refreshIslandButton.Click += (_, _) =>
        {
            var snapshot = AiIslandBridge.Refresh();
            islandStatusText.Text = $"AIIsland：{snapshot.Summary}";
            islandBackendItem.IsEnabled = snapshot.Usable;
            islandBackendItem.Content = snapshot.Usable
                ? "直连 AIIsland 公开 API（Key 由 AIIsland 管理）"
                : $"直连 AIIsland 公开 API（不可用：{snapshot.Summary}）";
            islandLinks.IsVisible = snapshot.Level == AiIslandLevel.Deep;
            _ctx.SetStatus(snapshot.Usable ? "已重新读取 AIIsland 信息" : snapshot.Summary);
        };

        var islandRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        islandRow.Children.Add(islandStatusText);
        islandRow.Children.Add(refreshIslandButton);
        body.Children.Add(islandRow);

        // 2.0.0.0+ 的快捷入口按钮
        var openIslandSettingsButton = new Button
        {
            Content = "AIIsland 设置",
            FontSize = 11,
            Padding = new Avalonia.Thickness(8, 2)
        };
        openIslandSettingsButton.Click += (_, _) =>
        {
            if (!AiIslandBridge.OpenSettingsPage())
            {
                _ctx.SetStatus("打不开 AIIsland 设置页");
            }
        };
        var openIslandWindowButton = new Button
        {
            Content = "独立窗口 / 岛上组件",
            FontSize = 11,
            Padding = new Avalonia.Thickness(8, 2)
        };
        openIslandWindowButton.Click += (_, _) =>
        {
            // 反射 IslandAssistantWindow.Open()，失败时模拟 AIIsland 的「打开助手」全局快捷键
            _ctx.SetStatus(AiIslandBridge.TryOpenAssistantWindow()
                ? "已打开 AIIsland 助手"
                : "打不开 AIIsland 助手：未安装 / 未启用 / 版本过低");
        };
        islandLinks.Children.Add(openIslandSettingsButton);
        islandLinks.Children.Add(openIslandWindowButton);
        body.Children.Add(islandLinks);

        // 彩蛋：只对 AIIsland 2.0.0.0+ 用户公示
        body.Children.Add(new TextBlock
        {
            Text = "彩蛋：虚拟形象 PockAi 正在设计中，敬请期待。",
            FontSize = 11,
            Opacity = 0.55,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = AiIslandBridge.Current.Level == AiIslandLevel.Deep
        });

        var (detectIslandField, getDetectIsland) = _ctx.Sheets.CheckField(
            "启动时检测 AIIsland（只读版本号，不修改它任何设置）", config.DetectAiIslandOnStartup);
        body.Children.Add(detectIslandField);
        body.Children.Add(_ctx.Sheets.Hint(
            "直连 API 由 AIIsland 管理 Key 与模型，按单轮问答调用（不带本卡历史）；下面填写的接口 / Key 只在「自定义 API」下生效，三种方式互不干扰。"));

        body.Children.Add(_ctx.Sheets.Section("连接"));
        var (endpointField, getEndpoint) = _ctx.Sheets.TextField("接口地址", config.Endpoint, "…/chat/completions");
        var (keyField, getKey) = _ctx.Sheets.TextField("API Key", config.ApiKey, "", password: true);
        var (modelField, getModel) = _ctx.Sheets.TextField("模型", config.Model, "deepseek-chat");
        body.Children.Add(endpointField);
        body.Children.Add(keyField);
        body.Children.Add(modelField);

        body.Children.Add(_ctx.Sheets.Section("提示词"));
        body.Children.Add(_ctx.Sheets.Hint("作为 system 消息发在对话最前面，控制 AI 的语气和范围。"));
        var promptBox = new TextBox
        {
            Text = config.SystemPrompt,
            FontSize = 12,
            MinHeight = 58,
            MaxHeight = 120,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Padding = new Avalonia.Thickness(8, 4)
        };
        body.Children.Add(promptBox);

        body.Children.Add(_ctx.Sheets.Section("回复样式"));
        var (markdownCheck, getMarkdown) = _ctx.Sheets.CheckField("按 Markdown 渲染回复（加粗 / 列表 / 代码块等）",
            config.RenderMarkdown);
        body.Children.Add(markdownCheck);
        body.Children.Add(_ctx.Sheets.Hint("关闭后回复按普通文本原样显示。"));

        body.Children.Add(_ctx.Sheets.Section("用量限额"));
        body.Children.Add(_ctx.Sheets.Hint($"当前：{AiGuard.DescribeUsage(_ctx.Plugin.Settings)}。填 0 表示不限制。"));
        var (dayField, getDay) = _ctx.Sheets.TextField("单日上限（token）", config.DailyTokenLimit.ToString(), "0 = 不限", numeric: true);
        var (monthField, getMonth) = _ctx.Sheets.TextField("每月上限（token）", config.MonthlyTokenLimit.ToString(), "0 = 不限", numeric: true);
        body.Children.Add(dayField);
        body.Children.Add(monthField);

        body.Children.Add(_ctx.Sheets.Section("解锁方式"));
        body.Children.Add(_ctx.Sheets.Hint("锁定后，侧边栏里要输入 PIN 才能提问；解锁时长到了会自动重新上锁。"));

        var modeCombo = new ComboBox
        {
            FontSize = 12,
            MinHeight = 30,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = (int)config.UnlockMode
        };
        modeCombo.Items.Add(new ComboBoxItem { Content = "无锁（切到就能用）" });
        modeCombo.Items.Add(new ComboBoxItem { Content = "六位 PIN（与 AI 管理密码相同）" });
        modeCombo.Items.Add(new ComboBoxItem { Content = "六位 PIN（单独设置）" });
        body.Children.Add(modeCombo);

        var (pinField, getPin) = _ctx.Sheets.TextField(
            "AI 问答 PIN",
            "",
            AiGuard.HasCustomPin(config) ? "已设置，留空则不修改" : "六位数字",
            password: true,
            numeric: true);

        var (minutesField, getMinutes) = _ctx.Sheets.TextField(
            "输入密码后可用（分钟）",
            config.UnlockMinutes.ToString(),
            "0 = 本次运行内一直有效",
            numeric: true);

        body.Children.Add(pinField);
        body.Children.Add(minutesField);

        // 只有选了后两项才允许编辑 PIN 和可用时间
        void SyncUnlockFields()
        {
            var needsPin = modeCombo.SelectedIndex is 1 or 2;
            pinField.IsEnabled = modeCombo.SelectedIndex == 2;
            minutesField.IsEnabled = needsPin;
        }

        modeCombo.SelectionChanged += (_, _) => SyncUnlockFields();
        SyncUnlockFields();

        body.Children.Add(_ctx.Sheets.Section("AI 管理密码"));
        body.Children.Add(_ctx.Sheets.Hint(AiGuard.HasAdminPassword(_ctx.Plugin.Settings)
            ? "已设置 AI 管理密码。要换密码直接填新的六位数。"
            : "只保护 AI 问答设置：设了六位密码后，改接口和 Key 要先解锁；其它功能不需要密码。"));
        var (passwordField, getPassword) = _ctx.Sheets.TextField("AI 管理密码", "", "留空则不修改", password: true, numeric: true);
        body.Children.Add(passwordField);

        _ctx.Sheets.Open("AI 设置", body, () =>
        {
            var backend = (AiBackend)Math.Clamp(backendCombo.SelectedIndex, 0, 2);
            config.Backend = backend;
            // 旧字段继续同步，回滚旧版本时「跟随 AIIsland」不会丢
            config.FollowAiIsland = backend == AiBackend.FollowConfig;
            config.DetectAiIslandOnStartup = getDetectIsland();
            config.Endpoint = getEndpoint();
            config.ApiKey = getKey();
            config.Model = string.IsNullOrWhiteSpace(getModel()) ? "deepseek-chat" : getModel();
            config.SystemPrompt = promptBox.Text?.Trim() ?? "";
            config.RenderMarkdown = getMarkdown();
            config.DailyTokenLimit = ParseLimit(getDay());
            config.MonthlyTokenLimit = ParseLimit(getMonth());

            // 解锁方式
            var mode = modeCombo.SelectedIndex switch
            {
                1 => AiUnlockMode.SameAsAdmin,
                2 => AiUnlockMode.CustomPin,
                _ => AiUnlockMode.None
            };

            var newPin = getPin();
            if (mode == AiUnlockMode.CustomPin)
            {
                if (!string.IsNullOrWhiteSpace(newPin))
                {
                    if (!AiGuard.IsValidPasswordFormat(newPin))
                    {
                        _ctx.SetStatus("PIN 必须是六位数字");
                        return;
                    }

                    config.QuestionPinHash = AiGuard.HashPassword(newPin);
                }
                else if (!AiGuard.HasCustomPin(config))
                {
                    _ctx.SetStatus("请先设置 AI 问答 PIN");
                    return;
                }
            }

            config.UnlockMode = mode;
            config.UnlockMinutes = Math.Clamp(ParseInt(getMinutes()), 0, 240);

            // AI 管理密码
            var newPassword = getPassword();
            if (!string.IsNullOrWhiteSpace(newPassword))
            {
                if (!AiGuard.IsValidPasswordFormat(newPassword))
                {
                    _ctx.SetStatus("AI 管理密码必须是六位数字");
                    return;
                }

                _ctx.Plugin.Settings.AdminPasswordHash = AiGuard.HashPassword(newPassword);
                AdminUnlockSession.Unlock();
            }

            // 选了「与 AI 管理密码相同」却没设过密码，等于没锁
            if (mode == AiUnlockMode.SameAsAdmin && !AiGuard.HasAdminPassword(_ctx.Plugin.Settings))
            {
                _ctx.SetStatus("请先设置一个六位 AI 管理密码，再选「与 AI 管理密码相同」");
                return;
            }

            // 从「需要解锁」切成「无锁」时，把残留状态清掉
            if (mode == AiUnlockMode.None)
            {
                AiUnlockSession.Lock();
            }

            _ctx.Plugin.SaveSettings();
            UpdateAiStatus();
            UpdateAiLockState();
            _ctx.SetStatus(config.EffectiveBackend switch
            {
                AiBackend.FollowConfig => "已保存，正在跟随 AIIsland 配置",
                AiBackend.AiIslandApi => "已保存，AI 走 AIIsland 公开 API",
                _ => "AI 设置已保存"
            });
            _ctx.Sheets.Close();
        }, "保存",
            AiGuard.HasAdminPassword(_ctx.Plugin.Settings) ? "清除 AI 管理密码" : null,
            () =>
            {
                _ctx.Plugin.Settings.AdminPasswordHash = "";
                AdminUnlockSession.Unlock();
                _ctx.Plugin.SaveSettings();
                _ctx.SetStatus("已清除 AI 管理密码");
                ShowAiSettingsSheet();
            });
    }

    private static int ParseLimit(string text) => Math.Max(ParseInt(text), 0);

    private static int ParseInt(string text) => int.TryParse(text, out var value) ? value : 0;

    #endregion

    #region 对话

    private async void AiSend_OnClick(object? sender, RoutedEventArgs e) => await SendAiAsync();

    private async void AiInput_OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Enter 发送，Shift+Enter 换行
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            await SendAiAsync();
        }
    }

    private void AiStop_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_aiBusy)
        {
            return;
        }

        _aiCts?.Cancel();
        _ctx.SetStatus("正在停止…");
    }

    private async Task SendAiAsync()
    {
        if (_aiBusy)
        {
            return;
        }

        var config = _ctx.Plugin.Settings.Ai;

        // 锁定状态下不允许发消息（防止绕过 PIN 直接调用）
        if (AiGuard.AiNeedsUnlock(config) && !AiUnlockSession.IsUnlocked)
        {
            UpdateAiLockState();
            _ctx.SetStatus("请先解锁 AI 问答");
            return;
        }

        var text = AiInputBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // 0.10.10.0：三轨数据源各自的前置校验
        if (config.EffectiveBackend == AiBackend.AiIslandApi)
        {
            var island = AiIslandBridge.Current;
            if (!island.Usable)
            {
                _ctx.SetStatus($"AIIsland 不可用：{island.Summary}");
                OpenAiSettings();
                return;
            }
        }
        else
        {
            var resolved = AiService.Resolve(config);
            if (string.IsNullOrWhiteSpace(resolved.ApiKey))
            {
                _ctx.SetStatus(config.EffectiveBackend == AiBackend.FollowConfig
                    ? "没读到 AIIsland 的 Key"
                    : "请先填写 API Key");
                OpenAiSettings();
                return;
            }
        }

        // 先把这条消息和上下文粗估一下，超额度就不发出去
        var estimated = AiService.EstimateTokens(text)
                        + _chatHistory.TakeLast(12).Sum(m => AiService.EstimateTokens(m.Content))
                        + 60;

        if (!AiGuard.CanSend(_ctx.Plugin.Settings, estimated, out var reason))
        {
            AppendMessage("AI", reason, true);
            _ctx.SetStatus("已达用量上限");
            return;
        }

        AiInputBox.Text = "";
        AppendMessage("你", text, false);
        _chatHistory.Add(("user", text));

        _aiBusy = true;
        _aiCts = new CancellationTokenSource();
        AiStatusText.Text = "正在思考…";
        UpdateAiLockState();

        try
        {
            var messages = new List<(string Role, string Content)> { ("system", config.SystemPrompt) };
            messages.AddRange(_chatHistory.TakeLast(12));

            var reply = await AiService.ChatAsync(config, messages, _aiCts.Token);

            AppendMessage("AI", string.IsNullOrWhiteSpace(reply.Content) ? "（返回内容为空）" : reply.Content, true);
            _chatHistory.Add(("assistant", reply.Content));

            AiGuard.Record(_ctx.Plugin.Settings, reply.Tokens);
            _ctx.Plugin.SaveSettings();
        }
        catch (OperationCanceledException) when (_aiCts?.IsCancellationRequested == true)
        {
            AppendMessage("AI", "（已停止）", true);

            // 这一轮没有回答，别把孤立的提问留在上下文里
            if (_chatHistory.Count > 0 && _chatHistory[^1].Role == "user")
            {
                _chatHistory.RemoveAt(_chatHistory.Count - 1);
            }

            _ctx.SetStatus("已停止生成");
        }
        catch (Exception ex)
        {
            // 0.10.10.0：气泡文案保持友好，同时带上异常类型 / 网络层信息，
            // 方便用户把「为什么失败」原样反馈出来（接口地址与 Key 不落进气泡）。
            AppendMessage("AI", DescribeAiError(ex), true);
        }
        finally
        {
            _aiCts?.Dispose();
            _aiCts = null;
            _aiBusy = false;
            UpdateAiStatus();
            UpdateAiLockState();

            if (_ctx.GetStatus() != "已停止生成")
            {
                _ctx.SetStatus(AiGuard.DescribeUsage(_ctx.Plugin.Settings));
            }
        }
    }

    /// <summary>
    /// 把请求异常翻译成可读的一句话。0.10.10.0 新增：以前只显示 <c>ex.Message</c>，
    /// 网络层 / 解析层的失败很难定位；现在区分常见类型，保留内部细节但不泄露 Key。
    /// </summary>
    private static string DescribeAiError(Exception ex) => ex switch
    {
        // AiService / AiIslandBridge 主动抛出的业务错误：已经带上了 HTTP 状态码或失败原因
        InvalidOperationException => $"出错了：{ex.Message}",
        // HTTP 超时（未主动取消时由 HttpClient.Timeout 触发）
        TaskCanceledException => "出错：请求超时（60 秒）。检查网络，或在「接口地址」确认服务可达。",
        System.Net.Http.HttpRequestException http =>
            $"出错：网络请求失败（{http.HttpRequestError}）— {http.Message}",
        System.Text.Json.JsonException =>
            "出错：接口返回的内容不是有效 JSON。确认接口地址指向 OpenAI 兼容的 /chat/completions。",
        _ => $"出错（{ex.GetType().Name}）：{ex.Message}"
    };

    private void AppendMessage(string who, string text, bool isAi)
    {
        _welcomeShown = true;

        var textBlock = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        if (isAi && _ctx.Plugin.Settings.Ai.RenderMarkdown)
        {
            // 0.10.6-dev：AI 回复按轻量 Markdown 渲染（加粗 / 斜体 / 行内代码 / 标题 / 列表 /
            // 代码块），气泡底色、前景等强调样式保持原样；可在 AI 设置里切回普通文本。
            var foreground = _ctx.GetBrush("SidebarForegroundBrush");
            textBlock.Foreground = foreground;
            BuildMarkdownInlines(textBlock, text, foreground);
        }
        else
        {
            // 用户消息 / 关闭渲染时的 AI 回复：普通文本原样显示
            textBlock.Text = text;
            if (!isAi)
            {
                textBlock.Foreground = Brushes.White;
            }
        }

        var bubble = new Border
        {
            Background = isAi ? AiBubbleBrush : UserBubbleBrush,
            CornerRadius = new Avalonia.CornerRadius(10),
            Padding = new Avalonia.Thickness(9, 6, 9, 6),
            MaxWidth = 230,
            HorizontalAlignment = isAi ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Child = textBlock
        };

        AiChatPanel.Children.Add(bubble);
        AiChatScroll.ScrollToEnd();
    }

    #region AI 回复的轻量 Markdown 渲染

    // 不引第三方 Markdown 库：教室场景高频的语法就这几样，正则一次扫描按组分发，
    // 其余文本原样显示。解析失败不可能抛异常——正则全程只读。
    private static readonly Regex InlinePattern =
        new(@"\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*\s][^*]*?)\*|`(?<code>[^`]+)`",
            RegexOptions.Compiled);

    private static void BuildMarkdownInlines(TextBlock target, string text, IBrush foreground)
    {
        // Avalonia 的 TextBlock.Inlines 标注可空：统一取局部变量并按需创建，消除 CS8602
        var inlines = target.Inlines ??= new InlineCollection();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var inCodeBlock = false;
        var codeBuffer = new List<string>();

        foreach (var raw in lines)
        {
            if (inCodeBlock)
            {
                if (raw.TrimStart().StartsWith("```"))
                {
                    FlushCodeBlock(target, codeBuffer);
                    inCodeBlock = false;
                }
                else
                {
                    codeBuffer.Add(raw);
                }

                continue;
            }

            var trimmed = raw.TrimStart();
            if (trimmed.StartsWith("```"))
            {
                inCodeBlock = true;
                continue;
            }

            if (inlines.Count > 0)
            {
                inlines.Add(new LineBreak());
            }

            // 标题：# ~ ####，加粗并按级别放大字号
            var headerLevel = 0;
            while (headerLevel < trimmed.Length && trimmed[headerLevel] == '#')
            {
                headerLevel++;
            }

            if (headerLevel is >= 1 and <= 4 && headerLevel < trimmed.Length && trimmed[headerLevel] == ' ')
            {
                AppendStyledRuns(target, trimmed[(headerLevel + 1)..], foreground,
                    bold: true, fontSize: headerLevel switch { 1 => 15, 2 => 14, _ => 13 });
                continue;
            }

            // 无序列表
            if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ") || trimmed.StartsWith("• "))
            {
                inlines.Add(new Run("•  ") { Foreground = foreground });
                AppendStyledRuns(target, trimmed[2..], foreground);
                continue;
            }

            // 有序列表：1. / 1、 / 1)
            var ordered = Regex.Match(trimmed, @"^(\d{1,2})[.、)]\s*");
            if (ordered.Success)
            {
                inlines.Add(new Run(ordered.Groups[1].Value + ". ") { Foreground = foreground });
                AppendStyledRuns(target, trimmed[ordered.Length..], foreground);
                continue;
            }

            AppendStyledRuns(target, raw, foreground);
        }

        // 未闭合的 ``` 代码块兜底：有多少渲染多少
        if (inCodeBlock)
        {
            FlushCodeBlock(target, codeBuffer);
        }
    }

    private static void FlushCodeBlock(TextBlock target, List<string> buffer)
    {
        if (buffer.Count == 0)
        {
            return;
        }

        var inlines = target.Inlines ??= new InlineCollection();
        if (inlines.Count > 0)
        {
            inlines.Add(new LineBreak());
        }

        inlines.Add(new Run(string.Join('\n', buffer))
        {
            FontFamily = new FontFamily("Consolas, Courier New"),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#FF9CD3F5"))
        });
    }

    private static void AppendStyledRuns(TextBlock target, string text, IBrush foreground,
        bool bold = false, double? fontSize = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var inlines = target.Inlines ??= new InlineCollection();
        var last = 0;
        // Matches 返回非泛型集合，直接 foreach 会得到 object?，显式 Cast 消除可空告警
        foreach (Match match in InlinePattern.Matches(text).Cast<Match>())
        {
            if (match.Index > last)
            {
                inlines.Add(MakeRun(text[last..match.Index], foreground, bold, fontSize));
            }

            if (match.Groups["bold"].Success)
            {
                inlines.Add(MakeRun(match.Groups["bold"].Value, foreground, true, fontSize));
            }
            else if (match.Groups["italic"].Success)
            {
                var run = MakeRun(match.Groups["italic"].Value, foreground, bold, fontSize);
                run.FontStyle = FontStyle.Italic;
                inlines.Add(run);
            }
            else if (match.Groups["code"].Success)
            {
                var codeRun = new Run(match.Groups["code"].Value)
                {
                    FontFamily = new FontFamily("Consolas, Courier New"),
                    Foreground = new SolidColorBrush(Color.Parse("#FF9CD3F5"))
                };
                if (fontSize is { } size)
                {
                    codeRun.FontSize = size; // 标题段里的行内代码跟随标题字号
                }

                inlines.Add(codeRun);
            }

            last = match.Index + match.Length;
        }

        if (last < text.Length)
        {
            inlines.Add(MakeRun(text[last..], foreground, bold, fontSize));
        }
    }

    private static Run MakeRun(string value, IBrush foreground, bool bold, double? fontSize)
    {
        var run = new Run(value)
        {
            Foreground = foreground,
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal
        };
        if (fontSize is { } size)
        {
            run.FontSize = size;
        }

        return run;
    }

    #endregion

    private void ShowWelcomeMessage()
    {
        if (_welcomeShown)
        {
            return;
        }

        _welcomeShown = true;
        AppendMessage("AI",
            "在「设置」里填接口和 Key，或者勾上跟随 AIIsland。还可以改提示词、限额、加 PIN。",
            true);
    }

    #endregion
}
