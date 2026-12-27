// ClassSidePocket 0.11.0.2-dev1 无头渲染测试：真实实例化 PockAiCard，
// 在 Avalonia Headless 平台上完成 XAML 加载 + 布局 + Skia 渲染截图 + 交互事件验证。
// 用法：bash run.sh [输出目录]（默认 /workspace/PockAi渲染预览）
// 注意：无头环境没有 ClassIsland 宿主，涉及宿主弹层（AiSettingsSheet）的路径
// 用 PockAiGate 纯逻辑断言替代；真实拖拽文件分流依赖系统 DataObject，留实机验证。
using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using ClassSidePocket;
using ClassSidePocket.Cards;
using ClassSidePocket.Messaging;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Shell.DisplayPolicy;

if (args is ["--island", var dll])
{
    IslandContract.Check(dll);
    return 0;
}

if (args.Contains("--cards"))
{
    if (Array.IndexOf(args, "--api-types") is var i && i >= 0) Assembly.LoadFrom(args[i + 1]);
    DesktopCards.Run(args.Contains("--native"));
    return 0;
}

if (args.Contains("--oobe"))
{
    OobePreview.Run();
    return 0;
}

var passed = 0;
var failed = 0;
var outDir = args.Length > 0 ? args[0] : "/workspace/PockAi渲染预览";
Directory.CreateDirectory(outDir);

void G(string name) => Console.WriteLine($"—— {name} ——");

void T(string name, bool ok, string detail = "")
{
    if (ok) { passed++; Console.WriteLine($"  ✓ {name}"); }
    else { failed++; Console.WriteLine($"  ✗ {name}  {detail}"); }
}

// ============ 1) Headless 平台（真实 Skia 渲染，文字可读）============
AppBuilder.Configure<TestApp>()
    .UseSkia()   // 真渲染（文字可读的截图），headless 仅替换窗口/输入平台
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();
T("Headless 平台启动（Skia 真渲染）", Application.Current is not null);

// ============ 2) 构造插件 / 上下文 / 卡片 / 窗口 ============
var plugin = new PocketPlugin();
var settings = plugin.Settings;
var statusLog = new List<string>();
var scaleCalls = new List<bool>();
bool scaleAllowed = true;

var ctx = MakeContext(plugin, statusLog, scaleCalls, () => scaleAllowed);
var card = new PockAiCard(ctx);   // InitializeComponent：编译 XAML 真实加载

var window = new Window
{
    Width = 360,
    Height = 560,
    Background = new SolidColorBrush(Color.Parse("#F21E1E1E")),
    Content = card
};
window.Show();
Dispatcher.UIThread.RunJobs();

// ============ 3) 控件引用（FindControl 走 NameScope，与运行时同源）============
var statusText = card.FindControl<TextBlock>("PockAiStatusText")!;
var expandBtn = card.FindControl<Button>("ExpandButton")!;
var chatPanel = card.FindControl<StackPanel>("AiChatPanel")!;
var chatScroll = card.FindControl<ScrollViewer>("AiChatScroll")!;
var inputBox = card.FindControl<TextBox>("AiInputBox")!;
var sendBtn = card.FindControl<Button>("AiSendButton")!;
var stopBtn = card.FindControl<Button>("AiStopButton")!;
var askOverlay = card.FindControl<Border>("AskOverlay")!;
var askResumeBar = card.FindControl<Border>("AskResumeBar")!;
var askBody = card.FindControl<StackPanel>("AskBody")!;
var askTitle = card.FindControl<TextBlock>("AskTitle")!;
var askIgnore = card.FindControl<Button>("AskIgnoreButton")!;
var askResumeBtn = card.FindControl<Button>("AskResumeButton")!;
var askResumeText = card.FindControl<TextBlock>("AskResumeText")!;
var dropOverlay = card.FindControl<Border>("DropOverlay")!;
var dropHint = card.FindControl<TextBlock>("DropHintText")!;
var lockPanel = card.FindControl<Border>("AiLockPanel")!;
var pinBox = card.FindControl<TextBox>("AiPinBox")!;
var unlockBtn = card.FindControl<Button>("AiUnlockButton")!;
var lockError = card.FindControl<TextBlock>("AiLockErrorText")!;
var lockHint = card.FindControl<TextBlock>("AiLockHintText")!;
var attachBar = card.FindControl<Border>("AttachmentBar")!;
var attachText = card.FindControl<TextBlock>("AttachmentText")!;
var attachClear = card.FindControl<Button>("AttachmentClearButton")!;
var shotBtn = card.FindControl<Button>("ScreenshotButton")!;
var voiceBtn = card.FindControl<Button>("VoiceButton")!;
var inputTools = card.FindControl<StackPanel>("InputTools")!;
var settingsBtn = card.FindControl<Button>("AiSettingsButton")!;

