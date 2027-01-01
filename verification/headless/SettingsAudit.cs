using System.Text.Json;
using System.Reflection;
using ClassIsland.Shared.Models.Profile;
using ClassIsland.Shared.Enums;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassSidePocket;
using ClassSidePocket.Cards;
using ClassSidePocket.Views;
using ClassSidePocket.Cards.Timetable;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Services.Notifications;
using ClassSidePocket.Views.Settings;

// Real Avalonia controls and config writer. All data is synthetic, in the headless output folder.
internal static class SettingsAudit
{
    private record Field(string Name, string Path, object Input, object? Stored = null);
    private static readonly Field[][] Pages =
    {
        new Field[] {
            new("SwipeLayeredGradientCheck","SwipeLayeredGradient",false),
            new("ThemeCombo","Appearance.Theme",4),
            new("AcrylicCheck","Appearance.UseAcrylic",false),
            new("BlurSlider","Appearance.BlurAmount",35),
            new("OpacitySlider","Appearance.Opacity",85),
            new("HighDpiCheck","Appearance.HighDpiProfile",true),
            new("TrayIconEnabledCheck","TrayIconEnabled",false),
            new("FontSizeSlider","Typography.FontSize",19),
            new("InkPicker","Typography.FontColor","#80123ABC"),
            new("FeatureClockCheck","Features.Clock",false),
            new("FeatureShortcutsCheck","Features.Shortcuts",false),
            new("FeaturePanelCheck","Features.Panel",false),
            new("FeatureAiCheck","Features.Ai",false),
            new("FeatureNoticesCheck","Features.Notices",false),
            new("FeatureTimetableCheck","Features.Timetable",false)
        },
        new Field[] {
            new("ClassEndCheck","Reminder.EnableClassEndNotice",true),
            new("ClassEndDelayBox","Reminder.DelayMinutes","3"),
            new("ClassEndRepeatBox","Reminder.RepeatCount","4"),
            new("ClassEndSecondsBox","Reminder.DisplaySeconds","9"),
            new("ClassEndPeriodBox","Reminder.StopAfterPeriod","6"),
            new("ClassEndTextBox","Reminder.Text","休息 {period}"),
            new("ClockShowCheck","Clock.ShowClock",false),
            new("Clock24Check","Clock.Use24Hour",false),
            new("ClockSecondsCheck","Clock.ShowSeconds",false),
            new("ClockDateCheck","Clock.ShowDate",false),
            new("ClockWeekdayCheck","Clock.ShowWeekday",false),
            new("ClockWeatherCheck","Clock.ShowWeather",false),
            new("ClockSizeSlider","Clock.FontSize",46),
            new("DateSizeSlider","Clock.DateFontSize",17),
            new("WeatherSizeSlider","Clock.WeatherFontSize",18)
        },
        new Field[] {
            new("NoticeAnimCombo","Notice.Animation",0),
            new("NoticeSpeedSlider","Notice.Speed",1.5),
            new("NoticeTickerCheck","Notice.ShowTicker",false),
            new("NoticeSendCheck","Notice.SendToClassIsland",false),
            new("NoticeSecondsBox","Notice.DisplaySeconds","15"),
            new("NoticeLoopPeriodBox","Notice.DefaultStopAfterPeriod","8"),
            new("NoticeMaskCheck","Notice.UseMask",false),
            new("IslandRotateSecondsBox","Notice.IslandRotateSeconds","24")
        },
        new Field[] {
            new("AiBackendCombo","Ai.Backend",2),
            new("AiIslandDetectCheck","Ai.DetectAiIslandOnStartup",false),
            new("EnablePock","Ai.PockAi.Enabled",true),
            new("ReasoningPreference","Ai.PockAi.ReasoningLevel",5,"High"),
            new("SearchPreference","Ai.AllowWebSearch",2,false),
            new("AiEndpointBox","Ai.Endpoint","https://test.invalid/chat/completions"),
            new("AiKeyBox","Ai.ApiKey","non-secret-test-value"),
            new("AiModelBox","Ai.Model","sample-model"),
            new("AiPromptBox","Ai.SystemPrompt","测试提示词"),
            new("AiDailyBox","Ai.DailyTokenLimit","123"),
            new("AiMonthlyBox","Ai.MonthlyTokenLimit","456"),
            new("AiUnlockModeCombo","Ai.UnlockMode",2),
            new("AiUnlockMinutesBox","Ai.UnlockMinutes","15"),
            // 0.12.0.3：0.12.0.2 新增的 AI 卡字号滑条此前游离在审计之外（字段表只覆盖到课表字号），
            // 这里补进映射，保证「新旧两种布局 × 三种宽度」下它都能被正确读写。
            new("AiFontScaleSlider","Ai.FontScale",1.2)
        },
        new Field[] {
            new("FeatureTimetableCheck","Features.Timetable",true),
            new("TimetableWidthBox","Timetable.TimetableWidth","488"),
            new("TimetableHeightBox","Timetable.TimetableHeight","699"),
            new("TimetableFontScaleBox","Timetable.FontScale","125",1.25),
            new("ShowProgressCheck","Timetable.ShowProgress",false),
            new("ShowBreakRowsCheck","Timetable.ShowBreakRows",true),
            new("ShowBreakCountdownCheck","Timetable.ShowBreakCountdown",false),
            new("HideFinishedCheck","Timetable.HideFinishedLessons",true),
            new("NameStyleCombo","Timetable.NameStyle",1),
            new("TomorrowModeCombo","Timetable.TomorrowMode",2)
        },
        new Field[] {
            new("FeatureDutyCheck","Features.Duty",true),
            new("DutyModeCombo","Duty.DisplayMode",2)
        },
        new Field[] {
            new("CompactModeCheck","CompactMode",true),
            new("WindowWidthBox","Width","430"),
            new("WindowHeightBox","Height","640"),
            new("CompactWidthBox","CompactWidth","272"),
            new("CompactHeightBox","CompactHeight","238"),
            new("LeftBox","Left","123"),
            new("TopBox","Top","222"),
            new("LayerCombo","Layer",1),
            new("DisplayModeCombo","DisplayMode",2),
            new("ClassBehaviorCombo","ClassBehavior",2),
            new("PositionModeCombo","PositionMode",1),
            new("SnapOffsetXBox","SnapOffsetX","42"),
            new("SnapTopBox","SnapTop","38"),
            new("LockPositionCheck","LockPosition",true),
            new("CollapsedSizeBox","CollapsedSize","77")
        }
    };

