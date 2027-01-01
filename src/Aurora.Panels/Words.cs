using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Aurora.Features;

internal sealed class Words
{
    private static readonly string[][] Table = Read();
    internal static IEnumerable<string> Locales => Table[0].Skip(1);
    private readonly Dictionary<string, string> labels;
    private readonly CultureInfo language;

    internal Words(string locale)
    {
        string code = Normalize(locale);
        int column = Array.IndexOf(Table[0], code);
        labels = Table.Skip(1).ToDictionary(row => row[0], row => row[column], StringComparer.Ordinal);
        try { language = CultureInfo.GetCultureInfo(code.Replace('_', '-')); }
        catch (CultureNotFoundException) { language = CultureInfo.InvariantCulture; }
    }

    internal string this[string key] => labels[key];
    internal string Format(string key, params object[] args) => string.Format(language, labels[key], args);
    internal string Amount(long value) => value.ToString("N0", language);
    internal string Factor(double value)
    {
        if (!double.IsFinite(value) || value <= 0) return "—";
        return value < 1e15 && value == Math.Truncate(value) ? Amount((long)value) : value.ToString("G", language);
    }

    internal string RareChance(double value)
    {
        if (!double.IsFinite(value) || value <= 0 || value > 1) return "—";
        if (value < 1e-10)
            return (value * 100).ToString("0.###E+0", language) + language.NumberFormat.PercentSymbol;
        return Percent(value, Math.Clamp((int)Math.Ceiling(-Math.Log10(value)), 2, 10));
    }
    internal string Percent(double value, int digits = 0) =>
        double.IsFinite(value) ? value.ToString("P" + digits, language) : "—";

    internal static string Normalize(string locale)
    {
        var codes = locale.Replace('-', '_').Split('_', StringSplitOptions.RemoveEmptyEntries);
        string iso = codes.FirstOrDefault()?.ToLowerInvariant() ?? "";
        bool Has(string tag) => codes.Contains(tag, StringComparer.OrdinalIgnoreCase);
        if (iso == "zh")
        {
            if (Has("Hans")) return "zh_CN";
            return Has("Hant") || Has("TW") || Has("HK") || Has("MO") ? "zh_TW" : "zh_CN";
        }
        if (iso == "pt") return Has("BR") ? "pt_BR" : "pt_PT";
        return Locales.FirstOrDefault(c => c.StartsWith(iso + "_", StringComparison.OrdinalIgnoreCase)) ?? "en_GB";
    }

    private static string[][] Read()
    {
        using var file = typeof(Words).Assembly.GetManifestResourceStream("Aurora.Words")
            ?? throw new InvalidDataException("Missing language table.");
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.TrimEnd('\r').Split('\t')).ToArray();
    }
}
