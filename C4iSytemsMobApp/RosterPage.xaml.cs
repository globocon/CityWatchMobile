using C4iSytemsMobApp.Helpers;
using C4iSytemsMobApp.Interface;
using C4iSytemsMobApp.Models;
using Microsoft.AspNetCore.SignalR.Client;
using System.Collections.ObjectModel;
using System.Diagnostics;

namespace C4iSytemsMobApp
{
    public partial class RosterPage : ContentPage
    {
        private readonly IGuardApiServices _guardApiServices;
        private DateTime _currentWeekStart;
        private ObservableCollection<SiteRoster> _siteRosters;
        private HubConnection _hubConnection;

        // P9 Issue 54 - Single Site (default) / All Sites toggle
        private bool _isAllSitesView;
        private int _loadVersion; // only the latest LoadRoster may update the page

        public ObservableCollection<SiteRoster> SiteRosters
        {
            get => _siteRosters;
            set
            {
                _siteRosters = value;
                OnPropertyChanged();
            }
        }

        public RosterPage()
        {
            InitializeComponent();
            _guardApiServices = IPlatformApplication.Current.Services.GetService<IGuardApiServices>();
            
            BindingContext = this;

            // P9 Issue 66 - "HR Records & Roster Only": no site is signed in, so show only the guard's
            // own shifts on every site ("ROSTER - All Sites") and hide the Single Site / All Sites toggle.
            if (GuardOnlySession.IsActive)
            {
                _isAllSitesView = true;
                RosterViewToggleFrame.IsVisible = false;
                ApplyRosterViewMode();
            }

            // Start with the current week (Monday-based)
            _currentWeekStart = GetStartOfWeek(DateTime.Today);
            LoadRoster(_currentWeekStart);

            // Initialize SignalR for real-time updates
            InitializeSignalR();
        }

        private async void InitializeSignalR()
        {
            try
            {
                string hubUrl = $"{AppConfig.MobileSignalRBaseUrl}/MobileAppSignalRHub";
                _hubConnection = new HubConnectionBuilder()
                    .WithUrl(hubUrl)
                    .WithAutomaticReconnect()
                    .Build();

                _hubConnection.On<object>("RefreshRoster", (data) =>
                {
                    // Update UI when a broadcast is received
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        LoadRoster(_currentWeekStart);
                    });
                });

                await _hubConnection.StartAsync();
                Debug.WriteLine("SignalR connected for Roster updates.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"SignalR connection failed: {ex.Message}");
            }
        }

        /// <summary>
        /// P9 Issue 54: left = "ROSTER - Single Site" (this site's roster, or its linked sites, as before),
        /// right = "ROSTER - All Sites" (the guard's own shifts on every site, with the site on each card).
        /// </summary>
        private void OnAllSitesToggled(object sender, ToggledEventArgs e)
        {
            _isAllSitesView = e.Value;
            ApplyRosterViewMode();
            LoadRoster(_currentWeekStart);
        }

        private void OnSingleSiteLabelTapped(object sender, EventArgs e) => AllSitesSwitch.IsToggled = false;

        private void OnAllSitesLabelTapped(object sender, EventArgs e) => AllSitesSwitch.IsToggled = true;

        private void ApplyRosterViewMode()
        {
            RosterTitleLabel.Text = _isAllSitesView ? "ROSTER - All Sites" : "ROSTER - Single Site";
            SingleSiteLabel.FontAttributes = _isAllSitesView ? FontAttributes.None : FontAttributes.Bold;
            AllSitesLabel.FontAttributes = _isAllSitesView ? FontAttributes.Bold : FontAttributes.None;

            var activeColor = Application.Current?.RequestedTheme == AppTheme.Dark ? Colors.White : Colors.Black;
            SingleSiteLabel.TextColor = _isAllSitesView ? Colors.Gray : activeColor;
            AllSitesLabel.TextColor = _isAllSitesView ? activeColor : Colors.Gray;

            NoRosterLabel.Text = _isAllSitesView ? "No shifts for you on any site this week" : "No roster exist";
        }

