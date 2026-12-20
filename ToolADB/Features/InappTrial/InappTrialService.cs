using ToolAdb.Infrastructure;

namespace ToolAdb.Features.InappTrial
{
    internal enum InappTrialAction
    {
        GrammarlyNoTrial,
        ChessNoTrial,
        Chess50Off,
        DuolingoNoTrial,
        DuolingoSkipOnboarding,
        ZoomNoTrial,
        CrunchyrollNoTrial,
        Canva50Off3Months,
        Canva50Off1Year,
        CamScanner149Try,
        BlinkistPro90Off,
        InShotYearly50Off,
        InShotCyberWeek,
        BandLabPro3Months,
        BandLabProAnnual,
        EvotoAnnualNoTrial,
        PraktikaAnnual50Off,
        DeezerNoTrial,
        Tinder75Off,
        DiscordNoTrial,
        DiscordMonthly40Off,
        DiscordMonthlyBogo
        // Thêm app mới: bổ sung giá trị tại đây, viết InappTrialService.<App>.cs
        // và khai báo nút trong InappTrialTab.
    }

    internal sealed partial class InappTrialService
    {
        private readonly AdbClient _adb;

        internal InappTrialService(AdbClient adb) => _adb = adb;

        internal string Run(string serial, InappTrialAction action)
        {
            // Giống ProcessSingleDevice gốc: "adb root" 5 giây, không kiểm tra kết quả.
            CaptureAdb(serial, 5000, "root");
            return action switch
            {
                InappTrialAction.GrammarlyNoTrial => PatchGrammarlyNoTrial(serial),
                InappTrialAction.ChessNoTrial => PatchChessNoTrial(serial),
                InappTrialAction.Chess50Off => PatchChess50Off(serial),
                InappTrialAction.DuolingoNoTrial => PatchDuolingoNoTrial(serial),
                InappTrialAction.DuolingoSkipOnboarding => OpenDuolingoPurchaseDirect(serial),
                InappTrialAction.ZoomNoTrial => PatchZoomNoTrial(serial),
                InappTrialAction.CrunchyrollNoTrial => PatchCrunchyrollNoTrial(serial),
                InappTrialAction.Canva50Off3Months => PatchCanva50Off(serial),
                InappTrialAction.Canva50Off1Year => PatchCanva50Off1Year(serial),
                InappTrialAction.CamScanner149Try => PatchCamScanner149Try(serial),
                InappTrialAction.BlinkistPro90Off => PatchBlinkistPro90Off(serial),
                InappTrialAction.InShotYearly50Off => PatchInShotYearly50Off(serial),
                InappTrialAction.InShotCyberWeek => PatchInShotCyberWeek(serial),
                InappTrialAction.BandLabPro3Months => PatchBandLabPro3Months(serial),
                InappTrialAction.BandLabProAnnual => PatchBandLabProAnnual(serial),
                InappTrialAction.EvotoAnnualNoTrial => PatchEvotoAnnualNoTrial(serial),
                InappTrialAction.PraktikaAnnual50Off => PatchPraktikaAnnual50Off(serial),
                InappTrialAction.DeezerNoTrial => PatchDeezerNoTrial(serial),
                InappTrialAction.Tinder75Off => PatchTinder75Off(serial),
                InappTrialAction.DiscordNoTrial => PatchDiscordNoTrial(serial),
                InappTrialAction.DiscordMonthly40Off => PatchDiscordMonthly40Off(serial),
                InappTrialAction.DiscordMonthlyBogo => PatchDiscordMonthlyBogo(serial),
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
        }

        // Ngữ nghĩa giống RunAdb của Inapp-Patch: trả về stdout, không kiểm tra exit code.
        // Mọi bước port nguyên văn (Chess, Grammarly, quét offer) dùng hàm này để không đổi hành vi so với mã gốc.
        private string CaptureAdb(string serial, int timeoutMs, params string[] args)
        {
            var command = new List<string> { "-s", serial };
            command.AddRange(args);
            return _adb.Capture(command, timeoutMs).stdout ?? "";
        }
    }
}