    private static void Require(bool condition, string problem)
    {
        if (!condition) throw new InvalidOperationException(problem);
    }

    private static void Pause(int ms)
    {
        using var wait = new CancellationTokenSource(TimeSpan.FromMilliseconds(ms));
        Dispatcher.UIThread.MainLoop(wait.Token);
    }

    private static T Get<T>(Control page, string name) where T : Control =>
        page.FindControl<T>(name) ?? throw new Exception(name);
    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Change(Control c, object value)
    {
        Require(c.IsEffectivelyEnabled, "Disabled " + c.Name);
        switch (c)
        {
            case ToggleButton b: b.IsChecked = (bool)value; Click(b); break;
            case ColorPicker picker: picker.Color = Color.Parse((string)value); break;
            case TextBox box: box.Text = (string)value; break;
            case ComboBox list: list.SelectedIndex = (int)value; break;
            case Slider slider: slider.Value = Convert.ToDouble(value); break;
            default: throw new Exception(c.Name);
        }
    }

    private static object? Value(Control c) => c switch
    {
        ColorPicker picker => TypographySettings.FormatFontColor(picker.Color),
        ToggleButton b => b.IsChecked, TextBox box => box.Text,
        ComboBox list => list.SelectedIndex, Slider slider => slider.Value,
        _ => throw new Exception(c.Name)
    };

