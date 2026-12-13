using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WinFormsApp2.classes;

namespace SmartHome
{
    public partial class Energycontrol
    {
        private readonly EnergyReportService energyReportService = new();
        private CancellationTokenSource? energyReportCts;
        private Task? pendingEnergyReportCancelTask;
        private EnergyReportResult? lastEnergyReport;
        private bool energyReportRunning;
        private int reportRunSequence;

        private Panel? pnlEnergyReport;
        private Button? btnJumpEnergyReport;
        private ComboBox? cmbEnergyReportPeriod;
        private Button? btnGenerateEnergyReport;
        private Button? btnCancelEnergyReport;
        private Button? btnExportEnergyReport;
        private WinFormsApp2.Controls.SimpleProgressBar? pbEnergyReport;
        private Label? lblEnergyReportPercent;
        private Label? lblEnergyReportStatus;
        private Label? lblEnergyReportStats;
        private Label? lblReportSummaryBanner;
        private DataGridView? dgvEnergyReport;
        private ListBox? lstEnergyReportLog;

        private Font? reportTitleFont;
        private Font? reportSubFont;
        private Font? reportBoldFont;
        private Font? reportBodyFont;

        private void InitializeEnergyReportModule()
        {
            reportTitleFont = new Font("Segoe UI", 13F, FontStyle.Bold);
            reportSubFont = new Font("Segoe UI", 9F, FontStyle.Regular);
            reportBoldFont = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            reportBodyFont = new Font("Segoe UI", 9F, FontStyle.Regular);

            Color borderCol = Color.FromArgb(65, 90, 160);

            // Quick-access button in the open header area to scroll directly to the Report Generator
            btnJumpEnergyReport = new Button
            {
                Name = "btnJumpEnergyReport",
                Text = "⚡ Energy Report",
                Font = reportBoldFont,
                BackColor = Color.FromArgb(105, 67, 216),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Location = new Point(lblsticker.Right + 8, lblMan.Top),
                Size = new Size(Math.Max(100, lbldate.Left - lblsticker.Right - 16), 36)
            };
            btnJumpEnergyReport.FlatAppearance.BorderSize = 0;
            btnJumpEnergyReport.Click += (_, _) => ScrollToEnergyReportPanel();
            Controls.Add(btnJumpEnergyReport);
            btnJumpEnergyReport.BringToFront();
            UiRoundHelper.ApplyRoundedRegion(btnJumpEnergyReport, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);

            // Full-width Energy Report Card below existing energy panels
            pnlEnergyReport = new WinFormsApp2.Controls.RoundedCard
            {
                Name = "pnlEnergyReport",
                BackColor = Color.FromArgb(20, 27, 60),
                Location = new Point(15, 1068),
                Size = new Size(1576, 400)
            };

            Label lblReportHeading = new Label
            {
                Text = "Energy consumption report",
                Font = reportTitleFont,
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 14)
            };

            Label lblReportSubtitle = new Label
            {
                Text = "Select a period to analyze recorded consumption, including simulated usage.",
                Font = reportSubFont,
                ForeColor = Color.FromArgb(184, 179, 218),
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 42)
            };

            Label lblPeriod = new Label
            {
                Text = "Period:",
                Font = reportBoldFont,
                ForeColor = Color.FromArgb(184, 179, 218),
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(825, 22)
            };

            cmbEnergyReportPeriod = new ComboBox
            {
                Name = "cmbEnergyReportPeriod",
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(36, 43, 86),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = reportBodyFont,
                Location = new Point(885, 18),
                Size = new Size(175, 28)
            };
            cmbEnergyReportPeriod.Items.AddRange(new object[]
            {
                "Last 7 Days",
                "Last 30 Days",
                "Last 6 Months",
                "All Recorded Readings",
                "Today",
                "Custom date range"
            });
            cmbEnergyReportPeriod.SelectedIndex = 1;
            cmbEnergyReportPeriod.SelectedIndexChanged += (_, _) =>
            {
                lastEnergyReport = null;
                if (btnExportEnergyReport != null)
                    btnExportEnergyReport.Enabled = false;
            };

