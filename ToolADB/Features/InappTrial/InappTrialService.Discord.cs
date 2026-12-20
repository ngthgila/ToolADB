using System.Text.Json.Nodes;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        private const string DiscordPackage = "com.discord";
        private const string DiscordMonthlySku = "premium_tier_2_monthly";

        private static readonly string[] DiscordMonthly40OffOfferIds =
        {
            "premium-tier-2-monthly-likelihood-discount",
            "premium-tier-2-monthly-reengagement-discount"
        };

        private static readonly string[] DiscordMonthlyBogoOfferIds =
        {
            "premium-tier-2-monthly-bogo"
        };

        /// <summary>
        /// Ép Discord bỏ free trial (giữ nguyên tên offerId mà JS yêu cầu như likelihood / reactivation
        /// nhưng trỏ offerIdToken & pricingPhases về Base Plan không trial).
        /// </summary>
        private string PatchDiscordNoTrial(string serial)
        {
            return RunDiscordOfferPin(
                serial,
                skuIdFilter: null,
                selectTarget: (_, srcOffers) => FindDiscordBaseOffer(srcOffers),
                onlyModifyWhenHasFreePhase: true,
                notFoundMessage: "Không tìm thấy gói subscription có trial của Discord trong cache Billing. Hãy mở Discord → Nitro → bấm Continue on Google Play 1 lần rồi thử lại.",
                formatSuccess: (updatedRows, totalRows, pinnedSkus) =>
                    $"🎮 Discord Skip Trial: đã bỏ free trial cho {pinnedSkus.Count} SKU ({updatedRows}/{totalRows} cache row, giữ nguyên offerId để app không lỗi) và mở lại Discord.");
        }

        /// <summary>
        /// Ghim ưu đãi Nitro Tháng -40% tháng đầu (likelihood-discount / reengagement-discount, không trial).
        /// </summary>
        private string PatchDiscordMonthly40Off(string serial)
        {
            return RunDiscordOfferPin(
                serial,
                skuIdFilter: DiscordMonthlySku,
                selectTarget: (_, srcOffers) => FindPreferredDiscordOffer(srcOffers, DiscordMonthly40OffOfferIds, oid => oid.EndsWith("-discount", StringComparison.OrdinalIgnoreCase)),
                onlyModifyWhenHasFreePhase: false,
                notFoundMessage: "Chưa thấy ưu đãi Nitro Tháng -40% (premium_tier_2_monthly) trong cache Billing. Hãy mở Discord → Nitro → chọn Monthly → bấm Continue on Google Play 1 lần rồi chạy lại.",
                formatSuccess: (updatedRows, totalRows, _) =>
                    $"💸 Discord Nitro Tháng -40%: đã ghim ưu đãi giảm 40% tháng đầu (không trial, {updatedRows}/{totalRows} cache row) và mở lại Discord. Vào Nitro → Monthly → Continue on Google Play để kiểm tra giá.");
        }

        /// <summary>
        /// Ghim ưu đãi Nitro Tháng BOGO (mua 1 tặng 1 — 2 tháng đầu, không trial).
        /// </summary>
        private string PatchDiscordMonthlyBogo(string serial)
        {
            return RunDiscordOfferPin(
                serial,
                skuIdFilter: DiscordMonthlySku,
                selectTarget: (_, srcOffers) => FindPreferredDiscordOffer(srcOffers, DiscordMonthlyBogoOfferIds, oid => oid.Contains("-bogo", StringComparison.OrdinalIgnoreCase)),
                onlyModifyWhenHasFreePhase: false,
                notFoundMessage: "Chưa thấy ưu đãi Nitro Tháng BOGO 2T (premium_tier_2_monthly) trong cache Billing. Hãy mở Discord → Nitro → chọn Monthly → bấm Continue on Google Play 1 lần rồi chạy lại.",
                formatSuccess: (updatedRows, totalRows, _) =>
                    $"🎁 Discord Nitro Tháng BOGO 2T: đã ghim ưu đãi 2 tháng đầu giá 1 tháng (không trial, {updatedRows}/{totalRows} cache row) và mở lại Discord. Vào Nitro → Monthly → Continue on Google Play để kiểm tra giá.");
        }

        private string RunDiscordOfferPin(
            string serial,
            string skuIdFilter,
            Func<JsonObject, JsonArray, JsonObject> selectTarget,
            bool onlyModifyWhenHasFreePhase,
            string notFoundMessage,
            Func<int, int, List<string>, string> formatSuccess)
        {
            long nowMs = GetDeviceEpochMs(serial);
            long minFreshExpMs = nowMs > 0 ? nowMs + 15_000 : 0;

            bool hadFreshBefore = HasFreshSubsCache(serial, DiscordPackage, minFreshExpMs);
            if (!hadFreshBefore)
            {
                ClearExpiredSubsCache(serial, DiscordPackage, minFreshExpMs);
                CaptureAdb(serial, 8000, "shell", $"monkey -p {DiscordPackage} -c android.intent.category.LAUNCHER 1");
                bool loaded = false;
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(600);
                    if (HasFreshSubsCache(serial, DiscordPackage, minFreshExpMs))
                    {
                        Thread.Sleep(600);
                        loaded = true;
                        break;
                    }
                }
                if (!loaded)
                {
                    throw new InvalidDataException(
                        "Cache Billing của Discord chưa có hoặc đã hết hạn TTL 2h. Hãy mở Discord → Nitro → chọn gói cần mua và bấm Continue on Google Play 1 lần rồi chạy lại.");
                }
            }

            string result = ExecuteDiscordTransform(
                serial,
                skuIdFilter,
                selectTarget,
                onlyModifyWhenHasFreePhase,
                notFoundMessage,
                formatSuccess,
                minFreshExpMs);

            CaptureAdb(serial, 8000, "shell", $"monkey -p {DiscordPackage} -c android.intent.category.LAUNCHER 1");

            if (!hadFreshBefore)
            {
                Thread.Sleep(2500);
                result = ExecuteDiscordTransform(
                    serial,
                    skuIdFilter,
                    selectTarget,
                    onlyModifyWhenHasFreePhase,
                    notFoundMessage,
                    formatSuccess,
                    minFreshExpMs);
                CaptureAdb(serial, 8000, "shell", $"monkey -p {DiscordPackage} -c android.intent.category.LAUNCHER 1");
            }

            return result;
        }

        private string ExecuteDiscordTransform(
            string serial,
            string skuIdFilter,
            Func<JsonObject, JsonArray, JsonObject> selectTarget,
            bool onlyModifyWhenHasFreePhase,
            string notFoundMessage,
            Func<int, int, List<string>, string> formatSuccess,
            long minFreshExpMs)
        {
            var pinnedSkus = new List<string>();
            string transformOut = RunOfferTransform(
                serial,
                DiscordPackage,
                (srcProduct, srcOffers) =>
                {
                    if (onlyModifyWhenHasFreePhase && !srcOffers.OfType<JsonObject>().Any(HasFreePricingPhase))
                        return (null, null);

                    JsonObject targetOffer = selectTarget(srcProduct, srcOffers);
                    if (targetOffer == null)
                        return (null, null);

                    string pid = srcProduct["productId"]?.GetValue<string>() ?? string.Empty;
                    if (!string.IsNullOrEmpty(pid) && !pinnedSkus.Contains(pid))
                        pinnedSkus.Add(pid);

                    return (BuildAliasedDiscordOffers(srcOffers, targetOffer), "discord_pinned");
                },
                (updatedRows, totalRows, counts) =>
                    counts.GetValueOrDefault("discord_pinned") > 0
                        ? formatSuccess(updatedRows, totalRows, pinnedSkus)
                        : null,
                skuIdFilter: skuIdFilter,
                relaunchApp: false,
                throwIfNotFound: false,
                minExpirationMs: minFreshExpMs);

            if (string.IsNullOrEmpty(transformOut))
                throw new InvalidDataException(notFoundMessage);

            return transformOut;
        }

        private static JsonObject FindDiscordBaseOffer(JsonArray srcOffers)
        {
            foreach (JsonNode node in srcOffers)
            {
                if (node is not JsonObject obj) continue;
                string oid = obj["offerId"]?.GetValue<string>();
                if (string.IsNullOrEmpty(oid) && !HasFreePricingPhase(obj))
                    return (JsonObject)obj.DeepClone();
            }

            foreach (JsonNode node in srcOffers)
            {
                if (node is not JsonObject obj) continue;
                string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                if (!HasFreePricingPhase(obj)
                    && !oid.Contains("discount", StringComparison.OrdinalIgnoreCase)
                    && !oid.Contains("bogo", StringComparison.OrdinalIgnoreCase))
                {
                    return (JsonObject)obj.DeepClone();
                }
            }

            return null;
        }

        private static JsonObject FindPreferredDiscordOffer(
            JsonArray srcOffers,
            string[] preferredIds,
            Func<string, bool> fallbackPredicate)
        {
            foreach (string wanted in preferredIds)
            {
                foreach (JsonNode node in srcOffers)
                {
                    if (node is not JsonObject obj) continue;
                    string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                    if (string.Equals(oid, wanted, StringComparison.Ordinal) && !HasFreePricingPhase(obj))
                        return (JsonObject)obj.DeepClone();
                }
            }

            foreach (JsonNode node in srcOffers)
            {
                if (node is not JsonObject obj) continue;
                string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                if (!string.IsNullOrEmpty(oid) && fallbackPredicate(oid) && !HasFreePricingPhase(obj))
                    return (JsonObject)obj.DeepClone();
            }

            return null;
        }

        private static JsonArray BuildAliasedDiscordOffers(JsonArray srcOffers, JsonObject targetOffer)
        {
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var aliased = new JsonArray();

            foreach (JsonNode node in srcOffers)
            {
                if (node is not JsonObject obj) continue;
                string oid = obj["offerId"]?.GetValue<string>();
                if (string.IsNullOrEmpty(oid) || !seenIds.Add(oid))
                    continue;

                var clone = (JsonObject)targetOffer.DeepClone();
                clone["offerId"] = oid;
                aliased.Add(clone);
            }

            // Luôn giữ thêm 1 bản Base fallback (offerId = null) phòng trường hợp client gọi subscribe không truyền offerId.
            var baseFallback = (JsonObject)targetOffer.DeepClone();
            baseFallback.Remove("offerId");
            aliased.Add(baseFallback);
            return aliased;
        }
    }
}
