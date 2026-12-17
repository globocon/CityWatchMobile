using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using C4iSytemsMobApp.Helpers;
using C4iSytemsMobApp.Interface;
using C4iSytemsMobApp.Services;
using C4iSytemsMobApp.Views;
using Microsoft.Maui.Devices.Sensors;

namespace C4iSytemsMobApp;

public partial class LoginPage : ContentPage
{
    private readonly HttpClient _httpClient;

    public LoginPage()
    {
        InitializeComponent();
        _httpClient = new HttpClient();
        lblAppVersion.Text = $"Version {App.CurrentAppVersion}";       
        LoadSavedCredentials();
       


    }
    protected override async void OnAppearing()
    {
        base.OnAppearing();

        try
        {
            var savedUsername = Preferences.Get("SavedUsername", "");
            var savedPassword = Preferences.Get("SavedPassword", "");

            if (!string.IsNullOrEmpty(savedUsername) && !string.IsNullOrEmpty(savedPassword))
            {
                usernameEntry.Text = savedUsername;
                passwordEntry.Text = savedPassword;
                rememberMeCheckBox.IsChecked = true;
            }
        }
        catch (Exception ex)
        {
            // Handle case where secure storage is unavailable
            await DisplayAlert("Error", "Unable to load saved credentials.", "OK");
        }
    }




    private async void OnPageLoaded(object sender, EventArgs e)
    {
#if ANDROID
        await GetAndShowLocationAsync();
#elif IOS

#endif

    }
    private async void LoadSavedCredentials()
    {
        try
        {
            string savedUsername = Preferences.Get("SavedUsername", string.Empty);
            string savedPassword = Preferences.Get("SavedPassword", string.Empty);

            if (AppConfig.ApiBaseUrl.Contains("test") || AppConfig.ApiBaseUrl.Contains("localhost") || AppConfig.ApiBaseUrl.Contains("192.168.1."))
            {
                // Apply default test credentials if the API base URL is for testing
                usernameEntry.Text = string.IsNullOrEmpty(savedUsername) ? "martha_cove" : savedUsername;
                passwordEntry.Text = string.IsNullOrEmpty(savedPassword) ? "Qwerty123$" : savedPassword;
            }
            else
            {
                // Apply saved credentials if available
                usernameEntry.Text = savedUsername;
                passwordEntry.Text = savedPassword;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error loading saved credentials: {ex.Message}");
        }
    }


    private async void OnLoginClicked(object sender, EventArgs e)
    {
        string username = usernameEntry.Text?.Trim();
        string password = passwordEntry.Text?.Trim();

        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            await this.ShowMessageAsync(new FriendlyMessage("Details missing",
                "Please enter both your username and password.", MessageKind.Warning));
            (string.IsNullOrEmpty(username) ? usernameEntry : passwordEntry).Focus();
            return;
        }

        // Prevent admin users from logging in
        if (username.Equals("cwsadmin", StringComparison.OrdinalIgnoreCase))
        {
            await this.ShowMessageAsync(new FriendlyMessage("Admin sign-in not available",
                "Administrator accounts can't sign in to the mobile app. Please use the C4i web portal instead.",
                MessageKind.Info));
            return;
        }

        // Show loading indicator
        loadingIndicator.IsVisible = true;
        loadingIndicator.IsRunning = true;

        var loginResponse = await ValidateLoginAsync(username, password);

        loadingIndicator.IsVisible = false;
        loadingIndicator.IsRunning = false;

        if (loginResponse.IsSuccess)
        {
            var crowdControlSettingsService = IPlatformApplication.Current.Services.GetService<ICrowdControlServices>();
            var scannerControlServices = IPlatformApplication.Current.Services.GetService<IScannerControlServices>();
            Application.Current.MainPage = new GuardLoginPage(crowdControlSettingsService, scannerControlServices);
        }
        else
        {
            await this.ShowMessageAsync(loginResponse.FriendlyError ?? FriendlyMessages.ServerProblem);
            passwordEntry.Focus();
        }
    }


