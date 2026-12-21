using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassIsland.Core.Abstractions.Services;
using ClassSidePocket;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Views.Settings;
using FluentAvalonia.UI.Controls;

internal static class SettingsMotionTests
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Wait(int ms = 140)
    {
        using var end = new CancellationTokenSource(ms);
        Dispatcher.UIThread.MainLoop(end.Token);
    }

    public static void Run(PocketPlugin plugin, string output)
    {
        var level = typeof(IThemeService).GetProperty(nameof(IThemeService.AnimationLevel))!;
        var original = IThemeService.AnimationLevel;
        var host = new Window { Width = 980, Height = 700, RequestedThemeVariant = ThemeVariant.Light };
        try
        {
            foreach (var mode in new[] { 0, 2, 1 })
            {
                level.SetValue(null, mode);
                var root = new PocketCardsSettingsPage();
                host.Content = root;
                if (!host.IsVisible) host.Show();
                Wait();
                var tabs = root.FindControl<TabStrip>("CardsTabControl")!;
                var pages = root.FindControl<Panel>("CategoryPages")!;
                var line = root.FindControl<Border>("SelectionIndicator")!;
                var expander = root.GetVisualDescendants().OfType<Expander>().First();
                var animation = ExpanderExt.GetExpanderAnimationType(expander);
                Console.WriteLine($"Level {mode}, expander '{animation}'");
                Check(mode != 0 || string.IsNullOrEmpty(animation), "Expander when disabled");
                Check(string.IsNullOrEmpty(animation), "ExpanderExt must not own the section animation");
                expander.IsExpanded = false;
                Wait(40);
                expander.IsExpanded = true;
                Wait(350);
                Check(expander.IsExpanded, "Interrupted expansion");
                for (var click = 0; click < 12; click++)
                {
                    expander.IsExpanded = click % 2 == 0;
                    Wait(8);
                }
                expander.IsExpanded = false;
                Wait(260);
                Check(!expander.IsExpanded &&
                      !expander.GetVisualDescendants().OfType<ContentPresenter>()
                          .Any(x => x.Classes.Contains("sectionContent") && x.IsEffectivelyVisible),
                    "Rapid collapse left visible content");
                Check(root.GetVisualDescendants().OfType<StackPanel>().Any(x => x.Classes.Contains("animated-intro")) == (mode == 2), "Intro level");
                Check(PocketMotion.FadeDuration.TotalMilliseconds == (mode > 0 ? 83 : 0), "Feedback duration");
                void Settled(int i)
                {
                    Check(pages.Children.Single(x => x.IsVisible) == pages.Children[i] &&
                        pages.Children[i].IsHitTestVisible && pages.Children[i].RenderTransform == null &&
                        pages.Children[i].Opacity == 1, "Page state");
                    Check(Math.Abs(((TranslateTransform)line.RenderTransform!).X + 13 - tabs.Bounds.Width * (i + .5) / 4) < .1, "Indicator position");
                }
                Settled(0);
                tabs.SelectedIndex = 2;
                if (mode == 0) Settled(2);
                else
                    Check(pages.Children[0].IsVisible && !pages.Children[0].IsHitTestVisible &&
                          pages.Children[2].RenderTransform is TranslateTransform { X: 32 }, "Forward transition");
                tabs.SelectedIndex = 3;
                tabs.SelectedIndex = 1;
                if (mode > 0) Check(pages.Children[1].RenderTransform is TranslateTransform { X: -32 }, "Back transition");
                Wait(320);
                Settled(1);
                tabs.SelectedIndex = 0;
                host.Width = 320;
                Wait();
                Settled(0);
                host.Width = 980;
                Wait();
                Settled(0);
            }
            var page = (PocketCardsSettingsPage)host.Content!;
            var toggle = page.FindControl<Button>("LayoutToggle")!;
            var presenter = toggle.GetVisualDescendants().OfType<ContentPresenter>().First();
            var bounds = toggle.Bounds;
            var center = toggle.TranslatePoint(new Point(bounds.Width / 2, bounds.Height / 2), host)!.Value;
            var outside = new Point(1, 1);
            var clicks = 0;
            toggle.Click += (_, _) => clicks++;
            Check(bounds.Height >= 32 && toggle.FontSize == 14 && toggle.CornerRadius.TopLeft == 4, "Button metrics");
            host.MouseMove(center);
            Wait();
            var hover = (presenter.Background as ISolidColorBrush)?.Color;
            host.MouseDown(center, MouseButton.Left);
            Wait();
            var pressed = (presenter.Background as ISolidColorBrush)?.Color;
            Check(toggle.IsPressed && clicks == 0 && bounds == toggle.Bounds, "Pressed feedback moved or activated");
            Check(hover == Color.Parse("#EAEAEA") && pressed == Color.Parse("#D9D9D9"), $"Hover/press {hover} {pressed}");
            host.MouseMove(outside, RawInputModifiers.LeftMouseButton);
            host.MouseUp(outside, MouseButton.Left);
            Check(clicks == 0 && !toggle.IsPressed, "Drag out did not cancel");
            host.MouseMove(center);
            host.MouseDown(center, MouseButton.Left);
            host.MouseUp(center, MouseButton.Left);
            Check(clicks == 1 && plugin.Settings.UseClassicSettings, "Release did not click exactly once");
            Wait(300);
            void KeyStroke(PhysicalKey key)
            {
                host.KeyPressQwerty(key, RawInputModifiers.None);
                host.KeyReleaseQwerty(key, RawInputModifiers.None);
            }
            toggle.Focus(NavigationMethod.Tab);
            KeyStroke(PhysicalKey.Space);
            Check(clicks == 2 && !plugin.Settings.UseClassicSettings, "Space");
            KeyStroke(PhysicalKey.Enter);
            Check(clicks == 3 && plugin.Settings.UseClassicSettings, "Enter");
            KeyStroke(PhysicalKey.Enter);
            Wait(300);
            toggle.IsEnabled = false;
            host.MouseDown(center, MouseButton.Left);
            host.MouseUp(center, MouseButton.Left);
            Check(clicks == 4 && !plugin.Settings.UseClassicSettings, "Disabled button");
            toggle.IsEnabled = true;
            host.MouseMove(outside);
            foreach (var dark in new[] { true, false })
            {
                host.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
                host.Background = new SolidColorBrush(Color.Parse(dark ? "#37393B" : "#F3F4F6"));
                Wait(320);
                var paths = page.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
                    .Where(x => x.IsEffectivelyVisible && x.StrokeThickness is 1.7 or 1.8).ToArray();
                Check(paths.Length > 1 && paths.All(x => (x.Stroke as ISolidColorBrush)?.Color ==
                    (dark ? Colors.White : Colors.Black)), "Monochrome icons");
                using var frame = host.CaptureRenderedFrame()!;
                var prefix = Environment.GetCommandLineArgs().Contains("--fluent-avalonia") ? "" : "fallback-";
                frame.Save(Path.Combine(output, prefix + (dark ? "navigation-dark.png" : "navigation-light.png")));
            }
            var aiTab = page.FindControl<TabStrip>("CardsTabControl")!;
            var target = aiTab.TranslatePoint(new Point(aiTab.Bounds.Width * .625, aiTab.Bounds.Height / 2), host)!.Value;
            host.MouseMove(target);
            host.MouseDown(target, MouseButton.Left);
            host.MouseUp(target, MouseButton.Left);
            Wait(310);
            Check(aiTab.SelectedIndex == 2 && page.FindControl<TextBlock>("SaveHint")!.Text!.Contains("手动"), "AI tab pointer switch");
            page.FindControl<SettingsSection>("AISection")!.IsExpanded = false;
            Wait(420);
            var save = page.FindControl<Button>("SaveButton")!;
            var savePresenter = save.GetVisualDescendants().OfType<ContentPresenter>().First();
            center = save.TranslatePoint(new Point(save.Bounds.Width / 2, save.Bounds.Height / 2), host)!.Value;
            host.MouseMove(center);
            Wait();
            Check(Math.Abs(savePresenter.Opacity - .94) < .01, "Accent hover");
            host.MouseDown(center, MouseButton.Left);
            Wait();
            Check(Math.Abs(savePresenter.Opacity - .87) < .01, "Accent press");
            host.MouseMove(outside, RawInputModifiers.LeftMouseButton);
            host.MouseUp(outside, MouseButton.Left);
            var guide = new GuideButton { Content = "Guide" };
            host.Content = guide;
            Wait();
            var opens = 0;
            guide.Click += (_, _) => opens++;
            guide.Focus(NavigationMethod.Tab);
            foreach (var key in new[] { PhysicalKey.Space, PhysicalKey.Enter })
            {
                host.KeyPressQwerty(key, RawInputModifiers.Control);
                host.KeyReleaseQwerty(key, RawInputModifiers.None);
                KeyStroke(key);
            }
            Check(opens == 2 && !guide.IsPressed, "Guide keyboard modifiers");
            Console.WriteLine("Settings motion, button and theme checks passed");
        }
        finally
        {
            host.Close();
            level.SetValue(null, original);
        }
    }
}
