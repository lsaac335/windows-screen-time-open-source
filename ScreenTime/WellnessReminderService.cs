using System;
using System.Collections.Generic;

namespace ScreenTime;

/// <summary>
/// Gentle, local-only wellness reminder engine for continuous active focus breaks
/// and optional per-app daily soft time limits. Never blocks or terminates applications.
/// </summary>
public sealed class WellnessReminderService
{
    public sealed record ReminderNotification(string Kind, string Title, string Message, string? AppId = null);

    private const double BreakResetInactiveSeconds = 120;
    private const double BreakCooldownSeconds = 15 * 60;

    private double _continuousActiveSeconds;
    private double _inactiveSeconds;
    private double _cooldownRemainingSeconds;
    private DateTime _notifiedDate = DateTime.MinValue;
    private readonly HashSet<string> _notifiedApps = new(StringComparer.OrdinalIgnoreCase);

    public double ContinuousActiveSeconds => _continuousActiveSeconds;

    public IEnumerable<ReminderNotification> Evaluate(
        double deltaSeconds,
        bool isActivelyUsingApp,
        DateTime today,
        bool breakReminderEnabled,
        int breakReminderMinutes,
        IReadOnlyDictionary<string, int> appDailyLimits,
        DaySummary? todaySummary,
        bool english)
    {
        var notifications = new List<ReminderNotification>();
        if (deltaSeconds <= 0 || !double.IsFinite(deltaSeconds)) return notifications;

        if (_notifiedDate != today.Date)
        {
            _notifiedDate = today.Date;
            _notifiedApps.Clear();
        }

        if (_cooldownRemainingSeconds > 0)
            _cooldownRemainingSeconds = Math.Max(0, _cooldownRemainingSeconds - deltaSeconds);

        if (isActivelyUsingApp)
        {
            _inactiveSeconds = 0;
            _continuousActiveSeconds += deltaSeconds;
            if (breakReminderEnabled && breakReminderMinutes > 0 &&
                _continuousActiveSeconds >= breakReminderMinutes * 60d &&
                _cooldownRemainingSeconds <= 0)
            {
                int mins = (int)Math.Round(_continuousActiveSeconds / 60d);
                string title = english ? "ScreenTime · Break Reminder" : "屏幕时间 · 护眼休息提醒";
                string msg = english
                    ? $"You have been continuously active for {mins} minutes. Consider resting your eyes and stretching."
                    : $"你已连续活跃 {mins} 分钟，建议起身活动一下、远眺放松双眼。";
                notifications.Add(new ReminderNotification("break", title, msg));
                _cooldownRemainingSeconds = BreakCooldownSeconds;
            }
        }
        else
        {
            _inactiveSeconds += deltaSeconds;
            if (_inactiveSeconds >= BreakResetInactiveSeconds)
            {
                _continuousActiveSeconds = 0;
                _cooldownRemainingSeconds = 0;
            }
        }

        if (todaySummary != null && appDailyLimits.Count > 0)
        {
            foreach (var app in todaySummary.Apps)
            {
                if (string.IsNullOrWhiteSpace(app.AppId)) continue;
                if (!appDailyLimits.TryGetValue(app.AppId, out int limitMinutes) || limitMinutes <= 0) continue;
                if (app.Seconds >= limitMinutes * 60d && _notifiedApps.Add(app.AppId))
                {
                    string name = string.IsNullOrWhiteSpace(app.Name) ? app.AppId : app.Name;
                    string title = english ? "ScreenTime · Daily Limit Reached" : "屏幕时间 · 应用每日提醒";
                    string msg = english
                        ? $"{name} has reached your daily soft reminder ({limitMinutes} min)."
                        : $"「{name}」今日活跃时长已达到你设定的 {limitMinutes} 分钟提醒阈值。";
                    notifications.Add(new ReminderNotification("app_limit", title, msg, app.AppId));
                }
            }
        }

        return notifications;
    }

    public void ResetBreakCounter()
    {
        _continuousActiveSeconds = 0;
        _inactiveSeconds = 0;
        _cooldownRemainingSeconds = 0;
    }
}
