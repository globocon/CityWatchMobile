using C4iSytemsMobApp.Helpers;
using CommunityToolkit.Maui.Views;

namespace C4iSytemsMobApp.Views;

/// <summary>
/// A modal message card with an icon, a short title, a plain-language message and an OK button.
/// Use <see cref="MessagePopupExtensions.ShowMessageAsync(Page, FriendlyMessage, string)"/> to show it.
/// </summary>
public partial class MessagePopup : Popup
{
    public MessagePopup(FriendlyMessage message, string buttonText = "OK")
    {
        InitializeComponent();

        titleLabel.Text = message.Title;
        messageLabel.Text = message.Message;
        okButton.Text = buttonText;

        (string glyph, Color accent, Color tint, string kindName) = message.Kind switch
        {
            MessageKind.Warning => ("!", Color.FromArgb("#B26A00"), Color.FromArgb("#FFF4E0"), "Warning"),
            MessageKind.Info => ("i", Color.FromArgb("#0069D9"), Color.FromArgb("#E7F1FF"), "Information"),
            _ => ("!", Color.FromArgb("#DC3545"), Color.FromArgb("#FDECEE"), "Error")
        };

        iconLabel.Text = glyph;
        iconLabel.TextColor = accent;
        iconCircle.BackgroundColor = tint;
        SemanticProperties.SetDescription(iconCircle, kindName);
    }

    private void OnOkClicked(object sender, EventArgs e) => Close();
}

public static class MessagePopupExtensions
{
    /// <summary>Shows a <see cref="MessagePopup"/> and waits until the user taps the button.</summary>
    public static async Task ShowMessageAsync(this Page page, FriendlyMessage message, string buttonText = "OK")
    {
        await page.ShowPopupAsync(new MessagePopup(message, buttonText));
    }
}
