using System.Text.Json.Nodes;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        // Thứ tự ưu tiên offer giảm 50% cho từng SKU monthly (mới 2026 thu từng tháng x3 -> dự phòng/legacy).
        private static readonly string[] Canva50OffOfferIds =
        {
            "pro-solo-v2-monthly-ghc-2026-3m-50pc",
            "pro-solo-v2-monthly-lunar-new-year-2026-3m-50pc",
            "pro-solo-v2-monthly-ramadan-2026-3m-50pc",
            "pro-solo-v2-monthly-sea-campaign-2026-3m-50off",
            "pro-solo-v2-monthly-ghc-2025-3m-50pc",
            "pro-solo-v2-monthly-ghc-2026-3m50p",
            "business-monthly-ghc-2026-3m-50pc",
            "business-monthly-ghc-2025-3m-50pc",
            "business-monthly-ghc-2026-3m50p"
        };

        private static readonly string[] Canva1Year50OffOfferIds =
        {
            "pro-solo-v2-yearly-student-50-off-1y",
            "pro-solo-v2-monthly-student-50-off-1y"
        };

        private const string CanvaPackage = "com.canva.editor";

        private long EnsureCanvaFreshCache(string serial)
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

            return minFreshExpMs;
        }

        /// <summary>
        /// Bật ưu đãi Canva giảm 50% (3 tháng) cho cả Pro và Business trong cache Google Play Billing.
        /// </summary>
        private string PatchCanva50Off(string serial)
        {
            return RunCanvaOfferPin(
                serial,
                (productId, srcOffers) => FindPreferredOffer(srcOffers, Canva50OffOfferIds)
                    ?? FindFallback50OffMonthlyOffer(productId, srcOffers),
                oid => oid.EndsWith("3m50p", StringComparison.Ordinal) ? "canva50_3m" : "canva50_monthly",
                "Không tìm thấy offer giảm 50% phù hợp của Canva trong cache Billing. Hãy mở Canva -> bấm 'Try it free' / 'Upgrade' một lần rồi chạy lại.",
                (updatedRows, totalRows, counts) =>
                {
                    int hitsMonthly = counts.GetValueOrDefault("canva50_monthly");
                    int hits3m = counts.GetValueOrDefault("canva50_3m");
                    int hits50 = hitsMonthly + hits3m;
                    if (hits50 == 0)
                        return null;
                    string modeLabel = hitsMonthly > 0 && hits3m == 0
                        ? "thu từng tháng x3"
                        : hits3m > 0 && hitsMonthly == 0
                            ? "trả 1 lần 3 tháng"
                            : "3 tháng";
                    return $"🎨 Đã bật ưu đãi Canva 50% ({modeLabel}): {hits50} SKU giảm 50%, cập nhật {updatedRows}/{totalRows} SKU. Vào Canva bấm 'Upgrade your plan' để nhận ưu đãi.";
                });
        }

        /// <summary>
        /// Bật ưu đãi Canva Pro giảm 50% năm đầu / 12 tháng đầu (student-50-off-1y, kèm pha 14 ngày trial trên server).
        /// </summary>
        private string PatchCanva50Off1Year(string serial)
        {
            return RunCanvaOfferPin(
                serial,
                (_, srcOffers) => FindPreferredOffer(srcOffers, Canva1Year50OffOfferIds),
                _ => "canva50_1y",
                "Không tìm thấy offer Canva 50% (1 năm / 12 tháng) trong cache Billing. Hãy mở Canva -> bấm 'Try it free' / 'Upgrade' một lần rồi chạy lại.",
                (updatedRows, totalRows, counts) =>
                {
                    int hits1y = counts.GetValueOrDefault("canva50_1y");
                    if (hits1y == 0)
                        return null;
                    return $"🎨 Đã bật ưu đãi Canva 50% (1 năm / 12 tháng): {hits1y} SKU giảm 50%, cập nhật {updatedRows}/{totalRows} SKU. Vào Canva bấm 'Claim offer' để xem giá.";
                });
        }

        private string RunCanvaOfferPin(
            string serial,
            Func<string, JsonArray, JsonObject> selectTargetOffer,
            Func<string, string> classifyBucket,
            string notFoundMessage,
            Func<int, int, Dictionary<string, int>, string> formatResultOrNull)
        {
            long minFreshExpMs = EnsureCanvaFreshCache(serial);

            // Trên tài khoản mới chưa dùng trial, nếu còn freetrial hoặc base plan (offerTags: []) thì Canva ưu tiên chúng
            // thay vì offer giảm 50% (tag "pub"). Dùng RunOfferTransform (có snapshot + Play 54.x protobuf) để:
            // - Ở SKU khớp offer mục tiêu: chỉ giữ DUY NHẤT offer đó với offerTags=["pub"].
            // - Ở các SKU khác: chỉ giữ base plan, bỏ freetrial/ocs để không bị nhảy về màn 14 ngày trial.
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

                    JsonObject targetOffer = selectTargetOffer(productId, srcOffers);
                    if (targetOffer != null)
                    {
                        targetOffer["offerTags"] = new JsonArray { "pub" };
                        string oid = targetOffer["offerId"]?.GetValue<string>() ?? string.Empty;
                        return (new JsonArray { targetOffer }, classifyBucket(oid));
                    }

                    JsonArray baseOnly = FilterSubscriptionOffers(srcOffers, winbackMode: false, out string _);
                    return (baseOnly, "base");
                },
                (updatedRows, totalRows, counts) =>
                {
                    string message = formatResultOrNull(updatedRows, totalRows, counts);
                    if (!string.IsNullOrEmpty(message))
                        return message;

                    string found = seenOffers.Count > 0 ? " Đang có: " + string.Join(", ", seenOffers.Take(8)) : string.Empty;
                    throw new InvalidDataException(notFoundMessage + found);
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
