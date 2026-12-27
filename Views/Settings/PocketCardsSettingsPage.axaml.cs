using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Services.Duty;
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
    private bool _clearAdminPassword;

    public PocketCardsSettingsPage()
    {
        InitializeComponent();
        SettingsLayout.Connect(this, LayoutToggle, FeatureTimetableCheck);
        SettingsNavigation.Connect(CardsTabControl, CategoryPages, SelectionIndicator, SaveHint);
        CardsTabControl.SizeChanged += (_, e) =>
            NoticeTab.Content = e.NewSize.Width < 360 ? "通知" : "通知与提醒";
        WireSliders();

        _loading = true;
        LoadValues();
        _loading = false;

        // LiveApply 挂在页面级冒泡事件上；ApplyLive 只写「通用 / 通知 / 课表」的控件，
        // AI 字段走手动保存（SaveAi_OnClick），避免绕过锁定态与密码校验
        LiveApply.Hook(this, () => _loading, ApplyLive, () => CardsTabControl.SelectedIndex == 2);
        foreach (var box in new[] { ClassEndDelayBox, ClassEndRepeatBox, ClassEndSecondsBox, ClassEndPeriodBox,
                     NoticeSecondsBox, NoticeLoopPeriodBox, IslandRotateSecondsBox, TimetableWidthBox,
                     TimetableHeightBox, TimetableFontScaleBox })
        {
            box.LostFocus += (_, _) => { if (!_loading) ApplyNumbers(); };
        }
        ShowBreakRowsCheck.IsCheckedChanged += (_, _) => ShowBreakCountdownCheck.IsEnabled = ShowBreakRowsCheck.IsChecked == true;
        ShowBreakCountdownCheck.IsEnabled = ShowBreakRowsCheck.IsChecked == true;
    }

    private static PocketSettings? Settings => PocketPlugin.Current?.Settings;

    private void WireSliders()
    {
        // 0.12.0.2（BUGS-2026-12-12 #5）：AI 卡字号缩放读数（数值随「保存」按钮写回，AI 区是手动保存）
        AiFontScaleSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                AiFontScaleValueText.Text = $"{AiFontScaleSlider.Value:0.00}×";
            }
        };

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
        LoadDuty();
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

    private void LoadDuty()
    {
        FeatureDutyCheck.IsChecked = Settings?.Features.Duty == true;
        DutyModeCombo.SelectedIndex = Math.Clamp(Settings?.Duty.DisplayMode ?? 0, 0, 2);
        RefreshDutyStatus();
    }

    private void RefreshDutyStatus()
    {
        var status = DutyIslandBridge.Refresh();
        DutyStatusText.Text = status.Summary;
    }

    private void DutyDetect_OnClick(object? sender, RoutedEventArgs e)
        => RefreshDutyStatus();

    private void DutyOpenSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!DutyIslandBridge.OpenSettingsPage())
        {
            DutyStatusText.Text = "打不开 DutyIsland 设置页";
        }
    }

    private void LoadAi(PocketSettings settings)
    {
        var ai = settings.Ai;

        // 0.12.0.2（BUGS-2026-12-12 #5）：AI 卡字号缩放（只影响两张 AI 卡）
        // 0.12.0.3：读数与写回都按两位小数取整——滑条吸附 0.05 步进会产生 1.1500000000000001 这类尾差，
        // 落进存档后既难看又会让设置审计的「存档 == 界面」比对失配。
        AiFontScaleSlider.Value = Math.Round(Math.Clamp(ai.FontScale, 0.85, 1.35), 2);
        AiFontScaleValueText.Text = $"{AiFontScaleSlider.Value:0.00}×";

        EnablePock.IsChecked = ai.PockAi.Enabled;
        ReasoningPreference.ItemsSource = AiSettingsSheet.ReasoningLabels;
        ReasoningPreference.SelectedIndex = Math.Max(0, Array.IndexOf(AiSettingsSheet.ReasoningValues, ai.PockAi.ReasoningLevel));
        SearchPreference.ItemsSource = AiSettingsSheet.SearchLabels;
        SearchPreference.SelectedIndex = AiSettingsSheet.SearchIndex(ai.AllowWebSearch);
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
        EnablePock.IsEnabled = ReasoningPreference.IsEnabled = status.Level == AiIslandLevel.Deep;

        // 未安装 / 版本过低时「直连 AIIsland 公开 API」不可选（需求：选项旁给出原因）
        AiBackendIslandItem.IsEnabled = status.Usable;
        AiBackendIslandItem.Content = status.Usable ? "直连 AIIsland API" : "直连 AIIsland API（不可用）";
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
        ApplyNumbers();
        settings.Reminder.Text = string.IsNullOrWhiteSpace(ClassEndTextBox.Text)
            ? "第 {period} 节课下课了，休息一下"
            : ClassEndTextBox.Text!.Trim();

        settings.Notice.Animation = NoticeAnimCombo.SelectedIndex == 0
            ? NoticeAnimation.Scroll
            : NoticeAnimation.TypewriterScroll;
        settings.Notice.Speed = NoticeSpeedSlider.Value;
        settings.Notice.ShowTicker = NoticeTickerCheck.IsChecked == true;
        settings.Notice.SendToClassIsland = NoticeSendCheck.IsChecked == true;
        settings.Notice.UseMask = NoticeMaskCheck.IsChecked == true;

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

        ApplyTimetableLive(settings);
        ApplyDutyLive(settings);

        plugin.SaveSettings();
        plugin.ApplyRuntimeSettings();

        SaveStatusText.Text = "已自动保存";
    }

    private void ApplyNumbers()
    {
        if (Settings is not { } settings) return;
        var reminder = settings.Reminder;
        reminder.DelayMinutes = LiveApply.ReadNumber(ClassEndDelayBox, reminder.DelayMinutes, 0, 120);
        reminder.RepeatCount = LiveApply.ReadNumber(ClassEndRepeatBox, reminder.RepeatCount, 1, 10);
        reminder.DisplaySeconds = LiveApply.ReadNumber(ClassEndSecondsBox, reminder.DisplaySeconds, 0, 120);
        if (reminder.DisplaySeconds == 1)
        {
            reminder.DisplaySeconds = 2;
            if (!ClassEndSecondsBox.IsFocused) ClassEndSecondsBox.Text = "2";
        }
        reminder.StopAfterPeriod = LiveApply.ReadNumber(ClassEndPeriodBox, reminder.StopAfterPeriod, 0, int.MaxValue);
        var notice = settings.Notice;
        notice.DisplaySeconds = LiveApply.ReadNumber(NoticeSecondsBox, notice.DisplaySeconds, 2, 120);
        notice.DefaultStopAfterPeriod = LiveApply.ReadNumber(NoticeLoopPeriodBox, notice.DefaultStopAfterPeriod, 0, 20);
        notice.IslandRotateSeconds = LiveApply.ReadNumber(IslandRotateSecondsBox, notice.IslandRotateSeconds, 2, 120);
        var timetable = settings.Timetable;
        timetable.TimetableWidth = LiveApply.ReadNumber(TimetableWidthBox, timetable.TimetableWidth, 240, 1200);
        timetable.TimetableHeight = LiveApply.ReadNumber(TimetableHeightBox, timetable.TimetableHeight, 260, 1600);
        timetable.FontScale = LiveApply.ReadNumber(TimetableFontScaleBox, timetable.FontScale * 100, 70, 180) / 100.0;
    }

    private void ApplyTimetableLive(PocketSettings settings)
    {
        var timetable = settings.Timetable;

        timetable.ShowProgress = ShowProgressCheck.IsChecked == true;
        timetable.ShowBreakRows = ShowBreakRowsCheck.IsChecked == true;
        timetable.ShowBreakCountdown = ShowBreakCountdownCheck.IsChecked == true;
        timetable.HideFinishedLessons = HideFinishedCheck.IsChecked == true;
        timetable.NameStyle = NameStyleCombo.SelectedIndex;
        timetable.TomorrowMode = Math.Clamp(TomorrowModeCombo.SelectedIndex, 0, 2);
    }

    /// <summary>值日生段的写回：功能开关 + 显示模式。</summary>
    private void ApplyDutyLive(PocketSettings settings)
    {
        if (FeatureDutyCheck.IsChecked is { } enabled)
        {
            settings.Features.Duty = enabled;
        }

        settings.Duty.DisplayMode = Math.Clamp(DutyModeCombo.SelectedIndex, 0, 2);
    }

    private void ApplyTimetableSize_OnClick(object? sender, RoutedEventArgs e)
    {
        var plugin = PocketPlugin.Current;
        if (plugin is null)
        {
            return;
        }

        ApplyNumbers();
        ApplyTimetableLive(plugin.Settings);
        plugin.SaveSettings();
        plugin.ApplyRuntimeSettings();
        plugin.ApplyWindowMetrics(force: true);
        SaveStatusText.Text = "课表尺寸已应用";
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

        _clearAdminPassword = !_clearAdminPassword;
        ClearAiPasswordButton.Classes.Set("danger", !_clearAdminPassword);
        ClearAiPasswordButton.Content = _clearAdminPassword ? "撤销清除" : "清除 AI 管理密码";
        AiLockPanel.IsVisible = false;
        AiFieldsPanel.IsEnabled = true;
        AiPasswordBox.Text = "";
        AiSaveStatusText.Text = _clearAdminPassword ? "待清除管理密码，点「保存 AI 设置」后生效" : "已撤销清除";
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

        if (!AiFieldsPanel.IsEnabled)
        {
            AiSaveStatusText.Text = "请先解锁 AI 设置";
            return;
        }

        var draft = new AiAccessDraft((AiUnlockMode)Math.Clamp(AiUnlockModeCombo.SelectedIndex, 0, 2),
            AiPinBox.Text?.Trim() ?? "", AiPasswordBox.Text?.Trim() ?? "", _clearAdminPassword,
            AiUnlockMinutesBox.Text ?? "", AiDailyBox.Text ?? "", AiMonthlyBox.Text ?? "");
        if (draft.Validate(settings) is { } error)
        {
            AiSaveStatusText.Text = error;
            return;
        }

        var backend = (AiBackend)Math.Clamp(AiBackendCombo.SelectedIndex, 0, 2);
        ai.Backend = backend;
        ai.PockAi.Enabled = EnablePock.IsChecked == true;
        // 0.12.0.2（BUGS-2026-12-12 #5）：AI 卡字号缩放随手动保存一起写回
        ai.FontScale = Math.Round(Math.Clamp(AiFontScaleSlider.Value, 0.85, 1.35), 2);
        ai.PockAi.ReasoningLevel = AiSettingsSheet.ReasoningValues[Math.Max(0, ReasoningPreference.SelectedIndex)];
        ai.AllowWebSearch = AiSettingsSheet.SearchValue(SearchPreference.SelectedIndex);
        // 旧字段同步维护，回滚旧版本时「跟随 AIIsland」不丢
        ai.FollowAiIsland = backend == AiBackend.FollowConfig;
        ai.DetectAiIslandOnStartup = AiIslandDetectCheck.IsChecked == true;
        ai.Endpoint = string.IsNullOrWhiteSpace(AiEndpointBox.Text)
            ? "https://api.deepseek.com/chat/completions"
            : AiEndpointBox.Text!.Trim();
        ai.ApiKey = AiKeyBox.Text?.Trim() ?? "";
        ai.Model = string.IsNullOrWhiteSpace(AiModelBox.Text) ? "deepseek-chat" : AiModelBox.Text!.Trim();
        ai.SystemPrompt = AiPromptBox.Text?.Trim() ?? "";
        draft.Apply(settings);
        _clearAdminPassword = false;
        ClearAiPasswordButton.Classes.Set("danger", true);
        ClearAiPasswordButton.Content = "清除 AI 管理密码";
        AiPinBox.Text = AiPasswordBox.Text = "";
        plugin.SaveSettings();
        plugin.ApplyRuntimeSettings();
        AiSaveStatusText.Text = "AI 设置已保存";
    }
}
