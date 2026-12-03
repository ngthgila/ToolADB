using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        private const string InShotPackage = "com.camerasideas.instashot";
        private const string InShotDataDir = "/data/data/" + InShotPackage;
        private const string InShotYearlySku = "com.camerasideas.instashot.vip.yearly.freetrail";
        private const string InShotWinbackOfferId = "discount-yearly-winback";
        private static readonly string[] InShotFestivalConfigKeys =
        {
            "festival_special_offer_v2",
            "festival_special_offer_test_v2"
        };

        /// <summary>
        /// Bật lại giao diện Cyber Week của InShot (Tháng -30% tháng đầu & Năm -50% năm đầu)
        /// bằng cách gia hạn cửa sổ thời gian trong Firebase Remote Config cục bộ.
        /// </summary>
        private string PatchInShotCyberWeek(string serial)
        {
            string pkgCheck = CaptureAdb(serial, 6000, "shell", $"pm path {InShotPackage}");
            if (!pkgCheck.Contains("package:", StringComparison.Ordinal))
                throw new FileNotFoundException($"Chưa cài ứng dụng {InShotPackage} trên thiết bị.");

            CaptureAdb(serial, 6000, "shell", $"am force-stop {InShotPackage}");
            string remoteFrcPath = FindInShotFrcActivatePath(serial);
            if (string.IsNullOrEmpty(remoteFrcPath))
            {
                CaptureAdb(serial, 8000, "shell", $"monkey -p {InShotPackage} -c android.intent.category.LAUNCHER 1");
                Thread.Sleep(5000);
                CaptureAdb(serial, 6000, "shell", $"am force-stop {InShotPackage}");
                remoteFrcPath = FindInShotFrcActivatePath(serial);
            }
            if (string.IsNullOrEmpty(remoteFrcPath))
                throw new FileNotFoundException("Chưa thấy cache Firebase Remote Config của InShot. Hãy mở InShot có mạng một lần rồi thử lại.");

            string localSrc = Path.Combine(Path.GetTempPath(), $"inshot_frc_src_{Guid.NewGuid():N}.json");
            string localDst = Path.Combine(Path.GetTempPath(), $"inshot_frc_dst_{Guid.NewGuid():N}.json");
            try
            {
                CaptureAdb(serial, 10000, "pull", remoteFrcPath, localSrc);
                if (!File.Exists(localSrc) || new FileInfo(localSrc).Length == 0)
                    throw new IOException("Không kéo được file Firebase Remote Config của InShot về máy.");

                if (JsonNode.Parse(File.ReadAllText(localSrc, Encoding.UTF8)) is not JsonObject root
                    || root["configs_key"] is not JsonObject configs)
                    throw new InvalidDataException("Cấu trúc file Firebase Remote Config của InShot không hợp lệ.");

                var (startMs, endMs, startText, endText) = ComputeDeviceFestivalWindow(serial);
                int updatedKeys = UpdateInShotFestivalConfigs(configs, startMs, endMs, startText, endText);
                if (updatedKeys == 0)
                    throw new InvalidDataException("Không tìm thấy cấu hình 'festival_special_offer_v2' trong cache InShot.");

                File.WriteAllText(localDst, root.ToJsonString(RelaxedJsonOptions), new UTF8Encoding(false));
                CaptureAdb(serial, 10000, "push", localDst, remoteFrcPath);

                CaptureAdb(serial, 10000, "shell",
                    $"NOW_MS=$(( $(date +%s) * 1000 )); " +
                    $"for f in {InShotDataDir}/shared_prefs/frc_*_firebase_settings.xml; do " +
                    $"[ -f \"$f\" ] && sed -i " +
                    $"'s/last_fetch_time_in_millis\" value=\"[0-9]*/last_fetch_time_in_millis\" value=\"'\"$NOW_MS\"'/g; " +
                    $"s/minimum_fetch_interval_in_seconds\" value=\"[0-9]*/minimum_fetch_interval_in_seconds\" value=\"86400/g' \"$f\"; " +
                    $"done; " +
                    $"IUID=$(stat -c '%u' {InShotDataDir}); " +
                    $"chown $IUID:$IUID {InShotDataDir}/files/frc_* {InShotDataDir}/shared_prefs/frc_* 2>/dev/null; " +
                    $"chmod 660 {InShotDataDir}/files/frc_* {InShotDataDir}/shared_prefs/frc_* 2>/dev/null; " +
                    $"restorecon {InShotDataDir}/files/frc_* {InShotDataDir}/shared_prefs/frc_* 2>/dev/null; " +
                    $"monkey -p {InShotPackage} -c android.intent.category.LAUNCHER 1");

                return $"🎉 InShot Cyber Week: đã bật ưu đãi Tháng -30% & Năm -50% (hạn cục bộ đến {endText}) và mở lại app.";
            }
            finally
            {
                try { if (File.Exists(localSrc)) File.Delete(localSrc); } catch { }
                try { if (File.Exists(localDst)) File.Delete(localDst); } catch { }
            }
        }

        private string FindInShotFrcActivatePath(string serial)
        {
            string outText = CaptureAdb(serial, 5000, "shell",
                $"ls {InShotDataDir}/files/frc_*_firebase_activate.json 2>/dev/null | head -n 1");
            string path = (outText ?? string.Empty).Trim();
            return path.EndsWith("_firebase_activate.json", StringComparison.Ordinal) ? path : string.Empty;
        }

        private (long startMs, long endMs, string startText, string endText) ComputeDeviceFestivalWindow(string serial)
        {
            string raw = CaptureAdb(serial, 5000, "shell", "date '+%s|%Y-%m-%d %H:%M:%S'").Trim();
            string[] parts = raw.Split('|', 2);
            long nowSec = (parts.Length >= 1 && long.TryParse(parts[0].Trim(), out long parsedSec))
                ? parsedSec
                : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            DateTime deviceLocal = (parts.Length >= 2 && DateTime.TryParseExact(
                parts[1].Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedLocal))
                ? parsedLocal
                : DateTime.Now;

            long startMs = (nowSec - 86400L) * 1000L;
            long endMs = (nowSec + 30L * 86400L) * 1000L;
            string startText = deviceLocal.AddDays(-1).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            string endText = deviceLocal.AddDays(30).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return (startMs, endMs, startText, endText);
        }

        private static int UpdateInShotFestivalConfigs(
            JsonObject configs,
            long startMs,
            long endMs,
            string startText,
            string endText)
        {
            int updated = 0;
            foreach (string key in InShotFestivalConfigKeys)
            {
                string rawArray = configs[key]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(rawArray)) continue;
                if (JsonNode.Parse(rawArray) is not JsonArray arr || arr.Count == 0) continue;

                foreach (JsonNode node in arr)
                {
                    if (node is not JsonObject item) continue;
                    item["start_time"] = startMs;
                    item["end_time"] = endMs;
                    item["start_time_format"] = startText;
                    item["end_time_format"] = endText;
                }

                configs[key] = arr.ToJsonString(RelaxedJsonOptions);
                updated++;
            }
            return updated;
        }

        private string PatchInShotYearly50Off(string serial)
        {
            string result = RunOfferTransform(
                serial,
                InShotPackage,
                (_, srcOffers) =>
                {
                    JsonObject picked = null;
                    foreach (JsonNode node in srcOffers)
                    {
                        if (node is not JsonObject obj) continue;
                        string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                        if (string.Equals(oid, InShotWinbackOfferId, StringComparison.Ordinal))
                        {
                            picked = (JsonObject)obj.DeepClone();
                            break;
                        }
                    }

                    if (picked == null && srcOffers.Count == 1 && srcOffers[0] is JsonObject single)
                    {
                        if (string.IsNullOrEmpty(single["offerId"]?.GetValue<string>()) && IsDiscountedMultiPhaseOffer(single))
                            picked = (JsonObject)single.DeepClone();
                    }

                    if (picked == null)
                        return (null, null);

                    // InShot SubscribeProPresenter truyền offerId=null khi tắt Free Trial;
                    // xóa offerId khỏi JSON để BillingManager khớp đúng offerToken của winback 50% (vd TRY 250.00/năm đầu).
                    picked.Remove("offerId");
                    return (new JsonArray { picked }, "inshot_winback");
                },
                (updatedRows, _, counts) => counts.GetValueOrDefault("inshot_winback") > 0
                    ? $"✅ InShot Pro Năm ({updatedRows} SKU): đã ghim ưu đãi giảm 50% ('{InShotWinbackOfferId}', bỏ trial — VD TRY 250.00/năm đầu) và khởi động lại app."
                    : null,
                skuIdFilter: InShotYearlySku,
                relaunchApp: true,
                throwIfNotFound: true);

            if (string.IsNullOrEmpty(result))
                throw new InvalidDataException(
                    $"Không tìm thấy offer '{InShotWinbackOfferId}' trong cache Google Play của InShot. Hãy mở màn hình InShot Pro một lần rồi thử lại.");

            return result;
        }

        private static bool IsDiscountedMultiPhaseOffer(JsonObject offer)
        {
            if (offer?["pricingPhases"] is not JsonArray phases || phases.Count < 2)
                return false;
            if (!long.TryParse(phases[0]?["priceAmountMicros"]?.ToString(), out long introMicros))
                return false;
            if (!long.TryParse(phases[1]?["priceAmountMicros"]?.ToString(), out long renewMicros))
                return false;
            return introMicros > 0 && introMicros < renewMicros;
        }
    }
}
