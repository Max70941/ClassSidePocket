using System;
using System.Collections.Generic;
using System.Linq;
using ClassIsland.Core.Abstractions.Services.NotificationProviders;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Models.Notification;
using ClassIsland.Shared;
using Microsoft.Extensions.Hosting;

namespace ClassSidePocket.Services.Notifications;

/// <summary>
/// 注册给 ClassIsland 的提醒提供方。
/// 面板里的「通知事项」通过它把文字送进 ClassIsland 的提醒系统
/// （会走用户自己的提醒设置、声音、遮罩和时长）。
/// </summary>
[NotificationProviderInfo(
    "9d1f7a52-6c4b-4e3a-8f21-2b7c5d90e4a1",
    "ClassSidePocket 提醒",
    "从 ClassSidePocket 的「通知事项」发送到 ClassIsland 提醒系统的消息。")]
public class SidebarNotificationProvider : NotificationProviderBase
{
}

/// <summary>
/// 发送提醒的薄封装。宿主不可用（比如在设计器里）时只返回失败，不抛异常。
/// <para>
/// 注意：这个提供方不能自己 <c>new</c>。ClassIsland 需要先在
/// <c>NotificationProviderRegistryService</c> 里登记过 <see cref="NotificationProviderInfo"/>，
/// 否则 <see cref="NotificationProviderBase"/> 的构造函数会直接抛异常。
/// 所以这里统一从 DI 容器里取 <c>PocketPlugin.Initialize</c> 注册的那个单例。
/// </para>
/// </summary>
public static class ClassIslandNotifier
{
    private static SidebarNotificationProvider? _provider;
    private static string? _lastError;
    private static DateTimeOffset _lastFailureAt = DateTimeOffset.MinValue;

    /// <summary>失败后的冷却时长：冷却期内不再反复尝试，过后允许重试。</summary>
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 把一段文字发到 ClassIsland 的提醒系统。
    /// </summary>
    /// <param name="text">要显示的文字。</param>
    /// <param name="seconds">这一条提醒停留的秒数。</param>
    /// <param name="useMask">是否使用全屏遮罩；false 时只显示浮层，不打断当前界面。</param>
    /// <param name="request">发出的提醒请求，可用 <see cref="Cancel"/> 提前收起。</param>
    /// <param name="error">失败原因。</param>
    public static bool TrySend(
        string text,
        int seconds,
        bool useMask,
        out NotificationRequest? request,
        out string error)
    {
        request = null;
        error = "";

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "内容为空";
            return false;
        }

        // 上次失败后的冷却期：期内不反复尝试，避免每条消息都抛一次异常；
        // 0.10.6-dev 修：之前一旦失败本次运行就永久锁死（Reset 全工程无人调用），
        // 现在冷却 30 秒后自动允许重试瞬态异常。
        if (_lastError is not null)
        {
            if (DateTimeOffset.UtcNow - _lastFailureAt < FailureCooldown)
            {
                error = _lastError;
                return false;
            }

            _lastError = null;
        }

        var provider = ResolveProvider();
        if (provider is null)
        {
            // 宿主还没起来：不缓存失败状态，等下次再试
            error = "提醒服务还没就绪";
            return false;
        }

        try
        {
            var duration = TimeSpan.FromSeconds(Math.Clamp(seconds, 2, 120));

            var overlay = NotificationContent.CreateSimpleTextContent(text);
            overlay.Duration = duration;

            var notification = new NotificationRequest
            {
                // MaskContent 是必填项；关掉遮罩时用 Empty，只留浮层
                MaskContent = useMask ? CreateMaskContent(text, duration) : NotificationContent.Empty,
                OverlayContent = overlay
            };

            provider.ShowNotification(notification);
            request = notification;
            return true;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            _lastFailureAt = DateTimeOffset.UtcNow;
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 兼容旧调用：使用默认时长和遮罩。
    /// </summary>
    public static bool TrySend(string text, out string error)
        => TrySend(text, 6, true, out _, out error);

    private static NotificationContent CreateMaskContent(string text, TimeSpan duration)
    {
        var mask = NotificationContent.CreateSimpleTextContent(text);
        mask.Duration = duration;
        return mask;
    }

    /// <summary>
    /// 从 DI 容器里取插件注册的那个提醒提供方实例。
    /// </summary>
    private static SidebarNotificationProvider? ResolveProvider()
    {
        if (_provider is not null)
        {
            return _provider;
        }

        try
        {
            // AddNotificationProvider<T>() 内部走 AddHostedService<T>()，
            // 所以实例在 IEnumerable<IHostedService> 里，而且和宿主是同一个单例。
            var hosted = IAppHost.GetService<IEnumerable<IHostedService>>();
            _provider = hosted?.OfType<SidebarNotificationProvider>().FirstOrDefault();
        }
        catch
        {
            _provider = null;
        }

        return _provider;
    }

    /// <summary>
    /// 立刻收起一条还在显示的提醒（删除事件时用）。
    /// </summary>
    public static void Cancel(NotificationRequest? request)
    {
        try
        {
            request?.Cancel();
        }
        catch
        {
            // 已经结束的提醒再取消会抛异常，这里忽略
        }
    }

    /// <summary>
    /// 丢掉缓存的失败状态，让下一次发送重新尝试初始化提供方。
    /// </summary>
    public static void Reset()
    {
        _lastError = null;
        _provider = null;
        _lastFailureAt = DateTimeOffset.MinValue;
    }
}
