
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
        private async Task LoadTopDevicesAsync()
        {
            if (EnergyDataUnavailable)
                return;
            pnltop.SuspendLayout();

            try
            {
                // Remove old static controls

                while (pnltop.Controls.Count > 0)
                {
                    Control control = pnltop.Controls[0];

                    pnltop.Controls.Remove(control);

                    control.Dispose();
                }

                // Title

                Label title = new Label
                {
                    Text = "Top Devices",
                    Font = rankingHeadingFont,
                    ForeColor = Color.White,
                    BackColor = Color.Transparent,
                    AutoSize = true,
                    Location = new Point(15, 15)
                };

                pnltop.Controls.Add(title);

                if (!UserSession.IsLoggedIn)
                    return;

                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT TOP 5
                        D.DeviceID,
                        D.DeviceName,
                        COALESCE(
                            SUM(E.EnergyKWh), 0
                        ) AS TotalEnergy

                      FROM dbo.Devices D

                      INNER JOIN dbo.Rooms R
                          ON D.RoomID = R.RoomID

                      LEFT JOIN dbo.EnergyReadings E
                          ON D.DeviceID = E.DeviceID

                      WHERE R.UserID = @UserID

                      GROUP BY
                          D.DeviceID,
                          D.DeviceName

                      ORDER BY
                          TotalEnergy DESC,
                          D.DeviceID",

                    energyDataToken, new SqlParameter(
                        "@UserID",
                        UserSession.UserID
                    )
                );

                if (EnergyDataUnavailable)
                    return;

                if (dt.Rows.Count == 0)
                {
                    Label empty = new Label
                    {
                        Text = "No devices available",
                        ForeColor = Color.LightGray,
                        BackColor = Color.Transparent,
                        AutoSize = true,
                        Location = new Point(15, 60)
                    };

                    pnltop.Controls.Add(empty);

                    return;
                }

                decimal maxEnergy = Math.Max(
                    0m,
                    Convert.ToDecimal(
                        dt.Rows[0]["TotalEnergy"]
                    )
                );

                int y = 55;

                int availableWidth = Math.Max(
                    1,
                    pnltop.ClientSize.Width - 30
                );

                foreach (DataRow row in dt.Rows)
                {
                    string deviceName =
                        row["DeviceName"].ToString() ?? "";

                    decimal energy =
                        Convert.ToDecimal(
                            row["TotalEnergy"]
                        );

                    // Device name

                    Label lblName = new Label
                    {
                        Text = deviceName,
                        Font = deviceNameFont,
                        ForeColor = Color.White,
                        BackColor = Color.Transparent,
                        AutoSize = false,
                        AutoEllipsis = true,
                        Location = new Point(15, y),
                        Size = new Size(
                            Math.Max(1, availableWidth - 85),
                            22
                        )
                    };

                    // Energy value

                    Label lblEnergy = new Label
                    {
                        Text = $"{energy:0.00##} kWh",
                        Font = deviceSmallFont,
                        ForeColor = Color.LightGray,
                        BackColor = Color.Transparent,
                        TextAlign = ContentAlignment.MiddleRight,
                        Location = new Point(
                            15 + availableWidth - 85,
                            y
                        ),
                        Size = new Size(85, 22)
                    };

                    // Progress bar background

                    Panel barBackground = new Panel
                    {
                        BackColor = Color.FromArgb(
                            40, 50, 80),
                        Location = new Point(15, y + 25),
                        Size = new Size(availableWidth, 9)
                    };

                    decimal ratio = maxEnergy > 0
                        ? Math.Clamp(
                            energy / maxEnergy, 0m, 1m)
                        : 0m;

                    int barWidth = (int)(
                        availableWidth * ratio
                    );

                    // Progress bar fill

                    Panel barFill = new Panel
                    {
                        BackColor = Color.FromArgb(
                            46, 204, 113),
                        Location = new Point(0, 0),
                        Size = new Size(barWidth, 9)
                    };

                    barBackground.Controls.Add(barFill);

                    pnltop.Controls.Add(lblName);
                    pnltop.Controls.Add(lblEnergy);
                    pnltop.Controls.Add(barBackground);

                    y += 48;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReportEnergyReadError(
                    "Unable to load top devices: "
                    + ex.Message
                );
            }
            finally
            {
                pnltop.ResumeLayout();
                pnltop.Invalidate();
            }
        }
    }
}