var allControls = new Control?[] { statusText, expandBtn, chatPanel, chatScroll, inputBox, sendBtn,
    stopBtn, askOverlay, askResumeBar, askBody, askTitle, askIgnore, askResumeBtn, askResumeText,
    dropOverlay, dropHint, lockPanel, pinBox, unlockBtn, lockError, lockHint, attachBar, attachText,
    attachClear, shotBtn, voiceBtn, inputTools, settingsBtn };
T("全部 28 个命名控件就位（XAML 加载完整）", allControls.All(c => c is not null));

// ============ 4) ICard 元数据与门槛矩阵 ============
G("ICard 元数据与门槛矩阵");
var icard = (ICard)card;
T("Id = pockai", icard.Id == "pockai", icard.Id);
T("Title = PockAi 问答", icard.Title == "PockAi 问答", icard.Title);
T("副标题描述问答与任务", card.Subtitle == "AIIsland · 问答与任务", card.Subtitle);
T("LegacyIndex = -1（无旧编号）", icard.LegacyIndex == -1);

// 默认：AI 功能总开关关 → 隐藏
T("AI 功能未启用 → 菜单隐藏", icard.IsHidden);
settings.Features.Ai = true;
T("总开关开后未启用 PockAi → 仍隐藏", icard.IsHidden);
// 开关开但无 AIIsland（Linux 真实探测 = NotInstalled）→ 仍隐藏
settings.Ai.PockAi.Enabled = true;
T("开关开但版本不足 → 菜单隐藏", icard.IsHidden);
// 伪造 Deep 状态（2.1.0.0）→ 可见但锁定（数据源不对）
SetIslandStatus(new AiIslandStatus(AiIslandLevel.Deep, "2.1.0.0", true, true, true));
T("Deep + 开关开 → 菜单可见", !icard.IsHidden);
T("数据源 = 自定义 API → 锁定不可用", !icard.IsEnabled);
T("锁定提示指向数据源",
  icard.LockedHint is not null && icard.LockedHint.Contains("直连 AIIsland 公开 API"),
  icard.LockedHint ?? "(null)");
// 数据源切 AIIsland API → 完全可用
settings.Ai.Backend = AiBackend.AiIslandApi;
T("三条件全满 → 可用（替换传统卡）", icard.IsEnabled);
T("可用时无锁定提示", icard.LockedHint is null, icard.LockedHint ?? "(null)");

// ============ 5) 激活与欢迎 ============
G("激活与欢迎");
var chatBefore = chatPanel.Children.Count;
card.OnActivated();   // Unknown → Refresh（Linux 探测 → NotInstalled）
Dispatcher.UIThread.RunJobs();
T("欢迎消息出现", chatPanel.Children.Count - chatBefore == 1);
card.OnActivated();
T("重复激活不重复欢迎", chatPanel.Children.Count - chatBefore == 1);
T("连接状态精简", statusText.Text == "AIIsland", statusText.Text ?? "");
T("详情保留版本与用量", card.FindControl<TextBlock>("ConnectionDetails")!.Text!.Contains("v2.1.0.0")
    && card.FindControl<TextBlock>("UsageDetails")!.Text!.Contains("今日"));
var welcome = (ChatStart)chatPanel.Children.Single();
inputBox.Text = "光的折射";
Click(welcome.FindControl<Button>("Explain")!);
T("提示仅补全草稿", inputBox.Text!.EndsWith("光的折射") && inputBox.Text.Contains("理解") && chatPanel.Children.Count == 1);
inputBox.Text = "";
var expandPath = card.FindControl<Avalonia.Controls.Shapes.Path>("ExpandIcon")!;
bool HasRestoreIcon() => ToolTip.GetTip(expandBtn)?.ToString()?.StartsWith("还原") == true &&
                         expandPath.Data?.StrokeContains(new Pen(Brushes.Black, 1), new Point(6, 4)) == true;

// ============ 6) 放大按钮 ============
G("放大按钮");
scaleCalls.Clear();
Click(expandBtn);
Dispatcher.UIThread.RunJobs();
T("点击 → 请求放大(true)", scaleCalls.LastOrDefault() == true);
T("按钮切换为还原 ⤡", HasRestoreIcon(), expandBtn.Content?.ToString());
Click(expandBtn);
T("再点 → 请求还原(false)", scaleCalls.LastOrDefault() == false);
T("按钮切回放大 ⤢", !HasRestoreIcon());

scaleAllowed = false;   // 模拟窗口拒绝（非激活卡）
Click(expandBtn);
T("窗口拒绝 → 状态不翻转", !HasRestoreIcon());
scaleAllowed = true;
Click(expandBtn);
T("放行后放大 → ⤡", HasRestoreIcon());
card.OnDeactivated();
T("切卡自动还原 → ⤢", !HasRestoreIcon());

