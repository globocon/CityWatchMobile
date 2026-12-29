using C4iSytemsMobApp.Interface;
using C4iSytemsMobApp.Models;
using C4iSytemsMobApp.Views;
using CommunityToolkit.Maui.Views;
using System;
using System.Net.Http.Json;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
#if ANDROID
using Android.Content;
using Android.Net;
using AndroidX.Core.Content;
#endif
using System.IO;


namespace C4iSytemsMobApp.Services
{
    public class AppUpdateService : IAppUpdateService
    {
        private readonly HttpClient _httpClient;
        private bool _isMenuCheckRunning;

        public AppUpdateService()
        {
            _httpClient = new HttpClient();
        }

        public async Task<bool> CheckForUpdateAsync()
        {
#if ANDROID
        try
        {
            var currentVersion = Version.Parse(AppInfo.Current.VersionString);

            var apiUrl = $"{AppConfig.ApiBaseUrl}AppUpgrade/GetLatestAppVersion?platformType=Android";
            var latestInfo = await _httpClient.GetFromJsonAsync<MobileAppUpgrade>(apiUrl);

            if (latestInfo == null)
                return false;

            var latestVersion = Version.Parse($"{latestInfo.AppVersionMajor}.{latestInfo.AppVersionMinor}.{latestInfo.AppVersionPatch}");

            if (latestVersion != currentVersion)
            {
                // "Later" only closes the popup; an update is still available, so return true either way
                if (await AskToUpdateAsync(Application.Current.MainPage, latestInfo, latestVersion, currentVersion))
                    await DownloadAndInstallApkAsync(latestInfo.AppDownloadUrl);

                return true;
            }
            else
            {
                // No update — go to LoginPage
                 return false;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Update check failed: {ex}");
        }
#endif
            return false;

        }


        /// <summary>
        /// Issue 377 Part C: shared by the "Check for Updates..." buttons on the Settings menu
        /// (MenuSettingsPage) and the HR Records &amp; Roster Only menu (GuardMenuPage).
        /// Shows UpdateAvailablePopup when there is an update, otherwise UpdateInfoPopup.
        /// </summary>
        public async Task CheckForUpdateFromMenuAsync()
        {
            // Ignore repeat taps while a check or its popup is open
            if (_isMenuCheckRunning) return;
            _isMenuCheckRunning = true;

            try
            {
                bool updateAvailable = await CheckForUpdateAsync();
                if (!updateAvailable)
                {
                    // No newer version: the server's version is the one the guard is running
                    await Application.Current.MainPage.ShowPopupAsync(
                        new UpdateInfoPopup(App.CurrentAppVersion, App.CurrentAppVersion));
                }
            }
            catch (Exception ex)
            {
                await Application.Current.MainPage.DisplayAlert("Error", $"Failed to check for updates: {ex.Message}", "OK");
            }
            finally
            {
                _isMenuCheckRunning = false;
            }
        }


        public async Task<bool> CheckForUpdateInBackgroundAsync()
        {
#if ANDROID
            try
            {
                var currentVersion = Version.Parse(AppInfo.Current.VersionString);
                var apiUrl = $"{AppConfig.ApiBaseUrl}AppUpgrade/GetLatestAppVersion?platformType=Android";
                var latestInfo = await _httpClient.GetFromJsonAsync<MobileAppUpgrade>(apiUrl);

                if (latestInfo == null)
                    return false;

                var latestVersion = Version.Parse($"{latestInfo.AppVersionMajor}.{latestInfo.AppVersionMinor}.{latestInfo.AppVersionPatch}");

                if (latestVersion != currentVersion)
                {
                    // Use MainThread to show alert
                    MainThread.BeginInvokeOnMainThread(async () =>
                    {
                        try
                        {
                            // Robustly get the current page on the UI thread
                            var currentPage = Application.Current?.MainPage;
                            if (currentPage != null &&
                                await AskToUpdateAsync(currentPage, latestInfo, latestVersion, currentVersion))
                            {
                                await DownloadAndInstallApkAsync(latestInfo.AppDownloadUrl);
                            }
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Update prompt failed: {ex}");
                        }
                    });

                    return true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Background update check failed: {ex}");
            }
#endif
            return false;
        }

#if ANDROID
    /// <summary>Shows the "Update Available" popup. True for "Update Now", false for "Later".</summary>
    private static async Task<bool> AskToUpdateAsync(Page page, MobileAppUpgrade latestInfo, Version latestVersion, Version currentVersion)
    {
        var popup = new UpdateAvailablePopup(latestVersion.ToString(), currentVersion.ToString(), latestInfo.AppVersionNotes);
        return await page.ShowPopupAsync(popup) is true;
    }

    private async Task DownloadAndInstallApkAsync(string apkUrl)
    {
        var context = Android.App.Application.Context;
        var popup = new DownloadProgressPopup();
        
        // Push popup on MainThread
        await MainThread.InvokeOnMainThreadAsync(async () => 
        {
             if (Application.Current?.MainPage != null)
                await Application.Current.MainPage.Navigation.PushModalAsync(popup);
        });

        try
        {
            string fileName = Path.GetFileName(apkUrl);
            string filePath = Path.Combine(context.CacheDir!.AbsolutePath, fileName);

            // Use larger buffer for download
            using var response = await _httpClient.GetAsync(apkUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength ?? -1L;
            var canReportProgress = total > 0;

            await using var input = await response.Content.ReadAsStreamAsync();
            
            // True Async File I/O with 8KB buffer
            await using var output = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

            var buffer = new byte[8192];
            long totalRead = 0;
            int bytesRead;
            
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            long lastReportedTime = 0;

            while ((bytesRead = await input.ReadAsync(buffer)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, bytesRead));
                totalRead += bytesRead;

                if (canReportProgress)
                {
                    // Throttle UI updates: max once every 300ms
                    if (stopwatch.ElapsedMilliseconds - lastReportedTime > 300 || totalRead == total)
                    {
                        lastReportedTime = stopwatch.ElapsedMilliseconds;
                        double percent = (totalRead * 1.0 / total) * 100;
                        MainThread.BeginInvokeOnMainThread(() => popup.UpdateProgress(percent));
                    }
                }
            }
            stopwatch.Stop();

            await MainThread.InvokeOnMainThreadAsync(async () => 
            {
                if (Application.Current?.MainPage != null)
                    await Application.Current.MainPage.Navigation.PopModalAsync();
            });

            // Trigger APK installer
            var file = new Java.IO.File(filePath);
            var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(context, $"{context.PackageName}.fileprovider", file);

            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Download/Install failed: {ex}");
            await MainThread.InvokeOnMainThreadAsync(async () => 
            {
                if (Application.Current?.MainPage != null)
                {
                    await Application.Current.MainPage.DisplayAlert("Error", "Failed to download update.", "OK");
                    await Application.Current.MainPage.Navigation.PopModalAsync();
                }
            });
        }
    }
#endif

    }
}



