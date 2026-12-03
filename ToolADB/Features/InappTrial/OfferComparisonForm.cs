using System.Diagnostics;

namespace ToolAdb.Features.InappTrial
{
    internal sealed class OfferComparisonForm : Form
    {
        private readonly List<OfferComparisonRow> _allRows;
        private readonly List<BillingOfferInfo> _rawPhases;
        private readonly string _reportPath;

        private readonly ComboBox _planFilter;
        private readonly ComboBox _kindFilter;
        private readonly ComboBox _countryFilter;
        private readonly CheckBox _hideInappCheck;
        private readonly TextBox _searchBox;
        private readonly Label _footerStatus;
        private readonly DataGridView _compareGrid;
        private readonly DataGridView _detailGrid;

        private List<OfferComparisonRow> _currentRows = new();
        private string _sortColumn = "";
        private bool _sortDescending;

        internal OfferComparisonForm(
            string packageName,
            List<BillingOfferInfo> rawPhases,
            List<OfferComparisonRow> rows,
            UsdRateSnapshot rates,
            string reportPath)
        {
            _rawPhases = rawPhases ?? new List<BillingOfferInfo>();
            _allRows = rows ?? new List<OfferComparisonRow>();
            _reportPath = reportPath ?? string.Empty;

            Text = "So sánh Google Play Offers - " + packageName;
            Size = new Size(1400, 760);
            MinimumSize = new Size(1020, 560);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Segoe UI", 9f);

            int countriesCount = _allRows.Select(r => r.Country).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            int promoCount = _allRows.Count(r => r.IsPromoOffer);
            string bestLine = BuildCheapestSummary(_allRows);

            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = string.IsNullOrEmpty(bestLine) ? 62 : 84,
                BackColor = Color.White,
                Padding = new Padding(14, 10, 14, 8)
            };
            var titleLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                Font = new Font("Segoe UI Semibold", 11f),
                ForeColor = Color.FromArgb(15, 23, 42),
                Text = $"{packageName} — {_allRows.Count} gói/offer ({_rawPhases.Count} phase) trên {countriesCount} quốc gia | {promoCount} ưu đãi",
                AutoEllipsis = true
            };
            var rateLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 20,
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = rates?.IsLive == true ? Color.FromArgb(21, 128, 61) : Color.FromArgb(180, 83, 9),
                Text = $"{rates?.SourceNote ?? "Tỷ giá offline"} | Xếp mặc định theo loại gói & giá USD tăng dần (nhấp tiêu đề cột để sắp xếp lại).",
                AutoEllipsis = true
            };
            headerPanel.Controls.Add(rateLabel);
            headerPanel.Controls.Add(titleLabel);

            if (!string.IsNullOrEmpty(bestLine))
            {
                var bestLabel = new Label
                {
                    Dock = DockStyle.Bottom,
                    Height = 22,
                    Font = new Font("Segoe UI Semibold", 8.5f),
                    ForeColor = Color.FromArgb(6, 95, 70),
                    Text = bestLine,
                    AutoEllipsis = true
                };
                headerPanel.Controls.Add(bestLabel);
            }

            var filterPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                MinimumSize = new Size(0, 44),
                WrapContents = true,
                BackColor = Color.FromArgb(241, 245, 249),
                Padding = new Padding(12, 7, 12, 7)
            };

            _planFilter = MakeFilterCombo(115);
            _planFilter.Items.Add("Tất cả gói");
            foreach (string p in _allRows.OrderBy(r => r.PlanOrder).Select(r => r.PlanCategory).Distinct())
                _planFilter.Items.Add(p);
            _planFilter.SelectedIndex = 0;

            _kindFilter = MakeFilterCombo(155);
            _kindFilter.Items.Add("Tất cả loại offer");
            _kindFilter.Items.Add("Chỉ ưu đãi / giảm giá");
            foreach (string k in _allRows.Select(r => r.OfferKind).Distinct(StringComparer.Ordinal))
                _kindFilter.Items.Add(k);
            _kindFilter.SelectedIndex = 0;

            _countryFilter = MakeFilterCombo(160);
            _countryFilter.Items.Add("Tất cả quốc gia");
            foreach (string c in _allRows.Select(r => r.Country).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c))
                _countryFilter.Items.Add(c);
            _countryFilter.SelectedIndex = 0;

            _hideInappCheck = new CheckBox
            {
                Text = "Ẩn mua 1 lần (inapp)",
                AutoSize = true,
                Margin = new Padding(10, 6, 8, 0),
                ForeColor = Color.FromArgb(51, 65, 85)
            };

            _searchBox = new TextBox
            {
                Width = 220,
                Margin = new Padding(4, 3, 8, 0),
                PlaceholderText = "Tìm SKU, Offer ID, Tag, Tài khoản..."
            };

            var resetBtn = new Button
            {
                Text = "Đặt lại",
                Height = 26,
                Width = 72,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                Margin = new Padding(4, 2, 0, 0)
            };
            resetBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);

            filterPanel.Controls.Add(MakeFilterLabel("Phân loại:"));
            filterPanel.Controls.Add(_planFilter);
            filterPanel.Controls.Add(MakeFilterLabel("Loại offer:"));
            filterPanel.Controls.Add(_kindFilter);
            filterPanel.Controls.Add(MakeFilterLabel("Quốc gia:"));
            filterPanel.Controls.Add(_countryFilter);
            filterPanel.Controls.Add(_hideInappCheck);
            filterPanel.Controls.Add(MakeFilterLabel("Tìm:"));
            filterPanel.Controls.Add(_searchBox);
            filterPanel.Controls.Add(resetBtn);

            _compareGrid = CreateStyledGrid();
            ConfigureComparisonColumns(_compareGrid);
            _compareGrid.RowPrePaint += CompareGrid_RowPrePaint;
            _compareGrid.ColumnHeaderMouseClick += CompareGrid_ColumnHeaderMouseClick;

            _detailGrid = CreateStyledGrid();
            ConfigureDetailColumns(_detailGrid);

            var tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 4)
            };
            var tabCompare = new TabPage("So sánh giá (USD) & Phân loại") { Padding = new Padding(6), BackColor = Color.White };
            var tabDetail = new TabPage("Chi tiết từng Phase (gốc)") { Padding = new Padding(6), BackColor = Color.White };
            tabCompare.Controls.Add(_compareGrid);
            tabDetail.Controls.Add(_detailGrid);
            tabs.TabPages.Add(tabCompare);
            tabs.TabPages.Add(tabDetail);

            var bottomPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 46,
                BackColor = Color.White,
                Padding = new Padding(14, 7, 14, 7)
            };
            _footerStatus = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(71, 85, 105),
                AutoEllipsis = true
            };
            var openReportBtn = new Button
            {
                Dock = DockStyle.Right,
                Width = 170,
                Text = "Mở thư mục báo cáo",
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = Color.FromArgb(30, 41, 59),
                Cursor = Cursors.Hand
            };
            openReportBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            openReportBtn.Click += (_, _) => OpenReportFolder();

            bottomPanel.Controls.Add(_footerStatus);
            bottomPanel.Controls.Add(openReportBtn);

            Controls.Add(tabs);
            Controls.Add(filterPanel);
            Controls.Add(headerPanel);
            Controls.Add(bottomPanel);

            _planFilter.SelectedIndexChanged += (_, _) => ApplyFilter();
            _kindFilter.SelectedIndexChanged += (_, _) => ApplyFilter();
            _countryFilter.SelectedIndexChanged += (_, _) => ApplyFilter();
            _hideInappCheck.CheckedChanged += (_, _) => ApplyFilter();
            _searchBox.TextChanged += (_, _) => ApplyFilter();
            resetBtn.Click += (_, _) => ResetFilters();

            ApplyFilter();
        }

        private static string BuildCheapestSummary(List<OfferComparisonRow> rows)
        {
            var top = rows
                .Where(r => r.IsCheapestInCategory && r.CompareUsd.HasValue)
                .GroupBy(r => r.PlanCategory)
                .OrderBy(g => g.First().PlanOrder)
                .Take(4)
                .Select(g =>
                {
                    OfferComparisonRow r = g.First();
                    string usd = UsdExchangeRates.FormatUsd(r.CompareUsd);
                    return $"{r.PlanCategory}: {r.Country} ({usd})";
                });
            string joined = string.Join("  |  ", top);
            return string.IsNullOrEmpty(joined) ? string.Empty : "🏆 Rẻ nhất theo phân loại: " + joined;
        }

        private static Label MakeFilterLabel(string text) => new()
        {
            Text = text,
            AutoSize = true,
            Margin = new Padding(6, 6, 3, 0),
            ForeColor = Color.FromArgb(51, 65, 85),
            Font = new Font("Segoe UI Semibold", 8.5f)
        };

        private static ComboBox MakeFilterCombo(int width) => new()
        {
            Width = width,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 2, 6, 0)
        };

        private static DataGridView CreateStyledGrid()
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                AutoGenerateColumns = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = true,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                GridColor = Color.FromArgb(226, 232, 240),
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                EnableHeadersVisualStyles = false,
                ColumnHeadersHeight = 36,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells
            };
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = Color.FromArgb(30, 41, 59),
                SelectionBackColor = Color.FromArgb(241, 245, 249),
                Font = new Font("Segoe UI Semibold", 9f),
                Padding = new Padding(6, 0, 6, 0)
            };
            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(30, 41, 59),
                BackColor = Color.White,
                SelectionBackColor = Color.FromArgb(219, 234, 254),
                SelectionForeColor = Color.FromArgb(15, 23, 42),
                Padding = new Padding(6, 5, 6, 5),
                WrapMode = DataGridViewTriState.True
            };
            grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.FromArgb(248, 250, 252)
            };
            return grid;
        }

        private static DataGridViewTextBoxColumn MakeCol(string prop, string header, int width,
            DataGridViewContentAlignment align = DataGridViewContentAlignment.MiddleLeft,
            bool fill = false, bool bold = false)
        {
            var col = new DataGridViewTextBoxColumn
            {
                DataPropertyName = prop,
                Name = prop,
                HeaderText = header,
                Width = width,
                SortMode = DataGridViewColumnSortMode.Programmatic,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = align }
            };
            if (fill) col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            if (bold) col.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9f);
            return col;
        }

        private static void ConfigureComparisonColumns(DataGridView grid)
        {
            grid.Columns.AddRange(
                MakeCol("Badge", "Nổi bật", 92, DataGridViewContentAlignment.MiddleCenter, bold: true),
                MakeCol("PlanCategory", "Phân loại", 82, DataGridViewContentAlignment.MiddleCenter, bold: true),
                MakeCol("Country", "Quốc gia", 145),
                MakeCol("OfferKind", "Loại Offer", 132),
                MakeCol("BasePlanId", "Base Plan", 130),
                MakeCol("ProductId", "SKU / Product ID", 150),
                MakeCol("OfferId", "Offer ID", 150),
                MakeCol("FirstPhaseText", "Giá kỳ đầu", 155),
                MakeCol("FirstPhaseUsdText", "USD kỳ 1", 90, DataGridViewContentAlignment.MiddleRight, bold: true),
                MakeCol("RenewalText", "Giá gia hạn", 150),
                MakeCol("RenewalUsdText", "USD gia hạn", 94, DataGridViewContentAlignment.MiddleRight),
                MakeCol("DiscountText", "Giảm", 64, DataGridViewContentAlignment.MiddleCenter, bold: true),
                MakeCol("OfferTags", "Tags", 130),
                MakeCol("Serial", "Thiết bị", 120),
                MakeCol("AccountName", "Tài khoản", 140)
            );
        }

        private static void ConfigureDetailColumns(DataGridView grid)
        {
            grid.Columns.AddRange(
                MakeCol("Country", "Quốc gia", 135),
                MakeCol("Serial", "Thiết bị", 125),
                MakeCol("AccountName", "Tài khoản", 140),
                MakeCol("ProductType", "Loại", 58, DataGridViewContentAlignment.MiddleCenter),
                MakeCol("ProductId", "Product ID", 145),
                MakeCol("ProductTitle", "Tên gói", 145),
                MakeCol("BasePlanId", "Base Plan", 125),
                MakeCol("OfferId", "Offer ID", 145),
                MakeCol("OfferTags", "Tags", 125),
                MakeCol("Phase", "Phase", 54, DataGridViewContentAlignment.MiddleCenter),
                MakeCol("Price", "Giá gốc", 115, DataGridViewContentAlignment.MiddleRight),
                MakeCol("UsdPrice", "USD", 82, DataGridViewContentAlignment.MiddleRight, bold: true),
                MakeCol("Currency", "Tiền tệ", 66, DataGridViewContentAlignment.MiddleCenter),
                MakeCol("BillingPeriod", "Chu kỳ", 68, DataGridViewContentAlignment.MiddleCenter),
                MakeCol("Recurrence", "Lặp lại", 95),
                MakeCol("CacheExpires", "Cache hết hạn", 135)
            );
        }

        private void ResetFilters()
        {
            _planFilter.SelectedIndex = 0;
            _kindFilter.SelectedIndex = 0;
            _countryFilter.SelectedIndex = 0;
            _hideInappCheck.Checked = false;
            _searchBox.Text = string.Empty;
            _sortColumn = string.Empty;
            _sortDescending = false;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string plan = _planFilter.SelectedIndex > 0 ? _planFilter.SelectedItem?.ToString() : null;
            string kind = _kindFilter.SelectedIndex > 0 ? _kindFilter.SelectedItem?.ToString() : null;
            string country = _countryFilter.SelectedIndex > 0 ? _countryFilter.SelectedItem?.ToString() : null;
            bool hideInapp = _hideInappCheck.Checked;
            string q = (_searchBox.Text ?? string.Empty).Trim();

            IEnumerable<OfferComparisonRow> filtered = _allRows;
            if (plan != null)
                filtered = filtered.Where(r => string.Equals(r.PlanCategory, plan, StringComparison.Ordinal));
            if (kind == "Chỉ ưu đãi / giảm giá")
                filtered = filtered.Where(r => r.IsPromoOffer);
            else if (kind != null)
                filtered = filtered.Where(r => string.Equals(r.OfferKind, kind, StringComparison.Ordinal));
            if (country != null)
                filtered = filtered.Where(r => string.Equals(r.Country, country, StringComparison.OrdinalIgnoreCase));
            if (hideInapp)
                filtered = filtered.Where(r => string.Equals(r.ProductType, "subs", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(q))
                filtered = filtered.Where(r => MatchesComparisonSearch(r, q));

            _currentRows = SortRows(filtered).ToList();
            _compareGrid.DataSource = null;
            _compareGrid.DataSource = _currentRows;

            IEnumerable<BillingOfferInfo> filteredDetails = _rawPhases;
            if (country != null)
                filteredDetails = filteredDetails.Where(r => string.Equals(r.Country, country, StringComparison.OrdinalIgnoreCase));
            if (hideInapp)
                filteredDetails = filteredDetails.Where(r => string.Equals(r.ProductType, "subs", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(q))
                filteredDetails = filteredDetails.Where(r => MatchesDetailSearch(r, q));

            _detailGrid.DataSource = null;
            _detailGrid.DataSource = filteredDetails.ToList();

            _footerStatus.Text = $"Hiển thị {_currentRows.Count} / {_allRows.Count} gói-offer  |  Báo cáo CSV: {_reportPath}";
        }

        private IEnumerable<OfferComparisonRow> SortRows(IEnumerable<OfferComparisonRow> rows)
        {
            if (string.IsNullOrEmpty(_sortColumn)) return rows;

            Func<OfferComparisonRow, object> keySelector = _sortColumn switch
            {
                nameof(OfferComparisonRow.Badge) => r => r.IsCheapestInCategory ? 0 : (r.DiscountPercent.HasValue ? 1 : 2),
                nameof(OfferComparisonRow.PlanCategory) => r => r.PlanOrder,
                nameof(OfferComparisonRow.Country) => r => r.Country,
                nameof(OfferComparisonRow.OfferKind) => r => r.OfferKind,
                nameof(OfferComparisonRow.BasePlanId) => r => r.BasePlanId,
                nameof(OfferComparisonRow.ProductId) => r => r.ProductId,
                nameof(OfferComparisonRow.OfferId) => r => r.OfferId,
                nameof(OfferComparisonRow.FirstPhaseText) => r => r.FirstPhaseUsd ?? decimal.MaxValue,
                nameof(OfferComparisonRow.FirstPhaseUsdText) => r => r.FirstPhaseUsd ?? decimal.MaxValue,
                nameof(OfferComparisonRow.RenewalText) => r => r.RenewalUsd ?? decimal.MaxValue,
                nameof(OfferComparisonRow.RenewalUsdText) => r => r.RenewalUsd ?? decimal.MaxValue,
                nameof(OfferComparisonRow.DiscountText) => r => r.DiscountPercent ?? -1,
                nameof(OfferComparisonRow.OfferTags) => r => r.OfferTags,
                nameof(OfferComparisonRow.Serial) => r => r.Serial,
                nameof(OfferComparisonRow.AccountName) => r => r.AccountName,
                _ => r => r.PlanOrder
            };

            return _sortDescending
                ? rows.OrderByDescending(keySelector)
                : rows.OrderBy(keySelector);
        }

        private void CompareGrid_ColumnHeaderMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.ColumnIndex < 0) return;
            string colName = _compareGrid.Columns[e.ColumnIndex].Name;
            if (string.Equals(_sortColumn, colName, StringComparison.Ordinal))
                _sortDescending = !_sortDescending;
            else
            {
                _sortColumn = colName;
                _sortDescending = false;
            }
            ApplyFilter();
            _compareGrid.Columns[e.ColumnIndex].HeaderCell.SortGlyphDirection =
                _sortDescending ? SortOrder.Descending : SortOrder.Ascending;
        }

        private void CompareGrid_RowPrePaint(object sender, DataGridViewRowPrePaintEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _compareGrid.Rows.Count) return;
            if (_compareGrid.Rows[e.RowIndex].DataBoundItem is not OfferComparisonRow item) return;

            DataGridViewRow row = _compareGrid.Rows[e.RowIndex];
            if (item.IsCheapestInCategory)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(236, 253, 245);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(6, 78, 59);
            }
            else if (item.IsPromoOffer)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(239, 246, 255);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(30, 58, 138);
            }
        }

        private static bool MatchesComparisonSearch(OfferComparisonRow r, string q) =>
            Contains(r.Country, q) || Contains(r.Serial, q) || Contains(r.AccountName, q) ||
            Contains(r.ProductId, q) || Contains(r.BasePlanId, q) || Contains(r.ProductTitle, q) ||
            Contains(r.OfferId, q) || Contains(r.OfferTags, q) || Contains(r.PlanCategory, q);

        private static bool MatchesDetailSearch(BillingOfferInfo r, string q) =>
            Contains(r.Country, q) || Contains(r.Serial, q) || Contains(r.AccountName, q) ||
            Contains(r.ProductId, q) || Contains(r.BasePlanId, q) || Contains(r.ProductTitle, q) ||
            Contains(r.OfferId, q) || Contains(r.OfferTags, q) || Contains(r.Currency, q);

        private static bool Contains(string source, string query) =>
            !string.IsNullOrEmpty(source) && source.Contains(query, StringComparison.OrdinalIgnoreCase);

        private void OpenReportFolder()
        {
            if (string.IsNullOrEmpty(_reportPath)) return;
            try { Process.Start("explorer.exe", "/select,\"" + _reportPath + "\""); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Không mở được báo cáo"); }
        }
    }
}
