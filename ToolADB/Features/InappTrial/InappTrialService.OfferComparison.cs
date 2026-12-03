using System.Globalization;
using System.Text.RegularExpressions;

namespace ToolAdb.Features.InappTrial
{
    internal sealed class OfferComparisonRow
    {
        public string Badge { get; set; }
        public string Country { get; set; }
        public string Serial { get; set; }
        public string AccountName { get; set; }
        public string ProductType { get; set; }
        public string PlanCategory { get; set; }
        public int PlanOrder { get; set; }
        public string OfferKind { get; set; }
        public string ProductId { get; set; }
        public string BasePlanId { get; set; }
        public string ProductTitle { get; set; }
        public string OfferId { get; set; }
        public string FirstPhaseText { get; set; }
        public string FirstPhaseUsdText { get; set; }
        public decimal? FirstPhaseUsd { get; set; }
        public string RenewalText { get; set; }
        public string RenewalUsdText { get; set; }
        public decimal? RenewalUsd { get; set; }
        public decimal? CompareUsd { get; set; }
        public int? DiscountPercent { get; set; }
        public string DiscountText { get; set; }
        public string OfferTags { get; set; }
        public bool IsCheapestInCategory { get; set; }
        public bool IsPromoOffer { get; set; }
    }

    internal static class OfferComparisonBuilder
    {
        internal static List<OfferComparisonRow> BuildRows(List<BillingOfferInfo> offers, UsdRateSnapshot rates)
        {
            var rows = new List<OfferComparisonRow>();
            if (offers == null || offers.Count == 0) return rows;

            // Tra giá gốc theo (Serial, Account, ProductId, BasePlanId) để tính % giảm cho từng offer.
            var baseLookup = new Dictionary<string, BillingOfferInfo>(StringComparer.Ordinal);
            foreach (BillingOfferInfo phase in offers)
            {
                if (!string.Equals(phase.OfferId, "(base plan)", StringComparison.Ordinal)) continue;
                string key = BaseKey(phase);
                if (!baseLookup.ContainsKey(key) || phase.Phase == 1)
                    baseLookup[key] = phase;
            }

            var grouped = offers.GroupBy(x => string.Join("\u001f",
                x.Serial ?? "", x.AccountName ?? "", x.ProductType ?? "", x.ProductId ?? "",
                x.BasePlanId ?? "", x.OfferId ?? "", x.OfferTags ?? ""));

            foreach (IGrouping<string, BillingOfferInfo> group in grouped)
            {
                List<BillingOfferInfo> phases = group.OrderBy(p => p.Phase).ToList();
                BillingOfferInfo first = phases[0];
                BillingOfferInfo renew = phases.Count > 1 ? phases[phases.Count - 1] : null;
                BillingOfferInfo paidPromo = phases.FirstOrDefault(p => p.PriceAmountMicros > 0) ?? first;
                bool isOneTime = !string.Equals(first.ProductType, "subs", StringComparison.OrdinalIgnoreCase) &&
                    phases.All(p => string.IsNullOrEmpty(p.BillingPeriod));

                (string planCategory, int planOrder) = ClassifyPlan(first, renew, isOneTime);
                int? discountPercent = ComputeDiscountPercent(first, paidPromo, renew, baseLookup);
                string offerKind = ClassifyOfferKind(first, phases, isOneTime, discountPercent);

                decimal? firstUsd = UsdExchangeRates.ToUsd(first.PriceAmountMicros, first.Currency, rates);
                decimal? renewUsd = renew != null
                    ? UsdExchangeRates.ToUsd(renew.PriceAmountMicros, renew.Currency, rates)
                    : null;

                // Với Free Trial ($0 kỳ đầu), dùng giá kỳ trả phí tiếp theo / gia hạn để xếp hạng tránh đánh dấu nhầm là "rẻ nhất".
                decimal? paidPromoUsd = UsdExchangeRates.ToUsd(paidPromo.PriceAmountMicros, paidPromo.Currency, rates);
                decimal? compareUsd = first.PriceAmountMicros == 0
                    ? (paidPromo.PriceAmountMicros > 0 ? paidPromoUsd : renewUsd)
                    : firstUsd;

                string firstText = phases.Count >= 3 && first.PriceAmountMicros == 0 && paidPromo != renew
                    ? $"{FormatPhasePrice(first)} → {FormatPhasePrice(paidPromo)}"
                    : FormatPhasePrice(first);
                string firstUsdText = phases.Count >= 3 && first.PriceAmountMicros == 0 && paidPromo != renew
                    ? $"$0 → {FormatUsdCell(paidPromo, paidPromoUsd)}"
                    : FormatUsdCell(first, firstUsd);

                bool isPromo = !isOneTime && !string.Equals(first.OfferId, "(base plan)", StringComparison.Ordinal) ||
                    isOneTime && !string.Equals(first.OfferId, "(one-time)", StringComparison.Ordinal) ||
                    discountPercent.HasValue && discountPercent.Value > 0;

                rows.Add(new OfferComparisonRow
                {
                    Badge = string.Empty,
                    Country = UsdExchangeRates.DescribeCountry(first.Currency),
                    Serial = first.Serial ?? "",
                    AccountName = first.AccountName ?? "",
                    ProductType = first.ProductType ?? "",
                    PlanCategory = planCategory,
                    PlanOrder = planOrder,
                    OfferKind = offerKind,
                    ProductId = first.ProductId ?? "",
                    BasePlanId = first.BasePlanId ?? "",
                    ProductTitle = first.ProductTitle ?? "",
                    OfferId = first.OfferId ?? "",
                    FirstPhaseText = firstText,
                    FirstPhaseUsd = firstUsd,
                    FirstPhaseUsdText = firstUsdText,
                    RenewalText = renew != null ? FormatPhasePrice(renew) : "—",
                    RenewalUsd = renewUsd,
                    RenewalUsdText = renew != null ? FormatUsdCell(renew, renewUsd) : "—",
                    CompareUsd = compareUsd,
                    DiscountPercent = discountPercent,
                    DiscountText = discountPercent.HasValue && discountPercent.Value > 0 ? $"-{discountPercent.Value}%" : "—",
                    OfferTags = first.OfferTags ?? "",
                    IsPromoOffer = isPromo
                });
            }

            MarkCheapestByCategory(rows);

            return rows
                .OrderBy(r => r.PlanOrder)
                .ThenBy(r => r.CompareUsd ?? decimal.MaxValue)
                .ThenBy(r => r.Country, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.ProductId, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void MarkCheapestByCategory(List<OfferComparisonRow> rows)
        {
            foreach (IGrouping<string, OfferComparisonRow> cat in rows.GroupBy(r => r.PlanCategory))
            {
                decimal? minUsd = cat
                    .Where(r => r.CompareUsd.HasValue && r.CompareUsd.Value > 0m)
                    .Select(r => r.CompareUsd)
                    .Min();

                foreach (OfferComparisonRow row in cat)
                {
                    if (minUsd.HasValue && row.CompareUsd.HasValue && Math.Abs(row.CompareUsd.Value - minUsd.Value) < 0.0005m)
                    {
                        row.IsCheapestInCategory = true;
                        row.Badge = "🏆 Rẻ nhất";
                    }
                    else if (row.DiscountPercent.HasValue && row.DiscountPercent.Value > 0)
                    {
                        row.Badge = $"-{row.DiscountPercent.Value}%";
                    }
                }
            }
        }

        private static (string Label, int Order) ClassifyPlan(BillingOfferInfo first, BillingOfferInfo renew, bool isOneTime)
        {
            if (isOneTime) return ("Mua 1 lần", 7);

            string period = !string.IsNullOrEmpty(renew?.BillingPeriod) ? renew.BillingPeriod : first.BillingPeriod;
            (string byPeriod, int order) = ClassifyIsoPeriod(period);
            if (byPeriod != null) return (byPeriod, order);

            string hint = ((first.BasePlanId ?? "") + " " + (first.ProductId ?? "") + " " + (first.ProductTitle ?? "")).ToLowerInvariant();
            if (ContainsAny(hint, "lifetime", "forever", "permanent", "vinh_vien")) return ("Mua 1 lần", 7);
            if (ContainsAny(hint, "annual", "year", "_yr", "-yr", "1y", "12m")) return ("Năm", 1);
            if (ContainsAny(hint, "6m", "6_month", "half_year", "semiannual")) return ("6 Tháng", 2);
            if (ContainsAny(hint, "quarter", "3m", "3_month")) return ("Quý", 3);
            if (ContainsAny(hint, "month", "_mo", "-mo", "1m")) return ("Tháng", 4);
            if (ContainsAny(hint, "week", "_wk", "-wk", "1w")) return ("Tuần", 5);
            if (ContainsAny(hint, "day", "daily")) return ("Ngày", 6);
            return ("Khác", 8);
        }

        private static (string Label, int Order) ClassifyIsoPeriod(string period)
        {
            if (string.IsNullOrWhiteSpace(period)) return (null, 8);
            Match m = Regex.Match(period.Trim().ToUpperInvariant(), @"^P(\d+)([DWMY])$");
            if (!m.Success) return (null, 8);

            int count = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            char unit = m.Groups[2].Value[0];
            if (unit == 'Y' || (unit == 'M' && count >= 12 && count % 12 == 0)) return ("Năm", 1);
            if (unit == 'M' && count == 6) return ("6 Tháng", 2);
            if (unit == 'M' && count == 3) return ("Quý", 3);
            if (unit == 'M') return ("Tháng", 4);
            if (unit == 'W' || (unit == 'D' && count == 7)) return ("Tuần", 5);
            if (unit == 'D') return ("Ngày", 6);
            return (null, 8);
        }

        private static int? ComputeDiscountPercent(
            BillingOfferInfo first, BillingOfferInfo paidPromo, BillingOfferInfo renew,
            Dictionary<string, BillingOfferInfo> baseLookup)
        {
            if (paidPromo == null || paidPromo.PriceAmountMicros <= 0) return null;

            if (baseLookup.TryGetValue(BaseKey(first), out BillingOfferInfo basePhase) &&
                basePhase.PriceAmountMicros > paidPromo.PriceAmountMicros &&
                string.Equals(basePhase.BillingPeriod, paidPromo.BillingPeriod, StringComparison.OrdinalIgnoreCase))
            {
                int pct = (int)Math.Round((1m - (decimal)paidPromo.PriceAmountMicros / basePhase.PriceAmountMicros) * 100m);
                return pct > 0 && pct < 100 ? pct : null;
            }

            if (renew != null &&
                renew.PriceAmountMicros > paidPromo.PriceAmountMicros &&
                string.Equals(renew.BillingPeriod, paidPromo.BillingPeriod, StringComparison.OrdinalIgnoreCase))
            {
                int pct = (int)Math.Round((1m - (decimal)paidPromo.PriceAmountMicros / renew.PriceAmountMicros) * 100m);
                return pct > 0 && pct < 100 ? pct : null;
            }

            return null;
        }

        private static string ClassifyOfferKind(
            BillingOfferInfo first, List<BillingOfferInfo> phases, bool isOneTime, int? discountPercent)
        {
            if (isOneTime)
                return string.Equals(first.OfferId, "(one-time)", StringComparison.Ordinal) ? "💎 Mua 1 lần" : "🏷️ Ưu đãi mua lẻ";

            if (string.Equals(first.OfferId, "(base plan)", StringComparison.Ordinal))
                return "📦 Giá gốc";

            if (first.PriceAmountMicros == 0)
                return phases.Count > 2 || (discountPercent.HasValue && discountPercent.Value > 0)
                    ? "🎁 Trial + Giảm giá"
                    : "🎁 Free Trial";

            if (discountPercent.HasValue && discountPercent.Value > 0)
                return "🏷️ Giảm giá";

            return "🏷️ Ưu đãi khác";
        }

        private static string FormatPhasePrice(BillingOfferInfo phase)
        {
            string period = FormatPeriodVi(phase.BillingPeriod);
            string price = phase.PriceAmountMicros == 0
                ? "Miễn phí"
                : (string.IsNullOrEmpty(phase.Price) ? "—" : phase.Price);
            return string.IsNullOrEmpty(period) ? price : $"{price} / {period}";
        }

        private static string FormatUsdCell(BillingOfferInfo phase, decimal? usd)
        {
            if (phase.PriceAmountMicros == 0) return "$0.00";
            return UsdExchangeRates.FormatUsd(usd);
        }

        internal static string FormatPeriodVi(string isoPeriod)
        {
            if (string.IsNullOrWhiteSpace(isoPeriod)) return string.Empty;
            Match m = Regex.Match(isoPeriod.Trim().ToUpperInvariant(), @"^P(\d+)([DWMY])$");
            if (!m.Success) return isoPeriod;

            string count = m.Groups[1].Value;
            return m.Groups[2].Value switch
            {
                "D" => count + " ngày",
                "W" => count + " tuần",
                "M" => count + " tháng",
                "Y" => count + " năm",
                _ => isoPeriod
            };
        }

        private static string BaseKey(BillingOfferInfo p) =>
            string.Join("\u001f", p.Serial ?? "", p.AccountName ?? "", p.ProductId ?? "", p.BasePlanId ?? "");

        private static bool ContainsAny(string text, params string[] terms) =>
            terms.Any(t => text.Contains(t, StringComparison.Ordinal));
    }
}
