
using Smarthome_net9;
using System;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace Smarthome_.net9
{
    public partial class dashboard : UserControl
    {
        private float[] values = new float[12];

        private readonly DataTable dashboardDevices =
            new DataTable();

        public dashboard()
        {
            InitializeComponent();
            lblarmed.AutoSize = true;
            InitializeQuickControls();

            DoubleBuffered = true;
            foreach (Control surface in new Control[] { pnlChart, climatePanel, tableLayoutPanel1 })
                typeof(Control).InvokeMember("DoubleBuffered",
                    System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic, null, surface, new object[] { true });
            pnlChart.Paint += PnlChart_Paint;

            ApplyRoundedCorners(climatePanel);
            ApplyRoundedCorners(panel3);
            ApplyRoundedCorners(Roundpanel);
            ApplyRoundedCorners(pnlsecurity);
            ApplyRoundedCorners(piclivingroom);

            if (System.ComponentModel.LicenseManager.UsageMode != System.ComponentModel.LicenseUsageMode.Designtime)
            {
                InitializeAsyncMonitorCard();
            }

            lblcomfortable.Text = "Demo";

            lblsecure.Text = "Not monitored";
            lblsecure.ForeColor = Color.Silver;

            lblactive.Text = "N/A";
            lbllocked.Text = "N/A";
            lblnoactivity.Text = "N/A";
            lblarmed.Text = "N/A";

            // Initialize Search

            txtSearchDevices.PlaceholderText =
                "Search devices...";

            txtSearchDevices.TextChanged +=
                TxtSearchDevices_TextChanged;

            txtSearchDevices.BringToFront();

            Disposed += (s, e) =>
            {
                CancelActiveDashboardRefresh();
                lock (dashboardStateLock)
                {
                    dashboardDisposed = true;
                    dashboardDevices.Dispose();
                }
                deviceTextFont.Dispose();
                deviceBoldFont.Dispose();
            };
        }

        // ==========================================
        // DASHBOARD LOAD (ASYNC)
        // ==========================================

        private async void dashboard_Load(
            object sender, EventArgs e)
        {
            if (System.ComponentModel.LicenseManager.UsageMode == System.ComponentModel.LicenseUsageMode.Designtime)
                return;
            if (!UserSession.IsLoggedIn)
                return;

            AttachDashboardAutomationObserver();
            InitializeDashboardRefresh();
            await RefreshDashboardAsync(includeClimateAndSecurity: true, isBackgroundTick: false);
        }

        private void LoadDashboard()
        {
            _ = RefreshDashboardAsync(includeClimateAndSecurity: true, isBackgroundTick: false);
        }

        private readonly Font deviceTextFont = new("Segoe UI", 9);
        private readonly Font deviceBoldFont = new("Segoe UI", 9, FontStyle.Bold);

        internal void RefreshSimulatedEnergy() => RefreshDashboard(includeClimateAndSecurity: false);

        // ==========================================
        // LOAD DEVICES FROM DATABASE (ASYNC)
        // ==========================================

        private void LoadDeviceOverview()
        {
            _ = LoadDeviceOverviewAsync(silentOnError: false, CancellationToken.None);
        }

        private async Task LoadDeviceOverviewAsync(
            bool silentOnError,
            CancellationToken cancellationToken,
            bool propagateErrors = false)
        {
            if (!UserSession.IsLoggedIn || IsDisposed || Disposing)
                return;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                int userId = UserSession.UserID;

                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT
                        D.DeviceID,
                        D.DeviceName,
                        D.DeviceType,
                        D.IsOn,
                        D.IsOnline,
                        R.RoomName,

                        COALESCE(
                            SUM(E.EnergyKWh), 0
                        ) AS TotalEnergy,

                        COALESCE(
                            SUM(
                                CASE
                                    WHEN E.ReadingTime >=
                                        CAST(GETDATE() AS DATE)
                                    AND E.ReadingTime <
                                        DATEADD(
                                            DAY, 1,
                                            CAST(GETDATE() AS DATE)
                                        )
                                    THEN E.EnergyKWh
                                    ELSE 0
                                END
                            ), 0
                        ) AS TodayEnergy

                      FROM dbo.Devices D

                      INNER JOIN dbo.Rooms R
                          ON D.RoomID = R.RoomID

                      LEFT JOIN dbo.EnergyReadings E
                          ON D.DeviceID = E.DeviceID

                      WHERE R.UserID = @UserID

                      GROUP BY
                          D.DeviceID,
                          D.DeviceName,
                          D.DeviceType,
                          D.IsOn,
                          D.IsOnline,
                          R.RoomName

                      ORDER BY D.DeviceID",
                    cancellationToken,
                    new SqlParameter("@UserID", userId)
                ).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                if (IsDisposed || Disposing || userId != UserSession.UserID)
                    return;

                int totalCount = dt.Rows.Count;
                int activeCount = dt.AsEnumerable().Count(r =>
                    Convert.ToBoolean(r["IsOnline"]) && Convert.ToBoolean(r["IsOn"]));

                // Protect shared dashboard device table & counts with lock
                DataTable uiSnapshot;
                lock (dashboardStateLock)
                {
                    if (dashboardDisposed)
                        return;

                    dashboardDevices.Reset();
                    dashboardDevices.Merge(dt);
                    cachedTotalDevices = totalCount;
                    cachedActiveDevices = activeCount;
                    uiSnapshot = dashboardDevices.Copy();
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    uiSnapshot.Dispose();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                SafeDashboardInvoke(() =>
                {
                    using (uiSnapshot)
                    {
                        RefreshQuickControlStatus(uiSnapshot);
                        ApplyDeviceSearch();
                    }
                });
            }
            catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, cancellationToken))
            {
                if (propagateErrors)
                {
                    if (ex is OperationCanceledException)
                        throw;
                    throw new OperationCanceledException("Devices sync cancelled.", ex, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not refresh dashboard devices. {ex}");

                if (propagateErrors)
                {
                    if (!silentOnError)
                    {
                        lock (dashboardStateLock)
                        {
                            if (!dashboardDisposed)
                                dashboardDevices.Reset();
                            cachedTotalDevices = 0;
                            cachedActiveDevices = 0;
                        }

                        SafeDashboardBeginInvoke(() =>
                        {
                            lblnodevices.Text = "Unavailable";
                            lblonn.Text = "N/A";
                            lblonn2.Text = "N/A";
                            lblonn3.Text = "N/A";
                            tableLayoutPanel1.Visible = false;
                        });
                    }

                    throw;
                }

                if (silentOnError)
                    return;

                lock (dashboardStateLock)
                {
                    if (!dashboardDisposed)
                        dashboardDevices.Reset();
                    cachedTotalDevices = 0;
                    cachedActiveDevices = 0;
                }

                SafeDashboardBeginInvoke(() =>
                {
                    lblnodevices.Text = "Unavailable";

                    lblonn.Text = "N/A";
                    lblonn2.Text = "N/A";
                    lblonn3.Text = "N/A";

                    tableLayoutPanel1.Visible = false;

                    MessageBox.Show(
                        "Unable to load dashboard devices: " +
                        ex.Message
                    );
                });
            }
        }

        // ==========================================
        // SEARCH DEVICES
        // ==========================================

        private void TxtSearchDevices_TextChanged(
            object sender, EventArgs e)
        {
            ApplyDeviceSearch();
        }

        private void ApplyDeviceSearch()
        {
            if (!UserSession.IsLoggedIn || IsDisposed || Disposing)
                return;

            DataTable sourceCopy;
            lock (dashboardStateLock)
            {
                if (dashboardDisposed || !dashboardDevices.Columns.Contains("DeviceID"))
                    return;

                sourceCopy = dashboardDevices.Copy();
            }

            using (sourceCopy)
            {
                string search =
                    txtSearchDevices.Text.Trim();

                using DataTable filteredDevices =
                    sourceCopy.Clone();

                foreach (DataRow row in sourceCopy.Rows)
                {
                    string deviceName =
                        row["DeviceName"].ToString() ?? "";

                    string roomName =
                        row["RoomName"].ToString() ?? "";

                    string deviceType =
                        row["DeviceType"].ToString() ?? "";

                    bool isOn =
                        Convert.ToBoolean(row["IsOn"]);

                    bool isOnline =
                        Convert.ToBoolean(row["IsOnline"]);

                    string status = !isOnline
                        ? "Offline"
                        : isOn ? "ON" : "OFF";

                    bool matches =
                        string.IsNullOrWhiteSpace(search) ||

                        deviceName.Contains(
                            search,
                            StringComparison.OrdinalIgnoreCase
                        ) ||

                        roomName.Contains(
                            search,
                            StringComparison.OrdinalIgnoreCase
                        ) ||

                        deviceType.Contains(
                            search,
                            StringComparison.OrdinalIgnoreCase
                        ) ||

                        status.Equals(
                            search,
                            StringComparison.OrdinalIgnoreCase
                        );

                    if (matches)
                    {
                        filteredDevices.ImportRow(row);
                    }
                }

                if (string.IsNullOrWhiteSpace(search))
                {
                    SetText(lblnodevices, $"{sourceCopy.Rows.Count} Devices");
                }
                else
                {
                    SetText(lblnodevices, $"{filteredDevices.Rows.Count} / {sourceCopy.Rows.Count} Devices");
                }

                BuildDeviceTable(filteredDevices);
            }
        }

        // ==========================================
        // BUILD DEVICE TABLE
        // ==========================================

        private sealed class DeviceRow(int id, Label[] labels, Button button)
        {
            internal int Id { get; } = id;
            internal Label[] Labels { get; } = labels;
            internal Button Toggle { get; } = button;
            internal bool IsOn { get; set; }
            internal IEnumerable<Control> Cells => Labels.Cast<Control>().Append(Toggle);
        }

        private readonly Dictionary<int, DeviceRow> deviceRows = new();
        private int[] displayedDeviceIds = [];
        private Label? emptyDeviceRow;
        private bool deviceTableInitialized;

        private void BuildDeviceTable(DataTable dt)
        {
            int[] ids = dt.AsEnumerable().Select(row => row.Field<int>("DeviceID")).ToArray();
            if (!deviceTableInitialized || !displayedDeviceIds.SequenceEqual(ids))
                ArrangeDeviceRows(ids);

            if (ids.Length == 0 && emptyDeviceRow is not null)
                SetText(emptyDeviceRow, string.IsNullOrWhiteSpace(txtSearchDevices.Text)
                    ? "No devices available" : "No matching devices found");

            foreach (DataRow row in dt.Rows)
                UpdateDeviceRow(deviceRows[row.Field<int>("DeviceID")], row);

            if (!tableLayoutPanel1.Visible)
                tableLayoutPanel1.Visible = true;
        }

        private void ArrangeDeviceRows(int[] ids)
        {
            tableLayoutPanel1.SuspendLayout();
            try
            {
                if (!deviceTableInitialized)
                    InitializeDeviceTable();

                var wanted = ids.ToHashSet();
                foreach (int id in deviceRows.Keys.Where(id => !wanted.Contains(id)).ToArray())
                {
                    foreach (Control cell in deviceRows[id].Cells)
                        cell.Dispose();
                    deviceRows.Remove(id);
                }

                if (ids.Length > 0 && emptyDeviceRow is not null)
                {
                    emptyDeviceRow.Dispose();
                    emptyDeviceRow = null;
                }

                tableLayoutPanel1.RowCount = Math.Max(1, ids.Length) + 2;
                tableLayoutPanel1.RowStyles.Clear();
                tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
                for (int i = 0; i < Math.Max(1, ids.Length); i++)
                    tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Absolute, ids.Length == 0 ? 50 : 55));
                tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                for (int i = 0; i < ids.Length; i++)
                {
                    int id = ids[i];
                    if (!deviceRows.TryGetValue(id, out var row))
                        deviceRows.Add(id, row = CreateDeviceRow(id));

                    int column = 0;
                    foreach (Control cell in row.Cells)
                    {
                        if (cell.Parent is null)
                            tableLayoutPanel1.Controls.Add(cell, column, i + 1);
                        else if (tableLayoutPanel1.GetRow(cell) != i + 1)
                            tableLayoutPanel1.SetRow(cell, i + 1);
                        column++;
                    }
                }

                if (ids.Length == 0 && emptyDeviceRow is null)
                {
                    emptyDeviceRow = CreateDashboardLabel("", Color.Silver);
                    tableLayoutPanel1.Controls.Add(emptyDeviceRow, 0, 1);
                    tableLayoutPanel1.SetColumnSpan(emptyDeviceRow, 6);
                }
                displayedDeviceIds = ids;
            }
            finally
            {
                tableLayoutPanel1.ResumeLayout(true);
            }
        }

        private void InitializeDeviceTable()
        {
            // Remove the Designer's sample cells once. Subsequent samples reuse the live cells.
            foreach (Control control in tableLayoutPanel1.Controls.Cast<Control>().ToArray())
                control.Dispose();

            tableLayoutPanel1.AutoSize = false;
            tableLayoutPanel1.AutoScroll = true;
            tableLayoutPanel1.Enabled = true;
            tableLayoutPanel1.ColumnCount = 6;
            tableLayoutPanel1.GrowStyle = TableLayoutPanelGrowStyle.AddRows;
            tableLayoutPanel1.ColumnStyles.Clear();
            foreach (float width in new float[] { 24, 20, 12, 15, 15, 14 })
                tableLayoutPanel1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));

            string[] headers = ["Devices", "Rooms", "Status", "Total Energy", "Today Usage", "Control"];
            for (int i = 0; i < headers.Length; i++)
                tableLayoutPanel1.Controls.Add(CreateDashboardLabel(headers[i], Color.White, true), i, 0);

            tableLayoutPanel1.BringToFront();
            txtSearchDevices.BringToFront();
            deviceTableInitialized = true;
        }

        private DeviceRow CreateDeviceRow(int id)
        {
            var labels = Enumerable.Range(0, 5).Select(index =>
                CreateDashboardLabel("", Color.White, index == 2)).ToArray();
            var button = new Button
            {
                Name = $"btnDevice_{id}",
                Font = deviceBoldFont,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                Dock = DockStyle.Fill,
                Margin = new Padding(5, 10, 5, 10)
            };
            button.FlatAppearance.BorderColor = Color.FromArgb(169, 177, 207);
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(100, 75, 180);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(139, 92, 246);

            var row = new DeviceRow(id, labels, button);
            button.Click += (_, _) => ToggleDashboardDevice(row.Id, row.IsOn);
            return row;
        }

        private static void UpdateDeviceRow(DeviceRow target, DataRow source)
        {
            bool online = source.Field<bool>("IsOnline");
            target.IsOn = source.Field<bool>("IsOn");
            string status = !online ? "Offline" : target.IsOn ? "ON" : "OFF";
            Color statusColor = !online ? Color.Gray : target.IsOn
                ? Color.FromArgb(46, 204, 113) : Color.FromArgb(139, 92, 246);

            SetText(target.Labels[0], source.Field<string>("DeviceName") ?? "");
            SetText(target.Labels[1], source.Field<string>("RoomName") ?? "");
            SetLabel(target.Labels[2], status, statusColor);
            SetText(target.Labels[3], $"{source.Field<decimal>("TotalEnergy"):F2} kWh");
            SetText(target.Labels[4], $"{source.Field<decimal>("TodayEnergy"):F2} kWh");
            SetText(target.Toggle, status);

            Color background = target.IsOn && online ? Color.FromArgb(80, 60, 145) : Color.FromArgb(20, 27, 59);
            if (target.Toggle.BackColor != background) target.Toggle.BackColor = background;
            if (target.Toggle.Enabled != online) target.Toggle.Enabled = online;
            if (target.Toggle.TabStop != online) target.Toggle.TabStop = online;
            Cursor cursor = online ? Cursors.Hand : Cursors.Default;
            if (target.Toggle.Cursor != cursor) target.Toggle.Cursor = cursor;
        }

        private static void SetText(Control control, string text)
        {
            if (control.Text != text)
                control.Text = text;
        }

        private static void SetLabel(Label label, string text, Color color)
        {
            SetText(label, text);
            if (label.ForeColor != color)
                label.ForeColor = color;
        }

        // ==========================================
        // DIRECT DEVICE CONTROL (ASYNC)
        // ==========================================

        private async void ToggleDashboardDevice(
            int deviceID,
            bool currentStatus)
        {
            if (!UserSession.IsLoggedIn)
            {
                MessageBox.Show(
                    "Please log in first."
                );

                return;
            }

            int userId = UserSession.UserID;

            try
            {
                bool newStatus = !currentStatus;

                int rows =
                    await DatabaseHelper.ExecuteNonQueryAsync(

                    @"UPDATE D

                      SET D.IsOn = @NewStatus

                      FROM dbo.Devices D

                      INNER JOIN dbo.Rooms R
                          ON D.RoomID = R.RoomID

                      WHERE D.DeviceID = @DeviceID
                        AND R.UserID = @UserID
                        AND D.IsOnline = 1
                        AND D.IsOn = @CurrentStatus",
                    CancellationToken.None,
                    new SqlParameter("@NewStatus", SqlDbType.Bit) { Value = newStatus },
                    new SqlParameter("@CurrentStatus", SqlDbType.Bit) { Value = currentStatus },
                    new SqlParameter("@DeviceID", SqlDbType.Int) { Value = deviceID },
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId }
                );

                if (IsDisposed || Disposing || userId != UserSession.UserID)
                    return;

                if (rows == 0)
                {
                    MessageBox.Show(
                        "Device status has changed " +
                        "or the device is unavailable.",
                        "Device Control",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning
                    );
                }
                else
                {
                    string deviceName = "Device";
                    int? deviceRoomId = null;

                    using (DataTable deviceMeta = await DatabaseHelper.ExecuteQueryAsync(
                        @"SELECT D.DeviceName, D.RoomID
                          FROM dbo.Devices D
                          INNER JOIN dbo.Rooms R
                              ON D.RoomID = R.RoomID
                          WHERE D.DeviceID = @DeviceID
                            AND R.UserID = @UserID",
                        CancellationToken.None,
                        new SqlParameter("@DeviceID", SqlDbType.Int) { Value = deviceID },
                        new SqlParameter("@UserID", SqlDbType.Int) { Value = userId }))
                    {
                        if (deviceMeta.Rows.Count > 0)
                        {
                            deviceName = Convert.ToString(deviceMeta.Rows[0]["DeviceName"]) ?? "Device";
                            deviceRoomId = Convert.ToInt32(deviceMeta.Rows[0]["RoomID"]);
                        }
                    }

                    await Task.Run(() =>
                        NotificationService.CreateNotification(
                            userId,
                            newStatus ? "Device Turned On" : "Device Turned Off",
                            $"{deviceName} was turned " + (newStatus ? "ON." : "OFF."),
                            "Device"));

                    if (SecurityNetworkingService.Instance.IsConnected)
                    {
                        _ = SecurityNetworkingService.Instance.SendDeviceUpdateAsync(
                            deviceID,
                            deviceRoomId,
                            deviceName,
                            newStatus,
                            isOnline: true,
                            action: newStatus ? "TURN_ON" : "TURN_OFF",
                            message: $"{deviceName} was turned {(newStatus ? "ON" : "OFF")}.");
                    }

                    SafeDashboardBeginInvoke(() =>
                        AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] {deviceName} turned {(newStatus ? "ON" : "OFF")}."));
                }

                if (!IsDisposed && !Disposing)
                {
                    await LoadDeviceOverviewAsync(silentOnError: false, CancellationToken.None);
                    UpdateSyncStatsBanner();
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    MessageBox.Show(
                        "Unable to update device: " +
                        ex.Message,
                        "Database Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error
                    );
                }
            }
        }

        // ==========================================
        // CREATE LABEL
        // ==========================================

        private Label CreateDashboardLabel(
            string text,
            Color color,
            bool bold = false)
        {
            return new Label
            {
                Text = text,

                ForeColor = color,

                BackColor = Color.Transparent,

                Font = bold ? deviceBoldFont : deviceTextFont,

                Dock = DockStyle.Fill,

                AutoSize = false,

                AutoEllipsis = true,

                TextAlign =
                    ContentAlignment.MiddleLeft,

                Margin = new Padding(4, 0, 4, 0)
            };
        }

        // ==========================================
        // QUICK CONTROLS
        // ==========================================

        private void UpdateQuickControls(DataTable dt)
        {
            int lightsOn = 0;
            int coolingOn = 0;
            int tvOn = 0;

            foreach (DataRow row in dt.Rows)
            {
                bool isOn =
                    Convert.ToBoolean(row["IsOn"]);

                bool isOnline =
                    Convert.ToBoolean(row["IsOnline"]);

                if (!isOn || !isOnline)
                    continue;

                string type =
                    (row["DeviceType"].ToString() ?? "")
                    .Trim()
                    .ToLowerInvariant();

                switch (type)
                {
                    case "lighting":
                        lightsOn++;
                        break;

                    case "temperature":
                        coolingOn++;
                        break;

                    case "tv":
                        tvOn++;
                        break;
                }
            }

            lblonn.Text = lightsOn == 0
                ? "Off"
                : $"{lightsOn} On";

            lblonn2.Text = coolingOn == 0
                ? "Off"
                : $"{coolingOn} On";

            lblonn3.Text = tvOn == 0
                ? "Off"
                : $"{tvOn} On";

            lblonn.ForeColor = lightsOn > 0
                ? Color.LimeGreen
                : Color.Silver;

            lblonn2.ForeColor = coolingOn > 0
                ? Color.LimeGreen
                : Color.Silver;

            lblonn3.ForeColor = tvOn > 0
                ? Color.LimeGreen
                : Color.Silver;
        }

        // ==========================================
        // ENERGY USAGE (ASYNC)
        // ==========================================

        private void LoadEnergyUsage()
        {
            _ = LoadEnergyUsageAsync(silentOnError: false, CancellationToken.None);
        }

        private async Task LoadEnergyUsageAsync(
            bool silentOnError,
            CancellationToken cancellationToken,
            bool propagateErrors = false)
        {
            if (!UserSession.IsLoggedIn || IsDisposed || Disposing)
                return;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                int userId = UserSession.UserID;

                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT
                        CAST(E.ReadingTime AS DATE)
                            AS ReadingDate,

                        SUM(E.EnergyKWh)
                            AS TotalEnergy

                      FROM dbo.EnergyReadings E

                      INNER JOIN dbo.Devices D
                          ON E.DeviceID = D.DeviceID

                      INNER JOIN dbo.Rooms R
                          ON D.RoomID = R.RoomID

                      WHERE R.UserID = @UserID

                        AND E.ReadingTime >=
                            DATEADD(
                                DAY, -11,
                                CAST(GETDATE() AS DATE)
                            )

                        AND E.ReadingTime <
                            DATEADD(
                                DAY, 1,
                                CAST(GETDATE() AS DATE)
                            )

                      GROUP BY
                          CAST(E.ReadingTime AS DATE)

                      ORDER BY ReadingDate",
                    cancellationToken,
                    new SqlParameter("@UserID", userId)
                ).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                if (IsDisposed || Disposing || userId != UserSession.UserID)
                    return;

                var nextValues = new float[12];

                DateTime today = DateTime.Today;

                DateTime firstDay = today.AddDays(-11);

                decimal todayEnergy = 0;
                decimal yesterdayEnergy = 0;

                bool hasToday = false;
                bool hasYesterday = false;

                foreach (DataRow row in dt.Rows)
                {
                    DateTime readingDate =
                        Convert.ToDateTime(
                            row["ReadingDate"]
                        ).Date;

                    decimal energy =
                        Convert.ToDecimal(
                            row["TotalEnergy"]
                        );

                    int index =
                        (readingDate - firstDay).Days;

                    if (index >= 0 &&
                        index < nextValues.Length)
                    {
                        nextValues[index] = (float)energy;
                    }

                    if (readingDate == today)
                    {
                        todayEnergy = energy;
                        hasToday = true;
                    }

                    if (readingDate == today.AddDays(-1))
                    {
                        yesterdayEnergy = energy;
                        hasYesterday = true;
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();

                SafeDashboardInvoke(() =>
                {
                    SetText(lblCLOCK, $"{todayEnergy:0.00##} kWh");
                    SetText(lblenergy, "Today's Energy · Includes simulated usage");

                    if (hasToday &&
                        hasYesterday &&
                        yesterdayEnergy > 0)
                    {
                        decimal change =
                            ((todayEnergy - yesterdayEnergy)
                            / yesterdayEnergy) * 100;

                        string arrow = change > 0
                            ? "↑"
                            : change < 0 ? "↓" : "";

                        SetLabel(lblenergychange, $"{arrow} {Math.Abs(change):F1}% vs yesterday",
                            change > 0 ? Color.OrangeRed : Color.LimeGreen);
                    }
                    else
                    {
                        SetLabel(lblenergychange, "No comparison data", Color.Silver);
                    }

                    SetEnergySeries(nextValues);
                });
            }
            catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, cancellationToken))
            {
                if (propagateErrors)
                {
                    if (ex is OperationCanceledException)
                        throw;
                    throw new OperationCanceledException("Energy sync cancelled.", ex, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not refresh dashboard energy. {ex}");

                if (propagateErrors)
                {
                    if (!silentOnError)
                    {
                        SafeDashboardBeginInvoke(() =>
                        {
                            SetEnergySeries(new float[12]);
                            SetText(lblCLOCK, "N/A");
                            SetLabel(lblenergychange, "Data unavailable", Color.Silver);
                        });
                    }

                    throw;
                }

                if (silentOnError)
                    return;

                SafeDashboardBeginInvoke(() =>
                {
                    SetEnergySeries(new float[12]);
                    SetText(lblCLOCK, "N/A");
                    SetLabel(lblenergychange, "Data unavailable", Color.Silver);

                    MessageBox.Show(
                        "Unable to load energy usage: " +
                        ex.Message
                    );
                });
            }
        }

        private void SetEnergySeries(float[] nextValues)
        {
            if (values.SequenceEqual(nextValues))
                return;
            values = nextValues;
            pnlChart.Invalidate();
        }

        // ==========================================
        // GDI+ ENERGY CHART
        // ==========================================

        private void PnlChart_Paint(
            object sender,
            PaintEventArgs e)
        {
            Graphics g = e.Graphics;

            g.SmoothingMode =
                SmoothingMode.AntiAlias;

            if (values.Length < 2)
                return;

            int w = pnlChart.Width - 10;
            int h = pnlChart.Height - 95;

            if (w <= 0 || h <= 0)
                return;

            float max = Math.Max(
                0.0001f,
                values.Max()
            );

            float stepX =
                (float)w / (values.Length - 1);

            PointF[] pts =
                new PointF[values.Length];

            int top = 90;

            for (int i = 0; i < values.Length; i++)
            {
                pts[i] = new PointF(
                    5 + i * stepX,

                    top + h -
                    (values[i] / max) * h
                );
            }

            var area = pts.ToList();

            area.Add(
                new PointF(
                    pts[pts.Length - 1].X,
                    top + h
                )
            );

            area.Add(
                new PointF(
                    pts[0].X,
                    top + h
                )
            );

            using var brush =
                new LinearGradientBrush(

                    new Rectangle(
                        0,
                        top,
                        pnlChart.Width,
                        h
                    ),

                    Color.FromArgb(
                        90, 139, 92, 246
                    ),

                    Color.FromArgb(
                        0, 139, 92, 246
                    ),

                    90f
                );

            g.FillPolygon(
                brush,
                area.ToArray()
            );

            using var pen = new Pen(
                Color.FromArgb(167, 139, 250),
                2.5f
            );

            g.DrawLines(pen, pts);

            PointF last = pts[pts.Length - 1];

            g.FillEllipse(
                Brushes.White,
                last.X - 4,
                last.Y - 4,
                8,
                8
            );
        }

        // ==========================================
        // GDI+ CLIMATE CHART
        // ==========================================

        private void climatePanel_Paint(
     object sender,
     PaintEventArgs e)
        {
            Graphics g = e.Graphics;

            g.SmoothingMode = SmoothingMode.AntiAlias;

            int size = 90;

            Rectangle rect = new Rectangle(
                25, 40, size, size
            );

            bool hasReading = climateTemperature.HasValue;

            float temperature = hasReading
                ? (float)climateTemperature.Value
                : 0f;

            float sweep = hasReading
                ? Math.Clamp(
                    270f * (temperature - 10f) / 25f,
                    0f,
                    270f
                )
                : 0f;

            using var track = new Pen(
                Color.FromArgb(45, 40, 100),
                9
            )
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };

            using var value = new Pen(
                Color.FromArgb(139, 92, 246),
                9
            )
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };

            g.DrawArc(track, rect, 135, 270);

            if (hasReading && sweep > 0)
            {
                g.DrawArc(value, rect, 135, sweep);
            }

            using var center = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };

            float cx = rect.X + size / 2f;
            float cy = rect.Y + size / 2f;

            using var f1 = new Font(
                "Segoe UI",
                14,
                FontStyle.Bold
            );

            string temperatureText = hasReading
                ? $"{temperature:0.#}°C"
                : "N/A";

            g.DrawString(
                temperatureText,
                f1,
                Brushes.White,
                cx,
                cy,
                center
            );

            using var f2 = new Font(
                "Segoe UI",
                8
            );

            string readingText = hasReading
                ? lblcomfortable.Text == "Simulated"
                    ? "Simulated reading"
                    : "Sensor reading"
                : "No climate data";

            g.DrawString(
                readingText,
                f2,
                Brushes.Silver,
                cx,
                rect.Bottom + 8,
                center
            );
        }

        // ==========================================
        // ROUNDED CORNERS
        // ==========================================

        private static void ApplyRoundedCorners(Control control)
        {
            int radius = control is PictureBox ? 15 : WinFormsApp2.Controls.RoundedUIHelper.CardRadius;
            WinFormsApp2.Controls.RoundedUIHelper.Apply(control, radius);
        }

        // ==========================================
        // EXISTING DESIGNER EVENTS
        // ==========================================

        private void lblwelcome_Click(
            object sender, EventArgs e)
        { }

        private void panel1_Paint(
            object sender, PaintEventArgs e)
        { }

        private void piclivingroom_Click(
            object sender, EventArgs e)
        { }

        private void lblRooms_Click(
            object sender, EventArgs e)
        { }

        private void lblPower_Click(
            object sender, EventArgs e)
        { }

        private void label2_Click_1(
            object sender, EventArgs e)
        { }

        private void lbllamp_Click(
            object sender, EventArgs e)
        { }

        private void pnlDeviceOverview_Paint(
            object sender, PaintEventArgs e)
        { }

        private void lblindoorclimate_Click(
            object sender, EventArgs e)
        { }

        private void btnon2_Click(
            object sender, EventArgs e)
        { }

        private void lblquick_Click(
            object sender, EventArgs e)
        { }

        private void pictureBox3_Click(
            object sender, EventArgs e)
        { }

        private void panel3_Paint(
            object sender, PaintEventArgs e)
        { }

        private void label1_Click_1(
            object sender, EventArgs e)
        { }

        private void cmbperiod_SelectedIndexChanged(
            object sender, EventArgs e)
        { }

        private void label1_Click_2(
            object sender, EventArgs e)
        { }

        private void pictureBox2_Click(
            object sender, EventArgs e)
        { }

        private void label2_Click_2(
            object sender, EventArgs e)
        { }

        private void label1_Click_3(
            object sender, EventArgs e)
        { }

        private void label2_Click_3(
            object sender, EventArgs e)
        { }

        private void btnon1_Click_1(
            object sender, EventArgs e)
        { }
    }
}
