using Android.App;
using Android.Content;
using Android.Graphics.Drawables;

namespace VieNLink.Mobile;

/// <summary>
/// Действия уведомлений без устаревшей перегрузки <c>AddAction(int, …)</c>:
/// современный <see cref="Notification.Action.Builder"/> с необязательным значком.
/// </summary>
internal static class NotificationActions
{
    public static void Add(
        Notification.Builder builder,
        Context context,
        int iconRes,
        string title,
        PendingIntent intent)
    {
        var icon = iconRes == 0 ? null : Icon.CreateWithResource(context, iconRes);
        var action = new Notification.Action.Builder(icon, title, intent).Build();
        if (action is not null)
        {
            builder.AddAction(action);
        }
    }
}
