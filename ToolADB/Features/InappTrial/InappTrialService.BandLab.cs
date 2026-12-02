using System.Text.Json.Nodes;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        private const string BandLabPackage = "com.bandlab.bandlab";
        private const string BandLabProSku = "bandlab.membership";
        private const string BandLabMonthlyBasePlan = "bandlab-membership-basic";
        private const string BandLabAnnualBasePlan = "bandlab-membership-basic-annual";

        private static readonly string[] BandLabMonthlyOfferIds =
        {
            "3-month-discount"
        };

        private static readonly string[] BandLabAnnualOfferIds =
        {
            "upgrade-annual",
            "bfd-2025-extra",
            "global-99",
            "abandon-annual",
            "churn-flow-25",
            "4july-2025-annual",
            "automix-private-annual",
            "campaign-offer-70",
            "campaign-offer-79"
        };

        /// <summary>
        /// Ghim ưu đãi BandLab Pro 3 tháng đầu (3-month-discount: vd TRY 169.99/T, ₦4,400/T, ₹340/T).
        /// </summary>
        private string PatchBandLabPro3Months(string serial) =>
            PinBandLabOffer(
                serial,
                BandLabMonthlyBasePlan,
                BandLabMonthlyOfferIds,
                "Pro 3T (3-month-discount)",
                "Monthly");

        /// <summary>
        /// Ghim ưu đãi BandLab Pro Năm rẻ nhất theo vùng (upgrade-annual: vd TRY 2,889.99, ₦70,000, ₹3,900).
        /// </summary>
        private string PatchBandLabProAnnual(string serial) =>
            PinBandLabOffer(
                serial,
                BandLabAnnualBasePlan,
                BandLabAnnualOfferIds,
                "Pro Năm (ưu đãi năm đầu)",
                "Annual");

        private string PinBandLabOffer(
            string serial,
            string targetBasePlanId,
            string[] preferredOfferIds,
            string label,
            string paywallOptionLabel)
        {
            string matchedOfferId = null;
            string matchedPriceSummary = null;

            string result = RunOfferTransform(
                serial,
                BandLabPackage,
                (_, srcOffers) =>
                {
                    JsonObject targetOffer = FindPreferredOfferForBasePlan(srcOffers, targetBasePlanId, preferredOfferIds);
                    if (targetOffer == null)
                        return (null, null);

                    matchedOfferId = targetOffer["offerId"]?.GetValue<string>() ?? string.Empty;
                    matchedPriceSummary = FormatFirstPhaseSummary(targetOffer);

                    // BandLab (Purchasely SDK) bỏ qua mọi offer chứa tag "ignore-offer".
                    // Khi xóa "ignore-offer" và chỉ giữ duy nhất offer mục tiêu trên targetBasePlanId,
                    // GoogleStore.java fallback đúng vào offerToken của ưu đãi này.
                    StripOfferTag(targetOffer, "ignore-offer");

                    var kept = new JsonArray();
                    bool insertedTarget = false;
                    foreach (JsonNode node in srcOffers)
                    {
                        if (node is not JsonObject obj) continue;
                        string bp = obj["basePlanId"]?.GetValue<string>() ?? string.Empty;
                        if (string.Equals(bp, targetBasePlanId, StringComparison.Ordinal))
                        {
                            if (!insertedTarget)
                            {
                                kept.Add(targetOffer);
                                insertedTarget = true;
                            }
                        }
                        else
                        {
                            kept.Add(obj.DeepClone());
                        }
                    }

                    return (kept, "bandlab_pin");
                },
                (_, _, counts) =>
                {
                    if (counts.GetValueOrDefault("bandlab_pin") == 0)
                        return null;
                    string priceNote = string.IsNullOrEmpty(matchedPriceSummary) ? "" : $" [{matchedPriceSummary}]";
                    return $"🎵 BandLab {label}: đã ghim '{matchedOfferId}'{priceNote}. Vào app bấm Get 👑 → chọn {paywallOptionLabel} (giá ưu đãi hiện trên sheet Google Play).";
                },
                skuIdFilter: BandLabProSku,
                relaunchApp: true,
                throwIfNotFound: true);

            if (string.IsNullOrEmpty(result))
                throw new InvalidDataException(
                    $"Không tìm thấy ưu đãi BandLab ({string.Join(", ", preferredOfferIds)}) trong cache Billing. Hãy mở BandLab → bấm nút Get 👑 một lần rồi thử lại.");

            return result;
        }

        private static JsonObject FindPreferredOfferForBasePlan(JsonArray srcOffers, string basePlanId, string[] preferredIds)
        {
            foreach (string preferredId in preferredIds)
            {
                foreach (JsonNode node in srcOffers)
                {
                    if (node is not JsonObject obj) continue;
                    string bp = obj["basePlanId"]?.GetValue<string>() ?? string.Empty;
                    string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                    if (string.Equals(bp, basePlanId, StringComparison.Ordinal) &&
                        string.Equals(oid, preferredId, StringComparison.Ordinal))
                    {
                        return (JsonObject)obj.DeepClone();
                    }
                }
            }
            return null;
        }

        private static void StripOfferTag(JsonObject offer, string tagToRemove)
        {
            if (offer["offerTags"] is not JsonArray tags)
                return;

            var cleaned = new JsonArray();
            foreach (JsonNode t in tags)
            {
                string val = t?.GetValue<string>();
                if (!string.IsNullOrEmpty(val) && !string.Equals(val, tagToRemove, StringComparison.Ordinal))
                    cleaned.Add(val);
            }
            offer["offerTags"] = cleaned;
        }

        private static string FormatFirstPhaseSummary(JsonObject offer)
        {
            JsonArray phases = (offer["pricingPhases"] as JsonArray)
                ?? (offer["pricingPhases"]?["pricingPhaseList"] as JsonArray);
            if (phases == null || phases.Count == 0)
                return string.Empty;

            string price = phases[0]?["formattedPrice"]?.GetValue<string>() ?? string.Empty;
            string period = phases[0]?["billingPeriod"]?.GetValue<string>() ?? string.Empty;
            int cycles = phases[0]?["billingCycleCount"]?.GetValue<int>() ?? 0;
            if (string.IsNullOrEmpty(price))
                return string.Empty;

            return cycles > 1 ? $"{price}/{period} × {cycles}" : $"{price}/{period}";
        }
    }
}
