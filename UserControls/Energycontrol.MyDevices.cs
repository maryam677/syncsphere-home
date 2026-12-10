
using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace SmartHome
{
    public partial class Energycontrol
    {

        // ==========================================
        // LOAD MY DEVICES
        // ==========================================

        private readonly HashSet<int> devicePowerPending = [];
        private bool openingEnergyDevice;

        private async void OpenEnergyAddDevice(object? sender, EventArgs e)
        {
            int userId = UserSession.UserID;
            if (openingEnergyDevice || userId <= 0 || EnergyDataUnavailable)
                return;

            openingEnergyDevice = true;
            try
            {
                using DataTable rows = await DatabaseHelper.ExecuteQueryAsync("""
                    SELECT RoomID, RoomName FROM dbo.Rooms WHERE UserID = @UserID ORDER BY RoomName, RoomID;
                    """, energyDataToken, new SqlParameter("@UserID", userId));
                if (EnergyDataUnavailable || userId != UserSession.UserID)
                    return;

                var rooms = rows.Rows.Cast<DataRow>().Select(row => new DeviceRoom(
                    row.Field<int>("RoomID"), row.Field<string>("RoomName")!)).ToArray();
                if (rooms.Length == 0)
                {
                    MessageBox.Show(this, "Create a room before adding a device.", "Add Device");
                    return;
                }

                using var dialog = new WinFormsApp2.Popups.AddDeviceForm(rooms);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    await Task.WhenAll(LoadEcoModeAsync(), LoadEnergyOverviewAsync());
            }
            catch (OperationCanceledException) when (energyDataToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                ReportEnergyReadError("Unable to open Add Device: " + ex.Message);
            }
            finally
            {
                openingEnergyDevice = false;
            }
        }

        private void RenderMyDevices(DataRow[] devices)
        {
            if (EnergyDataUnavailable)
                return;

            bool layoutSuspended = false;
            Point offset = pnlmydev.Controls.OfType<Panel>().FirstOrDefault(panel => panel.AutoScroll)
                ?.AutoScrollPosition ?? Point.Empty;
            try
            {
                pnlmydev.SuspendLayout();
                layoutSuspended = true;
                // Remove old static controls

                while (pnlmydev.Controls.Count > 0)
                {
                    Control control = pnlmydev.Controls[0];

                    pnlmydev.Controls.Remove(control);

                    control.Dispose();
                }

                pnlmydev.AutoScroll = false;

                // ==================================
                // TITLE
                // ==================================

                Label title = new Label
                {
                    Text = "My devices",
                    Font = deviceHeadingFont,
                    ForeColor = Color.White,
                    BackColor = Color.Transparent,
                    AutoSize = true,
                    Location = new Point(20, 15)
                };

                pnlmydev.Controls.Add(title);

                // ==================================
                // ADD DEVICE BUTTON
                // ==================================

                Button addButton = new Button
                {
                    Text = "+ Add device",

                    Font = deviceSmallFont,

                    Size = new Size(125, 30),

                    Location = new Point(
                        pnlmydev.ClientSize.Width - 140,
                        12
                    ),

                    Anchor = AnchorStyles.Top |
                             AnchorStyles.Right,

                    BackColor = Color.FromArgb(80, 60, 145),

                    ForeColor = Color.White,

                    FlatStyle = FlatStyle.Flat,

                    Cursor = Cursors.Hand
                };

                addButton.FlatAppearance.BorderColor =
                    Color.White;

                addButton.Click += OpenEnergyAddDevice;

                pnlmydev.Controls.Add(addButton);


                // ==================================
                // LOAD DEVICES FROM DATABASE
                // ==================================

                // ==================================
                // CONNECTED DEVICES COUNT
                // ==================================

                int connected = 0;

                foreach (DataRow row in devices)
                {
                    if (Convert.ToBoolean(row["IsOnline"]))
                    {
                        connected++;
                    }
                }

                Label countLabel = new Label
                {
                    Text = $"{connected} devices connected",

                    Font = deviceSmallFont,

                    ForeColor = Color.White,

                    BackColor = Color.Transparent,

                    AutoSize = true,

                    Location = new Point(20, 42)
                };

                pnlmydev.Controls.Add(countLabel);

                // ==================================
                // SCROLLABLE CONTAINER
                // ==================================

                Panel scrollPanel = new Panel
                {
                    Location = new Point(15, 65),

                    Size = new Size(
                        Math.Max(
                            1,
                            pnlmydev.ClientSize.Width - 30
                        ),

                        Math.Max(
                            1,
                            pnlmydev.ClientSize.Height - 80
                        )
                    ),

                    Anchor = AnchorStyles.Top |
                             AnchorStyles.Bottom |
                             AnchorStyles.Left |
                             AnchorStyles.Right,

                    AutoScroll = true,

                    BackColor = Color.Transparent
                };

                pnlmydev.Controls.Add(scrollPanel);

                // ==================================
                // TABLE LAYOUT
                // ==================================

                TableLayoutPanel table =
                    new TableLayoutPanel
                    {
                        ColumnCount = 4,

                        RowCount = 1,

                        Location = new Point(0, 0),

                        Width = Math.Max(
                            1,
                            scrollPanel.ClientSize.Width -
                            SystemInformation.VerticalScrollBarWidth
                        ),

                        AutoSize = true,

                        AutoSizeMode =
                            AutoSizeMode.GrowAndShrink,

                        Anchor = AnchorStyles.Top |
                                 AnchorStyles.Left,

                        AutoScroll = false,

                        BackColor = Color.Transparent,

                        Margin = new Padding(0),

                        Padding = new Padding(0),

                        GrowStyle =
                            TableLayoutPanelGrowStyle.AddRows
                    };

                table.SuspendLayout();

                table.ColumnStyles.Add(
                    new ColumnStyle(SizeType.Percent, 30));

                table.ColumnStyles.Add(
                    new ColumnStyle(SizeType.Percent, 27));

                table.ColumnStyles.Add(
                    new ColumnStyle(SizeType.Percent, 25));

                table.ColumnStyles.Add(
                    new ColumnStyle(SizeType.Percent, 18));

                scrollPanel.Controls.Add(table);

                scrollPanel.SizeChanged += (s, e) =>
                {
                    table.Width = Math.Max(
                        1,
                        scrollPanel.ClientSize.Width -
                        SystemInformation.VerticalScrollBarWidth
                    );
                };

                // ==================================
                // TABLE HEADERS
                // ==================================

                table.RowStyles.Add(
                    new RowStyle(SizeType.Absolute, 26));

                string[] headers =
                {
                    "Devices",
                    "Room",
                    "Energy / Power",
                    "Status"
                };

                for (int i = 0; i < headers.Length; i++)
                {
                    Label header = CreateDeviceLabel(
                        headers[i],

                        Color.FromArgb(169, 177, 207)
                    );

                    table.Controls.Add(header, i, 0);
                }

                int rowIndex = 1;

                // ==================================
                // CREATE DEVICE ROWS
                // ==================================

                foreach (DataRow row in devices)
                {
                    int deviceID =
                        Convert.ToInt32(row["DeviceID"]);

                    string deviceName =
                        row["DeviceName"].ToString() ?? "";

                    string roomName =
                        row["RoomName"].ToString() ?? "";

                    decimal energy =
                        Convert.ToDecimal(row["TotalEnergy"]);

                    bool isOn =
                        Convert.ToBoolean(row["IsOn"]);

                    bool isOnline =
                        Convert.ToBoolean(row["IsOnline"]);

                    // Purple separator

                    Panel separator = new Panel
                    {
                        Dock = DockStyle.Fill,

                        Height = 5,

                        Margin = new Padding(0),

                        BackColor =
                            Color.FromArgb(80, 60, 145)
                    };

                    table.RowCount = rowIndex + 1;

                    table.RowStyles.Add(
                        new RowStyle(
                            SizeType.Absolute, 5)
                    );

                    table.Controls.Add(
                        separator, 0, rowIndex);

                    table.SetColumnSpan(separator, 4);

                    rowIndex++;

                    // Device row

                    table.RowCount = rowIndex + 1;

                    table.RowStyles.Add(
                        new RowStyle(
                            SizeType.Absolute, 32)
                    );

                    // Device name

                    table.Controls.Add(
                        CreateDeviceLabel(
                            deviceName,
                            Color.White
                        ),

                        0,
                        rowIndex
                    );

                    // Room name

                    table.Controls.Add(
                        CreateDeviceLabel(
                            roomName,
                            Color.White
                        ),

                        1,
                        rowIndex
                    );

                    decimal watts = isOn && isOnline
                        ? EnergyPowerModel.Watts(row.Field<string>("DeviceType")!, row.Field<int>("Brightness"),
                            row.Field<bool?>("Eco") == true, deviceName).Actual
                        : 0m;
                    Label usage = CreateDeviceLabel($"{energy:0.00##} kWh · {watts:0.##} W", Color.White);
                    ecoInfo.SetToolTip(usage, $"Estimated cost: {FormatCost(energy, row.Field<decimal?>("Rate"),
                        row.Field<string>("Currency")?.Trim() ?? "")}");
                    table.Controls.Add(usage, 2, rowIndex);

                    // Device status

                    string statusText = !isOnline
                        ? "Offline"
                        : isOn ? "ON" : "OFF";

                    Color statusColor = !isOnline
                        ? Color.Gray
                        : isOn
                            ? Color.FromArgb(46, 204, 113)
                            : Color.FromArgb(231, 76, 60);

                    Label status = CreateDeviceLabel(
                        statusText,
                        statusColor
                    );

                    if (isOnline)
                    {
                        status.Cursor = Cursors.Hand;

                        status.Click += (s, e) =>
                        {
                            ToggleEnergyDevice(
                                deviceID,
                                isOn
                            );
                        };
                    }

                    table.Controls.Add(
                        status,
                        3,
                        rowIndex
                    );

                    rowIndex++;
                }

                // ==================================
                // EMPTY STATE
                // ==================================

                if (devices.Length == 0)
                {
                    table.RowCount = 2;

                    table.RowStyles.Add(
                        new RowStyle(
                            SizeType.Absolute, 35)
                    );

                    Label empty = CreateDeviceLabel(
                        "No devices available",

                        Color.LightGray
                    );

                    table.Controls.Add(empty, 0, 1);

                    table.SetColumnSpan(empty, 4);
                }

                // ==================================
                // FIX ROW SPACING
                // ==================================

                table.RowCount = table.RowStyles.Count;

                int totalHeight = 0;

                foreach (RowStyle rowStyle in table.RowStyles)
                {
                    totalHeight += (int)rowStyle.Height;
                }

                table.Height = totalHeight;

                table.ResumeLayout(true);

                scrollPanel.AutoScrollMinSize =
                    new Size(0, totalHeight);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReportEnergyReadError(
                    "Unable to load devices: " +
                    ex.Message
                );
            }
            finally
            {
                if (!EnergyDataUnavailable &&
                    pnlmydev.Controls.OfType<Panel>().FirstOrDefault(panel => panel.AutoScroll) is { } deviceList)
                    deviceList.AutoScrollPosition = new Point(-offset.X, -offset.Y);
                if (layoutSuspended && !EnergyDataUnavailable)
                    pnlmydev.ResumeLayout();
            }
        }

        // ==========================================
        // CREATE DEVICE LABEL
        // ==========================================

        private Label CreateDeviceLabel(
            string text,
            Color color)
        {
            return new Label
            {
                Text = text,

                Font = deviceSmallFont,

                ForeColor = color,

                BackColor = Color.Transparent,

                Dock = DockStyle.Fill,

                AutoSize = false,

                AutoEllipsis = true,

                TextAlign =
                    ContentAlignment.MiddleLeft,

                Margin = new Padding(3, 0, 3, 0)
            };
        }

        // ==========================================
        // UPDATE DEVICE STATUS
        // ==========================================

        private async void ToggleEnergyDevice(
            int deviceID,
            bool currentStatus)
        {
            int userId = UserSession.UserID;
            if (userId <= 0 || !devicePowerPending.Add(deviceID))
                return;

            try
            {
                if (DeviceNetworkSync.UseServer)
                    await DeviceNetworkSync.SetPowerAsync(deviceID, !currentStatus, token: energyDataToken);
                else
                {
                    string? type = await DatabaseHelper.ExecuteScalarAsync("""
                        SELECT D.DeviceType FROM dbo.Devices D JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                        WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID;
                        """, energyDataToken, new SqlParameter("@DeviceID", deviceID),
                        new SqlParameter("@UserID", userId)) as string;
                    int rows;
                    if (type != null && LightingRepository.IsLightingType(type))
                    {
                        var result = await new LightingRepository().ChangeAsync(userId,
                            new LightingChange(LightingAction.Power, deviceID, On: !currentStatus, ExpectedPower: currentStatus),
                            energyDataToken);
                        rows = result.Changed;
                    }
                    else
                        rows = await DatabaseHelper.ExecuteNonQueryAsync("""
                        UPDATE D SET IsOn = @NewStatus
                        FROM dbo.Devices D JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                        WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID
                          AND D.IsOnline = 1 AND D.IsOn = @CurrentStatus;
                        """, energyDataToken, new SqlParameter("@NewStatus", !currentStatus),
                        new SqlParameter("@CurrentStatus", currentStatus), new SqlParameter("@DeviceID", deviceID),
                        new SqlParameter("@UserID", userId));
                    if (rows == 0)
                        throw new InvalidOperationException("Device status changed or the device is unavailable.");
                }

                await Task.WhenAll(LoadEcoModeAsync(), LoadEnergyOverviewAsync());
            }
            catch (OperationCanceledException) when (energyDataToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                ReportEnergyReadError("Unable to update device: " + ex.Message);
            }
            finally
            {
                devicePowerPending.Remove(deviceID);
            }
        }
    }
}