    private static void CheckField(Field field, PocketSettings saved, Control fresh)
    {
        object? v = saved;
        foreach (var part in field.Path.Split('.')) v = v!.GetType().GetProperty(part)!.GetValue(v);
        if (v is Enum) v = Convert.ToInt32(v);
        var expected = field.Stored ?? field.Input;
        // 0.12.0.3：数值字段按容差比对——滑条（double）经吸附/取整后可能出现 1.2000000000000002 这类尾差，
        // 严格 ToString 相等会把正常的浮点误差判成「存档与界面不一致」。
        Require(Same(v, expected), $"Saved {field.Path} mismatch, expected {expected}, got {v}");
        var display = Value(Get<Control>(fresh,field.Name));
        Require(Same(display, field.Input), $"Reopen {field.Name} got {display}");
    }

    private static bool Same(object? a, object? b)
    {
        if (a is double da && b is double db) return System.Math.Abs(da - db) < 1e-6;
        return a?.ToString() == b?.ToString();
    }

    private static void Layout(Control page, Window host, Field[] fields)
    {
        host.Width = 320;
        host.UpdateLayout();
        foreach (var section in page.GetVisualDescendants().OfType<SettingsSection>().ToArray())
            section.IsExpanded = true;
        Pause(270);
        foreach (var width in new[] {320, 570, 860})
        {
            host.Width = width;
            host.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            host.UpdateLayout();
            foreach (var f in fields)
            {
                var c = Get<Control>(page, f.Name);
                var x = c.TranslatePoint(default, host)?.X;
                Require(c.IsEffectivelyVisible && c.Bounds.Width >= 30 && c.Bounds.Height > 0 &&
                    x >= -1 && x + c.Bounds.Width <= width + 1,
                    $"Layout {f.Name} at {width}, x={x}, bounds={c.Bounds}, visible={c.IsEffectivelyVisible}");
            }
        }
    }

