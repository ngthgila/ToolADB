using ToolAdb.UI;

namespace ToolAdb.Features.InappTrial
{
    internal sealed class InappTrialTab : TabPage
    {
        private static readonly Color Slate = Color.FromArgb(71, 85, 105);
        private static readonly Color Emerald = Color.FromArgb(5, 150, 105);
        private static readonly Color Blue = Color.FromArgb(37, 99, 235);
        private static readonly Color Fuchsia = Color.FromArgb(192, 38, 211);
        private static readonly Color Orange = Color.FromArgb(234, 88, 12);
        private static readonly Color Violet = Color.FromArgb(124, 58, 237);

        private const int ButtonWidth = 160;
        private const int ButtonHeight = 40;

        private readonly InappTrialService _service;
        private readonly Func<List<string>> _getSelectedDevices;
        private readonly FlowLayoutPanel _actions;
        private readonly DataGridView _results;
        private readonly Label _summary;
        private readonly ToolTip _toolTip = new();

        internal InappTrialTab(InappTrialService service, Func<List<string>> getSelectedDevices)
        {
            _service = service;
            _getSelectedDevices = getSelectedDevices;
            Text = "Inapp Trial";
            BackColor = Color.White;

            _actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                Padding = new Padding(4)
            };

            // Danh sách app bỏ trial. Thêm app mới: thêm một dòng AddAction tại đây,
            // thêm giá trị enum trong InappTrialService.cs và file InappTrialService.<App>.cs.
            AddAction("Tắt trial", InappTrialAction.GrammarlyNoTrial, Emerald, "grammarly.png",
                "Grammarly: Tắt trial",
                "Thao tác sẽ sửa cấu hình thử nghiệm cục bộ và khởi động lại Grammarly.");
            AddAction("Bỏ trial", InappTrialAction.ChessNoTrial, Blue, "chess.png",
                "Chess.com: Bỏ trial",
                "Thao tác sẽ sửa cache Google Play Billing (có sao lưu) để bảng giá Chess.com bỏ offer trial, mua thẳng.");
            AddAction("Giảm 50%", InappTrialAction.Chess50Off, Violet, "chess.png",
                "Chess.com: Giảm 50% (*discount50percent, bỏ trial & base plan)",
                "Thao tác sẽ sửa cache Google Play Billing (có sao lưu) để Chess.com chỉ giữ offer giảm 50% (*discount50percent, bỏ trial và base plan).");
            AddAction("Bỏ trial", InappTrialAction.DuolingoNoTrial, Emerald, "duolingo.png",
                "Duolingo: Bỏ trial",
                "Thao tác sẽ sửa cache Google Play Billing (có sao lưu) để bảng giá Duolingo bỏ offer trial, mua thẳng.");
            AddAction("Vào mua ngay", InappTrialAction.DuolingoSkipOnboarding, Emerald, "duolingo.png",
                "Duolingo: Bỏ qua bài chào mừng, mở thẳng màn mua hàng",
                "Thao tác sẽ giữ phiên Duolingo đang mở và gọi deeplink vào thẳng màn mua gói (PlusPurchaseFlowActivity), bỏ qua bài chào mừng/khởi động.");
            AddAction("Bỏ trial", InappTrialAction.ZoomNoTrial, Blue, "zoom.png",
                "Zoom: Bỏ trial",
                "Thao tác sẽ sửa cache Google Play Billing (có sao lưu) để Zoom bỏ offer trial/winback, giữ gói gốc mua thẳng.");
            AddAction("Bỏ trial", InappTrialAction.CrunchyrollNoTrial, Orange, "crunchyroll.png",
                "Crunchyroll: Bỏ trial",
                "Thao tác sẽ sửa cache Google Play Billing (có sao lưu) để bảng giá Crunchyroll bỏ offer trial, giữ base plan mua thẳng.");
            AddAction("Giảm 50% (3T)", InappTrialAction.Canva50Off3Months, Violet, "canva.png",
                "Canva: Giảm 50% Pro 1T & Business (3 tháng đầu)",
                "Thao tác sẽ sửa cache Google Play Billing (có sao lưu) để bật ưu đãi Canva Pro 1 tháng & Business giảm 50% (3 tháng đầu, sau đó mở app -> Upgrade your plan).");
            AddAction("Giảm 50% (1 Năm)", InappTrialAction.Canva50Off1Year, Fuchsia, "canva.png",
                "Canva: Giảm 50% Pro 1 Năm & 12 Tháng (student-50-off-1y)",
                "Thao tác sẽ sửa cache Google Play Billing (có sao lưu) để ghim ưu đãi Canva Pro giảm 50% năm đầu / 12 tháng đầu (kèm pha 14 ngày trial trên server; sau đó mở app -> Claim offer).");
            AddAction("Năm 149 TRY", InappTrialAction.CamScanner149Try, Slate, "camscanner.png",
                "CamScanner: Gói năm 149 TRY (bỏ trial - trả tiền luôn)",
                "Thao tác sẽ ghim offer 'firstyeardiscount' (TRY 149.00/năm, bỏ trial - trả tiền luôn) cho CamScanner và khởi động lại app.");
            AddAction("Pro 84 TRY (90%)", InappTrialAction.BlinkistPro90Off, Emerald, "blinkist.png",
                "Blinkist Pro: Giảm 90% còn 84 TRY/năm (bỏ trial)",
                "Thao tác sẽ gọi thẳng deeplink paywall Pro 1 năm giảm 90% (TRY 84.00/năm đầu, không trial) trên Blinkist.");
            AddAction("Năm 250 TRY (50%)", InappTrialAction.InShotYearly50Off, System.Drawing.Color.FromArgb(225, 29, 72), "inshot.png",
                "InShot Pro: Năm 250 TRY / giảm 50% (bỏ trial)",
                "Thao tác sẽ ghim offer 'discount-yearly-winback' (giảm 50% năm đầu, VD TRY 250.00/năm, bỏ trial) cho InShot và khởi động lại app.");
            AddAction("Cyber Week 30/50%", InappTrialAction.InShotCyberWeek, Fuchsia, "inshot.png",
                "InShot Pro: Bật Cyber Week (Tháng -30% & Năm -50%)",
                "Thao tác sẽ bật lại sự kiện Cyber Week (Tháng -30% tháng đầu & Năm -50% năm đầu) trong cấu hình cục bộ của InShot và mở lại app.");
            AddAction("Pro 3T (50%)", InappTrialAction.BandLabPro3Months, System.Drawing.Color.FromArgb(220, 38, 38), "bandlab.png",
                "BandLab Pro: 3 tháng đầu giảm giá (3-month-discount)",
                "Thao tác sẽ ghim offer '3-month-discount' (thu từng tháng × 3 chu kỳ, bỏ trial 3 ngày) cho BandLab Pro rồi mở lại app. Vào Get 👑 → chọn Monthly để xem giá trên Google Play.");
            AddAction("Pro Năm (Rẻ)", InappTrialAction.BandLabProAnnual, System.Drawing.Color.FromArgb(180, 83, 9), "bandlab.png",
                "BandLab Pro: Gói Năm ưu đãi rẻ nhất theo vùng (upgrade-annual)",
                "Thao tác sẽ ghim offer năm rẻ nhất (ưu tiên 'upgrade-annual', VD INR 3,900 / NGN 70,000 / TRY 2,889.99) cho BandLab Pro rồi mở lại app. Vào Get 👑 → chọn Annual để xem giá trên Google Play.");
            AddAction("Năm 2999 TRY", InappTrialAction.EvotoAnnualNoTrial, System.Drawing.Color.FromArgb(219, 39, 119), "evoto.png",
                "Evoto: Gói Năm ưu đãi rẻ nhất (bỏ trial — VD 2,999.99 TRY / 14,900 PKR)",
                "Thao tác sẽ bỏ offer trial trên SKU 1009 và ghim offer giảm giá năm đầu (ưu tiên Black Friday 2,999.99 TRY / 14,900 PKR, không trial) trên SKU 1008 rồi mở lại Evoto. Vào màn nâng cấp → bấm Subscribe Now.");
            AddAction("Năm -50% OFF", InappTrialAction.PraktikaAnnual50Off, Violet, "praktika.png",
                "Praktika: Mở thẳng ưu đãi Năm -50% OFF (999.50 TRY / ₱999.50 / ₹1,499.50)",
                "Thao tác sẽ đóng paywall mặc định (nếu đang mở) rồi gọi deeplink chính thức để bật màn ưu đãi Năm -50% OFF (50_off_annual, VD 999.50 TRY / ₱999.50 / ₹1,499.50) trên Praktika.");
            AddAction("Skip Trial", InappTrialAction.DeezerNoTrial, Fuchsia, "deezer.png",
                "Deezer: Skip Trial (bỏ 1 tháng dùng thử, mua thẳng Base Plan)",
                "Thao tác sẽ lọc bỏ freetrial trong cache Google Play Billing của Deezer (và gắn base_plan=p1m/p1y trong cache.db nếu có) rồi mở lại app. Trên Deezer mới dùng WebView, hãy chọn gói → bấm 'Try for free' 1 lần rồi bấm Skip Trial.");
            AddAction("Giảm 75%", InappTrialAction.Tinder75Off, System.Drawing.Color.FromArgb(244, 63, 94), "tinder.png",
                "Tinder: Giảm 75% (dự phòng 50%) Gold & Platinum 1 Tuần / 1 Tháng",
                "Thao tác sẽ sửa cache Google Play Billing (có sao lưu) để ghim offer giảm 75% (dự phòng 50%) cho Tinder Gold & Platinum 1 Tuần / 1 Tháng rồi mở lại Tinder. Vào bảng Gold/Platinum → bấm Continue để xem giá giảm trên Google Play.");
            AddAction("Skip Trial", InappTrialAction.DiscordNoTrial, Color.FromArgb(88, 101, 242), "discord.png",
                "Discord: Skip Trial (bỏ 1 tháng dùng thử, mua thẳng Base Plan)",
                "Thao tác sẽ giữ nguyên offerId trong cache Play Billing và trỏ token về Base Plan không trial cho Nitro / Nitro Basic rồi mở lại Discord.");
            AddAction("Nitro Tháng -40%", InappTrialAction.DiscordMonthly40Off, Color.FromArgb(88, 101, 242), "discord.png",
                "Discord: Nitro Tháng -40% tháng đầu (không trial)",
                "Thao tác sẽ ghim ưu đãi giảm 40% tháng đầu (likelihood-discount / reengagement-discount, không trial) cho Nitro Tháng (premium_tier_2_monthly) rồi mở lại Discord.");
            AddAction("Nitro Tháng BOGO 2T", InappTrialAction.DiscordMonthlyBogo, Color.FromArgb(71, 82, 196), "discord.png",
                "Discord: Nitro Tháng BOGO (2 tháng đầu giá 1 tháng, không trial)",
                "Thao tác sẽ ghim ưu đãi mua 1 tặng 1 (2 tháng đầu giá 1 tháng, không trial) cho Nitro Tháng (premium_tier_2_monthly) rồi mở lại Discord.");

