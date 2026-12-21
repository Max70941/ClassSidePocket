using System;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using ClassSidePocket.PresentationModes;

namespace ClassSidePocket.Shell.Sheet;

/// <summary>
/// 窗口外壳对外暴露的最小接口：弹层控件、画刷解析、状态文字。
/// 卡片与外壳服务都只依赖这个接口，不直接引用 PocketWindow 类型。
/// </summary>
public interface IShellSurface
{
    /// <summary>通用弹层遮罩容器。</summary>
    Grid SheetHost { get; }

    Border SheetCard { get; }
    ScrollViewer SheetScroll { get; }

    /// <summary>弹层标题。</summary>
    TextBlock SheetTitle { get; }

    /// <summary>弹层内容容器（调用方填充）。</summary>
    StackPanel SheetBody { get; }

    /// <summary>弹层「保存 / 确定」按钮。</summary>
    Button SheetOkButton { get; }

    /// <summary>弹层「取消 / 关闭」按钮。</summary>
    Button SheetCancelButton { get; }

    /// <summary>弹层附加动作按钮（如「删除」「恢复默认」）。</summary>
    Button SheetExtraButton { get; }

    /// <summary>底部状态栏文字。</summary>
    TextBlock StatusText { get; }

    /// <summary>解析主题画刷：先查窗口资源，再退应用级资源。</summary>
    IBrush GetBrush(string key);

    /// <summary>读窗口资源里的字号值（如 SidebarFontSmall）。</summary>
    double GetFontSize(string key);
}

/// <summary>
/// 通用弹层 + 表单辅助服务：设置页、表单、选择菜单都复用它，避免为每个功能单独开窗口。
/// </summary>
public sealed class SheetService
{
    private readonly IShellSurface surface;
    private readonly TranslateTransform _offset = new();
    private readonly DispatcherTimer _motion = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private long _started;
    private double _from;
    private double _offsetFrom;
    private bool _closing;
    private IInputElement? _returnFocus;

    public SheetService(IShellSurface surface)
    {
        this.surface = surface;
        surface.SheetCard.RenderTransform = _offset;
        _motion.Tick += (_, _) => ApplyMotionFrame(Stopwatch.GetElapsedTime(_started).TotalMilliseconds);
    }

    private Action? _sheetOk;
    private Action? _sheetExtra;

    /// <summary>弹层是否打开着。显示策略的「忙」判定用它：上课时用户正在弹层里编辑，不硬藏窗口。</summary>
    public bool IsOpen => surface.SheetHost.IsVisible;

    /// <summary>
    /// 打开弹层。body 由调用方用 <see cref="Label"/> / <see cref="TextField"/> 等辅助方法拼出来。
    /// </summary>
    public void Open(
        string title,
        Control body,
        Action? onOk = null,
        string okText = "保存",
        string? extraText = null,
        Action? onExtra = null)
    {
        surface.SheetTitle.Text = title;
        surface.SheetBody.Children.Clear();
        surface.SheetBody.Children.Add(body);

        _sheetOk = onOk;
        _sheetExtra = onExtra;

        surface.SheetOkButton.Content = okText;
        surface.SheetOkButton.IsVisible = onOk is not null;
        surface.SheetCancelButton.Content = onOk is null ? "关闭" : "取消";

        surface.SheetExtraButton.Content = extraText ?? "";
        surface.SheetExtraButton.IsVisible = onExtra is not null && !string.IsNullOrEmpty(extraText);

        if (!IsOpen)
        {
            _returnFocus = TopLevel.GetTopLevel(surface.SheetHost)?.FocusManager?.GetFocusedElement();
            surface.SheetHost.Opacity = 0;
            _offset.Y = 14;
            surface.SheetHost.IsVisible = true;
        }
        surface.SheetScroll.Offset = default;
        surface.SheetCard.IsHitTestVisible = true;
        surface.SheetHost.Focus();
        Animate(false);
    }

    public void Close()
    {
        if (!IsOpen || _closing) return;
        _sheetOk = _sheetExtra = null;
        surface.SheetCard.IsHitTestVisible = false;
        surface.SheetHost.Focus();
        Animate(true);
    }

    // 中途反向时从当前透明度和偏移续播。共用一只计时器，避免旧的关闭回调清掉新表单。
    // 与 AIIsland 浮层一致：位移走 167ms Entrance，遮罩透明度走 83ms 淡入淡出。
    private void Animate(bool closing)
    {
        _closing = closing;
        _from = surface.SheetHost.Opacity;
        _offsetFrom = _offset.Y;
        _started = Stopwatch.GetTimestamp();
        if (!PocketMotion.Enabled)
        {
            ApplyMotionFrame(PocketMotion.FastMs);
            return;
        }

        _motion.Start();
        ApplyMotionFrame(0);
    }

    private void ApplyMotionFrame(double elapsedMs)
    {
        var t = PocketMotion.Progress(elapsedMs, PocketMotion.FastMs);
        var eased = PocketMotion.Entrance.Ease(t);
        var fade = PocketMotion.Progress(elapsedMs, PocketMotion.FadeMs);
        surface.SheetHost.Opacity = _closing
            ? _from * (1 - fade)
            : _from + (1 - _from) * fade;
        _offset.Y = _offsetFrom + ((_closing ? 14 : 0) - _offsetFrom) * eased;
        if (t < 1) return;

        _motion.Stop();
        if (_closing)
        {
            var focus = _returnFocus;
            Reset();
            focus?.Focus();
        }
    }