    private async Task<LoginResponse> ValidateLoginAsync(string username, string password)
    {
        try
        {
            var apiUrl = $"{AppConfig.ApiBaseUrl}Auth/login";
            
            var loginData = new { UserName = username, Password = password };

            using (HttpClient client = new HttpClient()) // Ensures HttpClient is always available
            {
                HttpResponseMessage response = await client.PostAsJsonAsync(apiUrl, loginData);
                if (response.IsSuccessStatusCode)
                {
                    var responseData = await response.Content.ReadFromJsonAsync<LoginResponse>();

                    if (responseData != null)
                    {
                        Preferences.Set("UserId", responseData.UserId.ToString());
                        Preferences.Set("UserName", responseData.Name);
                        Preferences.Set("UserRole", responseData.Role);
                    }


                    if (rememberMeCheckBox.IsChecked)
                    {
                        Preferences.Set("SavedUsername", username);
                        Preferences.Set("SavedPassword", password);
                    }
                    else
                    {
                        Preferences.Remove("SavedUsername");
                        Preferences.Remove("SavedPassword");
                    }

                    return new LoginResponse { IsSuccess = true };
                }
                else
                {
                    var friendly = await FriendlyMessages.ForUserLoginAsync(response);
                    return new LoginResponse { IsSuccess = false, ErrorMessage = friendly.Message, FriendlyError = friendly };
                }
            }
        }
        catch (Exception ex)
        {
            var friendly = FriendlyMessages.FromException(ex, "UserLogin");
            return new LoginResponse { IsSuccess = false, ErrorMessage = friendly.Message, FriendlyError = friendly };
        }
    }


    private async void OnQRCodeLoginClicked(object sender, EventArgs e)
    {
       await Navigation.PushAsync(new QrScannerPage());
    }

    //private async void OnNfcTestClicked(object sender, EventArgs e)
    //{
    //    var nfcScannerTestPage = IPlatformApplication.Current.Services.GetService<INfcService>();
    //    Application.Current.MainPage = new NfcScannerTestPage(nfcScannerTestPage);
    //}

    //private string GetAppVersion()
    //{
    //    var version = Assembly.GetExecutingAssembly().GetName().Version;
    //    return version?.ToString() ?? "1.28.1";
    //}


    protected override bool OnBackButtonPressed()
    {
        bool isConfirmed = false;

        Device.BeginInvokeOnMainThread(async () =>
        {
            isConfirmed = await DisplayAlert("Exit", "Do you want to close the app?", "Yes", "No");

            if (isConfirmed)
            {
                await Services.Tracking.TrackingService.Instance.StopAsync(); // tracking hard stop before the process dies
                Preferences.Clear(); // Clear preferences (logout)
                System.Diagnostics.Process.GetCurrentProcess().Kill(); // Close the app
            }
        });

        return true; // Prevent default back button behavior
    }



    private async Task GetAndShowLocationAsync()
    {
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();

            if (status != PermissionStatus.Granted)
            {
                // Inform the user why the permission is needed
                bool answer = await DisplayAlert("Permission Required",
                    "This app needs your location to continue. Please allow location access.", "OK", "Cancel");

                if (!answer)
                {
                    //locationLabel.Text = "Location permission denied by user.";
                    return;
                }

                status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            }

            if (status != PermissionStatus.Granted)
            {
                if (AppConfig.ApiBaseUrl.Contains("test") || AppConfig.ApiBaseUrl.Contains("localhost") || AppConfig.ApiBaseUrl.Contains("192.168.1."))
                {
                    Preferences.Set("GpsCoordinates", "40.748440,-73.984559");

                }
                //locationLabel.Text = "Location permission not granted. Please enable it in app settings.";
                return;
            }

           

            var location = await Geolocation.GetLocationAsync(new GeolocationRequest
            {
                DesiredAccuracy = GeolocationAccuracy.Medium,
                Timeout = TimeSpan.FromSeconds(10)
            });

            if (location != null)
            {

                Preferences.Set("GpsCoordinates", location.Latitude.ToString() +','+location.Longitude.ToString());
                //locationLabel.Text = $"Latitude: {location.Latitude}, Longitude: {location.Longitude}";
            }
            else
            {
                
                //locationLabel.Text = "Unable to retrieve location.";
            }
        }
        catch (Exception ex)
        {
            //locationLabel.Text = $"Error: {ex.Message}";
        }
    }









}

public class LoginResponse
{
    public int UserId { get; set; }
    public string Name { get; set; }
    public string Role { get; set; }
    public bool IsSuccess { get; set; }
    public string ErrorMessage { get; set; }

    // Set on failure; shown in the message popup. Not part of the server response.
    [System.Text.Json.Serialization.JsonIgnore]
    public FriendlyMessage FriendlyError { get; set; }
}