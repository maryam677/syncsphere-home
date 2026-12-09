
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
        private async Task LoadPeakUsageAsync()
        {
            if (EnergyDataUnavailable)
                return;
            ResetPeakUsage();

            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT TOP 1

                        DATEPART(HOUR, E.ReadingTime)
                            AS PeakHour,

                        SUM(E.EnergyKWh)
                            AS PeakEnergy

                      FROM dbo.EnergyReadings E

                      INNER JOIN dbo.Devices D
                          ON E.DeviceID = D.DeviceID

                      INNER JOIN dbo.Rooms R
                          ON D.RoomID = R.RoomID

                      WHERE R.UserID = @UserID

                        AND E.ReadingTime >= @Today

                        AND E.ReadingTime < @Tomorrow

                      GROUP BY
                          DATEPART(HOUR, E.ReadingTime)

                      ORDER BY
                          PeakEnergy DESC,
                          PeakHour ASC",

                    energyDataToken, new SqlParameter(
                        "@UserID",
                        UserSession.UserID),

                    new SqlParameter(
                        "@Today",
                        DateTime.Today),

                    new SqlParameter(
                        "@Tomorrow",
                        DateTime.Today.AddDays(1))
                );

                if (EnergyDataUnavailable)
                    return;

                if (dt.Rows.Count == 0)
                    return;

                DataRow row = dt.Rows[0];

                int peakHour =
                    Convert.ToInt32(row["PeakHour"]);

                decimal peakEnergy =
                    Convert.ToDecimal(row["PeakEnergy"]);

                DateTime peakTime =
                    DateTime.Today.AddHours(peakHour);

                // Display peak hour

                lblPeakTime.Text =
                    peakTime.ToString("h:mm tt");

                lblPeakTime.ForeColor =
                    Color.White;

                // Display peak energy

                lblPeakEnergy.Text =
                    $"{peakEnergy:0.00##} kWh";

                lblPeakEnergy.ForeColor =
                    Color.LimeGreen;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ResetPeakUsage();

                ReportEnergyReadError(
                    "Unable to load peak usage: "
                    + ex.Message,
                    "Peak Usage Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        private void ResetPeakUsage()
        {
            lblPeakTime.Text = "N/A";

            lblPeakTime.ForeColor =
                Color.Silver;

            lblPeakEnergy.Text =
                "No readings";

            lblPeakEnergy.ForeColor =
                Color.Silver;
        }
    }
}
