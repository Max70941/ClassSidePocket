using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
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
    private IBrush UserBubbleBrush => _ctx.GetBrush("AccentBrush");
    private IBrush AiBubbleBrush => _ctx.GetBrush("CardBrush");

    private readonly CardContext _ctx;
    private readonly List<(string Role, string Content)> _chatHistory = new();
    private bool _aiBusy;

    /// <summary>AI 卡字号 = 窗口级资源 × FontScale（0.12.0.2，BUGS-2026-12-12 #5）。</summary>
    private double AiFont(string key) =>
        Math.Round(_ctx.GetFontSize(key) * Math.Clamp(_ctx.Plugin.Settings.Ai.FontScale, 0.85, 1.35), 1);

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

    /// <summary>0.11.0.0-dev.1：角标让给 PockAi，传统卡不再标「尝鲜demo」。</summary>
    public string Subtitle => "";

    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Ai;

    /// <summary>
    /// PockAi 完全接管（AIIsland 2.0+ / 开关开 / 数据源为 AIIsland API）时隐藏，
    /// 让菜单里只剩 PockAi 问答（0.11.0.0-dev.1 的「替换」语义）。
    /// </summary>
    bool ICard.IsHidden => PockAiGate.ReplacesLegacy(_ctx.Plugin.Settings);

    bool ICard.PreferCompact => false;
    Control ICard.Content => this;

    public string? StatusHint => null;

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
        ChatStart.Show(AiChatPanel, AiInputBox, AiChatScroll, "选择一个开头，或直接提问");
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
        var island = AiIslandBridge.Current;
        UsageDetails.Text = AiGuard.DescribeUsage(_ctx.Plugin.Settings);
        ConnectionDetails.Text = config.EffectiveBackend switch
        {
            AiBackend.FollowConfig => "跟随 AIIsland 配置",
            AiBackend.AiIslandApi => island.Usable ? $"AIIsland · v{island.VersionText}" : "AIIsland 不可用",
            _ => string.IsNullOrWhiteSpace(config.ApiKey) ? "请在问答设置中配置 API Key" : config.Model
        };
        if (!_aiBusy)
            AiStatusText.Text = ConnectionDetails.Text;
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

        LockScroll.IsVisible = AiLockPanel.IsVisible = locked;
        AiChatScroll.IsVisible = !locked;

        InputSection.IsVisible = !locked || _aiBusy;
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

    // 0.11.0.0-dev.1：设置表单抽到 AiSettingsSheet，传统卡与 PockAi 卡共用一份。
    private void OpenAiSettings()
        => AiSettingsSheet.Open(_ctx, () =>
        {
            UpdateAiStatus();
            UpdateAiLockState();
        });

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
        ChatStart.Dismiss(AiChatPanel);

        var textBlock = new TextBlock
        {
            FontSize = AiFont("SidebarFontNormal"),
            Foreground = _ctx.GetBrush("SidebarForegroundBrush"),
            TextWrapping = TextWrapping.Wrap
        };
        if (isAi && _ctx.Plugin.Settings.Ai.RenderMarkdown)
        {
            // 0.10.6-dev：AI 回复按轻量 Markdown 渲染（加粗 / 斜体 / 行内代码 / 标题 / 列表 /
            // 代码块），气泡底色、前景等强调样式保持原样；可在 AI 设置里切回普通文本。
            var foreground = _ctx.GetBrush("SidebarForegroundBrush");
            textBlock.Foreground = foreground;
            AiMarkdown.Build(textBlock, text, foreground, AiFont("SidebarFontSmall"));
        }
        else
        {
            // 用户消息 / 关闭渲染时的 AI 回复：普通文本原样显示
            textBlock.Text = text;
            if (!isAi)
            {
                textBlock.Foreground = _ctx.GetBrush("OnAccentBrush");
            }
        }

        var bubble = new Border
        {
            Background = isAi ? AiBubbleBrush : UserBubbleBrush,
            CornerRadius = new Avalonia.CornerRadius(10),
            Padding = new Avalonia.Thickness(12, 9),
            MaxWidth = 560,
            HorizontalAlignment = isAi ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Child = textBlock
        };

        AiChatPanel.Children.Add(bubble);
        AiChatScroll.ScrollToEnd();
    }





    #endregion
}
