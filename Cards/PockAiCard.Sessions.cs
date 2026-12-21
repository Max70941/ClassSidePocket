using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ClassSidePocket.Services.Ai;

namespace ClassSidePocket.Cards;

public partial class PockAiCard
{
    private IslandHistory? _history;
    private CancellationTokenSource? _sync;
    private CancellationTokenSource? _operation;
    private bool _active, _showSessionsOnSync, _restricted;
    private bool _syncAttempted;
    private string? _model, _chatDefault, _workspace;
    private Guid? _agentSession;
    private string? _runningLevel;
    private readonly List<Control> _localBubbles = new();
    private string? _localDraft;
    private string? _agentDraft;
    private Control? _privateSheet;
    private Control? _sessionList;
    private bool Managing => _operation != null;
    private bool CanManage => !_busy && !_recording && !_transcribing && !Managing && !_restricted && _active;
    private string? Level => _agentMode
        ? (_history?.Current?.Turns.LastOrDefault() is { Status: "Generating" } turn ? turn.Level : null)
            ?? _runningLevel ?? _ctx.Plugin.Settings.Ai.PockAi.ReasoningLevel ?? _history?.DefaultLevel
        : _runningLevel ?? _ctx.Plugin.Settings.Ai.PockAi.ChatEffort ?? _chatDefault;

    private void ReadModel()
    {
        _model = AiIslandBridge.ModelName;
        _chatDefault = AiIslandBridge.ChatDefault;
        UpdateRuntime();
    }

    private void UpdateRuntime()
    {
        var label = AiSettingsSheet.ReasoningLabels[Math.Max(0, Array.IndexOf(AiSettingsSheet.ReasoningValues, Level))];
        var context = _history?.Context;
        string amount, details;
        if (!_agentMode)
        {
            var count = _chatHistory.TakeLast(12).Sum(m => AiService.EstimateTokens(m.Content));
            amount = $"约 {count:N0}";
            details = $"本地最近 12 条消息约 {count:N0} tokens，未计系统提示和图片。";
        }
        else if (context is { Limit: > 0 })
        {
            amount = $"{100d * context.Used / context.Limit:0}%" + (context.Compacting ? " · 整理中" : "");
            details = $"上下文 {context.Used:N0} / {context.Limit:N0} tokens（估算）";
        }
        else
        {
            amount = _history != null ? "未知" : _sync == null ? "未同步" : "同步中";
            details = "同步岛上助手对话后可查看助手提供的上下文占用。";
        }
        RuntimeText.Text = $"推理 {label}  ·  上下文 {amount}";
        RuntimeDetails.Text = $"模型  {_model ?? "未获取"}\n推理  {label}\n{details}";
        ToolTip.SetTip(EffortButton, RuntimeDetails.Text);
        WorkspaceButton.IsVisible = _agentMode;
        WorkspaceName.Text = _workspace == null ? "工作区" : Path.GetFileName(Path.TrimEndingDirectorySeparator(_workspace));
        if (string.IsNullOrEmpty(WorkspaceName.Text)) WorkspaceName.Text = _workspace;
        WorkspaceName.IsVisible = Bounds.Width >= 300;
        ToolTip.SetTip(WorkspaceButton, _workspace ?? "选择工作区");
        var title = _history?.Current?.Title;
        if (title != null && string.IsNullOrWhiteSpace(title)) title = "新对话";
        ToolTip.SetTip(SessionsButton, title == null ? "岛上助手对话" : "当前对话 · " + title);
        if (!_busy && !_transcribing && !_recording)
            PockAiStatusText.Text = _model ?? (AiIslandBridge.Current.ServiceAvailable ? "AIIsland" : "AIIsland 未连接");
        if (_agentMode && !_restricted) SessionText.Text = title ?? (_sync == null ? "同步岛上助手会话" : "正在同步会话…");
        SessionText.IsVisible = _agentMode && !_restricted && Bounds.Height >= 295;
    }

