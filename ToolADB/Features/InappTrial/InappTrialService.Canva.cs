using System.Text.Json.Nodes;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        // Thứ tự ưu tiên offer giảm 50% cho từng SKU monthly (mới 2026 thu từng tháng x3 -> dự phòng/legacy).
        private static readonly string[] Canva50OffOfferIds =
        {
            "pro-solo-v2-monthly-ghc-2026-3m-50pc",
            "pro-solo-v2-monthly-ramadan-2026-3m-50pc",
            "pro-solo-v2-monthly-ghc-2025-3m-50pc",
            "pro-solo-v2-monthly-ghc-2026-3m50p",
            "business-monthly-ghc-2026-3m-50pc",
            "business-monthly-ghc-2025-3m-50pc",
            "business-monthly-ghc-2026-3m50p"
        };

        private const string CanvaPackage = "com.canva.editor";

        /// <summary>
        /// Bật ưu đãi Canva giảm 50% (3 tháng) cho cả Pro và Business trong cache Google Play Billing.
        /// </summary>
        private string PatchCanva50Off(string serial)
        {
            long nowMs = GetDeviceEpochMs(serial);
            long minFreshExpMs = nowMs > 0 ? nowMs + 15_000 : 0;

            if (!HasFreshSubsCache(serial, CanvaPackage, minFreshExpMs))
            {
                ClearExpiredSubsCache(serial, CanvaPackage, minFreshExpMs);
                CaptureAdb(serial, 8000, "shell", $"monkey -p {CanvaPackage} -c android.intent.category.LAUNCHER 1");
                bool loaded = false;
                for (int i = 0; i < 15; i++)
                {
                    Thread.Sleep(600);
                    if (HasFreshSubsCache(serial, CanvaPackage, minFreshExpMs))
                    {
                        Thread.Sleep(600);
                        loaded = true;
                        break;
                    }
                }
                if (!loaded)
                    throw new InvalidDataException("Cache Billing của Canva chưa có hoặc đã hết hạn TTL 2h (đã dọn sạch & mở lại app). Hãy vào Canva bấm 'Try it free' / 'Upgrade' một lần rồi chạy lại.");
            }

            // Trên tài khoản mới chưa dùng trial, nếu còn freetrial hoặc base plan (offerTags: []) thì Canva ưu tiên chúng
            // thay vì offer giảm 50% (tag "pub"). Dùng RunOfferTransform (có snapshot + Play 54.x protobuf) để:
            // - Ở Pro/Business Monthly: chỉ giữ DUY NHẤT offer giảm 50% mục tiêu với offerTags=["pub"].
            // - Ở các SKU khác (Yearly / Pro Lite): chỉ giữ base plan, bỏ freetrial/ocs để không bị nhảy về màn 14 ngày trial.
            var seenOffers = new List<string>();
            return RunOfferTransform(
                serial,
                CanvaPackage,
                (srcProduct, srcOffers) =>
                {
                    string productId = srcProduct["productId"]?.GetValue<string>() ?? string.Empty;
                    foreach (JsonNode node in srcOffers)
                    {
                        if (node is not JsonObject obj) continue;
                        string id = obj["offerId"]?.GetValue<string>() ?? "(base)";
                        seenOffers.Add($"{productId}:{id}");
                    }

                    JsonObject targetOffer = FindPreferredOffer(srcOffers, Canva50OffOfferIds)
                        ?? FindFallback50OffMonthlyOffer(productId, srcOffers);
                    if (targetOffer != null)
                    {
                        targetOffer["offerTags"] = new JsonArray { "pub" };
                        string oid = targetOffer["offerId"]?.GetValue<string>() ?? string.Empty;
                        string bucket = oid.EndsWith("3m50p", StringComparison.Ordinal) ? "canva50_3m" : "canva50_monthly";
                        return (new JsonArray { targetOffer }, bucket);
                    }

                    JsonArray baseOnly = FilterSubscriptionOffers(srcOffers, winbackMode: false, out string _);
                    return (baseOnly, "base");
                },
                (updatedRows, totalRows, counts) =>
                {
                    int hitsMonthly = counts.GetValueOrDefault("canva50_monthly");
                    int hits3m = counts.GetValueOrDefault("canva50_3m");
                    int hits50 = hitsMonthly + hits3m;
                    if (hits50 == 0)
                    {
                        string found = seenOffers.Count > 0 ? " Đang có: " + string.Join(", ", seenOffers.Take(8)) : string.Empty;
                        throw new InvalidDataException("Không tìm thấy offer giảm 50% phù hợp của Canva trong cache Billing. Hãy mở Canva -> bấm 'Try it free' / 'Upgrade' một lần rồi chạy lại." + found);
                    }
                    string modeLabel = hitsMonthly > 0 && hits3m == 0
                        ? "thu từng tháng x3"
                        : hits3m > 0 && hitsMonthly == 0
                            ? "trả 1 lần 3 tháng"
                            : "3 tháng";
                    return $"🎨 Đã bật ưu đãi Canva 50% ({modeLabel}): {hits50} SKU giảm 50%, cập nhật {updatedRows}/{totalRows} SKU. Vào Canva bấm 'Upgrade your plan' để nhận ưu đãi.";
                },
                minExpirationMs: minFreshExpMs);
        }

        private static JsonObject FindFallback50OffMonthlyOffer(string productId, JsonArray srcOffers)
        {
            if (!productId.Contains("monthly", StringComparison.OrdinalIgnoreCase))
                return null;

            foreach (JsonNode node in srcOffers)
            {
                if (node is not JsonObject obj) continue;
                string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                if (string.IsNullOrEmpty(oid)) continue;
                bool looks50 = oid.Contains("50pc", StringComparison.OrdinalIgnoreCase)
                    || oid.Contains("3m50p", StringComparison.OrdinalIgnoreCase)
                    || oid.Contains("50-percent", StringComparison.OrdinalIgnoreCase);
                if (!looks50) continue;

                JsonArray phases = (obj["pricingPhases"] as JsonArray)
                    ?? (obj["pricingPhases"]?["pricingPhaseList"] as JsonArray);
                if (phases == null || phases.Count == 0) continue;
                if (!long.TryParse(phases[0]?["priceAmountMicros"]?.ToString(), out long introMicros) || introMicros <= 0)
                    continue;
                if (phases.Count >= 2 && long.TryParse(phases[^1]?["priceAmountMicros"]?.ToString(), out long fullMicros) && introMicros >= fullMicros)
                    continue;

                return (JsonObject)obj.DeepClone();
            }
            return null;
        }

        private static JsonObject FindPreferredOffer(JsonArray srcOffers, string[] preferredIds)
        {
            foreach (string preferredId in preferredIds)
            {
                foreach (JsonNode node in srcOffers)
                {
                    if (node is not JsonObject obj) continue;
                    string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                    if (string.Equals(oid, preferredId, StringComparison.Ordinal))
                        return (JsonObject)obj.DeepClone();
                }
            }
            return null;
        }
    }
}
