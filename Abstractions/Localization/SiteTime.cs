namespace SharpPress.Localization
{
    public static class SiteTime
    {
        private static TimeZoneInfo _zone = TimeZoneInfo.Utc;

        public static TimeZoneInfo Zone
        {
            get => Volatile.Read(ref _zone);
            set => Volatile.Write(ref _zone, value ?? TimeZoneInfo.Utc);
        }

        public static bool Use(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                Zone = TimeZoneInfo.Utc;
                return true;
            }

            try
            {
                Zone = TimeZoneInfo.FindSystemTimeZoneById(id);
                return true;
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                Zone = TimeZoneInfo.Utc;
                return false;
            }
        }

        public static DateTime ToSite(DateTime utc)
        {
            var value = utc.Kind switch
            {
                DateTimeKind.Local => utc.ToUniversalTime(),
                DateTimeKind.Unspecified => DateTime.SpecifyKind(utc, DateTimeKind.Utc),
                _ => utc
            };
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(value, Zone), DateTimeKind.Unspecified);
        }

        public static DateTime FromSite(DateTime local)
        {
            var value = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            var zone = Zone;
            if (zone.IsInvalidTime(value))
                value = value.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(value, zone);
        }

        public static string Input(DateTime? utc)
            => utc is { } value ? ToSite(value).ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
    }
}