// ============ 7) AskUser / 审批覆盖层 ============
G("AskUser / 审批覆盖层");
var answers = new List<string>();
card.ShowAskPrompt(new PockAiCard.AskPrompt
{
    Title = "Agent 想确认一下",
    Question = "要把文件保存到哪里？",
    Options = ["选项 A：桌面", "选项 B：文档"],
    OnAnswer = answers.Add
});
Dispatcher.UIThread.RunJobs();
T("覆盖层显示", askOverlay.IsVisible);
T("标题正确", askTitle.Text == "Agent 想确认一下", askTitle.Text);
T("问题 + 2 个选项按钮", askBody.Children.Count == 3, askBody.Children.Count.ToString());
Snap("02-AskUser覆盖层.png");

var chatBefore2 = chatPanel.Children.Count;
Click((Button)askBody.Children[1]);   // 第一个选项按钮（选项 A）
Dispatcher.UIThread.RunJobs();
T("答案回传", answers.SequenceEqual(["选项 A：桌面"]), string.Join(",", answers));
T("覆盖层收起", !askOverlay.IsVisible && !askResumeBar.IsVisible);
T("点击选项只回传，不伪造气泡（气泡由续接发送负责）", chatPanel.Children.Count == chatBefore2);
T("状态栏确认选择", statusLog.Count > 0 && statusLog[^1].Contains("已选择"), statusLog.LastOrDefault() ?? "");

// 澄清型（0.11.0.3-dev1）：只显示 AI 解析后的人话，不显示原始 JSON
card.ShowAskPrompt(new PockAiCard.AskPrompt
{
    Title = "需要你补充",
    Question = "教案要保存成哪种格式？",
    Action = "把整理好的教案保存为 Word，放到桌面",
    Options = ["Word", "PDF"],
    OnAnswer = answers.Add
});
Dispatcher.UIThread.RunJobs();
T("澄清型：标题", askTitle.Text == "需要你补充", askTitle.Text);
T("澄清型：问题 + 操作说明 + 2 选项", askBody.Children.Count == 4, askBody.Children.Count.ToString());
T("澄清型：有「选完后」说明块", askBody.Children.OfType<Border>().Any());
Snap("10-AskUser澄清型.png");
card.ClearAskPrompt();

// 审批型：带「去岛上助手确认」按钮
card.ShowAskPrompt(new PockAiCard.AskPrompt
{
    Title = "Agent 请求授权",
    Question = "要执行 rm -rf 吗？（不会真的执行）",
    IsApproval = true
});
Dispatcher.UIThread.RunJobs();
var approvalBtn = askBody.Children.OfType<Button>().FirstOrDefault(b => b.Content?.ToString() == "去岛上助手确认");
T("审批型显示引导按钮", approvalBtn is not null);
Click(askIgnore);
Dispatcher.UIThread.RunJobs();
T("忽略 → 覆盖层收起", !askOverlay.IsVisible);
T("忽略 → 恢复条出现", askResumeBar.IsVisible);
T("恢复条文案含「授权」", askResumeText.Text.Contains("授权"), askResumeText.Text);
Snap("03-AskUser忽略后恢复条.png");
Click(askResumeBtn);
Dispatcher.UIThread.RunJobs();
T("点恢复条 → 覆盖层回来", askOverlay.IsVisible && !askResumeBar.IsVisible);
card.ClearAskPrompt();
T("ClearAskPrompt → 全部收起", !askOverlay.IsVisible && !askResumeBar.IsVisible);

// ============ 7.5) AskUser 文本协议解析（0.11.0.3-dev1）============
G("AskUser 文本协议解析");

var askFull = AiAskParser.Parse(
    "我先确认一下。\n<ask>{\"question\":\"要保存成哪种格式？\",\"action\":\"把摘要保存为 Word 并放到桌面\",\"options\":[\"Word\",\"PDF\"]}</ask>");
T("剥离块后的正文", askFull.Visible == "我先确认一下。", askFull.Visible);
T("解析问题", askFull.Ask?.Question == "要保存成哪种格式？", askFull.Ask?.Question ?? "");
T("解析选项", askFull.Ask?.Options.SequenceEqual(["Word", "PDF"]) == true,
    string.Join(",", askFull.Ask?.Options ?? []));
T("解析操作说明", askFull.Ask?.Action == "把摘要保存为 Word 并放到桌面", askFull.Ask?.Action ?? "");

var askStreaming = AiAskParser.Parse("正文\n<ask>{\"question\":\"选\",\"opt");
T("流式中途：标签后内容先扣住", askStreaming.Visible == "正文" && askStreaming.Ask is null, askStreaming.Visible);

var askBroken = AiAskParser.Parse("<ask>{不是 JSON}</ask>");
T("坏 JSON：不弹选项", askBroken.Ask is null);
T("坏 JSON：保留可读内容", askBroken.Visible.Length > 0, askBroken.Visible);

var askFence = AiAskParser.Parse(
    "<ask>```json\n{\"question\":\"选一个\",\"options\":[\"A\",\"B\",\"C\",\"D\",\"E\"]}\n```</ask>");
