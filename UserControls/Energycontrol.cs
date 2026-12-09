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
        private bool EnergyDataUnavailable => energyDataToken.IsCancellationRequested || IsDisposed || Disposing;

        public Energycontrol()
        {
            energyDataToken = energyDataLifetime.Token;
            InitializeComponent();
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
            clockTimer.Tick += (s, e) => updateClock();
            clockTimer.Start();

            Disposed += (_, _) =>
            {
                clockTimer.Stop();
                clockTimer.Dispose();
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

            AddCustomBorder(pnltop, borderCol);         
            AddCustomBorder(pnlenergysum, borderCol); 
            AddCustomBorder(pnlwea, borderCol);
            AddCustomBorder(pnleco, borderCol);
            AddCustomBorder(pnlmydev, borderCol);


            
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
                    using (Pen pen = new Pen(borderColor, 1.5f))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            };
        }
        private async Task LoadEnergySummaryAsync()
        {
            if (EnergyDataUnavailable)
                return;
            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                using DataTable dt = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT
                COALESCE(SUM(
                    CASE
                        WHEN CAST(E.ReadingTime AS DATE)
                             = CAST(GETDATE() AS DATE)
                        THEN E.EnergyKWh
                        ELSE 0
                    END), 0) AS TodayUsage,

                COALESCE(SUM(E.EnergyKWh), 0) AS TotalEnergy,

                S.ElectricityRate,
                S.CO2Factor,
                S.CurrencyCode

              FROM dbo.EnergySettings S

              LEFT JOIN dbo.Rooms R
                  ON S.UserID = R.UserID

              LEFT JOIN dbo.Devices D
                  ON R.RoomID = D.RoomID

              LEFT JOIN dbo.EnergyReadings E
                  ON D.DeviceID = E.DeviceID

              WHERE S.UserID = @UserID

              GROUP BY
                  S.ElectricityRate,
                  S.CO2Factor,
                  S.CurrencyCode",

                    energyDataToken, new SqlParameter("@UserID", UserSession.UserID)
                );

                if (EnergyDataUnavailable)
                    return;

                if (dt.Rows.Count == 0)
                {
                    label7.Text = "N/A";
                    lblnum.Text = "N/A";
                    label2.Text = "N/A";
                    label4.Text = "N/A";
                    return;
                }

                DataRow row = dt.Rows[0];

                decimal todayUsage =
                    Convert.ToDecimal(row["TodayUsage"]);

                decimal totalEnergy =
                    Convert.ToDecimal(row["TotalEnergy"]);

                decimal electricityRate =
                    Convert.ToDecimal(row["ElectricityRate"]);

                decimal co2Factor =
                    Convert.ToDecimal(row["CO2Factor"]);

                string currency =
                    row["CurrencyCode"].ToString().Trim();

                decimal totalCost =
                    totalEnergy * electricityRate;

                decimal co2Emissions =
                    totalEnergy * co2Factor;

                label7.Text = $"{todayUsage:0.00##} kWh";

                lblnum.Text = $"{totalEnergy:0.00##} kWh";

                label2.Text = $"{totalCost:F2} {currency}";

                label4.Text = $"{co2Emissions:F2} kg";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReportEnergyReadError(
                    "Unable to load energy summary: " + ex.Message);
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

        private async Task LoadRoomsGridAsync()
        {
            if (EnergyDataUnavailable)
                return;

            decimal totalEnergy = 0;
            decimal totalCost = 0;
            int totalDevices = 0;
            string currency = "";

            try
            {
                using DataTable dt = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT
              R.RoomName,
              COUNT(DISTINCT D.DeviceID) AS DeviceCount,
              COALESCE(SUM(E.EnergyKWh), 0) AS Energy,
              S.ElectricityRate,
              S.CurrencyCode
          FROM dbo.Rooms R
          INNER JOIN dbo.EnergySettings S
              ON R.UserID = S.UserID
          LEFT JOIN dbo.Devices D
              ON R.RoomID = D.RoomID
          LEFT JOIN dbo.EnergyReadings E
              ON D.DeviceID = E.DeviceID
          WHERE R.UserID = @UserID
          GROUP BY R.RoomID,
                   R.RoomName,
                   S.ElectricityRate,
                   S.CurrencyCode
          ORDER BY R.RoomName",

                    energyDataToken, new SqlParameter("@UserID", UserSession.UserID)
                );

                if (EnergyDataUnavailable)
                    return;

                dgvRooms.Rows.Clear();
                foreach (DataRow row in dt.Rows)
                {
                    decimal energy =
                        Convert.ToDecimal(row["Energy"]);

                    decimal rate =
                        Convert.ToDecimal(row["ElectricityRate"]);

                    decimal cost = energy * rate;

                    int devices =
                        Convert.ToInt32(row["DeviceCount"]);

                    currency =
                        row["CurrencyCode"].ToString().Trim();

                    dgvRooms.Rows.Add(
                        row["RoomName"].ToString(),
                        $"{energy:0.00##} kWh",
                        $"{cost:F2} {currency}",
                        devices
                    );

                    totalEnergy += energy;
                    totalCost += cost;
                    totalDevices += devices;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (EnergyDataUnavailable)
                    return;
                dgvRooms.Rows.Clear();
                ReportEnergyReadError(
                    "Unable to load room energy: " + ex.Message);
            }

            if (EnergyDataUnavailable)
                return;

            dgvRooms.Rows.Add(
                "Total",
                $"{totalEnergy:0.00##} kWh",
                $"{totalCost:F2} {currency}",
                totalDevices
            );


            DataGridViewRow totalRow = dgvRooms.Rows[dgvRooms.Rows.Count - 1];
            totalRow.DefaultCellStyle.BackColor = Color.FromArgb(26, 38, 84);
            totalRow.DefaultCellStyle.ForeColor = Color.FromArgb(56, 217, 245);
            totalRow.DefaultCellStyle.Font = roomGridHeadingFont;
        }

       

        private void AddCustomBorder(Panel pnl, Color borderColor)
        {
            pnl.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(borderColor, 1))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, pnl.Width - 1, pnl.Height - 1);
                }
            };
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
                await LoadRoomsGridAsync();
                await LoadEnergySummaryAsync();
                await LoadMonthlyEnergyAsync();
                await LoadEcoModeAsync();
                await LoadSolarBatteryAsync();
                await LoadTopDevicesAsync();
                if (!EnergyDataUnavailable)
                    await LoadMyDevicesAsync();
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
            }
        }

        private bool refreshingSimulatedEnergy;

        internal async void RefreshSimulatedEnergy()
        {
            if (EnergyDataUnavailable || !UserSession.IsLoggedIn || loadingEnergyData || refreshingSimulatedEnergy)
                return;

            refreshingSimulatedEnergy = true;
            try
            {
                await LoadEnergySummaryAsync();
                await LoadMonthlyEnergyAsync();
                await LoadMonthlySummaryAsync();
                await LoadPeakUsageAsync();
                await LoadEnergyChangesAsync();
                await LoadTopDevicesAsync();

                if (EnergyDataUnavailable)
                    return;

                int roomRow = dgvRooms.FirstDisplayedScrollingRowIndex;
                await LoadRoomsGridAsync();
                if (EnergyDataUnavailable)
                    return;

                if (roomRow >= 0 && roomRow < dgvRooms.Rows.Count)
                    dgvRooms.FirstDisplayedScrollingRowIndex = roomRow;

                var oldList = pnlmydev.Controls.OfType<Panel>().FirstOrDefault(panel => panel.AutoScroll);
                Point offset = oldList?.AutoScrollPosition ?? Point.Empty;
                await LoadMyDevicesAsync();
                if (EnergyDataUnavailable)
                    return;

                var newList = pnlmydev.Controls.OfType<Panel>().FirstOrDefault(panel => panel.AutoScroll);
                if (newList is not null)
                    newList.AutoScrollPosition = new Point(-offset.X, -offset.Y);
            }
            catch (OperationCanceledException) when (energyDataToken.IsCancellationRequested)
            {
            }
            finally
            {
                refreshingSimulatedEnergy = false;
            }
        }

        private void ReportEnergyReadError(string message, string title = "",
            MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
        {
            if (EnergyDataUnavailable)
                return;

            if (refreshingSimulatedEnergy)
                System.Diagnostics.Debug.WriteLine(message);
            else
                MessageBox.Show(message, title, buttons, icon);
        }

        private void label13_Click(object sender, EventArgs e)
        {

        }

        private void lblactive_Click(object sender, EventArgs e)
        {

        }

        private bool isLoadingEco = true;      // الطاقه الموفره

        private void checkBox1_CheckedChanged(object sender, EventArgs e)  
        {
            

            UpdateEcoUI();

            if (isLoadingEco || !UserSession.IsLoggedIn)
                return;

            try
            {
                int rows = DatabaseHelper.ExecuteNonQuery(
                    @"UPDATE dbo.EnergySettings
              SET IsEcoModeEnabled = @Enabled,
                  UpdatedAt = SYSDATETIME()
              WHERE UserID = @UserID",

                    new SqlParameter("@Enabled", chkeco.Checked),
                    new SqlParameter("@UserID", UserSession.UserID)
                );

                if (rows == 0)
                    throw new Exception("Energy settings not found.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                isLoadingEco = true;
                chkeco.Checked = !chkeco.Checked;
                isLoadingEco = false;

                ReportEnergyReadError("Error: " + ex.Message);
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

        private async Task LoadEcoModeAsync()
        {
            if (EnergyDataUnavailable)
                return;
            isLoadingEco = true;
            chkeco.Enabled = false;

            try
            {
                object? result = await DatabaseHelper.ExecuteScalarAsync(
                    @"SELECT IsEcoModeEnabled
                     FROM dbo.EnergySettings
                     WHERE UserID = @UserID",

                    energyDataToken, new SqlParameter("@UserID", UserSession.UserID)
                );

                if (EnergyDataUnavailable)
                    return;

                if (result != null && result != DBNull.Value)
                {
                    chkeco.Checked = Convert.ToBoolean(result);
                    UpdateEcoUI();
                    chkeco.Enabled = true;
                }
                else
                {
                    lblactive.Text = "Unavailable";
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReportEnergyReadError("Error: " + ex.Message);
            }
            finally
            {
                isLoadingEco = false;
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
            main parentForm = (main)this.FindForm();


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
            using (SolidBrush titleBrush = new SolidBrush(Color.White))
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
            using (Pen axisPen = new Pen(Color.FromArgb(90, 110, 160), 1.5f))
            using (Pen gridPen = new Pen(Color.FromArgb(35, 48, 90), 1f))
            using (Font labelFont = new Font("Segoe UI", 8.5f, FontStyle.Regular))
            using (SolidBrush textBrush = new SolidBrush(Color.LightGray))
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



        private void pnlback_Paint(object sender, PaintEventArgs e)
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
                Color.FromArgb(35, 48, 95),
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
                new SolidBrush(Color.White))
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


        private void pnluse_Paint(object sender, PaintEventArgs e)
        {
            
        }
    }

}
