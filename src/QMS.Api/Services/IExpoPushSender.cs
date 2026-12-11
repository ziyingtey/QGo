namespace QMS.Api.Services;

/// <summary>Sends a remote push to an Expo push token. Failures must not break notification persistence.</summary>
public interface IExpoPushSender
{
    Task SendAsync(
        string expoPushToken,
        string title,
        string body,
        IReadOnlyDictionary<string, string>? data,
        CancellationToken cancellationToken = default);
}
