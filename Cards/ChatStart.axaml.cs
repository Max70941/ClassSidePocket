using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace ClassSidePocket.Cards;

/// <summary>两种问答卡共用的空白页。点选只插入草稿，不发送、不覆盖已有输入。</summary>
public partial class ChatStart : UserControl
{
    private readonly TextBox _input;

    public ChatStart(TextBox input, string hint)
    {
        _input = input;
        InitializeComponent();
        Hint.Text = hint;
    }

    public static void Show(StackPanel panel, TextBox input, ScrollViewer viewport, string hint)
    {
        if (panel.Children.Count != 0) return;
        panel.VerticalAlignment = VerticalAlignment.Center;
        var start = new ChatStart(input, hint);
        start.Resize(viewport.Bounds.Height);
        start.AttachedToVisualTree += (_, _) =>
        {
            start.Resize(viewport.Bounds.Height);
            viewport.SizeChanged += OnResize;
        };
        start.DetachedFromVisualTree += (_, _) => viewport.SizeChanged -= OnResize;
        panel.Children.Add(start);
        void OnResize(object? sender, SizeChangedEventArgs args) => start.Resize(args.NewSize.Height);
    }

    private void Resize(double height)
    {
        Spark.IsVisible = height >= 266;
        Suggestions.IsVisible = height >= 154;
        Greeting.IsVisible = height >= 216 || height is >= 68 and < 154;
        Hint.IsVisible = height < 154 || height >= 246;
        Hint.Margin = new Avalonia.Thickness(0, 6, 0, height >= 246 ? 18 : 0);
    }

    public static void Dismiss(StackPanel panel)
    {
        if (panel.Children.Count == 1 && panel.Children[0] is ChatStart)
            panel.Children.Clear();
        panel.VerticalAlignment = VerticalAlignment.Top;
    }

    private void InsertPrompt(object? sender, RoutedEventArgs e)
    {
        if (!_input.IsEnabled || sender is not Button { Tag: string prompt }) return;
        _input.Text = prompt + _input.Text;
        _input.CaretIndex = _input.Text.Length;
        _input.Focus();
    }
}