            btnGenerateEnergyReport = new Button
            {
                Name = "btnGenerateEnergyReport",
                Text = "Generate Report",
                Font = reportBoldFont,
                BackColor = Color.FromArgb(105, 67, 216),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Location = new Point(1075, 14),
                Size = new Size(165, 36)
            };
            btnGenerateEnergyReport.FlatAppearance.BorderSize = 0;
            btnGenerateEnergyReport.Click += BtnGenerateEnergyReport_Click;

            btnCancelEnergyReport = new Button
            {
                Name = "btnCancelEnergyReport",
                Text = "Cancel",
                Font = reportBoldFont,
                BackColor = Color.FromArgb(165, 45, 75),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Enabled = false,
                Location = new Point(1252, 14),
                Size = new Size(135, 36)
            };
            btnCancelEnergyReport.FlatAppearance.BorderSize = 0;
            btnCancelEnergyReport.Click += BtnCancelEnergyReport_Click;

            btnExportEnergyReport = new Button
            {
                Name = "btnExportEnergyReport",
                Text = "Export CSV",
                Font = reportBoldFont,
                BackColor = Color.FromArgb(40, 130, 110),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Enabled = false,
                Location = new Point(1400, 14),
                Size = new Size(155, 36)
            };
            btnExportEnergyReport.FlatAppearance.BorderSize = 0;
            btnExportEnergyReport.Click += BtnExportEnergyReport_Click;

            // Progress Bar + Percentage + State Status Label
            pbEnergyReport = new WinFormsApp2.Controls.SimpleProgressBar
            {
                Name = "pbEnergyReport",
                BarColor = Color.FromArgb(123, 72, 246),
                Maximum = 100,
                Value = 0,
                AccessibleRole = AccessibleRole.ProgressBar,
                Location = new Point(20, 72),
                Size = new Size(1465, 18)
            };

            lblEnergyReportPercent = new Label
            {
                Name = "lblEnergyReportPercent",
                Text = "0%",
                Font = reportBoldFont,
                ForeColor = Color.FromArgb(56, 217, 245),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(1490, 69),
                Size = new Size(65, 22)
            };

            lblEnergyReportStatus = new Label
            {
                Name = "lblEnergyReportStatus",
                Text = "Status: Ready — Select a period and click Generate Report.",
                Font = reportBoldFont,
                ForeColor = Color.Silver,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                Location = new Point(20, 96),
                Size = new Size(1050, 22)
            };

            lblEnergyReportStats = new Label
            {
                Name = "lblEnergyReportStats",
                Text = "Runs — Completed: 0 | Cancelled: 0 | Failed: 0",
                Font = reportSubFont,
                ForeColor = Color.FromArgb(169, 177, 207),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(1080, 96),
                Size = new Size(475, 22)
            };

            lblReportSummaryBanner = new Label
            {
                Name = "lblReportSummaryBanner",
                Text = "Report Summary: No report generated yet.",
                Font = reportBoldFont,
                ForeColor = Color.FromArgb(200, 220, 255),
                BackColor = Color.FromArgb(28, 36, 78),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                Location = new Point(20, 124),
                Size = new Size(1535, 32)
            };

            // Device Breakdown DataGridView
            dgvEnergyReport = new DataGridView
            {
                Name = "dgvEnergyReport",
                Location = new Point(20, 166),
                Size = new Size(1040, 216),
                BackgroundColor = Color.FromArgb(16, 24, 56),
                BorderStyle = BorderStyle.None,
                GridColor = Color.FromArgb(35, 48, 95),
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                EnableHeadersVisualStyles = false
            };
            dgvEnergyReport.RowTemplate.Height = 32;
            dgvEnergyReport.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(24, 34, 75);
            dgvEnergyReport.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(130, 170, 255);
            dgvEnergyReport.ColumnHeadersDefaultCellStyle.Font = reportBoldFont;
            dgvEnergyReport.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            dgvEnergyReport.ColumnHeadersHeight = 32;
            dgvEnergyReport.DefaultCellStyle.BackColor = Color.FromArgb(16, 24, 56);
            dgvEnergyReport.DefaultCellStyle.ForeColor = Color.White;
            dgvEnergyReport.DefaultCellStyle.Font = reportBodyFont;
            dgvEnergyReport.DefaultCellStyle.SelectionBackColor = Color.FromArgb(45, 65, 135);
            dgvEnergyReport.DefaultCellStyle.SelectionForeColor = Color.White;

