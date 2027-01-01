using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Controls.Primitives;
using ClassSidePocket.PresentationModes;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using ClassSidePocket;
using ClassSidePocket.Cards;
using ClassSidePocket.Cards.Timetable;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Weather;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Services.Duty;
using Avalonia.Media.Imaging;
using ClassSidePocket.Views;
using ClassSidePocket.Views.Settings;
using Avalonia.VisualTree;

internal static class DesktopCards
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    private static void CheckNative(PocketWindow window, PocketSettings settings)
    {
        var handle = window.TryGetPlatformHandle()!.Handle;
        var cornerResult = DwmGetWindowAttribute(handle, 33, out var corners, sizeof(int));
        Console.WriteLine($"Corners={corners} ({cornerResult:X8})");
        if (cornerResult != 0 || corners != 2) throw new Exception("Expected rounded DWM corners");
        foreach (var enabled in new[] { true, false, true })
        {
            settings.Appearance.UseAcrylic = enabled;
            window.ApplyAppearance();
            Dispatcher.UIThread.RunJobs();
            var hr = DwmGetWindowAttribute(handle, 38, out var backdrop, sizeof(int));
            Console.WriteLine($"Acrylic={enabled}, DWM result={hr:X8}, type={backdrop}, Avalonia={window.ActualTransparencyLevel}");
            var composed = window.ActualTransparencyLevel == WindowTransparencyLevel.AcrylicBlur ||
                           window.ActualTransparencyLevel == WindowTransparencyLevel.Blur;
            if (hr != 0 || enabled != (composed || backdrop == 3) || (composed && backdrop == 3))
                throw new InvalidOperationException("Unexpected backdrop combination");
        }
    }

    /// <summary>把伪造的 DutyIsland 服务实例注入反射桥（无头环境没有真实 DutyIsland）。</summary>
    private static void InjectDuty(object service)
    {
        typeof(DutyIslandBridge).GetField("_status", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, new DutyStatus(DutyStatusLevel.Ready, "mock", true, true));
        typeof(DutyIslandBridge).GetField("_service", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, service);
        typeof(DutyIslandBridge).GetField("_serviceResolved", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, true);
    }

    public static void Run(bool native)
    {
        var output = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "cards")).FullName;
        Environment.CurrentDirectory = output;
        var app = AppBuilder.Configure<Application>();
        if (native)
            app.UsePlatformDetect();
        else
            app.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        app.SetupWithoutStarting();
        if (Environment.GetCommandLineArgs().Contains("--fluent-avalonia"))
            Application.Current!.Styles.Add(new FluentAvalonia.Styling.FluentAvaloniaTheme
                { PreferSystemTheme = false, PreferUserAccentColor = false });
        else
            Application.Current!.Styles.Add(new FluentTheme());
        var plugin = new PocketPlugin();
        var config = typeof(PocketPlugin).BaseType!.GetProperty("PluginConfigFolder")!;
        config.SetValue(plugin, output);
        var settings = plugin.Settings;
        settings.Appearance.Theme = SidebarTheme.White;
        settings.Layer = 0;
        settings.CurrentCardKey = "time";
        settings.Notice.ShowTicker = false;
        settings.Notice.Animation = NoticeAnimation.Scroll;
        settings.EnableShowAnimation = false;
        settings.Features.Notices = settings.Features.Timetable = true;
        settings.Features.Duty = true;
        foreach (var name in new[] { "数学练习册", "班级相册", "图书角", "课程资料", "作业文件夹" })
            settings.Shortcuts.Add(new ShortcutItem { Name = name });
        settings.Notices.Add(new NoticeItem { Text = "下节课带实验报告", Time = "08:30" });
        settings.Notices.Add(new NoticeItem { Text = "收数学练习册第 12 页", Time = "11:15" });
        settings.Notices.Add(new NoticeItem { Text = "图书角整理值日", Time = "16:30" });

        var sample = Environment.GetCommandLineArgs().Contains("--sample");
        typeof(AiIslandBridge).GetProperty("Current")!.SetValue(null,
            new AiIslandStatus(AiIslandLevel.Deep, "2.1.0.32", true, true, true));
        settings.Ai.Backend = AiBackend.AiIslandApi;
        settings.Features.Ai = settings.Ai.PockAi.Enabled = true;
        settings.Ai.PockAi.ShowScreenshotButton = settings.Ai.PockAi.ShowVoiceButton = true;
        if (Environment.GetCommandLineArgs().Contains("--settings-window"))
        {
            SettingsWindowShot.Run(output);
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--motion"))
        {
            typeof(PocketPlugin).GetProperty("Current")!.SetValue(null, plugin);
            SettingsMotionTests.Run(plugin, output);
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--audit"))
        {
            typeof(PocketPlugin).GetProperty("Current")!.SetValue(null, plugin);
            SettingsAudit.Run(plugin,output);
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--sidebar"))
        {
            typeof(PocketPlugin).GetProperty("Current")!.SetValue(null, plugin);
            var dir = Environment.GetCommandLineArgs() is var a && Array.IndexOf(a, "--sidebar") < a.Length - 1
                ? a[Array.IndexOf(a, "--sidebar") + 1]
                : Path.Combine(output, "sidebar");
            Directory.CreateDirectory(dir);
            SidebarShots.Run(plugin, dir);
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--preferences"))
        {
            CheckPreferences(plugin, output);
            return;
        }
        Window? underlay = null;
        if (sample)
        {
            // 无头平台无真实桌面，用色块测试自定义背景的模糊与前景对比。
            var panel = new Grid
            {
                Width = 400, Height = 650,
                Background = new LinearGradientBrush
                {
                    StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
                    GradientStops = new GradientStops
                    {
                        new(Color.Parse("#789AB9"), 0),
                        new(Color.Parse("#E9C8BE"), 0.48),
                        new(Color.Parse("#F6CC8B"), 0.68),
                        new(Color.Parse("#8E83A6"), 1)
                    }
                }
            };
            if (native)
            {
                underlay = new Window
                {
                    Width = 400, Height = 660, SystemDecorations = SystemDecorations.None,
                    ShowInTaskbar = false, Content = panel, Title = "Acrylic test colors"
                };
                panel.Children.Add(new TextBlock
                {
                    FontSize = 55, Text = "A B C D E", Foreground = Brushes.DarkBlue,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                });
            }
            else
            {
            panel.Measure(new Size(400, 650));
            panel.Arrange(new Rect(0, 0, 400, 650));
            using var bitmap = new RenderTargetBitmap(new PixelSize(400, 650));
            bitmap.Render(panel);
            settings.Appearance.BackgroundImagePath = Path.Combine(output, "sample.png");
            bitmap.Save(settings.Appearance.BackgroundImagePath);
            settings.Appearance.Opacity = 60;
            }
        }
        if (native && sample)
        {
            settings.PresentationModeKey = "swipe";
            settings.CurrentCardKey = "pockai";
            settings.Mode = -1;
            settings.Height = 620;
            settings.Width = 360;
        }
        var window = new PocketWindow(plugin);
        if (native && Environment.GetCommandLineArgs().Contains("--preview"))
        {
            window.ShowInTaskbar = true;
            window.Title = "ClassSidePocket · Acrylic Preview";
        }
        if (underlay != null)
        {
            underlay.Show();
            window.PositionChanged += (_, args) =>
                underlay.Position = new PixelPoint(args.Point.X - 20, args.Point.Y - 20);
        }
        window.Show();
        Dispatcher.UIThread.RunJobs();
        if (native)
        {
            try
            {
                if (sample)
                {
                    var switcher = window.FindControl<ComboBox>("ModeCombo")!;
                    switcher.SelectedItem = switcher.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, "pockai"));
                }
                CheckNative(window, settings);
                if (Environment.GetCommandLineArgs().Contains("--preview"))
                {
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    void Cancel(object? sender, EventArgs args) => stop.Cancel();
                    window.Closed += Cancel;
                    try { Dispatcher.UIThread.MainLoop(stop.Token); }
                    finally { window.Closed -= Cancel; }
                }
            }
            finally { window.Close(); underlay?.Close(); }
            return;
        }
        var combo = window.FindControl<ComboBox>("ModeCombo")!;
        var host = window.FindControl<ContentControl>("CardHost")!;
        void Shot(string name)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var previous = window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(output, (sample ? "sample-" : "") + name + ".png"));
            Console.WriteLine(name + " " + frame.PixelSize);
        }
        var time = (TimeCard)host.Content!;
        void UseSampleWeather()
        {
            typeof(TimeCard).GetField("_weather", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(time, new WeatherSnapshot(true, "杭州", "多云", "18°C", "⛅", "体感 17°C · 湿度 52%"));
            typeof(TimeCard).GetMethod("ApplyWeatherUi", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(time, null);
            time.OnTick();
        }
        UseSampleWeather();
        Shot("time");
        SettingsAudit.TestClockAndPosition(window, time, settings);
        if (window.GetBrush("SidebarBackgroundBrush") is not ISolidColorBrush background || background.Color.R < 200)
            throw new Exception("Light theme");
        combo.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        if (!combo.IsDropDownOpen) throw new Exception("Switcher");
        combo.IsDropDownOpen = false;
        settings.Appearance.Theme = SidebarTheme.Black;
        if (sample) settings.Appearance.Opacity = 36;
        window.ApplyAppearance();
        Shot("dark");
        if (background.Color.R > 60) throw new Exception("Dark theme");
        settings.CompactMode = true;
        window.ApplySizeForCurrentMode();
        Shot("compact");
        settings.CompactHeight = 320;
        window.ApplySizeForCurrentMode(true);
        Shot("week");
        settings.CompactWidth = 160;
        settings.CompactHeight = 120;
        window.ApplySizeForCurrentMode(true);
        Shot("minimum");
        if (time.FindControl<Grid>("Calendar")!.IsVisible || window.FindControl<Avalonia.Controls.Shapes.Path>("TitleIcon")!.IsVisible)
            throw new Exception("Minimum size layout");
        settings.CompactMode = false;
        var motion = window.FindControl<Border>("CardMotionLayer")!;
        void SelectCard(string id)
        {
            combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, id));
            if (((ICard)host.Content!).Id != id) throw new Exception(id);
        }
        void Settle()
        {
            // RunJobs 只清空排队的任务，需启动事件循环才能触发 DispatcherTimer。
            using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            Dispatcher.UIThread.MainLoop(stop.Token);
            if (motion.Opacity != 1 || motion.RenderTransform is not TranslateTransform { Y: 0 })
                throw new Exception($"Transition did not settle, opacity={motion.Opacity}, offset={motion.RenderTransform}");
        }

        // 独立编辑模式验证（--edit）：四边圆钮默认隐藏，进入编辑模式后显示、退出后隐藏
        if (Environment.GetCommandLineArgs().Contains("--edit"))
        {
            var editToggle = typeof(PocketWindow).GetMethod("EditMode_OnClick",
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            Border[] knobs =
            {
                window.FindControl<Border>("EditKnobNorth")!,
                window.FindControl<Border>("EditKnobSouth")!,
                window.FindControl<Border>("EditKnobWest")!,
                window.FindControl<Border>("EditKnobEast")!,
            };
            if (knobs.Any(k => k.IsVisible))
                throw new Exception("Edit knobs should be hidden by default");

            editToggle.Invoke(window, new object?[] { null, null });
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            if (knobs.Any(k => !k.IsVisible))
                throw new Exception("Edit knobs should show in edit mode");
            Shot("edit-mode");

            editToggle.Invoke(window, new object?[] { null, null });
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            if (knobs.Any(k => k.IsVisible))
                throw new Exception("Edit knobs should hide after toggle off");
            Shot("edit-off");
            Console.WriteLine("Edit mode rendered: knobs on / off");
            return;
        }

        // 独立值日生卡片验证（--duty）：绕过 PockAi 会话测试，单独验证三种形态渲染
        if (Environment.GetCommandLineArgs().Contains("--duty"))
        {
            InjectDuty(DutyMock.BuildService());
            SelectCard("duty");
            Settle();
            Shot("duty");
            var dCard = (DutyCard)host.Content!;
            var dHost = dCard.FindControl<StackPanel>("Host")!;
            if (dHost.Children.Count == 0 || dHost.Children[0] is not Grid)
                throw new Exception("Duty standard mode should render plan title");
            settings.Duty.DisplayMode = 1;
            dCard.ReloadSettings();
            Settle();
            Shot("duty-compact");
            settings.Duty.DisplayMode = 2;
            dCard.ReloadSettings();
            Settle();
            Shot("duty-full");
            if (!dHost.Children.OfType<TextBlock>().Any(t => t.Text == "明天"))
                throw new Exception("Duty full mode missing tomorrow section");
            settings.Duty.DisplayMode = 0;
            Console.WriteLine("Duty card rendered: standard / compact / full");
            return;
        }

        SelectCard("panel");
        SelectCard("notices");
        SelectCard("time");
        if (motion.Opacity >= 1 || motion.RenderTransform is not TranslateTransform { Y: > 0 })
            throw new Exception("Transition did not start");
        Settle();
        SelectCard("pockai");
        Settle();
        Shot("pockai-dark");
        settings.Appearance.Theme = SidebarTheme.White;
        if (sample) settings.Appearance.Opacity = 60;
        window.ApplyAppearance();
        window.Width = 360;
        window.Height = 620;
        settings.Appearance.HighDpiProfile = true;
        window.ApplyAppearance();
        Shot("pockai-large");
        var title = window.FindControl<TextBlock>("TitleTextBlock")!;
        var input = ((PockAiCard)host.Content!).FindControl<TextBox>("AiInputBox")!;
        if (title.FontWeight != FontWeight.Bold || input.FontWeight != FontWeight.SemiBold || input.FontSize < 20)
            throw new Exception("Large display typography");
        Click(((PockAiCard)host.Content!).FindControl<Button>("AiSettingsButton")!);
        Settle();
        Shot("settings-large");
        window.Sheets.Close();
        Settle();
        settings.Appearance.HighDpiProfile = false;
        window.ApplyAppearance();
        Shot("pockai");
        var sheet = window.FindControl<Grid>("SheetHost")!;
        var sheetCard = window.FindControl<Border>("SheetCard")!;
        var body = window.FindControl<StackPanel>("SheetBody")!;
        var settingsButton = ((PockAiCard)host.Content!).FindControl<Button>("AiSettingsButton")!;
        static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var frames = Environment.GetCommandLineArgs().Contains("--frames");
        var drawSheet = window.Sheets.GetType().GetMethod("ApplyMotionFrame", BindingFlags.NonPublic | BindingFlags.Instance)!;
        // 逐帧导出时暂停真实计时，避免截图耗时影响采样位置。
        static void PauseTimer(object target, string field) =>
            ((DispatcherTimer)target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!).Stop();
        if (frames) Shot("sheet-00");
        Click(settingsButton);
        if (!sheet.IsVisible || sheet.Opacity >= 1 || sheetCard.RenderTransform is not TranslateTransform { Y: > 0 })
            throw new Exception("Settings did not start opening");
        if (frames) PauseTimer(window.Sheets, "_motion");
        if (frames)
            for (int i = 1; i <= 5; i++)
            {
                drawSheet.Invoke(window.Sheets, new object[] { PocketMotion.FastMs * i / 5d });
                Shot($"sheet-{i:D2}");
            }
        Settle();
        Shot("settings");
        if (sheet.Opacity != 1 || sheetCard.RenderTransform is not TranslateTransform { Y: 0 } || body.Children.Count != 1)
            throw new Exception("Settings did not open");
        Click(window.FindControl<Button>("SheetCancelButton")!);
        if (!sheet.IsVisible || sheetCard.IsHitTestVisible || body.Children.Count != 1)
            throw new Exception("Closing sheet lost its content or accepts clicks");
        if (frames) PauseTimer(window.Sheets, "_motion");
        if (frames)
            for (int i = 1; i <= 4; i++)
            {
                drawSheet.Invoke(window.Sheets, new object[] { PocketMotion.FastMs * i / 4d });
                Shot($"sheet-{i + 5:D2}");
            }
        Settle();
        if (sheet.IsVisible || body.Children.Count > 0) throw new Exception("Settings did not close");
        Click(settingsButton);
        Settle();
        window.Sheets.Backdrop_OnPointerPressed(sheet);
        drawSheet.Invoke(window.Sheets, new object[] { PocketMotion.FadeMs * 0.5 });
        var intermediate = sheet.Opacity;
        Click(settingsButton);
        if (intermediate is <= 0 or >= 1 || sheet.Opacity != intermediate) throw new Exception("Reopen jumped");
        Settle();
        if (!sheet.IsVisible || body.Children.Count != 1 || sheet.Opacity != 1 || !sheetCard.IsHitTestVisible)
            throw new Exception("Reopened sheet was lost");
        SettingsAudit.EditCardSheet(body);
        Click(window.FindControl<Button>("SheetOkButton")!);
        Settle();
        if (sheet.IsVisible || settings.Ai.Backend != AiBackend.AiIslandApi || !settings.Ai.PockAi.Enabled)
            throw new Exception("Settings save");
        // 仅用模拟快照驱动卡片，未安装服务时也能验证同步、显示与数据隔离。
        var pock = (PockAiCard)host.Content!;
        SettingsAudit.CheckCardSheet(pock,settings,output);
        var agentButton = pock.FindControl<Button>("AgentButton")!;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var cardType = typeof(PockAiCard);
        input.Text = "本地草稿";
        Click(agentButton);
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        object Snapshot(Guid current)
        {
            var turn = new { Prompt = "请整理这份讲义的重点", Answer = "重点是理解平面镜成像的特点，并能用光路图解释成像原理。",
                Status = "Completed", ReasoningLevel = "Low", Attachments = new[] { new { Name = "光学讲义.pdf" } } };
            var sessions = new[] {
                new { Id = firstId, Title = "八年级物理 · 光的反射", WorkspacePath = @"C:\示例\物理备课", Turns = new[] { turn } },
                new { Id = secondId, Title = "周五课堂小测", WorkspacePath = "", Turns = new[] { turn with { Prompt = "准备小测", Answer = "已准备" } } }
            };
            return typeof(AiIslandBridge).GetMethod("ReadHistory", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { new { Status = "Completed", CurrentSessionId = current,
                    DefaultReasoningLevel = "High", Sessions = sessions, CurrentContext = new { UsedTokens = 8192, LimitTokens = 32768 } } })!;
        }
        void Sync(Guid current) => cardType.GetMethod("ApplyHistory", flags)!.Invoke(pock, new[] { Snapshot(current) });
        cardType.GetField("_model", flags)!.SetValue(pock, "DeepSeek-V3.2");
        Sync(firstId);
        // 工作区名取 Path.GetFileName：Windows 上剥离反斜杠，Linux 沙箱反斜杠不是分隔符
        var workspaceName = pock.FindControl<TextBlock>("WorkspaceName")!.Text ?? "";
        if (!pock.FindControl<TextBlock>("RuntimeText")!.Text!.Contains("25%") ||
            !pock.FindControl<TextBlock>("RuntimeText")!.Text!.Contains("高") ||
            (workspaceName != "物理备课" && !workspaceName.EndsWith("物理备课", StringComparison.Ordinal)))
            throw new Exception("Session metadata");
        var add = cardType.GetMethod("AddLocalFile", flags)!;
        add.Invoke(pock, new object[] { Path.Combine(AppContext.BaseDirectory, "pockheadless.deps.json") });
        add.Invoke(pock, new object[] { Path.Combine(AppContext.BaseDirectory, "pockheadless.runtimeconfig.json") });
        if (!pock.FindControl<TextBlock>("AttachmentText")!.Text!.Contains("、")) throw new Exception("Multi-file draft");
        Click(pock.FindControl<Button>("AttachmentClearButton")!);
        window.SetStatus("");
        Shot("agent");
        Click(pock.FindControl<Button>("WorkspaceButton")!);
        Settle();
        Shot("workspace");
        window.Sheets.Close();
        Settle();
        Click(pock.FindControl<Button>("SessionsButton")!);
        Settle();
        Shot("sessions");
        if (Environment.GetCommandLineArgs().Contains("--api-types") &&
            body.Children.OfType<StackPanel>().Single().Children.OfType<Grid>().Sum(row => row.Children.Count) != 4)
            throw new Exception("Missing session actions");
        window.Sheets.Close();
        Settle();
        add.Invoke(pock, new object[] { Path.Combine(AppContext.BaseDirectory, "pockheadless.deps.json") });
        Sync(secondId);
        if (pock.FindControl<Border>("AttachmentBar")!.IsVisible ||
            pock.FindControl<TextBlock>("SessionText")!.Text != "周五课堂小测") throw new Exception("Session isolation");
        Click(agentButton);
        if (input.Text != "本地草稿" || cardType.GetField("_history", flags)!.GetValue(pock) != null)
            throw new Exception("Chat restoration");
        input.Text = "";
        window.SetStatus("");
        window.Width = 240;
        window.Height = 260;
        Shot("pockai-small");
        Click(settingsButton);
        Settle();
        Shot("settings-small");
        window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None);
        Settle();
        if (sheet.IsVisible) throw new Exception("Escape did not close settings");
        window.Width = 320;
        window.Height = 460;
        SelectCard("time");
        Settle();
        // 可选导出：按 25 fps 采样同一条实际动画曲线，保证慢速机器也不会跳帧。
        if (Environment.GetCommandLineArgs().Contains("--frames"))
        {
            var render = typeof(PocketWindow).GetMethod("ApplyCardTransitionFrame", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var index = 0;
            foreach (var card in new[] { "time", "shortcuts", "panel", "notices", "pockai" })
            {
                SelectCard(card);
                PauseTimer(window, "_transitionTimer");
                if (card == "time") UseSampleWeather();
                for (var frame = 0; frame <= 5; frame++)
                {
                    render.Invoke(window, new object[] { frame / 5d });
                    Shot($"frame-{index++:D2}");
                }
            }
        }
        foreach (var id in new[] { "shortcuts", "panel", "notices", "timetable" })
        {
            SelectCard(id);
            Settle();
            Shot(id);
            if (host.Content is NoticesCard notices)
                SettingsAudit.TestNotices(window,notices,settings);
        }

        // 值日生三种显示模式（标准 / 极简 / 完整，含明天预览与未排班灰显）
        InjectDuty(DutyMock.BuildService());
        SelectCard("duty");
        Settle();
        Shot("duty");
        var dutyCard = (DutyCard)host.Content!;
        var dutyHost = dutyCard.FindControl<StackPanel>("Host")!;
        if (dutyHost.Children.Count == 0 || dutyHost.Children[0] is not Grid)
            throw new Exception("Duty standard mode should render plan title");
        settings.Duty.DisplayMode = 1;
        dutyCard.ReloadSettings();
        Settle();
        Shot("duty-compact");
        settings.Duty.DisplayMode = 2;
        dutyCard.ReloadSettings();
        Settle();
        Shot("duty-full");
        if (!dutyHost.Children.OfType<TextBlock>().Any(t => t.Text == "明天"))
            throw new Exception("Duty full mode missing tomorrow section");
        settings.Duty.DisplayMode = 0;
        SelectCard("timetable");
        Settle();
        var timetable = (TimetableCard)host.Content!;
        if (window.Width != settings.Timetable.TimetableWidth || window.Height != settings.Timetable.TimetableHeight)
            throw new Exception("Timetable size");
        var data = new TimetableViewModel { PlanName = "周一 · 上午", HasPlan = true, StatusLine = "下一节  英语  10:00" };
        var subjects = new[] { "语文", "数学", "大课间", "英语", "物理" };
        for (var i = 0; i < subjects.Length; i++)
        {
            var start = TimeSpan.FromHours(8) + TimeSpan.FromMinutes(i * 50 - (i >= 3 ? 30 : 0));
            data.Rows.Add(new TimetableRow
            {
                Period = i >= 3 ? i : i + 1, Title = subjects[i], Start = start, IsBreak = i == 2,
                End = start + TimeSpan.FromMinutes(i == 2 ? 20 : 45),
                State = i == 0 ? TimetableRowState.Past : i == 1 ? TimetableRowState.Current : TimetableRowState.Future,
                LeftTime = i == 1 ? TimeSpan.FromMinutes(17) : null
            });
        }
        var deps = (TimetableViewDeps)typeof(TimetableCard).GetMethod("BuildDeps", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(timetable, null)!;
        settings.Timetable.FontScale = 1.25;
        var scaled = (TimetableViewDeps)typeof(TimetableCard).GetMethod("BuildDeps", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(timetable, null)!;
        if (Math.Abs(scaled.FontNormal - deps.FontNormal * 1.25) > .01) throw new Exception("Timetable font scale");
        settings.Timetable.FontScale = 1;
        new FullTimetableView(timetable.FindControl<StackPanel>("ListHost")!).Rebuild(data, deps);
        Shot("lessons");
        settings.PresentationModeKey = "swipe";
        window.ApplyPresentationMode();
        SelectCard("pockai");
        if (host.Opacity >= 1) throw new Exception("Swipe gradient did not start");
        using (var delay = new CancellationTokenSource(TimeSpan.FromMilliseconds(240)))
            Dispatcher.UIThread.MainLoop(delay.Token);
        Shot("swipe");
        var intro = (ChatStart)((PockAiCard)host.Content!).FindControl<StackPanel>("AiChatPanel")!.Children.Single();
        if (!intro.FindControl<StackPanel>("Suggestions")!.IsVisible)
            throw new Exception("Missing suggestions after switching cards");
        settings.SwipeLayeredGradient = false;
        SelectCard("panel");
        if (host.Opacity != 1) throw new Exception("Swipe gradient was not disabled");
        settings.SwipeLayeredGradient = true;
        settings.PresentationModeKey = "normal";
        window.ApplyPresentationMode();
        if (host.Opacity != 1 || host.RenderTransform != null)
            throw new Exception("Stale swipe transform");
        settings.Appearance.Theme = SidebarTheme.White;
        settings.Typography.FontColor = "#125289";
        window.ApplyAppearance();
        Shot("ink");
        if (title.Foreground is not ISolidColorBrush ink || ink.Color != Color.Parse("#125289"))
            throw new Exception($"Custom font color: {title.Foreground}");
        settings.Typography.FontColor = "#80125289";
        window.ApplyAppearance();
        if (ink.Color != Color.Parse("#80125289") ||
            window.GetBrush("SidebarSubtleBrush") is not ISolidColorBrush { Color.A: 111 })
            throw new Exception("Card ink alpha");
        settings.Typography.FontColor = "#125289";
        window.ApplyAppearance();
        var companions = (Dictionary<string, PocketWindow>)typeof(PocketWindow)
            .GetField("_companions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        void ChangeMode(string key)
        {
            settings.PresentationModeKey = key;
            window.ApplyPresentationMode();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        ChangeMode("multi");
        Console.WriteLine("Companions: " + string.Join(",", companions.Keys));
        if (companions.Count != 6 || companions.Values.Any(c => !c.IsVisible)) throw new Exception("Independent windows");
        settings.Features.Panel = settings.Features.Shortcuts = settings.Features.Notices = false;
        window.ApplyAppearance();
        if (companions.Keys.Any(id => id is "panel" or "shortcuts" or "notices") || companions.Count != 3)
            throw new Exception("Disabled companion cards");
        settings.Features.Panel = settings.Features.Shortcuts = settings.Features.Notices = true;
        window.ApplyAppearance();
        if (companions.Count != 6) throw new Exception("Re-enabled companion cards");
        var aiChild = companions["pockai"];
        aiChild.Width = 416;
        aiChild.SaveBounds(true);
        Click(settingsButton);
        if (!aiChild.Sheets.IsOpen || window.Sheets.IsOpen) throw new Exception("Sheet went to wrong window");
        aiChild.Sheets.Close();
        window.Hide();
        if (companions.Values.Any(c => c.IsVisible)) throw new Exception("Hidden group");
        window.Show();
        settings.Features.Clock = false;
        window.ApplyAppearance();
        if (companions.Count != 5 || ((ICard)host.Content!).Id == "time") throw new Exception("Disabled primary");
        settings.Features.Clock = true;
        window.ApplyAppearance();
        // 0.12.0.4 起侧边栏是独立的 SidebarWindow（不再由主窗口缩成 8px 把手），
        // 旧的主窗口「侧边栏模式」断言已不适用；这里只确认旧模式键不再留住副窗。
        ChangeMode("sidebar");
        if (companions.Count != 0) throw new Exception("Window leak");
        Shot("legacy-sidebar-skipped");
        ChangeMode("multi");
        if (companions["pockai"].Width != 416) throw new Exception("Independent size was lost");
        ChangeMode("normal");
        settings.Typography.FontColor = "";
        window.ApplyAppearance();
        if (title.Foreground is ISolidColorBrush original && original.Color == Color.Parse("#125289")) throw new Exception("Color reset");
        settings.Appearance.UseAcrylic = false;
        settings.Appearance.Opacity = 100;
        window.ApplyAppearance();
        if (window.FindControl<Border>("PanelRoot")!.Background is not ISolidColorBrush { Color.A: 0 })
            throw new Exception("Transparent background");
        settings.Appearance.UseAcrylic = true;
        window.ApplyAppearance();
        window.FindControl<Button>("CollapseButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Shot("collapsed");
        if (!window.FindControl<Border>("CollapsedRoot")!.IsVisible)
            throw new Exception("Collapse");
        window.Sheets.Open("关窗测试", new TextBlock());
        window.Close();
        if (sheet.IsVisible || body.Children.Count > 0) throw new Exception("Closing window left an active sheet");
        settings.IsCollapsed = false;
        settings.TrayIconEnabled = false;
        settings.PresentationModeKey = "multi";
        var reopened = new PocketWindow(plugin);
        reopened.Show();
        Dispatcher.UIThread.RunJobs();
        var restored = (Dictionary<string, PocketWindow>)typeof(PocketWindow)
            .GetField("_companions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reopened)!;
        if (restored.Count != 6 || restored["pockai"].Width != 416) throw new Exception("Restart did not restore multi");
        reopened.Close();
        if (restored.Count != 0) throw new Exception("Closing group leaked children");
        CheckPreferences(plugin, output);
        Console.WriteLine("Desktop checks passed");
    }

    private static void CheckPreferences(PocketPlugin plugin, string output)
    {
        var settings = plugin.Settings;
        settings.Appearance.BackgroundImagePath = "";
        static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        typeof(PocketPlugin).GetProperty("Current")!.SetValue(null, plugin);
        var mainPage = new ClassSidePocket.Views.Settings.PocketMainSettingsPage();
        var cardsPage = new ClassSidePocket.Views.Settings.PocketCardsSettingsPage();
        var options = new Window { Width = 350, Height = 550, Content = mainPage };
        options.Show();
        void PreviewOptions(string name)
        {
            Dispatcher.UIThread.RunJobs();
            options.UpdateLayout();
            using var previous = options.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            using var frame = options.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(output, name + ".png"));
        }
        void WaitForLayout()
        {
            Dispatcher.UIThread.RunJobs();
            options.UpdateLayout();
            using var wait = new CancellationTokenSource(TimeSpan.FromMilliseconds(380));
            Dispatcher.UIThread.MainLoop(wait.Token);
        }
        var toggle = mainPage.FindControl<Button>("LayoutToggle")!;
        var appearance = mainPage.FindControl<SettingsSection>("AppearanceSection")!;
        WaitForLayout();
        PreviewOptions("preferences");
        options.Width = 860;
        options.Height = 840;
        PreviewOptions("preferences-home");
        options.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        WaitForLayout();
        PreviewOptions("preferences-dark");
        options.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        Click(toggle);
        WaitForLayout();
        PreviewOptions("preferences-old");
        if (!settings.UseClassicSettings || mainPage.GetVisualDescendants().OfType<Expander>().Any())
            throw new Exception("Classic settings not active");
        Click(toggle);
        options.Width = 350;
        options.Height = 550;
        WaitForLayout();
        var expander = appearance.GetVisualDescendants().OfType<Expander>().First();
        expander.IsExpanded = true;
        WaitForLayout();
        if (!appearance.IsExpanded) throw new Exception("Section state");
        PreviewOptions("preferences-appearance");
        var box = mainPage.FindControl<ComboBox>("ThemeCombo")!;
        if (Grid.GetRow(box) != 1) throw new Exception("Narrow preference row");
        options.Width = 860;
        WaitForLayout();
        PreviewOptions("preferences-wide");
        var acrylic = mainPage.FindControl<CheckBox>("AcrylicCheck")!;
        var acrylicBefore = settings.Appearance.UseAcrylic;
        var target = acrylic.TranslatePoint(new Point(acrylic.Bounds.Width - 27, acrylic.Bounds.Height / 2), options)!.Value;
        void ClickSwitch()
        {
            options.MouseDown(target, Avalonia.Input.MouseButton.Left);
            options.MouseUp(target, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        ClickSwitch();
        if (settings.Appearance.UseAcrylic == acrylicBefore) throw new Exception("Toggle did not apply");
        ClickSwitch();
        if (settings.Appearance.UseAcrylic != acrylicBefore) throw new Exception("Toggle did not restore");
        if (Grid.GetRow(box) != 0) throw new Exception("Wide preference row");
        options.Width = 320;
        PreviewOptions("preferences-min");
        if (Grid.GetRow(box) != 1) throw new Exception("Minimum preference row");
        options.Width = 350;
        appearance.IsExpanded = false;
        mainPage.FindControl<SettingsSection>("TypographySection")!.IsExpanded = true;
        WaitForLayout();
        var inputColor = mainPage.FindControl<ColorPicker>("InkPicker")!;
        if (TypographySettings.TryFontColor("#xyz", out _) || TypographySettings.TryFontColor("#1234567", out _))
            throw new Exception("Invalid ink accepted");
        inputColor.Color = Color.Parse("#1252ab");
        if (settings.Typography.FontColor != "#1252AB") throw new Exception("RGB picker");
        inputColor.Color = Color.Parse("#800067C0");
        if (settings.Typography.FontColor != "#800067C0") throw new Exception("Alpha picker");
        inputColor.Color = Color.Parse("#0ACBFA");
        // 0.12.0.4 起侧边栏是独立开关（SidebarToggle），不再是「侧边栏」单选项；
        // 且窗口模式（multi）独占侧边栏——先切回普通模式再开开关
        mainPage.FindControl<RadioButton>("ModeNormalRadio")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        mainPage.FindControl<CheckBox>("SidebarToggle")!.IsChecked = true;
        if (!settings.Sidebar.Enabled || settings.PresentationModeKey != "normal")
            throw new Exception("Sidebar settings");
        options.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        options.UpdateLayout();
        var scroll = mainPage.FindControl<ScrollViewer>("MainSettingsScroll")!;
        var colorY = inputColor.TranslatePoint(default, (Control)scroll.Content!)!.Value.Y;
        scroll.Offset = new Vector(0, Math.Max(0, colorY - 300));
        WaitForLayout();
        PreviewOptions("preferences-color");
        if (Environment.GetCommandLineArgs().Contains("--fluent-avalonia"))
        {
            options.Width = 610;
            options.Height = 820;
            options.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            WaitForLayout();
            var center = inputColor.TranslatePoint(new Point(inputColor.Bounds.Width / 2, inputColor.Bounds.Height / 2), options)!.Value;
            options.MouseMove(center);
            options.MouseDown(center, Avalonia.Input.MouseButton.Left);
            options.MouseUp(center, Avalonia.Input.MouseButton.Left);
            WaitForLayout();
            PreviewOptions("preferences-picker");
            var flyout = inputColor.GetVisualDescendants().OfType<Button>().FirstOrDefault()?.Flyout as Flyout;
            if (flyout is not { IsOpen: true, Content: Control panel } || TopLevel.GetTopLevel(panel) is not { } popup)
                throw new Exception("Native color popup did not open");
            var spectrum = panel.GetVisualDescendants().OfType<ColorSpectrum>().First(x => x.IsEffectivelyVisible);
            var samplePoint = spectrum.TranslatePoint(new Point(spectrum.Bounds.Width * .3, spectrum.Bounds.Height * .35), popup)!.Value;
            popup.MouseMove(samplePoint);
            popup.MouseDown(samplePoint, Avalonia.Input.MouseButton.Left);
            popup.MouseUp(samplePoint, Avalonia.Input.MouseButton.Left);
            WaitForLayout();
            if (settings.Typography.FontColor == "#0ACBFA" ||
                settings.Typography.FontColor != TypographySettings.FormatFontColor(inputColor.Color))
                throw new Exception("Spectrum did not update ink");
            foreach (var i in new[] { 1, 2, 0 })
            {
                inputColor.SelectedIndex = i;
                WaitForLayout();
                if (inputColor.SelectedIndex != i) throw new Exception("Picker tab " + i);
            }
            flyout.Hide();
            options.Width = 350;
            options.Height = 550;
            options.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        }
        Click(mainPage.FindControl<Button>("ResetInkButton")!);
        if (settings.Typography.FontColor != "") throw new Exception("Reset custom color");
        options.Content = cardsPage;
        WaitForLayout();
        PreviewOptions("preferences-cards");
        cardsPage.FindControl<TabStrip>("CardsTabControl")!.SelectedIndex = 2;
        WaitForLayout();
        PreviewOptions("preferences-ai");
        cardsPage.FindControl<SettingsSection>("AISection")!.IsExpanded = false;
        cardsPage.FindControl<SettingsSection>("ApiSection")!.IsExpanded = true;
        WaitForLayout();
        PreviewOptions("preferences-api");
        var prompt = cardsPage.FindControl<TextBox>("AiPromptBox")!;
        var originalPrompt = settings.Ai.SystemPrompt;
        prompt.Text = "unsaved sample prompt";
        var cardsToggle = cardsPage.FindControl<Button>("LayoutToggle")!;
        Click(cardsToggle);
        WaitForLayout();
        PreviewOptions("preferences-ai-old");
        Click(cardsToggle);
        WaitForLayout();
        if (settings.UseClassicSettings || settings.Ai.SystemPrompt != originalPrompt ||
            prompt.Text != "unsaved sample prompt" || cardsPage.FindControl<TabStrip>("CardsTabControl")!.SelectedIndex != 2)
            throw new Exception("Layout switch changed AI draft or selection");
        AdminUnlockSession.Lock();
        settings.AdminPasswordHash = "test-lock";
        var lockedPage = new PocketCardsSettingsPage();
        options.Content = lockedPage;
        lockedPage.FindControl<TabStrip>("CardsTabControl")!.SelectedIndex = 2;
        WaitForLayout();
        Click(lockedPage.FindControl<Button>("LayoutToggle")!);
        WaitForLayout();
        if (lockedPage.FindControl<StackPanel>("AiFieldsPanel")!.IsEnabled ||
            !lockedPage.FindControl<StackPanel>("AiLockPanel")!.IsVisible) throw new Exception("Lock lost on layout switch");
        settings.AdminPasswordHash = "";
        var metrics = new ClassSidePocket.Views.Settings.WindowSettingsWindow { Width = 350, Height = 545 };
        metrics.Show();
        WaitForLayout();
        if (!metrics.Classes.Contains("classicSettings")) throw new Exception("Layout preference not restored");
        Click(metrics.FindControl<Button>("LayoutToggle")!);
        WaitForLayout();
        if (!metrics.Classes.Contains("modernSettings") || !lockedPage.Classes.Contains("modernSettings"))
            throw new Exception("Settings windows did not synchronize");
        options.Close();
        using (var wait = new CancellationTokenSource(TimeSpan.FromMilliseconds(250)))
            Dispatcher.UIThread.MainLoop(wait.Token);
        Dispatcher.UIThread.RunJobs();
        using var preview = metrics.CaptureRenderedFrame()!;
        preview.Save(Path.Combine(output, "preferences-window.png"));
        metrics.Close();
        typeof(PocketPlugin).GetProperty("Current")!.SetValue(null, null);
        Console.WriteLine("Preferences checks passed");
    }
}
