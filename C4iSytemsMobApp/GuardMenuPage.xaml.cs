using C4iSytemsMobApp.Helpers;
using C4iSytemsMobApp.Interface;
using C4iSytemsMobApp.Services;
using C4iSytemsMobApp.Views;
using CommunityToolkit.Maui.Views;

namespace C4iSytemsMobApp;

/// <summary>
/// P9 Issue 66 - "HR Records &amp; Roster Only" menu. Reached from the Guard Login page after the
/// guard's licence is validated, without choosing a site or signing in to C4i. Everything here
/// is for the guard (their licence), not for a single site:
///   Notifications - the guard's own notifications (no site notices; see NotificationApiServices),
///   HR Records    - the guard's HR records, behind the same PIN check as the home screen drawer,
///   Guard Roster  - the guard's shifts on every site ("ROSTER - All Sites").
/// Exit goes back to the same Guard Login page the guard came from, still validated and with
/// every picker as they left it, ready to Access C4i System.
/// </summary>
public partial class GuardMenuPage : ContentPage
{
    private bool _isBusy;

    public GuardMenuPage()
    {
        InitializeComponent();
        NavigationPage.SetHasNavigationBar(this, false);
        GuardOnlySession.IsActive = true;

        var guardName = Preferences.Get("GuardName", "");
        if (!string.IsNullOrWhiteSpace(guardName))
        {
            lblGuardName.Text = guardName;
            lblGuardName.IsVisible = true;
        }
    }

    private void OnNotificationsClicked(object sender, EventArgs e)
    {
        var notificationApiServices = IPlatformApplication.Current.Services.GetService<INotificationApiServices>();
        Application.Current.MainPage = new NotificationsPage(notificationApiServices);
    }

    private void OnGuardRosterClicked(object sender, EventArgs e)
    {
        // GuardOnlySession.IsActive makes the Roster page open on "ROSTER - All Sites" with no site toggle
        Application.Current.MainPage = new RosterPage();
    }

    /// <summary>Same PIN gate as MainPage.OnHrRecordsClicked: set a PIN first time, otherwise check it.</summary>
    private async void OnHrRecordsClicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        _isBusy = true;

        try
        {
            var guardApiServices = IPlatformApplication.Current.Services.GetService<IGuardApiServices>();

            // AccessPermission == true means the guard has no PIN yet (setup mode)
            (bool accessPermission, string message) = await guardApiServices.CheckIfPINSetForTheGuard();

            if (accessPermission)
            {
                var setPopupResult = await this.ShowPopupAsync(new SetGuardPinPopup());

                if (setPopupResult is string newPin && newPin != "Cancel")
                {
                    var (isSuccess, saveMessage) = await guardApiServices.SaveNewPINSetForTheGuard(newPin);
                    if (isSuccess)
                        Application.Current.MainPage = new HrRecordsPage();
                    else
                        await DisplayAlert("Error", saveMessage, "OK");
                }
            }
            else
            {
                var checkPopupResult = await this.ShowPopupAsync(new CheckGuardPinPopup());

                if (checkPopupResult is string action)
                {
                    switch (action)
                    {
                        case "OK":
                            Application.Current.MainPage = new HrRecordsPage();
                            break;
                        case "ForgotPassword":
                            bool confirm = await DisplayAlert(
                                "Reset PIN",
                                "Are you sure you want to reset your PIN? An email will be sent to your registered email address.",
                                "Yes", "No");
                            if (confirm)
                            {
                                string siteName = Preferences.Get("ClientSite", "N/A");
                                var (isResetSuccess, resetMessage) = await guardApiServices.ResetGaurdHrPin(siteName);
                                await DisplayAlert(isResetSuccess ? "Success" : "Error", resetMessage, "OK");
                            }
                            break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Error", $"Unable to open HR Records. {ex.Message}", "OK");
        }
        finally
        {
            _isBusy = false;
        }
    }

    /// <summary>
    /// Issue 377 Part C: moved here from the Settings menu (MenuSettingsPage). AppUpdateService only
    /// needs the API base URL, so no site sign-in is required. When a newer version is on the server,
    /// AppUpdateService shows its own "Update Available" prompt; otherwise the guard sees UpdateInfoPopup.
    /// </summary>
    private async void OnCheckForUpdatesClicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        _isBusy = true;

        try
        {
            var appUpdateService = IPlatformApplication.Current.Services.GetService<IAppUpdateService>();
            bool updateAvailable = await appUpdateService.CheckForUpdateAsync();
            if (!updateAvailable)
            {
                // No newer version: the server's version is the one the guard is running
                await this.ShowPopupAsync(new UpdateInfoPopup(App.CurrentAppVersion, App.CurrentAppVersion));
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Error", $"Failed to check for updates: {ex.Message}", "OK");
        }
        finally
        {
            _isBusy = false;
        }
    }

    private void OnExitClicked(object sender, EventArgs e) => ReturnToGuardLogin();

    protected override bool OnBackButtonPressed()
    {
        ReturnToGuardLogin();
        return true;
    }

    /// <summary>
    /// The Guard Login page the menu was opened from. Exit shows this same instance again, so the
    /// guard's client type, site, patrol car toggle, position and callsign are exactly as they left
    /// them (a new page would restore toggle / position / callsign from the last Access C4i sign-in).
    /// </summary>
    private static GuardLoginPage? _returnPage;

    /// <summary>Opens the menu from the Guard Login page, remembering that page for Exit.</summary>
    public static void Open(GuardLoginPage returnPage)
    {
        _returnPage = returnPage;
        Show();
    }

    /// <summary>Opens this menu. Used by Open and by the HR / Roster / Notifications pages' Home and Back.</summary>
    public static void Show()
    {
        Application.Current.MainPage = new GuardMenuPage();
    }

    /// <summary>
    /// Back to the Guard Login page the guard came from, with the guard still validated and every
    /// picker as they left it, ready to Access C4i System.
    /// </summary>
    public static void ReturnToGuardLogin()
    {
        GuardOnlySession.IsActive = false;

        var returnPage = _returnPage;
        _returnPage = null;

        if (returnPage == null)
        {
            // Shouldn't happen (the menu is only reached from the Guard Login page): start a fresh one
            var crowdControlServices = IPlatformApplication.Current.Services.GetService<ICrowdControlServices>();
            var scannerControlServices = IPlatformApplication.Current.Services.GetService<IScannerControlServices>();
            returnPage = new GuardLoginPage(crowdControlServices, scannerControlServices);
        }

        Application.Current.MainPage = returnPage;
    }
}
