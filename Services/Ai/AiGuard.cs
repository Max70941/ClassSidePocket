using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// AI 用量限额与设置密码的校验工具。
/// </summary>
public static class AiGuard
{
    private const string Salt = "ClassIsland.Sidebar.ai.v1";

    /// <summary>
    /// 把当前日期写进用量记录，跨日 / 跨月时归零。
    /// </summary>
    public static void RefreshPeriod(AiUsage usage)
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (usage.Day != today)
        {
            usage.Day = today;
            usage.DayTokens = 0;
        }

        var month = DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (usage.Month != month)
        {
            usage.Month = month;
            usage.MonthTokens = 0;
        }
    }

    /// <summary>
    /// 判断还能不能再发一次请求。返回 false 时 reason 里是对用户展示的原因。
    /// </summary>
    public static bool CanSend(PocketSettings settings, int estimatedTokens, out string reason)
    {
        reason = "";
        var config = settings.Ai;
        var usage = settings.AiUsage;
        RefreshPeriod(usage);

        if (config.DailyTokenLimit > 0 && usage.DayTokens >= config.DailyTokenLimit)
        {
            reason = $"今日额度已用完（{usage.DayTokens}/{config.DailyTokenLimit} token），明天再试。";
            return false;
        }

        if (config.MonthlyTokenLimit > 0 && usage.MonthTokens >= config.MonthlyTokenLimit)
        {
            reason = $"本月额度已用完（{usage.MonthTokens}/{config.MonthlyTokenLimit} token）。";
            return false;
        }

        if (config.DailyTokenLimit > 0 && usage.DayTokens + estimatedTokens > config.DailyTokenLimit)
        {
            reason = $"这条消息约需 {estimatedTokens} token，会超出今日剩余额度 {config.DailyTokenLimit - usage.DayTokens}。";
            return false;
        }

        if (config.MonthlyTokenLimit > 0 && usage.MonthTokens + estimatedTokens > config.MonthlyTokenLimit)
        {
            reason = $"这条消息约需 {estimatedTokens} token，会超出本月剩余额度 {config.MonthlyTokenLimit - usage.MonthTokens}。";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 记账。
    /// </summary>
    public static void Record(PocketSettings settings, int tokens)
    {
        if (tokens <= 0)
        {
            return;
        }

        var usage = settings.AiUsage;
        RefreshPeriod(usage);
        usage.DayTokens += tokens;
        usage.MonthTokens += tokens;
    }

    /// <summary>
    /// 剩余额度文案，例如 "今日 1,234 / 20,000"。
    /// </summary>
    public static string DescribeUsage(PocketSettings settings)
    {
        var config = settings.Ai;
        var usage = settings.AiUsage;
        RefreshPeriod(usage);

        var day = config.DailyTokenLimit > 0
            ? $"今日 {usage.DayTokens:N0}/{config.DailyTokenLimit:N0}"
            : $"今日 {usage.DayTokens:N0}";

        var month = config.MonthlyTokenLimit > 0
            ? $"本月 {usage.MonthTokens:N0}/{config.MonthlyTokenLimit:N0}"
            : $"本月 {usage.MonthTokens:N0}";

        return $"{day} · {month}";
    }

    #region 密码

    /// <summary>
    /// 是否设了 AI 管理密码。它只保护 AI 问答相关的设置，不影响插件其它功能。
    /// </summary>
    public static bool HasAdminPassword(PocketSettings settings)
        => !string.IsNullOrWhiteSpace(settings.AdminPasswordHash);

    /// <summary>
    /// 六位数字密码，返回是否合法。
    /// </summary>
    public static bool IsValidPasswordFormat(string? password)
    {
        if (password is null || password.Length != 6)
        {
            return false;
        }

        foreach (var c in password)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    public static string HashPassword(string password)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Salt + password));
        return Convert.ToHexString(bytes);
    }

    private static bool Matches(string? hash, string password)
    {
        return !string.IsNullOrWhiteSpace(hash)
               && string.Equals(hash, HashPassword(password), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 校验 AI 管理密码。没设密码时视为通过。
    /// </summary>
    public static bool VerifyAdminPassword(PocketSettings settings, string password)
    {
        if (!HasAdminPassword(settings))
        {
            return true;
        }

        return Matches(settings.AdminPasswordHash, password);
    }

    /// <summary>
    /// AI 问答是否启用了解锁（需要 PIN）。
    /// </summary>
    public static bool AiNeedsUnlock(AiConfig config) => config.UnlockMode != AiUnlockMode.None;

    /// <summary>
    /// 是否单独设置了 AI 问答 PIN。
    /// </summary>
    public static bool HasCustomPin(AiConfig config)
        => !string.IsNullOrWhiteSpace(config.QuestionPinHash);

    /// <summary>
    /// 校验 AI 问答的解锁 PIN。
    /// </summary>
    public static bool VerifyUnlockPin(PocketSettings settings, string pin)
    {
        var config = settings.Ai;
        return config.UnlockMode switch
        {
            AiUnlockMode.None => true,
            AiUnlockMode.SameAsAdmin => VerifyAdminPassword(settings, pin),
            // 选了「单独 PIN」但还没设，先放行，避免把功能锁死
            AiUnlockMode.CustomPin => !HasCustomPin(config) || Matches(config.QuestionPinHash, pin),
            _ => true
        };
    }

    #endregion
}
