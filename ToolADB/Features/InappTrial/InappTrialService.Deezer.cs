using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        private const string DeezerPackage = "deezer.android.app";
        private const string DeezerCacheDb = "/data/data/deezer.android.app/databases/cache.db";

        private static readonly Regex DeezerPaywallLinkRegex = new(
            @"(payment_inapp(?:\\?/)(?<sku>[^?""\\\s]+)\?)(?<query>[^""\\\s]*)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Ép Deezer bỏ qua offer 1-month free trial:
        /// 1. Nếu cache.db còn lưu dynamic page có deezer://.../payment_inapp/... (bản Deezer cũ), gắn base_plan=p1m / p1y.
        /// 2. Trên Deezer mới (WebView premium_tab_v3 không còn lưu JSON trong cache.db và deeplink không truyền base_plan),
        ///    Deezer chọn offer đầu tiên trong ProductDetails không gắn tag "ignore-offer". Lọc sku_details.db Play Store
        ///    để chỉ giữ Base Plan (bỏ freetrial) là Google Play thu tiền thẳng dù WebView vẫn hiện "Try for free".
        /// </summary>
        private string PatchDeezerNoTrial(string serial)
        {
            string preflight = CaptureAdb(serial, 8000, "shell",
                $"pm path {DeezerPackage}; command -v sqlite3; test -f {DeezerCacheDb} && echo DZ_DB_OK");
            if (!preflight.Contains("package:", StringComparison.Ordinal))
                throw new FileNotFoundException($"Chưa cài ứng dụng {DeezerPackage} trên thiết bị.");
            if (!preflight.Contains("sqlite3", StringComparison.Ordinal))
                throw new FileNotFoundException("Thiết bị không có sqlite3 để sửa cache Deezer.");

            int patchedLinks = 0;
            int alreadyPinnedLinks = 0;
            int updatedCacheRows = 0;

            if (preflight.Contains("DZ_DB_OK", StringComparison.Ordinal))
            {
                CaptureAdb(serial, 6000, "shell", $"am force-stop {DeezerPackage}");
                (patchedLinks, alreadyPinnedLinks, updatedCacheRows) = TryPatchDeezerCacheDbLinks(serial);
            }

            bool hasCacheLinks = patchedLinks > 0 || alreadyPinnedLinks > 0;

            long nowMs = GetDeviceEpochMs(serial);
            long minFreshExpMs = nowMs > 0 ? nowMs + 15_000 : 0;
            bool hasFreshPlay = HasFreshSubsCache(serial, DeezerPackage, minFreshExpMs);
            if (!hasFreshPlay && HasFreshSubsCache(serial, DeezerPackage, 0))
                ClearExpiredSubsCache(serial, DeezerPackage, minFreshExpMs);

            if (!hasFreshPlay && !hasCacheLinks)
            {
                throw new FileNotFoundException(
                    "Chưa có dữ liệu gói trong cache Play Billing của Deezer (bản Deezer mới tải paywall qua WebView nên không lưu trong cache.db). " +
                    "Hãy mở Deezer → chọn gói muốn mua → bấm 'Try for free' để hiện bảng Google Play 1 lần (rồi bấm Back quay lại), sau đó bấm lại Skip Trial.");
            }

            string playResult = null;
            if (hasFreshPlay)
            {
                playResult = RunOfferTransform(
                    serial,
                    DeezerPackage,
                    (_, srcOffers) =>
                    {
                        JsonArray baseOnly = FilterSubscriptionOffers(srcOffers, winbackMode: false, out string note);
                        bool isNoTrial = (note == "base" || note == "paid_fallback") && baseOnly.Count > 0;
                        return isNoTrial ? (baseOnly, "base") : (null, null);
                    },
                    (playUpdated, _, counts) => counts.GetValueOrDefault("base") > 0 ? $"{playUpdated}" : null,
                    relaunchApp: false,
                    throwIfNotFound: !hasCacheLinks,
                    minExpirationMs: minFreshExpMs);
            }

            if (!hasCacheLinks && string.IsNullOrEmpty(playResult))
            {
                throw new InvalidDataException(
                    "Không tìm thấy Base Plan (không trial) trong cache Google Play Billing của Deezer. " +
                    "Hãy thử chọn gói trong Deezer và bấm 'Try for free' 1 lần rồi thử lại.");
            }

            CaptureAdb(serial, 8000, "shell", $"monkey -p {DeezerPackage} -c android.intent.category.LAUNCHER 1");

            if (!hasCacheLinks)
            {
                return $"🎵 Deezer Skip Trial: đã lọc Play Cache về Base Plan ({playResult} SKU, bỏ freetrial) và mở lại app. Nút trong WebView vẫn ghi 'Try for free' nhưng bấm vào Google Play sẽ thu thẳng không trial.";
            }

            string playNote = !string.IsNullOrEmpty(playResult) ? $", Play Cache: {playResult} SKU" : string.Empty;
            if (updatedCacheRows == 0)
            {
                return $"🎵 Deezer Skip Trial: các gói đã được ghim Base Plan sẵn ({alreadyPinnedLinks} link{playNote}) và đã mở lại app.";
            }

            return $"🎵 Deezer Skip Trial: đã ghim Base Plan (p1m/p1y) cho {patchedLinks} link trên {updatedCacheRows} cache row{playNote} và mở lại app.";
        }

        private (int PatchedLinks, int AlreadyPinnedLinks, int UpdatedRows) TryPatchDeezerCacheDbLinks(string serial)
        {
            string safeSerial = Regex.Replace(serial, @"[^A-Za-z0-9._-]", "_");
            string opId = Guid.NewGuid().ToString("N");
            string localQuerySql = Path.Combine(Path.GetTempPath(), $"dz_query_{safeSerial}_{opId}.sql");
            string remoteQuerySql = $"/data/local/tmp/dz_query_{safeSerial}_{opId}.sql";
            string localPatchSql = Path.Combine(Path.GetTempPath(), $"dz_patch_{safeSerial}_{opId}.sql");
            string remotePatchSql = $"/data/local/tmp/dz_patch_{safeSerial}_{opId}.sql";

            try
            {
                string querySql =
                    ".bail on\n" +
                    ".timeout 10000\n" +
                    "PRAGMA wal_checkpoint(TRUNCATE);\n" +
                    "SELECT ID || '|' || hex(JSON) FROM jsons WHERE JSON LIKE '%payment_inapp%';\n";
                File.WriteAllText(localQuerySql, querySql, new UTF8Encoding(false));
                CaptureAdb(serial, 10000, "push", localQuerySql, remoteQuerySql);
                string rawRows = CaptureAdb(serial, 15000, "shell",
                    $"sqlite3 {DeezerCacheDb} < {remoteQuerySql}; rm -f {remoteQuerySql}");

                var patchSql = new StringBuilder();
                patchSql.AppendLine(".bail on");
                patchSql.AppendLine(".timeout 10000");
                patchSql.AppendLine("PRAGMA wal_checkpoint(TRUNCATE);");
                patchSql.AppendLine("BEGIN IMMEDIATE;");

                int updatedRows = 0;
                int patchedLinks = 0;
                int alreadyPinnedLinks = 0;

                foreach (string line in rawRows.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] parts = line.Split('|', 2);
                    if (parts.Length < 2 || !long.TryParse(parts[0].Trim(), out long rowId))
                        continue;

                    byte[] rawBytes = HexToBytes(parts[1].Trim());
                    if (rawBytes.Length == 0)
                        continue;

                    string jsonText = Encoding.UTF8.GetString(rawBytes);
                    string updatedJson = RewriteDeezerPaywallUrls(
                        jsonText,
                        out int rowPatchedLinks,
                        out int rowAlreadyPinned);

                    patchedLinks += rowPatchedLinks;
                    alreadyPinnedLinks += rowAlreadyPinned;

                    if (rowPatchedLinks == 0 || string.Equals(updatedJson, jsonText, StringComparison.Ordinal))
                        continue;

                    string newHex = BytesToHex(Encoding.UTF8.GetBytes(updatedJson));
                    patchSql.AppendFormat(
                        "UPDATE jsons SET JSON=CAST(X'{0}' AS TEXT) WHERE ID={1};\n",
                        newHex, rowId);
                    updatedRows++;
                }

                if (updatedRows > 0)
                {
                    patchSql.AppendLine("SELECT 'TOUCHED_ROWS=' || total_changes();");
                    patchSql.AppendLine("COMMIT;");
                    patchSql.AppendLine("PRAGMA wal_checkpoint(TRUNCATE);");

                    File.WriteAllText(localPatchSql, patchSql.ToString(), new UTF8Encoding(false));
                    CaptureAdb(serial, 10000, "push", localPatchSql, remotePatchSql);
                    string patchOut = CaptureAdb(serial, 15000, "shell",
                        $"sqlite3 {DeezerCacheDb} < {remotePatchSql}; rm -f {remotePatchSql}; " +
                        $"DUID=$(stat -c '%u' /data/data/{DeezerPackage}); " +
                        $"chown $DUID:$DUID {DeezerCacheDb}* 2>/dev/null; " +
                        $"restorecon {DeezerCacheDb}* 2>/dev/null");

                    Match touchedMatch = Regex.Match(patchOut ?? string.Empty, @"TOUCHED_ROWS=(\d+)");
                    if (!touchedMatch.Success || Convert.ToInt32(touchedMatch.Groups[1].Value) == 0)
                    {
                        throw new InvalidDataException(
                            $"SQLite không cập nhật được dòng nào trong cache.db ({(patchOut ?? string.Empty).Trim()}).");
                    }
                }

                return (patchedLinks, alreadyPinnedLinks, updatedRows);
            }
            finally
            {
                try { if (File.Exists(localQuerySql)) File.Delete(localQuerySql); } catch { }
                try { if (File.Exists(localPatchSql)) File.Delete(localPatchSql); } catch { }
            }
        }

        private static string RewriteDeezerPaywallUrls(string jsonText, out int patchedLinks, out int alreadyPinnedLinks)
        {
            int patched = 0;
            int already = 0;

            string rewritten = DeezerPaywallLinkRegex.Replace(jsonText, match =>
            {
                string prefix = match.Groups[1].Value;
                string sku = match.Groups["sku"].Value;
                string query = match.Groups["query"].Value;
                string targetBasePlan = ResolveDeezerBasePlan(sku);

                var keptParams = new List<string>();
                bool hasExactBasePlan = false;
                bool hasOtherBasePlanOrOffer = false;

                foreach (string part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eqIdx = part.IndexOf('=');
                    string key = eqIdx >= 0 ? part.Substring(0, eqIdx) : part;
                    string val = eqIdx >= 0 ? part.Substring(eqIdx + 1) : string.Empty;

                    if (string.Equals(key, "base_plan", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(val, targetBasePlan, StringComparison.Ordinal))
                            hasExactBasePlan = true;
                        else
                            hasOtherBasePlanOrOffer = true;
                        continue;
                    }

                    if (string.Equals(key, "offer_id", StringComparison.OrdinalIgnoreCase))
                    {
                        hasOtherBasePlanOrOffer = true;
                        continue;
                    }

                    keptParams.Add(part);
                }

                if (hasExactBasePlan && !hasOtherBasePlanOrOffer)
                {
                    already++;
                    return match.Value;
                }

                patched++;
                var finalParams = new List<string>(keptParams.Count + 1) { $"base_plan={targetBasePlan}" };
                finalParams.AddRange(keptParams);
                return prefix + string.Join("&", finalParams);
            });

            patchedLinks = patched;
            alreadyPinnedLinks = already;
            return rewritten;
        }

        private static string ResolveDeezerBasePlan(string sku)
        {
            if (sku.Contains("yearly", StringComparison.OrdinalIgnoreCase)
                || sku.Contains("annual", StringComparison.OrdinalIgnoreCase))
            {
                return "p1y";
            }

            return "p1m";
        }
    }
}
