using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ToolAdb.Features.InappTrial
{
    internal sealed class UsdRateSnapshot
    {
        public Dictionary<string, decimal> RatesPerUsd { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public bool IsLive { get; init; }
        public string SourceNote { get; init; } = "";
    }

    internal static class UsdExchangeRates
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
        private static readonly object CacheLock = new();
        private static UsdRateSnapshot _memoryCache;
        private static DateTime _memoryLoadedUtc;

        private static readonly Dictionary<string, string> CurrencyCountries = new(StringComparer.OrdinalIgnoreCase)
        {
            ["USD"] = "Mỹ (USD)",
            ["TRY"] = "Thổ Nhĩ Kỳ (TRY)",
            ["INR"] = "Ấn Độ (INR)",
            ["NGN"] = "Nigeria (NGN)",
            ["PKR"] = "Pakistan (PKR)",
            ["IQD"] = "Iraq (IQD)",
            ["VND"] = "Việt Nam (VND)",
            ["EGP"] = "Ai Cập (EGP)",
            ["IDR"] = "Indonesia (IDR)",
            ["BRL"] = "Brazil (BRL)",
            ["ARS"] = "Argentina (ARS)",
            ["UAH"] = "Ukraine (UAH)",
            ["PHP"] = "Philippines (PHP)",
            ["THB"] = "Thái Lan (THB)",
            ["MYR"] = "Malaysia (MYR)",
            ["MXN"] = "Mexico (MXN)",
            ["COP"] = "Colombia (COP)",
            ["PEN"] = "Peru (PEN)",
            ["CLP"] = "Chile (CLP)",
            ["KZT"] = "Kazakhstan (KZT)",
            ["ZAR"] = "Nam Phi (ZAR)",
            ["KES"] = "Kenya (KES)",
            ["GHS"] = "Ghana (GHS)",
            ["MAD"] = "Ma-rốc (MAD)",
            ["DZD"] = "Algeria (DZD)",
            ["BDT"] = "Bangladesh (BDT)",
            ["LKR"] = "Sri Lanka (LKR)",
            ["MMK"] = "Myanmar (MMK)",
            ["JPY"] = "Nhật Bản (JPY)",
            ["KRW"] = "Hàn Quốc (KRW)",
            ["TWD"] = "Đài Loan (TWD)",
            ["HKD"] = "Hồng Kông (HKD)",
            ["SGD"] = "Singapore (SGD)",
            ["AUD"] = "Úc (AUD)",
            ["CAD"] = "Canada (CAD)",
            ["GBP"] = "Anh (GBP)",
            ["EUR"] = "Châu Âu (EUR)",
            ["PLN"] = "Ba Lan (PLN)",
            ["RON"] = "Romania (RON)",
            ["HUF"] = "Hungary (HUF)",
            ["CZK"] = "Séc (CZK)",
            ["SAR"] = "Ả Rập Xê Út (SAR)",
            ["AED"] = "UAE (AED)",
            ["QAR"] = "Qatar (QAR)",
            ["KWD"] = "Kuwait (KWD)",
            ["RUB"] = "Nga (RUB)"
        };

        // Tỷ giá dự phòng dùng khi không có mạng hoặc API tỷ giá lỗi.
        private static readonly Dictionary<string, decimal> FallbackRatesPerUsd = new(StringComparer.OrdinalIgnoreCase)
        {
            ["USD"] = 1m,
            ["TRY"] = 50.8m,
            ["INR"] = 92.5m,
            ["NGN"] = 1440m,
            ["PKR"] = 278m,
            ["IQD"] = 1310m,
            ["VND"] = 25400m,
            ["EGP"] = 50.5m,
            ["IDR"] = 16200m,
            ["BRL"] = 5.8m,
            ["ARS"] = 1050m,
            ["UAH"] = 41.5m,
            ["PHP"] = 58m,
            ["THB"] = 34.5m,
            ["MYR"] = 4.45m,
            ["MXN"] = 20.2m,
            ["COP"] = 4350m,
            ["PEN"] = 3.75m,
            ["CLP"] = 970m,
            ["KZT"] = 520m,
            ["ZAR"] = 18.1m,
            ["KES"] = 129m,
            ["GHS"] = 15.5m,
            ["MAD"] = 10m,
            ["DZD"] = 134m,
            ["BDT"] = 120m,
            ["LKR"] = 295m,
            ["JPY"] = 152m,
            ["KRW"] = 1400m,
            ["TWD"] = 32.5m,
            ["HKD"] = 7.78m,
            ["SGD"] = 1.34m,
            ["AUD"] = 1.54m,
            ["CAD"] = 1.40m,
            ["GBP"] = 0.79m,
            ["EUR"] = 0.95m,
            ["PLN"] = 4.05m,
            ["RON"] = 4.72m,
            ["HUF"] = 390m,
            ["CZK"] = 24m,
            ["SAR"] = 3.75m,
            ["AED"] = 3.67m,
            ["RUB"] = 98m
        };

        internal static string DescribeCountry(string currency)
        {
            if (string.IsNullOrWhiteSpace(currency)) return "Không rõ";
            return CurrencyCountries.TryGetValue(currency.Trim(), out string label)
                ? label
                : currency.Trim().ToUpperInvariant();
        }

        internal static UsdRateSnapshot GetSnapshot()
        {
            lock (CacheLock)
            {
                if (_memoryCache != null && (DateTime.UtcNow - _memoryLoadedUtc) < TimeSpan.FromHours(6))
                    return _memoryCache;
            }

            string cacheFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ToolADB", "Cache", "usd_rates.json");

            if (TryFetchLiveSnapshot(cacheFile, out UsdRateSnapshot live))
                return CacheInMemory(live);

            if (TryLoadDiskSnapshot(cacheFile, out UsdRateSnapshot disk))
                return CacheInMemory(disk);

            return CacheInMemory(new UsdRateSnapshot
            {
                RatesPerUsd = new Dictionary<string, decimal>(FallbackRatesPerUsd, StringComparer.OrdinalIgnoreCase),
                IsLive = false,
                SourceNote = "Tỷ giá dự phòng offline"
            });
        }

        internal static decimal? ToUsd(long priceAmountMicros, string currency, UsdRateSnapshot snapshot)
        {
            if (priceAmountMicros < 0 || string.IsNullOrWhiteSpace(currency) || snapshot?.RatesPerUsd == null)
                return null;
            if (priceAmountMicros == 0)
                return 0m;
            if (!snapshot.RatesPerUsd.TryGetValue(currency.Trim(), out decimal perUsd) || perUsd <= 0m)
                return null;

            return (priceAmountMicros / 1_000_000m) / perUsd;
        }

        internal static string FormatUsd(decimal? usd)
        {
            if (!usd.HasValue) return "—";
            if (usd.Value == 0m) return "$0.00";
            return usd.Value < 1m
                ? "$" + usd.Value.ToString("0.000", CultureInfo.InvariantCulture)
                : "$" + usd.Value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static UsdRateSnapshot CacheInMemory(UsdRateSnapshot snapshot)
        {
            lock (CacheLock)
            {
                _memoryCache = snapshot;
                _memoryLoadedUtc = DateTime.UtcNow;
            }
            return snapshot;
        }

        private static bool TryFetchLiveSnapshot(string cacheFile, out UsdRateSnapshot snapshot)
        {
            snapshot = null;
            try
            {
                string json = Http.GetStringAsync("https://open.er-api.com/v6/latest/USD").GetAwaiter().GetResult();
                var parsed = ParseRateJson(json, isLive: true, $"Tỷ giá live ({DateTime.Now:HH:mm dd/MM})");
                if (parsed == null) return false;

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
                    File.WriteAllText(cacheFile, json, new UTF8Encoding(false));
                }
                catch { }

                snapshot = parsed;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryLoadDiskSnapshot(string cacheFile, out UsdRateSnapshot snapshot)
        {
            snapshot = null;
            try
            {
                if (!File.Exists(cacheFile)) return false;
                string json = File.ReadAllText(cacheFile, Encoding.UTF8);
                DateTime mtime = File.GetLastWriteTime(cacheFile);
                snapshot = ParseRateJson(json, isLive: false, $"Tỷ giá cache ({mtime:HH:mm dd/MM})");
                return snapshot != null;
            }
            catch
            {
                return false;
            }
        }

        private static UsdRateSnapshot ParseRateJson(string json, bool isLive, string sourceNote)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("rates", out JsonElement ratesEl) || ratesEl.ValueKind != JsonValueKind.Object)
                return null;

            var merged = new Dictionary<string, decimal>(FallbackRatesPerUsd, StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty prop in ratesEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDecimal(out decimal val) && val > 0m)
                    merged[prop.Name] = val;
            }
            return new UsdRateSnapshot
            {
                RatesPerUsd = merged,
                IsLive = isLive,
                SourceNote = sourceNote
            };
        }
    }
}
