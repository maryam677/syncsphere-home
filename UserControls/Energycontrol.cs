using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using WinFormsApp2;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
namespace SmartHome{
    public partial class Energycontrol : UserControl
    {
        private readonly Font deviceSmallFont = new("Segoe UI", 9);
        private readonly Font deviceNameFont = new("Segoe UI", 10);
        private readonly Font deviceHeadingFont = new("Segoe UI", 12);
        private readonly Font rankingHeadingFont = new("Segoe UI", 12, FontStyle.Bold);
        private readonly Font roomGridFont = new("Segoe UI", 9.5f);
        private readonly Font roomGridHeadingFont = new("Segoe UI", 9.5f, FontStyle.Bold);
        private readonly System.Windows.Forms.Timer clockTimer;
        private readonly CancellationTokenSource energyDataLifetime = new();
        private readonly CancellationToken energyDataToken;
        private bool loadingEnergyData;
        private int overviewVersion;
        private DateTime nextLivePoll;
        private object?[][]? renderedOverview;
        private readonly System.Windows.Forms.ToolTip ecoInfo = new();
        private (decimal Normal, decimal Reduced)? liveDemand;
        private readonly Label currentDemand = new()
        {
            AutoSize = true, BackColor = Color.Transparent, ForeColor = Color.White, Location = new Point(21, 95), Text = "Current: N/A"
        };
        private bool EnergyDataUnavailable => energyDataToken.IsCancellationRequested || IsDisposed || Disposing;

        public Energycontrol()
        {
            energyDataToken = energyDataLifetime.Token;
            InitializeComponent();
            pnluse.Controls.Add(currentDemand);
            currentDemand.Top = label7.Bottom + 2;
            lblTodayChange.Top = currentDemand.Bottom + 2;
            lblst.Hide();
            lblgo.Hide();
            lbllogo.Hide();
            lblaction.Text = "Recommendation";
            lblfor.Text = "Forecast";
            int sectionTop = lblplanner.Bottom + 4;
            int band = (pnlwea.ClientSize.Height - sectionTop - 6) / 3;
            foreach (var (heading, content) in new[] { (lblalart, lblWeatherTemperature), (lblfor, lblWeatherForecast), (lblaction, lblWeatherAction) })
            {
                heading.AutoSize = false;
                heading.SetBounds(14, sectionTop, pnlwea.Width - 28, heading.Font.Height + 2);
                content.AutoSize = false;
                content.AutoEllipsis = true;
                content.SetBounds(14, heading.Bottom, pnlwea.Width - 28, Math.Max(1, band - heading.Height - 2));
                sectionTop += band;
            }
            lblsaving.Width = pnleco.ClientSize.Width - lblsaving.Left - 12;
            lblsaving.Text = "Saving — W now";
            foreach (Control control in pnlmydev.Controls)
                control.Hide();
            foreach (Control control in pnltop.Controls)
                control.Visible = control == lbltop;
            chkeco.Enabled = false;
            lblcost.Text = "Est. cost";
            label5.Text = "Est. CO₂";
            lbltotal.Text = "Total energy";
            lblene.Text += " · Includes simulated usage";

            Action updateClock = () =>
            {
                if (IsDisposed || Disposing)
                    return;

                DateTime now = DateTime.Now;
                string date = now.ToString("ddd, MMM d, yyyy");
                string time = now.ToString("hh:mm tt");
                if (lbldate.Text != date)
                    lbldate.Text = date;
                if (lbltime.Text != time)
                    lbltime.Text = time;
            };

            updateClock();

            clockTimer = new System.Windows.Forms.Timer();
            clockTimer.Interval = 1000; // 1000 مللي ثانية = ثانية واحدة
            clockTimer.Tick += (_, _) =>
            {
                updateClock();
                if (Visible && DateTime.UtcNow >= nextLivePoll)
                {
                    nextLivePoll = DateTime.UtcNow.AddSeconds(5);
                    _ = LoadEcoModeAsync();
                }
            };
            clockTimer.Start();

            Disposed += (_, _) =>
            {
                EnergySettingsService.Changed -= OnEcoSettingsChanged;
                SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnEnergyDeviceUpdate;
                clockTimer.Stop();
                clockTimer.Dispose();
                ecoInfo.Dispose();
                energyDataLifetime.Cancel();
                energyDataLifetime.Dispose();
                DisposeEnergyReportModule();
                deviceSmallFont.Dispose();
                deviceNameFont.Dispose();
                deviceHeadingFont.Dispose();
                rankingHeadingFont.Dispose();
                roomGridFont.Dispose();
                roomGridHeadingFont.Dispose();
            };

            DoubleBuffered = true;
            ConfigureRoomEnergyGrid();

            AddPanelHoverEffect(pnluse);
            AddPanelHoverEffect(pnlTotalEnergy);
            AddPanelHoverEffect(pnlcost);
            AddPanelHoverEffect(pnlmain);
            AddPanelHoverEffect(pnlpeak);
            AddPanelHoverEffect(pnleco);
            AddPanelHoverEffect(pnlback);

           

            Color borderCol = Color.FromArgb(65, 90, 160);

            AddRoundedBorder(pnlmydev, borderCol);
            AddRoundedBorder(pnluse, borderCol);
            pnluse.Paint -= pnluse_Paint;
            pnluse.Paint += pnluse_Paint;
            AddRoundedBorder(pnlTotalEnergy, borderCol);
            AddRoundedBorder(pnlcost, borderCol);
            AddRoundedBorder(pnlmain, borderCol);
            AddRoundedBorder(pnlpeak, borderCol);
            AddRoundedBorder(pnlenergysum, borderCol);
            AddRoundedBorder(pnlwea, borderCol);
            AddRoundedBorder(pnlback, borderCol);
            pnlback.Paint -= pnlback_Paint;
            pnlback.Paint += pnlback_Paint;
            AddRoundedBorder(pnltop,borderCol);
            AddRoundedBorder(pnleco, borderCol);

            if (LicenseManager.UsageMode != LicenseUsageMode.Designtime)
            {
                EnergySettingsService.Changed += OnEcoSettingsChanged;
                SecurityNetworkingService.Instance.DeviceUpdateReceived += OnEnergyDeviceUpdate;
                InitializeEnergyReportModule();
            }

        }