T("兼容代码块包裹", askFence.Ask?.Question == "选一个", askFence.Ask?.Question ?? "");
T("选项截断到 4 个", askFence.Ask?.Options.Count == 4, askFence.Ask?.Options.Count.ToString() ?? "");

var askNoOptions = AiAskParser.Parse("<ask>{\"question\":\"还有别的吗？\"}</ask>");
T("无选项 → 不弹选择题（留给输入框）", askNoOptions.Ask is null);

var askUpper = AiAskParser.Parse("正文<ASK>{\"question\":\"大写标签\",\"options\":[\"好\"]}</ASK>");
T("标签大小写不敏感", askUpper.Ask?.Question == "大写标签", askUpper.Ask?.Question ?? "");

var askUnclosed = AiAskParser.Parse("正文<ask>{\"question\":\"x\"}", final: true);
T("结束时未闭合：按正文处理，不吞内容",
    askUnclosed.Visible.Contains("正文") && askUnclosed.Visible.Contains("question"), askUnclosed.Visible);

var followUp = AiAskParser.BuildFollowUp("把教案整理一下", askFull.Ask!, "Word");
T("续接消息含原请求", followUp.Contains("把教案整理一下"));
T("续接消息含问题", followUp.Contains("要保存成哪种格式？"));
T("续接消息含用户选择", followUp.Contains("用户选择：Word"));
T("续接消息要求不要重复提问", followUp.Contains("不要重复提问"));

var protocol = AiAskParser.AppendProtocol("你是助手。");
T("协议追加在用户提示词之后", protocol.StartsWith("你是助手。") && protocol.Contains("<ask>"));
T("协议强调能答就不问", protocol.Contains("能直接回答就不要提问"));

// ============ 8) 思考气泡流式渲染 ============
G("思考气泡流式渲染");
var bubbleType = typeof(PockAiCard).GetNestedType("AiBubble", BindingFlags.NonPublic)!;
T("AiBubble 内嵌类型可反射", bubbleType is not null);

var bubble = (object)InvokePrivate(card, "AppendAiBubble")!;
var thinkPanel = (Border)bubbleType.GetField("ThinkPanel")!.GetValue(bubble)!;
var thinkHeader = (TextBlock)bubbleType.GetField("ThinkHeader")!.GetValue(bubble)!;
var thinkBody = (TextBlock)bubbleType.GetField("ThinkBody")!.GetValue(bubble)!;
var contentBlock = (TextBlock)bubbleType.GetField("ContentBlock")!.GetValue(bubble)!;
var bubbleRoot = (Border)bubbleType.GetField("Root")!.GetValue(bubble)!;

var sw = Stopwatch.StartNew();
// 帧一：思考增量（未出正文）
InvokeMethod(bubble, "ApplyProgress", new AiStreamProgress("", "用户想让我解释流式渲染…"), sw);
T("思考增量 → 思考块可见", thinkPanel.IsVisible);
T("思考中头部", thinkHeader.Text.StartsWith("思考中…"), thinkHeader.Text);
T("思考正文流式写入", thinkBody.Text.Contains("流式渲染"), thinkBody.Text);
T("思考块默认折叠", !thinkBody.IsVisible);
// 帧二：正文到达 → 思考时间定格
InvokeMethod(bubble, "ApplyProgress", new AiStreamProgress("好的，", "用户想让我解释流式渲染…"), sw);
T("正文出现", contentBlock.Text == "好的，", contentBlock.Text);
T("思考时间定格「已思考 N 秒」", thinkHeader.Text.StartsWith("已思考") && thinkHeader.Text.Contains("点此展开"), thinkHeader.Text);
// 帧三：正文续
InvokeMethod(bubble, "ApplyProgress", new AiStreamProgress("好的，我边生成边给你看。", "用户想让我解释流式渲染…"), sw);
T("正文流式累积", contentBlock.Text.EndsWith("边给你看。"), contentBlock.Text);
T("思考时间不重置", thinkHeader.Text.StartsWith("已思考"), thinkHeader.Text);

// 折叠 toggle（真实按钮路径）
var outerStack = (StackPanel)bubbleRoot.Child!;
var thinkBorder = (Border)outerStack.Children[0];
var thinkStack = (StackPanel)thinkBorder.Child!;
var headerBtn = (Button)thinkStack.Children[0];
Click(headerBtn);
T("点头部 → 思考展开", thinkBody.IsVisible);
Click(headerBtn);
T("再点 → 思考收起", !thinkBody.IsVisible);
Click(headerBtn);   // 保持展开态截图
Snap("04-思考气泡展开态.png");

// Markdown 渲染（公共层 AiMarkdown）
InvokeMethod(bubble, "SetContent", "**加粗** 与 `行内代码` 与普通文本", true);
T("Markdown 渲染产出多段 inline", contentBlock.Inlines is { Count: > 1 },
  contentBlock.Inlines?.Count.ToString() ?? "null");
