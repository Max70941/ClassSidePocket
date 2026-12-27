using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassSidePocket;
using ClassSidePocket.Views;

/// <summary>OOBE 无头渲染验证：真实实例化 OobeWindow，截图 Splash 与各引导页。</summary>
internal static class OobePreview
{
    public static void Run()
    {
        AppBuilder.Configure<TestApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        if (Application.Current is not null)
            Application.Current.RequestedThemeVariant = ThemeVariant.Dark;

        var output = Path.Combine(AppContext.BaseDirectory, "oobe");
        Directory.CreateDirectory(output);

        var plugin = new PocketPlugin();
        var oobe = new OobeWindow(plugin);
        oobe.Show();
        Dispatcher.UIThread.RunJobs();

        void Settle()
        {
            for (var i = 0; i < 20; i++)
            {
                Thread.Sleep(20);
                Dispatcher.UIThread.RunJobs();
            }
        }

        void Shot(string name)
        {
            Dispatcher.UIThread.RunJobs();
            oobe.UpdateLayout();
            using var first = oobe.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            using var frame = oobe.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(output, name + ".png"));
            Console.WriteLine(name + " " + frame.PixelSize);
        }

        Shot("oobe-splash");
        typeof(OobeWindow).GetMethod("FinishSplash", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(oobe, null);
        Settle();
        Shot("oobe-welcome");

        var stepType = typeof(OobeWindow).GetNestedType("Step", BindingFlags.NonPublic)!;
        var showStep = typeof(OobeWindow).GetMethod("ShowStep", BindingFlags.NonPublic | BindingFlags.Instance)!;
        void Go(string step, int dir)
        {
            showStep.Invoke(oobe, new object[] { Enum.Parse(stepType, step), dir });
            Settle();
        }

        Go("Profile", 1); Shot("oobe-profile");
        Go("Presentation", 1); Shot("oobe-presentation");
        Go("Cards", 1); Shot("oobe-cards");
        Go("Appearance", 1); Shot("oobe-appearance");
        Go("Behavior", 1); Shot("oobe-behavior");
        Go("Finish", 1); Shot("oobe-finish");
        Console.WriteLine("OOBE preview rendered");
    }
}
