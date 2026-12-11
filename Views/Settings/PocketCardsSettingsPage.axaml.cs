using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Services.Settings;

namespace ClassSidePocket.Views.Settings;

/// <summary>
/// ClassSidePocket 的「卡片设置」页（0.10-dev 由「卡片与提醒」+「AI 问答」合并而来），
/// 四个标签页：通用（下课提示 / 时间卡片）、通知与提醒、AI 问答、课表。
/// 除 AI 问答外全部即时生效；AI 出于安全考虑保留手动「保存 AI 设置」。
/// </summary>
[SettingsPageInfo("classisland.pocket.cards", "卡片设置", SettingsPageCategory.External)]
[Group(SettingsGroup.Id)]
public partial class PocketCardsSettingsPage : SettingsPageBase
{
    private bool _loading;

    public PocketCardsSettingsPage()
    {
        InitializeComponent();
        WireSliders();

        _loading = true;
        LoadValues();
        _loading = false;

        // LiveApply 挂在页面级冒泡事件上；ApplyLive 只写「通用 / 通知 / 课表」的控件，
        // AI 字段走手动保存（SaveAi_OnClick），避免绕过锁定态与密码校验
        LiveApply.Hook(this, () => _loading, ApplyLive);
    }

    private static PocketSettings? Settings => PocketPlugin.Current?.Settings;

