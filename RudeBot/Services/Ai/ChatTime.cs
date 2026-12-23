using System.Globalization;

namespace RudeBot.Services.Ai;

/// <summary>
/// У базі час в UTC, а учасники чату думають київським. Усе, що бачить модель, і всі дати,
/// які вона передає у функції, — київські.
/// </summary>
public static class ChatTime
{
    private const string DateFormat = "yyyy-MM-dd";
    private const string DateTimeFormat = "yyyy-MM-dd HH:mm";

    private static readonly TimeZoneInfo Zone = FindZone();

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    public static string Format(DateTime utc) =>
        ToLocal(utc).ToString(DateTimeFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Розбирає дату від моделі. Для верхньої межі дата без часу означає «включно з цим днем».
    /// </summary>
    public static bool TryParseToUtc(string value, bool isUpperBound, out DateTime utc)
    {
        utc = default;
        var text = value.Trim().Replace('T', ' ');

        DateTime local;

        if (DateTime.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            if (isUpperBound && date.Date == DateTime.MaxValue.Date) return false;
            local = isUpperBound ? date.AddDays(1) : date;
        }
        else if (!DateTime.TryParseExact(text, new[] { DateTimeFormat, "yyyy-MM-dd HH:mm:ss" },
                     CultureInfo.InvariantCulture, DateTimeStyles.None, out local))
        {
            return false;
        }

        // Година, яку «з'їв» перехід на літній час
        if (Zone.IsInvalidTime(local)) local = local.AddHours(1);

        utc = TimeZoneInfo.ConvertTimeToUtc(local, Zone);
        return true;
    }

    private static TimeZoneInfo FindZone()
    {
        // Стара tzdata знає лише Europe/Kiev
        foreach (var id in new[] { "Europe/Kyiv", "Europe/Kiev" })
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) return zone;
        }

        return TimeZoneInfo.Utc;
    }
}
