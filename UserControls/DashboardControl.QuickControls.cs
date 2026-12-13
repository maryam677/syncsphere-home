
using System;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace Smarthome_.net9
{
    public partial class dashboard
    {
        private void InitializeQuickControls()
        {
            // Lighting
            piclight.Cursor = Cursors.Hand;
            lblonn.Cursor = Cursors.Hand;

            piclight.Click += ToggleQuickLighting;
            lbllight.Cursor = lblAC.Cursor = lbltv.Cursor = Cursors.Hand;
            lbllight.Click += ToggleQuickLighting;
            lblAC.Click += (_, _) => ToggleQuickDevices("Temperature", "Air conditioner");
            lbltv.Click += (_, _) => ToggleQuickDevices("TV", "Smart TV");
            lblonn.Click += ToggleQuickLighting;

            // Air Conditioning
            picsnow.Cursor = Cursors.Hand;
            lblonn2.Cursor = Cursors.Hand;

            picsnow.Click += (s, e) =>
                ToggleQuickDevices("Temperature", "Air conditioner");

            lblonn2.Click += (s, e) =>
                ToggleQuickDevices("Temperature", "Air conditioner");

            // Television
            pictureBox3.Cursor = Cursors.Hand;
            lblonn3.Cursor = Cursors.Hand;

            pictureBox3.Click += (s, e) =>
                ToggleQuickDevices("TV", "Smart TV");

            lblonn3.Click += (s, e) =>
                ToggleQuickDevices("TV", "Smart TV");

            // More
            lblmore.Cursor = Cursors.Hand;

            lblmore.Click += (s, e) =>
                OpenQuickDevicesPage();

            SubscribeQuickControlsNetworking();
        }

        private bool quickControlsNetworkSubscribed;
        private CancellationTokenSource? networkRefreshLifetime;
        private bool networkDeviceRefreshRunning;
        private bool networkDeviceRefreshRequested;

        private void SubscribeQuickControlsNetworking()
        {
            if (quickControlsNetworkSubscribed || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
                return;

            SecurityNetworkingService.Instance.Initialize();
            SecurityNetworkingService.Instance.DeviceUpdateReceived += OnHomeNetworkDeviceUpdateReceived;
            SecurityNetworkingService.Instance.SecurityAlertReceived += OnHomeNetworkSecurityAlertReceived;
            Disposed += OnQuickControlsDisposed;
            networkRefreshLifetime = new CancellationTokenSource();
            quickControlsNetworkSubscribed = true;
        }

        private void OnQuickControlsDisposed(object? sender, EventArgs e)
        {
            Disposed -= OnQuickControlsDisposed;
            if (!quickControlsNetworkSubscribed)
                return;

            SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnHomeNetworkDeviceUpdateReceived;
            SecurityNetworkingService.Instance.SecurityAlertReceived -= OnHomeNetworkSecurityAlertReceived;
            quickControlsNetworkSubscribed = false;
            var lifetime = networkRefreshLifetime;
            networkRefreshLifetime = null;
            lifetime?.Cancel();
            lifetime?.Dispose();
        }

        private void OnHomeNetworkDeviceUpdateReceived(DeviceUpdatePayload update)
        {
            if (IsDisposed || Disposing || !UserSession.IsLoggedIn)
                return;

            SafeDashboardBeginInvoke(() =>
            {
                if (!string.IsNullOrWhiteSpace(update.Message))
                    AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] Network update: {update.Message}");

                networkDeviceRefreshRequested = true;
                _ = RefreshHomeDevicesAfterNetworkUpdateAsync();
            });
        }

        private void OnHomeNetworkSecurityAlertReceived(SecurityAlertPayload alert)
        {
            if (IsDisposed || Disposing || !UserSession.IsLoggedIn)
                return;

            SafeDashboardBeginInvoke(() =>
            {
                AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] Security alert: {alert.Title}");
                _ = LoadSecurityStatusAsync(silentOnError: true, CancellationToken.None);
            });
        }

        private async Task RefreshHomeDevicesAfterNetworkUpdateAsync()
        {
            if (!networkDeviceRefreshRequested || networkDeviceRefreshRunning || isRefreshingDashboard ||
                IsDisposed || Disposing || !Visible || !UserSession.IsLoggedIn ||
                networkRefreshLifetime is not { } lifetime)
                return;

            CancellationToken token = lifetime.Token;
            networkDeviceRefreshRunning = true;
            try
            {
                do
                {
                    networkDeviceRefreshRequested = false;
                    await LoadDeviceOverviewAsync(silentOnError: true, token);
                    if (!token.IsCancellationRequested && !IsDisposed && !Disposing)
                        UpdateSyncStatsBanner();
                }
                while (networkDeviceRefreshRequested && !isRefreshingDashboard &&
                    !token.IsCancellationRequested && Visible);
            }
            finally
            {
                networkDeviceRefreshRunning = false;
            }
        }

        private bool lightingChangePending;

        private async void ToggleQuickLighting(object? sender, EventArgs e)
        {
            int userId = UserSession.UserID;
            if (userId <= 0 || lightingChangePending)
                return;

            lightingChangePending = true;
            try
            {
                bool online = DeviceNetworkSync.UseServer;
                var change = new LightingChange(LightingAction.ToggleAll);
                var result = online ? await DeviceNetworkSync.ChangeLightingAsync(change, CancellationToken.None) :
                    await new LightingRepository().ChangeAsync(userId, change, CancellationToken.None);
                if (IsDisposed || userId != UserSession.UserID)
                    return;

                if (result.Online == 0)
                {
                    MessageBox.Show("No online lights found.", "Quick Controls",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                await Task.WhenAll(
                    LoadDeviceOverviewAsync(silentOnError: false, CancellationToken.None),
                    LoadEnergyUsageAsync(silentOnError: false, CancellationToken.None));

                if (!IsDisposed && !Disposing)
                {
                    UpdateSyncStatsBanner();
                    AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] Lighting ({result.Changed} updated; {(online ? "server confirmed" : "saved locally")}).");
                }

            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException or IOException or TimeoutException)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                if (!IsDisposed && userId == UserSession.UserID)
                    MessageBox.Show(ex.Message, "Quick Controls",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                lightingChangePending = false;
            }
        }

        private bool quickDeviceChangePending;

        private static string QuickDeviceTypeFilter(string alias) => $"""
            ({alias}.DeviceType IN (@DeviceType, @AlternativeType)
             OR (@DeviceType = N'Temperature' AND {alias}.DeviceType IN (N'AC', N'Smart AC', N'Smart Air Conditioner'))
             OR (@DeviceType = N'TV' AND {alias}.DeviceType = N'Television')
             OR (@DeviceType = N'TV' AND {alias}.DeviceType = N'Entertainment'
                 AND {alias}.DeviceName = N'Smart TV'))
            """;

        private async void ToggleQuickDevices(
            string deviceType,
            string alternativeType)
        {
            if (!UserSession.IsLoggedIn || quickDeviceChangePending || IsDisposed)
                return;

            int userId = UserSession.UserID;
            quickDeviceChangePending = true;

            try
            {
                bool online = DeviceNetworkSync.UseServer;
                int rows;
                if (online)
                {
                    using DataTable devices = await DatabaseHelper.ExecuteQueryAsync($"""
                        SELECT D.DeviceID, D.IsOn FROM dbo.Devices D JOIN dbo.Rooms R ON R.RoomID=D.RoomID
                        WHERE R.UserID=@UserID AND D.IsOnline=1 AND {QuickDeviceTypeFilter("D")};
                        """, CancellationToken.None, new SqlParameter("@UserID", userId),
                        new SqlParameter("@DeviceType", deviceType), new SqlParameter("@AlternativeType", alternativeType));
                    if (userId != UserSession.UserID || IsDisposed)
                        return;
                    var candidates = devices.AsEnumerable().ToArray();
                    rows = candidates.Length;
                    await DeviceNetworkSync.SetGroupPowerAsync(candidates.Select(row => row.Field<int>("DeviceID")),
                        !candidates.Any(row => row.Field<bool>("IsOn")));
                }
                else
                {
                    string query = $@"
                        UPDATE D
                        SET D.IsOn =
                            CASE
                                WHEN EXISTS
                                (
                                    SELECT 1
                                    FROM dbo.Devices D2
                                    INNER JOIN dbo.Rooms R2
                                        ON D2.RoomID = R2.RoomID
                                    WHERE R2.UserID = @UserID
                                      AND {QuickDeviceTypeFilter("D2")}
                                      AND D2.IsOnline = 1
                                      AND D2.IsOn = 1
                                )
                                THEN 0
                                ELSE 1
                            END
                        FROM dbo.Devices D
                        INNER JOIN dbo.Rooms R
                            ON D.RoomID = R.RoomID
                        WHERE R.UserID = @UserID
                          AND {QuickDeviceTypeFilter("D")}
                          AND D.IsOnline = 1;";

                    rows = await DatabaseHelper.ExecuteNonQueryAsync(
                        query,
                        CancellationToken.None,
                        new SqlParameter("@UserID", SqlDbType.Int) { Value = userId },
                        new SqlParameter("@DeviceType", SqlDbType.NVarChar, 50) { Value = deviceType },
                        new SqlParameter("@AlternativeType", SqlDbType.NVarChar, 50) { Value = alternativeType });

                }

                if (IsDisposed || Disposing || userId != UserSession.UserID)
                    return;

                if (rows == 0)
                {
                    MessageBox.Show(
                        "No online devices of this type found.",
                        "Quick Controls",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );

                    return;
                }

                await Task.WhenAll(
                    LoadDeviceOverviewAsync(silentOnError: false, CancellationToken.None),
                    LoadEnergyUsageAsync(silentOnError: false, CancellationToken.None));

                if (!IsDisposed && !Disposing)
                {
                    UpdateSyncStatsBanner();
                    AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] {deviceType} ({rows} updated; {(online ? "server confirmed" : "saved locally")}).");
                }

            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    MessageBox.Show(
                        "Unable to control devices.\n" +
                        ex.Message,
                        "Quick Controls Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error
                    );
                }
            }
            finally
            {
                quickDeviceChangePending = false;
            }
        }

        private void RefreshQuickControlStatus(DataTable devices)
        {
            bool lightOn = false;
            bool acOn = false;
            bool tvOn = false;

            foreach (DataRow row in devices.Rows)
            {
                string type =
                    Convert.ToString(row["DeviceType"])
                    ?.Trim().ToLowerInvariant() ?? "";

                bool isOn =
                    Convert.ToBoolean(row["IsOn"]);

                if (!isOn || !row.Field<bool>("IsOnline"))
                    continue;

                if (LightingRepository.IsLightingType(type))
                {
                    lightOn = true;
                }

                if (type == "temperature" ||
                    type is "air conditioner" or "ac" or "smart ac" or "smart air conditioner")
                {
                    acOn = true;
                }

                if (type is "tv" or "smart tv" or "television" ||
                    (type == "entertainment" &&
                     string.Equals(row.Field<string>("DeviceName")?.TrimEnd(), "Smart TV", StringComparison.OrdinalIgnoreCase)))
                {
                    tvOn = true;
                }
            }

            SetQuickStatus(lblonn, lightOn);
            SetQuickStatus(lblonn2, acOn);
            SetQuickStatus(lblonn3, tvOn);
        }

        private void SetQuickStatus(
            Label label,
            bool isOn)
        {
            SetLabel(label, isOn ? "On" : "Off", isOn ? Color.LimeGreen : Color.LightGray);
        }

        private void OpenQuickDevicesPage()
        {
            if (FindForm() is WinFormsApp2.main parent)
            {
                parent.OpenDevicesPage();
            }
        }
    }
}