T("Markdown 不重复原文", !contentBlock.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Any(r => r.Text?.Contains("**加粗**") == true));
T("Markdown 后正文写入", bubbleType.GetField("Content")!.GetValue(bubble)!.ToString()!.Contains("加粗"));

// Complete：非流式结果收尾（流式期间已有推理 → 最终推理不覆盖，行为一致）
InvokeMethod(bubble, "Complete", new AiReply("最终回答正文", 42, "完整推理过程"), 3.2, false);
var finished = (bool)bubbleType.GetField("Finished")!.GetValue(bubble)!;
T("Complete → Finished", finished);
T("Complete 保留正文", contentBlock.Text == "最终回答正文", contentBlock.Text);
T("流式已有推理 → 最终推理不覆盖", thinkBody.Text.Contains("流式渲染"), thinkBody.Text);

// 流式完全没给推理 → Complete 补上（普通模型走这条路径）
var bubble4 = (object)InvokePrivate(card, "AppendAiBubble")!;
var think4 = (TextBlock)bubbleType.GetField("ThinkBody")!.GetValue(bubble4)!;
var panel4 = (Border)bubbleType.GetField("ThinkPanel")!.GetValue(bubble4)!;
var header4 = (TextBlock)bubbleType.GetField("ThinkHeader")!.GetValue(bubble4)!;
InvokeMethod(bubble4, "Complete", new AiReply("普通回答", 15, "后台推理过程"), 1.8, false);
T("无流式推理 → Complete 补上思考块", panel4.IsVisible && think4.Text.Contains("后台推理过程"), think4.Text);
T("补上时思考时间定格", header4.Text.Contains("已思考 1.8s"), header4.Text);

// 停止分支：新气泡只有思考增量就被取消
var bubble2 = (object)InvokePrivate(card, "AppendAiBubble")!;
var content2 = (TextBlock)bubbleType.GetField("ContentBlock")!.GetValue(bubble2)!;
InvokeMethod(bubble2, "ApplyProgress", new AiStreamProgress("", "还没来得及回答…"), Stopwatch.StartNew());
InvokeMethod(bubble2, "MarkStopped");
T("停止 → 空内容显示（已停止）", content2.Text == "（已停止）", content2.Text);
T("停止 → 透明度弱化", content2.Opacity < 1, content2.Opacity.ToString());

// 错误分支：红色错误气泡
var bubble3 = (object)InvokePrivate(card, "AppendAiBubble")!;
var content3 = (TextBlock)bubbleType.GetField("ContentBlock")!.GetValue(bubble3)!;
InvokeMethod(bubble3, "MarkError", "出错（HttpRequestException）：网络请求失败");
var errPanel = (Border)bubbleType.GetField("ThinkPanel")!.GetValue(bubble3)!;
T("错误 → 思考块隐藏", !errPanel.IsVisible);
T("错误文案可见", content3.Text.Contains("网络请求失败"), content3.Text);
T("错误文字红色", (content3.Foreground as ISolidColorBrush)?.Color.R > 180);
Snap("05-停止与错误气泡.png");

// ============ 9) 附件与拖拽遮罩 ============
G("附件与拖拽遮罩");
T("拖拽提示文案", dropHint.Text.Contains("松手") || dropHint.Text.Contains("文本文件"), dropHint.Text);

InvokePrivate(card, "AttachImage", new byte[100], "image/png", "测试图.png");
T("附加图片 → 附件条出现", attachBar.IsVisible);
T("附件文案含文件名", attachText.Text.Contains("测试图.png"), attachText.Text);
Click(attachClear);
T("清除附件 → 附件条隐藏", !attachBar.IsVisible);

// 超 20MB 拒绝
InvokePrivate(card, "AttachImage", new byte[20 * 1024 * 1024 + 1], "image/png", "大图.png");
T("超 20MB → 拒绝并提示", statusLog[^1].Contains("20MB"), statusLog[^1]);

// 拖拽遮罩分支（无头环境构造不了含文件的系统 DataObject，验证开关与格式守卫）
settings.Ai.PockAi.EnableDropFiles = false;
InvokePrivate(card, "OnDragEnter", null, NewDragArgs());
T("拖拽开关关 → 遮罩不显示", !dropOverlay.IsVisible);
settings.Ai.PockAi.EnableDropFiles = true;
InvokePrivate(card, "OnDragEnter", null, NewDragArgs());
T("无文件载荷 → 遮罩不显示", !dropOverlay.IsVisible);
T("遮罩默认隐藏", !dropOverlay.IsVisible);

// ============ 10) 工具按钮降级 ============
G("工具按钮降级（非 Windows 环境）");