    public static void Run(PocketPlugin plugin, string folder)
    {
        TestTimetable();
        var config = typeof(PocketPlugin).GetProperty(nameof(plugin.Settings))!;
        PocketSettings Read() => JsonSerializer.Deserialize<PocketSettings>(File.ReadAllText(Path.Combine(folder, "Settings.json")))!;
        foreach (var classic in new[] {false, true})
        {
            AdminUnlockSession.Lock();
            var settings = new PocketSettings { UseClassicSettings = classic };
            settings.Features.Ai = settings.Features.Notices = true;
            settings.Features.Timetable = true;
            settings.Ai.PockAi.Enabled = false;
            config.SetValue(plugin, settings);
            var host = new Window { Height = 480 };
            var main = new PocketMainSettingsPage();
            var cards = new PocketCardsSettingsPage();
            var tabs = Get<TabStrip>(cards, "CardsTabControl");
            host.Content = main;
            host.Show();
            Click(Get<Button>(main,"OpenWindowButton"));
            var metrics = WindowSettingsWindow.Instance!;
            metrics.Height = 420;
            for (int i = 0; i < Pages.Length; i++)
            {
                var fields = Pages[i];
                Control page = i == 0 ? main : i == 6 ? metrics : cards;
                if (i is > 0 and < 6)
                {
                    host.Content = cards;
                    tabs.SelectedIndex = i - 1;
                }
                if (i == 0)
                {
                    foreach (var mode in new[] {"Multi", "Normal", "Swipe"})
                    {
                        Get<RadioButton>(main, "Mode" + mode + "Radio").IsChecked = true;
                        Require(Read().PresentationModeKey == mode.ToLowerInvariant(), "Mode " + mode);
                        if (mode == "Swipe") Layout(main,host,fields[..1]);
                    }
                    var fonts = Get<ComboBox>(main,"FontFamilyCombo");
                    Require(fonts.ItemCount > 1,"No system fonts");
                    fonts.SelectedIndex = 1;
                    Require(Read().Typography.FontFamily == fonts.SelectedItem?.ToString(), "Font choice");
                    Click(Get<Button>(main,"DemoBackgroundButton"));
                    Require(File.Exists(Read().Appearance.BackgroundImagePath), "Sample image");
                    Click(Get<Button>(main,"ClearBackgroundButton"));
                    Require(Read().Appearance.BackgroundImagePath == "", "Remove image");
                }
                Layout(page, i == 6 ? metrics : host, i == 0 ? fields[1..] : fields);
                foreach (var field in fields)
                {
                    var control = Get<Control>(page,field.Name);
                    Change(control,field.Input);
                    if (i == 3) continue;
                    if (control is TextBox or ColorPicker) Pause(490);
                    CheckField(field,Read(),page);
                }
                if (i == 1)
                {
                    var repeat = Get<TextBox>(page,"ClassEndRepeatBox");
                    repeat.Text = "bad";
                    Pause(480);
                    Require(Read().Reminder.RepeatCount == 4 && repeat.Text == "4", "Invalid reminder input");
                }
                if (i == 4) Click(Get<Button>(page, "ApplyTimetableButton"));
                if (i == 6) Click(Get<Button>(page, "ApplyBoundsButton"));
                if (i == 3)
                {
                    Pause(490);
                    var save = Get<Button>(cards, "SaveButton");
                    var password = Get<TextBox>(cards,"AiPasswordBox");
                    var pin = Get<TextBox>(cards,"AiPinBox");
                    var original = JsonSerializer.Serialize(settings.Ai);
                    Require(settings.Ai.Model != "sample-model" && Read().Ai.Model != "sample-model", "AI autosave");
                    Click(save);
                    Require(JsonSerializer.Serialize(settings.Ai) == original, "Missing PIN");
                    pin.Text = "123456";
                    password.Text = "abc";
                    Click(save);
                    Require(JsonSerializer.Serialize(settings.Ai) == original, "Bad password leaked settings");
                    password.Text = "345678";
                    Get<TextBox>(cards,"AiDailyBox").Text = "bad";
                    Click(save);
                    Require(JsonSerializer.Serialize(settings.Ai) == original, "Invalid quota");
                    Get<TextBox>(cards,"AiDailyBox").Text = "123";
                    Click(save);
                    var saved = Read();
                    Require(AiGuard.VerifyUnlockPin(saved,"123456") && !AiGuard.VerifyUnlockPin(saved,"000000") &&
                        AiGuard.VerifyAdminPassword(saved,"345678") && !AiGuard.VerifyAdminPassword(saved,"000000"), "AI access");
                    Require(AiGuard.CanSend(saved,123,out _) && !AiGuard.CanSend(saved,124,out _), "Daily limit");
                    saved.Ai.DailyTokenLimit = 0;
                    Require(!AiGuard.CanSend(saved,457,out _), "Monthly limit");
                    AiUnlockSession.Unlock(saved.Ai.UnlockMinutes);
                    Require(AiUnlockSession.RemainingSeconds is > 890 and <= 900, "PIN duration");
                    AiUnlockSession.Lock();
                    saved.Ai.Backend = AiBackend.Custom;
                    var connection = AiService.Resolve(saved.Ai);
                    Require(connection.Model == "sample-model" && connection.ApiKey == "non-secret-test-value" &&
                        connection.Endpoint == "https://test.invalid/chat/completions", "Custom API selection");
                }

                var disk = Read();
                Require(disk.UseClassicSettings == classic, "Saved layout");
                config.SetValue(plugin, disk);
                Control fresh = i == 0 ? new PocketMainSettingsPage() : i == 6 ? new WindowSettingsWindow() : new PocketCardsSettingsPage();
                foreach (var field in fields) CheckField(field,disk,fresh);
                if (fresh is Window w) w.Close();
                config.SetValue(plugin, settings);
                Console.WriteLine($"Layout {(classic ? "classic" : "modern")} page {i} passed {fields.Length} fields");
            }
            metrics.Close();
            host.Content = main;
            Require(Get<CheckBox>(main,"FeatureTimetableCheck").IsChecked == true, "Timetable sync");
            Require(Get<SettingsSection>(main,"WindowSection").Summary == "430 × 640", "Size sync");
            Click(Get<Button>(main,"ResetAppearanceButton"));
            Require(Read().Typography.FontColor == "" && Read().Appearance.Theme == new AppearanceSettings().Theme &&
                    Read().Features.Timetable, "Appearance reset");

            AdminUnlockSession.Lock();
            cards = new PocketCardsSettingsPage();
            host.Content = cards;
            Get<TabStrip>(cards,"CardsTabControl").SelectedIndex = 2;
            host.UpdateLayout();
            var unlock = Get<TextBox>(cards,"AiUnlockBox");
            var fieldsPanel = Get<StackPanel>(cards,"AiFieldsPanel");
            unlock.Text = "456789";
            Click(Get<Button>(cards,"UnlockAiButton"));
            Require(!fieldsPanel.IsEnabled, "Wrong admin password");
            unlock.Text = "345678";
            Click(Get<Button>(cards,"UnlockAiButton"));
            Require(fieldsPanel.IsEnabled, "Unlock");
            var saveAi = Get<Button>(cards,"SaveButton");
            var modeBox = Get<ComboBox>(cards,"AiUnlockModeCombo");
            modeBox.SelectedIndex = 1;
            Click(saveAi);
            Require(AiGuard.VerifyUnlockPin(Read(),"345678"), "Same password");
            Click(Get<Button>(cards,"ClearAiPasswordButton"));
            Click(Get<Button>(cards,"ClearAiPasswordButton"));
            Click(saveAi);
            Require(AiGuard.HasAdminPassword(Read()), "Undo clear password");
            Click(Get<Button>(cards,"ClearAiPasswordButton"));
            Click(Get<Button>(cards,"LayoutToggle"));
            Click(saveAi);
            Require(AiGuard.HasAdminPassword(Read()) && AiGuard.HasAdminPassword(settings), "Premature clear");
            modeBox.SelectedIndex = 0;
            Click(saveAi);
            Require(!AiGuard.HasAdminPassword(Read()) && !AiGuard.AiNeedsUnlock(Read().Ai), "Clear admin");

            // 0.12.0.5：侧边栏专属设置页（开启侧边栏后才显示内容）
            host.Content = null;
            plugin.Settings.Sidebar.Enabled = false;
            var closed = new PocketSidebarSettingsPage();
            Require(Get<Border>(closed, "DisabledCard").IsVisible && !Get<StackPanel>(closed, "Body").IsVisible,
                "Sidebar page should be gated when sidebar is off");

            plugin.Settings.Sidebar.Enabled = true;
            var side = new PocketSidebarSettingsPage();
            host.Content = side;
            host.UpdateLayout();
            var sideFields = new[]
            {
                new Field("WidthSlider", "Sidebar.Width", 430),
                new Field("FillHeightCheck", "Sidebar.FillHeight", false),
                new Field("HeightSlider", "Sidebar.Height", 900),
                new Field("TopMarginSlider", "Sidebar.TopMargin", 20),
                new Field("BottomMarginSlider", "Sidebar.BottomMargin", 12),
                new Field("RadiusSlider", "Sidebar.CornerRadius", 12),
                new Field("LayerCombo", "Sidebar.LayerMode", 3),
                new Field("RaiseCheck", "Sidebar.RaiseOnEdgeHover", false),
                new Field("ClassCombo", "Sidebar.ClassBehavior", 1),
                new Field("DelaySlider", "Sidebar.AutoCloseDelayMs", 1200),
                new Field("ThemeCombo", "Sidebar.Theme", 1, 0),
                new Field("OpacitySlider", "Sidebar.Opacity", 85),
                new Field("FontScaleSlider", "Sidebar.FontScale", 1.2),
                new Field("AcrylicCheck", "Sidebar.UseAcrylic", false),
                new Field("BlurSlider", "Sidebar.BlurAmount", 35),
                new Field("BackgroundPathBox", "Sidebar.BackgroundImagePath", "/tmp/sidebar-bg.png"),
                new Field("ViewCombo", "Sidebar.BottomView", 1),
                new Field("LayoutCombo", "Sidebar.LaunchLayout", 2),
                new Field("BottomBarCheck", "Sidebar.ShowBottomBar", false)
            };
            foreach (var field in sideFields)
            {
                Change(Get<Control>(side, field.Name), field.Input);
            }

            var sideDisk = Read();
            foreach (var field in sideFields)
            {
                CheckField(field, sideDisk, new PocketSidebarSettingsPage());
            }

            // 恢复默认
            Click(Get<Button>(side, "ResetButton"));
            var reset = Read().Sidebar;
            Require(reset.Width == 340 && reset.FillHeight && reset.LayerMode == 0 && reset.ClassBehavior == 0 &&
                    reset.Theme == -1 && reset.BottomView == 0 && reset.LaunchLayout == 0 && reset.ShowBottomBar &&
                    reset.UseAcrylic && Math.Abs(reset.BlurAmount - 60) < 1e-6 && reset.BackgroundImagePath == "" &&
                    Math.Abs(reset.Opacity - 100) < 1e-6 && Math.Abs(reset.FontScale - 1) < 1e-6,
                "Sidebar defaults not restored");
            Console.WriteLine($"Sidebar settings page passed {sideFields.Length} field mappings");

            host.Close();
        }
        Console.WriteLine($"Settings audit passed {Pages.Sum(p => p.Length)} field mappings in each layout plus modes, fonts, images, access and timetable rendering");
    }

