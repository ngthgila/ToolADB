using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        private const string PlayBillingDb = "/data/data/com.android.vending/databases/sku_details.db";

        // Port nguyên văn PatchChessNoTrial của Inapp-Patch/PicsartToolGUI.cs:
        // cùng chuỗi lệnh device-side, cùng thứ tự, cùng timeout; adb được gọi
        // qua CaptureAdb (không kiểm tra exit code) đúng như RunAdb của mã gốc.
        // Phần thêm chỉ ở phía máy tính: ghi chess_patch.log (preflight + output sqlite3)
        // vào thư mục backup và hiện các marker trong kết quả để đối chiếu khi cần.
        private string PatchChessNoTrial(string serial)
        {
            const string playDb = PlayBillingDb;

            string safeSerial = Regex.Replace(serial, @"[^A-Za-z0-9._-]", "_");
            string backupDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ToolADB", "Backups", "Chess", safeSerial,
                DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string dbBefore = Path.Combine(backupDir, "sku_details.before.db");
            string dbAfter = Path.Combine(backupDir, "sku_details.after.db");
            string sqlFile = Path.Combine(backupDir, "patch_chess_no_trial.sql");
            string remoteSql = "/data/local/tmp/chess_no_trial_" + safeSerial + ".sql";
            string logFile = Path.Combine(backupDir, "chess_patch.log");

            Directory.CreateDirectory(backupDir);
            var log = new StringBuilder();
            log.AppendLine("serial=" + serial + "  time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                string preflight = CaptureAdb(serial, 8000, "shell",
                    "test -f " + playDb + " && echo PLAY_DB_OK; command -v sqlite3; pm path com.chess");
                log.AppendLine("--- preflight").AppendLine(preflight.TrimEnd());
                if (!preflight.Contains("PLAY_DB_OK"))
                {
                    throw new FileNotFoundException("Chưa có cache Google Play Billing. Hãy mở Chess.com và trang Premium một lần rồi chạy lại.");
                }
                if (!preflight.Contains("sqlite3"))
                {
                    throw new FileNotFoundException("Thiết bị không có sqlite3 để sửa cache Billing an toàn.");
                }
                if (!preflight.Contains("package:"))
                {
                    throw new FileNotFoundException("Không tìm thấy ứng dụng com.chess trên thiết bị.");
                }

                CaptureAdb(serial, 8000, "shell", "am force-stop com.chess; am force-stop com.android.vending");
                CaptureAdb(serial, 10000, "pull", playDb, dbBefore);
                CaptureAdb(serial, 10000, "pull", playDb + "-wal", Path.Combine(backupDir, "sku_details.before.db-wal"));
                CaptureAdb(serial, 10000, "pull", playDb + "-shm", Path.Combine(backupDir, "sku_details.before.db-shm"));
                if (!File.Exists(dbBefore) || new FileInfo(dbBefore).Length == 0)
                {
                    throw new IOException("Không thể sao lưu sku_details.db trước khi sửa.");
                }
                log.AppendLine("--- backup before: " + new FileInfo(dbBefore).Length + " bytes"
                    + (File.Exists(dbBefore + "-wal") ? ", wal " + new FileInfo(dbBefore + "-wal").Length + " bytes" : ", no wal"));

                // Chess ưu tiên offerId từ incentive, sau đó offerId "freetrial", rồi mới tới base plan.
                // Đổi nhãn trial bằng chuỗi cùng độ dài giữ nguyên framing protobuf trong BLOB cache.
                // Không sửa expiration_timestamp và chạy wal_checkpoint(TRUNCATE) để tương thích Google Play 54.x.
                string sql =
                    ".bail on\n" +
                    ".timeout 10000\n" +
                    "PRAGMA wal_checkpoint(TRUNCATE);\n" +
                    "SELECT 'CHESS_CACHE_ROWS=' || count(*) FROM cache_table " +
                    "WHERE cache_key LIKE '%callingPackageName=com.chess%' AND cache_key LIKE '%skuType=subs%';\n" +
                    "SELECT 'BYTES_BEFORE=' || ifnull(sum(length(cache_data)),0) FROM cache_table " +
                    "WHERE cache_key LIKE '%callingPackageName=com.chess%' AND cache_key LIKE '%skuType=subs%';\n" +
                    "BEGIN IMMEDIATE;\n" +
                    "UPDATE cache_table SET " +
                    "cache_data=CAST(replace(replace(CAST(cache_data AS TEXT)," +
                    "'\"offerId\":\"freetrial\"','\"offerId\":\"notrialxx\"')," +
                    "'free7days','no7trials') AS BLOB) " +
                    "WHERE cache_key LIKE '%callingPackageName=com.chess%' " +
                    "AND cache_key LIKE '%skuType=subs%' " +
                    "AND (instr(cache_data,'\"offerId\":\"freetrial\"')>0 " +
                    "OR instr(cache_data,'free7days')>0 " +
                    "OR instr(cache_data,'\"offerId\":\"notrialxx\"')>0 " +
                    "OR instr(cache_data,'no7trials')>0);\n" +
                    "SELECT 'TOUCHED_ROWS=' || changes();\n" +
                    "COMMIT;\n" +
                    "PRAGMA wal_checkpoint(TRUNCATE);\n" +
                    "SELECT 'TRIAL_REMAINING=' || count(*) FROM cache_table " +
                    "WHERE cache_key LIKE '%callingPackageName=com.chess%' " +
                    "AND (instr(cache_data,'\"offerId\":\"freetrial\"')>0 OR instr(cache_data,'free7days')>0);\n" +
                    "SELECT 'PATCHED_ROWS_PRESENT=' || count(*) FROM cache_table " +
                    "WHERE cache_key LIKE '%callingPackageName=com.chess%' " +
                    "AND (instr(cache_data,'\"offerId\":\"notrialxx\"')>0 OR instr(cache_data,'no7trials')>0);\n" +
                    "SELECT 'BASE_PLAN_ROWS=' || count(*) FROM cache_table " +
                    "WHERE cache_key LIKE '%callingPackageName=com.chess%' " +
                    "AND instr(cache_data,'\"basePlanId\"')>0;\n" +
                    "SELECT 'BYTES_AFTER=' || ifnull(sum(length(cache_data)),0) FROM cache_table " +
                    "WHERE cache_key LIKE '%callingPackageName=com.chess%' AND cache_key LIKE '%skuType=subs%';\n";
                File.WriteAllText(sqlFile, sql, new UTF8Encoding(false));
                CaptureAdb(serial, 10000, "push", sqlFile, remoteSql);

                string patchOutput = CaptureAdb(serial, 20000, "shell",
                    "sqlite3 " + playDb + " < " + remoteSql + "; rm -f " + remoteSql + "; VUID=$(stat -c '%u' /data/data/com.android.vending); chown $VUID:$VUID " + playDb + "* 2>/dev/null; restorecon " + playDb + "* 2>/dev/null");
                log.AppendLine("--- sqlite3 output").AppendLine(patchOutput.TrimEnd());
                string markers = string.Join(", ", Regex.Matches(patchOutput, @"\b[A-Z_]+=\d+").Select(m => m.Value));
                if (markers.Length == 0) markers = "không có marker nào (sqlite3 không trả output)";

                Match cacheRows = Regex.Match(patchOutput, @"CHESS_CACHE_ROWS=(\d+)");
                Match patchedRows = Regex.Match(patchOutput, @"PATCHED_ROWS_PRESENT=(\d+)");
                Match baseRows = Regex.Match(patchOutput, @"BASE_PLAN_ROWS=(\d+)");
                Match bytesBefore = Regex.Match(patchOutput, @"BYTES_BEFORE=(\d+)");
                Match bytesAfter = Regex.Match(patchOutput, @"BYTES_AFTER=(\d+)");
                if (!patchOutput.Contains("TRIAL_REMAINING=0"))
                {
                    throw new InvalidDataException("Cache Billing vẫn còn offer trial sau khi vá. [" + markers + "]");
                }
                if (!cacheRows.Success || Convert.ToInt32(cacheRows.Groups[1].Value) == 0)
                {
                    throw new InvalidDataException("Không tìm thấy dòng subscription của Chess trong cache Billing. [" + markers + "]");
                }
                if (!patchedRows.Success || Convert.ToInt32(patchedRows.Groups[1].Value) == 0)
                {
                    throw new InvalidDataException("Không tìm thấy offer trial để vô hiệu hóa. [" + markers + "]");
                }
                if (!baseRows.Success || Convert.ToInt32(baseRows.Groups[1].Value) == 0)
                {
                    throw new InvalidDataException("Không còn base plan để thanh toán trực tiếp; đã dừng để tránh lỗi mua hàng. [" + markers + "]");
                }
                if (!bytesBefore.Success || !bytesAfter.Success || bytesBefore.Groups[1].Value != bytesAfter.Groups[1].Value)
                {
                    throw new InvalidDataException("Kích thước cache Billing thay đổi ngoài dự kiến. [" + markers + "]");
                }

                CaptureAdb(serial, 10000, "pull", playDb, dbAfter);
                CaptureAdb(serial, 10000, "pull", playDb + "-wal", Path.Combine(backupDir, "sku_details.after.db-wal"));
                CaptureAdb(serial, 10000, "pull", playDb + "-shm", Path.Combine(backupDir, "sku_details.after.db-shm"));
                CaptureAdb(serial, 8000, "shell", "monkey -p com.chess -c android.intent.category.LAUNCHER 1");
                log.AppendLine("--- OK");
                return "♟ Đã bỏ offer trial của Chess.com, giữ base plan để mua trực tiếp. [" + markers + "] Backup: " + backupDir;
            }
            catch (Exception ex)
            {
                log.AppendLine("--- ERROR").AppendLine(ex.Message);
                throw new InvalidOperationException(ex.Message + " — log: " + logFile, ex);
            }
            finally
            {
                try { File.WriteAllText(logFile, log.ToString(), new UTF8Encoding(false)); } catch (IOException) { }
            }
        }

        private const string ChessPackage = "com.chess";
        private const string ChessDiscount50Suffix = "discount50percent";
        private const string ChessMembershipDeepLink = "https://www.chess.com/membership";

        /// <summary>
        /// Đảm bảo cache Google Play của Chess.com còn hạn (không bị hết hạn TTL 2h khiến Play tự fetch đè lại),
        /// ghim duy nhất offer '*discount50percent' (loại bỏ trial, ưu đãi khác và base plan),
        /// rồi warm-launch app và mở thẳng trang nâng cấp (PaywallActivity) ở giá -50%.
        /// </summary>
        private string PatchChess50Off(string serial)
        {
            long nowMs = GetDeviceEpochMs(serial);
            long minFreshExpMs = nowMs > 0 ? nowMs + 15_000 : 0;
            bool fetchedFresh = false;

            if (!HasFreshChess50Cache(serial, minFreshExpMs))
            {
                fetchedFresh = FetchFreshChessCache(serial, minFreshExpMs);
                if (!fetchedFresh)
                    throw new InvalidDataException(
                        $"Không tải được offer '*{ChessDiscount50Suffix}' vào cache Google Play của Chess.com. Hãy kiểm tra mạng/Play Store trên máy rồi thử lại.");
            }

            string result = RunOfferTransform(
                serial,
                ChessPackage,
                (_, srcOffers) =>
                {
                    foreach (JsonNode node in srcOffers)
                    {
                        if (node is not JsonObject obj) continue;
                        string oid = obj["offerId"]?.GetValue<string>() ?? string.Empty;
                        if (oid.EndsWith(ChessDiscount50Suffix, StringComparison.Ordinal))
                        {
                            return (new JsonArray { obj.DeepClone() }, "chess_discount50");
                        }
                    }
                    return (null, null);
                },
                (updatedRows, totalRows, counts) => counts.GetValueOrDefault("chess_discount50") > 0
                    ? $"♟ Chess.com Giảm 50% ({updatedRows}/{totalRows} SKU): đã ghim offer '*{ChessDiscount50Suffix}' (bỏ trial & base plan){(fetchedFresh ? ", làm mới cache hết hạn" : "")} và mở thẳng trang nâng cấp."
                    : null,
                relaunchApp: false,
                throwIfNotFound: true,
                minExpirationMs: minFreshExpMs);

            if (string.IsNullOrEmpty(result))
                throw new InvalidDataException(
                    $"Không tìm thấy offer '*{ChessDiscount50Suffix}' trong cache Google Play còn hạn của Chess.com. Hãy mở màn hình nâng cấp Chess.com một lần rồi thử lại.");

            WarmOpenChessPaywall(serial);
            return result;
        }

        private long GetDeviceEpochMs(string serial)
        {
            string raw = CaptureAdb(serial, 5000, "shell", "date +%s%3N 2>/dev/null || date +%s").Trim();
            if (!long.TryParse(raw, out long val))
                return 0;
            return val < 1_000_000_000_000L ? val * 1000L : val;
        }

        private bool HasFreshChess50Cache(string serial, long minFreshExpMs)
        {
            string expCond = minFreshExpMs > 0 ? $" AND expiration_timestamp > {minFreshExpMs}" : "";
            string countOut = CaptureAdb(serial, 8000, "shell",
                $"if [ -f {PlayBillingDb} ] && command -v sqlite3 >/dev/null 2>&1; then " +
                $"sqlite3 {PlayBillingDb} \"SELECT count(*) FROM cache_table WHERE cache_key LIKE '%callingPackageName={ChessPackage}#%' AND cache_key LIKE '%skuType=subs%'{expCond} AND instr(cache_data, '{ChessDiscount50Suffix}') > 0;\"; fi").Trim();
            return int.TryParse(countOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault(), out int cnt) && cnt > 0;
        }

        private bool FetchFreshChessCache(string serial, long minFreshExpMs)
        {
            string expDelete = minFreshExpMs > 0 ? $" AND expiration_timestamp <= {minFreshExpMs}" : "";
            CaptureAdb(serial, 10000, "shell",
                $"am force-stop {ChessPackage}; am force-stop com.android.vending; " +
                $"if [ -f {PlayBillingDb} ] && command -v sqlite3 >/dev/null 2>&1; then " +
                $"sqlite3 {PlayBillingDb} \"PRAGMA wal_checkpoint(TRUNCATE); DELETE FROM cache_table WHERE cache_key LIKE '%callingPackageName={ChessPackage}#%' AND cache_key LIKE '%skuType=subs%'{expDelete}; PRAGMA wal_checkpoint(TRUNCATE);\"; " +
                $"VUID=$(stat -c '%u' /data/data/com.android.vending); chown $VUID:$VUID {PlayBillingDb}* 2>/dev/null; restorecon {PlayBillingDb}* 2>/dev/null; fi");

            WarmOpenChessPaywall(serial);
            for (int i = 0; i < 12; i++)
            {
                if (HasFreshChess50Cache(serial, minFreshExpMs))
                    return true;
                Thread.Sleep(600);
            }
            return false;
        }

        private void WarmOpenChessPaywall(string serial)
        {
            CaptureAdb(serial, 8000, "shell", $"monkey -p {ChessPackage} -c android.intent.category.LAUNCHER 1");
            for (int i = 0; i < 10; i++)
            {
                Thread.Sleep(400);
                string windows = CaptureAdb(serial, 5000, "shell", "dumpsys window windows | grep 'Window #' || true");
                if (windows.Contains($"{ChessPackage}/", StringComparison.Ordinal))
                    break;
            }
            Thread.Sleep(1500);
            CaptureAdb(serial, 8000, "shell",
                $"am start -a android.intent.action.VIEW -d '{ChessMembershipDeepLink}' {ChessPackage}");
            for (int i = 0; i < 8; i++)
            {
                Thread.Sleep(500);
                string windows = CaptureAdb(serial, 5000, "shell", "dumpsys window windows | grep 'Window #' || true");
                if (windows.Contains("PaywallActivity", StringComparison.Ordinal))
                    break;
            }
        }
    }
}
