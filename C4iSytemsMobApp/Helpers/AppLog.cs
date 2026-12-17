using System.Text;

namespace C4iSytemsMobApp.Helpers;

/// <summary>
/// A small error log that survives a Release build.
///
/// FriendlyMessages used to be the only record of a failure, through
/// Debug.WriteLine - and Debug.WriteLine carries [Conditional("DEBUG")], so in the APK a
/// guard actually runs it compiles to nothing. A sign-in that ended in "Something went
/// wrong" therefore left no trace anywhere, on the phone or on the server, which is why
/// those reports could not be diagnosed.
///
/// Every entry gets a short reference. The popup shows it, so a guard reading it out - or a
/// photo of the screen, which is how these arrive - points at one entry in this file.
///
/// Writing must never be what breaks a sign-in, so every failure here is swallowed and the
/// reference is still returned.
/// </summary>
public static class AppLog
{
    private static readonly object _gate = new();

    /// <summary>Roll at a quarter of a megabyte, keeping one previous file.</summary>
    private const long MaxBytes = 256 * 1024;

    public static string LogDirectory => Path.Combine(FileSystem.AppDataDirectory, "logs");

    public static string FilePath => Path.Combine(LogDirectory, "app-errors.log");

    private static string PreviousFilePath => Path.Combine(LogDirectory, "app-errors.1.log");

    /// <summary>
    /// Records an exception and returns the reference to show the user, or null when nothing
    /// could be written. Never throws.
    ///
    /// Null rather than a reference on failure, so a code is only ever shown when there is an
    /// entry behind it - a code that leads nowhere would send whoever chases it looking for a
    /// log line that was never written.
    /// </summary>
    /// <param name="context">Where it happened, e.g. "GuardLogin". Shown in the entry.</param>
    public static string? Error(string context, Exception ex)
    {
        var reference = NewReference();

        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(LogDirectory);
                Roll();
                File.AppendAllText(FilePath, Format(reference, context, ex), Encoding.UTF8);
            }

            return reference;
        }
        catch
        {
            // A log that cannot be written must still not cost the user their sign-in.
            return null;
        }
    }

    /// <summary>Six hex characters: short enough to read over a radio, long enough not to collide.</summary>
    private static string NewReference()
    {
        return Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();
    }

    private static void Roll()
    {
        var current = new FileInfo(FilePath);
        if (!current.Exists || current.Length < MaxBytes)
            return;

        // Keep one generation back; a failure that repeats is usually still in the newer file.
        File.Delete(PreviousFilePath);
        File.Move(FilePath, PreviousFilePath);
    }

    private static string Format(string reference, string context, Exception ex)
    {
        var sb = new StringBuilder();

        sb.AppendLine("---");
        sb.AppendLine($"ref      : {reference}");
        sb.AppendLine($"when     : {TimeZoneHelper.GetCurrentTimeZoneCurrentTimeWithOffset()} ({TimeZoneHelper.GetCurrentTimeZoneShortName()})");
        sb.AppendLine($"where    : {context}");
        sb.AppendLine($"guard    : {Preferences.Get("GuardId", "")}");
        sb.AppendLine($"site     : {Preferences.Get("SelectedClientSiteId", "")} {Preferences.Get("ClientSite", "")}");

        // Device and build, so an entry can be read without also asking the guard for them.
        sb.AppendLine($"app      : {SafeAppVersion()}");
        sb.AppendLine($"device   : {SafeDevice()}");
        sb.AppendLine($"network  : {SafeNetwork()}");

        sb.AppendLine($"exception: {ex?.GetType().FullName}");
        sb.AppendLine($"message  : {ex?.Message}");

        // The inner exception is usually the one that names the real fault.
        var inner = ex?.InnerException;
        for (int depth = 0; inner != null && depth < 5; depth++, inner = inner.InnerException)
            sb.AppendLine($"inner[{depth}] : {inner.GetType().FullName}: {inner.Message}");

        sb.AppendLine("stack    :");
        sb.AppendLine(ex?.StackTrace ?? "(none)");

        return sb.ToString();
    }

    private static string SafeAppVersion()
    {
        try { return $"{AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})"; }
        catch { return "unknown"; }
    }

    private static string SafeDevice()
    {
        try
        {
            return $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}, " +
                   $"{DeviceInfo.Current.Platform} {DeviceInfo.Current.VersionString}";
        }
        catch { return "unknown"; }
    }

    private static string SafeNetwork()
    {
        try { return Connectivity.Current.NetworkAccess.ToString(); }
        catch { return "unknown"; }
    }
}
