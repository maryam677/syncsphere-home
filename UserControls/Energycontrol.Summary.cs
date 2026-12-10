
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
        private async Task LoadMonthlySummaryAsync()
        {
            if (EnergyDataUnavailable)
                return;
            ResetMonthlySummary();

            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                DateTime thisMonthStart = new DateTime(
                    DateTime.Today.Year,
                    DateTime.Today.Month,
                    1
                );

                DateTime lastMonthStart =
                    thisMonthStart.AddMonths(-1);

                DateTime nextMonthStart =
                    thisMonthStart.AddMonths(1);

                using DataTable dt =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT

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
                        "@UserID",
                        UserSession.UserID),

                    new SqlParameter(
                        "@ThisMonth",
                        thisMonthStart),

                    new SqlParameter(
                        "@LastMonth",
                        lastMonthStart),

                    new SqlParameter(
                        "@NextMonth",
                        nextMonthStart)
                );

                if (EnergyDataUnavailable)
                    return;

                if (dt.Rows.Count == 0)
                    return;

                DataRow row = dt.Rows[0];

                decimal? thisMonth =
                    row["ThisMonthEnergy"] == DBNull.Value
                    ? null
                    : Convert.ToDecimal(
                        row["ThisMonthEnergy"]);

                decimal? lastMonth =
                    row["LastMonthEnergy"] == DBNull.Value
                    ? null
                    : Convert.ToDecimal(
                        row["LastMonthEnergy"]);

                decimal current = thisMonth ?? 0m;
                decimal previous = lastMonth ?? 0m;
                lblThisMonthEnergy.Text = $"{current:0.00##} kWh";
                lblLastMonthEnergy.Text = $"{previous:0.00##} kWh";
                decimal difference = current - previous;
                lblchange.Text = $"{difference:+0.####;-0.####;0} kWh";
                decimal? percent = previous == 0 ? null : difference / previous * 100;
                lblEnergyChange.Text = percent.HasValue ? $"{percent:+0.0;-0.0;0.0}%" : difference == 0 ? "0 kWh" : "↑ New";
                ecoInfo.SetToolTip(lblEnergyChange, $"Change: {difference:+0.00##;-0.00##;0} kWh" +
                    (percent.HasValue ? $" ({percent:+0.0;-0.0;0.0}%)" : " · No previous-month baseline"));
                decimal change = difference;

                // Change color according to consumption

                if (change < 0)
                {
                    lblEnergyChange.ForeColor =
                        Color.LimeGreen;
                }
                else if (change > 0)
                {
                    lblEnergyChange.ForeColor =
                        Color.IndianRed;
                }
                else
                {
                    lblEnergyChange.ForeColor =
                        Color.Silver;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ResetMonthlySummary();

                ReportEnergyReadError(
                    "Unable to load energy summary: "
                    + ex.Message,
                    "Energy Summary Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        private void ResetMonthlySummary()
        {
            lblThisMonthEnergy.Text = "N/A";
            lblLastMonthEnergy.Text = "N/A";
            lblEnergyChange.Text = "N/A";
            lblchange.Text = "Change";

            lblEnergyChange.ForeColor = Color.Silver;
        }
    }
}