    internal void Reset()
    {
        _motion.Stop();
        _returnFocus = null;
        _sheetOk = _sheetExtra = null;
        surface.SheetHost.IsVisible = false;
        surface.SheetBody.Children.Clear();
    }

    public void Ok_OnClick()
    {
        var action = _sheetOk;
        if (action is null)
        {
            Close();
            return;
        }

        action();
    }

    public void Cancel_OnClick() => Close();

    public void Extra_OnClick() => _sheetExtra?.Invoke();

    /// <summary>
    /// 只在点到遮罩本身（卡片外面）时关闭。
    /// </summary>
    public void Backdrop_OnPointerPressed(object? source)
    {
        if (ReferenceEquals(source, surface.SheetHost))
        {
            Close();
        }
    }

    /// <summary>设置底部状态栏文字。</summary>
    public void SetStatus(string text) => surface.StatusText.Text = text;

    #region 表单辅助

    // 表单继承卡片的字号偏好，限制窄窗口中字段和按钮的最大字号。
    public double FieldSize => Math.Clamp(surface.GetFontSize("SidebarFontSmall"), 12, 17);

    public TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = FieldSize,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Avalonia.Thickness(0, 4, 0, 0),
        Foreground = surface.GetBrush("SidebarSubtleBrush")
    };

    /// <summary>
    /// 一行说明文字（灰色小字）。
    /// </summary>
    public TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = FieldSize - 1,
        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        Foreground = surface.GetBrush("SidebarSubtleBrush")
    };

    public TextBlock Section(string text) => new()
    {
        Text = text,
        FontSize = FieldSize + 1,
        FontWeight = FontWeight.Bold,
        Margin = new Avalonia.Thickness(0, 6, 0, 0),
        Foreground = surface.GetBrush("SidebarForegroundBrush")
    };

    /// <summary>
    /// 标签 + 输入框。取值用返回的 getter。
    /// </summary>
    public (Control Control, Func<string> Get) TextField(
        string label,
        string value,
        string? placeholder = null,
        bool password = false,
        bool numeric = false)
    {
        var box = new TextBox
        {
            Text = value,
            FontSize = FieldSize,
            MinHeight = 30,
            // 0.10.6-dev 修「弹层标题被顶掉」：单行字段粘贴多行文本时，Avalonia 仍会
            // 按 \n 渲染成多行，无上限的期望高度会把弹层标题 / 底部按钮挤出可视区。
            // 这里限高 + 内部滚动兜底，字段语义仍是单行（AcceptsReturn 默认 false）。
            MaxHeight = 72,
            Padding = new Avalonia.Thickness(8, 4),
            Watermark = placeholder ?? ""
        };

        if (password)
        {
            box.PasswordChar = '●';
        }

        if (numeric)
        {
            box.KeyDown += (_, e) =>
            {
                if (e.Key is >= Avalonia.Input.Key.D0 and <= Avalonia.Input.Key.D9 ||
                    e.Key is >= Avalonia.Input.Key.NumPad0 and <= Avalonia.Input.Key.NumPad9 ||
                    e.Key is Avalonia.Input.Key.Back or Avalonia.Input.Key.Delete or Avalonia.Input.Key.Left
                        or Avalonia.Input.Key.Right or Avalonia.Input.Key.Tab or Avalonia.Input.Key.Home
                        or Avalonia.Input.Key.End)
                {
                    return;
                }

                e.Handled = true;
            };
        }

        var panel = new StackPanel { Spacing = 3 };
        panel.Children.Add(Label(label));
        panel.Children.Add(box);

        return (panel, () => box.Text?.Trim() ?? "");
    }

    public (Control Control, Func<bool> Get) CheckField(string label, bool value)
    {
        var check = new CheckBox
        {
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            IsChecked = value,
            FontSize = FieldSize,
            Margin = new Avalonia.Thickness(0, 4, 0, 0)
        };

        return (check, () => check.IsChecked == true);
    }

    public Control Buttons(params (string Text, Action OnClick)[] items)
    {
        var panel = new StackPanel { Spacing = 4 };
        foreach (var (text, onClick) in items)
        {
            var button = new Button
            {
                Content = text,
                Height = 34,
                MinHeight = 0,
                FontSize = FieldSize,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Padding = new Avalonia.Thickness(10, 0),
                CornerRadius = new Avalonia.CornerRadius(8),
                Background = surface.GetBrush("CardBrush"),
                BorderThickness = new Avalonia.Thickness(0),
                Foreground = surface.GetBrush("SidebarForegroundBrush")
            };
            button.Click += (_, _) => onClick();
            panel.Children.Add(button);
        }

        return panel;
    }

    public Avalonia.Controls.MenuItem MenuItem(string header, Action action)
    {
        var item = new Avalonia.Controls.MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    #endregion
}