        private void AddRoundedBorder(Panel pnl, Color borderColor, int radius = WinFormsApp2.Controls.RoundedUIHelper.CardRadius)
        {
            WinFormsApp2.Controls.RoundedUIHelper.UseCustomPanelPainting(pnl);
            pnl.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

                // مسح الزوايا الحادة بلون خلفية الشاشة
                Color parentBg = pnl.Parent != null ? pnl.Parent.BackColor : Color.FromArgb(10, 15, 38);
                using (SolidBrush bgBrush = new SolidBrush(parentBg))
                {
                    e.Graphics.FillRectangle(bgBrush, pnl.ClientRectangle);
                }

                RectangleF rect = new RectangleF(0.5f, 0.5f, pnl.Width - 1.5f, pnl.Height - 1.5f);
                using (var path = WinFormsApp2.Controls.RoundedUIHelper.CreatePath(rect,
                    WinFormsApp2.Controls.RoundedUIHelper.ScaleRadius(pnl, radius)))
                {

                    // تلوين الكارت من جوه بحواف ناعمة
                    using (SolidBrush cardBrush = new SolidBrush(pnl.BackColor))
                    {
                        e.Graphics.FillPath(cardBrush, path);
                    }

                    // رسم البرواز الناعم
                    using (Pen pen = new Pen(ThemeManager.Line(borderColor), 1.5f))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            };
        }
        private void OnEnergyDeviceUpdate(DeviceUpdatePayload update) =>
            UiThreadHelper.RunSafe(this, () =>
            {
                if (Visible)
                {
                    _ = LoadEcoModeAsync();
                    RefreshSimulatedEnergy();
                }
            });

