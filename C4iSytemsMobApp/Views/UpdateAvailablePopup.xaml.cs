using CommunityToolkit.Maui.Views;

namespace C4iSytemsMobApp.Views;

/// <summary>
/// Issue 377 Part C - shown by AppUpdateService when the server has a different active version.
/// The popup result is true for "Update Now" and false for "Later".
/// </summary>
public partial class UpdateAvailablePopup : Popup
{
    public UpdateAvailablePopup(string latestVersion, string currentVersion, string? notes)
    {
        InitializeComponent();

        latestVersionLabel.Text = $"An active version ({latestVersion}) is available.";
        currentVersionLabel.Text = $"You are using {currentVersion}.";

        if (!string.IsNullOrWhiteSpace(notes))
        {
            notesLabel.Text = $"What's new:\n{notes}";
            notesScroll.IsVisible = true;
        }
    }

    private void OnLaterClicked(object sender, EventArgs e) => Close(false);

    private void OnUpdateNowClicked(object sender, EventArgs e) => Close(true);
}
