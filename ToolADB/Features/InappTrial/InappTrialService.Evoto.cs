using System.Text.Json.Nodes;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        private const string EvotoPackage = "com.truesight.evoto";
        private const string EvotoNoTrialSku = "com.evoto.subscription.1008";
        private const string EvotoTrialSku = "com.evoto.subscription.1009";
        private const string EvotoAnnualBasePlan = "evoto-phone-annual-subscription";
        private const string EvotoMonthlyBasePlan = "evoto-phone-monthly-subscription";

        private static readonly string[] EvotoAnnualOfferIds =
        {
            "annual-subscription-discount-2026-black-friday",
            "annual-subscription-special-offer"
        };

        /// <summary>
        /// Ghim gói năm ưu đãi (2,999.99 TRY / 14,900 PKR...) không trial cho Evoto:
        /// bỏ offer trial trên SKU 1009 để WebView tự chuyển sang SKU 1008,
        /// đồng thời xóa offerId của offer giảm giá trên SKU 1008 để khớp Base Plan.
        /// </summary>
        private string PatchEvotoAnnualNoTrial(string serial)
        {
            string matchedOfferId = null;
            string matchedPriceSummary = null;

            string result = RunOfferTransform(
                serial,
                EvotoPackage,
                (product, srcOffers) =>
                {
                    string productId = product["productId"]?.GetValue<string>() ?? string.Empty;
                    if (string.Equals(productId, EvotoNoTrialSku, StringComparison.Ordinal))
                        return TransformEvotoNoTrialSku(srcOffers, out matchedOfferId, out matchedPriceSummary);

                    if (string.Equals(productId, EvotoTrialSku, StringComparison.Ordinal))
                        return TransformEvotoTrialSku(srcOffers);

                    return (null, null);
                },
                (_, _, counts) =>
                {
                    if (counts.GetValueOrDefault("evoto_1008") == 0 || counts.GetValueOrDefault("evoto_1009") == 0)
                        return null;

                    string offerNote = string.IsNullOrEmpty(matchedOfferId) ? "annual-discount" : matchedOfferId;
                    string priceNote = string.IsNullOrEmpty(matchedPriceSummary) ? "" : $" [{matchedPriceSummary}]";
                    return $"📸 Evoto Năm (bỏ trial): đã ghim '{offerNote}'{priceNote} và mở lại app. Vào màn nâng cấp → bấm Subscribe Now.";
                },
                relaunchApp: true,
                throwIfNotFound: true);

            if (string.IsNullOrEmpty(result))
            {
                throw new InvalidDataException(
                    "Chưa đủ dữ liệu offer Evoto (cần cả SKU 1008 ưu đãi và 1009 base plan) trong cache Google Play. " +
                    "Hãy mở Evoto → vào màn hình mua gói một lần rồi thử lại.");
            }

            return result;
        }

        private static (JsonArray filtered, string note) TransformEvotoNoTrialSku(
            JsonArray srcOffers,
            out string matchedOfferId,
            out string matchedPriceSummary)
        {
            JsonObject pickedAnnual = FindPreferredOfferForBasePlan(srcOffers, EvotoAnnualBasePlan, EvotoAnnualOfferIds)
                ?? FindAlreadyStrippedDiscountOffer(srcOffers, EvotoAnnualBasePlan);
            if (pickedAnnual == null || HasFreePricingPhase(pickedAnnual))
            {
                matchedOfferId = null;
                matchedPriceSummary = null;
                return (null, null);
            }

            matchedOfferId = pickedAnnual["offerId"]?.GetValue<string>() ?? string.Empty;
            matchedPriceSummary = FormatFirstPhaseSummary(pickedAnnual);
            pickedAnnual.Remove("offerId");

            var kept = new JsonArray { pickedAnnual };
            JsonObject monthlyBase = FindBaseOfferMatching(srcOffers, EvotoMonthlyBasePlan, obj => !HasFreePricingPhase(obj));
            if (monthlyBase != null)
                kept.Add(monthlyBase);

            return (kept, "evoto_1008");
        }

        private static (JsonArray filtered, string note) TransformEvotoTrialSku(JsonArray srcOffers)
        {
            JsonObject annualBase = FindBaseOfferMatching(srcOffers, EvotoAnnualBasePlan, obj => !HasFreePricingPhase(obj));
            if (annualBase == null)
                return (null, null);

            return (new JsonArray { annualBase }, "evoto_1009");
        }

        private static JsonObject FindAlreadyStrippedDiscountOffer(JsonArray srcOffers, string basePlanId) =>
            FindBaseOfferMatching(srcOffers, basePlanId, IsDiscountedMultiPhaseOffer);

        private static JsonObject FindBaseOfferMatching(
            JsonArray srcOffers,
            string basePlanId,
            Func<JsonObject, bool> predicate)
        {
            foreach (JsonNode node in srcOffers)
            {
                if (node is not JsonObject obj) continue;
                string bp = obj["basePlanId"]?.GetValue<string>() ?? string.Empty;
                string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                if (string.Equals(bp, basePlanId, StringComparison.Ordinal) &&
                    string.IsNullOrEmpty(oid) &&
                    predicate(obj))
                {
                    return (JsonObject)obj.DeepClone();
                }
            }
            return null;
        }
    }
}
