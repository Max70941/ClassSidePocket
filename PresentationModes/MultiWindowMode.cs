using Avalonia.Controls;
using ClassSidePocket.Cards;

namespace ClassSidePocket.PresentationModes;

/// <summary>独立窗口只持有一张卡，不改变普通模式的选中项。</summary>
public sealed class MultiWindowMode(IPresentationHost host, ICard card) : IPresentationMode
{
    public string Key => "multi";
    public string DisplayName => "窗口模式";
    public bool IsAvailable => true;
    public string CurrentCardId => card.Id;

    public void Attach()
    {
        BuildSwitcher(host.ModeCombo);
        host.CardHost.Content = card.Content;
        card.OnActivated();
        host.OnCardShown(card);
        host.SetStatus(card.StatusHint ?? "");
    }

    public void Detach()
    {
        card.OnDeactivated();
        host.CardHost.Content = null;
        host.ModeCombo.IsVisible = true;
    }

    public void ShowCard(string cardId)
    {
        if (cardId == card.Id) host.OnCardShown(card);
    }

    public void RefreshLocks() { } // 窗口集合跟随功能开关增减。
    public void BuildSwitcher(ComboBox combo) => combo.IsVisible = false;
}
