using Microsoft.Extensions.Options;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Options;

namespace PcAccessControl.Backend.Services;

public sealed record ScheduleEvaluationResult(
    bool IsAllowed,
    int RemainingDailyMinutes,
    int SuggestedGrantMinutes,
    bool RequireApprovalOnLogin,
    string Reason,
    string LocalDateKey
);

public sealed class ScheduleEvaluator
{
    private readonly TimeZoneInfo _timeZone;

    public ScheduleEvaluator(IOptions<AgentBootstrapOptions> options)
    {
        _timeZone = ResolveTimeZone(options.Value.TimeZoneId);
    }

    public DateTimeOffset NowLocal => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _timeZone);

    public string CurrentLocalDateKey => NowLocal.ToString("yyyy-MM-dd");

    public ScheduleEvaluationResult Evaluate(
        IEnumerable<ScheduleRule> rules,
        int todayUsedMinutes,
        DateTimeOffset? overrideUtcNow = null)
    {
        var localNow = TimeZoneInfo.ConvertTime(overrideUtcNow ?? DateTimeOffset.UtcNow, _timeZone);
        var dateKey = localNow.ToString("yyyy-MM-dd");
        var rule = rules.FirstOrDefault(r => r.DayOfWeek == localNow.DayOfWeek);

        if (rule is null)
        {
            return new ScheduleEvaluationResult(false, 0, 0, true, "Bugün için kural tanımlı değil.", dateKey);
        }

        if (!rule.IsAllowed || rule.DailyLimitMinutes <= 0)
        {
            return new ScheduleEvaluationResult(
                false,
                0,
                0,
                rule.RequireApprovalOnLogin,
                $"{GetTurkishDayName(localNow.DayOfWeek)} günü oyun kullanıcısı girişine kapalı.",
                dateKey);
        }

        var nowTime = TimeOnly.FromDateTime(localNow.DateTime);
        if (!TimeOnly.TryParse(rule.AllowedStartTime, out var start))
        {
            start = new TimeOnly(9, 0);
        }

        if (!TimeOnly.TryParse(rule.AllowedEndTime, out var end))
        {
            end = new TimeOnly(22, 0);
        }

        if (nowTime < start || nowTime > end)
        {
            return new ScheduleEvaluationResult(
                false,
                0,
                0,
                rule.RequireApprovalOnLogin,
                $"İzin verilen saat aralığı ({rule.AllowedStartTime} - {rule.AllowedEndTime}) dışında.",
                dateKey);
        }

        var remainingQuota = Math.Max(0, rule.DailyLimitMinutes - todayUsedMinutes);
        if (remainingQuota <= 0)
        {
            return new ScheduleEvaluationResult(
                false,
                0,
                0,
                rule.RequireApprovalOnLogin,
                "Bugünkü günlük kullanım kotası doldu.",
                dateKey);
        }

        var minutesUntilEnd = (int)Math.Floor((end.ToTimeSpan() - nowTime.ToTimeSpan()).TotalMinutes);
        var effectiveMinutes = Math.Max(1, Math.Min(remainingQuota, minutesUntilEnd));

        return new ScheduleEvaluationResult(
            true,
            remainingQuota,
            effectiveMinutes,
            rule.RequireApprovalOnLogin,
            "Kurallara uygun.",
            dateKey);
    }

    private static TimeZoneInfo ResolveTimeZone(string configuredId)
    {
        foreach (var candidate in new[] { configuredId, "Europe/Istanbul", "Turkey Standard Time" })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(candidate);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }

    public static string GetTurkishDayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Pazartesi",
        DayOfWeek.Tuesday => "Salı",
        DayOfWeek.Wednesday => "Çarşamba",
        DayOfWeek.Thursday => "Perşembe",
        DayOfWeek.Friday => "Cuma",
        DayOfWeek.Saturday => "Cumartesi",
        DayOfWeek.Sunday => "Pazar",
        _ => day.ToString()
    };
}
