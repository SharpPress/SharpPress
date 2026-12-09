namespace SharpPress.Services
{
    public sealed record TimeZoneChoice(string Id, string Label, TimeSpan Offset);

    public static class TimeZones
    {
        public static readonly IReadOnlyList<string> Ids = new[]
        {
            "UTC",
            "Pacific/Pago_Pago", "Pacific/Honolulu", "America/Anchorage", "America/Los_Angeles", "America/Vancouver", "America/Tijuana",
            "America/Denver", "America/Phoenix", "America/Edmonton", "America/Chicago", "America/Mexico_City", "America/Winnipeg",
            "America/New_York", "America/Toronto", "America/Bogota", "America/Lima", "America/Caracas", "America/Halifax",
            "America/Santiago", "America/St_Johns", "America/Sao_Paulo", "America/Argentina/Buenos_Aires", "Atlantic/Azores",
            "Atlantic/Reykjavik", "Europe/London", "Europe/Dublin", "Europe/Lisbon", "Africa/Casablanca", "Africa/Lagos",
            "Europe/Paris", "Europe/Berlin", "Europe/Madrid", "Europe/Rome", "Europe/Amsterdam", "Europe/Brussels", "Europe/Vienna",
            "Europe/Stockholm", "Europe/Warsaw", "Europe/Prague", "Europe/Athens", "Europe/Bucharest", "Europe/Helsinki", "Europe/Kyiv",
            "Africa/Cairo", "Africa/Johannesburg", "Asia/Jerusalem", "Asia/Beirut", "Asia/Amman", "Asia/Damascus",
            "Europe/Istanbul", "Europe/Moscow", "Asia/Baghdad", "Asia/Riyadh", "Asia/Kuwait", "Asia/Qatar", "Africa/Nairobi",
            "Asia/Tehran", "Asia/Dubai", "Asia/Muscat", "Asia/Baku", "Asia/Tbilisi", "Asia/Yerevan", "Asia/Kabul",
            "Asia/Karachi", "Asia/Tashkent", "Asia/Yekaterinburg", "Asia/Kolkata", "Asia/Colombo", "Asia/Kathmandu",
            "Asia/Dhaka", "Asia/Almaty", "Asia/Yangon", "Asia/Bangkok", "Asia/Jakarta", "Asia/Ho_Chi_Minh",
            "Asia/Shanghai", "Asia/Hong_Kong", "Asia/Singapore", "Asia/Kuala_Lumpur", "Asia/Manila", "Asia/Taipei", "Australia/Perth",
            "Asia/Tokyo", "Asia/Seoul", "Australia/Darwin", "Australia/Adelaide", "Australia/Brisbane", "Australia/Sydney",
            "Australia/Melbourne", "Pacific/Guam", "Pacific/Noumea", "Pacific/Auckland", "Pacific/Fiji", "Pacific/Tongatapu"
        };

        public static IReadOnlyList<TimeZoneChoice> Choices(string? current = null, DateTime? at = null)
        {
            var now = at ?? DateTime.UtcNow;
            var choices = new List<TimeZoneChoice>();
            foreach (var id in Ids)
                if (Find(id) is { } zone)
                    choices.Add(Choice(id, zone.GetUtcOffset(now)));

            if (!string.IsNullOrWhiteSpace(current) && choices.All(choice => choice.Id != current))
                choices.Add(Find(current) is { } saved ? Choice(current, saved.GetUtcOffset(now)) : new TimeZoneChoice(current, current, TimeSpan.Zero));

            return choices.OrderBy(choice => choice.Offset).ThenBy(choice => choice.Id, StringComparer.Ordinal).ToList();
        }

        public static bool IsKnown(string? id) => !string.IsNullOrWhiteSpace(id) && Find(id) != null;

        private static TimeZoneChoice Choice(string id, TimeSpan offset)
        {
            var sign = offset < TimeSpan.Zero ? "-" : "+";
            var label = id == "UTC" ? "(UTC) UTC" : $"(UTC{sign}{offset.Duration():hh\\:mm}) {id.Replace('_', ' ')}";
            return new TimeZoneChoice(id, label, offset);
        }

        private static TimeZoneInfo? Find(string id)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return null;
            }
        }
    }
}