            var scanButton = TabUi.ActionButton("Quét offer", Slate, ButtonWidth, TabUi.LoadAppIcon("googleplay.png"), ButtonHeight);
            _toolTip.SetToolTip(scanButton, "Google Play: Quét mọi offer");
            scanButton.Click += async (sender, args) => await ScanOffersAsync();
            _actions.Controls.Add(scanButton);

            var baseButton = TabUi.ActionButton("Về gói Base", Slate, ButtonWidth, TabUi.LoadAppIcon("base.png"), ButtonHeight);
            _toolTip.SetToolTip(baseButton, "Đưa về Gói Gốc (Base)");
            baseButton.Click += async (sender, args) => await RunOfferSwitchAsync(false);
            _actions.Controls.Add(baseButton);

            var winbackButton = TabUi.ActionButton("Winback", Fuchsia, ButtonWidth, TabUi.LoadAppIcon("winback.png"), ButtonHeight);
            _toolTip.SetToolTip(winbackButton, "Áp dụng Winback");
            winbackButton.Click += async (sender, args) => await RunOfferSwitchAsync(true);
            _actions.Controls.Add(winbackButton);

            _summary = TabUi.SummaryLabel("Tích thiết bị ở danh sách bên trái. Các thao tác cần ADB root và sửa dữ liệu cục bộ trên máy.");
            _results = TabUi.ResultsGrid("Kết quả");

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(8) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(_actions, 0, 0);
            layout.Controls.Add(_summary, 0, 1);
            layout.Controls.Add(_results, 0, 2);
            Controls.Add(layout);
        }

