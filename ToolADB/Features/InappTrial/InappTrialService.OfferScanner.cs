using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ToolAdb.Features.InappTrial
{
    internal sealed class BillingOfferInfo
    {
        public string Serial { get; set; }
        public string Country { get; set; }
        public string AccountName { get; set; }
        public string PackageName { get; set; }
        public string ProductType { get; set; }
        public string ProductId { get; set; }
        public string ProductTitle { get; set; }
        public string BasePlanId { get; set; }
        public string OfferId { get; set; }
        public string OfferTags { get; set; }
        public int Phase { get; set; }
        public string Price { get; set; }
        public string UsdPrice { get; set; }
        public long PriceAmountMicros { get; set; } = -1;
        public string Currency { get; set; }
        public string BillingPeriod { get; set; }
        public string Recurrence { get; set; }
        public string CacheExpires { get; set; }
    }

    internal sealed partial class InappTrialService
    {
        internal static bool IsValidPackageName(string packageName) =>
            packageName != null && Regex.IsMatch(packageName, @"^[A-Za-z0-9_]+(?:\.[A-Za-z0-9_]+)+$");

        // Port nguyên văn ScanOffersForDevice của Inapp-Patch/PicsartToolGUI.cs (phần gọi adb):
        // cùng chuỗi lệnh, thứ tự, timeout; adb gọi qua CaptureAdb (không kiểm tra exit code) như RunAdb gốc.
        // Phần parse JSON dùng System.Text.Json thay JavaScriptSerializer (.NET Framework) nhưng giữ cùng ngữ nghĩa.
        internal List<BillingOfferInfo> ScanOffers(string serial, string packageName)
        {
            if (!IsValidPackageName(packageName))
                throw new ArgumentException("Package không hợp lệ.", nameof(packageName));

            const string playDb = PlayBillingDb;
            var result = new List<BillingOfferInfo>();
            string safeSerial = Regex.Replace(serial, @"[^A-Za-z0-9._-]", "_");
            string scanId = Guid.NewGuid().ToString("N");
            string localSql = Path.Combine(Path.GetTempPath(), "offer_scan_" + safeSerial + "_" + scanId + ".sql");
            string remoteSql = "/data/local/tmp/offer_scan_" + safeSerial + "_" + scanId + ".sql";

            try
            {
                CaptureAdb(serial, 5000, "root");
                string preflight = CaptureAdb(serial, 8000, "shell",
                    "test -f " + playDb + " && echo PLAY_DB_OK; command -v sqlite3");
                if (!preflight.Contains("PLAY_DB_OK"))
                {
                    throw new FileNotFoundException("Không tìm thấy sku_details.db của Google Play.");
                }
                if (!preflight.Contains("sqlite3"))
                {
                    throw new FileNotFoundException("Thiết bị không có sqlite3.");
                }

                string sql =
                    ".bail on\n" +
                    ".timeout 10000\n" +
                    "SELECT hex(cache_key) || '|' || hex(cache_data) || '|' || expiration_timestamp " +
                    "FROM cache_table WHERE cache_key LIKE '%callingPackageName=" + packageName + "#%' " +
                    "AND (cache_key LIKE '%skuType=subs%' OR cache_key LIKE '%skuType=inapp%') " +
                    "ORDER BY cache_key;\n";
                File.WriteAllText(localSql, sql, new UTF8Encoding(false));
                CaptureAdb(serial, 10000, "push", localSql, remoteSql);
                // Play 54.x ghi cache vào -wal; checkpoint trước khi SELECT để không sót dữ liệu mới mở paywall.
                string output = CaptureAdb(serial, 30000, "shell",
                    "sqlite3 " + playDb + " \"PRAGMA wal_checkpoint(TRUNCATE);\" >/dev/null 2>&1; " +
                    "sqlite3 " + playDb + " < " + remoteSql + "; rm -f " + remoteSql);

                foreach (string line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    ParseCacheRow(result, line, serial, packageName);

                return result
                    .GroupBy(x => string.Join("\u001f", x.Serial, x.AccountName, x.ProductType, x.ProductId, x.BasePlanId,
                        x.OfferId, x.OfferTags, x.Phase.ToString(), x.Price, x.PriceAmountMicros.ToString(), x.Currency, x.BillingPeriod, x.Recurrence))
                    .Select(g => g.First())
                    .OrderBy(x => x.ProductId).ThenBy(x => x.BasePlanId).ThenBy(x => x.OfferId).ThenBy(x => x.Phase)
                    .ToList();
            }
            finally
            {
                CaptureAdb(serial, 3000, "shell", "rm", "-f", remoteSql);
                try { if (File.Exists(localSql)) File.Delete(localSql); } catch (IOException) { }
            }
        }

        private static void ParseCacheRow(List<BillingOfferInfo> result, string line, string serial, string packageName)
        {
            string[] parts = line.Split('|', 3);
            if (parts.Length != 3) return;

            string cacheKey;
            string cacheText;
            try
            {
                cacheKey = Encoding.UTF8.GetString(Convert.FromHexString(parts[0].Trim()));
                cacheText = Encoding.UTF8.GetString(Convert.FromHexString(parts[1].Trim()));
            }
            catch (FormatException) { return; }

            string json = ExtractFirstJsonObject(cacheText);
            if (json == null) return;

            JsonDocument document;
            try { document = JsonDocument.Parse(json); }
            catch (JsonException) { return; }

            using (document)
            {
                JsonElement product = document.RootElement;
                if (product.ValueKind != JsonValueKind.Object) return;
                string expires = CacheExpirationText(parts[2].Trim());
                string accountName = ExtractAccountName(cacheKey);
                string productTitle = JsonString(product, "title", JsonString(product, "name"));
                AddSubscriptionOffers(result, product, serial, accountName, packageName, productTitle, expires);
                AddOneTimeOffers(result, product, serial, accountName, packageName, productTitle, expires);
            }
        }

        private static string ExtractAccountName(string cacheKey)
        {
            if (string.IsNullOrEmpty(cacheKey)) return string.Empty;
            Match match = Regex.Match(cacheKey, @"accountName=([^#|\r\n]+)");
            return match.Success ? match.Groups[1].Value.Trim() : string.Empty;
        }

        private static void AddSubscriptionOffers(
            List<BillingOfferInfo> result, JsonElement product, string serial, string accountName,
            string packageName, string productTitle, string expires)
        {
            string productType = JsonString(product, "type", "subs");
            string productId = JsonString(product, "productId");

            if (!product.TryGetProperty("subscriptionOfferDetails", out JsonElement offers) ||
                offers.ValueKind != JsonValueKind.Array)
            {
                if (string.Equals(productType, "subs", StringComparison.OrdinalIgnoreCase))
                    AddLegacySubscriptionPhases(result, product, serial, accountName, packageName, productId, productTitle, expires);
                return;
            }

            foreach (JsonElement offer in offers.EnumerateArray())
            {
                if (offer.ValueKind != JsonValueKind.Object) continue;
                string basePlanId = JsonString(offer, "basePlanId");
                string offerId = JsonString(offer, "offerId");
                if (string.IsNullOrEmpty(offerId)) offerId = "(base plan)";
                string tags = JsonTags(offer);

                List<JsonElement> phases = ExtractPricingPhases(offer);
                if (phases.Count == 0) phases.Add(default);

                for (int i = 0; i < phases.Count; i++)
                {
                    JsonElement phase = phases[i];
                    string currency = JsonString(phase, "priceCurrencyCode");
                    result.Add(new BillingOfferInfo
                    {
                        Serial = serial,
                        Country = UsdExchangeRates.DescribeCountry(currency),
                        AccountName = accountName,
                        PackageName = packageName,
                        ProductType = productType,
                        ProductId = productId,
                        ProductTitle = productTitle,
                        BasePlanId = basePlanId,
                        OfferId = offerId,
                        OfferTags = tags,
                        Phase = i + 1,
                        Price = JsonString(phase, "formattedPrice"),
                        PriceAmountMicros = JsonInt64(phase, "priceAmountMicros"),
                        Currency = currency,
                        BillingPeriod = JsonString(phase, "billingPeriod"),
                        Recurrence = RecurrenceText(phase),
                        CacheExpires = expires
                    });
                }
            }
        }

        private static List<JsonElement> ExtractPricingPhases(JsonElement offer)
        {
            var phases = new List<JsonElement>();
            if (!offer.TryGetProperty("pricingPhases", out JsonElement phasesElement))
                return phases;

            if (phasesElement.ValueKind == JsonValueKind.Array)
            {
                phases.AddRange(phasesElement.EnumerateArray());
                return phases;
            }

            if (phasesElement.ValueKind == JsonValueKind.Object)
            {
                // Play Billing 6/7/8 bọc mảng bên trong pricingPhases.pricingPhaseList.
                if (phasesElement.TryGetProperty("pricingPhaseList", out JsonElement phaseList) &&
                    phaseList.ValueKind == JsonValueKind.Array)
                {
                    phases.AddRange(phaseList.EnumerateArray());
                    return phases;
                }
                phases.Add(phasesElement);
            }
            return phases;
        }

        private static void AddLegacySubscriptionPhases(
            List<BillingOfferInfo> result, JsonElement product, string serial, string accountName,
            string packageName, string productId, string productTitle, string expires)
        {
            string basePrice = JsonString(product, "price");
            string currency = JsonString(product, "price_currency_code");
            long baseMicros = JsonInt64(product, "price_amount_micros");
            string subPeriod = JsonString(product, "subscriptionPeriod");
            if (string.IsNullOrEmpty(basePrice) && baseMicros < 0 && string.IsNullOrEmpty(subPeriod))
                return;

            string freeTrial = JsonString(product, "freeTrialPeriod");
            string introPrice = JsonString(product, "introductoryPrice");
            long introMicros = JsonInt64(product, "introductoryPriceAmountMicros");
            string introPeriod = JsonString(product, "introductoryPricePeriod");
            int introCycles = JsonInt(product, "introductoryPriceCycles");

            if (!string.IsNullOrEmpty(freeTrial) || !string.IsNullOrEmpty(introPrice))
            {
                int phase = 0;
                if (!string.IsNullOrEmpty(freeTrial))
                {
                    phase++;
                    result.Add(new BillingOfferInfo
                    {
                        Serial = serial, Country = UsdExchangeRates.DescribeCountry(currency), AccountName = accountName,
                        PackageName = packageName, ProductType = "subs", ProductId = productId, ProductTitle = productTitle,
                        BasePlanId = productId, OfferId = "(legacy-offer)", OfferTags = "legacy", Phase = phase,
                        Price = "Miễn phí", PriceAmountMicros = 0, Currency = currency,
                        BillingPeriod = freeTrial, Recurrence = "Một lần", CacheExpires = expires
                    });
                }
                if (!string.IsNullOrEmpty(introPrice))
                {
                    phase++;
                    result.Add(new BillingOfferInfo
                    {
                        Serial = serial, Country = UsdExchangeRates.DescribeCountry(currency), AccountName = accountName,
                        PackageName = packageName, ProductType = "subs", ProductId = productId, ProductTitle = productTitle,
                        BasePlanId = productId, OfferId = "(legacy-offer)", OfferTags = "legacy", Phase = phase,
                        Price = introPrice, PriceAmountMicros = introMicros, Currency = currency,
                        BillingPeriod = introPeriod, Recurrence = introCycles > 1 ? "Lặp " + introCycles + " kỳ" : "Một lần",
                        CacheExpires = expires
                    });
                }
                phase++;
                result.Add(new BillingOfferInfo
                {
                    Serial = serial, Country = UsdExchangeRates.DescribeCountry(currency), AccountName = accountName,
                    PackageName = packageName, ProductType = "subs", ProductId = productId, ProductTitle = productTitle,
                    BasePlanId = productId, OfferId = "(legacy-offer)", OfferTags = "legacy", Phase = phase,
                    Price = basePrice, PriceAmountMicros = baseMicros, Currency = currency,
                    BillingPeriod = subPeriod, Recurrence = "Lặp vô hạn", CacheExpires = expires
                });
            }

            result.Add(new BillingOfferInfo
            {
                Serial = serial, Country = UsdExchangeRates.DescribeCountry(currency), AccountName = accountName,
                PackageName = packageName, ProductType = "subs", ProductId = productId, ProductTitle = productTitle,
                BasePlanId = productId, OfferId = "(base plan)", OfferTags = string.Empty, Phase = 1,
                Price = basePrice, PriceAmountMicros = baseMicros, Currency = currency,
                BillingPeriod = subPeriod, Recurrence = "Lặp vô hạn", CacheExpires = expires
            });
        }

        private static void AddOneTimeOffers(
            List<BillingOfferInfo> result, JsonElement product, string serial, string accountName,
            string packageName, string productTitle, string expires)
        {
            string productType = JsonString(product, "type", "inapp");
            bool hasSubDetails = product.TryGetProperty("subscriptionOfferDetails", out JsonElement subEl) &&
                subEl.ValueKind == JsonValueKind.Array && subEl.GetArrayLength() > 0;
            bool hasOneTimeList = product.TryGetProperty("oneTimePurchaseOfferDetailsList", out JsonElement listEl) &&
                listEl.ValueKind == JsonValueKind.Array;
            bool hasSingleDetail = product.TryGetProperty("oneTimePurchaseOfferDetails", out JsonElement singleEl) &&
                singleEl.ValueKind != JsonValueKind.Null && singleEl.ValueKind != JsonValueKind.Undefined;

            var details = new List<JsonElement>();
            if (hasOneTimeList)
            {
                foreach (JsonElement el in listEl.EnumerateArray())
                {
                    if (HasOneTimePrice(el)) details.Add(el);
                }
            }

            if (hasSingleDetail)
            {
                if (singleEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement el in singleEl.EnumerateArray())
                    {
                        if (HasOneTimePrice(el)) details.Add(el);
                    }
                }
                else if (HasOneTimePrice(singleEl))
                {
                    // Play Billing 8 để oneTimePurchaseOfferDetails = {} rỗng khi dùng oneTimePurchaseOfferDetailsList.
                    details.Add(singleEl);
                }
            }

            if (!hasOneTimeList && !hasSingleDetail && !hasSubDetails &&
                !string.Equals(productType, "subs", StringComparison.OrdinalIgnoreCase) &&
                HasOneTimePrice(product))
            {
                details.Add(product);
            }

            int index = 0;
            foreach (JsonElement detail in details)
            {
                string price = JsonString(detail, "formattedPrice", JsonString(detail, "price"));
                long micros = JsonInt64(detail, "priceAmountMicros", JsonInt64(detail, "price_amount_micros"));
                if (string.IsNullOrEmpty(price) && micros < 0) continue;

                index++;
                string offerId = JsonString(detail, "offerId");
                if (string.IsNullOrEmpty(offerId)) offerId = "(one-time)";
                string currency = JsonString(detail, "priceCurrencyCode", JsonString(detail, "price_currency_code"));
                string tags = JsonTags(detail);
                result.Add(new BillingOfferInfo
                {
                    Serial = serial,
                    Country = UsdExchangeRates.DescribeCountry(currency),
                    AccountName = accountName,
                    PackageName = packageName,
                    ProductType = productType,
                    ProductId = JsonString(product, "productId"),
                    ProductTitle = productTitle,
                    BasePlanId = JsonString(detail, "purchaseOptionId"),
                    OfferId = offerId,
                    OfferTags = tags,
                    Phase = index,
                    Price = price,
                    PriceAmountMicros = micros,
                    Currency = currency,
                    BillingPeriod = string.Empty,
                    Recurrence = "Một lần",
                    CacheExpires = expires
                });
            }
        }

        private static bool HasOneTimePrice(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object) return false;
            return !string.IsNullOrEmpty(JsonString(element, "formattedPrice", JsonString(element, "price"))) ||
                JsonInt64(element, "priceAmountMicros", JsonInt64(element, "price_amount_micros")) >= 0;
        }

        private static string JsonString(JsonElement element, string key, string fallback = "")
        {
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out JsonElement value))
            {
                if (value.ValueKind == JsonValueKind.String) return value.GetString();
                if (value.ValueKind != JsonValueKind.Null && value.ValueKind != JsonValueKind.Undefined)
                    return value.ToString();
            }
            return fallback;
        }

        private static int JsonInt(JsonElement element, string key)
        {
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out JsonElement value))
            {
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)) return number;
                if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    return parsed;
            }
            return 0;
        }

        private static long JsonInt64(JsonElement element, string key, long fallback = -1)
        {
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out JsonElement value))
            {
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number)) return number;
                if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
                    return parsed;
            }
            return fallback;
        }

        private static string JsonTags(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("offerTags", out JsonElement tags))
                return string.Empty;
            if (tags.ValueKind == JsonValueKind.String) return tags.GetString() ?? string.Empty;
            if (tags.ValueKind != JsonValueKind.Array) return string.Empty;
            return string.Join(", ", tags.EnumerateArray()
                .Where(t => t.ValueKind == JsonValueKind.String)
                .Select(t => t.GetString())
                .Where(t => !string.IsNullOrEmpty(t)));
        }

        private static string RecurrenceText(JsonElement phase)
        {
            int mode = JsonInt(phase, "recurrenceMode");
            int cycles = JsonInt(phase, "billingCycleCount");
            if (mode == 1) return "Lặp vô hạn";
            if (mode == 2) return cycles > 0 ? "Lặp " + cycles + " kỳ" : "Lặp hữu hạn";
            if (mode == 3) return "Một lần";
            return mode == 0 ? string.Empty : "Mode " + mode;
        }

        private static string CacheExpirationText(string milliseconds)
        {
            if (!long.TryParse(milliseconds, out long value) || value <= 0) return string.Empty;
            try
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(value).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            }
            catch (ArgumentOutOfRangeException)
            {
                return milliseconds;
            }
        }

        private static string ExtractFirstJsonObject(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int start = text.IndexOf('{');
            if (start < 0) return null;

            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }

                if (c == '"') inString = true;
                else if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(start, i - start + 1);
                }
            }
            return null;
        }

        internal static void PopulateUsdValues(List<BillingOfferInfo> offers, UsdRateSnapshot rates)
        {
            if (offers == null || rates == null) return;
            foreach (BillingOfferInfo item in offers)
            {
                if (string.IsNullOrEmpty(item.Country))
                    item.Country = UsdExchangeRates.DescribeCountry(item.Currency);
                decimal? usd = UsdExchangeRates.ToUsd(item.PriceAmountMicros, item.Currency, rates);
                item.UsdPrice = UsdExchangeRates.FormatUsd(usd);
            }
        }

        internal static string SaveOfferReport(List<BillingOfferInfo> offers, string packageName, UsdRateSnapshot rates = null)
        {
            PopulateUsdValues(offers, rates ?? UsdExchangeRates.GetSnapshot());

            string safePackage = Regex.Replace(packageName, @"[^A-Za-z0-9._-]", "_");
            string reportDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ToolADB", "Reports", "Offers");
            Directory.CreateDirectory(reportDir);
            string path = Path.Combine(reportDir, DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + safePackage + ".csv");
            var csv = new StringBuilder();
            csv.AppendLine("Serial,Country,Account,Package,Type,ProductId,Title,BasePlanId,OfferId,OfferTags,Phase,Price,PriceUsd,PriceMicros,Currency,BillingPeriod,Recurrence,CacheExpires");
            foreach (BillingOfferInfo item in offers)
            {
                csv.AppendLine(string.Join(",",
                    Csv(item.Serial), Csv(item.Country), Csv(item.AccountName), Csv(item.PackageName),
                    Csv(item.ProductType), Csv(item.ProductId), Csv(item.ProductTitle),
                    Csv(item.BasePlanId), Csv(item.OfferId), Csv(item.OfferTags), item.Phase.ToString(),
                    Csv(item.Price), Csv(item.UsdPrice), item.PriceAmountMicros >= 0 ? item.PriceAmountMicros.ToString(CultureInfo.InvariantCulture) : "",
                    Csv(item.Currency), Csv(item.BillingPeriod), Csv(item.Recurrence),
                    Csv(item.CacheExpires)));
            }
            File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
            return path;
        }

        private static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }
}
