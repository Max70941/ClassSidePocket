using System;
using System.Collections.Generic;

namespace ClassSidePocket.Messaging;

/// <summary>
/// 进程内强类型发布 / 订阅总线。用于卡片 ↔ 外壳解耦：课程事件、主题变化、
/// 模式切换、状态文字等跨层通知都从这里走，卡片之间不直接引用。
/// </summary>
/// <remarks>
/// 刻意保持克制（约 100 行）：不做跨进程、不做持久化消息、不做请求 / 响应语义。
/// 订阅用 weak 语义由调用方自行管理——<see cref="IDisposable"/> 返回值用于退订，
/// 组件销毁时必须退订，否则会内存泄漏。
/// </remarks>
public sealed class PocketBus
{
    private readonly Dictionary<Type, List<Delegate>> _handlers = new();

    /// <summary>
    /// 订阅一类消息。返回退订句柄，组件销毁时调用 <see cref="IDisposable.Dispose"/>。
    /// </summary>
    public IDisposable Subscribe<TMessage>(Action<TMessage> handler) where TMessage : notnull
    {
        if (!_handlers.TryGetValue(typeof(TMessage), out var list))
        {
            list = new List<Delegate>();
            _handlers[typeof(TMessage)] = list;
        }

        list.Add(handler);
        return new Subscription(this, typeof(TMessage), handler);
    }

    /// <summary>
    /// 发布一条消息。处理器逐个同步执行；单个处理器异常不阻断其它处理器。
    /// </summary>
    public void Publish<TMessage>(TMessage message) where TMessage : notnull
    {
        if (!_handlers.TryGetValue(typeof(TMessage), out var list))
        {
            return;
        }

        // 快照一份，避免处理器在遍历中退订导致集合被修改
        foreach (var handler in list.ToArray())
        {
            try
            {
                ((Action<TMessage>)handler)(message);
            }
            catch
            {
                // 总线不能被单个订阅者拖垮；异常就地吞掉
            }
        }
    }

    private void Unsubscribe(Type type, Delegate handler)
    {
        if (_handlers.TryGetValue(type, out var list))
        {
            list.Remove(handler);
            if (list.Count == 0)
            {
                _handlers.Remove(type);
            }
        }
    }

    private sealed class Subscription(PocketBus bus, Type type, Delegate handler) : IDisposable
    {
        public void Dispose() => bus.Unsubscribe(type, handler);
    }
}
