
using C4iSytemsMobApp.Models;

namespace C4iSytemsMobApp.Interface
{
    public interface IGuardApiServices
    {        
        //Task<HttpResponseMessage?> WriteEntryToLogBook(string _apiurl);
        //Task<(bool isSuccess, string errorMessage)> LogActivityTask(string activityDescription, int scanningType = 0, string tagUID = "NA", bool IsSystemEntry = true);
        //Task<Dictionary<string, string>> GetCustomFieldConfigAsync();
        Task<List<SelectListItem>> GetStatesAsync();
        Task<(bool isSuccess, string errorMessage, NewGuard? _newGuard)> RegisterNewGuardAsync(NewGuard newGuard);
        Task<List<GuardComplianceAndLicense>?> GetHrRecordsOfGuard();
        Task<(bool isSuccess, string errorMessage)> ValidateGuardDocumentAccessPin(string pin);
        Task<List<HRGroups>> GetHrGroups();
        Task<List<CombinedData>> GetHrGroupDescriptions(int hrGroupId);
        Task<bool> CheckForHrBan(int DescriptionID);
        Task<(bool, string)> SaveHrDocument(GuardComplianceAndLicense guardComplianceAndLicense, FileResult? file);
        Task<(bool IsSuccess, string msg)> DeleteHrDocument(int id);
        Task<(bool AccessPermission, string message)> CheckIfPINSetForTheGuard();
        Task<(bool isSuccess, string message)> SaveNewPINSetForTheGuard(string newPin);
        Task<(bool isSuccess, string message)> ResetGaurdHrPin(string siteName);
        
        // Roster Management
        Task<LinkedSitesResponse?> GetLinkedSitesAsync(int siteId);
        Task<WeeklyRoster?> GetGuardRosterAsync(DateTime startDate, DateTime endDate, int? specificSiteId = null);
        Task<WeeklyRoster?> GetGuardRosterAllSitesAsync(DateTime startDate); // P9 Issue 54 - Roster "All Sites"
        Task<(bool isSuccess, string message)> UpdateShiftStatusAsync(RosterStatusUpdateModel model);
    }
}
