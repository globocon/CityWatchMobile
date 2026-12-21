
using C4iSytemsMobApp.Helpers;

namespace C4iSytemsMobApp.Services
{
    public static class PermissionService
    {
        /// <summary>
        /// Tracking feature pack (ADD s6.1): background location. Android 11+ REQUIRES this
        /// to be a separate second request after foreground is granted — asking for both in
        /// one prompt gets declined. Callers must show an in-app rationale first. Existing
        /// methods below are untouched.
        /// </summary>
        public static async Task<bool> RequestBackgroundLocationAsync()
        {
            var foreground = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (foreground != PermissionStatus.Granted)
            {
                foreground = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
                if (foreground != PermissionStatus.Granted)
                    return false;
            }

            var always = await Permissions.CheckStatusAsync<Permissions.LocationAlways>();
            if (always != PermissionStatus.Granted)
                always = await Permissions.RequestAsync<Permissions.LocationAlways>();
            return always == PermissionStatus.Granted;
        }

        /// <summary>
        /// #153 P7: Android 12+ lets the user grant only APPROXIMATE location (~2 km fuzz).
        /// LocationWhenInUse reports Granted either way, so this is the only honest check.
        /// A patrol tracker must never mistake approximate for a patrol position — callers
        /// show the "enable Precise Location" message when this returns false.
        /// </summary>
        public static bool HasPreciseLocation()
        {
#if ANDROID
            return Android.App.Application.Context.CheckSelfPermission(Android.Manifest.Permission.AccessFineLocation)
                   == Android.Content.PM.Permission.Granted;
#else
            return true;
#endif
        }

        /// <summary>
        /// Operator messages (tracking feature pack): notification display needs a runtime
        /// grant on Android 13+ only — earlier versions grant it at install. Android itself
        /// stops re-prompting after repeated denials, so no once-only bookkeeping here.
        /// </summary>
        public static async Task<bool> RequestPostNotificationsAsync()
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(33))
                return true;

            var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
            if (status != PermissionStatus.Granted)
                status = await Permissions.RequestAsync<Permissions.PostNotifications>();
            return status == PermissionStatus.Granted;
        }

        public static async Task<bool> CheckAndRequestPermissionsAsync()
        {
#if ANDROID
            var statusLocation = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (statusLocation != PermissionStatus.Granted)
            {
                statusLocation = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
                if (statusLocation != PermissionStatus.Granted)
                    return false;
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                //var statusScan = await Permissions.CheckStatusAsync<Permissions.BluetoothScan>();
                //if (statusScan != PermissionStatus.Granted)
                //    statusScan = await Permissions.RequestAsync<Permissions.BluetoothScan>();

                //var statusConnect = await Permissions.CheckStatusAsync<Permissions.BluetoothConnect>();
                //if (statusConnect != PermissionStatus.Granted)
                //    statusConnect = await Permissions.RequestAsync<Permissions.BluetoothConnect>();

                //if (statusScan != PermissionStatus.Granted || statusConnect != PermissionStatus.Granted)
                //    return false;

                var status = await Permissions.CheckStatusAsync<BluetoothScanPermission>();

                if (status != PermissionStatus.Granted)
                    status = await Permissions.RequestAsync<BluetoothScanPermission>();

                return status == PermissionStatus.Granted;
            }
#endif
            return true;
        }


        /// <summary>
        /// One attempt at a fix, with every way Geolocation can fail turned into "no location".
        ///
        /// Granting the permission is not the same as the device's Location switch being on.
        /// With that switch off, Geolocation.GetLocationAsync throws FeatureNotEnabledException,
        /// and nothing in the app caught it: on the sign-in screen it reached the catch-all and
        /// became "Something went wrong", which told the guard nothing about the one setting
        /// they had to change. GetLocationAsync can also throw for no hardware, a revoked
        /// permission or a timeout, and it is awaited from about thirty places, nearly all of
        /// them bare, so it is held here rather than at each call.
        ///
        /// LocationTurnedOff separates "turn Location on" from "no fix yet", which a caller
        /// should not treat the same: the first is the guard's to fix, the second is a basement
        /// or a cold GPS and may come good on its own.
        /// </summary>
        public static async Task<(string Coordinates, bool LocationTurnedOff)> TryGetGpsLocationAsync()
        {
            try
            {
                var location = await Geolocation.GetLocationAsync(new GeolocationRequest
                {
                    DesiredAccuracy = GeolocationAccuracy.Medium,
                    Timeout = TimeSpan.FromSeconds(10)
                });

                if (location == null)
                    return (string.Empty, false);

                var coordinates = location.Latitude.ToString() + ',' + location.Longitude.ToString();
                Preferences.Set("GpsCoordinates", coordinates);
                return (coordinates, false);
            }
            catch (FeatureNotEnabledException ex)
            {
                // Location switched off on the device.
                AppLog.Error("Gps.LocationTurnedOff", ex);
                return (string.Empty, true);
            }
            catch (Exception ex)
            {
                // No hardware, permission revoked mid-call, or no fix inside the timeout.
                AppLog.Error("Gps.GetLocation", ex);
                return (string.Empty, false);
            }
        }

        public static async Task<string> CheckAndGetGpsLocationAsync()
        {
            if (!await CheckIfHasLocationPermission())
                return string.Empty;

            var (coordinates, _) = await TryGetGpsLocationAsync();
            return coordinates;
        }


        public static async Task<string> GetGpsLocationWithOutCheckingPermissionAsync()
        {
            // Falls back to the last fix this device recorded, as it always has.
            var lastKnown = Preferences.Get("GpsCoordinates", "");

            if (!await CheckLocationPermission())
                return lastKnown;

            var (coordinates, _) = await TryGetGpsLocationAsync();
            return string.IsNullOrEmpty(coordinates) ? lastKnown : coordinates;
        }

        public static async Task<bool> CheckIfHasLocationPermission()
        {
            var statusLocation = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (statusLocation != PermissionStatus.Granted)
            {
                statusLocation = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
                if (statusLocation != PermissionStatus.Granted)
                    return false;
                else return true;
            }
            else
            {
                return true;
            }
        }

        public static async Task<bool> CheckLocationPermission()
        {
            var statusLocation = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (statusLocation != PermissionStatus.Granted)
            {
              return false;
            }
            else
            {
                return true;
            }
        }

    }
}
