using System;
using System.Globalization;

namespace Aurora.Features;

internal static class ClockText
{
    internal static string Remaining(double seconds, Words? words=null) => Format(Math.Ceiling(seconds),seconds,words);
    internal static string Elapsed(double seconds, Words? words=null) => Format(Math.Floor(seconds),seconds,words);

    private static string Format(double rounded,double raw,Words? words)
    {
        if (!double.IsFinite(raw) || raw < 0 || rounded > TimeSpan.MaxValue.TotalSeconds - 1) return "—";
        var time=TimeSpan.FromSeconds(rounded);
        if (time.Days>0)
        {
            var days=words?.Format("clock.day",time.Days) ?? time.Days.ToString(CultureInfo.InvariantCulture)+"d";
            return FormattableString.Invariant($"{days} {time.Hours:00}:{time.Minutes:00}:{time.Seconds:00}");
        }
        if (time.Hours>0) return FormattableString.Invariant($"{time.Hours}:{time.Minutes:00}:{time.Seconds:00}");
        if (time.Minutes>0) return FormattableString.Invariant($"{time.Minutes:00}:{time.Seconds:00}");
        return words?.Format("clock.second",time.Seconds) ?? FormattableString.Invariant($"{time.Seconds}s");
    }
}
