using Avalonia.Controls;
using Avalonia.Media;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 多窗口独立卡片模式（key = "multi"）：每张卡片一个独立窗口。
/// 0.10-dev 明确只留占位——每卡一 HWND 会正面撞上置底竞争、EXSTYLE 样式位、
/// 拖动期抑制这批 Win32 坑（分析结论已沉淀进本目录各实现类注释），
/// 在普通选择模式与滑动模式稳定之前不实现。
/// </summary>
/// <remarks>滑动切换已由 <see cref="SwipeCardsMode"/> 实装（0.10.3-dev）。</remarks>
public sealed class MultiWindowMode : IPresentationMode
{
    public string Key => "multi";
    public string DisplayName => "多窗口独立卡片（规划中）";
    public bool IsAvailable => false;
    public string? CurrentCardId => null;

    public void Attach() => throw new NotSupportedException("多窗口独立卡片模式尚未实现（0.10-dev 预留）。");

    public void Detach()
    {
    }

    public void ShowCard(string cardId) => throw new NotSupportedException("多窗口独立卡片模式尚未实现。");

    public void RefreshLocks()
    {
    }

    public void BuildSwitcher(ComboBox combo)
    {
        combo.Items.Clear();
        combo.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = DisplayName, FontSize = 11 } });
        combo.IsEnabled = false;
    }
}
