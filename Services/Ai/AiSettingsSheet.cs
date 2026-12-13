using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ClassSidePocket.Cards;
using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// AI 设置表单（0.11.0.0-dev.1 从 AiCard 抽出）：传统 AI 问答卡与 PockAi 问答卡共用同一份
/// 设置界面——数据源、连接、提示词、限额、解锁方式之外，新增 PockAi 问答小节。
/// </summary>
public static class AiSettingsSheet
{
    /// <summary>
    /// 打开 AI 设置。设了 AI 管理密码且未解锁时，先走密码验证。
    /// </summary>
    /// <param name="onSaved">保存成功后回调（卡片刷新状态行 / 锁状态）。</param>
    public static void Open(CardContext ctx, Action onSaved)
    {
        // 管理密码保护接口、Key、限额、PIN 这些敏感项
        if (AiGuard.HasAdminPassword(ctx.Plugin.Settings) && !AdminUnlockSession.IsUnlocked)
        {
            OpenAdminPasswordSheet(ctx, onSaved);
            return;
        }

        ShowSettingsSheet(ctx, onSaved);
    }

    private static void OpenAdminPasswordSheet(CardContext ctx, Action onSaved)
    {
        var (field, getPassword) = ctx.Sheets.TextField("AI 管理密码", "", "••••••", password: true, numeric: true);

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(ctx.Sheets.Hint("只有 AI 设置被锁住了，输入 AI 管理密码后才能修改接口、Key 和限额；其它功能不受影响。"));
        body.Children.Add(field);

        ctx.Sheets.Open("解锁 AI 设置", body, () =>
        {
            if (!AiGuard.VerifyAdminPassword(ctx.Plugin.Settings, getPassword()))
            {
                ctx.SetStatus("密码不对");
                return;
            }

            AdminUnlockSession.Unlock();
            ShowSettingsSheet(ctx, onSaved);
        }, "解锁");
    }

