
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using WinFormsApp2.Popups;
using WinFormsApp2.UserControls;
using static System.Windows.Forms.DataFormats;
using WinFormsApp2.classes;
using WinFormsApp2.Forms;

namespace WinFormsApp2
{
    public partial class main : Form
    {
        // ==========================================
        // SECURITY SERVICE
        // ==========================================

        // ==========================================
        // AUTOMATION ENGINE
        // ==========================================

        private AutomationEngine? automationEngine;

        internal AutomationEngine? CurrentAutomationEngine => automationEngine;

        private bool automationEngineDisposed = false;
        private EnergyConsumptionSimulator? energySimulator;
        private Task? backgroundShutdown;
        private int pendingEnergyRefresh;


        // ==========================================
        // CONSTRUCTOR
        // ==========================================

        public main()
        {
            InitializeComponent();
            ConfigureShellLayout();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this);
            Disposed += (_, _) =>
            {
                _ = StopEnergySimulator();
                DisposeAutomationEngine();
            };

            this.Text =
                "Smart Home - " + UserSession.FullName;

            pnlProfileMenu.Visible = false;

            pnlNotificationsMenu.Visible = false;

            // Hide Login button after successful login
            btnOpenLogin.Visible = !UserSession.IsLoggedIn;

            // Show Logout button when logged in
            btnLogout.Visible = UserSession.IsLoggedIn;

            Smarthome_.net9.dashboard home =
                new Smarthome_.net9.dashboard();

            home.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(home);
        }

        private void ConfigureShellLayout()
        {
            WinFormsApp2.Controls.RoundedUIHelper.Exclude(pnlSidebar);
            WinFormsApp2.Controls.RoundedUIHelper.Exclude(pnlHeader);
            WinFormsApp2.Controls.RoundedUIHelper.Exclude(btnNotifications);
            Button[] sidebarButtons = pnlSidebar.Controls.OfType<Button>().ToArray();
            foreach (Button button in sidebarButtons)
                WinFormsApp2.Controls.RoundedUIHelper.Exclude(button);

            // The old content placeholder sits outside the sidebar and would expand its scroll range.
            pnlContent.Hide();
            pnlSidebar.AutoScroll = true;
            btnautomation.AutoSize = false;
            btnNotifications.Text = string.Empty;
            btnNotifications.AccessibleName = "Notifications";
            btnNotifications.BackgroundImage = Properties.Resources.bell_solid;
            btnNotifications.BackgroundImageLayout = ImageLayout.Zoom;

            Button[] navigation = sidebarButtons.Where(button => button != btnOpenLogin).ToArray();
            int navigationInset = btnHome.Left;
            int navigationWidth = btnHome.Width;
            void AlignNavigation()
            {
                int Scale(int pixels) => WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(pnlSidebar, pixels);
                int requiredWidth = Math.Max(navigationWidth, navigation.Max(button =>
                    TextRenderer.MeasureText(button.Text, button.Font).Width) + Scale(8));
                int rightEdge = pnlSidebar.Width - SystemInformation.VerticalScrollBarWidth - Scale(6);
                int left = Math.Min(navigationInset, Math.Max(Scale(12), rightEdge - requiredWidth));
                int width = Math.Min(requiredWidth, rightEdge - left);
                foreach (Button button in navigation)
                    button.SetBounds(left, button.Top, width, btnHome.Height);
            }
            int connectionInset = pnlHeader.ClientSize.Width - lblConnection.Left;
            void AlignHeader()
            {
                int Scale(int pixels) => WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(pnlHeader, pixels);
                int rightInset = Scale(40);
                int gap = Scale(16);
                int center = pnlHeader.ClientSize.Height / 2;
                picProfile.Location = new Point(pnlHeader.ClientSize.Width - rightInset - picProfile.Width,
                    center - picProfile.Height / 2);
                btnNotifications.Location = new Point(picProfile.Left - gap - btnNotifications.Width,
                    center - btnNotifications.Height / 2);
                lblConnection.Left = Math.Min(pnlHeader.ClientSize.Width - connectionInset,
                    btnNotifications.Left - gap - lblConnection.Width);
                lblConnection.Visible = lblConnection.Left >= Math.Max(lblAppName.Right, lblAppSubtitle.Right) + gap;
            }

            pnlHeader.Resize += (_, _) => AlignHeader();
            pnlSidebar.Resize += (_, _) => AlignNavigation();
            Load += (_, _) =>
            {
                AlignNavigation();
                AlignHeader();
            };
            AlignNavigation();
            AlignHeader();
        }


