
using System;
using System.Data;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace SmartHome
{
    public partial class Energycontrol
    {
        private decimal? batteryPercentage = null;

        private async Task LoadSolarBatteryAsync()
        {
            if (EnergyDataUnavailable)
                return;
            batteryPercentage = null;

            lblSolarGeneration.Text = "N/A";
            lblBatteryPercentage.Text = "N/A";
            lblBatteryRuntime.Text = "No readings available";

            try
            {
                if (!UserSession.IsLoggedIn)
                    return;

                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT TOP 1
                        SolarGenerationKWh,
                        BatteryPercentage,
                        EstimatedRuntimeMinutes
                      FROM dbo.SolarBatteryReadings
                      WHERE UserID = @UserID
                      ORDER BY ReadingTime DESC,
                               ReadingID DESC",

                    energyDataToken, new SqlParameter(
                        "@UserID",
                        UserSession.UserID
                    )
                );

                if (EnergyDataUnavailable)
                    return;

                if (dt.Rows.Count == 0)
                    return;

                DataRow row = dt.Rows[0];

                decimal solarGeneration =
                    Convert.ToDecimal(
                        row["SolarGenerationKWh"]
                    );

                batteryPercentage = Math.Clamp(
                    Convert.ToDecimal(
                        row["BatteryPercentage"]
                    ),
                    0m,
                    100m
                );

                lblSolarGeneration.Text =
                    $"{solarGeneration:F1} kWh";

                lblBatteryPercentage.Text =
                    $"{batteryPercentage:0.##}%";

                if (row["EstimatedRuntimeMinutes"]
                    != DBNull.Value)
                {
                    int totalMinutes = Math.Max(
                        0,
                        Convert.ToInt32(
                            row["EstimatedRuntimeMinutes"]
                        )
                    );

                    int hours = totalMinutes / 60;

                    int minutes = totalMinutes % 60;

                    lblBatteryRuntime.Text =
                        $"Can last about {hours} h {minutes} min";
                }
                else
                {
                    lblBatteryRuntime.Text =
                        "Runtime unavailable";
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                batteryPercentage = null;

                lblSolarGeneration.Text = "N/A";
                lblBatteryPercentage.Text = "N/A";
                lblBatteryRuntime.Text = "Data unavailable";

                MessageBox.Show(
                    "Unable to load solar and battery data: "
                    + ex.Message
                );
            }
            finally
            {
                pnlback.Invalidate();
            }
        }
    }
}