    private static void ShowSettingsSheet(CardContext ctx, Action onSaved)
    {
        var settings = ctx.Plugin.Settings;
        var config = settings.Ai;
        var body = new StackPanel { Spacing = 6 };

        body.Children.Add(ctx.Sheets.Section("数据来源"));

        // 三轨数据源（自定义 API / 跟随 AIIsland 配置 / 直连 AIIsland 公开 API）
        var backendCombo = new ComboBox
        {
            FontSize = 12,
            MinHeight = 30,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = Math.Clamp((int)config.EffectiveBackend, 0, 2)
        };
        backendCombo.Items.Add(new ComboBoxItem { Content = "自定义 API（用下面填写的接口和 Key）" });
        backendCombo.Items.Add(new ComboBoxItem { Content = "跟随 AIIsland 配置（实时读 aisettings.json）" });
        // 未安装 / 版本过低时不可选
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
        var pockAiSwitch = new CheckBox
        {
            Content = "启用 PockAi 问答（替换传统 AI 问答卡）",
            IsChecked = config.PockAi.Enabled,
            IsEnabled = AiIslandBridge.Current.Level == AiIslandLevel.Deep,
            FontSize = 11,
            Margin = new Avalonia.Thickness(0, 2, 0, 0)
        };
        var pockAiHint = new TextBlock
        {
            Text = PockAiGate.VersionHint,
            FontSize = 10,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap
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
            pockAiSwitch.IsEnabled = snapshot.Level == AiIslandLevel.Deep;
            pockAiHint.Text = PockAiGate.VersionHint;
            ctx.SetStatus(snapshot.Usable ? "已重新读取 AIIsland 信息" : snapshot.Summary);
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
                ctx.SetStatus("打不开 AIIsland 设置页");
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
            ctx.SetStatus(AiIslandBridge.TryOpenAssistantWindow()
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

        var (detectIslandField, getDetectIsland) = ctx.Sheets.CheckField(
            "启动时检测 AIIsland（只读版本号，不修改它任何设置）", config.DetectAiIslandOnStartup);
        body.Children.Add(detectIslandField);
        body.Children.Add(ctx.Sheets.Hint(
            "直连 API 由 AIIsland 管理 Key 与模型，按单轮问答调用（不带本卡历史）；下面填写的接口 / Key 只在「自定义 API」下生效，三种方式互不干扰。"));

        body.Children.Add(ctx.Sheets.Section("PockAi 问答"));
        body.Children.Add(ctx.Sheets.Hint(
            "PockAi 是 AIIsland 2.0+ 的深度联动界面（思考过程 / Agent 交互）。启用后需要把数据源切到「直连 AIIsland 公开 API」，卡片菜单里才会用它替换传统 AI 问答。"));
        body.Children.Add(pockAiSwitch);
        body.Children.Add(pockAiHint);

        var (scaleField, getScale) = ctx.Sheets.TextField(
            "放大比例（点放大按钮时宽高各乘这个倍数，1.2 ~ 2.5）",
            config.PockAi.ExpandScale.ToString("0.##"),
            "1.5");
        var (screenshotField, getScreenshot) = ctx.Sheets.CheckField(
            "输入框左侧显示「截屏识别」按钮", config.PockAi.ShowScreenshotButton);
        var (voiceField, getVoice) = ctx.Sheets.CheckField(
            "输入框左侧显示麦克风按钮（点按录音，AIIsland 2.1+ 本地转写）", config.PockAi.ShowVoiceButton);
        var (agentField, getAgent) = ctx.Sheets.CheckField(
            "输入框左侧显示 Agent 按钮（任务交给岛上助手执行，需 AIIsland 2.1.0-alpha.10+）",
            config.PockAi.ShowAgentButton);
        var (dropField, getDrop) = ctx.Sheets.CheckField(
            "允许把文件拖进对话区上传", config.PockAi.EnableDropFiles);
        var (askField, getAsk) = ctx.Sheets.CheckField(
            "信息不足时用选项追问（普通问答；Agent 审批不受影响）", config.PockAi.EnableAskUser);
        body.Children.Add(scaleField);
        body.Children.Add(screenshotField);
        body.Children.Add(voiceField);
        body.Children.Add(agentField);
        body.Children.Add(dropField);
        body.Children.Add(askField);

        body.Children.Add(ctx.Sheets.Section("连接"));
        var (endpointField, getEndpoint) = ctx.Sheets.TextField("接口地址", config.Endpoint, "…/chat/completions");
        var (keyField, getKey) = ctx.Sheets.TextField("API Key", config.ApiKey, "", password: true);
        var (modelField, getModel) = ctx.Sheets.TextField("模型", config.Model, "deepseek-chat");
        body.Children.Add(endpointField);
        body.Children.Add(keyField);
        body.Children.Add(modelField);

        body.Children.Add(ctx.Sheets.Section("提示词"));
        body.Children.Add(ctx.Sheets.Hint("作为 system 消息发在对话最前面，控制 AI 的语气和范围。"));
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

        body.Children.Add(ctx.Sheets.Section("回复样式"));
        var (markdownCheck, getMarkdown) = ctx.Sheets.CheckField("按 Markdown 渲染回复（加粗 / 列表 / 代码块等）",
            config.RenderMarkdown);
        body.Children.Add(markdownCheck);
        body.Children.Add(ctx.Sheets.Hint("关闭后回复按普通文本原样显示。"));

        body.Children.Add(ctx.Sheets.Section("用量限额"));
        body.Children.Add(ctx.Sheets.Hint($"当前：{AiGuard.DescribeUsage(ctx.Plugin.Settings)}。填 0 表示不限制。"));
        var (dayField, getDay) = ctx.Sheets.TextField("单日上限（token）", config.DailyTokenLimit.ToString(), "0 = 不限", numeric: true);
        var (monthField, getMonth) = ctx.Sheets.TextField("每月上限（token）", config.MonthlyTokenLimit.ToString(), "0 = 不限", numeric: true);
        body.Children.Add(dayField);
        body.Children.Add(monthField);

        body.Children.Add(ctx.Sheets.Section("解锁方式"));
        body.Children.Add(ctx.Sheets.Hint("锁定后，侧边栏里要输入 PIN 才能提问；解锁时长到了会自动重新上锁。"));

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

        var (pinField, getPin) = ctx.Sheets.TextField(
            "AI 问答 PIN",
            "",
            AiGuard.HasCustomPin(config) ? "已设置，留空则不修改" : "六位数字",
            password: true,
            numeric: true);

        var (minutesField, getMinutes) = ctx.Sheets.TextField(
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

        body.Children.Add(ctx.Sheets.Section("AI 管理密码"));
        body.Children.Add(ctx.Sheets.Hint(AiGuard.HasAdminPassword(ctx.Plugin.Settings)
            ? "已设置 AI 管理密码。要换密码直接填新的六位数。"
            : "只保护 AI 问答设置：设了六位密码后，改接口和 Key 要先解锁；其它功能不需要密码。"));
        var (passwordField, getPassword) = ctx.Sheets.TextField("AI 管理密码", "", "留空则不修改", password: true, numeric: true);
        body.Children.Add(passwordField);

        ctx.Sheets.Open("AI 设置", body, () =>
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

            // PockAi 小节（0.11.0.0-dev.1）
            config.PockAi.Enabled = pockAiSwitch.IsChecked == true;
            config.PockAi.ExpandScale = ParseScale(getScale());
            config.PockAi.ShowScreenshotButton = getScreenshot();
            config.PockAi.ShowVoiceButton = getVoice();
            config.PockAi.ShowAgentButton = getAgent();
            config.PockAi.EnableDropFiles = getDrop();
            config.PockAi.EnableAskUser = getAsk();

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
                        ctx.SetStatus("PIN 必须是六位数字");
                        return;
                    }

                    config.QuestionPinHash = AiGuard.HashPassword(newPin);
                }
                else if (!AiGuard.HasCustomPin(config))
                {
                    ctx.SetStatus("请先设置 AI 问答 PIN");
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
                    ctx.SetStatus("AI 管理密码必须是六位数字");
                    return;
                }

                ctx.Plugin.Settings.AdminPasswordHash = AiGuard.HashPassword(newPassword);
                AdminUnlockSession.Unlock();
            }

            // 选了「与 AI 管理密码相同」却没设过密码，等于没锁
            if (mode == AiUnlockMode.SameAsAdmin && !AiGuard.HasAdminPassword(ctx.Plugin.Settings))
            {
                ctx.SetStatus("请先设置一个六位 AI 管理密码，再选「与 AI 管理密码相同」");
                return;
            }

            // 从「需要解锁」切成「无锁」时，把残留状态清掉
            if (mode == AiUnlockMode.None)
            {
                AiUnlockSession.Lock();
            }

            ctx.Plugin.SaveSettings();
            onSaved();

            // 菜单需要按新条件重建（PockAi 开关 / 数据源都可能改变卡片显隐）
            ctx.Plugin.ApplyRuntimeSettings();

            ctx.SetStatus(config.EffectiveBackend switch
            {
                AiBackend.FollowConfig => "已保存，正在跟随 AIIsland 配置",
                AiBackend.AiIslandApi => "已保存，AI 走 AIIsland 公开 API",
                _ => "AI 设置已保存"
            });
            ctx.Sheets.Close();
        }, "保存",
            AiGuard.HasAdminPassword(ctx.Plugin.Settings) ? "清除 AI 管理密码" : null,
            () =>
            {
                ctx.Plugin.Settings.AdminPasswordHash = "";
                AdminUnlockSession.Unlock();
                ctx.Plugin.SaveSettings();
                ctx.SetStatus("已清除 AI 管理密码");
                ShowSettingsSheet(ctx, onSaved);
            });
    }

    private static int ParseLimit(string text) => Math.Max(ParseInt(text), 0);

    private static int ParseInt(string text) => int.TryParse(text, out var value) ? value : 0;

    /// <summary>放大比例解析：夹在 1.2 ~ 2.5，非法输入回落到 1.5。</summary>
    private static double ParseScale(string text)
    {
        if (!double.TryParse(text, out var value))
        {
            return 1.5;
        }

        return Math.Clamp(value, 1.2, 2.5);
    }
}
