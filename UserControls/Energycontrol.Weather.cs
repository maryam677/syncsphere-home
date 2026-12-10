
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
        private async Task LoadWeatherForecastAsync()
        {
            if (EnergyDataUnavailable)
                return;
            ResetWeatherForecast();

            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT TOP 1
                          ForecastDate,
                          Temperature,
                          WeatherCondition,
                          AlertMessage,
                          ExpectedACLoadChange,
                          SolarYield,
                          RecommendedAction,
                          IsActionActive, CreatedAt

                      FROM dbo.WeatherEnergyForecasts

                      WHERE UserID = @UserID
                        AND ForecastDate = CAST(GETDATE() AS DATE)

                      ORDER BY ForecastID DESC",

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

                // Temperature and Weather Alert

                decimal temperature =
                    Convert.ToDecimal(row["Temperature"]);

                string weatherCondition =
                    row["WeatherCondition"] == DBNull.Value
                    ? "Weather"
                    : row["WeatherCondition"].ToString() ?? "Weather";

                string alert =
                    row["AlertMessage"].ToString() ?? "";

                lblweather.Text = $"{temperature:0.#}°C\n{weatherCondition}";

                lblWeatherTemperature.Text =
                    $"Stored: {weatherCondition} ({temperature:0.#}°C)";

                if (!string.IsNullOrWhiteSpace(alert))
                {
                    lblWeatherTemperature.Text +=
                        $" - {alert}";
                }

                lblWeatherTemperature.ForeColor =
                    temperature >= 35
                    ? Color.Orange
                    : Color.White;

                // Expected AC Load

                string acLoad = "N/A";

                if (row["ExpectedACLoadChange"] != DBNull.Value)
                {
                    decimal loadChange =
                        Convert.ToDecimal(
                            row["ExpectedACLoadChange"]
                        );

                    acLoad =
                        loadChange.ToString("+0.##;-0.##;0")
                        + "%";
                }

                // Solar Yield

                string solarYield =
                    row["SolarYield"] == DBNull.Value
                    ? "N/A"
                    : row["SolarYield"].ToString() ?? "N/A";

                lblWeatherForecast.Text =
                    $"AC Load {acLoad} | Solar Yield: {solarYield}";

                ecoInfo.SetToolTip(lblweather, $"Stored forecast saved {row.Field<DateTime>("CreatedAt"):g}. Provider and live status are unrecorded.");
                ecoInfo.SetToolTip(lblWeatherForecast, "Stored AC-load change and solar outlook for today.");
                lblWeatherForecast.ForeColor =
                    Color.White;

                // Recommended Action

                string action =
                    row["RecommendedAction"] == DBNull.Value
                    ? "No recommendation"
                    : row["RecommendedAction"].ToString()
                        ?? "No recommendation";

                bool isActive =
                    row["IsActionActive"] != DBNull.Value
                    && Convert.ToBoolean(row["IsActionActive"]);

                lblWeatherAction.Text =
                    action + (isActive ? " - Active" : " - Inactive");

                lblWeatherAction.ForeColor =
                    isActive
                    ? Color.LimeGreen
                    : Color.Silver;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ResetWeatherForecast();

                lblWeatherTemperature.Text =
                    "Weather data unavailable";

                ReportEnergyReadError(
                    "Unable to load weather forecast: "
                    + ex.Message,
                    "Weather Forecast Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        private void ResetWeatherForecast()
        {
            lblweather.Text = "No forecast";
            lblWeatherTemperature.Text =
                "No forecast for today";

            lblWeatherTemperature.ForeColor =
                Color.Silver;

            lblWeatherForecast.Text =
                "AC Load: N/A | Solar Yield: N/A";

            lblWeatherForecast.ForeColor =
                Color.Silver;

            lblWeatherAction.Text =
                "No recommended action";

            lblWeatherAction.ForeColor =
                Color.Silver;
        }
    }
}
