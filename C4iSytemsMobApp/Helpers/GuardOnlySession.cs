namespace C4iSytemsMobApp.Helpers
{
    /// <summary>
    /// P9 Issue 66 - "HR Records &amp; Roster Only". Set while the guard is using the HR &amp; Roster
    /// menu (<see cref="GuardMenuPage"/>) without signing in to a site. The Notifications, HR Records
    /// and Roster pages check it so their Home / Back return to that menu instead of the logbook
    /// home screen, and so the roster and notifications are for the guard rather than one site.
    ///
    /// Cleared whenever a <see cref="GuardLoginPage"/> is created, so the normal "Access C4i System"
    /// flow never sees it.
    /// </summary>
    public static class GuardOnlySession
    {
        public static bool IsActive { get; set; }
    }
}
