namespace ClassSidePocket.Messaging;

/*
 * PocketBus 的消息契约。全部为只读记录，集中在这里便于全局检索。
 * 卡片与外壳都只依赖这些消息类型，不互相引用。
 */

/// <summary>底部状态栏文字变化。谁都可以发，窗口消费。</summary>
public sealed record StatusMessage(string Text);

/// <summary>通知事项列表发生变化（新增 / 删除），影响通知条与动画计时器启停。</summary>
public sealed record NoticesChangedMessage(int Count);

/// <summary>当前激活的卡片变化。呈现模式发布，窗口与外壳服务消费。</summary>
public sealed record ActiveCardChangedMessage(string CardId);

/// <summary>外观设置变化（主题 / 透明度 / 背景图 / 字体）。设置页发布，窗口消费重绘。</summary>
public sealed record AppearanceChangedMessage;

/// <summary>功能开关（卡片开关）变化，锁图标与当前卡片可能需要切换。</summary>
public sealed record FeatureTogglesChangedMessage;

/// <summary>窗口几何变化（拖动 / 缩放 / 收起展开）。设置页订阅以同步输入框。</summary>
public sealed record WindowBoundsChangedMessage;

/// <summary>下课提醒流程结束，显示策略需要恢复提醒前的状态。</summary>
public sealed record ReminderFinishedMessage;
