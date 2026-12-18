using System.Text.Json.Nodes;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        private const string TinderPackage = "com.tinder";

        /// <summary>
        /// Ghim ưu đãi giảm 75% (dự phòng 50%) cho Tinder Gold & Platinum trong cache Google Play Billing.
        /// </summary>
        private string PatchTinder75Off(string serial)
        {
            long nowMs = GetDeviceEpochMs(serial);
            long minFreshExpMs = nowMs > 0 ? nowMs + 15_000 : 0;

            if (!HasFreshSubsCache(serial, TinderPackage, minFreshExpMs))
            {
                ClearExpiredSubsCache(serial, TinderPackage, minFreshExpMs);
                CaptureAdb(serial, 8000, "shell", $"monkey -p {TinderPackage} -c android.intent.category.LAUNCHER 1");
                bool loaded = false;
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(600);
                    if (HasFreshSubsCache(serial, TinderPackage, minFreshExpMs))
                    {
                        Thread.Sleep(600);
                        loaded = true;
                        break;
                    }
                }
                if (!loaded)
                    throw new InvalidDataException("Cache Billing của Tinder chưa có hoặc đã hết hạn TTL 2h. Hãy mở Tinder vào bảng giá Gold/Platinum một lần rồi chạy lại.");
            }

            string result = RunTinderPin(serial, minFreshExpMs);
            CaptureAdb(serial, 8000, "shell", $"monkey -p {TinderPackage} -c android.intent.category.LAUNCHER 1");

            // Play 55.x có thể ghi đè lại danh sách offer đầy đủ ngay lần mở Tinder đầu tiên sau khi xóa cache.
            Thread.Sleep(2500);
            if (HasFreshSubsCache(serial, TinderPackage, minFreshExpMs, "ip-p0-")
                || HasFreshSubsCache(serial, TinderPackage, minFreshExpMs, "so-p0-"))
            {
                result = RunTinderPin(serial, minFreshExpMs);
                CaptureAdb(serial, 8000, "shell", $"monkey -p {TinderPackage} -c android.intent.category.LAUNCHER 1");
            }

            return result;
        }

        private string RunTinderPin(string serial, long minFreshExpMs)
        {
            var seenOffers = new List<string>();
            return RunOfferTransform(
                serial,
                TinderPackage,
                (srcProduct, srcOffers) =>
                {
                    string productId = srcProduct["productId"]?.GetValue<string>() ?? string.Empty;
                    foreach (JsonNode node in srcOffers)
                    {
                        if (node is not JsonObject obj) continue;
                        string id = obj["offerId"]?.GetValue<string>() ?? "(base)";
                        seenOffers.Add($"{productId}:{id}");
                    }

                    (JsonObject targetOffer, string bucket) = SelectTinderDiscountOffer(srcOffers);
                    if (targetOffer != null)
                    {
                        // Tinder v17.48+ lọc theo getOfferId() (khớp null/Base Plan nếu acc không có cờ promo từ server Tinder).
                        // Xóa offerId ở JSON cục bộ giúp hiện đủ gói 1W/1M mà vẫn giữ offerIdToken giảm giá để Play thu đúng tiền.
                        targetOffer.Remove("offerId");
                        return (new JsonArray { targetOffer }, bucket);
                    }

                    JsonArray baseOnly = FilterSubscriptionOffers(srcOffers, winbackMode: false, out string _);
                    return (baseOnly, "base");
                },
                (updatedRows, totalRows, counts) =>
                {
                    int hits75 = counts.GetValueOrDefault("tinder75");
                    int hits50 = counts.GetValueOrDefault("tinder50");
                    int totalHits = hits75 + hits50;
                    if (totalHits == 0)
                    {
                        string found = seenOffers.Count > 0 ? " Đang có: " + string.Join(", ", seenOffers.Take(8)) : string.Empty;
                        throw new InvalidDataException("Không tìm thấy offer giảm 75%/50% của Tinder trong cache Billing." + found);
                    }
                    string label = hits75 > 0 && hits50 == 0
                        ? "-75%"
                        : hits50 > 0 && hits75 == 0
                            ? "-50%"
                            : "-75% / -50%";
                    return $"🔥 Đã bật Tinder {label} ({totalHits} SKU Gold/Platinum, cập nhật {updatedRows}/{totalRows} SKU). Mở bảng Gold/Platinum và bấm Continue để kiểm tra giá trên Google Play.";
                },
                relaunchApp: false,
                throwIfNotFound: true,
                minExpirationMs: minFreshExpMs);
        }

        private static (JsonObject offer, string bucket) SelectTinderDiscountOffer(JsonArray srcOffers)
        {
            static int ScoreOffer(string offerId)
            {
                if (string.IsNullOrEmpty(offerId)) return -1;
                int tier;
                if (offerId.EndsWith("-75", StringComparison.OrdinalIgnoreCase))
                    tier = 200;
                else if (offerId.EndsWith("-50", StringComparison.OrdinalIgnoreCase))
                    tier = 100;
                else
                    return -1;

                int prefixBonus = offerId.StartsWith("ip-p0-", StringComparison.OrdinalIgnoreCase)
                    ? 20
                    : offerId.StartsWith("so-p0-", StringComparison.OrdinalIgnoreCase)
                        ? 10
                        : 0;
                int singleCycleBonus = offerId.Contains("-1w-", StringComparison.OrdinalIgnoreCase)
                    || offerId.Contains("-1m-", StringComparison.OrdinalIgnoreCase)
                    ? 5
                    : 0;
                return tier + prefixBonus + singleCycleBonus;
            }

            JsonObject best = null;
            int bestScore = -1;
            foreach (JsonNode node in srcOffers)
            {
                if (node is not JsonObject obj) continue;
                string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                int score = ScoreOffer(oid);
                if (score <= bestScore) continue;

                JsonArray phases = (obj["pricingPhases"] as JsonArray)
                    ?? (obj["pricingPhases"]?["pricingPhaseList"] as JsonArray);
                if (phases == null || phases.Count == 0) continue;
                if (!long.TryParse(phases[0]?["priceAmountMicros"]?.ToString(), out long introMicros) || introMicros <= 0)
                    continue;
                if (phases.Count >= 2 && long.TryParse(phases[^1]?["priceAmountMicros"]?.ToString(), out long fullMicros) && introMicros >= fullMicros)
                    continue;

                best = obj;
                bestScore = score;
            }

            if (best == null)
                return (null, null);

            string bucket = bestScore >= 200 ? "tinder75" : "tinder50";
            return ((JsonObject)best.DeepClone(), bucket);
        }
    }
}
