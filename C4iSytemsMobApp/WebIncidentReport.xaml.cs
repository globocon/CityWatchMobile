
using AutoMapper;
using C4iSytemsMobApp.Data.DbServices;
using C4iSytemsMobApp.Data.Entity;
using C4iSytemsMobApp.Helpers;
using C4iSytemsMobApp.Interface;
using C4iSytemsMobApp.Models;
using C4iSytemsMobApp.Services;
using C4iSytemsMobApp.Views;
using CommunityToolkit.Maui.Views;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO.Pipelines;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace C4iSytemsMobApp;

public partial class WebIncidentReport : ContentPage, INotifyPropertyChanged
{

    private readonly HttpClient _httpClient;
    public ObservableCollection<string> UploadedFiles { get; set; } = new();
    private List<string> uploadedServerFileNames = new(); // filenames returned by server
    private readonly string[] imageAllowedExtensions = new[] { ".bmp", ".jpeg", ".jpg", ".png", ".heic", ".gif" };
    private readonly string[] documentAllowedExtensions = new[] { ".pdf", ".xlsx" };
    private readonly string[] allAllowedExtensions = new[] { "bmp", "jpeg", "jpg", "png", "heic", "gif", "mp3", "avi", "mp4", "pdf", "xlsx" };
    private readonly string[] videoAllowedExtensions = new[] { ".avi", ".mp4" };
    private string _selectedFeedbackType;
    private FeedbackTemplateViewModel _selectedTemplate;
    private string _savedClientAddress;

    private string _backupAddress = string.Empty;
    private List<FeedbackTemplateViewModel> _feedbackTemplates = new();
    public ObservableCollection<FeedbackTemplateViewModel> ColourCodeList { get; set; } = new();
    public ObservableCollection<string> TemplateTypesList { get; set; } = new();
    public ObservableCollection<FeedbackTemplateViewModel> FilteredTemplatesList { get; set; } = new();
    public ObservableCollection<string> NotifiedByList { get; set; } = new();
    private string offlinelocalFilePath = string.Empty;
    private string onlinelocalFilePath = string.Empty;
    private readonly IScanDataDbServices _scanDataDbService;
    private readonly IMapper _mapper;
    private IDeviceInfoService infoService;
    private string devicename;
    private string deviceid;
    private string selectedGPS;



    private ClientSite _currentClientSite;


    private string _clientAddress;
    private bool _isSuggestionsVisible;

    private ObservableCollection<string> _suggestions = new();
    public ObservableCollection<string> Suggestions
    {
        get => _suggestions;
        set
        {
            _suggestions = value;
            OnPropertyChanged(nameof(Suggestions));
            //IsSuggestionsVisible = _suggestions.Any();
        }
    }

    private bool _isSearchEnabled;
    public bool IsSearchEnabled
    {
        get => _isSearchEnabled;
        set
        {
            if (_isSearchEnabled != value)
            {
                _isSearchEnabled = value;
                OnPropertyChanged(nameof(IsSearchEnabled));
            }
        }
    }

    public string ClientAddress
    {
        get => _clientAddress;
        set
        {
            if (_clientAddress != value)
            {
                _clientAddress = value;
                OnPropertyChanged(nameof(ClientAddress));

                // Only load suggestions if search is active AND not empty
                if (IsSearchEnabled && !string.IsNullOrWhiteSpace(_clientAddress))
                {
                    _ = LoadSuggestionsAsync(_clientAddress);
                    IsSuggestionsVisible = true; // 
                }
                else
                {
                    Suggestions.Clear();
                    IsSuggestionsVisible = false;
                }
            }
        }
    }

    public bool IsSuggestionsVisible
    {
        get => _isSuggestionsVisible;
        set
        {
            _isSuggestionsVisible = value;
            OnPropertyChanged(nameof(IsSuggestionsVisible));
        }
    }

    private readonly GooglePlacesService _placesService = new();

    private async Task LoadSuggestionsAsync(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            Suggestions.Clear();
            return;
        }