    public static void TestClockAndPosition(PocketWindow window, TimeCard time, PocketSettings settings)
    {
        var clock = settings.Clock;
        var original = JsonSerializer.Serialize(clock);
        var oldSize = settings.Typography.FontSize;
        settings.Typography.FontSize = 19;
        window.ApplyAppearance();
        Require(Math.Abs(window.FontSize - 19) < .01, "Base font size");
        settings.Typography.FontSize = oldSize;
        if (File.Exists(settings.Appearance.BackgroundImagePath))
        {
            var image = Get<Image>(window,"BackgroundImage");
            Require(image.Source != null && image.Effect is BlurEffect blur &&
                    Math.Abs(blur.Radius - settings.Appearance.BlurAmount * .4) < .01, "Image blur");
        }
        var clockText = Get<TextBlock>(time,"TimeClockText");
        var date = Get<TextBlock>(time,"TimeDateText");
        clock.ShowDate = clock.ShowSeconds = clock.Use24Hour = clock.ShowWeather = false;
        clock.FontSize = 41;
        clock.DateFontSize = 19;
        clock.WeatherFontSize = 17;
        window.ApplyAppearance();
        time.OnTick();
        Require(clockText.Text!.Count(c => c == ':') == 1 && clockText.FontSize == 41 && date.FontSize == 19 &&
            date.IsVisible && !date.Text!.Contains("年") && !Get<Border>(time,"WeatherCard").IsVisible &&
            Get<TextBlock>(time,"WeatherText").FontSize == 17, "Clock format, size or weather");
        clock.ShowWeekday = false;
        time.OnTick();
        Require(!date.IsVisible, "Weekday hidden");
        clock.ShowClock = false;
        time.OnTick();
        Require(!clockText.IsVisible, "Clock hidden");
        settings.Clock = JsonSerializer.Deserialize<ClockSettings>(original)!;
        window.ApplyAppearance();
        time.OnTick();
        Require(clockText.IsVisible && clockText.Text!.Count(c => c == ':') == 2 &&
                date.Text!.Contains("年") && Get<Border>(time,"WeatherCard").IsVisible, "Restore clock");
        var before = window.Position;
        settings.Left = 65;
        settings.Top = 78;
        settings.HasSavedPosition = true;
        window.ApplyPositionFromSettings();
        Require(window.Position == new PixelPoint(65,78), "Manual position");
        settings.PositionMode = 1;
        settings.SnapTop = 129;
        settings.SnapOffsetX = 25;
        window.ApplyPositionFromSettings();
        var snapped = window.Position;
        settings.SnapOffsetX += 10;
        window.ApplyPositionMode();
        Require(snapped.Y == 129 && window.Position.X == snapped.X - 10, "Snap offset");
        settings.PositionMode = settings.SnapOffsetX = 0;
        settings.Left = settings.Top = settings.SnapTop = -1;
        settings.HasSavedPosition = false;
        window.ApplyPositionFromSettings();
        Require(window.Position.Y != 129 && window.Position.X > snapped.X, "Auto position");
        window.Position = before;
        settings.Notice.ShowTicker = true;
        window.ReloadSettings();
        Require(Get<Grid>(window,"TickerHost").IsVisible, "Show ticker");
        settings.Notice.ShowTicker = false;
        window.ReloadSettings();
        Require(!Get<Grid>(window,"TickerHost").IsVisible, "Hide ticker");
    }

