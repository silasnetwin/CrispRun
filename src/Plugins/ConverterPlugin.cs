using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrispRun.Plugins;

internal static class ConverterPlugin
{
    private static HttpClient? _http;
    private static HttpClient Http => _http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    private static readonly Regex Pattern = new(
        @"^\s*(?<amount>-?\d+(?:[\.,]\d+)?)\s*(?<from>[a-zA-Z°]+(?:\s?[a-zA-Z]+)?)\s+(?:in|to|as)\s+(?<to>[a-zA-Z°]+(?:\s?[a-zA-Z]+)?)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private sealed record UnitDef(string Category, string Canonical, double ToBase, double Offset = 0);
    // Conversion: base = (value + Offset) * ToBase ; value = base / ToBase - Offset

    private static readonly Dictionary<string, UnitDef> Units = BuildUnits();
    private static readonly HashSet<string> CurrencyCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "usd","eur","gbp","chf","jpy","cny","cad","aud","nzd","sek","nok","dkk","pln","czk","huf",
        "ron","bgn","hrk","rub","try","inr","brl","mxn","zar","krw","sgd","hkd","idr","myr","thb",
        "php","ils","aed","sar","qar","kwd","isk","uah","btc"
    };

    private static Dictionary<string, UnitDef> BuildUnits()
    {
        var d = new Dictionary<string, UnitDef>(StringComparer.OrdinalIgnoreCase);
        void Add(string canonical, string category, double toBase, double offset, params string[] aliases)
        {
            var def = new UnitDef(category, canonical, toBase, offset);
            d[canonical] = def;
            foreach (var a in aliases) d[a] = def;
        }

        // Length (base: meter)
        Add("m", "length", 1, 0, "meter", "meters", "metre", "metres");
        Add("km", "length", 1000, 0, "kilometer", "kilometers", "kilometre", "kilometres");
        Add("cm", "length", 0.01, 0, "centimeter", "centimeters");
        Add("mm", "length", 0.001, 0, "millimeter", "millimeters");
        Add("mi", "length", 1609.344, 0, "mile", "miles");
        Add("yd", "length", 0.9144, 0, "yard", "yards");
        Add("ft", "length", 0.3048, 0, "foot", "feet");
        Add("in", "length", 0.0254, 0, "inch", "inches");

        // Mass (base: kg)
        Add("kg", "mass", 1, 0, "kilogram", "kilograms");
        Add("g", "mass", 0.001, 0, "gram", "grams");
        Add("mg", "mass", 0.000001, 0, "milligram", "milligrams");
        Add("lb", "mass", 0.45359237, 0, "lbs", "pound", "pounds");
        Add("oz", "mass", 0.028349523125, 0, "ounce", "ounces");
        Add("t", "mass", 1000, 0, "ton", "tons", "tonne", "tonnes");

        // Temperature (base: celsius) - handled specially
        Add("c", "temp", 1, 0, "celsius", "°c");
        Add("f", "temp", 1, 0, "fahrenheit", "°f");
        Add("k", "temp", 1, 0, "kelvin");

        // Data (base: byte)
        Add("b", "data", 1, 0, "byte", "bytes");
        Add("kb", "data", 1024, 0, "kilobyte", "kilobytes");
        Add("mb", "data", 1024.0 * 1024, 0, "megabyte", "megabytes");
        Add("gb", "data", 1024.0 * 1024 * 1024, 0, "gigabyte", "gigabytes");
        Add("tb", "data", 1024.0 * 1024 * 1024 * 1024, 0, "terabyte", "terabytes");

        // Time (base: second)
        Add("s", "time", 1, 0, "sec", "secs", "second", "seconds");
        Add("min", "time", 60, 0, "minute", "minutes");
        Add("h", "time", 3600, 0, "hr", "hour", "hours");
        Add("d", "time", 86400, 0, "day", "days");
        Add("ms", "time", 0.001, 0, "millisecond", "milliseconds");

        // Speed (base: m/s)
        Add("m/s", "speed", 1, 0, "mps");
        Add("km/h", "speed", 1 / 3.6, 0, "kmh", "kph");
        Add("mph", "speed", 0.44704, 0);

        // Volume (base: liter)
        Add("l", "volume", 1, 0, "liter", "liters", "litre", "litres");
        Add("ml", "volume", 0.001, 0, "milliliter", "milliliters");
        Add("gal", "volume", 3.785411784, 0, "gallon", "gallons");

        return d;
    }

