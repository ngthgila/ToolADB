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
        /// 1. Gắn base_plan=p1m / base_plan=p1y vào các URL deezer://www.deezer.com/payment_inapp/... trong cache.db
        ///    (IlIIllllIlIllIll sẽ chọn pricingPhases.size() == 1 tức Base Plan thuần).
        /// 2. Nếu Play Store sku_details.db đã cache SKU Deezer, lọc bỏ luôn freetrial để giữ Base Plan.
        /// </summary>
        private string PatchDeezerNoTrial(string serial)
        {
            string safeSerial = Regex.Replace(serial, @"[^A-Za-z0-9._-]", "_");
            string opId = Guid.NewGuid().ToString("N");
            string localQuerySql = Path.Combine(Path.GetTempPath(), $"dz_query_{safeSerial}_{opId}.sql");
            string remoteQuerySql = $"/data/local/tmp/dz_query_{safeSerial}_{opId}.sql";
            string localPatchSql = Path.Combine(Path.GetTempPath(), $"dz_patch_{safeSerial}_{opId}.sql");
            string remotePatchSql = $"/data/local/tmp/dz_patch_{safeSerial}_{opId}.sql";

            try
            {
                string preflight = CaptureAdb(serial, 8000, "shell",
                    $"pm path {DeezerPackage}; test -f {DeezerCacheDb} && echo DZ_DB_OK; command -v sqlite3");
                if (!preflight.Contains("package:", StringComparison.Ordinal))
                    throw new FileNotFoundException($"Chưa cài ứng dụng {DeezerPackage} trên thiết bị.");
                if (!preflight.Contains("sqlite3", StringComparison.Ordinal))
                    throw new FileNotFoundException("Thiết bị không có sqlite3 để sửa cache Deezer.");
                if (!preflight.Contains("DZ_DB_OK", StringComparison.Ordinal))
                {
                    throw new FileNotFoundException(
                        "Chưa có cache.db của Deezer. Hãy mở Deezer tới màn hình Các gói (Our plans) một lần rồi thử lại.");
                }

                CaptureAdb(serial, 6000, "shell", $"am force-stop {DeezerPackage}");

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

                int scannedRows = 0;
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

                    scannedRows++;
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

                if (scannedRows == 0 || (patchedLinks == 0 && alreadyPinnedLinks == 0))
                {
                    throw new InvalidDataException(
                        "Không tìm thấy dữ liệu gói payment_inapp trong cache.db của Deezer. " +
                        "Hãy mở Deezer tới màn hình Các gói (Our plans) rồi bấm lại.");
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

                // Bổ sung: nếu Google Play sku_details.db đã cache SKU của Deezer, giữ nguyên Base Plan để chống server refresh đè.
                string playResult = RunOfferTransform(
                    serial,
                    DeezerPackage,
                    (_, srcOffers) =>
                    {
                        JsonArray baseOnly = FilterSubscriptionOffers(srcOffers, winbackMode: false, out string note);
                        return note == "base" && baseOnly.Count > 0 ? (baseOnly, "base") : (null, null);
                    },
                    (playUpdated, _, counts) => counts.GetValueOrDefault("base") > 0 ? $"{playUpdated}" : null,
                    relaunchApp: false,
                    throwIfNotFound: false);

                CaptureAdb(serial, 8000, "shell", $"monkey -p {DeezerPackage} -c android.intent.category.LAUNCHER 1");

                string playNote = !string.IsNullOrEmpty(playResult) ? $", Play Cache: {playResult} SKU" : string.Empty;
                if (updatedRows == 0)
                {
                    return $"🎵 Deezer Skip Trial: các gói đã được ghim Base Plan sẵn ({alreadyPinnedLinks} link{playNote}) và đã mở lại app.";
                }

                return $"🎵 Deezer Skip Trial: đã ghim Base Plan (p1m/p1y) cho {patchedLinks} link trên {updatedRows} cache row{playNote} và mở lại app.";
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