    public static void TestNotices(PocketWindow window, NoticesCard card, PocketSettings settings)
    {
        var notice = settings.Notice;
        var item = settings.Notices[0];
        notice.DefaultStopAfterPeriod = 4;
        Require(NoticeReminderEvaluator.Evaluate(item,notice,4,DateTime.Now).ShouldRemind &&
                !NoticeReminderEvaluator.Evaluate(item,notice,5,DateTime.Now).ShouldRemind, "Last notice period");
        notice.DefaultStopAfterPeriod = 0;
        Require(!NoticeReminderEvaluator.Evaluate(item,notice,1,DateTime.Now).ShouldRemind, "Notice repeat disabled");
        foreach (var (animation,speed,count) in new[] {
            (NoticeAnimation.TypewriterScroll, 1d, 0), (NoticeAnimation.TypewriterScroll, 3d, 2),
            (NoticeAnimation.Scroll, 1d, item.Text.Length) })
        {
            notice.Animation = animation;
            notice.Speed = speed;
            card.ReloadSettings();
            window.UpdateLayout();
            card.OnAnimationTick(speed);
            Require(card.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == item.Text[..count]),
                "Notice animation and speed");
        }
    }

    public static void EditCardSheet(StackPanel body)
    {
        var checks = body.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Content is TextBlock).ToList();
        foreach (var label in new[] {"显示截屏", "显示语音", "显示 Agent", "允许把文件", "信息不足", "按 Markdown"})
        {
            var check = checks.Single(c => ((TextBlock)c.Content!).Text!.StartsWith(label));
            check.IsChecked = false;
        }
        var scale = body.GetVisualDescendants().OfType<TextBox>().Single(c => c.Watermark == "1.5");
        scale.Text = "1.9";
    }

    public static void CheckCardSheet(PockAiCard card, PocketSettings settings, string folder)
    {
        var disk = JsonSerializer.Deserialize<PocketSettings>(File.ReadAllText(Path.Combine(folder, "Settings.json")))!;
        var p = disk.Ai.PockAi;
        Require(!disk.Ai.RenderMarkdown && !p.ShowScreenshotButton && !p.ShowVoiceButton && !p.ShowAgentButton &&
            !p.EnableDropFiles && !p.EnableAskUser && p.ExpandScale == 1.9, "Card sheet persistence");
        card.ReloadSettings();
        foreach (var name in new[] {"ScreenshotButton","VoiceButton","AgentButton","SessionsButton"})
            Require(!Get<Button>(card,name).IsVisible, "Card tool still visible " + name);
        p = settings.Ai.PockAi;
        p.ShowScreenshotButton = p.ShowVoiceButton = p.ShowAgentButton = p.EnableDropFiles = p.EnableAskUser = true;
        p.ExpandScale = 1.5;
        settings.Ai.RenderMarkdown = true;
        card.ReloadSettings();
        foreach (var name in new[] {"ScreenshotButton","VoiceButton","AgentButton","SessionsButton"})
            Require(Get<Button>(card,name).IsVisible, "Card tool missing " + name);
    }

    private static void TestTimetable()
    {
        TestLessonSettings();
        var deps = new TimetableViewDeps(14,12,16, Brushes.Black,Brushes.Gray,Brushes.White,Brushes.Blue,Brushes.LightBlue);
        foreach (var isBreak in new[] {false,true})
        foreach (var progress in new[] {false,true})
        foreach (var countdown in new[] {false,true})
        {
            var group = new StackPanel();
            var data = new TimetableViewModel {HasPlan=true, ShowProgress=progress, ShowBreakCountdown=countdown, UseShortName=true};
            data.Rows.Add(new TimetableRow { Title="物理", TitleShort="物", IsBreak=isBreak, State=TimetableRowState.Current,
                End=TimeSpan.FromMinutes(10), LeftTime=TimeSpan.FromMinutes(5) });
            var view = new FullTimetableView(group);
            view.Rebuild(data,deps);
            data.Rows[0].LeftTime=TimeSpan.FromMinutes(2);
            view.Refresh(data,deps);
            var children = group.GetVisualDescendants().ToList();
            Require(children.OfType<TextBlock>().Any(t => t.Text == (isBreak ? "物理" : "物")), "Subject name");
            Require(children.OfType<Border>().Any(b => b.RenderTransform is ScaleTransform s && Math.Abs(s.ScaleX-.8)<.001) == progress, "Progress rendering");
            Require(children.OfType<TextBlock>().Any(t => t.Text?.StartsWith("剩 ") == true) == (!isBreak || countdown), "Countdown rendering");
        }
    }

    private static void TestLessonSettings()
    {
        var plan = new ClassPlan { Name = "Today" };
        var tomorrow = new ClassPlan { Name = "Tomorrow" };
        var state = TimeState.Breaking;
        static TimeLayoutItem Row(int type, int start, int end) => new()
        {
            TimeType = type, StartTime = TimeSpan.FromMinutes(start), EndTime = TimeSpan.FromMinutes(end)
        };
        var today = plan.ValidTimeLayoutItems;
        today.Add(Row(0,480,525));
        today.Add(Row(1,525,535));
        today.Add(Row(0,535,580));
        tomorrow.ValidTimeLayoutItems.Add(Row(0,480,525));
        var config = new TimetableSettings { TomorrowMode = 0 };
        var rows = typeof(TimetableDataBuilder).GetMethod("BuildRows", BindingFlags.NonPublic | BindingFlags.Static)!;
        TimetableViewModel Build(int minute) => (TimetableViewModel)rows.Invoke(null, new object?[]
            {plan, state, (Func<ClassPlan>)(() => tomorrow), null, config, DateTime.Today.AddMinutes(minute)})!;
        Require(Build(530).Rows.Count == 2, "Hidden break was reinserted");
        config.ShowBreakRows = true;
        Require(Build(530).Rows[1] is {IsBreak:true, State:TimetableRowState.Current}, "Current break");
        config.HideFinishedLessons = true;
        Require(Build(530).Rows.Count == 2 && Build(530).Rows[0].IsBreak, "Hide finished");
        today.RemoveAt(1);
        Require(Build(530).Rows[0].IsBreak, "Missing break fallback");
        state = TimeState.AfterSchool;
        Require(!Build(600).IsTomorrow, "Tomorrow disabled");
        config.TomorrowMode = 1;
        Require(Build(600).IsTomorrow && Build(600).Rows.Count == 1, "Tomorrow after school");
        config.TomorrowMode = 2;
        Require(!Build(600).IsTomorrow, "Today's plan still present");
        today.Clear();
        Require(Build(600).IsTomorrow, "Tomorrow for empty day");
    }
}
