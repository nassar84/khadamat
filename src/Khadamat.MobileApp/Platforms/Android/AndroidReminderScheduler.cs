#if ANDROID
using System;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Khadamat.Application.DTOs;
using Khadamat.MobileApp.Services;

namespace Khadamat.MobileApp.Platforms.Android;

public class AndroidReminderScheduler : IPlatformReminderScheduler
{
    public const string ChannelId = "khadamawy_reminders_channel";
    public const string ChannelName = "تذكيرات خدماوى";
    public const string ChannelDescription = "تذكيرات استخدام التطبيق والميزات الجديدة وتجربة النظام";

    public void Initialize()
    {
        CreateNotificationChannel();
        PurgeLegacyTesterAlarms();
    }

    private void PurgeLegacyTesterAlarms()
    {
        try
        {
            // Aggressively purge all legacy tester alarm IDs and custom IDs
            for (int id = 1; id <= 100; id++)
            {
                CancelAlarmOnly(id);
            }
            for (int id = 1000; id <= 1050; id++)
            {
                CancelAlarmOnly(id);
            }
            Console.WriteLine("[AndroidReminderScheduler] Purged all legacy tester alarms successfully.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AndroidReminderScheduler] Error purging legacy tester alarms: {ex.Message}");
        }
    }

    private void CreateNotificationChannel()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            var context = global::Android.App.Application.Context;
            var notificationManager = (NotificationManager?)context.GetSystemService(global::Android.Content.Context.NotificationService);
            if (notificationManager == null) return;

            var existingChannel = notificationManager.GetNotificationChannel(ChannelId);
            if (existingChannel == null)
            {
                var channel = new NotificationChannel(ChannelId, ChannelName, NotificationImportance.High)
                {
                    Description = ChannelDescription
                };
                channel.EnableLights(true);
                channel.LightColor = global::Android.Graphics.Color.ParseColor("#6366f1");
                channel.EnableVibration(true);
                channel.SetShowBadge(true);
                channel.LockscreenVisibility = NotificationVisibility.Public;
                notificationManager.CreateNotificationChannel(channel);
            }
        }
    }

    public void ScheduleNotification(ActiveClientReminderDto reminder)
    {
        var context = global::Android.App.Application.Context;
        var alarmManager = (AlarmManager?)context.GetSystemService(global::Android.Content.Context.AlarmService);
        if (alarmManager == null) return;

        // Permanently reject any tester reminder
        if (reminder.Title?.Contains("مختبر") == true || 
            reminder.Title?.Contains("المختبرين") == true ||
            reminder.Title?.Contains("Google Play") == true ||
            reminder.Message?.Contains("مختبر") == true ||
            reminder.Message?.Contains("المختبرين") == true ||
            reminder.Id == 6 || reminder.Id == 9 || reminder.Id == 12 || reminder.Id == 13 || reminder.Id == 14 || reminder.Id == 15)
        {
            CancelNotification(reminder.Id);
            return;
        }

        // Cancel previous alarm if any exists with this ID to prevent duplicate alarms (do NOT dismiss active drawer notification)
        CancelAlarmOnly(reminder.Id);

        // Calculate trigger time
        var now = DateTime.Now;
        var trigger = new DateTime(now.Year, now.Month, now.Day, reminder.ScheduledTime.Hours, reminder.ScheduledTime.Minutes, 0);
        if (trigger <= now)
        {
            // If already passed today, schedule for tomorrow
            trigger = trigger.AddDays(1);
        }

        // Check if trigger is past EndDate
        if (reminder.EndDate.HasValue && trigger > reminder.EndDate.Value.ToLocalTime())
        {
            Console.WriteLine($"[AndroidReminderScheduler] Reminder {reminder.Id} is past end date. Skipping.");
            return;
        }

        var triggerMillis = new DateTimeOffset(trigger).ToUnixTimeMilliseconds();

        var intent = new Intent(context, Java.Lang.Class.FromType(typeof(ReminderAlarmReceiver)));
        intent.PutExtra("reminder_id", reminder.Id);
        intent.PutExtra("title", reminder.Title);
        intent.PutExtra("message", reminder.Message);
        intent.PutExtra("action_route", reminder.ActionRoute);
        intent.PutExtra("recurrence_type", (int)reminder.RecurrenceType);
        intent.PutExtra("interval_value", reminder.IntervalValue);
        intent.PutExtra("scheduled_time_ticks", reminder.ScheduledTime.Ticks);

        var pendingIntent = PendingIntent.GetBroadcast(
            context,
            reminder.Id,
            intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        if (pendingIntent == null) return;

        // Inexact alarm respecting battery optimization and Google Play policies
        if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
        {
            alarmManager.SetAndAllowWhileIdle(AlarmType.RtcWakeup, triggerMillis, pendingIntent);
        }
        else
        {
            alarmManager.Set(AlarmType.RtcWakeup, triggerMillis, pendingIntent);
        }

        Console.WriteLine($"[AndroidReminderScheduler] Scheduled reminder '{reminder.Title}' (ID: {reminder.Id}) for {trigger:yyyy-MM-dd HH:mm:ss}");
    }

    public void CancelAlarmOnly(int reminderId)
    {
        var context = global::Android.App.Application.Context;
        var alarmManager = (AlarmManager?)context.GetSystemService(global::Android.Content.Context.AlarmService);

        var intent = new Intent(context, Java.Lang.Class.FromType(typeof(ReminderAlarmReceiver)));
        var pendingIntent = PendingIntent.GetBroadcast(
            context,
            reminderId,
            intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        if (pendingIntent != null && alarmManager != null)
        {
            alarmManager.Cancel(pendingIntent);
            pendingIntent.Cancel();
        }
    }

    public void CancelNotification(int reminderId)
    {
        CancelAlarmOnly(reminderId);

        // Explicitly dismiss active notification banner only when full cancellation is requested
        var context = global::Android.App.Application.Context;
        var notificationManager = (NotificationManager?)context.GetSystemService(global::Android.Content.Context.NotificationService);
        notificationManager?.Cancel(reminderId);

        Console.WriteLine($"[AndroidReminderScheduler] Cancelled reminder ID {reminderId}");
    }

    public void CancelAllNotifications()
    {
        // Cancel alarms only; do NOT nuke active notifications that user hasn't seen yet!
        var cached = LocalReminderScheduler.GetCachedReminders();
        foreach (var rem in cached)
        {
            CancelAlarmOnly(rem.Id);
        }

        // Explicitly cancel all known legacy tester IDs as well
        int[] legacyTesterIds = new int[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 1001, 1002 };
        foreach (var id in legacyTesterIds)
        {
            CancelAlarmOnly(id);
        }

        Console.WriteLine("[AndroidReminderScheduler] Cancelled all scheduled alarms (preserved active drawer notifications)");
    }

    public Task<bool> RequestPermissionAsync()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu) // Android 13+ (API 33+)
        {
            var context = global::Android.App.Application.Context;
            var permissionStatus = ContextCompat.CheckSelfPermission(context, "android.permission.POST_NOTIFICATIONS");
            if (permissionStatus == global::Android.Content.PM.Permission.Granted)
            {
                return Task.FromResult(true);
            }

            var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
            if (activity != null)
            {
                ActivityCompat.RequestPermissions(activity, new[] { "android.permission.POST_NOTIFICATIONS" }, 101);
            }
            return Task.FromResult(false);
        }

        return Task.FromResult(true);
    }
}
#endif
