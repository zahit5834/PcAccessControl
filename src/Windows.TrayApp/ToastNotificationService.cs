using Microsoft.Toolkit.Uwp.Notifications;
using PcAccessControl.Shared;

namespace PcAccessControl.TrayApp;

public static class ToastNotificationService
{
    public static void ShowToast(ToastPayload payload)
    {
        try
        {
            var builder = new ToastContentBuilder()
                .AddText(payload.Title)
                .AddText(payload.Message);

            if (payload.IsUrgent)
            {
                builder.SetToastScenario(ToastScenario.Alarm);
            }
            else
            {
                builder.SetToastScenario(ToastScenario.Reminder);
            }

            builder.Show(toast =>
            {
                if (!string.IsNullOrWhiteSpace(payload.Tag))
                {
                    toast.Tag = payload.Tag;
                }
            });
        }
        catch
        {
            // Ignore toast host unavailability during session transitions
        }
    }
}