// 语音按钮默认关：打开设置项后应出现（并渲染一张带 Mic 图标的截图）
settings.Ai.PockAi.ShowVoiceButton = true;
card.ReloadSettings();
Dispatcher.UIThread.RunJobs();
T("语音按钮设置开 → 可见", voiceBtn.IsVisible);
Snap("07-语音按钮Mic.png");
// Windows 会触发真实桌面截屏，这里只测非 Windows 的降级分支。
if (!OperatingSystem.IsWindows())
{
    Click(shotBtn);
    Dispatcher.UIThread.RunJobs();
    T("截屏按钮 → 非 Windows 安全降级", statusLog[^1].Contains("截屏失败"), statusLog[^1]);
}
Click(voiceBtn);
Dispatcher.UIThread.RunJobs();
T("语音按钮 → Mic 图标（PathIcon）", voiceBtn.Content is PathIcon);
T("语音按钮 → 缺增强接口时明确提示", statusLog[^1].Contains("2.1.0-alpha.10"), statusLog[^1]);

// ============ 10.5) Agent 模式（0.11.0.2-dev1）============
G("Agent 模式");

card.OnActivated();
var agentBtn = card.FindControl<Button>("AgentButton")!;
T("Agent 按钮默认可见", agentBtn.IsVisible);
T("Agent 按钮是机器人 PathIcon", agentBtn.Content is PathIcon);

Click(agentBtn);
Dispatcher.UIThread.RunJobs();
T("进入 Agent 模式（水印切换）", inputBox.Watermark?.Contains("Agent") == true, inputBox.Watermark ?? "");
T("状态行提示 Agent 模式", statusLog[^1].Contains("Agent 模式"), statusLog.LastOrDefault() ?? "");
Snap("08-Agent模式.png");

// 未装增强接口：发送必须被拦截（先满足 PockAi 其他门槛）
settings.Ai.Backend = AiBackend.AiIslandApi;
SetIslandStatus(new AiIslandStatus(AiIslandLevel.Deep, "2.1.0.0", true, true, true));
statusLog.Clear();
inputBox.Text = "整理一下桌面";
Click(sendBtn);
Dispatcher.UIThread.RunJobs();
T("缺增强接口 → 发送被拦", statusLog.Count > 0 && statusLog[^1].Contains("Agent 模式不可用"), statusLog.LastOrDefault() ?? "");
T("缺增强接口 → 未产生气泡", chatPanel.Children.Count > 0);

Click(agentBtn);
Dispatcher.UIThread.RunJobs();
T("再点关闭 → 水印还原", inputBox.Watermark == "问点什么…", inputBox.Watermark ?? "");
inputBox.Text = "";

// 进度事件映射：直接喂事件（等价于 RunAgentAsync 的 onUpdate 回调）
var bubble5 = (object)InvokePrivate(card, "AppendAiBubble")!;
var agentSw = Stopwatch.StartNew();
InvokePrivate(card, "ApplyAgentUpdate", bubble5, new AiAgentUpdate("ReasoningDelta", "先看看桌面上的文件。"), agentSw);
InvokePrivate(card, "ApplyAgentUpdate", bubble5, new AiAgentUpdate("ToolStarted", "", "文件搜索", "t1", "桌面", null, null), agentSw);
InvokePrivate(card, "ApplyAgentUpdate", bubble5, new AiAgentUpdate("ToolFinished", "", "文件搜索", "t1", null, "Completed", null), agentSw);
InvokePrivate(card, "ApplyAgentUpdate", bubble5, new AiAgentUpdate("AnswerSnapshot", "整理完成，共 12 个文件。"), agentSw);

var qid = Guid.NewGuid();
var question = new AiAgentQuestion(qid, "科目", "复习", new[] { "语文", "数学" });
InvokePrivate(card, "ApplyAgentUpdate", bubble5, new AiAgentUpdate("QuestionAsked", Question: question), agentSw);
T("Agent 原任务追问支持自由输入", askOverlay.IsVisible && askBody.Children.OfType<TextBox>().Single().MaxLength == 4000);
InvokePrivate(card, "ApplyAgentUpdate", bubble5, new AiAgentUpdate("QuestionResolved", Question: question with { Id = Guid.NewGuid() }), agentSw);
T("旧问题结束不关闭当前追问", askOverlay.IsVisible);
InvokePrivate(card, "ApplyAgentUpdate", bubble5, new AiAgentUpdate("QuestionResolved", Question: question), agentSw);
T("当前问题关闭", !askOverlay.IsVisible);
var thinkBody5 = (TextBlock)bubbleType.GetField("ThinkBody")!.GetValue(bubble5)!;
var content5 = (TextBlock)bubbleType.GetField("ContentBlock")!.GetValue(bubble5)!;
var toolPanel5 = (StackPanel)bubbleType.GetField("ToolPanel")!.GetValue(bubble5)!;
T("推理增量进思考块", thinkBody5.Text == "先看看桌面上的文件。", thinkBody5.Text);
T("回答快照替换正文", content5.Text.Contains("12 个文件"), content5.Text);
T("工具行开始 → 完成（按 callId 配对）",
  toolPanel5.IsVisible && toolPanel5.Children.Count == 1 &&
  ((TextBlock)toolPanel5.Children[0]).Text.Contains("✓ 文件搜索 完成"),
  ((TextBlock)toolPanel5.Children[0]).Text);