    private void WireSliders()
    {
        ClockSizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                ClockSizeValueText.Text = $"{ClockSizeSlider.Value:0}";
            }
        };
        DateSizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                DateSizeValueText.Text = $"{DateSizeSlider.Value:0}";
            }
        };
        WeatherSizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                WeatherSizeValueText.Text = $"{WeatherSizeSlider.Value:0}";
            }
        };
        NoticeSpeedSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                NoticeSpeedValueText.Text = $"{NoticeSpeedSlider.Value:0.0}×";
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

        var clock = settings.Clock;
        var timetable = settings.Timetable;

        ClassEndCheck.IsChecked = settings.Reminder.EnableClassEndNotice;
        ClassEndDelayBox.Text = settings.Reminder.DelayMinutes.ToString();
        ClassEndRepeatBox.Text = settings.Reminder.RepeatCount.ToString();
        ClassEndSecondsBox.Text = settings.Reminder.DisplaySeconds.ToString();
        ClassEndPeriodBox.Text = settings.Reminder.StopAfterPeriod.ToString();
        ClassEndTextBox.Text = settings.Reminder.Text;

        NoticeAnimCombo.SelectedIndex = settings.Notice.Animation == NoticeAnimation.Scroll ? 0 : 1;
        NoticeSpeedSlider.Value = settings.Notice.Speed;
        NoticeTickerCheck.IsChecked = settings.Notice.ShowTicker;
        NoticeSendCheck.IsChecked = settings.Notice.SendToClassIsland;
        NoticeSecondsBox.Text = settings.Notice.DisplaySeconds.ToString();
        NoticeLoopPeriodBox.Text = settings.Notice.DefaultStopAfterPeriod.ToString();
        NoticeMaskCheck.IsChecked = settings.Notice.UseMask;
        IslandRotateSecondsBox.Text = Math.Clamp(settings.Notice.IslandRotateSeconds, 2, 120).ToString();

        ClockShowCheck.IsChecked = clock.ShowClock;
        Clock24Check.IsChecked = clock.Use24Hour;
        ClockSecondsCheck.IsChecked = clock.ShowSeconds;
        ClockDateCheck.IsChecked = clock.ShowDate;
        ClockWeekdayCheck.IsChecked = clock.ShowWeekday;
        ClockWeatherCheck.IsChecked = clock.ShowWeather;
        ClockSizeSlider.Value = Math.Clamp(clock.FontSize, 16, 96);
        DateSizeSlider.Value = Math.Clamp(clock.DateFontSize, 8, 32);
        WeatherSizeSlider.Value = Math.Clamp(clock.WeatherFontSize, 8, 32);

        LoadTimetable(timetable);
        LoadAi(settings);

        ClockSizeValueText.Text = $"{ClockSizeSlider.Value:0}";
        DateSizeValueText.Text = $"{DateSizeSlider.Value:0}";
        WeatherSizeValueText.Text = $"{WeatherSizeSlider.Value:0}";
        NoticeSpeedValueText.Text = $"{NoticeSpeedSlider.Value:0.0}×";
    }

    private void LoadTimetable(TimetableSettings timetable)
    {
        FeatureTimetableCheck.IsChecked = Settings?.Features.Timetable == true;
        TimetableWidthBox.Text = timetable.TimetableWidth.ToString("0");
        TimetableHeightBox.Text = timetable.TimetableHeight.ToString("0");
        TimetableFontScaleBox.Text = Math.Clamp((int)Math.Round(timetable.FontScale * 100), 70, 180).ToString();
        ShowProgressCheck.IsChecked = timetable.ShowProgress;
        ShowBreakRowsCheck.IsChecked = timetable.ShowBreakRows;
        ShowBreakCountdownCheck.IsChecked = timetable.ShowBreakCountdown;
        HideFinishedCheck.IsChecked = timetable.HideFinishedLessons;
        NameStyleCombo.SelectedIndex = Math.Clamp(timetable.NameStyle, 0, 1);
        TomorrowModeCombo.SelectedIndex = Math.Clamp(timetable.TomorrowMode, 0, 2);
    }

    private void LoadAi(PocketSettings settings)
    {
        var ai = settings.Ai;

        AiBackendCombo.SelectedIndex = Math.Clamp((int)ai.EffectiveBackend, 0, 2);
        AiIslandDetectCheck.IsChecked = ai.DetectAiIslandOnStartup;
        UpdateAiIslandUi();
        AiEndpointBox.Text = ai.Endpoint;
        AiKeyBox.Text = ai.ApiKey;
        AiModelBox.Text = ai.Model;
        AiPromptBox.Text = ai.SystemPrompt;
        AiDailyBox.Text = ai.DailyTokenLimit.ToString();
        AiMonthlyBox.Text = ai.MonthlyTokenLimit.ToString();
        AiUsageText.Text = $"当前用量：{AiGuard.DescribeUsage(settings)}。填 0 表示不限制。";

        AiUnlockModeCombo.SelectedIndex = (int)ai.UnlockMode;
        AiPinBox.Text = "";
        AiUnlockMinutesBox.Text = ai.UnlockMinutes.ToString();
        UpdateAiUnlockFieldsEnabled();

        // 设了管理密码就先锁住 AI 区域的输入
        var locked = AiGuard.HasAdminPassword(settings);
        var unlocked = AdminUnlockSession.IsUnlocked;
        AiLockPanel.IsVisible = locked && !unlocked;
        AiFieldsPanel.IsEnabled = !locked || unlocked;
        AiPasswordBox.Text = "";
    }

    /// <summary>
    /// 刷新 AIIsland 状态行与 2.0+ 快捷入口（0.10.10.0，只读检测）。
    /// </summary>
    private void UpdateAiIslandUi()
    {
        var status = AiIslandBridge.Current;
        if (status.Level == AiIslandLevel.Unknown)
        {
            status = AiIslandBridge.Refresh();
        }

        AiIslandStatusText.Text = status.Usable && !status.ServiceAvailable
            ? $"{status.Summary}（服务未注册，重启 ClassIsland 后再试）"
            : status.Summary;
        AiIslandLinksPanel.IsVisible = status.Level == AiIslandLevel.Deep;
        PockAiTeaserText.IsVisible = status.Level == AiIslandLevel.Deep; // 彩蛋：仅 2.0.0.0+ 可见

        // 未安装 / 版本过低时「直连 AIIsland 公开 API」不可选（需求：选项旁给出原因）
        AiBackendIslandItem.IsEnabled = status.Usable;
        AiBackendIslandItem.Content = status.Usable
            ? "直连 AIIsland 公开 API（Key 由 AIIsland 管理）"
            : $"直连 AIIsland 公开 API（不可用：{status.Summary}）";
    }

    private void RefreshAiIsland_OnClick(object? sender, RoutedEventArgs e)
    {
        var status = AiIslandBridge.Refresh();
        UpdateAiIslandUi();
        AiSaveStatusText.Text = status.Usable ? "已重新读取 AIIsland 信息" : status.Summary;
    }

    private void OpenAiIslandSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!AiIslandBridge.OpenSettingsPage())
        {
            AiSaveStatusText.Text = "打不开 AIIsland 设置页";
        }
    }

    private void OpenAiIslandWindow_OnClick(object? sender, RoutedEventArgs e)
    {
        AiSaveStatusText.Text = AiIslandBridge.TryOpenAssistantWindow()
            ? "已打开 AIIsland 助手"
            : "打不开 AIIsland 助手：未安装 / 未启用 / 版本过低";
    }

    private void ApplyLive()
    {
        var plugin = PocketPlugin.Current;
        var settings = plugin?.Settings;
        if (plugin is null || settings is null)
        {
            return;
        }

        settings.Reminder.EnableClassEndNotice = ClassEndCheck.IsChecked == true;
        settings.Reminder.DelayMinutes = Math.Clamp(LiveApply.ParseInt(ClassEndDelayBox.Text, 0), 0, 120);
        settings.Reminder.RepeatCount = Math.Clamp(LiveApply.ParseInt(ClassEndRepeatBox.Text, 1), 1, 10);
        settings.Reminder.DisplaySeconds = Math.Clamp(LiveApply.ParseInt(ClassEndSecondsBox.Text, 0), 0, 120);
        settings.Reminder.StopAfterPeriod = LiveApply.ParseLimit(ClassEndPeriodBox.Text);
        settings.Reminder.Text = string.IsNullOrWhiteSpace(ClassEndTextBox.Text)
            ? "第 {period} 节课下课了，休息一下"
            : ClassEndTextBox.Text!.Trim();

        settings.Notice.Animation = NoticeAnimCombo.SelectedIndex == 0
            ? NoticeAnimation.Scroll
            : NoticeAnimation.TypewriterScroll;
        settings.Notice.Speed = NoticeSpeedSlider.Value;
        settings.Notice.ShowTicker = NoticeTickerCheck.IsChecked == true;
        settings.Notice.SendToClassIsland = NoticeSendCheck.IsChecked == true;
        settings.Notice.DisplaySeconds = Math.Clamp(LiveApply.ParseInt(NoticeSecondsBox.Text, 6), 2, 120);
        settings.Notice.DefaultStopAfterPeriod = Math.Clamp(LiveApply.ParseLimit(NoticeLoopPeriodBox.Text), 0, 20);
        settings.Notice.UseMask = NoticeMaskCheck.IsChecked == true;
        settings.Notice.IslandRotateSeconds = Math.Clamp(LiveApply.ParseInt(IslandRotateSecondsBox.Text, 6), 2, 120);

        var clock = settings.Clock;
        clock.ShowClock = ClockShowCheck.IsChecked == true;
        clock.Use24Hour = Clock24Check.IsChecked == true;
        clock.ShowSeconds = ClockSecondsCheck.IsChecked == true;
        clock.ShowDate = ClockDateCheck.IsChecked == true;
        clock.ShowWeekday = ClockWeekdayCheck.IsChecked == true;
        clock.ShowWeather = ClockWeatherCheck.IsChecked == true;
        clock.FontSize = ClockSizeSlider.Value;
        clock.DateFontSize = DateSizeSlider.Value;
        clock.WeatherFontSize = WeatherSizeSlider.Value;

        ApplyTimetableLive(settings, saveAndApply: true);

        plugin.SaveSettings();
        plugin.ApplyAppearance();
        plugin.ApplyRuntimeSettings();

        SaveStatusText.Text = "已自动保存";
    }

    /// <summary>
    /// 课表段的写回。saveAndApply = false 时不落盘不套尺寸（给「应用尺寸」按钮的独立流程用）。
    /// </summary>
    private void ApplyTimetableLive(PocketSettings settings, bool saveAndApply)
    {
        var timetable = settings.Timetable;
        if (FeatureTimetableCheck.IsChecked is { } enabled)
        {
            settings.Features.Timetable = enabled;
        }

        timetable.TimetableWidth = Math.Clamp(LiveApply.ParseInt(TimetableWidthBox.Text, 360), 240, 1200);
        timetable.TimetableHeight = Math.Clamp(LiveApply.ParseInt(TimetableHeightBox.Text, 620), 260, 1600);
        timetable.FontScale = Math.Clamp(LiveApply.ParseInt(TimetableFontScaleBox.Text, 100), 70, 180) / 100.0;
        timetable.ShowProgress = ShowProgressCheck.IsChecked == true;
        timetable.ShowBreakRows = ShowBreakRowsCheck.IsChecked == true;
        timetable.ShowBreakCountdown = ShowBreakCountdownCheck.IsChecked == true;
        timetable.HideFinishedLessons = HideFinishedCheck.IsChecked == true;
        timetable.NameStyle = NameStyleCombo.SelectedIndex;
        timetable.TomorrowMode = Math.Clamp(TomorrowModeCombo.SelectedIndex, 0, 2);

        if (saveAndApply)
        {
            return;
        }

        var plugin = PocketPlugin.Current;
        if (plugin is null)
        {
            return;
        }

        plugin.SaveSettings();
        plugin.ApplyRuntimeSettings();
        plugin.ApplyWindowMetrics(force: true);
        SaveStatusText.Text = "课表尺寸已应用";
    }

    private void ApplyTimetableSize_OnClick(object? sender, RoutedEventArgs e)
    {
        var settings = Settings;
        if (settings is null)
        {
            return;
        }

        ApplyTimetableLive(settings, saveAndApply: false);
    }

    /// <summary>
    /// 「无锁」时 PIN 和可用时间都灰掉；「与管理密码相同」只能改时间；「单独 PIN」两个都能改。
    /// </summary>
    private void UpdateAiUnlockFieldsEnabled()
    {
        var mode = AiUnlockModeCombo.SelectedIndex;
        AiPinBox.IsEnabled = mode == (int)AiUnlockMode.CustomPin;
        AiUnlockMinutesBox.IsEnabled = mode is (int)AiUnlockMode.SameAsAdmin or (int)AiUnlockMode.CustomPin;
    }

    private void AiUnlockMode_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => UpdateAiUnlockFieldsEnabled();

    private void UnlockAi_OnClick(object? sender, RoutedEventArgs e)
    {
        var settings = Settings;
        if (settings is null)
        {
            return;
        }

        if (!AiGuard.VerifyAdminPassword(settings, AiUnlockBox.Text ?? ""))
        {
            AiSaveStatusText.Text = "AI 管理密码不对";
            return;
        }

        AdminUnlockSession.Unlock();
        AiUnlockBox.Text = "";
        AiLockPanel.IsVisible = false;
        AiFieldsPanel.IsEnabled = true;
        AiSaveStatusText.Text = "已解锁";
    }

    private void ClearAiPassword_OnClick(object? sender, RoutedEventArgs e)
    {
        var settings = Settings;
        if (settings is null)
        {
            return;
        }

        if (AiGuard.HasAdminPassword(settings) && !AdminUnlockSession.IsUnlocked)
        {
            AiSaveStatusText.Text = "请先输入 AI 管理密码解锁，再清除密码";
            return;
        }

        settings.AdminPasswordHash = "";
        AdminUnlockSession.Unlock();
        AiLockPanel.IsVisible = false;
        AiFieldsPanel.IsEnabled = true;
        AiPasswordBox.Text = "";
        AiSaveStatusText.Text = "已清除管理密码（点「保存 AI 设置」后生效）";
    }

    private void SaveAi_OnClick(object? sender, RoutedEventArgs e)
    {
        var plugin = PocketPlugin.Current;
        var settings = plugin?.Settings;
        if (plugin is null || settings is null)
        {
            return;
        }

        var ai = settings.Ai;

        // AI 区域被锁住时不写回，避免把加密后的 Key 覆盖成空值
        if (AiFieldsPanel.IsEnabled)
        {
            var backend = (AiBackend)Math.Clamp(AiBackendCombo.SelectedIndex, 0, 2);
            ai.Backend = backend;
            // 旧字段同步维护，回滚旧版本时「跟随 AIIsland」不丢
            ai.FollowAiIsland = backend == AiBackend.FollowConfig;
            ai.DetectAiIslandOnStartup = AiIslandDetectCheck.IsChecked == true;
            ai.Endpoint = string.IsNullOrWhiteSpace(AiEndpointBox.Text)
                ? "https://api.deepseek.com/chat/completions"
                : AiEndpointBox.Text!.Trim();
            ai.ApiKey = AiKeyBox.Text?.Trim() ?? "";
            ai.Model = string.IsNullOrWhiteSpace(AiModelBox.Text) ? "deepseek-chat" : AiModelBox.Text!.Trim();
            ai.SystemPrompt = AiPromptBox.Text?.Trim() ?? "";
            ai.DailyTokenLimit = ParseLimit(AiDailyBox.Text);
            ai.MonthlyTokenLimit = ParseLimit(AiMonthlyBox.Text);

            var mode = AiUnlockModeCombo.SelectedIndex switch
            {
                (int)AiUnlockMode.SameAsAdmin => AiUnlockMode.SameAsAdmin,
                (int)AiUnlockMode.CustomPin => AiUnlockMode.CustomPin,
                _ => AiUnlockMode.None
            };

            var pin = AiPinBox.Text?.Trim() ?? "";
            if (mode == AiUnlockMode.CustomPin && pin.Length > 0)
            {
                if (!AiGuard.IsValidPasswordFormat(pin))
                {
                    AiSaveStatusText.Text = "PIN 必须是六位数字";
                    return;
                }

                ai.QuestionPinHash = AiGuard.HashPassword(pin);
                AiPinBox.Text = "";
            }

            ai.UnlockMode = mode;
            ai.UnlockMinutes = Math.Clamp(LiveApply.ParseInt(AiUnlockMinutesBox.Text, 10), 0, 240);

            var password = AiPasswordBox.Text?.Trim() ?? "";
            if (password.Length > 0)
            {
                if (!AiGuard.IsValidPasswordFormat(password))
                {
                    AiSaveStatusText.Text = "AI 管理密码必须是六位数字";
                    return;
                }

                settings.AdminPasswordHash = AiGuard.HashPassword(password);
                AiPasswordBox.Text = "";
                AdminUnlockSession.Unlock();
            }

            // 选了「与 AI 管理密码相同」却没设过密码，等于没锁，必须拦住
            if (mode == AiUnlockMode.SameAsAdmin && !AiGuard.HasAdminPassword(settings))
            {
                AiSaveStatusText.Text = "选「与 AI 管理密码相同」时，请先在上面设置一个六位 AI 管理密码";
                return;
            }

            if (mode == AiUnlockMode.None)
            {
                AiUnlockSession.Lock();
            }
        }

        plugin.SaveSettings();
        plugin.ApplyAppearance();

        AiSaveStatusText.Text = AiFieldsPanel.IsEnabled
            ? "AI 设置已保存"
            : "已保存（AI 设置处于锁定状态，本次未改动）";
    }

    private static int ParseLimit(string? text)
        => int.TryParse(text, out var value) && value > 0 ? value : 0;
}