            dgvEnergyReport.Columns.Add("Device", "Device");
            dgvEnergyReport.Columns.Add("Room", "Room");
            dgvEnergyReport.Columns.Add("Readings", "Readings");
            dgvEnergyReport.Columns.Add("TotalKWh", "Total kWh");
            dgvEnergyReport.Columns.Add("AvgDaily", "Avg / Day");
            dgvEnergyReport.Columns.Add("Cost", "Est. Cost");
            dgvEnergyReport.Columns.Add("CO2", "CO₂ (kg)");
            dgvEnergyReport.Columns.Add("Share", "Share");
            dgvEnergyReport.Columns.Add("PeakHour", "Peak Hour");
            dgvEnergyReport.Columns.Add("Rating", "Load Tier");

            // Activity & Insights ListBox
            Label lblInsightsHeader = new Label
            {
                Text = "Live Progress Log & Recommendations",
                Font = reportBoldFont,
                ForeColor = Color.FromArgb(130, 170, 255),
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(1078, 166)
            };

            lstEnergyReportLog = new ListBox
            {
                Name = "lstEnergyReportLog",
                Location = new Point(1078, 190),
                Size = new Size(477, 192),
                BackColor = Color.FromArgb(16, 24, 56),
                ForeColor = Color.FromArgb(225, 232, 255),
                BorderStyle = BorderStyle.FixedSingle,
                Font = reportBodyFont,
                HorizontalScrollbar = true
            };
            lstEnergyReportLog.Items.Add("Ready to analyze smart home energy consumption.");

            pnlEnergyReport.Controls.Add(lblReportHeading);
            pnlEnergyReport.Controls.Add(lblReportSubtitle);
            pnlEnergyReport.Controls.Add(lblPeriod);
            pnlEnergyReport.Controls.Add(cmbEnergyReportPeriod);
            pnlEnergyReport.Controls.Add(btnGenerateEnergyReport);
            pnlEnergyReport.Controls.Add(btnCancelEnergyReport);
            pnlEnergyReport.Controls.Add(btnExportEnergyReport);
            pnlEnergyReport.Controls.Add(pbEnergyReport);
            pnlEnergyReport.Controls.Add(lblEnergyReportPercent);
            pnlEnergyReport.Controls.Add(lblEnergyReportStatus);
            pnlEnergyReport.Controls.Add(lblEnergyReportStats);
            pnlEnergyReport.Controls.Add(lblReportSummaryBanner);
            pnlEnergyReport.Controls.Add(dgvEnergyReport);
            pnlEnergyReport.Controls.Add(lblInsightsHeader);
            pnlEnergyReport.Controls.Add(lstEnergyReportLog);

            Controls.Add(pnlEnergyReport);
            AddRoundedBorder(pnlEnergyReport, borderCol);
            UiRoundHelper.ApplyRoundedRegion(btnGenerateEnergyReport, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);
            UiRoundHelper.ApplyRoundedRegion(btnCancelEnergyReport, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);
            UiRoundHelper.ApplyRoundedRegion(btnExportEnergyReport, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);