        var results = await _placesService.GetSuggestionsAsync(input);
        Suggestions = new ObservableCollection<string>(results);
    }


    private bool _showClientTypeAndSite;
    public bool ShowClientTypeAndSite
    {
        get => _showClientTypeAndSite;
        set
        {
            if (_showClientTypeAndSite != value)
            {
                _showClientTypeAndSite = value;
                OnPropertyChanged(nameof(ShowClientTypeAndSite)); // <-- this is needed
            }
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;
    protected void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public ObservableCollection<DropdownItem> ClientTypes { get; set; } = new();
    public ObservableCollection<DropdownItemWithAddress> ClientSites { get; set; } = new();
    private DropdownItem _selectedClientType;
    private DropdownItemWithAddress _selectedClientSite;
    public DropdownItem SelectedClientType
    {
        get => _selectedClientType;
        set
        {
            if (_selectedClientType != value)
            {
                _selectedClientType = value;
                OnPropertyChanged(nameof(SelectedClientType));

                // Load client sites when a client type is selected (the site search loads them itself,
                // then selects the site, so it switches this off while it sets the type)
                if (!_suppressSiteLoadOnTypeChange)
                    LoadClientSites(value?.Id ?? 0);
            }
        }
    }

    public DropdownItemWithAddress SelectedClientSite
    {
        get => _selectedClientSite;
        set
        {
            if (_selectedClientSite != value)
            {
                _selectedClientSite = value;
                OnPropertyChanged(nameof(SelectedClientSite));

                // Store selected client site ID in SecureStorage
                if (_selectedClientSite != null)
                {
                    ClientAddress = _selectedClientSite?.Address;
                    OnClientSiteSelectedAsync(_selectedClientSite).ConfigureAwait(false);
                }


            }
        }
    }

    private async Task OnClientSiteSelectedAsync(DropdownItemWithAddress selectedSite)
    {
        if (selectedSite == null) return;

        // Update address
        ClientAddress = selectedSite.Address;



        // Load related areas if needed
        var clientSite = await GetClientSiteByName(selectedSite.Name);
        if (clientSite != null)
        {
            _currentClientSite = clientSite;
            await LoadClientAreas(clientSite.Id);
        }
    }
    private async void LoadClientSites(int clientTypeId) => await LoadClientSitesAsync(clientTypeId);

    private async Task LoadClientSitesAsync(int clientTypeId)
    {
        if (clientTypeId == 0)
            return;

        try
        {
            // Retrieve the logged-in user's ID from Preferences
            string userId = Preferences.Get("UserId", "");
            if (string.IsNullOrEmpty(userId))
                return;

            //// Call the new endpoint with Address support
            //var response = await _httpClient.GetFromJsonAsync<List<DropdownItemWithAddress>>(
            //    $"{AppConfig.ApiBaseUrl}GuardSecurityNumber/GetClientSitesByClientTypeWithAdress?userId={Uri.EscapeDataString(userId)}&clientTypeId={clientTypeId}");

            //ClientSites.Clear();

            //foreach (var site in response ?? new List<DropdownItemWithAddress>())
            //{
            //    if (site.Name != "Select")
            //    {
            //        // Option 1: Add only the name
            //        // ClientSites.Add(site);

            //        // Option 2: Combine name + address for display
            //        ClientSites.Add(new DropdownItemWithAddress
            //        {
            //            Id = site.Id,
            //            Name = $"{site.Name}",
            //            Address = site.Address
            //        });
            //    }
            //}


            ClientSites.Clear();
            var _clientSites = await _scanDataDbService.GetIrClientSitesLocalListByTypeId(clientTypeId);
            _clientSites = _clientSites?.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var response = _mapper.Map<List<DropdownItemWithAddress>>(_clientSites);

            foreach (var site in response ?? new List<DropdownItemWithAddress>())
            {
                if (site.Name != "Select")
                {
                    // Option 1: Add only the name
                    // ClientSites.Add(site);

                    // Option 2: Combine name + address for display
                    ClientSites.Add(new DropdownItemWithAddress
                    {
                        Id = site.Id,
                        Name = $"{site.Name}",
                        Address = site.Address
                    });
                }
            }


        }
        catch (Exception ex)
        {
            // You can log this for debugging
            // Debug.WriteLine($"Error loading client sites: {ex.Message}");
        }
    }



    #region Client site search (same as the web Incident Register's client site search)

    /// <summary>Matches shown under the search box: tapping one selects its Client Type and Client Site.</summary>
    public ObservableCollection<ClientSiteSearchResult> ClientSiteSearchResults { get; } = new();

    private const int ClientSiteSearchMinLength = 3;
    private const int ClientSiteSearchMaxResults = 30;
    private List<ClientSitesLocal> _irClientSitesForSearch; // the offline IR client site list, read once
    private bool _suppressSiteLoadOnTypeChange;

    /// <summary>
    /// Like the web page: once 3+ characters including a letter are typed, list the client sites whose
    /// name or address contains the text, each with its client type. Searches the offline IR client
    /// site list (the same sites the Client Type / Client Site pickers offer), so it works offline.
    /// </summary>
    private async void OnClientSiteSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        var term = e.NewTextValue?.Trim() ?? string.Empty;

        if (term.Length < ClientSiteSearchMinLength || !term.Any(char.IsLetter))
        {
            HideClientSiteSearchResults();
            return;
        }

        try
        {
            _irClientSitesForSearch ??= await _scanDataDbService.GetIrClientSitesLocalList() ?? new List<ClientSitesLocal>();

            // The user may have kept typing while the list was read
            if (!string.Equals(clientSiteSearchEntry.Text?.Trim(), term, StringComparison.Ordinal))
                return;

            var typeNames = ClientTypes.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Name);

            var allMatches = _irClientSitesForSearch
                .Where(s => !string.IsNullOrWhiteSpace(s.Name) && s.Name != "Select"
                            && (s.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                                || (!string.IsNullOrEmpty(s.Address) && s.Address.Contains(term, StringComparison.OrdinalIgnoreCase))))
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            ClientSiteSearchResults.Clear();
            foreach (var site in allMatches.Take(ClientSiteSearchMaxResults))
            {
                typeNames.TryGetValue(site.TypeId, out var typeName);
                ClientSiteSearchResults.Add(new ClientSiteSearchResult
                {
                    Id = site.Id,
                    TypeId = site.TypeId,
                    Name = site.Name,
                    TypeName = typeName ?? string.Empty,
                    Address = site.Address ?? string.Empty
                });
            }

            clientSiteSearchResultsFrame.IsVisible = ClientSiteSearchResults.Count > 0;
            clientSiteSearchStatusLabel.Text = allMatches.Count == 0
                ? "No client site found"
                : allMatches.Count > ClientSiteSearchMaxResults
                    ? $"Showing {ClientSiteSearchMaxResults} of {allMatches.Count} matches - type more to narrow it down"
                    : string.Empty;
            clientSiteSearchStatusLabel.IsVisible = !string.IsNullOrEmpty(clientSiteSearchStatusLabel.Text);
        }
        catch (Exception ex)
        {
            HideClientSiteSearchResults();
            clientSiteSearchStatusLabel.Text = $"Unable to search client sites. {ex.Message}";
            clientSiteSearchStatusLabel.IsVisible = true;
        }
    }

    /// <summary>Selects the tapped site's Client Type, loads that type's sites, then selects the site.</summary>
    private async void OnClientSiteSearchResultTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not ClientSiteSearchResult result)
            return;

        try
        {
            var clientType = ClientTypes.FirstOrDefault(t => t.Id == result.TypeId);
            if (clientType == null)
            {
                await DisplayAlert("Client Site", $"The client type for '{result.Name}' is not available on this device.", "OK");
                return;
            }

            if (!ReferenceEquals(SelectedClientType, clientType))
            {
                _suppressSiteLoadOnTypeChange = true;
                try { SelectedClientType = clientType; }
                finally { _suppressSiteLoadOnTypeChange = false; }

                await LoadClientSitesAsync(clientType.Id);
            }
            else if (!ClientSites.Any(s => s.Id == result.Id))
            {
                await LoadClientSitesAsync(clientType.Id);
            }

            var site = ClientSites.FirstOrDefault(s => s.Id == result.Id);
            if (site == null)
            {
                await DisplayAlert("Client Site", $"'{result.Name}' could not be selected.", "OK");
                return;
            }

            SelectedClientSite = site; // sets the client address and loads the site's areas

            // Done: clear the search (this hides the results)
            clientSiteSearchEntry.Text = string.Empty;
            clientSiteSearchEntry.Unfocus();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Client Site", $"Unable to select the client site. {ex.Message}", "OK");
        }
    }

    private void HideClientSiteSearchResults()
    {
        ClientSiteSearchResults.Clear();
        clientSiteSearchResultsFrame.IsVisible = false;
        clientSiteSearchStatusLabel.IsVisible = false;
    }

    #endregion

    private async void LoadDropdownData()
    {
        try
        {
            string userId = Preferences.Get("UserId", "");

            if (string.IsNullOrEmpty(userId))
            {

                return;
            }

            //var response = await _httpClient.GetFromJsonAsync<List<DropdownItem>>(
            //    $"{AppConfig.ApiBaseUrl}GuardSecurityNumber/GetUserClientTypes?userId={Uri.EscapeDataString(userId)}");


            var clientTypesList = await _scanDataDbService.GetIrClientSitesTypesLocalList();
            var response = _mapper.Map<List<DropdownItem>>(clientTypesList);


            ClientTypes.Clear();

            // Sort alphabetically by Name before adding
            foreach (var type in (response ?? new List<DropdownItem>())
                         .Where(t => t.Name != "Select")
                         .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
            {
                ClientTypes.Add(type);
            }

        }
        catch (Exception ex)
        {

        }
    }
    public async Task<(double Lat, double Lng)?> GetCoordinatesFromPlaceIdAsync(string placeId)
    {
        try
        {
            var url = $"https://maps.googleapis.com/maps/api/place/details/json?place_id={placeId}&key=AIzaSyCJK5DRhsD9rePFC-p9_8schzBdZsmXfUs";
            using var client = new HttpClient();
            var response = await client.GetStringAsync(url);

            using var json = JsonDocument.Parse(response);
            var result = json.RootElement.GetProperty("result");
            var location = result.GetProperty("geometry").GetProperty("location");

            double lat = location.GetProperty("lat").GetDouble();
            double lng = location.GetProperty("lng").GetDouble();

            return (lat, lng);
        }
        catch
        {
            return null;
        }
    }
    public static class IrSession
    {
        //public static string ReportReference { get; set; } = Guid.NewGuid().ToString();
        public static string ReportReference { get; private set; } = Guid.NewGuid().ToString();

        public static void StartNewSession()
        {
            ReportReference = Guid.NewGuid().ToString();
        }
    }






    private bool _appearingInitialized;

    /* AI Assistance. Every operation runs on the CityWatch API, which calls the AI providers
       server-side - no provider key or setting is ever on the device. */
    private readonly AiAssistanceService _aiAssistance = new();

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // OnAppearing fires again when a modal page (e.g. the camera/gallery picker)
        // closes. Run the form initialization only once per page instance so an open
        // half-filled report is not reloaded/overwritten after attaching files.
        if (_appearingInitialized)
            return;
        _appearingInitialized = true;

        // Initialize Integrity Declaration text
        if (string.IsNullOrWhiteSpace(aiDeclarationEditor.Text))
        {
            aiDeclarationEditor.Text = "For integrity reasons, I acknowledge and declare that this submission is genuine, and I have NOT incorporated artificial intelligence (Ai) tools in the completion of this document. Where I have done so, the tool used was: __________ and the purpose was: ___________";
        }

        try
        {
            await LoadFeedbackTemplates();
            await LoadNotifiedByListAsync();
            var clientTypeRaw = Preferences.Get("ClientSite", "");
            var clientSite = await GetClientSiteByName(clientTypeRaw);
            await LoadClientAreas(clientSite.Id);
            if (clientSite != null)
            {
                _currentClientSite = clientSite;
                clientAddressEntry.Text = clientSite.Address; //
                // PCAR sign-in: always show the pickers and search so an IR can be raised for any site
                ShowClientTypeAndSite = clientSite.MobAppShowClientTypeandSite || App.TourMode == C4iSytemsMobApp.Enums.PatrolTouringMode.PCAR;
                selectedGPS = clientSite.Gps;
            }
            else
            {
                await DisplayAlert("Not Found", $"No site found with the name '{clientTypeRaw}'.", "OK");
            }

            // Prefill only AFTER data sources are ready
            if (_reusedReport != null)
            {
                PrefillForm(_reusedReport);
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Error", $"Failed to load client site info.\n\n{ex.Message}", "OK");
        }
    }
    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        // Stop any AI request still running once the guard has left the page.
        _aiAssistance.CancelPending();
    }

    /// <summary>
    /// AI Assistance for the Description. The popup only returns text; the Description is written
    /// here, and only when the guard pressed a Use button.
    /// </summary>
    private async void OnAiAssistanceClicked(object sender, EventArgs e)
    {
        // Same offline test the page uses for submitting and attachments. AI runs on the server,
        // so there is nothing it can do offline.
        if (!App.IsOnline)
        {
            await DisplayAlert("AI Assistance", AiAssistanceService.OfflineMessage, "OK");
            return;
        }

        var text = descriptionEditor.Text ?? string.Empty;

        // Whitespace-only counts as empty, and no request is made for it.
        if (string.IsNullOrWhiteSpace(text))
        {
            await DisplayAlert("AI Assistance", AiAssistanceService.EmptyTextMessage, "OK");
            return;
        }

        aiAssistanceButton.IsEnabled = false;
        try
        {
            // Length and the rest are validated by the server, which answers with the web's wording.
            var result = await this.ShowPopupAsync(new AiAssistancePopup(_aiAssistance, text));

            if (result is string chosen && !string.IsNullOrEmpty(chosen))
                descriptionEditor.Text = chosen;
        }
        catch (Exception)
        {
            // AI must never break the Incident Report.
            await DisplayAlert("AI Assistance", AiAssistanceService.UnavailableMessage, "OK");
        }
        finally
        {
            aiAssistanceButton.IsEnabled = true;
        }
    }

    IncidentRequest _reusedReport;

    public WebIncidentReport(IncidentRequest reusedReport = null)
    {
        InitializeComponent();
        _httpClient = new HttpClient(); // Initialize it
        NavigationPage.SetHasNavigationBar(this, false);
        BindingContext = this; // or to your ViewModel
        offlinelocalFilePath = Path.Combine(FileSystem.AppDataDirectory, "IrFolder", "Uploads", "OfflineFiles");
        onlinelocalFilePath = Path.Combine(FileSystem.AppDataDirectory, "IrFolder", "Uploads", "OnlineFiles");
        _scanDataDbService = IPlatformApplication.Current.Services.GetService<IScanDataDbServices>();
        _mapper = IPlatformApplication.Current.Services.GetService<IMapper>();
        infoService = IPlatformApplication.Current.Services.GetService<IDeviceInfoService>();
        devicename = infoService?.GetDeviceName();
        deviceid = infoService?.GetDeviceId();
        //var viewModel = new LocationViewModel();
        //BindingContext = viewModel;

        reportDatePickerOffsite.Date = DateTime.Today;
        reportTimePickerOffsite.Time = DateTime.Now.TimeOfDay;

        var tapGesture = new TapGestureRecognizer();
        tapGesture.Tapped += (s, e) => ToggleDropdown();
        DropdownBorder.GestureRecognizers.Add(tapGesture);
        DropdownBorder.IsEnabled = false;
        LoadDropdownData();
        // Now you can safely call:
        //viewModel.Suggestions.Clear();
        //viewModel.IsSuggestionsVisible = false;


        // store for later use
        _reusedReport = reusedReport;
    }

    private void OnSetJobTimeCheckBoxChanged(object sender, CheckedChangedEventArgs e)
    {
        bool isSet = e.Value;

        JobTimePicker.IsVisible = isSet;
        jobTimeNotSetLabel.IsVisible = !isSet;
    }

    /// <summary>
    /// Job time as the web form posts it ("HH:mm"), or null when it was not set.
    ///
    /// This is the dispatch time: it becomes Desp. Time on the patrol report, and Resp. Time
    /// is derived from it. A TimePicker always holds a value, so the checkbox - not the
    /// picker - is what says the guard answered.
    /// </summary>
    private string GetJobTime()
    {
        return setJobTimeCheckBox?.IsChecked == true
            ? JobTimePicker.Time.ToString(@"hh\:mm")
            : null;
    }

    /// <summary>
    /// Minutes between the incident and the report, matching onReportDateTimeChange() in
    /// CityWatch.Web Pages/Incident/Register.cshtml:
    ///     mins = Math.abs((Date.parse(reportdate) - Date.parse(incidentdate)) / 1000 / 60)
    /// Null when there is no incident date, which is the web's "incidentdate == ''" case.
    /// </summary>
    private static int? CalculateDuration(DateTime? incidentDate, DateTime reportDate)
    {
        if (!incidentDate.HasValue)
            return null;

        return (int)Math.Abs((reportDate - incidentDate.Value).TotalMinutes);
    }

    /// <summary>
    /// Travel minutes, matching onJobTimeChange() in CityWatch.Web Pages/Incident/Register.cshtml:
    /// the job time is placed on the incident's own date, rolled back a day when it falls after
    /// the incident, and the gap to the incident is returned in minutes. Null when either the
    /// incident date or the job time is missing, matching the web's empty-input case.
    /// </summary>
    private static int? CalculateTravel(DateTime? incidentDate, string jobTime)
    {
        if (!incidentDate.HasValue || string.IsNullOrWhiteSpace(jobTime))
            return null;

        if (!TimeSpan.TryParse(jobTime, out var parsedJobTime))
            return null;

        var incidentDateTime = incidentDate.Value;
        var jobDateTime = new DateTime(
            incidentDateTime.Year,
            incidentDateTime.Month,
            incidentDateTime.Day,
            parsedJobTime.Hours,
            parsedJobTime.Minutes,
            0);

        if (jobDateTime > incidentDateTime)
            jobDateTime = jobDateTime.AddDays(-1);

        return (int)(incidentDateTime - jobDateTime).TotalMinutes;
    }


    private void PrefillForm(IncidentRequest reusedReport)
    {
        if (reusedReport == null)
            return;

        try
        {
            // --- Pre-fill Event Checkboxes ---
            var evt = reusedReport.EventType;
            if (evt != null)
            {
                chkHrRelated.IsChecked = evt.HrRelated;
                chkOhsMatters.IsChecked = evt.OhsMatters;
                chkSecurityBreach.IsChecked = evt.SecurtyBreach;
                chkEquipmentDamage.IsChecked = evt.EquipmentDamage;
                chkCctvRelated.IsChecked = evt.Thermal;
                chkEmergencyServices.IsChecked = evt.Emergency;
                chkColourCodeAlert.IsChecked = evt.SiteColour;
                chkHealthRestraints.IsChecked = evt.HealthDepart;
                chkGeneralPatrol.IsChecked = evt.GeneralSecurity;
                chkAlarmActive.IsChecked = evt.AlarmActive;
                chkAlarmDisabled.IsChecked = evt.AlarmDisabled;
                chkClientOnsite.IsChecked = evt.AuthorisedPerson;
                chkEquipmentCarried.IsChecked = evt.Equipment;
                chkOtherCategories.IsChecked = evt.Other;
            }

            // --- Colour Code Logic ---
            if (evt != null && evt.SiteColour && ColourCodeList != null)
            {
                DropdownBorder.IsEnabled = true;

                // Match colour code from saved report
                var matchedItem = ColourCodeList
                    .FirstOrDefault(x => x.Text == reusedReport.SiteColourCode);

                if (matchedItem != null)
                {
                    // Use same logic as OnColourCodeSelected()
                    SelectedColourLabel.Text = matchedItem.TemplateName;
                    SelectedColourLabel.TextColor = Color.FromArgb(matchedItem.TextColor);
                    SelectedColourLabel.BackgroundColor = Color.FromArgb(matchedItem.BackgroundColour);
                    ColourCodeDropdown.IsVisible = false;
                    ColourCodeDropdown.SelectedItem = matchedItem.TemplateName;

                    // Load template types for this colour
                    if (TemplateTypesList.Contains(matchedItem.FeedbackTypeName))
                    {
                        templateTypesPicker.SelectedItem = matchedItem.FeedbackTypeName;
                        LoadTemplatesByType(matchedItem.FeedbackTypeName);
                    }

                    // Select template by ID
                    var matchingTemplate = FilteredTemplatesList?
                        .FirstOrDefault(t => t.TemplateId == matchedItem.TemplateId);

                    if (matchingTemplate != null)
                    {
                        templatesPicker.SelectedItem = matchingTemplate;
                        descriptionEditor.Text = matchingTemplate.Text;
                    }
                }
            }

            // --- Camera Radio Buttons ---
            rbYes.IsChecked = reusedReport.BodyCameraYes;
            rbNo.IsChecked = reusedReport.BodyCameraNo;

            // --- Dropdowns and Pickers ---
            GuardMonthPicker.SelectedItem = reusedReport.Officer?.GuardMonth;
            NotifiedByEntry.Text = reusedReport.Officer?.NotifiedBy;

            // --- Dates ---
            if (reusedReport.DateLocation?.IncidentDate != null)
            {
                incidentDatePicker.Date = reusedReport.DateLocation.IncidentDate.Value.Date;
                incidentTimePicker.Time = reusedReport.DateLocation.IncidentDate.Value.TimeOfDay;
                enableDateTimeCheckBox.IsChecked = true;
            }

            reportDatePickerOffsite.Date = reusedReport.DateLocation?.ReportDate ?? DateTime.Today;

            // --- Client and Description Info ---

            descriptionEditor.Text = reusedReport.Feedback ?? "";

            PatrolExternalCheckBox.IsChecked = reusedReport.DateLocation?.PatrolExternal ?? false;
            PatrolInternalCheckBox.IsChecked = reusedReport.DateLocation?.PatrolInternal ?? false;
            JobNumberEntry.Text = reusedReport.DateLocation?.JobNumber ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(reusedReport?.DateLocation?.JobTime))
            {
                if (TimeSpan.TryParse(reusedReport.DateLocation.JobTime, out var parsedTime))
                {
                    JobTimePicker.Time = parsedTime;
                    // The reused report carried a job time, so show it as set.
                    setJobTimeCheckBox.IsChecked = true;
                }
                else
                {
                    // fallback in case string isn't a valid time
                    //JobTimePicker.Time = DateTime.Now.TimeOfDay;
                }
            }
            reimbursementNoCheckBox.IsChecked = reusedReport?.DateLocation?.ReimbursementNo ?? false;
            reimbursementYesCheckBox.IsChecked = reusedReport?.DateLocation?.ReimbursementYes ?? false;
            supervisorEntry.Text = reusedReport?.ReportedBy ?? string.Empty;
            //incidentLocationCheckBox.IsChecked = reusedReport?.DateLocation?.ShowIncidentLocationAddress ?? false;
            //ApplyIncidentLocationState(incidentLocationCheckBox.IsChecked);
            clientAddressEntry.Text = reusedReport?.DateLocation?.ClientAddress ?? "";
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error pre-filling IR form: {ex.Message}");
        }
    }

    private void ApplyIncidentLocationState(bool isChecked)
    {
        if (isChecked)
        {
            //_savedClientAddress = ClientAddress;
            //ClientAddress = string.Empty;
            IsSearchEnabled = true;
            Suggestions.Clear();
            IsSuggestionsVisible = false;
        }
        else
        {
            //IsSearchEnabled = false;
            IsSuggestionsVisible = false;
            ClientAddress = _savedClientAddress;
            Suggestions.Clear();
        }
    }

    public async Task LoadNotifiedByListAsync()
    {
        //using var httpClient = new HttpClient();
        //var url = $"{AppConfig.ApiBaseUrl}GuardSecurityNumber/GetNotifiedByList";

        //var response = await httpClient.GetAsync(url);
        //if (response.IsSuccessStatusCode)
        //{
        //    var result = await response.Content.ReadFromJsonAsync<List<string>>();
        //    if (result != null)
        //    {
        //        NotifiedByList.Clear();
        //        foreach (var item in result)
        //        {
        //            NotifiedByList.Add(item);
        //        }
        //    }
        //}

        var _notifyby = await _scanDataDbService.GetIrNotifiedByLocalList();
        NotifiedByList.Clear();
        foreach (var item in _notifyby)
        {
            NotifiedByList.Add(item.NotifiedBy);
        }
    }


    private void NotifiedByPicker_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (NotifiedByPicker.SelectedIndex >= 0)
        {
            var selectedText = NotifiedByPicker.SelectedItem as string;

            // Set selected text in Entry
            NotifiedByEntry.Text = selectedText;

            // Clear the Picker selection to hide it from Picker UI
            NotifiedByPicker.SelectedIndex = -1;
        }
    }




    public async Task<ClientSite> GetClientSiteByName(string name)
    {
        //using var httpClient = new HttpClient();

        //var url = $"{AppConfig.ApiBaseUrl}GuardSecurityNumber/GetClientSiteByName?name={Uri.EscapeDataString(name)}";

        //var response = await httpClient.GetAsync(url);
        //if (response.IsSuccessStatusCode)
        //{
        //    return await response.Content.ReadFromJsonAsync<ClientSite>();
        //}

        //return null;


        var clientSitesList = await _scanDataDbService.GetIrClientSitesLocalListByName(name);
        var clientSite = _mapper.Map<ClientSite>(clientSitesList);
        return clientSite;

    }



    private void ChkColourCodeAlert_CheckedChanged(object sender, CheckedChangedEventArgs e)
    {
        if (e.Value) // Checked
        {
            DropdownBorder.IsEnabled = true;
            SelectedColourLabel.BackgroundColor = Colors.Transparent; // Normal background
            if (ColourCodeList != null && ColourCodeList.Count > 0)
            {
                var defaultItem = ColourCodeList[0];
                SelectedColourLabel.Text = defaultItem.TemplateName;
                SelectedColourLabel.TextColor = Color.FromArgb(defaultItem.TextColor);
            }

        }
        else // Unchecked
        {
            DropdownBorder.IsEnabled = false;
            ColourCodeDropdown.IsVisible = false; // Hide dropdown if open
            SelectedColourLabel.Text = string.Empty; // Optionally clear selection

            SelectedColourLabel.BackgroundColor = Colors.LightGray;  // Disabled background color

            // Reset label to default text and default color
            if (ColourCodeList != null && ColourCodeList.Count > 0)
            {
                var defaultItem = ColourCodeList[0];
                SelectedColourLabel.Text = defaultItem.TemplateName;
                SelectedColourLabel.TextColor = Color.FromArgb(defaultItem.TextColor);
            }
        }
        // Automatically select "General" if available
        if (TemplateTypesList.Contains("General"))
        {
            templateTypesPicker.SelectedItem = "General";
            LoadTemplatesByType("General");
        }
    }
    private async void OnHomeClicked(object sender, EventArgs e)
    {
        var volumeButtonService = IPlatformApplication.Current.Services.GetService<IVolumeButtonService>();
        Application.Current.MainPage = new MainPage(volumeButtonService);
        //Application.Current.MainPage = new MainPage();
    }


    private async Task LoadFeedbackTemplates()
    {
        try
        {
            //var httpClient = new HttpClient();
            //var url = $"{AppConfig.ApiBaseUrl}GuardSecurityNumber/GetFeedbackTemplates";

            //var templates = await httpClient.GetFromJsonAsync<List<FeedbackTemplateViewModel>>(url);

            var templatesList = await _scanDataDbService.GetIrFeedbackTemplateLocalList();
            var templates = _mapper.Map<List<FeedbackTemplateViewModel>>(templatesList);

            if (templates != null)
            {
                _feedbackTemplates = templates;


                var colourCodes = _feedbackTemplates.Where(t => t.Type == 3)
                .OrderBy(t => t.TemplateName).ToList();



                // Add default/placeholder at the beginning
                colourCodes.Insert(0, new FeedbackTemplateViewModel
                {
                    TemplateName = "Select AS.3745 and AS4083 Template",
                    TextColor = "#000000",
                    BackgroundColour = "#FFFFFF"
                });

                ColourCodeList.Clear();
                foreach (var item in colourCodes)
                {
                    ColourCodeList.Add(item);
                }
                // Set default label text
                SelectedColourLabel.BackgroundColor = Colors.LightGray;  // Disabled background color
                SelectedColourLabel.Text = colourCodes[0].TemplateName;
                SelectedColourLabel.TextColor = Color.FromArgb(colourCodes[0].TextColor);
                //ColourCodeCollection.ItemsSource = ColourCodeList;


                var distinctTypes = templates
                .Where(t => !string.IsNullOrEmpty(t.FeedbackTypeName))
                .Select(t => t.FeedbackTypeName)
                .Distinct()
                .OrderBy(t => t)
                .ToList();

                // Add placeholder
                TemplateTypesList.Clear();
                //TemplateTypesList.Add("Select Template Type");
                foreach (var type in distinctTypes)
                    TemplateTypesList.Add(type);

                // Automatically select "General"
                if (TemplateTypesList.Contains("General"))
                {
                    templateTypesPicker.SelectedItem = "General";
                    LoadTemplatesByType("General");
                }

                // Set default for FilteredTemplatesList

            }
        }
        catch (Exception ex)
        {
            await Application.Current.MainPage.DisplayAlert("Error", $"Failed to load templates: {ex.Message}", "OK");
        }

    }

    private void LoadTemplatesByType(string type)
    {
        var filtered = _feedbackTemplates
            .Where(t => t.FeedbackTypeName == type)
            .OrderBy(t => t.TemplateName)
            .ToList();

        FilteredTemplatesList.Clear();

        // Add default placeholder template
        FilteredTemplatesList.Add(new FeedbackTemplateViewModel
        {
            TemplateId = 0,
            TemplateName = "Select Template"
        });

        foreach (var item in filtered)
            FilteredTemplatesList.Add(item);
    }


    private void OnTemplateSelected(object sender, EventArgs e)
    {
        if (templatesPicker.SelectedItem is FeedbackTemplateViewModel selectedTemplate &&
            selectedTemplate.TemplateId != 0)
        {
            // Do something with the selected template
        }
    }

    //private void OnColourCodeSelected(object sender, SelectionChangedEventArgs e)
    //{
    //    if (e.CurrentSelection.FirstOrDefault() is FeedbackTemplateViewModel selectedTemplate)
    //    {
    //        // Do something with selectedTemplate
    //        Console.WriteLine($"Selected: {selectedTemplate.TemplateName}");
    //    }
    //}


    private void ToggleDropdown()
    {
        if (!DropdownBorder.IsEnabled)
            return; // Ignore taps if disabled

        ColourCodeDropdown.IsVisible = !ColourCodeDropdown.IsVisible;
    }

    private void OnColourCodeSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is FeedbackTemplateViewModel selectedItem)
        {
            SelectedColourLabel.Text = selectedItem.TemplateName;
            SelectedColourLabel.TextColor = Color.FromArgb(selectedItem.TextColor);
            SelectedColourLabel.BackgroundColor = Color.FromArgb(selectedItem.BackgroundColour);
            ColourCodeDropdown.IsVisible = false;


            // Directly load templates by FeedbackTypeName


            // Automatically select "General" if available
            if (TemplateTypesList.Contains(selectedItem.FeedbackTypeName))
            {
                templateTypesPicker.SelectedItem = selectedItem.FeedbackTypeName;
                LoadTemplatesByType(selectedItem.FeedbackTypeName);
            }

            // Select the exact template in Templates dropdown
            var matchingTemplate = FilteredTemplatesList
                .FirstOrDefault(t => t.TemplateId == selectedItem.TemplateId);
            if (matchingTemplate != null)
            {
                templatesPicker.SelectedItem = matchingTemplate;

                // Optionally populate description
                descriptionEditor.Text = matchingTemplate.Text;
            }
        }
    }





    private void OnDropdownTapped(object sender, EventArgs e)
    {
        ToggleDropdown();
    }

    private async void OnSubmitClicked(object sender, EventArgs e)
    {
        try
        {

            // Retrieve stored values from SecureStorage
            var guardId = Preferences.Get("GuardId", "");
            var guardName = Preferences.Get("GuardName", "");
            var savedLicenseNumber = Preferences.Get("LicenseNumber", "");
            var clientSite = Preferences.Get("ClientSite", "");
            string gpsCoordinates = selectedGPS;
            var clientSiteId = Preferences.Get("SelectedClientSiteId", "");
            var userId = Preferences.Get("UserId", "");




            var clientType = Preferences.Get("ClientType", "");
            string clientTypeNew = Regex.Replace(clientType, @"\s*\(\d+\)$", "").Trim();


            if (ShowClientTypeAndSite)
            {
                // Validate dropdown selections
                if (SelectedClientType == null)
                {
                    await DisplayAlert("Validation Error", "Please select a client type.", "OK");
                    return;
                }

                if (SelectedClientSite == null)
                {
                    await DisplayAlert("Validation Error", "Please select a client site.", "OK");
                    return;
                }

                // Use selected values from dropdown if available, otherwise stored values
                clientSite = SelectedClientSite?.Name ?? clientSite;
                clientSiteId = SelectedClientSite?.Id.ToString() ?? clientSiteId;
                clientTypeNew = Regex.Replace(SelectedClientType?.Name ?? clientTypeNew, @"\s*\(\d+\)$", "").Trim();
            }


            // Validate required values before proceeding
            if (
                string.IsNullOrWhiteSpace(guardId) ||
                string.IsNullOrWhiteSpace(guardName) ||
                string.IsNullOrWhiteSpace(savedLicenseNumber) ||
                string.IsNullOrWhiteSpace(clientSite) ||
                string.IsNullOrWhiteSpace(clientTypeNew) ||
                string.IsNullOrWhiteSpace(userId) ||
                string.IsNullOrWhiteSpace(gpsCoordinates)


                )
            {
                await DisplayAlert("Missing Info", "Some required session values are missing. Please log in again or contact support.", "OK");
                return;
            }

            // 1. Check if at least one EventType is selected
            if (!(chkHrRelated.IsChecked ||
                  chkOhsMatters.IsChecked ||
                  chkSecurityBreach.IsChecked ||
                  chkEquipmentDamage.IsChecked ||
                  chkCctvRelated.IsChecked ||
                  chkEmergencyServices.IsChecked ||
                  chkColourCodeAlert.IsChecked ||
                  chkHealthRestraints.IsChecked ||
                  chkGeneralPatrol.IsChecked ||
                  chkAlarmActive.IsChecked ||
                  chkAlarmDisabled.IsChecked ||
                  chkClientOnsite.IsChecked ||
                  chkEquipmentCarried.IsChecked ||
                  chkOtherCategories.IsChecked))
            {
                await DisplayAlert("Validation Error", "Please select at least one event type.", "OK");
                return;
            }

            // 2. Validate Wand Scanned selection
            if (!(rbYes.IsChecked || rbNo.IsChecked))
            {
                await DisplayAlert("Validation Error", "Please select Does the BodyCamera, DashCAM, or other video footage part of this IR.", "OK");
                return;
            }

            // 3. Client Type check
            if (string.IsNullOrWhiteSpace(clientTypeNew))
            {
                await DisplayAlert("Validation Error", "Client Type is required.", "OK");
                return;
            }

            // 4. Client Site check
            if (string.IsNullOrWhiteSpace(clientSite))
            {
                await DisplayAlert("Validation Error", "Client Site is required.", "OK");
                return;
            }

            // 5. Guard Month or Year on Site check
            if (GuardMonthPicker.SelectedItem == null || string.IsNullOrWhiteSpace(GuardMonthPicker.SelectedItem.ToString()))
            {
                await DisplayAlert("Validation Error", "Guard months or years on site is required.", "OK");
                return;
            }

            if (string.IsNullOrWhiteSpace(descriptionEditor?.Text))
            {
                await DisplayAlert("Validation Error", "You cannot submit an IR without any Text or Information on the notes section.", "OK");
                return;
            }

            string DeviceType = "android";
#if IOS
    DeviceType = "ios";
#endif

            var url = $"{AppConfig.ApiBaseUrl}GuardSecurityNumber/ProcessIrSubmit?gps={gpsCoordinates}&UserId={userId}&IRguardId={guardId}&IRclientSiteId={clientSiteId}&RequestDeviceType={DeviceType}";

            var selectedColourCode = ColourCodeDropdown.SelectedItem as FeedbackTemplateViewModel;

            int? selectedColourCodeId = selectedColourCode?.TemplateId;

            DateTime reportDateTime = new DateTime();



            reportDateTime = new DateTime(
                reportDatePickerOffsite.Date.Year,
                reportDatePickerOffsite.Date.Month,
                reportDatePickerOffsite.Date.Day,
                reportTimePickerOffsite.Time.Hours,
                reportTimePickerOffsite.Time.Minutes,
                0
            );

            DateTime? incidentDateTime = enableDateTimeCheckBox?.IsChecked == true
                ? new DateTime(
                    incidentDatePicker.Date.Year,
                    incidentDatePicker.Date.Month,
                    incidentDatePicker.Date.Day,
                    incidentTimePicker.Time.Hours,
                    incidentTimePicker.Time.Minutes,
                    0)
                : (DateTime?)null;

            // Duration and Travel are read-only, derived fields on the web form; the PDF prints
            // whatever the client posts, so derive them here the same way before submitting.
            var jobTime = GetJobTime();
            var duration = CalculateDuration(incidentDateTime, reportDateTime);
            var travel = CalculateTravel(incidentDateTime, jobTime);


            if (_currentClientSite == null)
            {
                await DisplayAlert("Missing Info", "Client site information is missing. Please try again.", "OK");
                return;
            }

            var selectedGuardMonth = GuardMonthPicker.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(selectedGuardMonth))
            {
                await DisplayAlert("Validation Error", "Please select the guard's months or years on site.", "OK");
                return;
            }

            if (chkColourCodeAlert?.IsChecked == true && ColourCodeDropdown.SelectedItem == null)
            {
                await DisplayAlert("Validation Error", "Please select a Colour Code if 'COLOUR Code Alert' is checked.", "OK");
                return;
            }

            /* Position is required on every incident report, and the callsign too once the
               report is for a Patrol Car - the same two rules positionIsValid() and
               callSignIsValid() apply on the Register page, and that ProcessIrSubmit refuses
               a report for.

               Checked here, before the report is built, so it covers the offline save as well:
               that path serializes this same object and the sync posts it back unchanged, and
               ProcessIrSubmit deliberately skips these rules for synced records. Catching it
               now is the guard's only chance to fix it - hours later nobody can. */
            var isPatrolCar = Preferences.Get("IsPatrolCar", false);
            var officerPosition = Preferences.Get("SelectedPosition", "");
            var officerCallSign = isPatrolCar ? Preferences.Get("SelectedCallsign", "") : string.Empty;

            if (string.IsNullOrWhiteSpace(officerPosition))
            {
                await DisplayAlert("Validation Error",
                    "Please select \"position\". Log in again and choose your Position before submitting an IR.", "OK");
                return;
            }

            if (isPatrolCar && string.IsNullOrWhiteSpace(officerCallSign))
            {
                await DisplayAlert("Validation Error",
                    "Please select \"your callsign\" - it is required for a Patrol Car.", "OK");
                return;
            }

            /* A dispatched job carries the control room's job number and the time the job was
               given out. Both end up on the patrol report: the job number is Control Room Job
               No. and feeds OccurrenceNo and the serial number, the job time is Desp. Time,
               and Resp. Time is derived from it. Left blank they stay blank - the report is
               written up hours later and nobody can reconstruct when the job went out.

               Required only when the report is BOTH a Patrol Car one and a response to an
               alarm or emergency, which is what "dispatched" means here. The Register page
               asks for the job number on any Patrol Car report (jobNumberIsValid), but a
               patrol car also writes up self-initiated reports - a routine patrol, a report
               to CWS - that no one dispatched and that have neither number nor time. Of the
               33 November reports with no dispatch time, the only three with no job number
               were exactly those: no alarm, notified by "No One (Myself)" or "Patrolling
               Guard". Requiring it of them would block a report that is already correct.

               The job time is not required on the Register page at all. It is here because
               the two forms differ: the web field is an empty <input type="time"> that shows
               it is unanswered, while a TimePicker always shows a time, so without the
               checkbox beside it "left alone" and "answered" look identical to the guard. */
            var isAlarmOrEmergency = (chkAlarmActive?.IsChecked ?? false)
                || (chkAlarmDisabled?.IsChecked ?? false)
                || (chkEmergencyServices?.IsChecked ?? false);
            var isDispatchedJob = isPatrolCar && isAlarmOrEmergency;

            var jobNumber = JobNumberEntry?.Text ?? string.Empty;

            if (isDispatchedJob && string.IsNullOrWhiteSpace(jobNumber))
            {
                await DisplayAlert("Validation Error",
                    "Please fill \"job number\" (J:) - it is required for an alarm or emergency response.", "OK");
                return;
            }

            if (isDispatchedJob && string.IsNullOrWhiteSpace(jobTime))
            {
                await DisplayAlert("Validation Error",
                    "Please set the dispatch time (T:) - tick the box beside it and choose the time the job was given to you.",
                    "OK");
                return;
            }

            if (uploadedServerFileNames == null || uploadedServerFileNames.Count == 0)
            {
                bool confirm = await DisplayAlert(
                    "No Attachments",
                    "Are you sure you want to submit this IR without a photo to support your claim or observations?",
                    "Yes", "No");

                if (!confirm)
                    return; // Stop submission
            }


            LoadingOverlay.IsVisible = true; // Show loader
            var selectedNotifiedBy = NotifiedByEntry.Text;

            string clientArea = null;

            if (areaPicker != null &&
                areaPicker.ItemsSource is IEnumerable<AreaItem> source &&
                source.Any() &&
                areaPicker.SelectedItem is AreaItem selectedArea &&
                !string.IsNullOrWhiteSpace(selectedArea.Value) &&
                !selectedArea.Value.Equals("Select", StringComparison.OrdinalIgnoreCase))
            {
                clientArea = selectedArea.Value;
            }


            var Report = new IncidentRequest
            {
                ReportReference = IrSession.ReportReference,

                EventType = new EventType
                {
                    HrRelated = chkHrRelated?.IsChecked ?? false,
                    OhsMatters = chkOhsMatters?.IsChecked ?? false,
                    SecurtyBreach = chkSecurityBreach?.IsChecked ?? false,
                    EquipmentDamage = chkEquipmentDamage?.IsChecked ?? false,
                    Thermal = chkCctvRelated?.IsChecked ?? false,
                    Emergency = chkEmergencyServices?.IsChecked ?? false,
                    SiteColour = chkColourCodeAlert?.IsChecked ?? false,
                    HealthDepart = chkHealthRestraints?.IsChecked ?? false,
                    GeneralSecurity = chkGeneralPatrol?.IsChecked ?? false,
                    AlarmActive = chkAlarmActive?.IsChecked ?? false,
                    AlarmDisabled = chkAlarmDisabled?.IsChecked ?? false,
                    AuthorisedPerson = chkClientOnsite?.IsChecked ?? false,
                    Equipment = chkEquipmentCarried?.IsChecked ?? false,
                    Other = chkOtherCategories?.IsChecked ?? false
                },
                SiteColourCode = selectedColourCode?.Text ?? string.Empty,
                SiteColourCodeId = selectedColourCode?.TemplateId,
                WandScannedYes3a = false,
                WandScannedYes3b = false,
                WandScannedNo = true,
                BodyCameraYes = rbYes?.IsChecked ?? false,
                BodyCameraNo = rbNo?.IsChecked ?? false,
                Officer = new Officer
                {
                    FirstName = string.Empty,
                    LastName = string.Empty,
                    Gender = string.Empty,
                    Phone = string.Empty,
                    Position = officerPosition,
                    Email = "username@example.com",
                    LicenseNumber = string.Empty,
                    LicenseState = string.Empty,
                    CallSign = officerCallSign,
                    GuardMonth = selectedGuardMonth,
                    NotifiedBy = selectedNotifiedBy,
                    Billing = string.Empty,
                },
                IsPositionPatrolCar = isPatrolCar,
                DateLocation = new DateLocation
                {

                    IncidentDate = incidentDateTime,
                    //IncidentDate = new DateTime(
                    //    incidentDatePicker.Date.Year,
                    //    incidentDatePicker.Date.Month,
                    //    incidentDatePicker.Date.Day,
                    //    incidentTimePicker.Time.Hours,
                    //    incidentTimePicker.Time.Minutes,
                    //    0
                    //),
                    ReportDate = reportDateTime,
                    ReimbursementNo = reimbursementNoCheckBox?.IsChecked ?? false,
                    ReimbursementYes = reimbursementYesCheckBox?.IsChecked ?? false,
                    JobNumber = jobNumber,
                    JobTime = jobTime,
                    Duration = duration,
                    Travel = travel,
                    PatrolExternal = PatrolExternalCheckBox?.IsChecked ?? false,
                    PatrolInternal = PatrolInternalCheckBox?.IsChecked ?? false,
                    ClientType = clientTypeNew ?? string.Empty,
                    ClientSite = clientSite ?? string.Empty,
                    ClientArea = clientArea,
                    //ShowIncidentLocationAddress = incidentLocationCheckBox?.IsChecked ?? false,
                    ShowIncidentLocationAddress = rbIncidentAddress?.IsChecked ?? false,
                    IsClientSiteLocationAddress = rbClientAddress?.IsChecked ?? false,
                    IsUnknownGpsLocationAddress = rbUnknownAddress?.IsChecked ?? false,
                    ClientAddress = clientAddressEntry?.Text ?? string.Empty,
                    State = _currentClientSite.State ?? string.Empty,
                    ClientStatus = _currentClientSite?.Status ?? 0,
                    //ClientSiteLiveGps = _currentClientSite.Gps ?? string.Empty,
                    ClientSiteLiveGps = selectedGPS ?? string.Empty,
                },
                LinkedSerialNos = null,
                Feedback = descriptionEditor?.Text ?? string.Empty,
                AiDec = aiDeclarationEditor?.Text ?? string.Empty,
                ReportedBy = supervisorEntry?.Text ?? string.Empty,
                FeedbackType = _selectedTemplate?.Type ?? 0,
                FeedbackTemplates = _selectedTemplate?.TemplateId ?? 0,
                PSPFName = "[SEC=UNOFFICIAL]",
                ReportCreatedLocalTimeZone = new ReportCreatedLocalTimeZone()
                {
                    CreatedOnDateTimeLocal = TimeZoneHelper.GetCurrentTimeZoneCurrentTime(),
                    CreatedOnDateTimeLocalWithOffset = TimeZoneHelper.GetCurrentTimeZoneCurrentTimeWithOffset(),
                    CreatedOnDateTimeZone = TimeZoneHelper.GetCurrentTimeZone(),
                    CreatedOnDateTimeZoneShort = TimeZoneHelper.GetCurrentTimeZoneShortName(),
                    CreatedOnDateTimeUtcOffsetMinute = TimeZoneHelper.GetCurrentTimeZoneOffsetMinute()
                }
            };



            Report.Attachments = uploadedServerFileNames;
            //var report = new IncidentRequest
            //{
            //    EventType = new EventType
            //    {
            //        HrRelated = true
            //    },
            //    SiteColourCodeId = 1,
            //    WandScannedYes3a = true,
            //    WandScannedYes3b = true,
            //    WandScannedNo = true,
            //    BodyCameraYes = true,
            //    BodyCameraNo = false,
            //    Officer = new Officer
            //    {
            //        FirstName = "Dileep",
            //        LastName = "Seb",
            //        Gender = "Male",
            //        Position = "SG01",
            //        GuardMonth = "Apri"  
            //    },
            //    DateLocation = new DateLocation
            //    {
            //        JobNumber = "1234",
            //        ClientSite = "ABC Corp",    
            //        ClientType = "Construction" 
            //    },
            //    ReportedBy = "Supervisor Name",
            //};


            // Send the object as JSON and get the response as a strongly-typed list
            ProcessIrResponse result;

            bool IsTestMode = false; // Set to false for real API call



            if (IsTestMode)
            {
                //  Step 1: Create a fake API response object
                result = new ProcessIrResponse
                {
                    Success = true,
                    FileName = "TestReport_12345.pdf",
                    Domin = "TestDomain",
                    Errors = new List<ProcessIrError>()
                };

                // Step 2: Simulate saving the current form data
                IRPreferenceHelper.Save(Report);

                // Step 3: Construct a fake download URL
                var staticBaseUrl = "https://cws-ir.com/Pdf/ToDropbox/";
                var fullDownloadUrl = $"{staticBaseUrl}{Uri.EscapeDataString(result.FileName)}";

                // Step 4: Simulate page navigation
                Application.Current.MainPage = new NavigationPage(new DownloadIr(fullDownloadUrl, result.Domin, false));

                // Step 5: Notify user
                await DisplayAlert("Test Mode", "Form data saved locally ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â no API call made.", "OK");
            }
            else if (!App.IsOnline)
            {
                IRPreferenceHelper.Save(Report);
                try
                {
                    var options = new JsonSerializerOptions
                    {
                        WriteIndented = false,
                        IncludeFields = true
                    };

                    // Optional: clear attachments to save space
                    Report.Attachments = null;

                    string json = JsonSerializer.Serialize(Report, options);
                    irOfflineCache _irOfflineCache = new irOfflineCache()
                    {
                        IrId = Report.ReportReference, // reportReference,
                        IncidentRequest = json,
                        EventDateTimeLocal = TimeZoneHelper.GetCurrentTimeZoneCurrentTime(),
                        EventDateTimeLocalWithOffset = TimeZoneHelper.GetCurrentTimeZoneCurrentTimeWithOffset(),
                        EventDateTimeZone = TimeZoneHelper.GetCurrentTimeZone(),
                        EventDateTimeZoneShort = TimeZoneHelper.GetCurrentTimeZoneShortName(),
                        EventDateTimeUtcOffsetMinute = TimeZoneHelper.GetCurrentTimeZoneOffsetMinute(),
                        IsSynced = false,
                        guardId = Convert.ToInt32(guardId),
                        clientsiteId = Convert.ToInt32(clientSiteId),
                        userId = Convert.ToInt32(userId),
                        gps = gpsCoordinates ?? "",
                        DeviceId = deviceid,
                        DeviceName = devicename,
                    };

                    await _scanDataDbService.SaveIrReportToLocalCache(_irOfflineCache);


                    //await DisplayAlert(title: "Offline Mode", message: "Form data saved locally and will be uploaded when online.","Ok");
                    //var volumeButtonService = IPlatformApplication.Current.Services.GetService<IVolumeButtonService>();
                    //Application.Current.MainPage = new MainPage(volumeButtonService);

                    Application.Current.MainPage = new NavigationPage(new DownloadIr("", "", true));

                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex.ToString());
                    await DisplayAlert("Error", $"Failed to save report locally in offline mode:\n{ex.Message}", "OK");
                }

            }
            else
            {
                // Real API call
                using var httpClient = new HttpClient();
                var response = await httpClient.PostAsJsonAsync(url, Report);

                result = await response.Content.ReadFromJsonAsync<ProcessIrResponse>();

                if (!string.IsNullOrEmpty(result?.FileName))
                {
                    IRPreferenceHelper.Save(Report);
                    var staticBaseUrl = "https://cws-ir.com/Pdf/ToDropbox/";
                    var fullDownloadUrl = $"{staticBaseUrl}{Uri.EscapeDataString(result.FileName)}";

                    Application.Current.MainPage = new NavigationPage(new DownloadIr(fullDownloadUrl, (result?.Domin), false));
                }
                else
                {
                    var errorMessages = string.Join("\n", result?.Errors?.Select(e => $"{e.Code}: {e.Message}") ?? new[] { "Unknown error" });
                    await DisplayAlert("Error", $"Failed to generate report:\n{errorMessages}", "OK");

                }

            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Exception", ex.Message, "OK");
        }
        finally
        {
            LoadingOverlay.IsVisible = false;
        }
    }

    public void Reload(IncidentRequest request = null)
    {
        BindingContext = new WebIncidentReport(request);
    }


    private void OnTemplateTypeChanged(object sender, EventArgs e)
    {
        _selectedFeedbackType = templateTypesPicker.SelectedItem as string;

        if (!string.IsNullOrEmpty(_selectedFeedbackType) && _selectedFeedbackType != "Select Template Type")
        {
            var matchingTemplates = _feedbackTemplates
                .Where(t => t.FeedbackTypeName == _selectedFeedbackType)
                .OrderBy(t => t.TemplateName)
                .ToList();

            FilteredTemplatesList.Clear();
            foreach (var template in matchingTemplates)
                FilteredTemplatesList.Add(template);
        }
        else
        {
            FilteredTemplatesList.Clear();
            _selectedFeedbackType = null; // reset
        }
    }


    private void OnPatrolExternalCheckedChanged(object sender, CheckedChangedEventArgs e)
    {
        if (e.Value)
        {
            // Uncheck the other one
            PatrolInternalCheckBox.CheckedChanged -= OnPatrolInternalCheckedChanged;
            PatrolInternalCheckBox.IsChecked = false;
            PatrolInternalCheckBox.CheckedChanged += OnPatrolInternalCheckedChanged;
        }
    }

    private void OnPatrolInternalCheckedChanged(object sender, CheckedChangedEventArgs e)
    {
        if (e.Value)
        {
            // Uncheck the other one
            PatrolExternalCheckBox.CheckedChanged -= OnPatrolExternalCheckedChanged;
            PatrolExternalCheckBox.IsChecked = false;
            PatrolExternalCheckBox.CheckedChanged += OnPatrolExternalCheckedChanged;
        }
    }


    private void OnReimbursementNoCheckedChanged(object sender, CheckedChangedEventArgs e)
    {
        if (e.Value)
        {
            // Uncheck YES when NO is checked
            reimbursementYesCheckBox.CheckedChanged -= OnReimbursementYesCheckedChanged;
            reimbursementYesCheckBox.IsChecked = false;
            reimbursementYesCheckBox.CheckedChanged += OnReimbursementYesCheckedChanged;
        }
    }

    private void OnReimbursementYesCheckedChanged(object sender, CheckedChangedEventArgs e)
    {
        if (e.Value)
        {
            // Uncheck NO when YES is checked
            reimbursementNoCheckBox.CheckedChanged -= OnReimbursementNoCheckedChanged;
            reimbursementNoCheckBox.IsChecked = false;
            reimbursementNoCheckBox.CheckedChanged += OnReimbursementNoCheckedChanged;
        }
    }



    private void templatesPicker_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (templatesPicker.SelectedItem is FeedbackTemplateViewModel selectedTemplate &&
            selectedTemplate.TemplateId != 0)
        {
            _selectedTemplate = selectedTemplate;
            descriptionEditor.Text = selectedTemplate.Text;
        }
        else
        {
            _selectedTemplate = null;
            descriptionEditor.Text = string.Empty;
        }
    }


    private void OnClientAddressTextChanged(object sender, TextChangedEventArgs e)
    {

        ClientAddress = e.NewTextValue;

    }

    private void OnSuggestionSelected(object sender, SelectionChangedEventArgs e)
    {

        if (
            e.CurrentSelection.FirstOrDefault() is string selectedAddress)
        {
            ClientAddress = selectedAddress;
            IsSuggestionsVisible = false;
            Suggestions.Clear(); // 
                                 // Force Entry to show from the beginning
            Device.BeginInvokeOnMainThread(() =>
            {
                clientAddressEntry.CursorPosition = 0;
                clientAddressEntry.SelectionLength = 0;
            });

        }

        ((CollectionView)sender).SelectedItem = null;
    }
    //private void OnIncidentLocationCheckBoxChanged(object sender, CheckedChangedEventArgs e)
    //{

    //    if (e.Value) // Checkbox is checked
    //    {
    //        _savedClientAddress = ClientAddress;
    //        ClientAddress = string.Empty;
    //        // vm.IsSuggestionsVisible = true;
    //        IsSearchEnabled = true;
    //    }
    //    else // Checkbox is unchecked
    //    {
    //        IsSearchEnabled = false;
    //        IsSuggestionsVisible = false;
    //        ClientAddress = _savedClientAddress;
    //        Suggestions.Clear();
    //    }

    //}


    private async void OnAddressCheckChanged(object sender, CheckedChangedEventArgs e)
    {
        if (!e.Value)
            return; // Only handle when checked

        var radio = sender as RadioButton;

        if (radio == null)
            return;

        int selectedValue = Convert.ToInt32(radio.Value);

        switch (selectedValue)
        {
            case 0: // Client Address
                IsSearchEnabled = false;
                IsSuggestionsVisible = false;
                ClientAddress = _savedClientAddress;
                selectedGPS = _currentClientSite.Gps;
                Suggestions.Clear();
                clientAddressEntry.Text = _savedClientAddress;
                clientAddressEntry.BackgroundColor = Colors.White;
                break;

            case 1: // Incident Location
                _savedClientAddress = ClientAddress;
                ClientAddress = string.Empty;
                IsSearchEnabled = true;
                selectedGPS = Preferences.Get("GpsCoordinates", "");
                clientAddressEntry.BackgroundColor = Colors.White;
                break;

            case 2: // Unknown (Use GPS)
                IsSearchEnabled = false;
                IsSuggestionsVisible = false;
                ClientAddress = "Unknown, GPS used instead";
                Suggestions.Clear();
                await GetCurrentGpsLocation();
                clientAddressEntry.Text = "Unknown, GPS used instead";
                clientAddressEntry.BackgroundColor = Colors.Gray;
                break;
        }
    }


    private async Task GetCurrentGpsLocation()
    {
        

        string gpsCoordinates = "";
        var _hasGpsLocationPermission = await PermissionService.CheckIfHasLocationPermission();
        if (_hasGpsLocationPermission)
        {
            var _gpsLocation = await PermissionService.CheckAndGetGpsLocationAsync();
            gpsCoordinates = _gpsLocation;
        }
        else
        {
            var _gpsLocation = await PermissionService.CheckAndGetGpsLocationAsync();
            if (string.IsNullOrEmpty(_gpsLocation))
                return;
            else
                gpsCoordinates = _gpsLocation;
        }

        string savedgps = Preferences.Get("GpsCoordinates", "");
        selectedGPS = gpsCoordinates;

        return;

        //string savedgps = Preferences.Get("GpsCoordinates", "");
        //selectedGPS = savedgps;

        //var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
        //if (status != PermissionStatus.Granted)
        //{
        //    // Inform the user why the permission is needed
        //    bool answer = await DisplayAlert("Permission Required", "This app needs your location to continue. Please allow location access.", "OK", "Cancel");

        //    if (!answer)
        //    {
        //        //Location permission denied by user.";
        //        return;
        //    }

        //    status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
        //}

        //if (status != PermissionStatus.Granted)
        //{
        //    if (AppConfig.ApiBaseUrl.Contains("test") || AppConfig.ApiBaseUrl.Contains("localhost") || AppConfig.ApiBaseUrl.Contains("192.168.1."))
        //    {
        //        Preferences.Set("GpsCoordinates", "40.748440,-73.984559");

        //    }
        //    return;
        //}


        //string currentgps = "";

        //var location = await Geolocation.GetLocationAsync(new GeolocationRequest
        //{
        //    DesiredAccuracy = GeolocationAccuracy.Medium,
        //    Timeout = TimeSpan.FromSeconds(10)
        //});

        //if (location != null)
        //{
        //    currentgps = location.Latitude.ToString() + ',' + location.Longitude.ToString();
        //}
        //else
        //{
        //    currentgps = savedgps;
        //}
        //selectedGPS = currentgps;

        //return;
    }


    public class ProcessIrResponse
    {
        public bool Success { get; set; }
        public string FileName { get; set; }
        public string Domin { get; set; }
        public List<ProcessIrError> Errors { get; set; }
    }

    public class ProcessIrError
    {
        public int Code { get; set; }
        public string Message { get; set; }
    }

    public class ClientSite
    {
        public int Id { get; set; }
        public int TypeId { get; set; }
        public string Name { get; set; }
        public string Address { get; set; }
        public string State { get; set; }
        public string Gps { get; set; }
        public string Billing { get; set; }
        public int Status { get; set; }
        public DateTime? StatusDate { get; set; }
        public string SiteEmail { get; set; }
        public string LandLine { get; set; }
        public string DuressEmail { get; set; }
        public string DuressSms { get; set; }
        public bool UploadGuardLog { get; set; }
        public bool UploadFusionLog { get; set; }
        public string GuardLogEmailTo { get; set; }
        public bool DataCollectionEnabled { get; set; }
        public bool IsActive { get; set; }
        public bool IsDosDontList { get; set; }
        public bool MobAppShowClientTypeandSite { get; set; }
    }
    public class FeedbackTemplateViewModel
    {
        public int TemplateId { get; set; }
        public string TemplateName { get; set; }
        public string Text { get; set; }
        public int? Type { get; set; }
        public string FeedbackTypeName { get; set; }
        public string BackgroundColour { get; set; }
        public string TextColor { get; set; }
        public int DeleteStatus { get; set; }
        public bool SendtoRC { get; set; }
    }

    //private async void OnUploadAttachmentClicked(object sender, EventArgs e)
    //{
    //    try
    //    {
    //        var results = await FilePicker.PickMultipleAsync();

    //        if (results == null)
    //            return;

    //        var filesToSave = results
    //            .Where(f => allowedExtensions.Contains(Path.GetExtension(f.FileName).ToLower()))
    //            .ToList();

    //        if (!filesToSave.Any())
    //        {
    //            await DisplayAlert("No Valid Files", "Please select supported file types.", "OK");
    //            return;
    //        }

    //        foreach (var file in filesToSave)
    //        {
    //            var stream = await file.OpenReadAsync();
    //            var localFilePath = Path.Combine(FileSystem.CacheDirectory, file.FileName);

    //            // Save to local cache
    //            using (var fileStream = File.Create(localFilePath))
    //            {
    //                await stream.CopyToAsync(fileStream);
    //            }
    //            string reportReference = IrSession.ReportReference;
    //            // Upload to server and get uploaded filename
    //            var uploadedFileName = await UploadFileToServer(localFilePath, reportReference);

    //            if (!string.IsNullOrWhiteSpace(uploadedFileName) && !UploadedFiles.Contains(uploadedFileName))
    //            {
    //                UploadedFiles.Add(uploadedFileName); // Display to UI
    //                uploadedServerFileNames.Add(uploadedFileName); // For sending in report
    //            }
    //        }

    //        uploadDisplaySection.IsVisible = UploadedFiles.Any();
    //    }
    //    catch (Exception ex)
    //    {
    //        await DisplayAlert("Error", $"File selection failed: {ex.Message}", "OK");
    //    }
    //}


    private async void OnUploadAttachmentClicked(object sender, EventArgs e)
    {
        FileTypeSelectorPopUp.IsVisible = true;
    }

    private async void OnRemoveFileClicked(object sender, EventArgs e)
    {
        string fileName = null;

        // Handle TapGestureRecognizer (sender is Image, no CommandParameter directly)
        if (sender is Image image && image.BindingContext is string fileNameFromBinding)
        {
            fileName = fileNameFromBinding;
        }
        // Handle legacy ImageButton (sender is ImageButton with CommandParameter)
        else if (sender is ImageButton button && button.CommandParameter is string fileNameFromButton)
        {
            fileName = fileNameFromButton;
        }

        if (!string.IsNullOrEmpty(fileName))
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                UploadedFiles.Remove(fileName);
                uploadDisplaySection.IsVisible = UploadedFiles.Any();
            });

            uploadedServerFileNames.Remove(fileName);

            // Remove from offline if any
            string reportReference = IrSession.ReportReference;
            var filelocalcachepath = await _scanDataDbService.DeleteIrOfflineFile(reportReference, fileName);
            if (filelocalcachepath != null && filelocalcachepath != "")
            {
                if (File.Exists(filelocalcachepath))
                    File.Delete(filelocalcachepath);
            }
        }
    }



    private async Task<string> UploadFileToServer(string localFilePath, string reportReference)
    {
        var fileName = Path.GetFileName(localFilePath);
        var httpClient = new HttpClient();

        using var fileStream = File.OpenRead(localFilePath);
        using var content = new MultipartFormDataContent();
        var fileContent = new StreamContent(fileStream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        content.Add(fileContent, "file", fileName);

        // Attach reportReference to the URL
        var uploadUrl = $"{AppConfig.ApiBaseUrl}GuardSecurityNumber/UploadFile?reportReference={reportReference}";

        var response = await httpClient.PostAsync(uploadUrl, content);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var result = await response.Content.ReadFromJsonAsync<FileUploadResponse>();
        return result?.FileName;
    }


    public class FileUploadResponse
    {
        public string FileName { get; set; }
    }


    private void OnEnableDateTimeCheckBoxChanged(object sender, CheckedChangedEventArgs e)
    {
        bool isEnabled = e.Value;

        dateTimePickerLayout.IsVisible = isEnabled;
        disabledDateTimeLabel.IsVisible = !isEnabled;
    }

    private async Task LoadClientAreas(int clientSiteId)
    {
        try
        {
            //using var httpClient = new HttpClient();
            //var url = $"{AppConfig.ApiBaseUrl}GuardSecurityNumber/areas?clientSiteId={clientSiteId}";
            //var response = await httpClient.GetAsync(url);

            //if (response.IsSuccessStatusCode)
            //{
            //    var json = await response.Content.ReadAsStringAsync();

            //    var options = new JsonSerializerOptions
            //    {
            //        PropertyNameCaseInsensitive = true
            //    };

            //    var areaItems = JsonSerializer.Deserialize<List<AreaItem>>(json, options);

            //    if (areaItems != null)
            //    {
            //        // Remove empty-value items
            //        var actualItems = areaItems
            //            .Where(x => !string.IsNullOrWhiteSpace(x.Value))
            //            .ToList();

            //        if (actualItems.Any())
            //        {
            //            // Add "Select" as first item manually
            //            actualItems.Insert(0, new AreaItem
            //            {
            //                Text = "Select",
            //                Value = "",
            //                Selected = true
            //            });

            //            areaPicker.ItemsSource = actualItems;
            //            areaPicker.ItemDisplayBinding = new Binding("Text");
            //            areaPicker.SelectedIndex = 0;
            //        }
            //        // else: do NOT bind the picker at all
            //    }
            //}
            //else
            //{
            //    await DisplayAlert("Error", "Unable to load area list from server.", "OK");
            //}

            var clientAreas = await _scanDataDbService.GetIrAreasLocalList(clientSiteId);

            var areaItems = _mapper.Map<List<AreaItem>>(clientAreas);

            if (areaItems != null)
            {
                // Remove empty-value items
                var actualItems = areaItems
                    .Where(x => !string.IsNullOrWhiteSpace(x.Value))
                    .ToList();

                if (actualItems.Any())
                {
                    // Add "Select" as first item manually
                    actualItems.Insert(0, new AreaItem
                    {
                        Text = "Select",
                        Value = "",
                        Selected = true
                    });

                    areaPicker.ItemsSource = actualItems;
                    areaPicker.ItemDisplayBinding = new Binding("Text");
                    areaPicker.SelectedIndex = 0;
                }
                // else: do NOT bind the picker at all
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Error", $"Exception loading area list: {ex.Message}", "OK");
        }
    }

    private async Task<(int guardId, int clientSiteId, int userId)> GetSecureStorageValues()
    {
        int.TryParse(Preferences.Get("GuardId", "0"), out int guardId);
        int.TryParse(Preferences.Get("SelectedClientSiteId", "0"), out int clientSiteId);
        int.TryParse(Preferences.Get("UserId", "0"), out int userId);

        if (guardId <= 0)
        {
            await DisplayAlert("Error", "Guard ID not found. Please validate the License Number first.", "OK");
            return (-1, -1, -1);
        }
        if (clientSiteId <= 0)
        {
            await DisplayAlert("Validation Error", "Please select a valid Client Site.", "OK");
            return (-1, -1, -1);
        }
        if (userId <= 0)
        {
            await DisplayAlert("Validation Error", "User ID is invalid. Please log in again.", "OK");
            return (-1, -1, -1);
        }

        return (guardId, clientSiteId, userId);
    }

    public class AreaDto
    {
        public string Text { get; set; }
        public string Value { get; set; }
        public bool Selected { get; set; }
    }

    public class AreaItem
    {
        public string Text { get; set; }
        public string Value { get; set; }
        public bool Selected { get; set; }
    }

    private void OnClosePopupClicked(object sender, EventArgs e)
    {
        FileTypeSelectorPopUp.IsVisible = false;
    }



    private async void OnAttachDocumentClicked(object sender, EventArgs e)
    {
        try
        {
            // For iOS iCloud Drive, we don't specify file types to avoid disabling files
            // Instead, we filter client-side after selection
            var results = await FilePicker.Default.PickMultipleAsync();

            if (results == null) return;

            var filesToSave = results
                .Where(f => allAllowedExtensions.Contains(Path.GetExtension(f.FileName).ToLower().Replace(".", "")))
                .ToList();

            if (!filesToSave.Any())
            {
                await DisplayAlert("No Valid Files", "Please select supported file types: " + string.Join(", ", allAllowedExtensions), "OK");
                return;
            }

            await UpdateProgressBarAsync(true, 0);

            int totalFiles = filesToSave.Count;
            int uploadedCount = 0;
            List<string> uploadedfilesList = new List<string>();
            foreach (var file in filesToSave)
            {
                if (!allAllowedExtensions.Contains(Path.GetExtension(file.FileName).ToLower().Replace(".", "")))
                {
                    continue; // Skip unsupported file types
                }
                string reportReference = IrSession.ReportReference;
                var uploadedFileName = await ReadFileToUploadAsync(file, reportReference);
                uploadedfilesList.Add(uploadedFileName);

                uploadedCount++;
                await UpdateProgressBarAsync(true, ((double)uploadedCount / totalFiles));
            }

            await UpdateProgressBarAsync(false);

            // Show uploaded list
            uploadDisplaySection.IsVisible = UploadedFiles.Any();
            if (uploadedfilesList.Any())
                await DisplayAlert("Success", string.Join(Environment.NewLine, uploadedfilesList), "OK");
            FileTypeSelectorPopUp.IsVisible = false;
        }
        catch (Exception ex)
        {
            await UpdateProgressBarAsync(false);
            await DisplayAlert("Error", $"File selection failed: {ex.Message}", "OK");
        }
    }

    private async void OnAttachImageClicked(object sender, EventArgs e)
    {
        try
        {
            var results = await MediaPicker.PickPhotoAsync(new MediaPickerOptions { Title = "Select Image File" });
            if (results != null && !string.IsNullOrEmpty(results.FileName))
            {
                var extension = Path.GetExtension(results.FileName).ToLowerInvariant();
                if (!imageAllowedExtensions.Contains(extension))
                {
                    await DisplayAlert("Invalid File", $"File '{results.FileName}' is not a supported image type.", "OK");
                    return; // Exit if file is not valid
                }

                string reportReference = IrSession.ReportReference;
                var uploadedFileName = await ReadFileToUploadAsync(results, reportReference);
                await DisplayAlert("Success", uploadedFileName, "OK");
                FileTypeSelectorPopUp.IsVisible = false;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.ToString());
            await DisplayAlert("Error", $"Image picking failed: {ex.Message}", "OK");
        }
    }

    private async void OnAttachVideoClicked(object sender, EventArgs e)
    {
        var results = await MediaPicker.PickVideoAsync(new MediaPickerOptions { Title = "Select Video File" });
        if (results != null && !string.IsNullOrEmpty(results.FileName))
        {
            var extension = Path.GetExtension(results.FileName).ToLowerInvariant();
            if (!videoAllowedExtensions.Contains(extension))
            {
                await DisplayAlert("Invalid File", $"File '{results.FileName}' is not a supported video type.", "OK");
                return; // Exit if file is not valid
            }

            string reportReference = IrSession.ReportReference;
            var uploadedFileName = await ReadFileToUploadAsync(results, reportReference);
            await DisplayAlert("Success", uploadedFileName, "OK");
            FileTypeSelectorPopUp.IsVisible = false;
        }
    }

    private async Task<string> ReadFileToUploadAsync(FileResult file, string reportReference)
    {

        var safeFileName = Path.GetFileName(file.FileName);
        Directory.CreateDirectory(onlinelocalFilePath); // Safe even if exists
        var localFilePath = Path.Combine(onlinelocalFilePath, safeFileName);
        await using var sourceStream = await file.OpenReadAsync();
        await using var destinationStream = File.Create(localFilePath);
        await sourceStream.CopyToAsync(destinationStream);
        sourceStream.Dispose();
        destinationStream.Dispose();

        if (App.IsOnline)
        {
            var uploadedFileName = await UploadFileToServer(localFilePath, reportReference);
            if (!string.IsNullOrWhiteSpace(uploadedFileName) && !UploadedFiles.Contains(uploadedFileName))
            {
                await AddtoUploadedListAsync(uploadedFileName);
                uploadedServerFileNames.Add(uploadedFileName);
                try
                {
                    File.Delete(localFilePath);
                }
                catch (Exception)
                {

                }
            }
            return $"File {safeFileName} uploaded successfully";
        }
        else
        {
            Directory.CreateDirectory(offlinelocalFilePath); // Safe even if exists
            var offlinelocalFile = Path.Combine(offlinelocalFilePath, file.FileName);
            await using var offlinestream = await file.OpenReadAsync();
            await using var offlineFilestream = File.Create(offlinelocalFile);
            await offlinestream.CopyToAsync(offlineFilestream);

            var (guardId, clientSiteId, userId) = await GetSecureStorageValues();
            string gpsCoordinates = Preferences.Get("GpsCoordinates", "");
            // Store in local list to upload later
            var _fileName = Path.GetFileName(file.FileName);
            irOfflineFilesAttachmentsCache _irOfflineFilesAttachmentsCache = new irOfflineFilesAttachmentsCache()
            {
                IrId = reportReference,
                FileNameActual = _fileName,
                FileNameCache = _fileName,
                FileNameWithPathCache = offlinelocalFile,
                EventDateTimeLocal = TimeZoneHelper.GetCurrentTimeZoneCurrentTime(),
                EventDateTimeLocalWithOffset = TimeZoneHelper.GetCurrentTimeZoneCurrentTimeWithOffset(),
                EventDateTimeZone = TimeZoneHelper.GetCurrentTimeZone(),
                EventDateTimeZoneShort = TimeZoneHelper.GetCurrentTimeZoneShortName(),
                EventDateTimeUtcOffsetMinute = TimeZoneHelper.GetCurrentTimeZoneOffsetMinute(),
                IsSynced = false,
                guardId = guardId,
                clientsiteId = clientSiteId,
                userId = userId,
                gps = gpsCoordinates ?? "",
                DeviceId = deviceid,
                DeviceName = devicename,
            };

            await _scanDataDbService.SaveIrReportAttachmentsToLocalCache(_irOfflineFilesAttachmentsCache);

            if (!string.IsNullOrWhiteSpace(_fileName) && !UploadedFiles.Contains(_fileName))
            {
                await AddtoUploadedListAsync(_fileName);
                uploadedServerFileNames.Add(_fileName);
            }

            return $"File {_fileName} uploaded to cache and will be uploaded once online.";
        }


    }

    private async Task AddtoUploadedListAsync(string uploadedFileName)
    {
        try
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (!UploadedFiles.Contains(uploadedFileName))
                {
                    UploadedFiles.Add(uploadedFileName);
                }

                uploadDisplaySection.IsVisible = UploadedFiles.Any();
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error adding uploaded file to list: {ex}");
        }
    }

    private async Task UpdateProgressBarAsync(bool IsVisible, double progress = 0)
    {
        try
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                uploadProgressBar.IsVisible = IsVisible;
                uploadProgressBar.Progress = progress;
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error updating progress bar: {ex}");
        }
    }

}


