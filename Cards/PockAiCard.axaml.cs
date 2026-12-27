using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Ai;

namespace ClassSidePocket.Cards;

/// <summary>
/// PockAi 问答卡（0.11.0.0-dev.1）：AIIsland 2.0+ 深度联动的第二种 AI 形态。
/// </summary>
/// <remarks>
/// 「隐藏卡」设计：默认不在卡片菜单出现。三个条件同时满足才替换传统 AI 问答卡——
/// ① AIIsland ≥ 2.0.0.0；② 设置开关打开；③ 数据源 = 直连 AIIsland 公开 API。
/// 仅满足 ①② 时菜单可见但锁定（提示切数据源）。
/// <para>
/// 功能分层：思考过程 / 思考计时 / 流式 走公开层 <c>ChatStreamAsync</c>（2.1 alpha+，
/// 2.0.0.0 正式版自动降级为一次性问答）；图片走 <c>ChatWithImageAsync</c>（同上）；
/// 语音输入（CSP 录音 + AIIsland 本地转写）0.11.0.1 起走增强接口 <c>RecognizeSpeechAsync</c>；
/// Agent 任务（文本 / 文件路径 / 截图投递、工具与审批事件流）0.11.0.2 起走
/// <c>RunAgentAsync</c>（同为 internal，运行时反射）。审批只能感知与引导（接口无代答口），
/// AskUser 选项回传仍等 AIIsland 后续接口。
/// </para>
/// </remarks>
public partial class PockAiCard : UserControl, ICard
{
    private IBrush UserBubbleBrush => _ctx.GetBrush("AccentBrush");
    private IBrush AiBubbleBrush => _ctx.GetBrush("CardBrush");
    private IBrush ThinkBrush => _ctx.GetBrush("SidebarHoverBrush");

    /// <summary>拖入文本文件的大小上限（字节）：防止大文件把输入框 / 上下文撑爆。</summary>
    private const long MaxTextFileBytes = 256 * 1024;

