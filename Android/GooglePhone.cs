using Android.App;
using Android.Gms.Auth.Api.Identity;
using Android.Gms.Common;
using Android.Gms.Common.Apis;
using Android.Gms.Extensions;

namespace DailyFinds;

/// <summary>Google's own sign-in on this phone. Google knows the app by its name and signature, so no key is in here.</summary>
internal sealed class GooglePhone(Context context) : IGooglePhone
{
    private const string Folder = "https://www.googleapis.com/auth/drive.appdata";
    private const int Asked = 71;
    // Without an end, everything else that syncs would wait for Google too.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(45);
    private static Activity? screen;
    private static TaskCompletionSource<Intent?>? answer;

    public bool Available => GoogleApiAvailability.Instance.IsGooglePlayServicesAvailable(context) == ConnectionResult.Success;

    /// <summary>Google's box opens over this screen.</summary>
    internal static void Over(Activity over) => screen = over;

    /// <summary>The screen is going, and with it whoever waited.</summary>
    internal static void Gone(Activity over)
    {
        if (screen != over) return;
        screen = null;
        answer?.TrySetResult(null);
    }

    /// <summary>Google's box closed.</summary>
    /// <returns>False when the user allowed it, but Android had closed what was waiting for that.</returns>
    internal static bool Returned(int request, Result result, Intent? data) =>
        // What went wrong is in there too, so it is not only taken when all went well.
        request != Asked || answer?.TrySetResult(data) == true || result != Result.Ok;

    public async Task<GooglePass?> Access(bool ask, CancellationToken c)
    {
        try
        {
            var client = Identity.GetAuthorizationClient(context);
            var wanted = AuthorizationRequest.InvokeBuilder().SetRequestedScopes([new Scope(Folder)]);
            // Someone with more than one account chooses here, and Google remembers it for the times without a box.
            if (ask) wanted.SetPrompt(AuthorizationRequest.Prompt.SelectAccount);
            var given = await client.Authorize(wanted.Build()).AsAsync<AuthorizationResult>().WaitAsync(Longest, c);
            if (given.HasResolution)
            {
                if (!ask || screen is not { } over) return null;
                c.ThrowIfCancellationRequested();
                var mine = answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
                over.StartIntentSenderForResult(given.PendingIntent!.IntentSender, Asked, null, 0, 0, 0);
                if (await mine.Task.WaitAsync(c) is not { } data) return null;
                given = client.GetAuthorizationResultFromIntent(data);
            }
            return given.AccessToken is { } access ? new(access, [.. given.GrantedScopes]) : null;
        }
        catch (ApiException error) when (error.StatusCode == CommonStatusCodes.Canceled) { return null; }
        catch (ApiException error) { throw new GooglePhoneException(error.StatusCode is CommonStatusCodes.NetworkError or CommonStatusCodes.Timeout, "Google says " + error.StatusCode, error); }
        catch (TimeoutException error) { throw new GooglePhoneException(true, "Google did not answer", error); }
        catch (Java.Lang.Throwable error) { throw new GooglePhoneException(false, error.Message ?? "?", error); }
    }

    public async Task Refused(string access)
    {
        // When this fails, the same one comes back and is refused once more.
        try { await Identity.GetAuthorizationClient(context).ClearToken(ClearTokenRequest.InvokeBuilder().SetToken(access).Build()).AsAsync().WaitAsync(Longest); }
        catch (Exception error) when (error is Java.Lang.Throwable or TimeoutException) { }
    }
}