        // ==========================================
        // START AUTOMATION ENGINE
        // ==========================================

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            InitializeNotificationBadge();
            _ = InitializeNetworkConnectionAsync();
            InitializeAutomationEngine();
            if (pnlMainArea.Controls.Cast<Control>().FirstOrDefault() is Smarthome_.net9.dashboard activeHome)
            {
                activeHome.AttachDashboardAutomationObserver();
            }
            if (UserSession.IsLoggedIn && energySimulator is null)
            {
                energySimulator = new EnergyConsumptionSimulator(UserSession.UserID);
                energySimulator.ReadingsRecorded += OnEnergyReadingsRecorded;
                energySimulator.Start();
            }
        }

        private void OnEnergyReadingsRecorded(object? sender, EventArgs e)
        {
            if (!IsHandleCreated || IsDisposed || Disposing ||
                Interlocked.Exchange(ref pendingEnergyRefresh, 1) != 0)
                return;

            try
            {
                BeginInvoke(() =>
                {
                    Interlocked.Exchange(ref pendingEnergyRefresh, 0);
                    if (IsDisposed || Disposing || sender is not EnergyConsumptionSimulator simulator ||
                        !ReferenceEquals(energySimulator, simulator) || UserSession.UserID != simulator.UserId)
                        return;

                    switch (pnlMainArea.Controls.Cast<Control>().FirstOrDefault())
                    {
                        case Smarthome_.net9.dashboard home:
                            home.RefreshSimulatedEnergy();
                            break;
                        case RoomsOverviewControl rooms:
                            rooms.RefreshSimulatedEnergy();
                            break;
                        case SmartHome.Energycontrol energy:
                            energy.RefreshSimulatedEnergy();
                            break;
                    }
                });
            }
            catch (InvalidOperationException)
            {
                // Closing can destroy the handle between the check and BeginInvoke.
                Interlocked.Exchange(ref pendingEnergyRefresh, 0);
            }
        }

        protected override async void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel)
                return;

            if (backgroundShutdown is not null)
            {
                e.Cancel = e.CloseReason == CloseReason.UserClosing;
                return;
            }

            Task stop = StopBackgroundServicesAsync();
            if (stop.IsCompletedSuccessfully || e.CloseReason != CloseReason.UserClosing)
                return;

            e.Cancel = true;
            backgroundShutdown = stop;
            try
            {
                await stop;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Background services shutdown failed. {ex}");
            }
            finally
            {
                backgroundShutdown = null;
                if (!IsDisposed)
                    Close();
            }
        }

        private Task StopBackgroundServicesAsync()
        {
            return Task.WhenAll(
                StopEnergySimulator(),
                StopAndDisposeAutomationEngineAsync(),
                ShutdownNetworkAsync());
        }

        private Task StopEnergySimulator()
        {
            if (energySimulator is not { } simulator)
                return Task.CompletedTask;

            energySimulator = null;
            simulator.ReadingsRecorded -= OnEnergyReadingsRecorded;
            return simulator.StopAsync();
        }

        private async Task StopAndDisposeAutomationEngineAsync()
        {
            AutomationEngine? engine = automationEngine;
            if (engine == null || automationEngineDisposed)
                return;

            automationEngineDisposed = true;
            automationEngine = null;
            engine.AutomationExecuted -= AutomationEngine_AutomationExecuted;

            try
            {
                await engine.StopAsync().ConfigureAwait(false);
            }
            finally
            {
                engine.Dispose();
            }
        }


        private void InitializeAutomationEngine()
        {
            if (!UserSession.IsLoggedIn)
                return;

            if (automationEngine != null)
                return;

            automationEngine =
                new AutomationEngine();

            automationEngine.AutomationExecuted +=
                AutomationEngine_AutomationExecuted;

            automationEngine.Start();
        }


        // ==========================================
        // AUTOMATION EXECUTED EVENT
        // ==========================================

        private void AutomationEngine_AutomationExecuted(
            object? sender,
            EventArgs e)
        {
            if (IsDisposed || Disposing)
                return;

            System.Diagnostics.Debug.WriteLine(
                "Automation execution completed at " +
                DateTime.Now.ToString("HH:mm:ss")
            );

            // Thread-safe marshal back to the UI thread so the active Home Dashboard refreshes live.
            if (!IsHandleCreated)
                return;

            try
            {
                if (InvokeRequired)
                {
                    BeginInvoke(new Action(NotifyActivePageOfAutomation));
                }
                else
                {
                    NotifyActivePageOfAutomation();
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void NotifyActivePageOfAutomation()
        {
            if (IsDisposed || Disposing)
                return;

            if (pnlMainArea.Controls.Cast<Control>().FirstOrDefault() is Smarthome_.net9.dashboard home)
            {
                home.NotifyBackgroundAutomationExecuted();
            }
        }


        // ==========================================
        // STOP AND DISPOSE AUTOMATION ENGINE
        // ==========================================

        private void DisposeAutomationEngine()
        {
            if (automationEngineDisposed)
                return;

            automationEngineDisposed = true;

            if (automationEngine != null)
            {
                automationEngine.AutomationExecuted -=
                    AutomationEngine_AutomationExecuted;

                automationEngine.Stop();

                automationEngine.Dispose();

                automationEngine = null;
            }
        }


        protected override void OnFormClosed(
            FormClosedEventArgs e)
        {
            ClearMainArea();
            DisposeAutomationEngine();
            DetachNetworkEventHandlers();
            globalAlertPopup?.Dispose();
            globalAlertPopup = null;
            networkStatusToolTip?.Dispose();
            networkStatusToolTip = null;
            base.OnFormClosed(e);
        }


        // ==========================================
        // CLEAR CURRENT PAGE
        // ==========================================

        private void ClearMainArea()
        {
            pnlMainArea.SuspendLayout();

            try
            {
                while (pnlMainArea.Controls.Count > 0)
                {
                    Control control =
                        pnlMainArea.Controls[0];

                    pnlMainArea.Controls.Remove(control);

                    control.Dispose();
                }
            }
            finally
            {
                pnlMainArea.ResumeLayout();
            }
        }


        // ==========================================
        // AUTOMATION PAGE
        // ==========================================

        private void button5_Click(
            object sender,
            EventArgs e)
        {
            auth page = new auth();

            ClearMainArea();

            page.Dock = DockStyle.None;

            page.Location = new Point(0, 0);

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;

            pnlNotificationsMenu.Visible = false;
        }


        // ==========================================
        // OPEN DEVICES PAGE
        // ==========================================

        public void OpenDevicesPage()
        {
            btnDevices.PerformClick();
        }


        // ==========================================
        // PROFILE MENU
        // ==========================================

        private void picProfile_Click(
            object sender,
            EventArgs e)
        {
            if (pnlProfileMenu.Visible)
            {
                pnlProfileMenu.Visible = false;

                return;
            }

            Point position =
                this.PointToClient(
                    picProfile.PointToScreen(
                        Point.Empty
                    )
                );

            int x =
                position.X +
                picProfile.Width -
                pnlProfileMenu.Width;

            int y =
                position.Y +
                picProfile.Height + 5;

            pnlProfileMenu.Location =
                new Point(
                    Math.Max(
                        0,
                        Math.Min(
                            x,
                            ClientSize.Width -
                            pnlProfileMenu.Width
                        )
                    ),
                    y
                );

            pnlProfileMenu.BringToFront();

            pnlProfileMenu.Visible = true;
        }


        // ==========================================
        // MY PROFILE
        // ==========================================

        private void btnMyProfile_Click(
            object sender,
            EventArgs e)
        {
            ProfileControl page =
                new ProfileControl();

            ClearMainArea();

            page.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;
        }


        // ==========================================
        // ACCOUNT SETTINGS
        // ==========================================

        private void btnAccountSettings_Click(
            object sender,
            EventArgs e)
        {
            AccountSettingsControl page =
                new AccountSettingsControl();

            ClearMainArea();

            page.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;

            pnlProfileMenu.BringToFront();
        }


        // ==========================================
        // LOGIN
        // ==========================================

        private void btnOpenLogin_Click(
            object sender,
            EventArgs e)
        {
            // Prevent opening a second login session
            // while the current user is logged in.

            if (UserSession.IsLoggedIn)
            {
                MessageBox.Show(
                    "Please log out before signing in " +
                    "with another account.",

                    "Smart Home",

                    MessageBoxButtons.OK,

                    MessageBoxIcon.Information
                );

                return;
            }

            using (
                WinFormsApp2.Forms.LoginForm login =
                    new WinFormsApp2.Forms.LoginForm()
            )
            {
                login.ShowDialog(this);
            }
        }


        // ==========================================
        // LOGOUT
        // ==========================================

        private void btnLogout_Click(
            object sender,
            EventArgs e)
        {
            using (
                LogoutConfirmForm confirm =
                    new LogoutConfirmForm()
            )
            {
                if (confirm.ShowDialog(this) ==
                    DialogResult.OK)
                {
                    this.Close();
                }
            }
        }


        // ==========================================
        // NOTIFICATIONS MENU
        // ==========================================

        private void btnNotifications_Click(
            object sender,
            EventArgs e)
        {
            pnlNotificationsMenu.Visible =
                !pnlNotificationsMenu.Visible;

            if (pnlNotificationsMenu.Visible)
            {
                pnlProfileMenu.Visible = false;
                LoadNotificationPopup();

                Control bell = (Control)sender;

                Point position =
                    this.PointToClient(
                        bell.PointToScreen(
                            Point.Empty
                        )
                    );

                int x =
                    position.X +
                    bell.Width -
                    pnlNotificationsMenu.Width;

                int y =
                    position.Y +
                    bell.Height + 5;

                pnlNotificationsMenu.Location =
                    new Point(
                        Math.Max(
                            0,
                            Math.Min(
                                x,
                                ClientSize.Width -
                                pnlNotificationsMenu.Width
                            )
                        ),
                        y
                    );

                pnlNotificationsMenu.BringToFront();
            }
        }


        // ==========================================
        // VIEW ALL NOTIFICATIONS
        // ==========================================

        private void btnViewAllNotifications_Click(
            object sender,
            EventArgs e)
        {
            NotificationsControl page =
                new NotificationsControl();

            ClearMainArea();

            page.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(page);

            pnlNotificationsMenu.Visible = false;

            pnlProfileMenu.Visible = false;
        }


        // ==========================================
        // ROOMS PAGE
        // ==========================================

        private void btnRooms_Click(
            object sender,
            EventArgs e)
        {
            RoomsOverviewControl page =
                new RoomsOverviewControl();

            ClearMainArea();

            page.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;

            pnlNotificationsMenu.Visible = false;
        }


        // ==========================================
        // SECURITY PAGE
        // ==========================================

        private void btnsecurity_Click(
            object sender,
            EventArgs e)
        {
            SecurityUserControl page = new SecurityUserControl();

            ClearMainArea();

            page.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;

            pnlNotificationsMenu.Visible = false;
        }


        // ==========================================
        // DEVICES PAGE
        // ==========================================

        private void btnDevices_Click(
            object sender,
            EventArgs e)
        {
            DevicesControl page =
                new DevicesControl();

            ClearMainArea();

            page.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;

            pnlNotificationsMenu.Visible = false;
        }


        // ==========================================
        // ENERGY PAGE
        // ==========================================

        private void btnenergy_Click(
            object sender,
            EventArgs e)
        {
            SmartHome.Energycontrol page =
                new SmartHome.Energycontrol();

            ClearMainArea();

            page.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;

            pnlNotificationsMenu.Visible = false;
        }


        // ==========================================
        // HOME PAGE
        // ==========================================

        private void btnHome_Click(
            object sender,
            EventArgs e)
        {
            Smarthome_.net9.dashboard page =
                new Smarthome_.net9.dashboard();

            ClearMainArea();

            page.Dock = DockStyle.Fill;

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;

            pnlNotificationsMenu.Visible = false;
        }


        // ==========================================
        // LIGHTING PAGE
        // ==========================================

        private void btnlight_Click(
            object sender,
            EventArgs e)
        {
            LightingDashboardUserControl page =
                new LightingDashboardUserControl();

            ClearMainArea();

            page.Dock = DockStyle.Top;

            page.Height = 1450;

            pnlMainArea.Controls.Add(page);

            pnlProfileMenu.Visible = false;

            pnlNotificationsMenu.Visible = false;
        }
        // ==========================================
        // TCP NETWORK CLIENT INTEGRATION
        // ==========================================
        private NetworkConnectionForm? networkConnectionForm;
        private ToolTip? networkStatusToolTip;
        private SecurityAlarmPopup? globalAlertPopup;

        private async Task InitializeNetworkConnectionAsync()
        {
            SecurityNetworkingService.Instance.Initialize();

            NetworkManager.Instance.ConnectionStatusChanged -= OnNetworkStatusChanged;
            NetworkManager.Instance.ConnectionStatusChanged += OnNetworkStatusChanged;

            SecurityNetworkingService.Instance.SecurityAlertReceived -= OnNetworkSecurityAlertReceived;
            SecurityNetworkingService.Instance.SecurityAlertReceived += OnNetworkSecurityAlertReceived;

            SecurityNetworkingService.Instance.BroadcastReceived -= OnNetworkBroadcastReceived;
            SecurityNetworkingService.Instance.BroadcastReceived += OnNetworkBroadcastReceived;

            SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnNetworkDeviceUpdateReceived;
            SecurityNetworkingService.Instance.DeviceUpdateReceived += OnNetworkDeviceUpdateReceived;

            SecurityNetworkingService.Instance.ConnectionErrorOccurred -= OnNetworkConnectionErrorOccurred;
            SecurityNetworkingService.Instance.ConnectionErrorOccurred += OnNetworkConnectionErrorOccurred;

            networkStatusToolTip ??= new ToolTip();

            lblConnection.Cursor = Cursors.Hand;
            lblConnection.Click -= LblConnection_Click;
            lblConnection.Click += LblConnection_Click;

            UpdateConnectionLabel(NetworkManager.Instance.IsConnected);

            if (!UserSession.IsLoggedIn || NetworkManager.Instance.IsConnected)
                return;

            try
            {
                await NetworkManager.Instance.ConnectAsync("127.0.0.1", 5000);
            }
            catch (Exception ex)
            {
                // Keep UI responsive even if the server is currently offline
                System.Diagnostics.Debug.WriteLine($"Initial TCP connection skipped: {ex.Message}");
                SecurityNetworkingService.Instance.ReportConnectionError(
                    "Initial Connection",
                    $"Server unreachable ({ex.Message}). Running in local database mode.");
                UpdateConnectionLabel(false);
            }
        }

        private void LblConnection_Click(object? sender, EventArgs e)
        {
            if (networkConnectionForm == null || networkConnectionForm.IsDisposed)
            {
                networkConnectionForm = new NetworkConnectionForm();
                networkConnectionForm.Show(this);
            }
            else
            {
                if (networkConnectionForm.WindowState == FormWindowState.Minimized)
                    networkConnectionForm.WindowState = FormWindowState.Normal;
                networkConnectionForm.BringToFront();
            }
        }

        private void OnNetworkStatusChanged(bool isConnected, string statusText)
        {
            UiThreadHelper.RunSafe(this, () => UpdateConnectionLabel(isConnected));
        }

        private void OnNetworkSecurityAlertReceived(SecurityAlertPayload alert)
        {
            RefreshNotificationsUiSafe();

            bool isCritical = alert.Severity.Equals("Critical", StringComparison.OrdinalIgnoreCase) ||
                alert.EventType.Equals("AlarmTriggered", StringComparison.OrdinalIgnoreCase);

            if (!isCritical)
                return;

            UiThreadHelper.RunSafe(this, () =>
            {
                // SecurityUserControl shows its own alarm popup when currently active.
                if (pnlMainArea.Controls.Cast<Control>().FirstOrDefault() is SecurityUserControl)
                    return;

                string details = string.IsNullOrWhiteSpace(alert.ZoneName)
                    ? alert.Message
                    : $"{alert.ZoneName}: {alert.Message}";

                globalAlertPopup?.Close();
                globalAlertPopup = new SecurityAlarmPopup(alert.Title, details, alert.EffectiveTimestamp);
                globalAlertPopup.StartPosition = FormStartPosition.Manual;
                globalAlertPopup.Location = new Point(
                    Location.X + Math.Max(0, (Width - globalAlertPopup.Width) / 2),
                    Location.Y + Math.Max(0, (Height - globalAlertPopup.Height) / 2));
                globalAlertPopup.Show(this);
            });
        }

        private void OnNetworkBroadcastReceived(BroadcastMessagePayload broadcast)
        {
            RefreshNotificationsUiSafe();
        }

        private void OnNetworkDeviceUpdateReceived(DeviceUpdatePayload update)
        {
            RefreshNotificationsUiSafe();
        }

        private void OnNetworkConnectionErrorOccurred(NetworkErrorInfo error)
        {
            UiThreadHelper.RunSafe(this, () =>
            {
                if (lblConnection.IsDisposed || networkStatusToolTip == null)
                    return;

                networkStatusToolTip.SetToolTip(
                    lblConnection,
                    $"Click to manage connection · {error.Context}: {error.Message}");
            });
        }

        private void UpdateConnectionLabel(bool isConnected)
        {
            if (IsDisposed || lblConnection.IsDisposed)
                return;

            lblConnection.Text = isConnected ? "● Connected" : "● Disconnected";
            lblConnection.ForeColor = isConnected
                ? Color.FromArgb(49, 227, 128)
                : Color.FromArgb(235, 87, 87);

            if (networkStatusToolTip != null)
            {
                string? lastError = SecurityNetworkingService.Instance.LastConnectionError;
                string tip = isConnected
                    ? $"Connected to {NetworkManager.Instance.Client.CurrentServerIP}:{NetworkManager.Instance.Client.CurrentPort} · Click to open Network Connection"
                    : string.IsNullOrWhiteSpace(lastError)
                        ? "Disconnected · Click to connect to Smart Home Server"
                        : $"Disconnected ({lastError}) · Click to reconnect";
                networkStatusToolTip.SetToolTip(lblConnection, tip);
            }
        }

        private void DetachNetworkEventHandlers()
        {
            NetworkManager.Instance.ConnectionStatusChanged -= OnNetworkStatusChanged;
            SecurityNetworkingService.Instance.SecurityAlertReceived -= OnNetworkSecurityAlertReceived;
            SecurityNetworkingService.Instance.BroadcastReceived -= OnNetworkBroadcastReceived;
            SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnNetworkDeviceUpdateReceived;
            SecurityNetworkingService.Instance.ConnectionErrorOccurred -= OnNetworkConnectionErrorOccurred;
        }

        private async Task ShutdownNetworkAsync()
        {
            DetachNetworkEventHandlers();
            SecurityNetworkingService.Instance.Shutdown();
            await NetworkManager.Instance.DisconnectAsync();
        }
    }
}