    private void Effort_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!CanManage) return;
        var sheets = _ctx.Sheets;
        var p = _ctx.Plugin.Settings.Ai.PockAi;
        var selected = _agentMode ? p.ReasoningLevel : p.ChatEffort;
        var picker = new ComboBox
        {
            ItemsSource = AiSettingsSheet.ReasoningLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(AiSettingsSheet.ReasoningValues, selected)),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var panel = new StackPanel { Spacing = 9, Children = {
            sheets.Label(_agentMode ? "Agent 推理强度" : "普通问答推理强度"), picker,
            sheets.Hint("只影响从本卡片发出的新请求，实际支持情况取决于模型。"),
            sheets.Hint(RuntimeDetails.Text ?? "")
        }};
        _privateSheet = panel;
        sheets.Open("模型与上下文", panel, () =>
        {
            if (!CanManage || picker.SelectedIndex < 0) return;
            if (_agentMode) p.ReasoningLevel = AiSettingsSheet.ReasoningValues[picker.SelectedIndex];
            else p.ChatEffort = AiSettingsSheet.ReasoningValues[picker.SelectedIndex];
            _ctx.Plugin.SaveSettings();
            UpdateRuntime();
            sheets.Close();
        }, "应用");
    }

    private void ChangeAgentMode(bool agent)
    {
        if (agent == _agentMode) return;
        ClearAskPrompt();
        if (agent)
        {
            _localBubbles.AddRange(AiChatPanel.Children.Where(c => c is not ChatStart));
            _localDraft = AiInputBox.Text;
            AiInputBox.Text = _agentDraft;
        }
        else
        {
            _agentDraft = AiInputBox.Text;
            AiInputBox.Text = _localDraft;
            StopSync();
        }
        ClearAttachment();
        AiChatPanel.Children.Clear();
        _agentMode = agent;
        _ctx.SetStatus("");
        if (!agent)
        {
            AiChatPanel.Children.AddRange(_localBubbles);
            _localBubbles.Clear();
        }
        UpdateAgentButtonState();
        ShowStart();
        UpdateAiLockState();
        UpdateRuntime();
        AiChatScroll.ScrollToEnd();
    }

    private void ShowStart() => ChatStart.Show(AiChatPanel, AiInputBox, AiChatScroll, _agentMode
        ? "选择工作区或添加文件，交给 Agent 处理"
        : _ctx.Plugin.Settings.Ai.PockAi.EnableDropFiles ? "输入问题，也可以拖入文件" : "选择一个开头，或直接提问");

    private void ClosePrivateSheet()
    {
        if (_privateSheet?.Parent != null) _ctx.Sheets.Reset();
        _privateSheet = _sessionList = null;
    }

    private void StopSync()
    {
        _operation?.Cancel();
        _sync?.Cancel();
        _sync = null;
        _syncAttempted = false;
        _showSessionsOnSync = false;
        ClosePrivateSheet();
        ForgetHistory();
    }

    private void ForgetHistory()
    {
        if (_history != null && _agentMode)
        {
            AiChatPanel.Children.Clear();
            ShowStart();
        }
        _history = null;
        _liveAnswer = null;
        _workspace = null;
        SessionText.Text = "";
        UpdateRuntime();
    }

    private async Task ListenAsync()
    {
        _syncAttempted = true;
        using var subscription = new CancellationTokenSource();
        _sync = subscription;
        UpdateRuntime();
        try
        {
            await foreach (var snapshot in AiIslandBridge.WatchHistory(subscription.Token))
            {
                if (_sync != subscription || subscription.IsCancellationRequested) return;
                ApplyHistory(snapshot);
                if (_showSessionsOnSync)
                {
                    _showSessionsOnSync = false;
                    if (CanManage && !_ctx.Sheets.IsOpen) OpenSessions();
                }
            }
        }
        catch (OperationCanceledException) when (subscription.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_sync == subscription) _ctx.SetStatus(ex.GetBaseException().Message);
        }
        finally
        {
            if (_sync == subscription)
            {
                _sync = null;
                _showSessionsOnSync = false;
                ClosePrivateSheet();
                ForgetHistory();
            }
        }
    }

    private void ApplyHistory(IslandHistory snapshot)
    {
        var changed = snapshot.CurrentId != _agentSession;
        var previous = _history?.Current;
        if (_ctx.Sheets.IsOpen && _sessionList?.Parent != null &&
            (changed || _history == null || !_history.Sessions.Select(s => (s.Id, s.Title))
                .SequenceEqual(snapshot.Sessions.Select(s => (s.Id, s.Title)))))
            ClosePrivateSheet();
        if (changed && _agentSession != null)
        {
            AiInputBox.Text = "";
            _agentDraft = null;
            ClearAttachment();
            ClearAskPrompt();
        }
        if (changed && _agentSession != null && _operation == null) ClosePrivateSheet();
        _history = snapshot;
        _agentSession = snapshot.CurrentId;
        _workspace = string.IsNullOrWhiteSpace(snapshot.Current?.Workspace) ? null : snapshot.Current.Workspace;
        UpdateRuntime();
        var session = snapshot.Current;
        var last = session?.Turns.LastOrDefault();
        var prev = previous?.Turns.LastOrDefault();
        if (changed || previous == null || previous.Turns.Length != session?.Turns.Length ||
            last?.Answer != prev?.Answer || last?.Prompt != prev?.Prompt || last?.Status != prev?.Status)
        {
            if (_busy && !changed) return; // 本插件的实时气泡另含工具日志和推理过程。
            if (!changed && last?.Status == "Generating" && prev?.Status == "Generating" &&
                previous?.Turns.Length == session?.Turns.Length && _liveAnswer != null)
            {
                _liveAnswer.SetContent(last.Answer, false);
                AiChatScroll.ScrollToEnd();
                return;
            }
            ShowTurns(session);
        }
    }

    private AiBubble? _liveAnswer;
    private void ShowTurns(IslandSession? session)
    {
        AiChatPanel.Children.Clear();
        _liveAnswer = null;
        if (session == null || session.Turns.Length == 0) { ShowStart(); return; }
        foreach (var turn in session.Turns)
        {
            var files = turn.Files.Length > 0 ? "\n附件 · " + string.Join("、", turn.Files) : "";
            AppendUserBubble((turn.Prompt + files).Trim());
            var answer = AppendAiBubble();
            var live = turn.Status == "Generating";
            if (live) _liveAnswer = answer;
            var text = turn.Answer;
            if (turn.Status is "Failed" or "Incomplete") text += "\n（回答未完成）";
            answer.SetContent(live && text.Length == 0 ? "正在生成…" : text, !live && _ctx.Plugin.Settings.Ai.RenderMarkdown);
        }
        AiChatScroll.ScrollToEnd();
    }

    private void Sessions_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!CanManage) return;
        if (!_agentMode)
        {
            if (_attachedImage != null) { _ctx.SetStatus("请先发送或移除当前图片"); return; }
            _showSessionsOnSync = true;
            ChangeAgentMode(true);
            return;
        }
        if (_history != null) { OpenSessions(); return; }
        _showSessionsOnSync = true;
        if (_sync == null) _ = ListenAsync();
    }

    private void OpenSessions()
    {
        var sheets = _ctx.Sheets;
        var panel = new StackPanel { Spacing = 7 };
        _privateSheet = panel;
        _sessionList = panel;
        var editable = AiIslandBridge.HasSessionManagement;
        if (editable) panel.Children.Add(sheets.Buttons(("＋  新建对话", () => BeginSessionChange(null, false))));
        else panel.Children.Add(sheets.Buttons(("打开岛上助手管理会话", () => AiIslandBridge.TryOpenAssistantWindow())));
        panel.Children.Add(sheets.Hint(editable ? "点击标题切换对话。删除需在 AIIsland 内确认。" : "当前版本仅支持同步，请更新 AIIsland。"));
        foreach (var session in _history!.Sessions)
        {
            var active = session.Id == _agentSession;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
            var label = sheets.Label((active ? "●  " : "") + (string.IsNullOrWhiteSpace(session.Title) ? "新对话" : session.Title));
            label.MaxLines = 2;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            var select = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 6), CornerRadius = new CornerRadius(7) };
            ToolTip.SetTip(select, $"{session.Title} · {session.Turns.Length} 轮");
            select.Click += (_, _) => { if (active) sheets.Close(); else BeginSessionChange(session.Id, false); };
            select.IsEnabled = active || editable;
            row.Children.Add(select);
            if (editable)
            {
                var remove = new Button { Content = "删除", Padding = new Thickness(7, 4), FontSize = sheets.FieldSize,
                    CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(remove, 1);
                remove.Click += (_, _) => BeginSessionChange(session.Id, true);
                row.Children.Add(remove);
            }
            panel.Children.Add(row);
        }
        sheets.Open("岛上助手对话", panel);
    }

    private void BeginSessionChange(Guid? id, bool delete)
    {
        if (!CanManage || _history == null || (id.HasValue && !_history.Sessions.Any(s => s.Id == id))) return;
        if ((!delete || id == _agentSession) &&
            (!string.IsNullOrWhiteSpace(AiInputBox.Text) || _attachedFiles.Count > 0 || _attachedImage != null))
        {
            _ctx.Sheets.Close();
            _ctx.SetStatus("请先发送或清空当前草稿和附件");
            return;
        }
        _ = RunOperation(async token =>
        {
            await AiIslandBridge.ChangeSession(id, delete, token);
            return delete ? "会话已删除" : id.HasValue ? "已切换对话" : "已新建对话";
        }, delete ? "请在 AIIsland 确认删除" : "正在更新会话…");
    }

    private void Workspace_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!CanManage || !_agentMode) return;
        var sheet = _ctx.Sheets;
        var panel = new StackPanel { Spacing = 10 };
        _privateSheet = panel;
        panel.Children.Add(sheet.Label(_history?.Current?.Title ?? "岛上助手当前对话"));
        panel.Children.Add(sheet.Hint(_workspace ?? (_history == null ? "尚未同步工作区" : "未绑定目录")));
        var session = _agentSession;
        panel.Children.Add(sheet.Buttons((_workspace == null ? "选择文件夹…" : "更换文件夹…", () => _ = RunOperation(async token =>
        {
            var picker = TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new InvalidOperationException("无法选择目录");
            var result = await picker.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择 Agent 工作区" });
            if (result.Count == 0) return "已取消";
            var path = result[0].TryGetLocalPath() ?? throw new InvalidOperationException("请选择本机文件夹");
            token.ThrowIfCancellationRequested();
            if (session != _agentSession) return "会话已切换，请重新选择目录";
            _workspace = await AiIslandBridge.ChangeWorkspace(path, token);
            return "工作区已更新";
        }, "请在岛上助手确认工作区"))));
        if (_workspace != null) panel.Children.Add(sheet.Buttons(("解除绑定", () => _ = RunOperation(async token =>
        {
            if (session != _agentSession) return "会话已切换，请重新选择";
            _workspace = await AiIslandBridge.ChangeWorkspace(null, token);
            return "已解除工作区绑定";
        }, "请在岛上助手确认解除绑定"))));
        sheet.Open("工作区", panel);
    }

    private async Task RunOperation(Func<CancellationToken, Task<string>> action, string pending)
    {
        if (!CanManage) return;
        _ctx.Sheets.Close();
        using var operation = new CancellationTokenSource();
        _operation = operation;
        UpdateAiLockState();
        _ctx.SetStatus(pending);
        try
        {
            var text = await action(operation.Token);
            if (!operation.IsCancellationRequested) _ctx.SetStatus(text);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!operation.IsCancellationRequested) _ctx.SetStatus(ex.GetBaseException().Message); }
        finally
        {
            _operation = null;
            if (_active) { UpdateAiLockState(); UpdateRuntime(); }
        }
    }

    private async void Upload_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!CanManage) return;
        var session = _agentSession;
        var agent = _agentMode;
        try
        {
            var picker = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (picker == null) return;
            var selection = await picker.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = agent ? "添加 Agent 文件" : "选择图片或文本文件", AllowMultiple = agent });
            if (!CanManage || session != _agentSession || agent != _agentMode) return;
            foreach (var file in selection) AddLocalFile(file.TryGetLocalPath());
        }
        catch (Exception ex) { _ctx.SetStatus("选择文件失败 · " + ex.Message); }
    }
}
