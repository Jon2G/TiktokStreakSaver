using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using TiktokStreakSaver;
using TiktokStreakSaver.Platforms.Android.Receivers;
using TiktokStreakSaver.Platforms.Android.Services;
using TiktokStreakSaver.Services;

namespace TiktokStreakSaver.Platforms.Android;

/// <summary>
/// Manages alarm scheduling for the streak service
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public static class StreakScheduler
{
    public const string ExtraTargetFriendIds = "target_friend_ids";
    public const string ExtraDirectUsername = "direct_username";
    private const int AlarmRequestCode = 1001;

    /// <summary>
    /// Schedule the next streak run based on settings
    /// </summary>
    public static void ScheduleNextRun(Context context)
    {
        var settingsService = new SettingsService();
        var useFixedTime = settingsService.GetUseFixedTime();
        var nextRunTime = ScheduleTimeCalculator.ComputeNextRun(
            DateTime.Now,
            useFixedTime,
            settingsService.GetFixedTimeHour(),
            settingsService.GetFixedTimeMinute(),
            settingsService.GetIntervalHours(),
            settingsService.GetLastRunTime());

        ScheduleAt(context, nextRunTime, useFixedTime ? "fixed" : "interval");
        settingsService.SetScheduled(true);
    }

    /// <summary>
    /// When the device is offline, retry the streak check in one hour without changing last-run time.
    /// </summary>
    public static void ScheduleRetryInOneHour(Context context)
    {
        ScheduleAt(context, DateTime.Now.AddHours(1), "retry");
        new SettingsService().SetScheduled(true);
    }

    /// <summary>
    /// Either schedule a 1-hour retry (if we haven't exhausted the daily retry budget yet)
    /// or fall back to the normal next-run slot. Tags <see cref="SettingsService.SetLastRunFailed"/>
    /// so listeners (network change, battery low) know whether a recovery attempt is wanted.
    /// </summary>
    /// <param name="context">Android context used to schedule the alarm.</param>
    /// <param name="reason">Why the run failed (e.g. <see cref="SettingsService.FailureReasonNoNetwork"/>).</param>
    /// <returns>
    /// The 1-based retry attempt number when a retry was scheduled, or 0 when the daily
    /// budget is exhausted and the next normal-slot run was scheduled instead.
    /// </returns>
    public static int TryScheduleRetryOrGiveUp(Context context, string reason)
    {
        var settings = new SettingsService();
        var attempt = settings.IncrementTodayRetryCount();

        if (attempt <= SettingsService.MaxRetriesPerDay)
        {
            ScheduleRetryInOneHour(context);
            settings.SetLastRunFailed(true, reason);
            System.Diagnostics.Debug.WriteLine(
                $"StreakScheduler: hourly retry {attempt}/{SettingsService.MaxRetriesPerDay} scheduled (reason: {reason})");
            return attempt;
        }

        // Daily retry budget exhausted — clear the recovery flag so listeners
        // don't keep restarting the service, and re-arm the normal cadence.
        settings.SetLastRunFailed(false, null);
        ScheduleNextRun(context);
        System.Diagnostics.Debug.WriteLine(
            $"StreakScheduler: retry budget exhausted ({SettingsService.MaxRetriesPerDay}), falling back to normal next-run slot");
        return 0;
    }

    /// <summary>
    /// Schedule a run at a specific time
    /// </summary>
    public static void ScheduleAt(Context context, DateTime triggerTime, string mode = "manual")
    {
        var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarmManager == null) return;

        var intent = new Intent(context, typeof(AlarmReceiver));
        intent.SetAction(AlarmReceiver.ActionStreakAlarm);

        var pendingIntent = PendingIntent.GetBroadcast(
            context,
            AlarmRequestCode,
            intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable
        );

        if (pendingIntent == null) return;

        // Convert to milliseconds since epoch
        var triggerAtMillis = new DateTimeOffset(triggerTime).ToUnixTimeMilliseconds();
        var pathUsed = "inexact";

        // Prefer SetAlarmClock (stronger on OEM skins), then exact, then inexact.
        // Some Android 12+ / HyperOS builds throw SecurityException from SetExact*
        // even after CanScheduleExactAlarms() is true.
        try
        {
            if (TrySetAlarmClock(context, alarmManager, triggerAtMillis, pendingIntent))
            {
                pathUsed = "alarm_clock";
            }
            else if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
            {
                if (alarmManager.CanScheduleExactAlarms())
                {
                    alarmManager.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                    pathUsed = "exact";
                }
                else
                {
                    alarmManager.SetAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                    pathUsed = "inexact";
                }
            }
            else if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
            {
                alarmManager.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                pathUsed = "exact";
            }
            else if (Build.VERSION.SdkInt >= BuildVersionCodes.Kitkat)
            {
                alarmManager.SetExact(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                pathUsed = "exact";
            }
            else
            {
                alarmManager.Set(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                pathUsed = "inexact";
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"StreakScheduler alarm fallback: {ex.Message}");
            try
            {
                alarmManager.SetAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                pathUsed = "inexact";
            }
            catch
            {
                alarmManager.Set(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                pathUsed = "inexact";
            }
        }

        new SettingsService().SetStoredNextScheduledRun(triggerTime);
        System.Diagnostics.Debug.WriteLine(
            $"StreakScheduler: Scheduled next run at {triggerTime:yyyy-MM-dd HH:mm:ss} mode={mode} path={pathUsed}");
    }

    private static bool TrySetAlarmClock(
        Context context,
        AlarmManager alarmManager,
        long triggerAtMillis,
        PendingIntent operation)
    {
        try
        {
            if (Build.VERSION.SdkInt < BuildVersionCodes.Lollipop)
                return false;

            if (Build.VERSION.SdkInt >= BuildVersionCodes.S && !alarmManager.CanScheduleExactAlarms())
                return false;

            var showIntent = new Intent(context, typeof(MainActivity));
            showIntent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
            var showPendingIntent = PendingIntent.GetActivity(
                context,
                AlarmRequestCode + 1,
                showIntent,
                PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

            if (showPendingIntent == null)
                return false;

            var info = new AlarmManager.AlarmClockInfo(triggerAtMillis, showPendingIntent);
            alarmManager.SetAlarmClock(info, operation);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"StreakScheduler SetAlarmClock failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Cancel any scheduled alarm
    /// </summary>
    public static void CancelSchedule(Context context)
    {
        var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarmManager == null) return;

        var intent = new Intent(context, typeof(AlarmReceiver));
        intent.SetAction(AlarmReceiver.ActionStreakAlarm);

        var pendingIntent = PendingIntent.GetBroadcast(
            context,
            AlarmRequestCode,
            intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable
        );

        if (pendingIntent != null)
        {
            alarmManager.Cancel(pendingIntent);
        }

        var settingsService = new SettingsService();
        settingsService.SetScheduled(false);
        settingsService.ClearStoredNextScheduledRun();

        System.Diagnostics.Debug.WriteLine("StreakScheduler: Schedule cancelled");
    }

    /// <summary>
    /// Run the service immediately. Returns false if automation is already running.
    /// </summary>
    public static bool RunNow(Context context)
    {
        if (StreakService.IsRunning)
            return false;

        var settingsService = new SettingsService();
        if (settingsService.IsScheduled())
        {
            CancelSchedule(context);
            settingsService.SetScheduled(true);
        }

        var serviceIntent = new Intent(context, typeof(StreakService));

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            context.StartForegroundService(serviceIntent);
        else
            context.StartService(serviceIntent);

        return true;
    }

    /// <summary>
    /// Runs automation only for the enabled targets identified by stable friend IDs.
    /// The existing daily schedule is left intact.
    /// </summary>
    public static bool RunFailedTargets(Context context, IEnumerable<string> friendIds)
    {
        if (StreakService.IsRunning)
            return false;

        var ids = friendIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (ids.Length == 0)
            return false;

        var serviceIntent = new Intent(context, typeof(StreakService));
        serviceIntent.PutExtra(ExtraTargetFriendIds, string.Join(",", ids));

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            context.StartForegroundService(serviceIntent);
        else
            context.StartService(serviceIntent);

        return true;
    }

    /// <summary>
    /// Runs automation directly for a single username via its profile page.
    /// The existing daily schedule is left intact.
    /// </summary>
    public static bool RunDirectUsername(Context context, string username)
    {
        if (StreakService.IsRunning)
            return false;

        if (!DirectMessagePolicy.TryNormalizeUsername(username, out var normalized, out _))
            return false;

        var serviceIntent = new Intent(context, typeof(StreakService));
        serviceIntent.PutExtra(ExtraDirectUsername, normalized);

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            context.StartForegroundService(serviceIntent);
        else
            context.StartService(serviceIntent);

        return true;
    }

    /// <summary>
    /// Request the running StreakService to stop gracefully.
    /// </summary>
    public static void StopService(Context context)
    {
        var serviceIntent = new Intent(context, typeof(StreakService));
        serviceIntent.SetAction("STOP_SERVICE");

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            context.StartForegroundService(serviceIntent);
        else
            context.StartService(serviceIntent);
    }

    /// <summary>
    /// Check if exact alarms can be scheduled (Android 12+)
    /// </summary>
    public static bool CanScheduleExactAlarms(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.S)
        {
            return true;
        }

        var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        return alarmManager?.CanScheduleExactAlarms() ?? false;
    }

    /// <summary>
    /// Open settings to allow exact alarms (Android 12+)
    /// </summary>
    public static void RequestExactAlarmPermission(Context context)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
        {
            var intent = new Intent(Settings.ActionRequestScheduleExactAlarm);
            var packageName = context.PackageName;
            if (!string.IsNullOrEmpty(packageName))
                intent.SetData(global::Android.Net.Uri.Parse($"package:{packageName}"));
            intent.SetFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
    }

    /// <summary>
    /// Request to ignore battery optimizations
    /// </summary>
    public static void RequestBatteryOptimizationExemption(Context context)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
        {
            var powerManager = (PowerManager?)context.GetSystemService(Context.PowerService);
            var packageName = context.PackageName;

            if (powerManager != null && packageName != null && !powerManager.IsIgnoringBatteryOptimizations(packageName))
            {
                var intent = new Intent(Settings.ActionRequestIgnoreBatteryOptimizations);
                intent.SetData(global::Android.Net.Uri.Parse($"package:{packageName}"));
                intent.SetFlags(ActivityFlags.NewTask);
                context.StartActivity(intent);
            }
        }
    }

    /// <summary>
    /// Check if app is exempted from battery optimization
    /// </summary>
    public static bool IsIgnoringBatteryOptimizations(Context context)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
        {
            var powerManager = (PowerManager?)context.GetSystemService(Context.PowerService);
            var packageName = context.PackageName;

            return powerManager?.IsIgnoringBatteryOptimizations(packageName) ?? false;
        }
        return true;
    }
}









