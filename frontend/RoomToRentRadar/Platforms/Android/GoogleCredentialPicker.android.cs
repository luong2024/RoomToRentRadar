using Android.OS;
using AndroidX.Credentials;
using Xamarin.GoogleAndroid.Libraries.Identity.GoogleId;
using Microsoft.Maui.ApplicationModel;

namespace RoomToRentRadar.Features.Auth;

internal static class GoogleCredentialPicker
{
    internal static async Task<string?> PickAsync(string clientId, string nonce)
    {
        var activity = Platform.CurrentActivity;
        if (activity is null)
            return null;

        var executor = AndroidX.Core.Content.ContextCompat.GetMainExecutor(activity);
        if (executor is null)
            return null;

        var option = new GetSignInWithGoogleOption.Builder(clientId).SetNonce(nonce).Build();
        var request = new GetCredentialRequest.Builder().AddCredentialOption(option).Build();
        using var callback = new CredentialCallback();
        using var cancellation = new CancellationSignal();
        CredentialManager.Create(activity).GetCredentialAsync(
            activity, request, cancellation, executor, callback);
        try
        {
            var result = await callback.Completion.Task.WaitAsync(TimeSpan.FromMinutes(4));
            return result.Credential is CustomCredential credential
                ? GoogleIdTokenCredential.CreateFrom(credential.Data).IdToken
                : null;
        }
        catch (System.OperationCanceledException)
        {
            return null;
        }
        finally
        {
            cancellation.Cancel();
        }
    }

    private sealed class CredentialCallback : Java.Lang.Object, ICredentialManagerCallback
    {
        internal TaskCompletionSource<GetCredentialResponse> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void OnResult(Java.Lang.Object? result)
        {
            if (result is GetCredentialResponse response)
                Completion.TrySetResult(response);
            else
                Completion.TrySetException(new InvalidOperationException("Unexpected Google credential response."));
        }

        public void OnError(Java.Lang.Object error)
        {
            if (error.Class?.Name == "androidx.credentials.exceptions.GetCredentialCancellationException")
                Completion.TrySetCanceled();
            else
                Completion.TrySetException(new InvalidOperationException("Google Credential Manager did not return a credential."));
        }
    }
}
