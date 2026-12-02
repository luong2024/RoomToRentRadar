using System.Diagnostics;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Push;

/// <summary>
/// Firebase Cloud Messaging adapter backed by <c>FirebaseAdmin</c> (ADR-010, BR-ALR-06, UC-09).
/// </summary>
public sealed class FcmPushNotificationAdapter : IPushNotificationPort
{
    private const int FcmMulticastBatchLimit = 500;

    private readonly PushSettings _settings;
    private readonly object _appGate = new();
    private FirebaseApp? _firebaseApp;

    public FcmPushNotificationAdapter(PushSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
    }

    public async Task<PushSendResult> SendAsync(
        IReadOnlyList<string> pushTokens,
        PushMessage message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pushTokens);
        ArgumentNullException.ThrowIfNull(message);

        var distinctTokens = pushTokens
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (distinctTokens.Length == 0)
        {
            return new PushSendResult(0, Array.Empty<string>(), HasTransientFailure: false);
        }

        FirebaseMessaging? messaging;
        try
        {
            messaging = GetMessagingClient();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("FCM initialization failed: {0}", ex.GetType().Name);
            return new PushSendResult(0, Array.Empty<string>(), HasTransientFailure: true);
        }

        if (messaging is null)
        {
            return new PushSendResult(0, Array.Empty<string>(), HasTransientFailure: true);
        }

        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["type"] = message.Type.ToString()
        };
        if (message.TargetType.HasValue)
        {
            data["targetType"] = message.TargetType.Value.ToString();
        }

        if (!string.IsNullOrWhiteSpace(message.TargetId))
        {
            data["targetId"] = message.TargetId;
        }

        var successCount = 0;
        var invalidTokens = new List<string>();
        var hasTransientFailure = false;

        foreach (var batch in distinctTokens.Chunk(FcmMulticastBatchLimit))
        {
            var multicast = new MulticastMessage
            {
                Fids = batch,
                Notification = new Notification
                {
                    Title = message.Title,
                    Body = message.Body
                },
                Data = data
            };

            try
            {
                var response = await messaging.SendEachForMulticastAsync(multicast, ct).ConfigureAwait(false);
                successCount += response.SuccessCount;

                for (var i = 0; i < response.Responses.Count; i++)
                {
                    var sendResponse = response.Responses[i];
                    if (sendResponse.IsSuccess)
                    {
                        continue;
                    }

                    var errorCode = sendResponse.Exception?.MessagingErrorCode;
                    if (errorCode is MessagingErrorCode.Unregistered
                        or MessagingErrorCode.InvalidArgument
                        or MessagingErrorCode.SenderIdMismatch)
                    {
                        invalidTokens.Add(batch[i]);
                    }
                    else
                    {
                        hasTransientFailure = true;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("FCM batch send failed: {0}", ex.GetType().Name);
                hasTransientFailure = true;
            }
        }

        return new PushSendResult(successCount, invalidTokens, hasTransientFailure);
    }

    private FirebaseMessaging? GetMessagingClient()
    {
        if (string.IsNullOrWhiteSpace(_settings.FirebaseCredentialsPath) ||
            !File.Exists(_settings.FirebaseCredentialsPath))
        {
            return null;
        }

        lock (_appGate)
        {
            if (_firebaseApp is null)
            {
                var appName = $"RoomToRentRadar-{Guid.NewGuid():N}";
                _firebaseApp = FirebaseApp.Create(new AppOptions
                {
                    Credential = CredentialFactory.FromFile<ServiceAccountCredential>(_settings.FirebaseCredentialsPath).ToGoogleCredential()
                }, appName);
            }

            return FirebaseMessaging.GetMessaging(_firebaseApp);
        }
    }
}
