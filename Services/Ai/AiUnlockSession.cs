using System;
using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// AI 问答的解锁状态，侧边栏窗口和插件设置页共用一份。
/// <para>
/// 解锁后按设置里的「可用时间」计时，时间到了自动回到锁定状态，
/// 下次使用需要重新输入 PIN。<see cref="PocketSettings.Ai"/> 的
/// <c>UnlockMinutes</c> 为 0 时表示本次运行内一直有效。
/// </para>
/// </summary>
public static class AiUnlockSession
{
    private static DateTime _expiresAt = DateTime.MinValue;
    private static bool _unlocked;

    /// <summary>
    /// 当前是否已解锁。读取时会顺带检查是否已经超时。
    /// </summary>
    public static bool IsUnlocked
    {
        get
        {
            if (!_unlocked)
            {
                return false;
            }

            // DateTime.MinValue 表示「本次运行内一直有效」
            if (_expiresAt != DateTime.MinValue && DateTime.Now >= _expiresAt)
            {
                Lock();
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// 距离自动上锁还剩多少秒，永久有效或未解锁时返回 -1。
    /// </summary>
    public static int RemainingSeconds
    {
        get
        {
            if (!_unlocked || _expiresAt == DateTime.MinValue)
            {
                return -1;
            }

            var left = (_expiresAt - DateTime.Now).TotalSeconds;
            return left <= 0 ? 0 : (int)left;
        }
    }

    /// <summary>
    /// 标记为已解锁。
    /// </summary>
    /// <param name="minutes">多少分钟后失效，0 表示本次运行内一直有效。</param>
    public static void Unlock(int minutes)
    {
        _unlocked = true;
        _expiresAt = minutes > 0
            ? DateTime.Now.AddMinutes(minutes)
            : DateTime.MinValue;
    }

    /// <summary>
    /// 立刻上锁。
    /// </summary>
    public static void Lock()
    {
        _unlocked = false;
        _expiresAt = DateTime.MinValue;
    }

    /// <summary>
    /// 配置改变（比如关掉了解锁）时重新对齐状态。
    /// </summary>
    public static void SyncWith(AiConfig config)
    {
        if (!AiGuard.AiNeedsUnlock(config))
        {
            Lock();
        }
    }
}
