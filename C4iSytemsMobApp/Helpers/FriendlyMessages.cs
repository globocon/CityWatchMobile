using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace C4iSytemsMobApp.Helpers;

public enum MessageKind
{
    Error,
    Warning,
    Info
}

/// <summary>A short title and a plain-language message to show the user in <see cref="Views.MessagePopup"/>.</summary>
public sealed record FriendlyMessage(string Title, string Message, MessageKind Kind = MessageKind.Error);

/// <summary>
/// Turns failed sign-in responses and exceptions into messages a guard can read and act on,
/// instead of raw server text, JSON or exception details. The raw detail is written to the debug log.
/// </summary>
public static class FriendlyMessages
{
    public static readonly FriendlyMessage NoConnection = new(
        "No connection",
        "We couldn't reach the C4i server. Check that you have mobile data or Wi-Fi turned on, then try again.");

    public static readonly FriendlyMessage ServerProblem = new(
        "Something went wrong",
        "The server couldn't complete your request. Please try again in a few minutes. If it keeps happening, contact your supervisor.");

    // ---------- Username / password sign-in (LoginPage) ----------

    public static async Task<FriendlyMessage> ForUserLoginAsync(HttpResponseMessage response)
    {
        var (status, serverText) = await ReadAsync(response);

        if (Has(serverText, "not active"))
            return new("Account inactive",
                "This account has been deactivated. Please contact your administrator to reactivate it.");

        if (Has(serverText, "incorrect") || status == HttpStatusCode.Unauthorized)
            return new("Sign-in failed",
                "The username or password you entered is incorrect. Please check them and try again.");

        if (Has(serverText, "required") || status == HttpStatusCode.BadRequest)
            return new("Details missing",
                "Please enter both your username and password.", MessageKind.Warning);

        return Fallback(status, serverText);
    }

    // ---------- Licence number check (GuardLoginPage "Login") ----------

    public static async Task<FriendlyMessage> ForLicenceCheckAsync(HttpResponseMessage response)
    {
        var (status, serverText) = await ReadAsync(response);

        if (Has(serverText, "disabled"))
            return new("Licence disabled",
                "This security licence has been disabled. Please contact your administrator to have it activated.");

        if (Has(serverText, "access denied") || status == HttpStatusCode.Unauthorized || status == HttpStatusCode.Forbidden)
            return new("Access denied",
                "This licence doesn't have access to the C4i System. Please contact your administrator.");

        if (Has(serverText, "not found") || status == HttpStatusCode.NotFound)
            return new("Licence not found",
                "We couldn't find a guard with this licence number. Check the number and try again. If you're new, tap Register.");

        if (Has(serverText, "required") || status == HttpStatusCode.BadRequest)
            return LicenceRequired;

        return Fallback(status, serverText);
    }

    public static readonly FriendlyMessage LicenceRequired = new(
        "Licence number required",
        "Please enter your security licence number to continue.",
        MessageKind.Warning);

    public static readonly FriendlyMessage LicenceNotRecognised = new(
        "Licence not found",
        "We couldn't find a guard with this licence number. Check the number and try again. If you're new, tap Register.");

    // ---------- Logbook sign-in (GuardLoginPage "Access C4i System") ----------

    public static async Task<FriendlyMessage> ForGuardSignInAsync(HttpResponseMessage response)
    {
        var (status, serverText) = await ReadAsync(response);

        if (Has(serverText, "invalid guard id") || Has(serverText, "client site id"))
            return new("Check your details",
                "Your licence or the selected client site couldn't be confirmed. Go back, check your details and try again.",
                MessageKind.Warning);

        if (status == HttpStatusCode.BadRequest)
            return new("Couldn't sign you in",
                "We couldn't open the logbook for this site. Please try again. If it keeps happening, contact your supervisor.");

        return Fallback(status, serverText);
    }

    // ---------- Exceptions ----------

    /// <param name="context">
    /// Where this was caught, e.g. "GuardLogin". Recorded with the entry so one reference
    /// names both the failure and the step it happened in.
    /// </param>
    public static FriendlyMessage FromException(Exception ex, string context = "App")
    {
        Debug.WriteLine($"[FriendlyMessages] {ex}");

        // Written before the message is chosen, so a timed-out or offline attempt is on
        // record too - those are the ones a guard reports as "it just won't let me in".
        var reference = AppLog.Error(context, ex);

        return ex switch
        {
            HttpRequestException => NoConnection,
            TaskCanceledException => new("Request timed out",
                "The server took too long to respond. Check your connection and try again."),
            System.Net.Sockets.SocketException => NoConnection,
            _ when Connectivity.Current.NetworkAccess != NetworkAccess.Internet => NoConnection,

            /* Everything else lands here with nothing to tell the guard and nothing to tell
               whoever they report it to. The reference and the exception's own type name are
               the smallest thing that makes the report actionable - and they survive the way
               these are actually escalated, which is a photo of this screen. */
            _ => new("Something went wrong",
                "An unexpected problem occurred. Please try again." + Environment.NewLine +
                Environment.NewLine +
                "If it keeps happening, give your supervisor this code:" + Environment.NewLine +
                (reference is null
                    ? $"{ex?.GetType().Name}"
                    : $"{reference} · {ex?.GetType().Name}"))
        };
    }

    // ---------- Helpers ----------

    private static FriendlyMessage Fallback(HttpStatusCode status, string serverText)
    {
        if ((int)status >= 500)
            return ServerProblem;

        // A short, readable server message is better than a generic one
        if (!string.IsNullOrWhiteSpace(serverText) && serverText.Length <= 200)
            return new("Couldn't sign you in", serverText);

        return new("Couldn't sign you in",
            "Something went wrong while signing you in. Please try again.");
    }

    private static async Task<(HttpStatusCode status, string serverText)> ReadAsync(HttpResponseMessage response)
    {
        string body = string.Empty;
        try
        {
            body = await response.Content.ReadAsStringAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[FriendlyMessages] Could not read response body: {ex.Message}");
        }

        Debug.WriteLine($"[FriendlyMessages] HTTP {(int)response.StatusCode}: {body}");
        return (response.StatusCode, ExtractServerMessage(body));
    }

    /// <summary>
    /// Pulls the human-readable part out of a server response: a JSON "message"/"title",
    /// a JSON string, or plain text. HTML error pages are ignored. Tidies spacing and "!!!".
    /// </summary>
    private static string ExtractServerMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return string.Empty;

        var text = body.Trim();

        if (text.StartsWith("<"))
            return string.Empty; // HTML error page – nothing a guard should read

        if (text.StartsWith("{") || text.StartsWith("\""))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    text = root.GetString() ?? string.Empty;
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    text = string.Empty;
                    foreach (var name in new[] { "message", "Message", "title", "error" })
                    {
                        if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                        {
                            text = value.GetString() ?? string.Empty;
                            break;
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // not JSON after all – use as plain text
            }
        }

        text = Regex.Replace(text, @"\s+", " ");
        text = Regex.Replace(text, @"\s*!{2,}\s*", ". ");
        return text.Trim();
    }

    private static bool Has(string text, string part) =>
        !string.IsNullOrEmpty(text) && text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
