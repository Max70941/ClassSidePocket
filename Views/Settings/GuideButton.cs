using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ClassSidePocket.Views.Settings;

// 引导入口保留按钮的焦点、按压和释放行为，避免快捷键误开向导。
public sealed class GuideButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    private bool _plainSpace;
    private bool _ignoreRelease;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
        {
            _plainSpace = false;
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                return;
            }
        }
        if (e.Key == Key.Space && !IsPressed) _plainSpace = true;
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        _ignoreRelease = e.Key == Key.Space && (!_plainSpace || e.KeyModifiers != KeyModifiers.None);
        if (e.Key == Key.Space) _plainSpace = false;
        try { base.OnKeyUp(e); }
        finally { _ignoreRelease = false; }
    }

    protected override void OnClick()
    {
        if (!_ignoreRelease) base.OnClick();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        _plainSpace = false;
        base.OnLostFocus(e);
    }
}
