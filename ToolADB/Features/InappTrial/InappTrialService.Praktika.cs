using System;
using System.IO;
using System.Threading;

namespace ToolAdb.Features.InappTrial
{
    internal sealed partial class InappTrialService
    {
        private const string PraktikaPackage = "ai.praktika.android";
        private const string PraktikaPersonalOfferDeeplink = "praktika://paywall?placement=personalOffer";

        /// <summary>
        /// Đóng paywall mặc định nếu đang mở rồi gọi deeplink chính thức để bật màn ưu đãi
        /// Năm -50% OFF (50_off_annual — 999.50 TRY / ₱999.50 / ₹1,499.50) trên Praktika.
        /// </summary>
        private string PatchPraktikaAnnual50Off(string serial)
        {
            string pkgPath = CaptureAdb(serial, 6000, "shell", $"pm path {PraktikaPackage}").Trim();
            if (string.IsNullOrEmpty(pkgPath))
                throw new FileNotFoundException($"Chưa cài ứng dụng {PraktikaPackage} trên thiết bị.");

            // Cold-start qua deeplink để tránh trường hợp paywall mặc định đang mở chặn deeplink mới.
            CaptureAdb(serial, 6000, "shell", $"am force-stop {PraktikaPackage}");
            Thread.Sleep(500);

            string launchOut = CaptureAdb(
                serial,
                12000,
                "shell",
                $"am start -a android.intent.action.VIEW -d '{PraktikaPersonalOfferDeeplink}' {PraktikaPackage}").Trim();

            if (launchOut.Contains("Error:", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Không mở được paywall Praktika -50% OFF ({launchOut}). Hãy kiểm tra đã cài {PraktikaPackage}.");
            }

            return $"🗣️ Praktika Năm -50% OFF: đã mở thẳng màn ưu đãi (50_off_annual — 999.50 TRY / ₱999.50 / ₹1,499.50). Bấm Redeem Offer để mua.";
        }
    }
}