        private async Task LoadEnergyOverviewAsync()
        {
            int userId = UserSession.UserID;
            if (EnergyDataUnavailable || userId <= 0)
                return;

            int version = ++overviewVersion;
            try
            {
                bool tracksSavings = await EnergySettingsService.HasRecordedSavingsAsync(energyDataToken);
                string savings = tracksSavings ? "SUM(E.EcoSavingsKWh)" : "CAST(NULL AS decimal(16,8))";
                using DataTable table = await DatabaseHelper.ExecuteQueryAsync($"""
                    SELECT R.RoomID, R.RoomName, D.DeviceID, D.DeviceName, D.DeviceType, D.IsOn, D.IsOnline,
                        CASE WHEN {LightingRepository.TypeSql} IN {LightingRepository.LightTypes}
                            THEN {LightingRepository.SavedLevelSql} ELSE 100 END AS Brightness,
                        ES.IsEcoModeEnabled AS Eco,
                        COALESCE(SUM(E.EnergyKWh), 0) AS TotalEnergy,
                        COALESCE(SUM(CASE WHEN E.ReadingTime >= @Today AND E.ReadingTime < DATEADD(day, 1, @Today)
                            THEN E.EnergyKWh END), 0) AS TodayEnergy,
                        {savings} AS SavedEnergy,
                        ES.ElectricityRate AS Rate, ES.CO2Factor AS Co2, ES.CurrencyCode AS Currency
                    FROM dbo.Users U
                    LEFT JOIN dbo.EnergySettings ES ON ES.UserID = U.UserID
                    LEFT JOIN dbo.Rooms R ON R.UserID = U.UserID
                    LEFT JOIN dbo.Devices D ON D.RoomID = R.RoomID
                    LEFT JOIN dbo.DeviceLightingSettings S ON S.DeviceID = D.DeviceID
                    LEFT JOIN dbo.LightingSettings F ON F.RoomID = R.RoomID
                    LEFT JOIN dbo.EnergyReadings E ON E.DeviceID = D.DeviceID
                    WHERE U.UserID = @UserID
                    GROUP BY R.RoomID, R.RoomName, D.DeviceID, D.DeviceName, D.DeviceType, D.IsOn, D.IsOnline,
                        S.Brightness, F.Brightness, ES.IsEcoModeEnabled, ES.ElectricityRate, ES.CO2Factor, ES.CurrencyCode
                    ORDER BY D.DeviceID;
                    """, energyDataToken, new SqlParameter("@UserID", userId),
                    new SqlParameter("@Today", SqlDbType.Date) { Value = DateTime.Today });

                if (EnergyDataUnavailable || userId != UserSession.UserID || version != overviewVersion || table.Rows.Count == 0)
                    return;

                DataRow[] rows = table.Rows.Cast<DataRow>().ToArray();
                var devices = rows.Where(row => !row.IsNull("DeviceID")).ToArray();
                DataRow settings = rows[0];
                decimal? rate = settings.Field<decimal?>("Rate");
                decimal? co2 = settings.Field<decimal?>("Co2");
                string currency = settings.Field<string>("Currency")?.Trim() ?? "";
                decimal total = devices.Sum(row => row.Field<decimal>("TotalEnergy"));
                decimal today = devices.Sum(row => row.Field<decimal>("TodayEnergy"));
                decimal saved = devices.Sum(row => row.Field<decimal?>("SavedEnergy") ?? 0m);

                lblene.Text = NetworkManager.Instance.IsAuthenticated
                    ? "Simulated energy · Authenticated TCP"
                    : "Simulated energy · Local SQL";
                ecoInfo.SetToolTip(lblene, "The readings are modeled consumption estimates.");
                label7.Text = EnergyPowerModel.FormatUsage(today);
                lblnum.Text = EnergyPowerModel.FormatUsage(total);
                label2.Text = FormatCost(total, rate, currency);
                label4.Text = co2.HasValue ? $"{total * co2:F2} kg" : "No factor";
                ecoInfo.SetToolTip(label2, rate.HasValue
                    ? $"Configured flat tariff: {rate:0.####} {currency}/kWh"
                    : "No electricity tariff has been configured.");
                ecoInfo.SetToolTip(label4, co2.HasValue
                    ? $"Configured estimate: {co2:0.####} kg CO₂/kWh"
                    : "No emissions factor has been configured.");
                ecoInfo.SetToolTip(lblsaving, devices.Any(row => !row.IsNull("SavedEnergy"))
                    ? $"Recorded savings: {saved:0.0000} kWh · {FormatCost(saved, rate, currency)} · " +
                        (co2.HasValue ? $"{saved * co2:0.####} kg CO₂ avoided (est.)" : "CO₂ factor unavailable")
                    : "Historical Eco savings have not been recorded.");

                if (renderedOverview is { } prior && prior.Length == rows.Length &&
                    rows.Select((row, index) => row.ItemArray.SequenceEqual(prior[index])).All(equal => equal))
                    return;

                RenderRoomEnergy(rows, total, rate, currency, devices.Length);
                RenderTopDevices(devices.OrderByDescending(row => row.Field<decimal>("TotalEnergy")).Take(5).ToArray());
                RenderMyDevices(devices);
                renderedOverview = rows.Select(row => row.ItemArray).ToArray();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReportEnergyReadError("Unable to load energy overview: " + ex.Message);
            }
        }