        private void AddAction(string text, InappTrialAction action, Color color, string iconFile, string tooltip, string confirmation = null)
        {
            var button = TabUi.ActionButton(text, color, ButtonWidth, TabUi.LoadAppIcon(iconFile), ButtonHeight);
            _toolTip.SetToolTip(button, tooltip);
            button.Click += async (sender, args) => await RunAsync(action, confirmation);
            _actions.Controls.Add(button);
        }

        private async Task RunAsync(InappTrialAction action, string confirmation)
        {
            if (!_actions.Enabled) return;

            var targets = _getSelectedDevices().Distinct(StringComparer.Ordinal).ToArray();
            if (targets.Length == 0)
            {
                _summary.Text = "Hãy tích ít nhất một thiết bị ở danh sách bên trái.";
                return;
            }

            if (confirmation != null && MessageBox.Show(this,
                $"{confirmation}{Environment.NewLine}Tiếp tục trên {targets.Length} thiết bị đã chọn?",
                "Inapp Trial", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            _actions.Enabled = false;
            try
            {
                _results.Rows.Clear();
                foreach (string serial in targets)
                    _results.Rows.Add(serial, "⏳ Đang chờ…");
                _summary.Text = $"Đang xử lý {targets.Length} thiết bị…";

                var results = new (bool success, string message)[targets.Length];
                // Giống RunActionOnSelectedAsync gốc: mọi máy chạy đồng thời (Task.Run + Task.WhenAll),
                // máy nào xong thì cập nhật dòng của máy đó ngay.
                await Task.WhenAll(Enumerable.Range(0, targets.Length).Select(i => Task.Run(() =>
                {
                    try { results[i] = (true, _service.Run(targets[i], action)); }
                    catch (Exception ex) { results[i] = (false, "❌ Lỗi: " + ex.Message); }
                    SetRowMessage(i, results[i].message);
                })));

                if (IsDisposed) return;
                _summary.Text = $"Hoàn tất {results.Count(result => result.success)}/{targets.Length} thiết bị.";
            }
            finally
            {
                if (!IsDisposed) _actions.Enabled = true;
            }
        }

        private async Task<DevicePackages[]> FetchPackageListsAsync(string[] targets)
        {
            _actions.Enabled = false;
            _summary.Text = $"Đang đọc danh sách app trên {targets.Length} thiết bị…";
            try
            {
                return await Task.WhenAll(targets.Select(serial => Task.Run(() =>
                {
                    try { return _service.ListPackages(serial); }
                    catch (Exception) { return new DevicePackages(); }
                })));
            }
            finally
            {
                if (!IsDisposed) _actions.Enabled = true;
            }
        }

        private async Task RunOfferSwitchAsync(bool winbackMode)
        {
            if (!_actions.Enabled) return;

            var targets = _getSelectedDevices().Distinct(StringComparer.Ordinal).ToArray();
            if (targets.Length == 0)
            {
                _summary.Text = "Hãy tích ít nhất một thiết bị ở danh sách bên trái.";
                return;
            }

            DevicePackages[] packageLists = await FetchPackageListsAsync(targets);
            if (IsDisposed) return;

            string label = winbackMode ? "Áp dụng Winback" : "Đưa về Gói Gốc (Base)";
            string okText = winbackMode ? "Áp dụng Winback" : "Đưa về Base";
            string rawPkg = PromptForPackageName(packageLists, $"{label} — Chọn app", okText);
            if (rawPkg == null) { _summary.Text = $"Đã hủy {label}."; return; }

            _actions.Enabled = false;
            try
            {
                _results.Rows.Clear();
                foreach (string serial in targets)
                    _results.Rows.Add(serial, "⏳ Đang chờ…");
                _summary.Text = $"Đang {label} ({rawPkg}) trên {targets.Length} thiết bị…";

                var results = new (bool success, string message)[targets.Length];
                await Task.WhenAll(Enumerable.Range(0, targets.Length).Select(i => Task.Run(() =>
                {
                    try { results[i] = (true, _service.SwitchOfferMode(targets[i], rawPkg, winbackMode)); }
                    catch (Exception ex) { results[i] = (false, "❌ Lỗi: " + ex.Message); }
                    SetRowMessage(i, results[i].message);
                })));

                if (IsDisposed) return;
                _summary.Text = $"Hoàn tất {label}: {results.Count(result => result.success)}/{targets.Length} thiết bị.";
            }
            finally
            {
                if (!IsDisposed) _actions.Enabled = true;
            }
        }

        private async Task ScanOffersAsync()
        {
            if (!_actions.Enabled) return;

            var targets = _getSelectedDevices().Distinct(StringComparer.Ordinal).ToArray();
            if (targets.Length == 0)
            {
                _summary.Text = "Hãy tích ít nhất một thiết bị ở danh sách bên trái.";
                return;
            }

            DevicePackages[] packageLists = await FetchPackageListsAsync(targets);
            if (IsDisposed) return;

            string packageName = PromptForPackageName(packageLists);
            if (packageName == null) { _summary.Text = "Đã hủy quét offer."; return; }

            _actions.Enabled = false;
            try
            {
                _results.Rows.Clear();
                foreach (string serial in targets)
                    _results.Rows.Add(serial, "🔎 Đang quét…");
                _summary.Text = $"Đang quét offer của {packageName} trên {targets.Length} thiết bị…";

                var offers = new List<BillingOfferInfo>[targets.Length];
                var messages = new string[targets.Length];
                await Task.WhenAll(Enumerable.Range(0, targets.Length).Select(i => Task.Run(() =>
                {
                    try
                    {
                        offers[i] = _service.ScanOffers(targets[i], packageName);
                        messages[i] = offers[i].Count > 0
                            ? $"✅ Đã quét {offers[i].Count} pricing phase."
                            : "⚠️ Chưa có cache offer. Hãy mở app và màn hình paywall một lần rồi quét lại.";
                    }
                    catch (Exception ex)
                    {
                        offers[i] = new List<BillingOfferInfo>();
                        messages[i] = "❌ Lỗi: " + ex.Message;
                    }
                    SetRowMessage(i, messages[i]);
                })));

                if (IsDisposed) return;
                for (int i = 0; i < targets.Length; i++)
                    _results.Rows[i].Cells[1].Value = messages[i];

                var all = offers.SelectMany(x => x).ToList();
                if (all.Count == 0)
                {
                    _summary.Text = $"Không tìm thấy offer của {packageName} trong cache Billing.";
                    return;
                }

                _summary.Text = $"Đang quy đổi tỷ giá USD và tổng hợp offer của {packageName}…";
                UsdRateSnapshot rates = await Task.Run(UsdExchangeRates.GetSnapshot);
                if (IsDisposed) return;

                string reportPath = InappTrialService.SaveOfferReport(all, packageName, rates);
                List<OfferComparisonRow> comparisonRows = OfferComparisonBuilder.BuildRows(all, rates);
                _summary.Text = $"Đã quét {comparisonRows.Count} gói/offer ({all.Count} phase) của {packageName} ({rates.SourceNote}).";
                ShowOfferResults(all, comparisonRows, rates, packageName, reportPath);
            }
            finally
            {
                if (!IsDisposed) _actions.Enabled = true;
            }
        }

        private sealed class PackageChoice
        {
            public string Name;
            public int InstalledOn;
            public int CachedOn;
            public int DeviceCount;

            public override string ToString()
            {
                string where = DeviceCount > 1 ? $" ({InstalledOn}/{DeviceCount} máy)" : "";
                return CachedOn > 0
                    ? $"★ {Name} — có cache offer{(DeviceCount > 1 ? $" trên {CachedOn}/{DeviceCount} máy" : "")}"
                    : Name + where;
            }
        }

        private static List<PackageChoice> BuildPackageChoices(DevicePackages[] lists)
        {
            var names = lists.SelectMany(l => l.Installed.Concat(l.WithOfferCache)).Distinct(StringComparer.Ordinal);
            return names
                .Select(name => new PackageChoice
                {
                    Name = name,
                    InstalledOn = lists.Count(l => l.Installed.Contains(name)),
                    CachedOn = lists.Count(l => l.WithOfferCache.Contains(name)),
                    DeviceCount = lists.Length
                })
                .OrderByDescending(c => c.CachedOn > 0)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private string PromptForPackageName(DevicePackages[] lists, string title = "Quét offer Google Play", string okButtonText = "Quét offer")
        {
            var choices = BuildPackageChoices(lists);
            int cached = choices.Count(c => c.CachedOn > 0);

            using var prompt = new Form
            {
                Text = title,
                ClientSize = new Size(560, 440),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false
            };
            var label = new Label
            {
                Text = choices.Count == 0
                    ? "Không đọc được danh sách app. Nhập package thủ công:"
                    : $"Chọn app ({choices.Count} app, {cached} app có cache offer ★). Gõ để lọc hoặc nhập package khác:",
                Location = new Point(18, 14), Size = new Size(524, 20)
            };
            var input = new TextBox { Location = new Point(20, 38), Width = 520 };
            var list = new ListBox { Location = new Point(20, 68), Size = new Size(520, 310), IntegralHeight = false };
            var hint = new Label
            {
                Text = "★ = đã có cache offer, quét được ngay. App khác: mở paywall trong app một lần rồi quét.",
                Location = new Point(18, 384), Size = new Size(524, 18), ForeColor = Slate
            };
            var ok = new Button { Text = okButtonText, DialogResult = DialogResult.OK, Location = new Point(335, 405), Width = 110 };
            var cancel = new Button { Text = "Hủy", DialogResult = DialogResult.Cancel, Location = new Point(455, 405), Width = 85 };
            prompt.Controls.AddRange(new Control[] { label, input, list, hint, ok, cancel });
            prompt.AcceptButton = ok;
            prompt.CancelButton = cancel;

            void Refill()
            {
                string filter = input.Text.Trim();
                list.BeginUpdate();
                list.Items.Clear();
                foreach (var choice in choices)
                    if (filter.Length == 0 || choice.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        list.Items.Add(choice);
                list.EndUpdate();
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            }
            input.TextChanged += (_, _) => Refill();
            input.KeyDown += (_, e) =>
            {
                if (list.Items.Count == 0) return;
                if (e.KeyCode == Keys.Down) { list.SelectedIndex = Math.Min(list.SelectedIndex + 1, list.Items.Count - 1); e.Handled = true; }
                else if (e.KeyCode == Keys.Up) { list.SelectedIndex = Math.Max(list.SelectedIndex - 1, 0); e.Handled = true; }
            };
            list.DoubleClick += (_, _) => { if (list.SelectedItem != null) prompt.DialogResult = DialogResult.OK; };
            Refill();
            prompt.Shown += (_, _) => input.Focus();

            if (prompt.ShowDialog(this) != DialogResult.OK) return null;

            string typed = input.Text.Trim();
            // Danh sách chỉ chứa app khớp chữ đã gõ: có dòng được chọn thì dùng dòng đó, không khớp gì thì dùng chữ đã gõ.
            string packageName = list.SelectedItem is PackageChoice picked ? picked.Name : typed;
            if (!InappTrialService.IsValidPackageName(packageName))
            {
                MessageBox.Show(this, "Package không hợp lệ. Chỉ dùng chữ, số, dấu gạch dưới và dấu chấm.",
                    "Package không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            return packageName;
        }

        private void ShowOfferResults(
            List<BillingOfferInfo> offers,
            List<OfferComparisonRow> comparisonRows,
            UsdRateSnapshot rates,
            string packageName,
            string reportPath)
        {
            using var form = new OfferComparisonForm(packageName, offers, comparisonRows, rates, reportPath);
            form.ShowDialog(this);
        }

        private void SetRowMessage(int row, string message)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed && row < _results.Rows.Count) _results.Rows[row].Cells[1].Value = message;
            }));
        }
    }
}
