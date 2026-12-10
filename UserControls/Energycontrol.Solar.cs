
using System;
using System.Data;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace SmartHome
{
    public partial class Energycontrol
    {
        private decimal? batteryPercentage;
        private int? savedBatteryMinutes;

        private static readonly decimal? UsableBatteryCapacity =
            decimal.TryParse(Environment.GetEnvironmentVariable("SYNCSPHERE_BATTERY_USABLE_KWH"),
                System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture,
                out decimal capacity) && capacity is > 0m and <= 1000m ? capacity : null;

        private void RenderBatteryRuntime(decimal? demand)
        {
            if (!batteryPercentage.HasValue)
                return;
            if (UsableBatteryCapacity is decimal capacity && demand.HasValue)
            {
                if (demand.Value <= 0m)
                {
                    lblBatteryRuntime.Text = "No active load";
                    return;
                }
                decimal minutes = capacity * batteryPercentage.Value / 100m * 60000m / demand.Value;
                if (minutes > int.MaxValue)
                {
                    lblBatteryRuntime.Text = "Runtime exceeds display range";
                    return;
                }
                int remaining = (int)minutes;
                lblBatteryRuntime.Text = $"Est. {remaining / 60} h {remaining % 60} min at current load";
                return;
            }
            lblBatteryRuntime.Text = savedBatteryMinutes is int persisted
                ? $"Stored estimate: {persisted / 60} h {persisted % 60} min"
                : "Runtime unavailable";
        }

        private async Task LoadSolarBatteryAsync()
        {
            if (EnergyDataUnavailable)
                return;
            try
            {
                if (!UserSession.IsLoggedIn)
                    return;

                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT TOP 1
                        SolarGenerationKWh,
                        BatteryPercentage,
                        EstimatedRuntimeMinutes, ReadingTime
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
                {
                    batteryPercentage = null;
                    savedBatteryMinutes = null;
                    lblSolarGeneration.Text = "No reading";
                    lblBatteryPercentage.Text = "No reading";
                    lblBatteryRuntime.Text = "No stored battery data";
                    return;
                }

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
                    $"{solarGeneration:0.0###} kWh stored";

                lblBatteryPercentage.Text =
                    $"{batteryPercentage:0.##}%";

                savedBatteryMinutes = row.Field<int?>("EstimatedRuntimeMinutes");
                ecoInfo.SetToolTip(lblSolarGeneration, $"Stored reading at {row.Field<DateTime>("ReadingTime"):g}. " +
                    "Source and solar-to-load flow are not recorded.");
                ecoInfo.SetToolTip(lblBatteryPercentage, UsableBatteryCapacity is decimal capacity
                    ? $"Configured usable capacity: {capacity:0.##} kWh. Charging and supply flows are not recorded."
                    : "Battery capacity, charging state and supply flows are not recorded.");
                RenderBatteryRuntime(liveDemand is { } demand ? confirmedEco ? demand.Reduced : demand.Normal : null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                batteryPercentage = null;

                lblSolarGeneration.Text = "N/A";
                lblBatteryPercentage.Text = "N/A";
                lblBatteryRuntime.Text = "Data unavailable";

                ReportEnergyReadError("Unable to load solar and battery data: " + ex.Message);
            }
            finally
            {
                pnlback.Invalidate();
            }
        }
    }
}