    public static SearchResult? TryConvert(string query, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var m = Pattern.Match(query);
        if (!m.Success) return null;

        if (!double.TryParse(m.Groups["amount"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
            return null;

        string fromRaw = m.Groups["from"].Value.Trim();
        string toRaw = m.Groups["to"].Value.Trim();
        string from = NormalizeUnit(fromRaw);
        string to = NormalizeUnit(toRaw);

        // Currency?
        if (CurrencyCodes.Contains(from) && CurrencyCodes.Contains(to))
        {
            var converted = TryConvertCurrency(amount, from.ToUpperInvariant(), to.ToUpperInvariant());
            if (converted == null) return null;
            string text = FormatNumber(converted.Value);
            string title = $"{text} {to.ToUpperInvariant()}";
            return new SearchResult
            {
                Title = title,
                Subtitle = $"{FormatNumber(amount)} {from.ToUpperInvariant()} = {title} (cached rates)",
                Kind = ResultKind.Converter,
                CopyText = text,
                Score = 950,
                Badge = "convert",
                Execute = () => CalculatorPlugin.CopyToClipboard(text)
            };
        }

        if (!Units.TryGetValue(from, out var fromDef) || !Units.TryGetValue(to, out var toDef))
            return null;
        if (!string.Equals(fromDef.Category, toDef.Category, StringComparison.Ordinal))
            return null;

        double result;
        if (fromDef.Category == "temp")
            result = ConvertTemperature(amount, from, to);
        else
        {
            double baseValue = amount * fromDef.ToBase;
            result = baseValue / toDef.ToBase;
        }

        string resultText = FormatNumber(result);
        string toLabel = toDef.Canonical;
        string title2 = $"{resultText} {toLabel}";
        return new SearchResult
        {
            Title = title2,
            Subtitle = $"{FormatNumber(amount)} {fromDef.Canonical} = {title2}",
            Kind = ResultKind.Converter,
            CopyText = resultText,
            Score = 950,
            Badge = "convert",
            Execute = () => CalculatorPlugin.CopyToClipboard(resultText)
        };
    }

    private static string NormalizeUnit(string u)
    {
        var x = u.Trim().ToLowerInvariant();
        x = x.Replace("°", "");
        return x switch
        {
            "celsius" => "c",
            "fahrenheit" => "f",
            "kelvin" => "k",
            _ => x
        };
    }

    private static double ConvertTemperature(double value, string from, string to)
    {
        // to celsius
        double c = from switch
        {
            "c" => value,
            "f" => (value - 32) * 5.0 / 9.0,
            "k" => value - 273.15,
            _ => value
        };
        return to switch
        {
            "c" => c,
            "f" => c * 9.0 / 5.0 + 32,
            "k" => c + 273.15,
            _ => c
        };
    }

    private static double? TryConvertCurrency(double amount, string from, string to)
    {
        try
        {
            var rates = LoadOrFetchRates();
            if (rates == null) return null;
            if (!rates.TryGetValue(from, out double fromRate) || !rates.TryGetValue(to, out double toRate))
                return null;
            // rates are relative to USD (base)
            double usd = amount / fromRate;
            return usd * toRate;
        }
        catch { return null; }
    }

    private sealed class RatesCache
    {
        public DateTime FetchedUtc { get; set; }
        public Dictionary<string, double> Rates { get; set; } = new();
    }

    private static Dictionary<string, double>? LoadOrFetchRates()
    {
        try
        {
            if (File.Exists(AppSettings.RatesPath))
            {
                var json = File.ReadAllText(AppSettings.RatesPath);
                var cache = JsonSerializer.Deserialize<RatesCache>(json);
                if (cache != null && cache.Rates.Count > 0 && (DateTime.UtcNow - cache.FetchedUtc) < TimeSpan.FromHours(24))
                    return new Dictionary<string, double>(cache.Rates, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }

        // Fetch fresh
        try
        {
            var response = Http.GetStringAsync("https://open.er-api.com/v6/latest/USD").GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(response);
            if (!doc.RootElement.TryGetProperty("rates", out var ratesEl)) return LoadStaleCache();
            var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in ratesEl.EnumerateObject())
            {
                if (prop.Value.TryGetDouble(out double v)) rates[prop.Name] = v;
            }
            if (rates.Count == 0) return LoadStaleCache();
            rates["USD"] = 1.0;
            var cache = new RatesCache { FetchedUtc = DateTime.UtcNow, Rates = rates };
            Directory.CreateDirectory(AppSettings.AppDir);
            File.WriteAllText(AppSettings.RatesPath, JsonSerializer.Serialize(cache));
            return rates;
        }
        catch
        {
            return LoadStaleCache();
        }
    }

    private static Dictionary<string, double>? LoadStaleCache()
    {
        try
        {
            if (!File.Exists(AppSettings.RatesPath)) return null;
            var json = File.ReadAllText(AppSettings.RatesPath);
            var cache = JsonSerializer.Deserialize<RatesCache>(json);
            if (cache?.Rates.Count > 0) return new Dictionary<string, double>(cache.Rates, StringComparer.OrdinalIgnoreCase);
        }
        catch { }
        return null;
    }

    private static string FormatNumber(double value)
    {
        double rounded = Math.Round(value, 6);
        if (Math.Abs(rounded - Math.Round(rounded)) < 1e-9)
            return ((long)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture);
        return rounded.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
