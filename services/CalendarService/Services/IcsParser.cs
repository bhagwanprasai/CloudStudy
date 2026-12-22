using System.Text;

namespace CalendarService.Services;

public record IcsEvent(
    string? Uid,
    string Title,
    string? Description,
    string? Location,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool IsAllDay);

/// <summary>
/// Minimal RFC 5545 reader/writer for the interop surface: enough for ICS
/// import and CalDAV bodies (unfolding, VEVENT props, DATE and DATE-TIME
/// values; TZID parameters are treated as wall-clock UTC — a documented v1
/// limitation, most feeds emit UTC 'Z' times or plain dates).
/// </summary>
public static class IcsParser
{
    public static List<IcsEvent> Parse(string ics)
    {
        var events = new List<IcsEvent>();
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inEvent = false;

        foreach (var rawLine in Unfold(ics))
        {
            var line = rawLine.Trim();
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase)) { inEvent = true; current = new(); continue; }
            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (inEvent && current.TryGetValue("DTSTART", out var startRaw))
                {
                    if (TryParseWhen(startRaw, out var start, out var allDay))
                    {
                        var end = current.TryGetValue("DTEND", out var endRaw)
                            ? ParseWhen(endRaw, start, allDay)
                            : allDay ? start.AddDays(1) : start.AddHours(1);
                        events.Add(new IcsEvent(
                            Get(current, "UID"),
                            FirstNonEmpty(Get(current, "SUMMARY"), "(no title)"),
                            Get(current, "DESCRIPTION"),
                            Get(current, "LOCATION"),
                            start, end, allDay));
                    }
                }
                inEvent = false;
                continue;
            }
            if (!inEvent) continue;

            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var name = line[..colon].Split(';')[0].Trim().ToUpperInvariant();
            current[name] = Unescape(line[(colon + 1)..].Trim());
        }
        return events;
    }

    public static string BuildEvent(IcsEvent ev, DateTimeOffset stamp)
    {
        var sb = new StringBuilder();
        void Line(string value) => sb.Append(value).Append("\r\n");
        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Productivity Suite//Calendar//EN");
        Line("BEGIN:VEVENT");
        Line($"UID:{ev.Uid}");
        Line($"DTSTAMP:{stamp.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
        if (ev.IsAllDay)
        {
            Line($"DTSTART;VALUE=DATE:{ev.Start.UtcDateTime:yyyyMMdd}");
            Line($"DTEND;VALUE=DATE:{ev.End.UtcDateTime:yyyyMMdd}");
        }
        else
        {
            Line($"DTSTART:{ev.Start.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
            Line($"DTEND:{ev.End.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
        }
        Line($"SUMMARY:{Escape(ev.Title)}");
        if (!string.IsNullOrWhiteSpace(ev.Description)) Line($"DESCRIPTION:{Escape(ev.Description)}");
        if (!string.IsNullOrWhiteSpace(ev.Location)) Line($"LOCATION:{Escape(ev.Location)}");
        Line("END:VEVENT");
        Line("END:VCALENDAR");
        return sb.ToString();
    }

    public static string Escape(string value) => value
        .Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,")
        .Replace("\r\n", "\\n").Replace("\n", "\\n");

    private static string? Get(Dictionary<string, string> map, string key)
        => map.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

    private static string FirstNonEmpty(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static IEnumerable<string> Unfold(string ics)
    {
        var lines = ics.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
        string? current = null;
        foreach (var line in lines)
        {
            if ((line.StartsWith(' ') || line.StartsWith('\t')) && current is not null)
                current += line[1..];
            else
            {
                if (current is not null) yield return current;
                current = line;
            }
        }
        if (current is not null) yield return current;
    }

    private static string Unescape(string value) => value
        .Replace("\\n", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    private static DateTimeOffset ParseWhen(string raw, DateTimeOffset fallback, bool allDay)
        => TryParseWhen(raw, out var parsed, out _) ? parsed : fallback;

    private static bool TryParseWhen(string raw, out DateTimeOffset result, out bool isDate)
    {
        result = default;
        isDate = false;
        var value = raw.Trim();
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var date))
        {
            result = new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc), TimeSpan.Zero);
            isDate = true;
            return true;
        }
        var normalized = value.EndsWith('Z') ? value[..^1] + "+00:00" : value;
        // Basic format (20261225T140000Z) is what most ICS/CalDAV producers emit;
        // the general parser does not accept it, so try exact patterns first.
        string[] patterns =
        [
            "yyyyMMdd'T'HHmmsszzz", "yyyyMMdd'T'HHmmss.fffzzz", "yyyyMMdd'T'HHmmssz",
            "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.fffzzz",
        ];
        foreach (var pattern in patterns)
        {
            if (DateTimeOffset.TryParseExact(normalized, pattern, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                    out result))
                return true;
        }
        if (DateTimeOffset.TryParse(normalized, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out result))
            return true;
        return false;
    }
}
