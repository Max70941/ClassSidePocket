using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using ClassSidePocket;
using ClassSidePocket.Cards;
using ClassSidePocket.Cards.Timetable;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Weather;
using ClassSidePocket.Services.Ai;
using Avalonia.Media.Imaging;
using ClassSidePocket.Views;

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
        foreach (var name in new[] { "数学练习册", "班级相册", "图书角", "课程资料", "作业文件夹" })
            settings.Shortcuts.Add(new ShortcutItem { Name = name });
        settings.Notices.Add(new NoticeItem { Text = "下节课带实验报告", Time = "08:30" });
        settings.Notices.Add(new NoticeItem { Text = "收数学练习册第 12 页", Time = "11:15" });
        settings.Notices.Add(new NoticeItem { Text = "图书角整理值日", Time = "16:30" });

        var sample = Environment.GetCommandLineArgs().Contains("--sample");
        typeof(AiIslandBridge).GetProperty("Current")!.SetValue(null,
            new AiIslandStatus(AiIslandLevel.Deep, "2.1.0.12", true, true, true));
        settings.Ai.Backend = AiBackend.AiIslandApi;
        settings.Features.Ai = settings.Ai.PockAi.Enabled = true;
        settings.Ai.PockAi.ShowScreenshotButton = settings.Ai.PockAi.ShowVoiceButton = true;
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
                drawSheet.Invoke(window.Sheets, new object[] { i / 5d });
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
                drawSheet.Invoke(window.Sheets, new object[] { i / 4d });
                Shot($"sheet-{i + 5:D2}");
            }
        Settle();
        if (sheet.IsVisible || body.Children.Count > 0) throw new Exception("Settings did not close");
        Click(settingsButton);
        Settle();
        window.Sheets.Backdrop_OnPointerPressed(sheet);
        drawSheet.Invoke(window.Sheets, new object[] { 0.5 });
        var intermediate = sheet.Opacity;
        Click(settingsButton);
        if (intermediate is <= 0 or >= 1 || sheet.Opacity != intermediate) throw new Exception("Reopen jumped");
        Settle();
        if (!sheet.IsVisible || body.Children.Count != 1 || sheet.Opacity != 1 || !sheetCard.IsHitTestVisible)
            throw new Exception("Reopened sheet was lost");
        Click(window.FindControl<Button>("SheetOkButton")!);
        Settle();
        if (sheet.IsVisible || settings.Ai.Backend != AiBackend.AiIslandApi || !settings.Ai.PockAi.Enabled)
            throw new Exception("Settings save");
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
        }
        var timetable = (TimetableCard)host.Content!;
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
        new FullTimetableView(timetable.FindControl<StackPanel>("ListHost")!).Rebuild(data, deps);
        Shot("lessons");
        settings.PresentationModeKey = "swipe";
        window.ApplyPresentationMode();
        SelectCard("pockai");
        using (var delay = new CancellationTokenSource(TimeSpan.FromMilliseconds(240)))
            Dispatcher.UIThread.MainLoop(delay.Token);
        Shot("swipe");
        var intro = (ChatStart)((PockAiCard)host.Content!).FindControl<StackPanel>("AiChatPanel")!.Children.Single();
        if (!intro.FindControl<StackPanel>("Suggestions")!.IsVisible)
            throw new Exception("Missing suggestions after switching cards");
        SelectCard("panel");
        settings.PresentationModeKey = "normal";
        window.ApplyPresentationMode();
        if (host.Opacity != 1 || host.RenderTransform != null)
            throw new Exception("Stale swipe transform");
        settings.Appearance.Theme = SidebarTheme.White;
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
    }
}