public class GooglePlacesAutocompletePrediction
{
    public string Description { get; set; }
    public string PlaceId { get; set; }
}


public class DropdownItemWithAddress
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string Address { get; set; }
}

/// <summary>A client site search match on the Incident Report page.</summary>
public class ClientSiteSearchResult
{
    public int Id { get; set; }
    public int TypeId { get; set; }
    public string Name { get; set; }
    public string TypeName { get; set; }
    public string Address { get; set; }

    /// <summary>"Client type · address", as the second line of the match.</summary>
    public string Detail => string.Join(" · ", new[] { TypeName, Address }.Where(x => !string.IsNullOrWhiteSpace(x)));
}



// ---------- Google Places Service ----------
public class GooglePlacesService
{
    private readonly string _apiKey = "AIzaSyCJK5DRhsD9rePFC-p9_8schzBdZsmXfUs"; // <-- Replace with your actual API key

    public async Task<List<string>> GetSuggestionsAsync(string input)
    {

        var url = $"https://maps.googleapis.com/maps/api/place/autocomplete/json?input={Uri.EscapeDataString(input)}&types=address&components=country:au&key={_apiKey}";
        using var client = new HttpClient();
        var json = await client.GetStringAsync(url);

        var result = JsonSerializer.Deserialize<GooglePlacesAutocompleteResponse>(json);
        return result?.Predictions?.Select(p => p.Description).ToList() ?? new List<string>();
    }
}

// ---------- Google API DTOs ----------
public class GooglePlacesAutocompleteResponse
{
    [JsonPropertyName("predictions")]
    public List<Prediction> Predictions { get; set; }
}

public class Prediction
{
    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("place_id")]
    public string PlaceId { get; set; }

    [JsonPropertyName("structured_formatting")]
    public StructuredFormatting StructuredFormatting { get; set; }

    [JsonPropertyName("terms")]
    public List<Term> Terms { get; set; }

    [JsonPropertyName("types")]
    public List<string> Types { get; set; }
}

public class StructuredFormatting
{
    [JsonPropertyName("main_text")]
    public string MainText { get; set; }

    [JsonPropertyName("secondary_text")]
    public string SecondaryText { get; set; }
}

public class Term
{
    [JsonPropertyName("offset")]
    public int Offset { get; set; }

    [JsonPropertyName("value")]
    public string Value { get; set; }
}
