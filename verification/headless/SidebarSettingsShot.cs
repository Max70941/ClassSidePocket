// 侧边栏专属设置页的无头渲染：真实实例化页面 + Skia 截图。
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassSidePocket;
using ClassSidePocket.Views.Settings;

internal static class SidebarSettingsShot
{
    private static void Wait(int ms = 400)
    {
        using var end = new CancellationTokenSource(ms);
        Dispatcher.UIThread.MainLoop(end.Token);
    }

    public static void Run(PocketPlugin plugin, string output)
    {
        var settings = plugin.Settings;

        void Shot(string name, bool enabled, bool dark, double width = 960)
        {
            settings.Sidebar.Enabled = enabled;
            var host = new Window
            {
                Width = width,
                Height = 1500,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
                Background = new Avalonia.Media.SolidColorBrush(
                    Avalonia.Media.Color.Parse(dark ? "#1F1F1F" : "#F3F3F3"))
            };
            host.Content = new PocketSidebarSettingsPage();
            host.Show();
            Wait();

            // 页面是 ScrollViewer：按内容实际高度截全
            var desired = host.Content is Control page ? page.Bounds.Height : 0;
            if (desired > 0)
            {
                host.Height = Math.Min(2400, Math.Max(360, desired + 24));
                host.UpdateLayout();
                Wait(250);
            }

            using var frame = host.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(output, name + ".png"));
            Console.WriteLine($"[截图] {name} {frame.PixelSize}");
            host.Close();
            Wait(120);
        }

        Shot("设置页-开启-浅色", true, false);
        Shot("设置页-开启-深色", true, true);
        Shot("设置页-未开启", false, false);
        Shot("设置页-窄窗口", true, false, 520);

        settings.Sidebar.Enabled = true;
        Console.WriteLine("Sidebar settings screenshots saved");
    }
}