            foreach (DataGridViewColumn column in dgvEnergyReport.Columns)
            {
                column.MinimumWidth = column.Index < 2 ? 108 : 94;
                column.SortMode = DataGridViewColumnSortMode.NotSortable; // keep the aggregate row last
            }
            lblEnergyReportStatus.AutoEllipsis = lblEnergyReportStats.AutoEllipsis = true;
            lblReportSummaryBanner.AutoEllipsis = true;
            void ArrangeReport()
            {
                int gap = WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(this, 14);
                int width = Math.Max(620, ClientSize.Width - 2 * gap - SystemInformation.VerticalScrollBarWidth);
                int y = Math.Max(pnlmydev.Bottom, Math.Max(pnlback.Bottom, pnlenergysum.Bottom)) + gap;
                int inner = width - 2 * gap;
                int line = reportBodyFont.Height + 8;
                pnlEnergyReport.SuspendLayout();
                try
                {
                    lblReportHeading.Location = new Point(gap, gap);
                    lblReportSubtitle.Location = new Point(gap, lblReportHeading.Bottom + 2);
                    int row = lblReportSubtitle.Bottom + gap;
                    lblPeriod.Location = new Point(gap, row + 6);
                    cmbEnergyReportPeriod.SetBounds(lblPeriod.Right + 8, row + 4, inner / 4, line);
                    int left = cmbEnergyReportPeriod.Right + gap;
                    int buttonWidth = (width - left - 3 * gap) / 3;
                    foreach (var button in new[] { btnGenerateEnergyReport, btnCancelEnergyReport, btnExportEnergyReport })
                    {
                        button.SetBounds(left, row, buttonWidth, line + 10);
                        left += buttonWidth + gap;
                    }
                    row = btnGenerateEnergyReport.Bottom + gap;
                    lblEnergyReportPercent.SetBounds(width - gap - 65, row, 65, line);
                    pbEnergyReport.SetBounds(gap, row + 5, inner - 72, line - 10);
                    lblEnergyReportStatus.SetBounds(gap, row + line, inner * 3 / 5, line);
                    lblEnergyReportStats.SetBounds(lblEnergyReportStatus.Right, row + line, inner * 2 / 5, line);
                    lblReportSummaryBanner.SetBounds(gap, row + 2 * line, inner, 2 * line);
                    dgvEnergyReport.SetBounds(gap, lblReportSummaryBanner.Bottom + gap, inner, 9 * line);
                    lblInsightsHeader.Location = new Point(gap, dgvEnergyReport.Bottom + gap);
                    lstEnergyReportLog.SetBounds(gap, lblInsightsHeader.Bottom + 4, inner, 4 * line);
                    pnlEnergyReport.SetBounds(gap + AutoScrollPosition.X, y, width, lstEnergyReportLog.Bottom + gap);
                }
                finally { pnlEnergyReport.ResumeLayout(); }
                AutoScrollMinSize = new Size(pnlchart.Right - AutoScrollPosition.X + gap,
                    pnlEnergyReport.Bottom - AutoScrollPosition.Y + gap);
            }
            SizeChanged += (_, _) => ArrangeReport();
            Load += (_, _) => ArrangeReport();
            ArrangeReport();
            UpdateEnergyReportServiceStatsLabel();
        }

        private void ScrollToEnergyReportPanel()
        {
            if (pnlEnergyReport == null || IsDisposed)
                return;

            AutoScrollPosition = new Point(0, pnlEnergyReport.Top - AutoScrollPosition.Y);
            pnlEnergyReport.Focus();
        }

        private bool TryChooseReportDates(out DateTime start, out DateTime end)
        {
            using var dialog = new Form
            {
                Text = "Energy report dates", ClientSize = new Size(360, 146),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false,
                MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(32, 38, 77), ForeColor = Color.White
            };
            var first = new DateTimePicker { Format = DateTimePickerFormat.Short, Bounds = new Rectangle(120, 16, 213, 24),
                MaxDate = DateTime.Today, Value = DateTime.Today.AddDays(-6), AccessibleName = "Start date" };
            var last = new DateTimePicker { Format = DateTimePickerFormat.Short, Bounds = new Rectangle(120, 52, 213, 24),
                MaxDate = DateTime.Today, AccessibleName = "End date" };
            var ok = new Button { Text = "Apply", Bounds = new Rectangle(153, 101, 85, 30) };
            var cancel = new Button { Text = "Cancel", Bounds = new Rectangle(248, 101, 85, 30), DialogResult = DialogResult.Cancel };
            ok.Click += (_, _) =>
            {
                if (first.Value.Date > last.Value.Date)
                    MessageBox.Show(dialog, "The start date must be on or before the end date.", "Energy report dates");
                else
                    dialog.DialogResult = DialogResult.OK;
            };
            dialog.Controls.AddRange([
                new Label { Text = "Start date", AutoSize = true, Location = new Point(17, 20) },
                new Label { Text = "End date", AutoSize = true, Location = new Point(17, 56) },
                first, last, ok, cancel
            ]);
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(dialog, popup: true);
            bool accepted = dialog.ShowDialog(this) == DialogResult.OK;
            start = first.Value.Date;
            end = last.Value.Date;
            return accepted;
        }

        private EnergyReportPeriod GetSelectedEnergyReportPeriod()
        {
            return (cmbEnergyReportPeriod?.SelectedIndex ?? 1) switch
            {
                0 => EnergyReportPeriod.Last7Days,
                1 => EnergyReportPeriod.Last30Days,
                2 => EnergyReportPeriod.Last6Months,
                4 => EnergyReportPeriod.Today,
                5 => EnergyReportPeriod.Custom,
                _ => EnergyReportPeriod.AllTime
            };
        }

        private async void BtnGenerateEnergyReport_Click(object? sender, EventArgs e)
        {
            if (energyReportRunning || IsDisposed || Disposing)
                return;

            if (!UserSession.IsLoggedIn)
            {
                SetEnergyReportStatus(EnergyOperationState.Failed, "Please log in first to generate an energy report.");
                MessageBox.Show(
                    "Please log in before generating an energy report.",
                    "Energy Report",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            EnergyReportPeriod period = GetSelectedEnergyReportPeriod();
            int userId = UserSession.UserID;

            // Clear any previous report immediately so a failed or cancelled run can never export stale data.
            lastEnergyReport = null;
            int runId = ++reportRunSequence;

            DateTime? from = null;
            DateTime? to = null;
            if (period == EnergyReportPeriod.Custom)
            {
                if (btnExportEnergyReport != null)
                    btnExportEnergyReport.Enabled = false;
                if (!TryChooseReportDates(out DateTime start, out DateTime end))
                    return;
                from = start;
                to = end;
            }

            CancellationTokenSource currentCts = new CancellationTokenSource();
            energyReportCts = currentCts;
            pendingEnergyReportCancelTask = null;
            CancellationToken token = currentCts.Token;

            SetEnergyReportRunningState(true);
            SafeReportUiUpdate(() =>
            {
                if (pbEnergyReport != null) pbEnergyReport.Value = 0;
                if (lblEnergyReportPercent != null) lblEnergyReportPercent.Text = "0%";
                if (lblReportSummaryBanner != null)
                    lblReportSummaryBanner.Text = $"Report Summary: Calculating ({EnergyReportService.GetPeriodLabel(period)})...";
                if (dgvEnergyReport != null) dgvEnergyReport.Rows.Clear();
                if (lstEnergyReportLog != null)
                {
                    lstEnergyReportLog.Items.Clear();
                    lstEnergyReportLog.Items.Add($"[{DateTime.Now:HH:mm:ss}] Starting background report ({EnergyReportService.GetPeriodLabel(period)})...");
                }
            });

            SetEnergyReportStatus(EnergyOperationState.Processing, "In Progress — Initializing background energy report...");

            // Progress<T> captures the WinForms SynchronizationContext for thread-safe GUI updates
            IProgress<EnergyReportProgress> progress = new Progress<EnergyReportProgress>(reportProgress =>
            {
                if (IsDisposed || Disposing || !energyReportRunning || runId != reportRunSequence)
                    return;

                SafeReportUiUpdate(() =>
                {
                    if (!energyReportRunning || runId != reportRunSequence)
                        return;

                    int clamped = Math.Clamp(reportProgress.Percentage, 0, 100);
                    if (pbEnergyReport != null)
                        pbEnergyReport.Value = clamped;

                    if (lblEnergyReportPercent != null)
                        lblEnergyReportPercent.Text = $"{clamped}%";

                    SetEnergyReportStatus(
                        reportProgress.State,
                        $"{reportProgress.Stage} — {reportProgress.DetailMessage}");

                    AppendEnergyReportLog($"[{DateTime.Now:HH:mm:ss}] ({clamped}%) {reportProgress.DetailMessage}");
                });
            });

            try
            {
                EnergyReportResult result = await energyReportService.GenerateReportAsync(
                    userId,
                    period,
                    progress,
                    token, from, to);

                if (IsDisposed || Disposing)
                    return;

                // Seal out any delayed Progress<T> callbacks from overwriting the completed UI state.
                reportRunSequence++;
                lastEnergyReport = result;
                RenderEnergyReportResult(result);
            }
            catch (OperationCanceledException)
            {
                reportRunSequence++;
                lastEnergyReport = null;

                if (!IsDisposed && !Disposing)
                {
                    SafeReportUiUpdate(() =>
                    {
                        if (pbEnergyReport != null) pbEnergyReport.Value = 0;
                        if (lblEnergyReportPercent != null) lblEnergyReportPercent.Text = "0%";
                        if (dgvEnergyReport != null) dgvEnergyReport.Rows.Clear();
                        if (lblReportSummaryBanner != null)
                            lblReportSummaryBanner.Text = "Report Summary: Report generation cancelled — no report available to export.";
                        SetEnergyReportStatus(
                            EnergyOperationState.Cancelled,
                            "Cancelled — Report generation was stopped safely. You may start a new report anytime.");
                        AppendEnergyReportLog($"[{DateTime.Now:HH:mm:ss}] Operation cancelled safely by user.");
                    });
                }
            }
            catch (Exception ex)
            {
                reportRunSequence++;
                lastEnergyReport = null;

                if (!IsDisposed && !Disposing)
                {
                    SafeReportUiUpdate(() =>
                    {
                        if (pbEnergyReport != null) pbEnergyReport.Value = 0;
                        if (lblEnergyReportPercent != null) lblEnergyReportPercent.Text = "0%";
                        if (dgvEnergyReport != null) dgvEnergyReport.Rows.Clear();
                        if (lblReportSummaryBanner != null)
                            lblReportSummaryBanner.Text = "Report Summary: Report generation failed — no report available to export.";
                        SetEnergyReportStatus(
                            EnergyOperationState.Failed,
                            $"Failed — {ex.Message}");
                        AppendEnergyReportLog($"[{DateTime.Now:HH:mm:ss}] ERROR: {ex.Message}");
                    });

                    MessageBox.Show(
                        "Unable to generate energy report:\n" + ex.Message,
                        "Energy Report Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (pendingEnergyReportCancelTask != null)
                {
                    try { await pendingEnergyReportCancelTask; } catch { }
                    pendingEnergyReportCancelTask = null;
                }

                if (ReferenceEquals(energyReportCts, currentCts))
                    energyReportCts = null;

                currentCts.Dispose();

                if (!IsDisposed && !Disposing)
                {
                    SetEnergyReportRunningState(false);
                    UpdateEnergyReportServiceStatsLabel();
                }
            }
        }

        private void BtnCancelEnergyReport_Click(object? sender, EventArgs e)
        {
            CancellationTokenSource? cts = energyReportCts;
            if (cts == null)
                return;

            try
            {
                if (cts.IsCancellationRequested)
                    return;

                if (btnCancelEnergyReport != null)
                {
                    btnCancelEnergyReport.Enabled = false;
                    btnCancelEnergyReport.Text = "Cancelling...";
                }

                SetEnergyReportStatus(EnergyOperationState.Processing, "Cancelling background calculation safely...");
                pendingEnergyReportCancelTask = cts.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
                // Already completed and disposed.
            }
        }

        private async void BtnExportEnergyReport_Click(object? sender, EventArgs e)
        {
            EnergyReportResult? reportToExport = lastEnergyReport;
            if (reportToExport == null || energyReportRunning || IsDisposed ||
                (dgvEnergyReport != null && dgvEnergyReport.Rows.Count == 0))
                return;

            using var dialog = new SaveFileDialog
            {
                Title = "Export Energy Consumption Report",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"SmartHome_Energy_Report_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            };

            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            if (IsDisposed || energyReportRunning || !ReferenceEquals(lastEnergyReport, reportToExport))
                return;

            if (btnExportEnergyReport != null)
            {
                btnExportEnergyReport.Enabled = false;
                btnExportEnergyReport.Text = "Exporting...";
            }

            try
            {
                await energyReportService.ExportReportToCsvAsync(reportToExport, dialog.FileName);
                AppendEnergyReportLog($"[{DateTime.Now:HH:mm:ss}] Exported report to {dialog.FileName}");
                SetEnergyReportStatus(EnergyOperationState.Completed, $"Completed — Report exported to {System.IO.Path.GetFileName(dialog.FileName)}");
            }
            catch (Exception ex)
            {
                SetEnergyReportStatus(EnergyOperationState.Failed, $"Export failed — {ex.Message}");
                MessageBox.Show(
                    "Unable to export report:\n" + ex.Message,
                    "Export Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed && btnExportEnergyReport != null)
                {
                    btnExportEnergyReport.Text = "Export CSV";
                    btnExportEnergyReport.Enabled = lastEnergyReport != null && !energyReportRunning;
                }
            }
        }

        private void RenderEnergyReportResult(EnergyReportResult result)
        {
            string Cost(decimal amount) => result.HasEnergySettings ? $"{amount:F2} {result.CurrencyCode}" : "No tariff";
            string Co2(decimal amount) => result.HasEnergySettings ? $"{amount:F2} kg" : "No factor";
            SafeReportUiUpdate(() =>
            {
                if (pbEnergyReport != null) pbEnergyReport.Value = 100;
                if (lblEnergyReportPercent != null) lblEnergyReportPercent.Text = "100%";

                if (lblReportSummaryBanner != null)
                {
                    lblReportSummaryBanner.Text =
                        $"Period: {result.PeriodLabel}   |   " +
                        $"Total: {EnergyPowerModel.FormatUsage(result.TotalEnergyKWh)}   |   " +
                        $"Cost: {Cost(result.TotalCost)}   |   " +
                        $"CO₂: {Co2(result.TotalCo2Kg)}   |   " +
                        $"30-Day Est: {Cost(result.ProjectedMonthlyCost)}   |   " +
                        (result.HasRecordedEcoSavings
                            ? $"Eco Savings: {Cost(result.EcoSavingsCost)}   |   "
                            : "Eco Savings: Not recorded   |   ") +
                        $"Peak: {result.PeakHourSummary}";
                }

                if (dgvEnergyReport != null)
                {
                    dgvEnergyReport.SuspendLayout();
                    try
                    {
                        dgvEnergyReport.Rows.Clear();
                        foreach (var item in result.Devices)
                        {
                            int rowIdx = dgvEnergyReport.Rows.Add(
                                item.DeviceName,
                                item.RoomName,
                                item.ReadingsCount,
                                EnergyPowerModel.FormatUsage(item.TotalEnergyKWh),
                                EnergyPowerModel.FormatUsage(item.AverageDailyKWh),
                                Cost(item.EstimatedCost),
                                Co2(item.Co2EmissionsKg),
                                $"{item.SharePercentage:0.0}%",
                                item.PeakHourLabel,
                                item.EfficiencyRating);

                            DataGridViewCell tierCell = dgvEnergyReport.Rows[rowIdx].Cells["Rating"];
                            tierCell.Style.ForeColor = item.EfficiencyRating switch
                            {
                                "High Load" => Color.IndianRed,
                                "Moderate" => Color.Gold,
                                _ => Color.LimeGreen
                            };
                        }

                        int totalIdx = dgvEnergyReport.Rows.Add(
                            $"TOTAL ({result.Devices.Count} Devices)",
                            $"{result.Rooms.Count} Rooms",
                            result.TotalReadingsAnalyzed,
                            EnergyPowerModel.FormatUsage(result.TotalEnergyKWh),
                            EnergyPowerModel.FormatUsage(result.ProjectedMonthlyEnergyKWh / 30m),
                            $"{Cost(result.TotalCost)}",
                            $"{Co2(result.TotalCo2Kg)}",
                            result.TotalEnergyKWh > 0 ? "100.0%" : "0.0%",
                            result.PeakHourSummary,
                            $"Thread #{result.WorkerThreadId}");

                        DataGridViewRow totalRow = dgvEnergyReport.Rows[totalIdx];
                        totalRow.DefaultCellStyle.BackColor = Color.FromArgb(26, 38, 84);
                        totalRow.DefaultCellStyle.ForeColor = Color.FromArgb(56, 217, 245);
                        totalRow.DefaultCellStyle.Font = reportBoldFont;
                    }
                    finally
                    {
                        dgvEnergyReport.ResumeLayout();
                    }
                }

                AppendEnergyReportLog("--------------------------------------------------");
                AppendEnergyReportLog($"Report #{result.ReportRunNumber} Insights (Worker Thread #{result.WorkerThreadId}, {result.ElapsedDuration.TotalSeconds:0.00}s):");
                foreach (string insight in result.Insights)
                {
                    AppendEnergyReportLog("• " + insight);
                }

                SetEnergyReportStatus(
                    EnergyOperationState.Completed,
                    $"Completed — Report #{result.ReportRunNumber} analyzed {result.TotalReadingsAnalyzed:N0} readings in {result.ElapsedDuration.TotalSeconds:0.00}s.");
            });
        }

        private void SetEnergyReportRunningState(bool running)
        {
            energyReportRunning = running;
            SafeReportUiUpdate(() =>
            {
                if (btnGenerateEnergyReport != null)
                {
                    btnGenerateEnergyReport.Enabled = !running;
                    btnGenerateEnergyReport.Text = running ? "Calculating..." : "Generate Report";
                }

                if (btnCancelEnergyReport != null)
                {
                    btnCancelEnergyReport.Enabled = running;
                    btnCancelEnergyReport.Text = "Cancel";
                }

                if (cmbEnergyReportPeriod != null)
                    cmbEnergyReportPeriod.Enabled = !running;

                if (btnExportEnergyReport != null)
                    btnExportEnergyReport.Enabled = !running && lastEnergyReport != null;
            });
        }

        private void SetEnergyReportStatus(EnergyOperationState state, string message)
        {
            SafeReportUiUpdate(() =>
            {
                if (lblEnergyReportStatus == null)
                    return;

                lblEnergyReportStatus.Text = $"Status: {message}";
                lblEnergyReportStatus.ForeColor = state switch
                {
                    EnergyOperationState.Processing => Color.FromArgb(56, 217, 245),
                    EnergyOperationState.Completed => Color.LimeGreen,
                    EnergyOperationState.Cancelled => Color.Orange,
                    EnergyOperationState.Failed => Color.IndianRed,
                    _ => Color.Silver
                };
            });
        }

        private void UpdateEnergyReportServiceStatsLabel()
        {
            EnergyReportServiceStats stats = EnergyReportService.GetStatistics();
            SafeReportUiUpdate(() =>
            {
                if (lblEnergyReportStats == null)
                    return;

                string lastText = stats.LastGeneratedAt.HasValue
                    ? $" | Last: {stats.LastGeneratedAt.Value:HH:mm:ss}"
                    : "";

                lblEnergyReportStats.Text =
                    $"Done {stats.CompletedCount} | Cancelled {stats.CancelledCount} | Failed {stats.FailedCount}{lastText}";
            });
        }

        private void AppendEnergyReportLog(string line)
        {
            if (lstEnergyReportLog == null || lstEnergyReportLog.IsDisposed)
                return;

            lstEnergyReportLog.Items.Add(line);
            if (lstEnergyReportLog.Items.Count > 120)
                lstEnergyReportLog.Items.RemoveAt(0);

            lstEnergyReportLog.TopIndex = Math.Max(0, lstEnergyReportLog.Items.Count - 1);
        }

        private void SafeReportUiUpdate(Action action)
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;

                try
                {
                    Invoke(action);
                }
                catch (ObjectDisposedException)
                {
                    // Control disposed concurrently during shutdown.
                }
                catch (InvalidOperationException)
                {
                    // Window handle destroyed concurrently during shutdown.
                }
            }
            else
            {
                action();
            }
        }

        private void DisposeEnergyReportModule()
        {
            reportRunSequence++;
            lastEnergyReport = null;

            CancellationTokenSource? cts = energyReportCts;
            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Already disposed cleanly.
                }
            }

            reportTitleFont?.Dispose();
            reportSubFont?.Dispose();
            reportBoldFont?.Dispose();
            reportBodyFont?.Dispose();
        }
    }
}