        private async Task LoadRoster(DateTime startDate)
        {
            int loadVersion = ++_loadVersion;
            GlobalLoading.IsRunning = true;

            if (SiteRosters == null || SiteRosters.Count == 0)
            {
                RosterContainer.IsVisible = false;
                NoRosterLabel.IsVisible = false;
            }

            if (_isAllSitesView)
            {
                await LoadAllSitesRoster(startDate, loadVersion);
                return;
            }

            try
            {
                int currentSiteId = int.Parse(Preferences.Get("SelectedClientSiteId", "0"));
                
                var linkedSitesResp = await _guardApiServices.GetLinkedSitesAsync(currentSiteId);
                List<SiteInfo> sitesToFetch = new List<SiteInfo>();
                bool isLinkedGroup = false;

                if (linkedSitesResp != null && linkedSitesResp.IsLinkedSiteGroup && linkedSitesResp.Sites.Count > 0)
                {
                    isLinkedGroup = true;
                    sitesToFetch = linkedSitesResp.Sites;
                }
                else
                {
                    // Fallback to current single site
                    sitesToFetch.Add(new SiteInfo { SiteId = currentSiteId, SiteName = "Current Site" });
                }

                DateTime endDate = startDate.AddDays(6);
                var newSiteRosters = new ObservableCollection<SiteRoster>();
                bool hasAnyRosters = false;
                bool isHeaderUpdated = false;

                foreach (var site in sitesToFetch)
                {
                    var roster = await _guardApiServices.GetGuardRosterAsync(startDate, endDate, site.SiteId);

                    if (roster != null && roster.Days.Count > 0)
                    {
                        hasAnyRosters = true;
                        
                        // Set the overall status and week range to the first valid one we find
                        if (!isHeaderUpdated)
                        {
                            isHeaderUpdated = true;
                            WeekRangeLabel.Text = roster.WeekRange;
                            StatusLabel.Text = roster.Status;
                            string status = (roster.Status ?? "").ToLower();
                            if (status.Contains("paid")) StatusLabel.TextColor = Colors.Red;
                            else if (status.Contains("live")) StatusLabel.TextColor = Colors.Green;
                            else if (status.Contains("inv")) StatusLabel.TextColor = Colors.Blue;
                            else StatusLabel.TextColor = Colors.Gray;
                        }

                        foreach (var day in roster.Days)
                        {
                            day.PendingCount = day.Shifts?.Count(s => s.StatusCode == 0) ?? 0;
                            day.AcceptedCount = day.Shifts?.Count(s => s.StatusCode == 1) ?? 0;
                            day.OpenCount = day.Shifts?.Count(s => s.StatusCode == 2) ?? 0;
                        }

                        bool showSiteBar = isLinkedGroup;
                        bool isExpanded = !isLinkedGroup || (isLinkedGroup && sitesToFetch.Count == 1);

                        var siteRoster = new SiteRoster
                        {
                            SiteId = site.SiteId,
                            SiteName = site.SiteName,
                            ShowSiteBar = showSiteBar,
                            IsExpanded = isExpanded,
                            Days = new ObservableCollection<RosterDay>(roster.Days)
                        };
                        newSiteRosters.Add(siteRoster);
                    }
                }

                if (loadVersion != _loadVersion) return; // the view or week changed while this was loading

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (hasAnyRosters)
                    {
                        SiteRosters = newSiteRosters;
                        RosterContainer.IsVisible = true;
                        NoRosterLabel.IsVisible = false;
                    }
                    else
                    {
                        // NoRosterLabel sits inside RosterContainer, so the container must stay visible to show it;
                        // clear the previous week's rosters so they are not left on screen.
                        SiteRosters = new ObservableCollection<SiteRoster>();
                        NoRosterLabel.IsVisible = true;
                        RosterContainer.IsVisible = true;
                    }
                });
            }
            catch (Exception ex)
            {
                await DisplayAlert("Error", "Failed to load roster: " + ex.Message, "OK");
            }
            finally
            {
                if (loadVersion == _loadVersion) GlobalLoading.IsRunning = false;
            }
        }

        /// <summary>
        /// P9 Issue 54 - "ROSTER - All Sites": the guard's own shifts for the week on every site, as one list
        /// (no site bars). Each shift card shows its site; a shift on a locked site week cannot be changed.
        /// </summary>
        private async Task LoadAllSitesRoster(DateTime startDate, int loadVersion)
        {
            try
            {
                var roster = await _guardApiServices.GetGuardRosterAllSitesAsync(startDate);
                if (loadVersion != _loadVersion) return; // the view or week changed while this was loading

                bool hasShifts = roster != null && roster.Days.Any(d => d.Shifts != null && d.Shifts.Count > 0);

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    WeekRangeLabel.Text = roster?.WeekRange ?? "";
                    StatusLabel.Text = "";  // each shift has its own site's status

                    if (hasShifts)
                    {
                        foreach (var day in roster.Days)
                        {
                            day.PendingCount = day.Shifts?.Count(s => s.StatusCode == 0) ?? 0;
                            day.AcceptedCount = day.Shifts?.Count(s => s.StatusCode == 1) ?? 0;
                            day.OpenCount = day.Shifts?.Count(s => s.StatusCode == 2) ?? 0;
                        }

                        SiteRosters = new ObservableCollection<SiteRoster>
                        {
                            new SiteRoster
                            {
                                SiteId = 0,
                                SiteName = "All Sites",
                                ShowSiteBar = false,
                                IsExpanded = true,
                                Days = new ObservableCollection<RosterDay>(roster.Days)
                            }
                        };
                        RosterContainer.IsVisible = true;
                        NoRosterLabel.IsVisible = false;
                    }
                    else
                    {
                        SiteRosters = new ObservableCollection<SiteRoster>();
                        // NoRosterLabel sits inside RosterContainer, so the container stays visible to show it
                        RosterContainer.IsVisible = true;
                        NoRosterLabel.IsVisible = true;
                    }
                });
            }
            catch (Exception ex)
            {
                await DisplayAlert("Error", "Failed to load roster: " + ex.Message, "OK");
            }
            finally
            {
                if (loadVersion == _loadVersion) GlobalLoading.IsRunning = false;
            }
        }

        private DateTime GetStartOfWeek(DateTime dt)
        {
            int diff = (7 + (dt.DayOfWeek - DayOfWeek.Monday)) % 7;
            return dt.AddDays(-1 * diff).Date;
        }

        private void OnPreviousWeekClicked(object sender, EventArgs e)
        {
            _currentWeekStart = _currentWeekStart.AddDays(-7);
            LoadRoster(_currentWeekStart);
        }

        private void OnNextWeekClicked(object sender, EventArgs e)
        {
            _currentWeekStart = _currentWeekStart.AddDays(7);
            LoadRoster(_currentWeekStart);
        }

        private void OnDayHeaderTapped(object sender, EventArgs e)
        {
            var day = (e as TappedEventArgs)?.Parameter as RosterDay;
            if (day != null)
            {
                day.IsExpanded = !day.IsExpanded;
            }
        }

        private void OnExpandAllClicked(object sender, EventArgs e)
        {
            if (SiteRosters == null) return;
            foreach (var site in SiteRosters)
            {
                foreach (var day in site.Days)
                {
                    day.IsExpanded = true;
                }
            }
        }

        private void OnCollapseAllClicked(object sender, EventArgs e)
        {
            if (SiteRosters == null) return;
            foreach (var site in SiteRosters)
            {
                foreach (var day in site.Days)
                {
                    day.IsExpanded = false;
                }
            }
        }

        private void OnSiteBarTapped(object sender, EventArgs e)
        {
            var site = (e as TappedEventArgs)?.Parameter as SiteRoster;
            if (site != null)
            {
                site.IsExpanded = !site.IsExpanded;
            }
        }

        private void OnHomeClicked(object sender, EventArgs e)
        {
            // P9 Issue 66: opened from the "HR Records & Roster Only" menu - go back to it
            if (GuardOnlySession.IsActive)
            {
                GuardMenuPage.Show();
                return;
            }

            var volumeService = IPlatformApplication.Current.Services.GetService<IVolumeButtonService>();
            Application.Current.MainPage = new MainPage(volumeService);
        }

        protected override bool OnBackButtonPressed()
        {
            // P9 Issue 66: device Back returns to the "HR Records & Roster Only" menu; otherwise unchanged
            if (GuardOnlySession.IsActive)
            {
                GuardMenuPage.Show();
                return true;
            }

            return base.OnBackButtonPressed();
        }

        private async void OnShiftTapped(object sender, EventArgs e)
        {
            var shift = (e as TappedEventArgs)?.Parameter as RosterShift;
            if (shift == null) return;

            // Requirement: dont allow users to click if can't change thir shift
            if (!shift.IsEditable) return;

            int currentGuardId = int.Parse(Preferences.Get("GuardId", "0"));

            // Determine available actions based on current StatusCode
            if (shift.StatusCode == (int)RosterShiftStatus.Pushed)
            {
                bool accept = await DisplayAlert("Accept Shift", "Do you want to accept this shift?", "Yes", "No");
                if (accept)
                {
                    await UpdateStatus(shift, RosterShiftStatus.Accepted);
                }
            }
            else if (shift.StatusCode == (int)RosterShiftStatus.Accepted)
            {
                // Predefined reasons for cancellation
                string action = await DisplayActionSheet("PLEASE SELECT A REASON\nFOR CANCELLING THIS SHIFT:", "Cancel", null, "Sick", "AL", "RDO", "LWOP", "Other");
                
                if (action == "Cancel" || string.IsNullOrEmpty(action)) return;

                string reason = action;
                if (action == "Other")
                {
                    reason = await DisplayPromptAsync("Relief Details", "Please enter notes for 'Other' reason:", "Submit", "Cancel");
                    if (string.IsNullOrEmpty(reason)) return;
                }

                await UpdateStatus(shift, RosterShiftStatus.Declined, reason);
            }
            else if (shift.StatusCode == (int)RosterShiftStatus.Declined)
            {
                // Re-Acceptance or Relief Pickup
                string title = (shift.GuardId == currentGuardId) ? "Re-Accept Shift" : "Relief Pickup";
                string message = (shift.GuardId == currentGuardId) 
                    ? "This shift was declined. Do you want to re-accept it?" 
                    : "Do you want to pick up this shift as a Relief Guard?";

                bool accept = await DisplayAlert(title, message, "Yes", "No");
                if (accept)
                {
                    await UpdateStatus(shift, RosterShiftStatus.Accepted);
                }
            }
        }

        private async Task UpdateStatus(RosterShift shift, RosterShiftStatus newStatus, string reason = "")
        {
            GlobalLoading.IsRunning = true;
            try
            {
                var model = new RosterStatusUpdateModel
                {
                    ShiftId = shift.Id,
                    NewStatus = (int)newStatus,
                    ExpectedStatus = shift.StatusCode,
                    Reason = reason
                };

                var (success, message) = await _guardApiServices.UpdateShiftStatusAsync(model);
                
                if (success)
                {
                    // Immediate local update for better UX responsiveness
                    shift.StatusCode = (int)newStatus;
                    if (newStatus == RosterShiftStatus.Declined)
                    {
                        shift.ReliefGuardId = null;
                        shift.ReliefGuardName = null;
                    }
                    
                    // Brief delay to allow backend DB commit to settle
                    await Task.Delay(200);
                    await LoadRoster(_currentWeekStart); // Full Refresh
                    await DisplayAlert("Roster Update", "Shift status updated successfully.", "OK");
                }
                else
                {
                    await DisplayAlert("Roster Message", message, "OK");
                }
            }
            catch (Exception ex)
            {
                await DisplayAlert("Roster Error", "Unable to update shift. Please check your internet connection and try again.", "OK");
            }
            finally
            {
                GlobalLoading.IsRunning = false;
            }
        }
    }
}