    /// <summary>图片附件大小上限（字节）：与 AIIsland 公开 API 的 20MB 上限对齐。</summary>
    private const long MaxImageBytes = 20 * 1024 * 1024;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".log", ".xml", ".yml", ".yaml",
        ".cs", ".py", ".js", ".ts", ".html", ".css", ".ini", ".cfg", ".toml",
        ".bat", ".ps1", ".java", ".cpp", ".c", ".h", ".sh"
    };

    private readonly CardContext _ctx;
    private readonly List<(string Role, string Content)> _chatHistory = new();

    private bool _busy;
    private bool _scaled;

    /// <summary>
    /// AI 卡字号 = 窗口级资源 × FontScale（0.12.0.2，BUGS-2026-12-12 #5）；放大态再 ×1.1。
    /// 只影响本卡——时间 / 通知 / 课表卡走窗口级字号，不受牵连。
    /// </summary>
    private double AiFont(string key) => Math.Round(_ctx.GetFontSize(key) * AiFontScale, 1);

    private double AiFontScale =>
        Math.Clamp(_ctx.Plugin.Settings.Ai.FontScale, 0.85, 1.35) * (_scaled ? 1.1 : 1.0);

    /// <summary>正在进行的请求，用来实现「停止」。</summary>
    private CancellationTokenSource? _aiCts;

    /// <summary>待随下一条消息发送的图片（拖入 / 截屏）。</summary>
    private byte[]? _attachedImage;
    private string _attachedImageMime = "image/png";
    private string _attachedImageLabel = "";

    /// <summary>Agent 模式下随任务投递的本机文件绝对路径（0.11.0.2-dev1，最多 5 个）。</summary>
    private readonly List<string> _attachedFiles = new();

    /// <summary>Agent 任务模式：发送走增强接口 RunAgentAsync（0.11.0.2-dev1）。</summary>
    private bool _agentMode;

    /// <summary>当前待回答的 AskUser / 审批请求（接口未公开时由未来版本填充）。</summary>
    private AskPrompt? _ask;

    /// <summary>
    /// 最近一次用户手动输入（0.11.0.3-dev1）。AskUser 续接时用它当「原始请求」，
    /// 避免把续接消息本身再套一层。
    /// </summary>
    private string _lastUserInput = "";

    /// <summary>录音器：开始录音时创建，停止后释放（0.11.0.1-dev.1）。</summary>
    private WavRecorder? _recorder;

    /// <summary>录音计时器：200ms 刷新状态行，到 60 秒自动截停。</summary>
    private DispatcherTimer? _recordTimer;

    private DateTime _recordStartedAt;
    private bool _recording;
    private bool _transcribing;

    /// <summary>录音中按钮的红色底色。</summary>
    private static readonly IBrush RecordingBrush = new SolidColorBrush(Color.Parse("#FFD13438"));

    public PockAiCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();
        SizeChanged += (_, _) => UpdateRuntime();

        // 拖文件上传（0.11.0.0-dev.1）：对话区整体接收，进入时盖磨砂层
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);

        UpdateToolVisibility();
        UpdateAiStatus();
    }

    public string Id => "pockai";

    /// <summary>新卡没有 0.9.x 的 Mode 编号。</summary>
    public int LegacyIndex => -1;

    public string Title => "PockAi 问答";

    public string Subtitle => "AIIsland · 问答与任务";

    /// <summary>隐藏条件：版本不够或设置开关没开时彻底隐身。</summary>
    bool ICard.IsHidden => !PockAiGate.VisibleInMenu(_ctx.Plugin.Settings);

    /// <summary>可选条件：三个条件全部满足。</summary>
    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Ai && PockAiGate.Active(_ctx.Plugin.Settings);

    /// <summary>锁定时给用户一个能操作的提示（区别于「请在主设置内开启」）。
    /// 仅在总开关开但 PockAi 未激活（数据源不对）时提示；已激活的卡不挂提示。</summary>
    string? ICard.LockedHint =>
        _ctx.Plugin.Settings.Features.Ai && !PockAiGate.Active(_ctx.Plugin.Settings)
            ? PockAiGate.LockedHint
            : null;

    bool ICard.PreferCompact => false;

    Control ICard.Content => this;

    public string? StatusHint => null;

    #region 生命周期

    public void OnActivated()
    {
        _active = true;
        ReadModel();
        // 打开时补一次只读探测：用户可能刚装 / 刚升级 AIIsland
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
        UpdateToolVisibility();
        ShowStart();
    }

    public void OnDeactivated()
    {
        _active = false;
        StopSync();
        // 切卡自动回原尺寸：窗口会负责还原，这里只同步按钮状态
        if (_scaled)
        {
            _scaled = false;
            UpdateExpandIcon();
        }

        // 切走卡片时放弃正在进行的录音（不转写）
        CancelRecording();
    }

    public void OnTick()
    {
        UpdateAiLockState();
        if (_active && !_restricted && !_busy) ReadModel();
    }

    public void OnAnimationTick(double speed)
    {
    }

    public void ReloadSettings()
    {
        UpdateAiStatus();
        UpdateAiLockState();
        UpdateToolVisibility();
    }

    public void OnShutdown()
    {
        _active = false;
        StopSync();
        CancelRecording();
        _aiCts?.Cancel();
        _aiCts?.Dispose();
        _aiCts = null;
    }

    #endregion

    #region 状态行 / 工具按钮

    private void UpdateAiStatus()
    {
        var island = AiIslandBridge.Current;
        ConnectionDetails.Text = $"AIIsland · {island.Summary}";
        UsageDetails.Text = AiGuard.DescribeUsage(_ctx.Plugin.Settings);
        UpdateRuntime();
    }

    /// <summary>按设置显示 / 隐藏输入框左侧的截屏、Agent、语音按钮。</summary>
    private void UpdateToolVisibility()
    {
        var pock = _ctx.Plugin.Settings.Ai.PockAi;
        ScreenshotButton.IsVisible = pock.ShowScreenshotButton;
        VoiceButton.IsVisible = pock.ShowVoiceButton;
        AgentButton.IsVisible = pock.ShowAgentButton;
        SessionsButton.IsVisible = pock.ShowAgentButton;
        InputTools.IsVisible = true;

        // 设置里关掉 Agent 按钮时自动退出 Agent 模式，避免「看不见却还在用」
        if (!pock.ShowAgentButton && _agentMode && !_busy) ChangeAgentMode(false);
    }

    // ============ Agent 模式（0.11.0.2-dev1）============

    private void Agent_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!CanManage) return;
        if (_attachedFiles.Count > 0 || _attachedImage != null)
        {
            _ctx.SetStatus("请先发送或移除附件");
            return;
        }
        ChangeAgentMode(!_agentMode);
        _ctx.SetStatus(_agentMode
            ? (AiIslandBridge.EnhancedApiAvailable
                ? ""
                : "Agent 模式需要 AIIsland 2.1.0-alpha.10+（增强接口暂不可用）")
            : "已回到普通问答");
    }

    private void UpdateAgentButtonState()
    {
        DropHintText.Text = _agentMode ? "最多添加 5 个文件，随下一条任务发送" : "文本文件会读入输入框，图片随下一条消息发送";
        ToolTip.SetTip(UploadButton, _agentMode ? "添加文件 · 支持多选" : "添加图片或文本，PDF 和 Office 文档请用 Agent");
        if (_agentMode)
        {
            AgentButton.Background = _ctx.GetBrush("AccentBrush");
            AgentButton.Foreground = _ctx.GetBrush("OnAccentBrush");
            AgentIcon.Foreground = _ctx.GetBrush("OnAccentBrush");   // PathIcon 不继承按钮前景色，单独设
            AiInputBox.Watermark = "交给 Agent 执行什么任务？";
            ToolTip.SetTip(AgentButton, "Agent 模式已开启（点按关闭）");
        }
        else
        {
            AgentButton.ClearValue(TemplatedControl.BackgroundProperty);
            AgentButton.ClearValue(TemplatedControl.ForegroundProperty);
            AgentIcon.ClearValue(PathIcon.ForegroundProperty);
            AiInputBox.Watermark = "问点什么…";
            ToolTip.SetTip(AgentButton, "Agent 任务模式：把任务交给岛上助手执行（点按切换）");
        }
    }

    private void ToggleAiConfig_OnClick(object? sender, RoutedEventArgs e)
        => AiSettingsSheet.Open(_ctx, () =>
        {
            UpdateAiStatus();
            UpdateAiLockState();
            UpdateToolVisibility();
        });

    #endregion

    #region 放大

    private void Expand_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_ctx.RequestCardScale is not { } request)
        {
            return;
        }

        var target = !_scaled;
        if (!request(this, target))
        {
            return;
        }

        _scaled = target;
        UpdateExpandIcon();
    }

    private void UpdateExpandIcon()
    {
        ExpandIcon.Data = Geometry.Parse(_scaled
            ? "M1 6H6V1M10 1V6H15M15 10H10V15M6 15V10H1"
            : "M1 6V1H6M10 1H15V6M15 10V15H10M6 15H1V10");
        ToolTip.SetTip(ExpandButton, _scaled
            ? "还原窗口（切卡也会自动还原）"
            : "放大窗口（再点还原，切卡自动还原）");
    }

    #endregion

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

        InputSection.IsVisible = !locked || _busy;
        AiInputBox.IsEnabled = !locked && !Managing;
        ConnectionButton.IsEnabled = !locked;
        AiSendButton.IsEnabled = !Managing;
        AiSendButton.IsVisible = !locked && !_busy;
        AiStopButton.IsVisible = _busy;
        if (locked && !_restricted) { StopSync(); ConnectionButton.Flyout?.Hide(); }
        _restricted = locked;
        RuntimeBar.IsVisible = !locked;
        SessionText.IsVisible = _agentMode && !locked && Bounds.Height >= 295;
        SessionsButton.IsEnabled = WorkspaceButton.IsEnabled = EffortButton.IsEnabled =
            AgentButton.IsEnabled = UploadButton.IsEnabled = CanManage;
        if (_active && _agentMode && !locked && !_syncAttempted && !_busy && _ctx.Sheets?.IsOpen != true) _ = ListenAsync();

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
        _ctx.SetStatus(settings.Ai.UnlockMinutes > 0
            ? $"已解锁，{settings.Ai.UnlockMinutes} 分钟内有效"
            : "已解锁，本次运行内有效");
    }

    #endregion

    #region 发送与流式接收

    private async void AiSend_OnClick(object? sender, RoutedEventArgs e) => await SendAsync();

    private async void AiInput_OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Enter 发送，Shift+Enter 换行
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            await SendAsync();
        }
    }

    private void AiStop_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            return;
        }

        _aiCts?.Cancel();
        _ctx.SetStatus("正在停止…");
    }

    /// <param name="overrideText">
    /// 非空时用它代替输入框内容发送（AskUser 的续接消息走这里：消息是自包含的，
    /// 但气泡上只显示用户选的那一项）。
    /// </param>
    /// <param name="bubbleText">用户气泡显示的文字；为空时按常规拼接。</param>
    private async Task SendAsync(string? overrideText = null, string? bubbleText = null)
    {
        if (_busy || Managing)
        {
            return;
        }

        // 用户绕开选项、直接输入新问题时，旧的澄清覆盖层作废；
        // 审批不能清——它代表任务真的还在等。
        if (_ask is { IsApproval: false })
        {
            ClearAskPrompt();
        }

        var config = _ctx.Plugin.Settings.Ai;

        // 锁定状态下不允许发消息（防止绕过 PIN 直接调用）
        if (AiGuard.AiNeedsUnlock(config) && !AiUnlockSession.IsUnlocked)
        {
            UpdateAiLockState();
            _ctx.SetStatus("请先解锁 PockAi 问答");
            return;
        }

        // PockAi 只走 AIIsland API 轨（隐藏卡的启用条件之一）
        if (!PockAiGate.ApiSelected(_ctx.Plugin.Settings))
        {
            _ctx.SetStatus(PockAiGate.LockedHint);
            AiSettingsSheet.Open(_ctx, () => { });
            return;
        }

        var island = AiIslandBridge.Current;
        if (!island.Usable)
        {
            _ctx.SetStatus($"AIIsland 不可用：{island.Summary}");
            return;
        }

        var text = (overrideText ?? AiInputBox.Text)?.Trim() ?? "";
        var image = _attachedImage;
        if (string.IsNullOrWhiteSpace(text) && image is null && _attachedFiles.Count == 0)
        {
            return;
        }

        // Agent 模式前置检查（0.11.0.2-dev1）
        if (_agentMode)
        {
            if (!AiIslandBridge.EnhancedApiAvailable)
            {
                _ctx.SetStatus("Agent 模式不可用：需要 AIIsland 2.1.0-alpha.10+（增强接口）");
                return;
            }

            if (image is not null && _attachedImageMime != "image/png")
            {
                _ctx.SetStatus("Agent 任务只支持 PNG 截图：请移除图片，或用截屏按钮重新截图");
                return;
            }
        }

        // 超额度就不发出去
        var estimated = AiService.EstimateTokens(text)
                        + (_agentMode ? 0 : _chatHistory.TakeLast(12).Sum(m => AiService.EstimateTokens(m.Content)))
                        + 80;

        if (!AiGuard.CanSend(_ctx.Plugin.Settings, estimated, out var reason))
        {
            AppendError(reason);
            _ctx.SetStatus("已达用量上限");
            return;
        }

        var userText = string.IsNullOrWhiteSpace(text)
            ? (image is not null ? "请描述这张图片。" : "请处理这些文件。")
            : text;
        var attachmentNote = "";
        if (image is not null)
        {
            attachmentNote += $"\n[图片：{_attachedImageLabel}]";
        }

        if (_attachedFiles.Count > 0)
        {
            attachmentNote += $"\n[文件：{string.Join("、", _attachedFiles.Select(Path.GetFileName))}]";
        }

        if (overrideText is null)
        {
            AiInputBox.Text = "";
        }

        AppendUserBubble(bubbleText ?? (userText + attachmentNote));
        if (!_agentMode) _chatHistory.Add(("user", userText));

        if (overrideText is null)
        {
            _lastUserInput = userText;
        }

        var imageData = image;
        var imageMime = _attachedImageMime;
        var agentFiles = _attachedFiles.ToList();
        ClearAttachment();

        _runningLevel = Level;
        _busy = true;
        _aiCts = new CancellationTokenSource();
        UpdateAiLockState();
        PockAiStatusText.Text = _model ?? "正在思考…";

        var stopwatch = Stopwatch.StartNew();
        var bubble = AppendAiBubble();
        var request = _aiCts;
        void Dispatch(Action render) => Dispatcher.UIThread.Post(() =>
        {
            if (_aiCts == request && !request.IsCancellationRequested) render();
        });

        try
        {
            // Agent 分支（0.11.0.2-dev1）：任务交给岛上助手执行，进度事件实时映射到气泡
            if (_agentMode)
            {
                var agentReply = await AiIslandBridge.RunAgentAsync(
                    userText,
                    agentFiles,
                    imageData is { } png && imageMime == "image/png" ? png : null,
                    update => Dispatch(() => ApplyAgentUpdate(bubble, update, stopwatch)),
                    request.Token, config.PockAi.ReasoningLevel);

                if (agentReply.Success)
                {
                    bubble.CompleteAgent(agentReply, stopwatch.Elapsed.TotalSeconds, _ctx.Plugin.Settings.Ai.RenderMarkdown);
                    bubble.AddSavedFiles(agentReply.SavedFiles);
                    RecordAndSave(agentReply.Content,
                        AiService.EstimateTokens(userText) + AiService.EstimateTokens(agentReply.Content));
                }
                else
                {
                    bubble.MarkError(AiIslandBridge.ExplainAgentStatus(agentReply.Status, agentReply.Error));
                }

                return;
            }

            // 系统提示：开启 AskUser 时在末尾追加澄清协议（不覆盖用户自己的提示词）
            var systemPrompt = _ctx.Plugin.Settings.Ai.PockAi.EnableAskUser
                ? AiAskParser.AppendProtocol(config.SystemPrompt)
                : config.SystemPrompt;
            var messages = new List<(string Role, string Content)> { ("system", systemPrompt) };
            messages.AddRange(_chatHistory.TakeLast(12));

            AiReply reply;
            if (imageData is not null)
            {
                // 优先图文流式，缺少该方法时回退到单次图片请求。
                reply = await AiService.ChatWithImageAsync(
                    config, config.SystemPrompt, userText, imageData, imageMime, request.Token,
                    progress => Dispatch(() => bubble.ApplyProgress(progress, stopwatch)));

                bubble.SetThinking(reply.Reasoning, stopwatch.Elapsed.TotalSeconds);
                bubble.SetContent(reply.Content, _ctx.Plugin.Settings.Ai.RenderMarkdown);
            }
            else
            {
                // 流式：思考过程 + 正文增量。
                // AskUser（0.11.0.3-dev1）：正文里的 <ask> 块在显示前剥离，闭合后渲染成选项。
                var askEnabled = _ctx.Plugin.Settings.Ai.PockAi.EnableAskUser;
                AiAskRequest? ask = null;

                reply = await AiService.ChatStreamAsync(config, messages, progress =>
                {
                    var shown = progress;
                    if (askEnabled)
                    {
                        var parsed = AiAskParser.Parse(progress.Content);
                        if (parsed.Ask is { } found)
                        {
                            ask = found;
                        }

                        // 块还没闭合时 Visible 会短一截：只显示已经确定能显示的部分，
                        // 不让半截 JSON 闪进气泡。
                        if (!string.Equals(parsed.Visible, progress.Content, StringComparison.Ordinal))
                        {
                            shown = progress with { Content = parsed.Visible };
                        }
                    }

                    Dispatch(() => bubble.ApplyProgress(shown, stopwatch));
                }, _aiCts.Token);

                if (askEnabled)
                {
                    // 收尾再解析一次：未闭合的块按正文处理，避免吞掉模型的半段回答。
                    var final = AiAskParser.Parse(reply.Content, final: true);
                    if (final.Ask is { } last)
                    {
                        ask = last;
                    }

                    if (!string.Equals(final.Visible, reply.Content, StringComparison.Ordinal))
                    {
                        reply = reply with { Content = final.Visible };
                        bubble.ApplyProgress(new AiStreamProgress(final.Visible, reply.Reasoning), stopwatch);
                    }
                }

                bubble.Complete(reply, stopwatch.Elapsed.TotalSeconds, _ctx.Plugin.Settings.Ai.RenderMarkdown);

                if (ask is not null)
                {
                    ShowClarification(ask);
                }
            }

            RecordAndSave(reply.Content, reply.Tokens);
        }
        catch (OperationCanceledException) when (_aiCts?.IsCancellationRequested == true)
        {
            bubble.MarkStopped();
            _ctx.SetStatus("已停止生成");

            // 这一轮没有回答，别把孤立的提问留在上下文里
            if (!_agentMode && _chatHistory.Count > 0 && _chatHistory[^1].Role == "user")
            {
                _chatHistory.RemoveAt(_chatHistory.Count - 1);
            }
        }
        catch (Exception ex)
        {
            bubble.MarkError(DescribeAiError(ex));
        }
        finally
        {
            if (_ask is { IsApproval: true } or { QuestionId: not null }) ClearAskPrompt();
            _aiCts?.Dispose();
            _aiCts = null;
            _busy = false;
            _runningLevel = null;
            UpdateToolVisibility();
            UpdateAiStatus();
            UpdateAiLockState();
        }
    }

    /// <summary>把请求异常翻译成可读的一句话（与旧卡同口径）。</summary>
    private static string DescribeAiError(Exception ex) => ex switch
    {
        InvalidOperationException => $"出错了：{ex.Message}",
        TaskCanceledException => "出错：请求超时（180 秒）。检查网络，或确认 AIIsland 可用。",
        System.Net.Http.HttpRequestException http =>
            $"出错：网络请求失败（{http.HttpRequestError}）— {http.Message}",
        System.Text.Json.JsonException =>
            "出错：接口返回的内容不是有效 JSON。",
        _ => $"出错（{ex.GetType().Name}）：{ex.Message}"
    };

    /// <summary>一轮成功对话后记历史 / 计量 / 落盘（普通问答与 Agent 共用，0.11.0.2-dev1 抽出）。</summary>
    private void RecordAndSave(string assistantContent, int tokens)
    {
        if (!_agentMode) _chatHistory.Add(("assistant", assistantContent));
        AiGuard.Record(_ctx.Plugin.Settings, tokens);
        _ctx.Plugin.SaveSettings();
    }

    /// <summary>
    /// 把增强接口的 Agent 进度事件映射到气泡 / 审批覆盖层（0.11.0.2-dev1）。
    /// 事件在 AIIsland 的回调线程上到达，调用方已切回 UI 线程。
    /// </summary>
    private void ApplyAgentUpdate(AiBubble bubble, AiAgentUpdate update, Stopwatch stopwatch)
    {
        switch (update.Kind)
        {
            case "ReasoningDelta":
                bubble.AppendReasoning(update.Text, stopwatch);
                break;

            case "AnswerSnapshot":
                bubble.SetSnapshot(update.Text, stopwatch);
                break;

            case "ToolStarted":
                bubble.ToolStarted(update.ToolCallId, update.ToolName, update.ToolTarget);
                break;

            case "ToolFinished":
                bubble.ToolFinished(update.ToolCallId, update.ToolName, update.ToolOutcome);
                break;

            case "QuestionAsked" when update.Question is { } q:
                ShowAskPrompt(new AskPrompt
                {
                    Title = "Agent 追问", QuestionId = q.Id, Question = q.Text,
                    Action = q.NextStep, Options = q.Options
                });
                break;
            case "QuestionResolved" when update.Question is { } done:
                if (_ask?.QuestionId == done.Id) ClearAskPrompt();
                break;

            case "WaitingForApproval":
                ShowAgentApproval(update.ApprovalSource);
                break;

            case "ApprovalResolved":
                if (_ask?.IsApproval == true) ClearAskPrompt();
                _ctx.SetStatus("授权已处理，任务继续");
                break;

            case "RuntimeSetup":
            case "ContextUpdate":
                var message = update.CompactionStatus switch
                {
                    "InProgress" => "正在整理上下文…",
                    "Completed" => $"上下文整理完成（本轮 {update.ContextCompactions} 次）",
                    "Failed" => "上下文整理未完成",
                    _ => update.Text
                };
                if (!string.IsNullOrWhiteSpace(message)) _ctx.SetStatus(message);

                break;
        }
    }

    /// <summary>
    /// 审批等待覆盖层：AIIsland 只通知「在等授权」，代答口不存在（见桥接层注释）。
    /// ApiDialog → 提示去它的弹框；Assistant → 给「去岛上助手确认」按钮。
    /// </summary>
    private void ShowAgentApproval(string? source)
    {
        var apiDialog = string.Equals(source, "ApiDialog", StringComparison.Ordinal);
        ShowAskPrompt(new AskPrompt
        {
            IsApproval = true,
            Title = "Agent 等待授权",
            ApprovalSource = apiDialog ? "ApiDialog" : "Assistant",
            Question = apiDialog
                ? "Agent 请求执行操作，请到 AIIsland 弹出的授权框里确认（允许本次 / 永久允许 / 拒绝）。"
                : "Agent 请求执行操作，授权需要在岛上助手里确认。",
            Options = Array.Empty<string>()
        });

        _ctx.SetStatus(apiDialog ? "Agent 等待授权：请在 AIIsland 弹框里确认" : "Agent 等待授权：请到岛上助手确认");
    }

    /// <summary>
    /// 澄清型 AskUser（0.11.0.3-dev1）：模型在正文里用 &lt;ask&gt; 提出选择和说明，
    /// 覆盖层只显示 AI 解析后的人话（问题 + 选项 + 一句「选完后」），不显示原始 JSON。
    /// </summary>
    /// <remarks>
    /// 这只处理「缺信息、问用户」的场景。审批（要不要执行、执行什么）走
    /// <see cref="ShowAgentApproval"/>，两者视觉可以一样，但语义不同：
    /// 审批是任务真的在等，澄清是这一轮已经答完、等用户补充。
    /// </remarks>
    private void ShowClarification(AiAskRequest ask)
    {
        var original = _lastUserInput;
        ShowAskPrompt(new AskPrompt
        {
            IsApproval = false,
            Title = "需要你补充",
            Question = ask.Question,
            Action = ask.Action,
            Options = ask.Options,
            OnAnswer = option => _ = SendFollowUpAsync(ask, original, option)
        });

        _ctx.SetStatus("等你回答 · 选一个选项，或直接在输入框继续");
    }

    /// <summary>
    /// 把用户的选择作为下一轮发出去。消息自包含（原请求 + 问题 + 选择），
    /// 因为 AIIsland 的 ChatStreamAsync 只收 system + 单条 user，不携带历史。
    /// </summary>
    private Task SendFollowUpAsync(AiAskRequest ask, string? original, string option)
    {
        var followUp = AiAskParser.BuildFollowUp(original, ask, option);
        return SendAsync(followUp, option);
    }

    /// <summary>用系统默认程序打开 Agent 保存的文件（0.11.0.2-dev1）。</summary>
    private static void OpenLocalFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // 文件被移动 / 没有关联程序：静默失败，tooltip 里有完整路径
        }
    }

    #endregion

    #region 消息渲染

    /// <summary>
    /// 一条 AI 消息的气泡：思考块（默认折叠）+ 正文。流式过程中反复更新。
    /// </summary>
    private sealed class AiBubble
    {
        public Border Root = null!;
        public Border ThinkPanel = null!;
        public TextBlock ThinkHeader = null!;
        public TextBlock ThinkBody = null!;
        public TextBlock ContentBlock = null!;

        /// <summary>Agent 工具调用行的容器（0.11.0.2-dev1，第一次 ToolStarted 时显示）。</summary>
        public StackPanel ToolPanel = null!;

        public string Reasoning = "";
        public string Content = "";
        public double ThinkSeconds;
        public bool Finished;

        /// <summary>Markdown 代码块字号（0.12.0.2，BUGS-2026-12-12 #5）：由外层按 FontScale 传入。</summary>
        public double CodeFontSize = 11;

        /// <summary>
        /// answering 首次进入只处理一次（0.12.0.2，BUGS-2026-12-26 Bug3）。
        /// 旧实现每个 answering 增量都清空思考文本并隐藏面板，而桥接此时输出的是「最新一两个字」，
        /// 叠加后表现为思考区原地重复单字的乱码；现在桥接保证全量、这里也不再清思考。
        /// </summary>
        private bool _answeringSeen;

        private readonly Action _scrollToEnd;
        private readonly IBrush _subtle;
        private readonly Dictionary<string, TextBlock> _toolLines = new();

        public AiBubble(Action scrollToEnd, IBrush subtle)
        {
            _scrollToEnd = scrollToEnd;
            _subtle = subtle;
        }

        /// <summary>流式增量：思考过程实时更新，首个正文到达时定格「已思考 N 秒」。</summary>
        public void ApplyProgress(AiStreamProgress progress, Stopwatch stopwatch)
        {
            // 0.12.0.2（BUGS-2026-12-26 Bug3）：answering 只在首次进入时重置正文缓冲；
            // 思考文本不再清空、不再隐藏面板——桥接层已保证输出全量累积文本。
            if (progress.Status == "answering" && !_answeringSeen)
            {
                _answeringSeen = true;
                ContentBlock.Text = Content = "";
                ThinkSeconds = 0;
            }
            if (progress.Status == "searching") ContentBlock.Text = "正在联网搜索…";
            if (!string.IsNullOrEmpty(progress.Reasoning))
            {
                Reasoning = progress.Reasoning;
                ThinkPanel.IsVisible = true;
                ThinkBody.Text = Reasoning;

                if (Content.Length == 0 && !_answeringSeen)
                {
                    ThinkHeader.Text = $"思考中… {stopwatch.Elapsed.TotalSeconds:0.0}s";
                }
            }

            if (!string.IsNullOrEmpty(progress.Content))
            {
                if (ThinkSeconds <= 0)
                {
                    ThinkSeconds = Math.Max(stopwatch.Elapsed.TotalSeconds, 0.1);
                    if (Reasoning.Length > 0)
                    {
                        ThinkHeader.Text = $"已思考 {ThinkSeconds:0.0}s · 点此展开";
                        // 正文开始后折叠思考正文（标题可点开），替代旧实现「answering 隐藏整个面板」。
                        ThinkBody.IsVisible = false;
                    }
                }

                Content = progress.Content;
                ContentBlock.Text = Content;
            }

            _scrollToEnd();
        }

        /// <summary>Agent 推理增量（0.11.0.2-dev1）：逐段追加，正文到达时定格耗时。</summary>
        public void AppendReasoning(string delta, Stopwatch stopwatch)
        {
            if (string.IsNullOrEmpty(delta))
            {
                return;
            }

            Reasoning += delta;
            ThinkPanel.IsVisible = true;
            ThinkBody.Text = Reasoning;

            if (Content.Length == 0)
            {
                ThinkHeader.Text = $"思考中… {stopwatch.Elapsed.TotalSeconds:0.0}s";
            }

            _scrollToEnd();
        }

        /// <summary>Agent 的 AnswerSnapshot 是「整段快照」而非增量：直接替换正文。</summary>
        public void SetSnapshot(string snapshot, Stopwatch stopwatch)
        {
            if (string.IsNullOrEmpty(snapshot))
            {
                return;
            }

            if (ThinkSeconds <= 0)
            {
                ThinkSeconds = Math.Max(stopwatch.Elapsed.TotalSeconds, 0.1);
                if (Reasoning.Length > 0)
                {
                    ThinkHeader.Text = $"已思考 {ThinkSeconds:0.0}s · 点此展开";
                }
            }

            Content = snapshot;
            ContentBlock.Text = snapshot;
            _scrollToEnd();
        }

        /// <summary>工具开始调用：加一行「正在…」，记下 callId 供 ToolFinished 配对。</summary>
        public void ToolStarted(string? callId, string? name, string? target)
        {
            ToolPanel.IsVisible = true;
            var line = new TextBlock
            {
                FontSize = 10,
                Opacity = 0.8,
                TextWrapping = TextWrapping.Wrap,
                Foreground = _subtle,
                Text = $"⚙ 正在{name ?? "调用工具"}{(string.IsNullOrWhiteSpace(target) ? "" : $"：{target}")}…"
            };
            ToolPanel.Children.Add(line);

            if (!string.IsNullOrEmpty(callId))
            {
                _toolLines[callId] = line;
            }

            _scrollToEnd();
        }

        /// <summary>工具结束：按 callId 把那一行改成结果标记（完成 / 拒绝 / 失败）。</summary>
        public void ToolFinished(string? callId, string? name, string? outcome)
        {
            var icon = outcome switch
            {
                "Completed" => "✓",
                "Declined" => "✕",
                "Failed" => "✗",
                _ => "·"
            };
            var tail = outcome switch
            {
                "Completed" => "完成",
                "Declined" => "已拒绝",
                "Failed" => "失败",
                _ => "结束"
            };
            var text = $"{icon} {name ?? "工具"} {tail}";

            if (!string.IsNullOrEmpty(callId) && _toolLines.Remove(callId, out var line))
            {
                line.Text = text;
            }
            else
            {
                ToolPanel.IsVisible = true;
                ToolPanel.Children.Add(new TextBlock
                {
                    FontSize = 10,
                    Opacity = 0.8,
                    Foreground = _subtle,
                    Text = text
                });
            }

            _scrollToEnd();
        }

        /// <summary>Agent 实际保存的文件：渲染成可点击打开的小按钮。</summary>
        public void AddSavedFiles(IReadOnlyList<string> files)
        {
            if (files.Count == 0)
            {
                return;
            }

            var panel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 4, 0, 0) };
            panel.Children.Add(new TextBlock
            {
                Text = "已保存文件（点击打开）",
                FontSize = 10,
                Opacity = 0.7,
                Foreground = _subtle
            });

            foreach (var file in files)
            {
                var button = new Button
                {
                    Content = Path.GetFileName(file),
                    FontSize = 10,
                    MinHeight = 0,
                    Padding = new Thickness(6, 1),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = new SolidColorBrush(Color.Parse("#FF4AA3DF"))
                };
                var target = file;
                ToolTip.SetTip(button, target);
                button.Click += (_, _) => OpenLocalFile(target);
                panel.Children.Add(button);
            }

            ((StackPanel)Root.Child!).Children.Add(panel);
            _scrollToEnd();
        }

        /// <summary>Agent 任务收尾：思考块按需补/定格，正文走 Markdown 渲染。</summary>
        public void CompleteAgent(AiAgentReply reply, double seconds, bool renderMarkdown)
        {
            Finished = true;

            if (!string.IsNullOrWhiteSpace(reply.Reasoning))
            {
                if (Reasoning.Length == 0)
                {
                    SetThinking(reply.Reasoning, seconds);
                }
                else if (ThinkSeconds <= 0)
                {
                    ThinkSeconds = seconds;
                    ThinkHeader.Text = $"已思考 {seconds:0.0}s · 点此展开";
                }
            }
            else if (Reasoning.Length == 0)
            {
                ThinkPanel.IsVisible = false;
            }

            var finalText = string.IsNullOrWhiteSpace(reply.Content) ? Content : reply.Content;
            SetContent(string.IsNullOrWhiteSpace(finalText) ? "（任务完成，没有文字输出）" : finalText, renderMarkdown);
        }

        /// <summary>非流式 / 最终结果：补齐思考过程与正文，Markdown 渲染。</summary>
        public void SetContent(string content, bool renderMarkdown)
        {
            Content = content;
            // Avalonia 在第一次添加 Inline 时会把 Text 自动转换成首个 Run。
            ContentBlock.Inlines?.Clear();
            ContentBlock.Text = renderMarkdown ? null : content;
            if (renderMarkdown && !string.IsNullOrWhiteSpace(content))
            {
                var foreground = ContentBlock.Foreground ?? Brushes.Black;
                AiMarkdown.Build(ContentBlock, content, foreground, CodeFontSize);
            }

            _scrollToEnd();
        }

        public void SetThinking(string reasoning, double seconds)
        {
            if (string.IsNullOrWhiteSpace(reasoning))
            {
                return;
            }

            Reasoning = reasoning;
            ThinkSeconds = seconds;
            ThinkPanel.IsVisible = true;
            ThinkBody.Text = reasoning;
            ThinkHeader.Text = $"已思考 {seconds:0.0}s · 点此展开";
        }

        public void Complete(AiReply reply, double seconds, bool renderMarkdown)
        {
            Finished = true;

            if (!string.IsNullOrWhiteSpace(reply.Reasoning))
            {
                // 流式没给思考（普通模型）但最终结果里有：补上
                if (Reasoning.Length == 0)
                {
                    SetThinking(reply.Reasoning, seconds);
                }
                else if (ThinkSeconds <= 0)
                {
                    ThinkSeconds = seconds;
                    ThinkHeader.Text = $"已思考 {seconds:0.0}s · 点此展开";
                }
            }
            else if (Reasoning.Length == 0)
            {
                ThinkPanel.IsVisible = false;
            }

            SetContent(string.IsNullOrWhiteSpace(reply.Content) ? "（返回内容为空）" : reply.Content, renderMarkdown);
        }

        public void MarkStopped()
        {
            Finished = true;
            if (Content.Length == 0)
            {
                ContentBlock.Text = "（已停止）";
                ContentBlock.Opacity = 0.6;
            }

            _scrollToEnd();
        }

        public void MarkError(string message)
        {
            Finished = true;
            ThinkPanel.IsVisible = false;
            ContentBlock.Text = message;
            ContentBlock.Foreground = new SolidColorBrush(Color.Parse("#FFE04040"));
            _scrollToEnd();
        }
    }

    private AiBubble AppendAiBubble()
    {
        ChatStart.Dismiss(AiChatPanel);

        var thinkBody = new TextBlock
        {
            Text = "",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
            Opacity = 0.78,
            Foreground = _ctx.GetBrush("SidebarSubtleBrush")
        };

        var thinkHeader = new TextBlock
        {
            Text = "思考中… 0.0s",
            FontSize = 10,
            Opacity = 0.8,
            Foreground = _ctx.GetBrush("SidebarSubtleBrush")
        };

        var thinkHeaderButton = new Button
        {
            Content = thinkHeader,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left
        };

        var thinkPanel = new Border
        {
            Background = ThinkBrush,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 5),
            Margin = new Thickness(0, 0, 0, 4),
            IsVisible = false,
            Child = new StackPanel
            {
                Spacing = 4,
                Children = { thinkHeaderButton, thinkBody }
            }
        };

        thinkHeaderButton.Click += (_, _) => thinkBody.IsVisible = !thinkBody.IsVisible;

        var contentBlock = new TextBlock
        {
            FontSize = AiFont("SidebarFontNormal"),
            TextWrapping = TextWrapping.Wrap,
            Foreground = _ctx.GetBrush("SidebarForegroundBrush")
        };

        // Agent 工具调用行容器（0.11.0.2-dev1）：第一次 ToolStarted 时显示
        var toolPanel = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(0, 2, 0, 4),
            IsVisible = false
        };

        var bubble = new AiBubble(() => AiChatScroll.ScrollToEnd(), _ctx.GetBrush("SidebarSubtleBrush"))
        {
            ThinkPanel = thinkPanel,
            ThinkHeader = thinkHeader,
            ThinkBody = thinkBody,
            ContentBlock = contentBlock,
            ToolPanel = toolPanel,
            CodeFontSize = AiFont("SidebarFontSmall")
        };

        var root = new Border
        {
            Background = AiBubbleBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9),
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new StackPanel { Spacing = 0, Children = { thinkPanel, toolPanel, contentBlock } }
        };

        bubble.Root = root;
        AiChatPanel.Children.Add(root);
        AiChatScroll.ScrollToEnd();
        return bubble;
    }

    private void AppendUserBubble(string text)
    {
        ChatStart.Dismiss(AiChatPanel);

        var block = new TextBlock
        {
            Text = text,
            FontSize = AiFont("SidebarFontNormal"),
            TextWrapping = TextWrapping.Wrap,
            Foreground = _ctx.GetBrush("OnAccentBrush")
        };

        var bubble = new Border
        {
            Background = UserBubbleBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9),
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = block
        };

        AiChatPanel.Children.Add(bubble);
        AiChatScroll.ScrollToEnd();
    }

    private void AppendError(string message)
    {
        ChatStart.Dismiss(AiChatPanel);
        var block = new TextBlock
        {
            Text = message,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.Parse("#FFE04040"))
        };

        AiChatPanel.Children.Add(new Border
        {
            Background = AiBubbleBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9),
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = block
        });

        AiChatScroll.ScrollToEnd();
    }

    #endregion

    #region AskUser / 审批覆盖层

    /// <summary>
    /// 一个等待用户回答的请求。AskUser 与「Agent 审批」共用同一个覆盖层：
    /// AskUser 给选项按钮；审批给「去岛上助手确认」（AIIsland 的授权只能在它自己的 UI 完成）。
    /// </summary>
    public sealed class AskPrompt
    {
        public string Title { get; init; } = "Agent 想确认一下";

        public Guid? QuestionId { get; init; }
        public string Question { get; init; } = "";

        public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();

        /// <summary>true = 审批等待（WaitingForApproval），false = AskUser 选项。</summary>
        public bool IsApproval { get; init; }

        /// <summary>
        /// 澄清型专用：用户选完后 AI 会做什么（一句话）。
        /// 只是给用户看的说明，<b>不是执行凭证</b>——审批要展示真实参数，不能拿这句话代替。
        /// </summary>
        public string? Action { get; init; }

        /// <summary>
        /// 审批来源（0.11.0.2-dev1）：ApiDialog = AIIsland 自己弹授权框，给了「知道了」按钮；
        /// Assistant / 空 = 需要去岛上助手确认。
        /// </summary>
        public string? ApprovalSource { get; init; }

        /// <summary>选定答案后的回调（接口公开后由桥接层传入，把结果回传 AIIsland）。</summary>
        public Action<string>? OnAnswer { get; init; }
    }

    /// <summary>
    /// 显示 AskUser / 审批覆盖层（0.11.0.0-dev.1 预留接口：增强 API 公开后由桥接层调用）。
    /// </summary>
    public void ShowAskPrompt(AskPrompt prompt)
    {
        _ask = prompt;
        RenderAsk();
    }

    /// <summary>关闭当前 AskUser 覆盖层（例如 Agent 自己取消 / 审批结束）。</summary>
    public void ClearAskPrompt()
    {
        _ask = null;
        AskOverlay.IsVisible = false;
        AskResumeBar.IsVisible = false;
    }

    private void RenderAsk()
    {
        if (_ask is not { } prompt)
        {
            return;
        }

        AskOverlay.IsVisible = true;
        AskResumeBar.IsVisible = false;
        AskTitle.Text = prompt.Title;

        AskBody.Children.Clear();
        AskBody.Children.Add(new TextBlock
        {
            Text = prompt.Question,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = _ctx.GetBrush("SidebarForegroundBrush")
        });

        // 「选完后」只显示 AI 解析后的一句话，不展示原始 JSON / 代码：
        // 普通问答没有待执行的工具，JSON 只是传输协议；覆盖层也放不下长代码。
        // 视觉上做成「说明」而不是按钮：透明底 + 左侧强调线，避免被误当成可点的选项。
        if (!prompt.IsApproval && !string.IsNullOrWhiteSpace(prompt.Action))
        {
            AskBody.Children.Add(new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = _ctx.GetBrush("AccentBrush"),
                BorderThickness = new Thickness(2, 0, 0, 0),
                Padding = new Thickness(8, 1, 2, 1),
                Child = new TextBlock
                {
                    Text = "选完后：" + prompt.Action,
                    FontSize = 10,
                    Opacity = 0.72,
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 3,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = _ctx.GetBrush("SidebarForegroundBrush")
                }
            });
        }

        foreach (var option in prompt.Options)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = option, TextWrapping = TextWrapping.Wrap },
                FontSize = 12,
                MinHeight = 30,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 4),
                CornerRadius = new CornerRadius(8),
                Background = _ctx.GetBrush("CardBrush"),
                BorderThickness = new Thickness(0),
                Foreground = _ctx.GetBrush("SidebarForegroundBrush")
            };
            var answer = option;
            button.Click += (_, _) => { if (ReferenceEquals(_ask, prompt)) AnswerAsk(answer); };
            AskBody.Children.Add(button);
        }

        if (prompt.QuestionId != null)
        {
            var field = new TextBox { MaxLength = 4000, Watermark = "也可以直接输入回答", TextWrapping = TextWrapping.Wrap, MaxHeight = 96 };
            var submit = new Button { Content = "提交回答", HorizontalAlignment = HorizontalAlignment.Stretch };
            submit.Classes.Add("pill");
            submit.Classes.Add("primary");
            submit.Click += (_, _) =>
            {
                if (ReferenceEquals(prompt, _ask) && !string.IsNullOrWhiteSpace(field.Text)) AnswerAsk(field.Text.Trim());
            };
            AskBody.Children.Add(field);
            AskBody.Children.Add(submit);
        }

        if (prompt.IsApproval)
        {
            var apiDialog = string.Equals(prompt.ApprovalSource, "ApiDialog", StringComparison.Ordinal);
            var openButton = new Button
            {
                Content = apiDialog ? "知道了" : "去岛上助手确认",
                FontSize = 11,
                MinHeight = 30,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = _ctx.GetBrush("AccentBrush"),
                Foreground = _ctx.GetBrush("OnAccentBrush"),
                CornerRadius = new CornerRadius(8)
            };
            openButton.Click += (_, _) =>
            {
                if (apiDialog)
                {
                    // 授权框由 AIIsland 自己弹出：收起覆盖层，留恢复条等 ApprovalResolved
                    AskOverlay.IsVisible = false;
                    AskResumeBar.IsVisible = true;
                    AskResumeText.Text = "Agent 正在等待授权 · 点击恢复";
                    return;
                }

                _ctx.SetStatus(AiIslandBridge.TryOpenAssistantWindow()
                    ? "已打开 AIIsland 助手，请在那边完成授权"
                    : "打不开 AIIsland 助手");
            };
            AskBody.Children.Add(openButton);
        }
    }

    private void AnswerAsk(string option)
    {
        var ask = _ask;
        if (ask is null)
        {
            return;
        }

        if (ask.QuestionId is Guid id)
        {
            if (AiIslandBridge.TryAnswerAgentQuestion(id, option))
            {
                ClearAskPrompt();
                _ctx.SetStatus("已回答，任务继续");
            }
            else _ctx.SetStatus("回答未被接受，请检查问题是否仍在等待，或在岛上助手中回答");
            return;
        }

        // 先收起覆盖层再触发发送：即使后续请求失败，也不会留一个点不动的选项框。
        ClearAskPrompt();
        _ctx.SetStatus($"已选择：{option}");

        // 用户气泡由 SendFollowUpAsync 负责（显示的是选项本身，不是拼好的续接消息）。
        ask.OnAnswer?.Invoke(option);
    }

    private void AskIgnore_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_ask is null)
        {
            return;
        }

        AskOverlay.IsVisible = false;
        AskResumeBar.IsVisible = true;
        AskResumeText.Text = _ask.IsApproval
            ? "Agent 正在等待授权 · 点击恢复"
            : "AI 有个问题待回答 · 点击恢复";
    }

    private void AskResume_OnClick(object? sender, RoutedEventArgs e) => RenderAsk();

    #endregion

    #region 附件 / 截屏 / 拖拽

    private void AttachmentClear_OnClick(object? sender, RoutedEventArgs e) => ClearAttachment();

    private void ClearAttachment()
    {
        _attachedImage = null;
        _attachedImageLabel = "";
        _attachedFiles.Clear();
        UpdateAttachmentBar();
    }

    /// <summary>附件条按「图片 + 文件」组合展示（0.11.0.2-dev1）。</summary>
    private void UpdateAttachmentBar()
    {
        var parts = new List<string>();
        if (_attachedImage is not null)
        {
            parts.Add($"图片：{_attachedImageLabel}");
        }

        if (_attachedFiles.Count > 0)
        {
            parts.Add(string.Join("、", _attachedFiles.Select(Path.GetFileName)));
        }

        AttachmentBar.IsVisible = parts.Count > 0;
        AttachmentText.Text = string.Join(" · ", parts);
        ToolTip.SetTip(AttachmentText, AttachmentText.Text);
    }

    private void AttachImage(byte[] data, string mime, string label)
    {
        if (data.Length > MaxImageBytes)
        {
            _ctx.SetStatus("图片超过 20MB，AIIsland 接口不收");
            return;
        }

        _attachedImage = data;
        _attachedImageMime = mime;
        _attachedImageLabel = label;
        UpdateAttachmentBar();
        _ctx.SetStatus("图片已附加，发送时一起提问");
    }

    private void Screenshot_OnClick(object? sender, RoutedEventArgs e)
    {
        var data = CaptureScreen();
        if (data is null)
        {
            _ctx.SetStatus("截屏失败：当前系统不支持");
            return;
        }

        AttachImage(data, "image/png", "截屏");
    }

    /// <summary>
    /// 全屏截图（GDI）：教室场景单屏为主，先截主屏。
    /// </summary>
    /// <remarks>
    /// Windows-only 代码必须拆到独立方法：JIT 编译方法体会解析全部类型 token，
    /// <c>System.Drawing.Bitmap</c> 留在本方法里会让非 Windows 宿主在 JIT 阶段就抛
    /// FileNotFoundException，<c>OperatingSystem.IsWindows</c> 守卫形同虚设。
    /// </remarks>
    private static byte[]? CaptureScreen()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return CaptureScreenWindows();
    }

    [SupportedOSPlatform("windows")]
    private static byte[]? CaptureScreenWindows()
    {
        try
        {
            var width = GetSystemMetrics(0);
            var height = GetSystemMetrics(1);
            if (width <= 0 || height <= 0)
            {
                return null;
            }

            using var bitmap = new System.Drawing.Bitmap(
                width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var graphics = System.Drawing.Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(0, 0, 0, 0, new System.Drawing.Size(width, height));

            using var stream = new MemoryStream();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return stream.ToArray();
        }
        catch
        {
            return null;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    #region 语音输入（0.11.0.1-dev.1）

    /// <summary>
    /// 语音输入：点一下开始录音，再点停止 → 本地转写（AIIsland 增强接口）→ 文字落进输入框。
    /// 录音由 CSP 自己做（waveIn），转写交给 AIIsland 的 RecognizeSpeechAsync。
    /// </summary>
    private async void Voice_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_recording)
        {
            await FinishRecordingAsync();
            return;
        }

        if (_transcribing)
        {
            _ctx.SetStatus("正在识别上一段语音，请稍候");
            return;
        }

        if (_busy)
        {
            _ctx.SetStatus("AI 正在回复，等这条结束再录");
            return;
        }

        // 与发送同口径的门槛：PIN 锁 / 数据源 / AIIsland 版本 / 增强接口
        var config = _ctx.Plugin.Settings.Ai;
        if (AiGuard.AiNeedsUnlock(config) && !AiUnlockSession.IsUnlocked)
        {
            UpdateAiLockState();
            _ctx.SetStatus("请先解锁 PockAi 问答");
            return;
        }

        if (!PockAiGate.ApiSelected(_ctx.Plugin.Settings))
        {
            _ctx.SetStatus(PockAiGate.LockedHint);
            return;
        }

        if (!AiIslandBridge.Current.Usable)
        {
            _ctx.SetStatus($"AIIsland 不可用：{AiIslandBridge.Current.Summary}");
            return;
        }

        if (!AiIslandBridge.EnhancedApiAvailable)
        {
            _ctx.SetStatus("语音输入需要 AIIsland 2.1.0-alpha.10+（增强接口）");
            return;
        }

        if (!WavRecorder.IsSupported)
        {
            _ctx.SetStatus("当前系统不支持录音（需要 Windows + 麦克风）");
            return;
        }

        var recorder = new WavRecorder();
        if (!recorder.Start())
        {
            recorder.Dispose();
            _ctx.SetStatus("麦克风不可用：没有设备或被其它程序占用");
            return;
        }

        _recorder = recorder;
        _recording = true;
        _recordStartedAt = DateTime.Now;
        VoiceButton.Background = RecordingBrush;
        VoiceButton.Foreground = Brushes.White;
        ToolTip.SetTip(VoiceButton, "正在录音：点一下停止并转写");

        _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _recordTimer.Tick += OnRecordTick;
        _recordTimer.Start();

        PockAiStatusText.Text = $"录音中 0.0s / {WavRecorder.MaxSeconds}s · 再点麦克风停止";
    }

    private void OnRecordTick(object? sender, EventArgs e)
    {
        var elapsed = DateTime.Now - _recordStartedAt;

        // 接口上限 60 秒：到点自动停，超长会被 AIIsland 按 InvalidAudio 拒收
        if (elapsed.TotalSeconds >= WavRecorder.MaxSeconds)
        {
            _ = FinishRecordingAsync();
            return;
        }

        PockAiStatusText.Text =
            $"录音中 {elapsed.TotalSeconds:0.0}s / {WavRecorder.MaxSeconds}s · 再点麦克风停止";
    }

    private async Task FinishRecordingAsync()
    {
        // UI 线程单线程：进入即熄灭录音标志，重复调用（点击 + 自动截停）直接返回
        if (!_recording)
        {
            return;
        }

        _recording = false;
        _recordTimer?.Stop();
        _recordTimer = null;

        RestoreVoiceButton();

        var recorder = _recorder;
        _recorder = null;
        var wav = recorder?.Stop();
        recorder?.Dispose();

        if (wav is null)
        {
            await FlashStatusAsync("没有录到声音（检查麦克风）");
            return;
        }

        // 按实际采到的 PCM 长度判断（设备启动有延迟，墙上时间会偏大）：
        // 接口下限 0.25 秒，太短的当场提示，不浪费一次授权
        var actualSeconds = (wav.Length - WavRecorder.WavHeaderSize) / (double)WavRecorder.BytesPerSecond;
        if (actualSeconds < 0.25)
        {
            await FlashStatusAsync("说话时间太短，再试一次");
            return;
        }

        _transcribing = true;
        VoiceButton.IsEnabled = false;
        PockAiStatusText.Text = "正在识别语音…";

        try
        {
            var result = await AiIslandBridge.RecognizeSpeechAsync(wav, progress =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_transcribing)
                    {
                        return;
                    }

                    var text = progress.WaitingForAuthorization
                        ? "等待 AIIsland 授权…"
                        : progress.Message;
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        return;
                    }

                    PockAiStatusText.Text = progress.Progress is { } value
                        ? $"{text}（{value:P0}）"
                        : text;
                });
            });

            if (result.Success)
            {
                var existing = AiInputBox.Text?.TrimEnd() ?? "";
                AiInputBox.Text = string.IsNullOrEmpty(existing)
                    ? result.Text
                    : $"{existing} {result.Text}";
                AiInputBox.CaretIndex = AiInputBox.Text.Length;
                await FlashStatusAsync($"已转写 {result.Text.Length} 字，确认后发送");
            }
            else
            {
                await FlashStatusAsync($"语音识别失败：{result.Error}");
            }
        }
        catch (Exception ex)
        {
            await FlashStatusAsync($"语音识别不可用：{ex.Message}");
        }
        finally
        {
            _transcribing = false;
            VoiceButton.IsEnabled = true;
            UpdateAiStatus();
        }
    }

    /// <summary>状态行临时提示，到点恢复成常规的 AIIsland / 用量摘要。</summary>
    private async Task FlashStatusAsync(string message, int milliseconds = 2600)
    {
        PockAiStatusText.Text = message;
        await Task.Delay(milliseconds);
        UpdateAiStatus();
    }

    private void RestoreVoiceButton()
    {
        VoiceButton.ClearValue(Button.BackgroundProperty);
        VoiceButton.ClearValue(Button.ForegroundProperty);
        ToolTip.SetTip(VoiceButton, "语音输入：点一下开始录音，再点停止并转成文字");
    }

    /// <summary>切卡 / 关窗时放弃正在进行的录音（不转写）。</summary>
    private void CancelRecording()
    {
        if (!_recording)
        {
            return;
        }

        _recording = false;
        _recordTimer?.Stop();
        _recordTimer = null;
        _recorder?.Cancel();
        _recorder?.Dispose();
        _recorder = null;
        RestoreVoiceButton();
    }

    #endregion

    private void OnDragEnter(object? sender, DragEventArgs e) => ShowDropOverlay(e, true);

    private void OnDragOver(object? sender, DragEventArgs e) => ShowDropOverlay(e, true);

    private void OnDragLeave(object? sender, DragEventArgs e) => DropOverlay.IsVisible = false;

    private void ShowDropOverlay(DragEventArgs e, bool visible)
    {
        if (!_ctx.Plugin.Settings.Ai.PockAi.EnableDropFiles ||
            !e.DataTransfer.Contains(DataFormat.File) || !CanManage)
        {
            e.DragEffects = DragDropEffects.None;
            DropOverlay.IsVisible = false;
            return;
        }

        e.DragEffects = DragDropEffects.Copy;
        DropOverlay.IsVisible = visible;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;

        if (!_ctx.Plugin.Settings.Ai.PockAi.EnableDropFiles)
        {
            return;
        }

        var files = e.DataTransfer.TryGetFiles()?.ToList();
        if (files is null || files.Count == 0)
        {
            return;
        }

        if (!CanManage) return;
        foreach (var file in files.Take(_agentMode ? files.Count : 1)) AddLocalFile(file.TryGetLocalPath());
    }

    private void AddLocalFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            _ctx.SetStatus("只支持本机文件");
            return;
        }

        var extension = Path.GetExtension(path);
        var name = Path.GetFileName(path);

        // Agent 模式：所有文件按绝对路径投递（岛上助手自己读取，支持文本/代码/PDF/Office/图片）
        if (_agentMode)
        {
            if (_attachedFiles.Count >= 5)
            {
                _ctx.SetStatus("一次最多附加 5 个文件");
                return;
            }

            if (!_attachedFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                _attachedFiles.Add(path);
            }

            UpdateAttachmentBar();
            _ctx.SetStatus($"已附加 {name}（Agent 会自己读取文件）");
            return;
        }

        // 图片：作为附件，随下一条消息发送
        if (GetImageMime(extension) is { } mime)
        {
            try
            {
                if (new FileInfo(path).Length > MaxImageBytes) { _ctx.SetStatus("图片超过 20 MB"); return; }
                AttachImage(File.ReadAllBytes(path), mime, name);
            }
            catch (Exception ex)
            {
                _ctx.SetStatus($"读取图片失败：{ex.Message}");
            }

            return;
        }

        // 文本类：直接读进输入框，用户补一句话就能发
        if (TextExtensions.Contains(extension))
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Length > MaxTextFileBytes)
                {
                    _ctx.SetStatus($"文件太大（{info.Length / 1024}KB），上限 256KB");
                    return;
                }

                var content = File.ReadAllText(path);
                var existing = AiInputBox.Text?.TrimEnd() ?? "";
                AiInputBox.Text = string.IsNullOrEmpty(existing)
                    ? content
                    : $"{existing}\n\n{content}";
                AiInputBox.CaretIndex = AiInputBox.Text?.Length ?? 0;
                _ctx.SetStatus($"已读入 {name}（{content.Length} 字），补充问题后发送");
            }
            catch (Exception ex)
            {
                _ctx.SetStatus($"读取文件失败：{ex.Message}");
            }

            return;
        }

        _ctx.SetStatus($"不支持的文件类型：{extension}");
    }

    private static string? GetImageMime(string extension) => extension.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        _ => null
    };

    #endregion
}