        private void ConfigureRoomEnergyGrid()
        {
            dgvRooms.Columns.Clear();
            dgvRooms.RowTemplate.Height = 40;

            dgvRooms.Columns.Add("Room", "Room");
            dgvRooms.Columns.Add("Energy", "Energy");
            dgvRooms.Columns.Add("Cost", "Cost");
            dgvRooms.Columns.Add("Devices", "Devices");


            dgvRooms.AllowUserToAddRows = false;
            dgvRooms.ReadOnly = true;

            dgvRooms.BackgroundColor = Color.FromArgb(16, 24, 56);
            dgvRooms.BorderStyle = BorderStyle.None;
            dgvRooms.GridColor = Color.FromArgb(35, 48, 95);
            dgvRooms.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            dgvRooms.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            dgvRooms.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvRooms.EnableHeadersVisualStyles = false;

            dgvRooms.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(24, 34, 75);
            dgvRooms.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(130, 170, 255);
            dgvRooms.ColumnHeadersDefaultCellStyle.Font = roomGridHeadingFont;
            dgvRooms.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;

            dgvRooms.DefaultCellStyle.BackColor = Color.FromArgb(16, 24, 56);
            dgvRooms.DefaultCellStyle.ForeColor = Color.White;
            dgvRooms.DefaultCellStyle.Font = roomGridFont;
            dgvRooms.DefaultCellStyle.SelectionBackColor = Color.FromArgb(45, 65, 135);
            dgvRooms.DefaultCellStyle.SelectionForeColor = Color.White;
        }

        private static string FormatCost(decimal kwh, decimal? rate, string currency) =>
            rate.HasValue ? $"{kwh * rate:F2} {currency}" : "No tariff";

        private void RenderRoomEnergy(DataRow[] rows, decimal total, decimal? rate, string currency, int deviceCount)
        {
            int firstRow = dgvRooms.FirstDisplayedScrollingRowIndex;
            dgvRooms.Rows.Clear();

            foreach (var room in rows.Where(row => !row.IsNull("RoomID"))
                .GroupBy(row => row.Field<int>("RoomID"))
                .OrderBy(group => group.First().Field<string>("RoomName")))
            {
                decimal energy = room.Sum(row => row.Field<decimal>("TotalEnergy"));
                dgvRooms.Rows.Add(room.First().Field<string>("RoomName") ?? "Unnamed", EnergyPowerModel.FormatUsage(energy),
                    FormatCost(energy, rate, currency), room.Count(row => !row.IsNull("DeviceID")));
            }

            dgvRooms.Rows.Add("Total", EnergyPowerModel.FormatUsage(total), FormatCost(total, rate, currency), deviceCount);
            if (firstRow >= 0 && firstRow < dgvRooms.Rows.Count)
                dgvRooms.FirstDisplayedScrollingRowIndex = firstRow;

            DataGridViewRow totalRow = dgvRooms.Rows[dgvRooms.Rows.Count - 1];
            totalRow.DefaultCellStyle.BackColor = Color.FromArgb(26, 38, 84);
            totalRow.DefaultCellStyle.ForeColor = Color.FromArgb(56, 217, 245);
            totalRow.DefaultCellStyle.Font = roomGridHeadingFont;
        }

       

        private void lblsticker_Click(object sender, EventArgs e)
        {

        }

        private void label10_Click(object sender, EventArgs e)
        {

        }

        private void panel8_Paint(object sender, PaintEventArgs e)
        {

        }

        private void lblnov_Click(object sender, EventArgs e)
        {

        }

        private void panel6_Paint(object sender, PaintEventArgs e)
        {

        }

        private void lblsep_Click(object sender, EventArgs e)
        {

        }

        private void lbljul_Click(object sender, EventArgs e)
        {

        }

        private void lbl360_Click(object sender, EventArgs e)
        {

        }

        private void lbl600_Click(object sender, EventArgs e)
        {

        }

        private void lbl240_Click(object sender, EventArgs e)
        {

        }

        private void lbl0_Click(object sender, EventArgs e)
        {

        }

        private void lbl480_Click(object sender, EventArgs e)
        {

        }

        private void lbl120_Click(object sender, EventArgs e)
        {

        }

        private void label9_Click(object sender, EventArgs e)
        {

        }

        private void lblstick_Click(object sender, EventArgs e)
        {

        }

        private void lbldate_Click(object sender, EventArgs e)
        {

        }

        private void lbltime_Click(object sender, EventArgs e)
        {

        }

        private void label6_Click(object sender, EventArgs e)
        {

        }

        private void lblast_Click(object sender, EventArgs e)
        {

        }

        private void lblnum_Click(object sender, EventArgs e)
        {

        }

        private void label1_Click(object sender, EventArgs e)
        {

        }

        private void label3_Click(object sender, EventArgs e)
        {

        }

        private void label4_Click(object sender, EventArgs e)
        {

        }

        private void label12_Click(object sender, EventArgs e)
        {

        }

        private void panel2_Paint(object sender, PaintEventArgs e)
        {

        }

        private async void Energycontrol_Load(object sender, EventArgs e)
        {
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime || loadingEnergyData)
                return;