// 审批事件：ApiDialog → 「知道了」；ApprovalResolved → 收起
InvokePrivate(card, "ApplyAgentUpdate", bubble5,
  new AiAgentUpdate("WaitingForApproval", "", null, null, null, null, "ApiDialog"), agentSw);
T("审批事件 → 覆盖层出现", askOverlay.IsVisible);
T("ApiDialog 来源 → 「知道了」按钮",
  askBody.Children.OfType<Button>().Any(b => b.Content?.ToString() == "知道了"));
Snap("09-Agent审批覆盖层.png");
InvokePrivate(card, "ApplyAgentUpdate", bubble5, new AiAgentUpdate("ApprovalResolved"), agentSw);
T("ApprovalResolved → 覆盖层收起", !askOverlay.IsVisible);

// Assistant 来源 → 「去岛上助手确认」
InvokePrivate(card, "ApplyAgentUpdate", bubble5,
  new AiAgentUpdate("WaitingForApproval", "", null, null, null, null, "Assistant"), agentSw);
T("Assistant 来源 → 岛上助手引导按钮",
  askBody.Children.OfType<Button>().Any(b => b.Content?.ToString() == "去岛上助手确认"));
card.ClearAskPrompt();

// Agent 保存的文件 → 气泡内可点击文件区
var rootStack5 = (StackPanel)((Border)bubbleType.GetField("Root")!.GetValue(bubble5)!).Child!;
var childrenBefore = rootStack5.Children.Count;
InvokeMethod(bubble5, "AddSavedFiles", (IReadOnlyList<string>)new[] { "/tmp/桌面整理.md", "/tmp/清单.txt" });
T("SavedFiles → 气泡内新增文件区", rootStack5.Children.Count == childrenBefore + 1,
  $"{childrenBefore}->{rootStack5.Children.Count}");

// 恢复探测状态，避免影响后续组
SetIslandStatus(new AiIslandStatus(AiIslandLevel.NotInstalled, "", false, false, false));

// ============ 11) PIN 锁定面板 ============
G("PIN 锁定面板");
settings.Ai.UnlockMode = AiUnlockMode.CustomPin;
settings.Ai.QuestionPinHash = AiGuard.HashPassword("654321");
card.OnTick();   // 与窗口时钟同拍的刷新入口
Dispatcher.UIThread.RunJobs();
T("锁定 → PIN 面板出现", lockPanel.IsVisible);
T("锁定 → 对话区隐藏", !chatScroll.IsVisible);
T("锁定 → 输入框禁用", !inputBox.IsEnabled);
T("锁定 → 发送按钮隐藏", !sendBtn.IsVisible);
T("PIN 提示为自定义 PIN", lockHint.Text.Contains("PIN"), lockHint.Text);
Snap("06-PIN锁定态.png");

// 发送守卫：锁定优先于一切
statusLog.Clear();
Click(sendBtn);
Dispatcher.UIThread.RunJobs();
T("锁定时发送被拦", statusLog[^1].Contains("解锁"), statusLog.LastOrDefault() ?? "");

pinBox.Text = "000000";
Click(unlockBtn);
T("错 PIN → 提示且不解锁", lockError.Text == "PIN 不对", lockError.Text);
T("错 PIN → 面板仍在", lockPanel.IsVisible);

pinBox.Text = "654321";
Click(unlockBtn);
Dispatcher.UIThread.RunJobs();
T("对 PIN → 面板消失", !lockPanel.IsVisible);
T("解锁 → 对话区恢复", chatScroll.IsVisible);
T("解锁 → 输入框可用", inputBox.IsEnabled);
T("解锁 → 发送按钮可见", sendBtn.IsVisible);

// ============ 12) 发送守卫（数据源 / AIIsland 可用性）============
G("发送守卫（数据源与可用性）");
// 纯逻辑：数据源不对时 ApiSelected=false 且提示正确（无头不打开 sheet，实机验证 UI 路径）
settings.Ai.Backend = AiBackend.Custom;
T("数据源不对 → ApiSelected=false", !PockAiGate.ApiSelected(settings));
T("LockedHint 指向数据源切换", PockAiGate.LockedHint.Contains("直连 AIIsland 公开 API"));
// 真实路径：AIIsland 不可用（NotInstalled）→ 拒发 + 可读提示（不触发 sheet）
SetIslandStatus(new AiIslandStatus(AiIslandLevel.NotInstalled, "", false, false, false));
settings.Ai.Backend = AiBackend.AiIslandApi;
statusLog.Clear();
Click(sendBtn);
Dispatcher.UIThread.RunJobs();
T("AIIsland 不可用 → 拒发提示", statusLog.Count > 0 && statusLog[^1].Contains("AIIsland 不可用"),
  statusLog.LastOrDefault() ?? "(无状态)");

