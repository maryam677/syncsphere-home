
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
        private async Task LoadEnergyChangesAsync()
        {
            if (EnergyDataUnavailable)
                return;
            ResetEnergyChanges();

            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                DateTime today = DateTime.Today;

                DateTime yesterday =
                    today.AddDays(-1);

                DateTime tomorrow =
                    today.AddDays(1);

                DateTime thisMonth =
                    new DateTime(today.Year, today.Month, 1);

                DateTime lastMonth =
                    thisMonth.AddMonths(-1);

                DateTime nextMonth =
                    thisMonth.AddMonths(1);

                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT

                        SUM(CASE
                            WHEN E.ReadingTime >= @Today
                             AND E.ReadingTime < @Tomorrow
                            THEN E.EnergyKWh
                        END) AS TodayEnergy,

                        SUM(CASE
                            WHEN E.ReadingTime >= @Yesterday
                             AND E.ReadingTime < @Today
                            THEN E.EnergyKWh
                        END) AS YesterdayEnergy,

                        SUM(CASE
                            WHEN E.ReadingTime >= @ThisMonth
                             AND E.ReadingTime < @NextMonth
                            THEN E.EnergyKWh
                        END) AS ThisMonthEnergy,

                        SUM(CASE
                            WHEN E.ReadingTime >= @LastMonth
                             AND E.ReadingTime < @ThisMonth
                            THEN E.EnergyKWh
                        END) AS LastMonthEnergy

                      FROM dbo.EnergyReadings E

                      INNER JOIN dbo.Devices D
                          ON E.DeviceID = D.DeviceID

                      INNER JOIN dbo.Rooms R
                          ON D.RoomID = R.RoomID

                      WHERE R.UserID = @UserID

                        AND E.ReadingTime >= @LastMonth

                        AND E.ReadingTime < @NextMonth",

                    energyDataToken, new SqlParameter(
                        "@UserID", UserSession.UserID),

                    new SqlParameter(
                        "@Today", today),

                    new SqlParameter(
                        "@Yesterday", yesterday),

                    new SqlParameter(
                        "@Tomorrow", tomorrow),

                    new SqlParameter(
                        "@ThisMonth", thisMonth),

                    new SqlParameter(
                        "@LastMonth", lastMonth),

                    new SqlParameter(
                        "@NextMonth", nextMonth)
                );

                if (EnergyDataUnavailable)
                    return;

                if (dt.Rows.Count == 0)
                    return;

                DataRow row = dt.Rows[0];

                decimal? todayEnergy =
                    ReadEnergyValue(row, "TodayEnergy");

                decimal? yesterdayEnergy =
                    ReadEnergyValue(row, "YesterdayEnergy");

                decimal? thisMonthEnergy =
                    ReadEnergyValue(row, "ThisMonthEnergy");

                decimal? lastMonthEnergy =
                    ReadEnergyValue(row, "LastMonthEnergy");

                // Daily percentage change

                decimal? dailyChange =
                    CalculateEnergyChange(
                        todayEnergy,
                        yesterdayEnergy
                    );

                // Monthly percentage change

                decimal? monthlyChange =
                    CalculateEnergyChange(
                        thisMonthEnergy,
                        lastMonthEnergy
                    );

                // Display today's change

                DisplayEnergyChange(
                    lblTodayChange,
                    dailyChange,
                    " vs yesterday"
                );

                // Display monthly energy change

                DisplayEnergyChange(
                    lblTotalEnergyChange,
                    monthlyChange,
                    " vs last month"
                );

                // Cost and CO2 changes
                // Assuming constant rate and CO2 factor

                DisplayEnergyChange(
                    lblCostChange,
                    monthlyChange,
                    ""
                );

                DisplayEnergyChange(
                    lblCO2Change,
                    monthlyChange,
                    ""
                );
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ResetEnergyChanges();

                ReportEnergyReadError(
                    "Unable to load energy changes: "
                    + ex.Message,
                    "Energy Changes Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        private decimal? ReadEnergyValue(
            DataRow row,
            string columnName)
        {
            if (row[columnName] == DBNull.Value)
                return null;

            return Convert.ToDecimal(row[columnName]);
        }

        private decimal? CalculateEnergyChange(
            decimal? current,
            decimal? previous)
        {
            if (!current.HasValue ||
                !previous.HasValue ||
                previous.Value == 0)
            {
                return null;
            }

            return
                ((current.Value - previous.Value)
                / previous.Value) * 100;
        }

        private void DisplayEnergyChange(
            Label label,
            decimal? change,
            string suffix)
        {
            if (!change.HasValue)
            {
                label.Text = "N/A";
                label.ForeColor = Color.Silver;
                return;
            }

            label.Text =
                change.Value.ToString("+0.#;-0.#;0")
                + "%" + suffix;

            if (change.Value > 0)
            {
                label.ForeColor = Color.IndianRed;
            }
            else if (change.Value < 0)
            {
                label.ForeColor = Color.LimeGreen;
            }
            else
            {
                label.ForeColor = Color.Silver;
            }
        }

        private void ResetEnergyChanges()
        {
            DisplayEnergyChange(
                lblTodayChange, null, "");

            DisplayEnergyChange(
                lblTotalEnergyChange, null, "");

            DisplayEnergyChange(
                lblCostChange, null, "");

            DisplayEnergyChange(
                lblCO2Change, null, "");
        }
    }
}
