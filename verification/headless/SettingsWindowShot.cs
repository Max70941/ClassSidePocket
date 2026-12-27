using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassSidePocket.Views.Settings;

internal static class SettingsWindowShot
{
    static void Wait(int ms = 300)
    {
        using var end = new CancellationTokenSource(ms);
        Dispatcher.UIThread.MainLoop(end.Token);
    }

    public static void Run(string output)
    {
        foreach (var dark in new[] { true, false })
        {
            var w = new WindowSettingsWindow
            {
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
            };
            w.Show();
            Wait(600);
            using var frame = w.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(output, $"settings-window-{(dark ? "dark" : "light")}.png"));
            Console.WriteLine($"[截图] settings-window-{(dark ? "dark" : "light")}.png");
            w.Close();
            Wait(120);
        }
        Console.WriteLine("Window settings screenshots saved");
    }
}
