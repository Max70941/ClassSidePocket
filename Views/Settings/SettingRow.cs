using Avalonia;
using Avalonia.Controls;

namespace ClassSidePocket.Views.Settings;

/// <summary>根据行实际可用宽度切换标签布局，保留输入框、焦点和绑定。</summary>
public sealed class SettingRow : Grid
{
    private bool? _stacked;
    protected override Size MeasureOverride(Size availableSize)
    {
        var stacked = availableSize.Width < 500;
        if (_stacked != stacked)
        {
            _stacked = stacked;
            ColumnDefinitions[0].Width = new GridLength(stacked ? 0 : 174);
            RowDefinitions = new RowDefinitions(stacked ? "Auto,Auto" : "Auto");
            foreach (var child in Children)
            {
                if (GetColumn(child) == 0)
                    SetColumnSpan(child, stacked ? ColumnDefinitions.Count : 1);
                else
                    SetRow(child, stacked ? 1 : 0);
            }
        }
        return base.MeasureOverride(availableSize);
    }
}