            loadingEnergyData = true;
            try
            {
                await Task.WhenAll(LoadEnergyOverviewAsync(), LoadEcoModeAsync());
                await LoadMonthlyEnergyAsync();
                await LoadSolarBatteryAsync();
                await LoadWeatherForecastAsync();
                await LoadMonthlySummaryAsync();
                await LoadPeakUsageAsync();
                await LoadEnergyChangesAsync();
            }
            catch (OperationCanceledException) when (energyDataToken.IsCancellationRequested)
            {
            }
            finally
            {
                loadingEnergyData = false;
                if (simulatedRefreshPending)
                    RefreshSimulatedEnergy();
            }
        }

        private bool refreshingSimulatedEnergy;
        private bool simulatedRefreshPending;

        internal async void RefreshSimulatedEnergy()
        {
            if (EnergyDataUnavailable || !UserSession.IsLoggedIn)
                return;

            simulatedRefreshPending = true;
            if (loadingEnergyData || refreshingSimulatedEnergy)
                return;

            simulatedRefreshPending = false;
            refreshingSimulatedEnergy = true;
            try
            {
                await LoadEnergyOverviewAsync();
                await LoadMonthlyEnergyAsync();
                await LoadMonthlySummaryAsync();
                await LoadPeakUsageAsync();
                await LoadEnergyChangesAsync();
                await LoadSolarBatteryAsync();
            }
            catch (OperationCanceledException) when (energyDataToken.IsCancellationRequested)
            {
            }
            finally
            {
                refreshingSimulatedEnergy = false;
                if (simulatedRefreshPending)
                    RefreshSimulatedEnergy();
            }
        }

