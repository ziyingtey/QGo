using QMS.Domain.Enums;

namespace QMS.Api.Services;

internal static class NotificationTitles
{
    public static string For(NotificationKind type) => type switch
    {
        NotificationKind.NextTurn => "It's your turn",
        NotificationKind.AlmostReady => "You're almost next",
        NotificationKind.Missed => "Ticket missed",
        NotificationKind.BookingCancelled => "Booking cancelled",
        NotificationKind.Overcrowding => "High crowd",
        NotificationKind.Delay => "Queue delay",
        _ => "Booking update"
    };
}
