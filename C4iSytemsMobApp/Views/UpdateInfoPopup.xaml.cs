using CommunityToolkit.Maui.Views;

namespace C4iSytemsMobApp.Views;

/// <summary>
/// Issue 377 Part C - shown by "Check for Updates" when no newer version is on the server.
/// The version numbers are passed in; the "update available" case is still handled by AppUpdateService.
/// </summary>
public partial class UpdateInfoPopup : Popup
{
    public UpdateInfoPopup(string serverVersion, string currentVersion)
    {
        InitializeComponent();

        serverVersionLabel.Text = $"Server Version  ({serverVersion})";
        currentVersionLabel.Text = $"Your Current Version ({currentVersion})";
    }

    private void OnOkClicked(object sender, EventArgs e) => Close();
}