        private void ReportEnergyReadError(string message, string title = "",
            MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
        {
            if (EnergyDataUnavailable)
                return;
            System.Diagnostics.Debug.WriteLine(message);
            lblene.Text = message.Split(['\r', '\n', ':'], 2)[0];
            ecoInfo.SetToolTip(lblene, message);
        }

        private void label13_Click(object sender, EventArgs e)
        {

        }

        private void lblactive_Click(object sender, EventArgs e)
        {

        }

        private bool isLoadingEco = true;
        private bool ecoReadInProgress;
        private bool ecoRefreshRequested;
        private bool savingEco;
        private bool confirmedEco;
        private bool ecoSaveFailed;

        private void OnEcoSettingsChanged(int userId) =>
            UiThreadHelper.RunSafe(this, () => _ = LoadEcoModeAsync());

        private async void checkBox1_CheckedChanged(object sender, EventArgs e)
        {
            UpdateEcoUI();
            RenderDemand(chkeco.Checked);
            int userId = UserSession.UserID;
            if (isLoadingEco || savingEco || userId <= 0)
                return;

            savingEco = true;
            chkeco.Enabled = false;
            try
            {
                await EnergySettingsService.SaveEcoModeAsync(userId, chkeco.Checked);
            }
            catch (Exception ex)
            {
                ecoSaveFailed = true;
                if (!EnergyDataUnavailable && userId == UserSession.UserID)
                {
                    chkeco.Checked = confirmedEco;
                    RenderDemand(confirmedEco);
                }
                ReportEnergyReadError("Unable to save Eco Mode: " + ex.Message);
            }
            finally
            {
                savingEco = false;
                if (!EnergyDataUnavailable && userId == UserSession.UserID)
                {
                    await LoadEcoModeAsync();
                    if (!EnergyDataUnavailable)
                        RefreshSimulatedEnergy();
                }
            }
        }

        private void UpdateEcoUI()       //مسؤول عن الالوان وشكل الزرار 
        {
            if (chkeco.Checked)
            {
                chkeco.Text = "ON";
                chkeco.BackColor = Color.FromArgb(46, 204, 113);

                lblactive.Text = "Active";
                lblactive.ForeColor = Color.FromArgb(46, 204, 113);
            }
            else
            {
                chkeco.Text = "OFF";
                chkeco.BackColor = Color.FromArgb(231, 76, 60);

                lblactive.Text = "Inactive";
                lblactive.ForeColor = Color.FromArgb(231, 76, 60);
            }
        }

        private void RenderDemand(bool enabled)
        {
            if (liveDemand is not { } demand)
                return;
            currentDemand.Text = $"Current: {(enabled ? demand.Reduced : demand.Normal):0.##} W";
            lblsaving.Text = $"Saving {(enabled ? demand.Normal - demand.Reduced : 0m):0.##} W now";
            RenderBatteryRuntime(enabled ? demand.Reduced : demand.Normal);
        }

        private async Task LoadEcoModeAsync()
        {
            int userId = UserSession.UserID;
            if (EnergyDataUnavailable || userId <= 0)
                return;

            ecoRefreshRequested = true;
            if (ecoReadInProgress || savingEco)
                return;

            ecoReadInProgress = true;
            try
            {
                while (ecoRefreshRequested && !savingEco && !EnergyDataUnavailable)
                {
                    ecoRefreshRequested = false;
                    var (enabled, normal, reduced) = await EnergyPowerModel.ReadLiveAsync(userId, energyDataToken);
                    if (EnergyDataUnavailable || userId != UserSession.UserID || savingEco)
                        return;
                    if (ecoRefreshRequested)
                        continue;

                    isLoadingEco = true;
                    confirmedEco = enabled;
                    chkeco.Checked = enabled;
                    UpdateEcoUI();
                    isLoadingEco = false;
                    ecoSaveFailed = false;
                    chkeco.Enabled = true;
                    liveDemand = (normal, reduced);
                    RenderDemand(enabled);
                }
            }
            catch (OperationCanceledException) when (energyDataToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Unable to refresh Eco Mode: " + ex.Message);
                if (!EnergyDataUnavailable && !savingEco)
                {
                    liveDemand = null;
                    currentDemand.Text = "Current: unavailable";
                    lblsaving.Text = "Live savings unavailable";
                    if (isLoadingEco || ecoSaveFailed)
                        lblactive.Text = "Unavailable";
                }
            }
            finally
            {
                ecoReadInProgress = false;
            }
        }

        private void lblpeak_Click(object sender, EventArgs e)
        {

        }

        private void lblcost_Click(object sender, EventArgs e)
        {

        }

        private void label2_Click(object sender, EventArgs e)
        {

        }

        private void label15_Click(object sender, EventArgs e)
        {

        }

        private void lblsave_Click(object sender, EventArgs e)
        {

        }

        private void lbl45_Click(object sender, EventArgs e)
        {

        }

        private void panel1_Paint(object sender, PaintEventArgs e)
        {

        }

        private void lblgo_Click(object sender, EventArgs e)
        {

        }

        private void label17_Click(object sender, EventArgs e)
        {

        }

        private void label21_Click(object sender, EventArgs e)
        {

        }

        private void lblener_Click(object sender, EventArgs e)
        {

        }


        private void btnAddDevice_Click(object sender, EventArgs e)
        {

            using (frmAddDevice popup = new frmAddDevice())
            {

                if (popup.ShowDialog() == DialogResult.OK)
                {

                }
            }
        }

        private void btnadd_Click(object sender, EventArgs e)
        {
            using (frmAddDevice popup = new frmAddDevice())
            {
                if (popup.ShowDialog() == DialogResult.OK)
                {
                }
            }
        }

        private void btnadd_Click_1(object sender, EventArgs e)
        {
            main? parentForm = FindForm() as main;


            if (parentForm != null)
            {
                parentForm.OpenDevicesPage();
            }
        }

        private string[] energyMonths = new string[6];
        private float[] energyValues = new float[6];

        private async Task LoadMonthlyEnergyAsync()
        {
            if (EnergyDataUnavailable)
                return;
            if (!UserSession.IsLoggedIn)
                return;

            DateTime firstMonth = new DateTime(
                DateTime.Today.Year,
                DateTime.Today.Month, 1).AddMonths(-5);

            string[] monthLabels = Enumerable.Range(0, 6)
                .Select(i => firstMonth.AddMonths(i).ToString("MMM")).ToArray();
            float[] monthlyValues = new float[6];

            try
            {
                using DataTable dt = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT
                  YEAR(E.ReadingTime) AS ReadingYear,
                  MONTH(E.ReadingTime) AS ReadingMonth,
                  SUM(E.EnergyKWh) AS TotalEnergy
              FROM dbo.EnergyReadings E
              INNER JOIN dbo.Devices D
                  ON E.DeviceID = D.DeviceID
              INNER JOIN dbo.Rooms R
                  ON D.RoomID = R.RoomID
              WHERE R.UserID = @UserID
                AND E.ReadingTime >= @StartDate
                AND E.ReadingTime < @EndDate
              GROUP BY YEAR(E.ReadingTime),
                       MONTH(E.ReadingTime)",

                    energyDataToken, new SqlParameter("@UserID", UserSession.UserID),
                    new SqlParameter("@StartDate", firstMonth),
                    new SqlParameter("@EndDate", firstMonth.AddMonths(6))
                );

                if (EnergyDataUnavailable)
                    return;

                foreach (DataRow row in dt.Rows)
                {
                    int year = Convert.ToInt32(row["ReadingYear"]);
                    int month = Convert.ToInt32(row["ReadingMonth"]);

                    int index =
                        (year - firstMonth.Year) * 12
                        + month - firstMonth.Month;

                    if (index >= 0 && index < 6)
                    {
                        monthlyValues[index] =
                            Convert.ToSingle(row["TotalEnergy"]);
                    }
                }

                if (!energyValues.SequenceEqual(monthlyValues) || !energyMonths.SequenceEqual(monthLabels))
                {
                    energyValues = monthlyValues;
                    energyMonths = monthLabels;
                    pnlchart.Invalidate();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReportEnergyReadError(
                    "Unable to load monthly energy: " + ex.Message);
            }
        }
        private void pnlchart_Paint(object sender, PaintEventArgs e)
        {


            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (Font titleFont = new Font("Segoe UI", 10f, FontStyle.Bold))
            using (SolidBrush titleBrush = new SolidBrush(ThemeManager.Text(Color.White)))
            {
                g.DrawString("Monthly Usage (kWh)", titleFont, titleBrush, 15, 10);
            }
            string[] months = energyMonths;
            float[] values = energyValues;

            float peak = values.Max();
            float maxValue = peak > 0 && peak < 5f
                ? Math.Max(0.0005f, peak)
                : Math.Max(5f, (float)Math.Ceiling(peak / 5f) * 5f);

            // 2. أبعاد مساحة الرسم جوه pnlchart
            int leftMargin = 45;
            int bottomMargin = 35;
            int topMargin = 40;
            int rightMargin = 20;

            int chartWidth = pnlchart.Width - leftMargin - rightMargin;
            int chartHeight = pnlchart.Height - topMargin - bottomMargin;

            if (chartWidth <= 0 || chartHeight <= 0) return;

            // 3. رسم المحاور (X و Y) وخطوط الشبكة
            using (Pen axisPen = new Pen(ThemeManager.Line(Color.FromArgb(90, 110, 160)), 1.5f))
            using (Pen gridPen = new Pen(ThemeManager.Line(Color.FromArgb(35, 48, 90)), 1f))
            using (Font labelFont = new Font("Segoe UI", 8.5f, FontStyle.Regular))
            using (SolidBrush textBrush = new SolidBrush(ThemeManager.Text(Color.LightGray)))
            {
                g.DrawLine(axisPen, leftMargin, topMargin, leftMargin, topMargin + chartHeight);
                g.DrawLine(axisPen, leftMargin, topMargin + chartHeight, leftMargin + chartWidth, topMargin + chartHeight);

                for (int i = 0; i <= 5; i++)
                {
                    int y = topMargin + chartHeight - (i * chartHeight / 5);
                    if (i > 0)
                        g.DrawLine(gridPen, leftMargin + 1, y, leftMargin + chartWidth, y);

                    string yLabel = (i * maxValue / 5f).ToString("0.####");
                    g.DrawString(yLabel, labelFont, textBrush, 12, y - 7);
                }

                // 4. رسم الأعمدة (Bars) بتدرج لوني مناسب للخلفية الغامقة
                int slotWidth = chartWidth / values.Length;
                int barWidth = Math.Max(14, slotWidth / 2);

                for (int i = 0; i < values.Length; i++)
                {
                    int barHeight = (int)((values[i] / maxValue) * chartHeight);
                    int x = leftMargin + (i * slotWidth) + (slotWidth - barWidth) / 2;
                    int y = topMargin + chartHeight - barHeight;

                    Rectangle barRect = new Rectangle(x, y, barWidth, barHeight);
                    if (barHeight > 0) //بيتنفذ فقط لما ارتفاع العمود 
                        using (LinearGradientBrush barBrush = new LinearGradientBrush(
                        barRect,
                        Color.FromArgb(0, 210, 255),   // أزرق نيوني فوق
                        Color.FromArgb(110, 65, 226),  // بنفسجي تحت
                        LinearGradientMode.Vertical))
                    {
                        g.FillRectangle(barBrush, barRect);
                    }

                    // كتابة اسم اليوم تحت كل عمود
                    g.DrawString(months[i], labelFont, textBrush, x - 2, topMargin + chartHeight + 8);
                }
            }
        }

        private void chkeco_Click(object sender, EventArgs e)
        {
           
        }
        private void AddPanelHoverEffect(Panel pnl)
        {
            Color normalColor = pnl.BackColor;
            Color hoverColor = Color.FromArgb(48, 68, 145);

            
            typeof(Panel).InvokeMember("DoubleBuffered",
                System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null, pnl, new object[] { true });

            EventHandler onEnter = (s, e) =>
            {
                if (pnl.BackColor != hoverColor)
                {
                    pnl.BackColor = hoverColor;
                    pnl.Refresh();
                }
            };

            EventHandler onLeave = (s, e) =>
            {
                if (!pnl.ClientRectangle.Contains(pnl.PointToClient(Control.MousePosition)))
                {
                    pnl.BackColor = normalColor;
                    pnl.Refresh();
                }
            };

            pnl.MouseEnter += onEnter;
            pnl.MouseLeave += onLeave;
            foreach (Control c in pnl.Controls)
            {
                c.MouseEnter += onEnter;
                c.MouseLeave += onLeave;
            }
        }

        private void lbl11_Click(object sender, EventArgs e)
        {
            Control statusCtrl = (Control)sender; // يشتغل على أي جهاز تدوسي عليه

            if (statusCtrl.Text.ToLower() == "on")
            {
                statusCtrl.Text = "OFF";
                statusCtrl.ForeColor = Color.FromArgb(255, 0, 0);
            }
            else
            {
                statusCtrl.Text = "ON";
                statusCtrl.ForeColor = Color.FromArgb(46, 204, 113); // أخضر
            }
        }

        private void lblnoo_Click(object sender, EventArgs e)
        {
            Control statusCtrl = (Control)sender; // يشتغل على أي جهاز تدوسي عليه

            if (statusCtrl.Text.ToLower() == "on")
            {
                statusCtrl.Text = "OFF";
                statusCtrl.ForeColor = Color.FromArgb(255, 0, 0); 
            }
            else
            {
                statusCtrl.Text = "ON";
                statusCtrl.ForeColor = Color.FromArgb(46, 204, 113); // أخضر
            }
        }

        private void lblof_Click(object sender, EventArgs e)
        {
            Control statusCtrl = (Control)sender; // يشتغل على أي جهاز تدوسي عليه

            if (statusCtrl.Text.ToLower() == "on")
            {
                statusCtrl.Text = "OFF";
                statusCtrl.ForeColor = Color.FromArgb(231, 76, 60); // أحمر هادي
            }
            else
            {
                statusCtrl.Text = "ON";
                statusCtrl.ForeColor = Color.FromArgb(46, 204, 113); // أخضر
            }
        }

        private void lbloof_Click(object sender, EventArgs e)
        {
            Control statusCtrl = (Control)sender; // يشتغل على أي جهاز تدوسي عليه

            if (statusCtrl.Text.ToLower() == "on")
            {
                statusCtrl.Text = "OFF";
                statusCtrl.ForeColor = Color.FromArgb(231, 76, 60); // أحمر هادي
            }
            else
            {
                statusCtrl.Text = "ON";
                statusCtrl.ForeColor = Color.FromArgb(46, 204, 113); // أخضر
            }
        }

        private void lblnooo_Click(object sender, EventArgs e)
        {
            Control statusCtrl = (Control)sender; // يشتغل على أي جهاز تدوسي عليه

            if (statusCtrl.Text.ToLower() == "on")
            {
                statusCtrl.Text = "OFF";
                statusCtrl.ForeColor = Color.FromArgb(231, 76, 60); // أحمر هادي
            }
            else
            {
                statusCtrl.Text = "ON";
                statusCtrl.ForeColor = Color.FromArgb(46, 204, 113); // أخضر
            }
        }



        private void pnlback_Paint(object? sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;

            g.SmoothingMode = SmoothingMode.AntiAlias;

            float percentage = (float)(batteryPercentage ?? 0m);

            int diameter = 150;
            int thickness = 15;

            int x = (pnlback.Width - diameter) / 2;
            int y = pnlback.Height - diameter - 20;

            Rectangle rect = new Rectangle(
                x, y, diameter, diameter
            );

            using (Pen bgPen = new Pen(
                ThemeManager.Line(Color.FromArgb(35, 48, 95)),
                thickness))
            {
                g.DrawArc(bgPen, rect, 0, 360);
            }

            float sweepAngle =
                (percentage / 100f) * 360f;

            Color batteryColor;

            if (percentage <= 20)
            {
                batteryColor = Color.FromArgb(231, 76, 60);
            }
            else if (percentage <= 50)
            {
                batteryColor = Color.FromArgb(241, 196, 15);
            }
            else
            {
                batteryColor = Color.FromArgb(46, 204, 113);
            }

            if (percentage > 0)
            {
                using (Pen progressPen =
                    new Pen(batteryColor, thickness))
                {
                    progressPen.StartCap = LineCap.Round;
                    progressPen.EndCap = LineCap.Round;

                    g.DrawArc(
                        progressPen,
                        rect,
                        -90,
                        sweepAngle
                    );
                }
            }

            string text = batteryPercentage.HasValue
                ? $"{batteryPercentage.Value:0.##}%"
                : "N/A";

            using (Font font =
                new Font("Segoe UI", 14, FontStyle.Bold))
            using (Brush textBrush =
                new SolidBrush(ThemeManager.Text(Color.White)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;

                g.DrawString(
                    text,
                    font,
                    textBrush,
                    rect,
                    sf
                );
            }
        }


        private void pnluse_Paint(object? sender, PaintEventArgs e)
        {
            
        }
    }

}