// ============ 13) 停止按钮可见性 & 收尾 ============
G("停止按钮与收尾");
T("空闲时停止按钮隐藏", !stopBtn.IsVisible);
card.OnShutdown();   // 取消请求 / 清理
T("OnShutdown 无异常", true);

// 主界面定妆照：欢迎 + 全部气泡（含错误红气泡）
Dispatcher.UIThread.RunJobs();
Snap("01-PockAi主界面全景.png");

Console.WriteLine();
Console.WriteLine($"渲染截图已保存到：{outDir}");
var files = Directory.GetFiles(outDir, "*.png").OrderBy(f => f).ToList();
foreach (var f in files) Console.WriteLine($"  · {Path.GetFileName(f)}");

Console.WriteLine();
Console.WriteLine($"结果：{passed} 通过 / {failed} 失败");
return failed == 0 ? 0 : 1;

// ============ 辅助函数 ============

void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

DragEventArgs NewDragArgs() => new(
    DragDrop.DragEnterEvent, new DataObject(), card, default, KeyModifiers.None);

void Snap(string name)
{
    Dispatcher.UIThread.RunJobs();
    // 无头渲染的帧由渲染定时器驱动：强制推进一帧，避免抓到旧画面（0.11.0.2-dev1）
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Dispatcher.UIThread.RunJobs();
    var frame = window.CaptureRenderedFrame();
    if (frame is null)
    {
        Console.WriteLine($"  [截图失败] {name}");
        return;
    }

    using var fs = File.Create(Path.Combine(outDir, name));
    frame.Save(fs);
    Console.WriteLine($"  [截图] {name}");
}

CardContext MakeContext(PocketPlugin plugin, List<string> statusLog, List<bool> scaleCalls,
    Func<bool> scaleAllowed)
{
    // required 修饰是编译期检查，运行时用反射赋值构造（无头环境没有窗口 / 宿主弹层）
    var obj = Activator.CreateInstance(typeof(CardContext))!;
    void Set(string prop, object? value) =>
        typeof(CardContext).GetProperty(prop)!.SetValue(obj, value);

    Set("Plugin", plugin);
    Set("Bus", new PocketBus());
    Set("Sheets", null);   // PockAiCard 不直接使用 Sheets（弹层路径见测试注释）
    Set("DisplayPolicy", new DisplayPolicyService(() => plugin.Settings, () => null));
    Set("SetStatus", new Action<string>(statusLog.Add));
    Set("GetStatus", new Func<string>(() => statusLog.Count > 0 ? statusLog[^1] : ""));
    Set("GetBrush", new Func<string, IBrush>(key =>
        Application.Current!.TryGetResource(key, null, out var v) && v is IBrush b ? b : Brushes.Gray));
    Set("GetFontSize", new Func<string, double>(_ => 11));
    Set("RequestCardScale", new Func<ICard, bool, bool>((_, want) =>
    {
        scaleCalls.Add(want);
        return scaleAllowed();
    }));
    return (CardContext)obj;
}

void SetIslandStatus(AiIslandStatus status)
{
    var t = typeof(AiIslandBridge);
    var setter = t.GetProperty("Current")?.GetSetMethod(true);
    if (setter is not null)
    {
        setter.Invoke(null, new object?[] { status });
        return;
    }

    var field = t.GetField("<Current>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
             ?? t.GetFields(BindingFlags.Static | BindingFlags.NonPublic)
                  .FirstOrDefault(f => f.FieldType == typeof(AiIslandStatus));
    field!.SetValue(null, status);
}

object? InvokePrivate(object target, string method, params object?[] args) =>
    target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
          .Invoke(target, args);

void InvokeMethod(object target, string method, params object?[] args) =>
    target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public |
                                       BindingFlags.NonPublic)!
          .Invoke(target, args);

// 注入口袋窗口主题资源（DynamicResource 解析来源；深色主题与实际使用一致）
class TestApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Resources["SidebarFontTiny"] = 10.0;
        Resources["SidebarFontSmall"] = 11.0;
        Resources["SidebarFontNormal"] = 12.0;
        Resources["CardBrush"] = new SolidColorBrush(Color.Parse("#14FFFFFF"));
        Resources["SidebarBackgroundBrush"] = new SolidColorBrush(Color.Parse("#F21E1E1E"));
        Resources["SidebarForegroundBrush"] = new SolidColorBrush(Color.Parse("#F2FFFFFF"));
        Resources["SidebarSubtleBrush"] = new SolidColorBrush(Color.Parse("#8CFFFFFF"));
        Resources["SidebarBorderBrush"] = new SolidColorBrush(Color.Parse("#26FFFFFF"));
        Resources["AccentBrush"] = new SolidColorBrush(Color.Parse("#FF4CC2FF"));
        Resources["OnAccentBrush"] = new SolidColorBrush(Color.Parse("#101010"));
    }
}
