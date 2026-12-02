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
/// Exit goes back to the Guard Login page with the guard re-validated, ready to pick a client
/// type / site and Access C4i System.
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

    private void OnExitClicked(object sender, EventArgs e) => ReturnToGuardLogin();

    protected override bool OnBackButtonPressed()
    {
        ReturnToGuardLogin();
        return true;
    }

    /// <summary>Opens this menu. Used by the Guard Login page and by the HR / Roster / Notifications pages' Home and Back.</summary>
    public static void Show()
    {
        Application.Current.MainPage = new GuardMenuPage();
    }

    /// <summary>
    /// Back to the Guard Login page with the same guard re-validated, so the client type / site
    /// pickers and "Access C4i System" are showing again. A new GuardLoginPage clears GuardOnlySession.
    /// </summary>
    public static void ReturnToGuardLogin()
    {
        GuardOnlySession.IsActive = false;

        var crowdControlServices = IPlatformApplication.Current.Services.GetService<ICrowdControlServices>();
        var scannerControlServices = IPlatformApplication.Current.Services.GetService<IScannerControlServices>();
        Application.Current.MainPage = new GuardLoginPage(crowdControlServices, scannerControlServices, resumeValidatedGuard: true);
    }
}
