using Android.Gms.Tasks;
using Firebase.Messaging;
using RoomToRentRadar.Models.Notifications;
using RoomToRentRadar.Services.Notifications;
using GmsTask = Android.Gms.Tasks.Task;
using CancellationToken = System.Threading.CancellationToken;
using Task = System.Threading.Tasks.Task;
using TaskCompletionSource = System.Threading.Tasks.TaskCompletionSource;

namespace RoomToRentRadar.Platforms.Android;

/// <summary>
/// Android implementation of <see cref="INativePushTokenProvider"/> backed by Firebase Cloud Messaging (FCM).
/// Returns <see cref="PushTokenResult.Real"/> with the genuine FCM registration token when google-services.json
/// and Google Play Services are available, or <see cref="PushTokenResult.Unavailable"/> otherwise.
/// </summary>
public sealed class FirebasePushTokenProvider : INativePushTokenProvider
{
    public async Task<PushTokenResult> GetRegistrationTokenAsync(CancellationToken cancellationToken = default)
    {
        if (!FirebaseBootstrapper.EnsureInitialized())
        {
            return PushTokenResult.Unavailable();
        }

        var tcs = new TaskCompletionSource<PushTokenResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));

        try
        {
            FirebaseMessaging.Instance
                .GetToken()
                .AddOnCompleteListener(new TokenCompleteListener(tcs));

            return await tcs.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return PushTokenResult.Unavailable();
        }
    }

    public async Task DeleteRegistrationTokenAsync(CancellationToken cancellationToken = default)
    {
        if (!FirebaseBootstrapper.EnsureInitialized())
        {
            throw new InvalidOperationException("FirebaseApp is not initialized; native FCM registration token could not be deleted.");
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));

        FirebaseMessaging.Instance
            .DeleteToken()
            .AddOnCompleteListener(new VoidCompleteListener(tcs));

        await tcs.Task.ConfigureAwait(false);
    }

    private sealed class VoidCompleteListener(TaskCompletionSource tcs)
        : Java.Lang.Object, IOnCompleteListener
    {
        public void OnComplete(GmsTask task)
        {
            NativeTokenDeleteTaskCompletion.Complete(
                tcs,
                isSuccessful: task.IsSuccessful,
                isCanceled: task.IsCanceled,
                error: task.Exception,
                errorMessage: task.Exception?.Message);
        }
    }

    private sealed class TokenCompleteListener(TaskCompletionSource<PushTokenResult> tcs)
        : Java.Lang.Object, IOnCompleteListener
    {
        public void OnComplete(GmsTask task)
        {
            if (task.IsSuccessful && task.Result is Java.Lang.Object resultObj)
            {
                var token = resultObj.ToString();
                if (!string.IsNullOrWhiteSpace(token))
                {
                    tcs.TrySetResult(PushTokenResult.Real(token.Trim()));
                    return;
                }
            }

            tcs.TrySetResult(PushTokenResult.Unavailable());
        }
    }
}
