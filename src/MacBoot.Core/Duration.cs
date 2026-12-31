using System.Globalization;

namespace MacBoot.Core;

/// <summary>Times in words.</summary>
public static class Duration
{
    /// <summary>For example "4:12" or "1:04:12".</summary>
    public static string Format(TimeSpan time) =>
        time.TotalHours >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time:mm\\:ss}") : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    /// <summary>For example "about 12 minutes left". It's an estimate, so it isn't more exact than that.</summary>
    public static string Left(TimeSpan time)
    {
        var minutes = (int)Math.Round(time.TotalMinutes, MidpointRounding.AwayFromZero);
        return (time.TotalSeconds, minutes) switch
        {
            ( < 60, _) => "less than a minute left",
            (_, 1) => "about 1 minute left",
            (_, < 90) => $"about {minutes} minutes left",
            _ => $"about {minutes / 60} h {minutes % 60} min left",
        };
    }
}
