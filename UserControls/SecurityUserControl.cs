using System.ComponentModel;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.SmartHomeSecurity;

namespace WinFormsApp2.UserControls
{
    public partial class SecurityUserControl : UserControl
    {
        private static readonly Color Good = Color.FromArgb(111, 227, 160);
        private static readonly Color Warning = Color.FromArgb(255, 167, 38);
        private static readonly Color Danger = Color.FromArgb(255, 107, 107);
        private static readonly Color Muted = Color.FromArgb(169, 166, 201);
        private static readonly Color Tile = Color.FromArgb(40, 36, 86);
        private readonly SqlSecurityRepository repository = new();
        private readonly DataGridView historyGrid = new BufferedHistoryGrid();
        private readonly Panel historyCard = new();
        private readonly Label historyTitle = new();
        private readonly Button sendAlertButton = new();
        private readonly Button cameraList = new();
        private readonly FlowLayoutPanel zonePager = new();
        private readonly Label pageNumber = new();
        private readonly Button previous = new();
        private readonly Button next = new();
        private readonly ToolTip tips = new();
        private ContextMenuStrip? cameraMenu;
        private SecuritySnapshot? snapshot;
        private SecurityAlarmPopup? alarmPopup;
        private int? shownAlarm;
        private int pageIndex;
        private bool updating;
        private bool wasHosted;
        private CancellationTokenSource? diagnosticRun;
        private bool refreshing;
        private bool refreshPending;
        private bool reportPending;
        private bool arranging;
        private int sessionUserId;
        private string? lastNetworkNotice;
        private bool networkSubscribed;

        public SecurityUserControl()
        {
            InitializeComponent();
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime)
                return;

            AutoScroll = true;
            DoubleBuffered = true;
            lblSubtitle.Text = "Monitor home security · Door and motion controls simulate events";
            lblSubtitle.AutoEllipsis = true;
            tmrUi.Interval = 5000;
            tmrAuto.Interval = 15000;
            lblStatAlarm.Height = 32;
            lblAlarmState.Height = 60;
            lblAlarmState.AutoEllipsis = false;
            lblStatAlarm.AutoEllipsis = false;
            lbldaily.Text = "Total Events Today\r\n\r\nSecurity Alerts\r\n\r\nSystem Health\r\n\r\nOverall System Security";
            pnlsys.Controls.Add(new Label
            {
                AutoSize = true,
                Location = new Point(lblsecurity.Right + 12, lblsecurity.Top + 7),
                ForeColor = Muted,
                Font = lbl66.Font,
                Text = "Diagnostics are simulated"
            });
            BuildHistory();
            BuildZonePager();
            ConfigureZoneActions();
            btnArm.Enabled = btnDisarm.Enabled = chkAutoSim.Enabled = btnsystem.Enabled = cameraList.Enabled = false;
            SubscribeSecurityNetworking();
            UpdateNetworkSubtitle();
            RenderAlarm();
            RenderZones();
            RenderHealth();
            RenderHistory(null);
            SizeChanged += (_, _) => ArrangeContent();
            VisibleChanged += (_, _) =>
            {
                UpdateTimers();
                if (CanUpdate)
                {
                    ArrangeContent();
                    if (snapshot is null && !refreshing)
                        RefreshSecurity(reportErrors: false);
                }
                if (!Visible)
                {
                    alarmPopup?.Close();
                    cameraMenu?.Close();
                }
            };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
                return;
            sessionUserId = UserSession.UserID;
            RefreshSecurity(reportErrors: true);
            UpdateTimers();
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
                return;
            if (Parent is not null)
                wasHosted = true;
            else if (wasHosted && !IsDisposed && !Disposing)
                Dispose();
        }

        private void SubscribeSecurityNetworking()
        {
            if (networkSubscribed)
                return;

            SecurityNetworkingService.Instance.Initialize();
            SecurityNetworkingService.Instance.SecurityAlertReceived += OnNetworkSecurityAlertReceived;
            SecurityNetworkingService.Instance.DeviceUpdateReceived += OnNetworkCameraUpdate;
            SecurityNetworkingService.Instance.ConnectionStatusChanged += OnNetworkConnectionStatusChanged;
            SecurityNetworkingService.Instance.ConnectionErrorOccurred += OnNetworkConnectionErrorOccurred;
            networkSubscribed = true;
        }

        private void DetachSecurityEvents()
        {
            if (networkSubscribed)
            {
                SecurityNetworkingService.Instance.SecurityAlertReceived -= OnNetworkSecurityAlertReceived;
            SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnNetworkCameraUpdate;
                SecurityNetworkingService.Instance.ConnectionStatusChanged -= OnNetworkConnectionStatusChanged;
                SecurityNetworkingService.Instance.ConnectionErrorOccurred -= OnNetworkConnectionErrorOccurred;
                networkSubscribed = false;
            }
            tmrAuto.Stop();
            tmrUi.Stop();
            diagnosticRun?.Cancel();
            alarmPopup?.Dispose();
            cameraMenu?.Dispose();
            tips.Dispose();
        }

        private void BuildHistory()
        {
            historyCard.BackColor = zoneLiving.BackColor;
            historyCard.Bounds = new Rectangle(panel1.Left, panel1.Bottom + 16, panel1.Width, 288);
            historyTitle.Bounds = new Rectangle(16, 12, Math.Max(200, historyCard.Width - 266), 28);
            historyTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            historyTitle.AutoEllipsis = true;
            historyTitle.ForeColor = Color.White;
            historyTitle.Font = lblAlarmCaption.Font;
            historyTitle.Text = "Security event history";
            ConfigureButton(sendAlertButton, "Send Alert", 112);
            sendAlertButton.Location = new Point(historyCard.Width - 246, 10);
            sendAlertButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            sendAlertButton.Click += SendManualAlert_Click;
            ConfigureButton(cameraList, "Cameras", 108);
            cameraList.Location = new Point(historyCard.Width - 124, 10);
            cameraList.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cameraList.Click += (_, _) => OpenCameraMenu(cameraList, snapshot?.Cameras ?? []);

            historyGrid.Bounds = new Rectangle(16, 50, historyCard.Width - 32, 221);
            historyGrid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            historyGrid.BackgroundColor = zoneLiving.BackColor;
            historyGrid.GridColor = Tile;
            historyGrid.BorderStyle = BorderStyle.None;
            historyGrid.EnableHeadersVisualStyles = false;
            historyGrid.ReadOnly = true;
            historyGrid.AllowUserToAddRows = false;
            historyGrid.AllowUserToDeleteRows = false;
            historyGrid.RowHeadersVisible = false;
            historyGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            historyGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            historyGrid.DefaultCellStyle.BackColor = zoneLiving.BackColor;
            historyGrid.DefaultCellStyle.ForeColor = Color.White;
            historyGrid.DefaultCellStyle.SelectionBackColor = Tile;
            historyGrid.ColumnHeadersDefaultCellStyle.BackColor = Tile;
            historyGrid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            col1.FillWeight = 100;
            col2.FillWeight = 200;
            col3.FillWeight = 90;
            col4.FillWeight = 65;
            historyGrid.Columns.AddRange(col1, col2, col3, col4, new DataGridViewTextBoxColumn
            {
                Name = "colSource", HeaderText = "Source", FillWeight = 80
            });
            tips.SetToolTip(sendAlertButton, "Send a security alert to the Smart Home Server using the shared TCP client.");
            tips.SetToolTip(cameraList, "View and control all your cameras, including cameras without a security zone.");
            historyCard.Controls.AddRange([historyTitle, sendAlertButton, cameraList, historyGrid]);
            Controls.Add(historyCard);
        }

        private void BuildZonePager()
        {
            zonePager.Location = new Point(cardStatEvents.Right + 14, cardStatEvents.Top + 15);
            zonePager.AutoSize = true;
            zonePager.WrapContents = false;
            zonePager.Visible = false;
            ConfigureButton(previous, "Previous", 84);
            ConfigureButton(next, "Next", 66);
            pageNumber.AutoSize = true;
            pageNumber.Padding = new Padding(4, 7, 4, 0);
            pageNumber.ForeColor = Color.White;
            previous.Click += (_, _) => { pageIndex--; RenderZones(); ArrangeContent(); };
            next.Click += (_, _) => { pageIndex++; RenderZones(); ArrangeContent(); };
            zonePager.Controls.AddRange([previous, pageNumber, next]);
            Controls.Add(zonePager);
        }

        private Panel[] ZoneCards => [zoneLiving, zoneBedroom, zoneKitchen, zoneBathroom, zoneGarage];

        private void ArrangeContent()
        {
            if (arranging || !Visible || historyCard.Parent is null || IsDisposed)
                return;

            arranging = true;
            SuspendLayout();
            try
            {
                Point scroll = AutoScrollPosition;
                const int margin = 24;
                const int gap = 16;
                const int zoneWidth = 371;
                int width = Math.Max(panel1.Width + 2 * margin, ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
                int top = width >= 1210 ? 104 : 178;
                int statLeft = width >= 1210 ? 560 : margin;
                int statTop = width >= 1210 ? 12 : 94;
                cardStatAlarm.Location = new Point(statLeft + scroll.X, statTop + scroll.Y);
                cardStatZones.Location = new Point(statLeft + 142 + scroll.X, statTop + scroll.Y);
                cardStatEvents.Location = new Point(statLeft + 284 + scroll.X, statTop + scroll.Y);
                zonePager.Location = new Point(statLeft + 432 + scroll.X, statTop + 15 + scroll.Y);

                int columns = Math.Max(1, (width - 2 * margin + gap) / (zoneWidth + gap));
                var cards = ZoneCards.Where(card => card.Visible).ToArray();
                for (int i = 0; i < cards.Length; i++)
                    cards[i].Location = new Point(margin + i % columns * (zoneWidth + gap) + scroll.X,
                        top + i / columns * (326 + gap) + scroll.Y);

                int systemTop = top + (cards.Length + columns - 1) / columns * (326 + gap);
                cardAlarm.Location = new Point(margin + scroll.X, systemTop + scroll.Y);
                bool adjacent = width >= 2 * margin + cardAlarm.Width + gap + pnlsys.Width;
                pnlsys.Location = adjacent
                    ? new Point(cardAlarm.Right + gap, systemTop + scroll.Y)
                    : new Point(margin + scroll.X, cardAlarm.Bottom + gap);
                panel1.Location = new Point(margin + scroll.X, Math.Max(cardAlarm.Bottom, pnlsys.Bottom) + gap);
                historyCard.SetBounds(panel1.Left, panel1.Bottom + gap, width - 2 * margin, 288);
                AutoScrollMinSize = new Size(width, historyCard.Bottom - scroll.Y + margin);
                if (alarmPopup is { Visible: true })
                    CenterAlarm(alarmPopup);
            }
            finally
            {
                ResumeLayout(true);
                arranging = false;
            }
        }

        private static void ConfigureButton(Button button, string text, int width)
        {
            button.Text = text;
            button.Size = new Size(width, 33);
            button.BackColor = Tile;
            button.ForeColor = Color.White;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.UseVisualStyleBackColor = false;
        }

        private void ConfigureZoneActions()
        {
            foreach (var card in ZoneCards)
            {
                var actions = card.Controls.OfType<Button>().OrderBy(button => button.Left).ToArray();
                for (int i = 0; i < actions.Length; i++)
                {
                    var button = actions[i];
                    button.SetBounds(13 + i * 86, 252, 81, 56);
                    button.Padding = Padding.Empty;
                    button.TextAlign = ContentAlignment.MiddleCenter;
                    if (button.Name.EndsWith("Reset", StringComparison.Ordinal))
                        button.Text = "Reset";
                }
            }
        }

        private void btnArm_Click(object? sender, EventArgs e)
        {
            if (Execute(() => repository.SetArmed(true)))
            {
                _ = PublishSecurityAlertAsync(new SecurityAlertPayload(
                    Title: "Security System Armed",
                    Message: "Security alarm system has been armed.",
                    Severity: "Info",
                    EventType: "AlarmArmed",
                    Action: "ARM",
                    Status: "Armed"));
            }
        }

        private void btnDisarm_Click(object? sender, EventArgs e)
        {
            tmrAuto.Stop();
            if (Execute(() => repository.SetArmed(false)))
            {
                _ = PublishSecurityAlertAsync(new SecurityAlertPayload(
                    Title: "Security System Disarmed",
                    Message: "Security alarm system has been disarmed.",
                    Severity: "Info",
                    EventType: "AlarmDisarmed",
                    Action: "DISARM",
                    Status: "Disarmed"));
            }
        }

        private void chkAutoSim_CheckedChanged(object? sender, EventArgs e)
        {
            if (!updating && !DesignMode && LicenseManager.UsageMode != LicenseUsageMode.Designtime)
            {
                if (!chkAutoSim.Checked)
                    tmrAuto.Stop();
                Execute(() => repository.SetAutoSimulation(chkAutoSim.Checked));
            }
        }

        private void btnMotion_Click(object? sender, EventArgs e)
        {
            if (sender is Button { Tag: SecurityZone zone })
            {
                bool wasArmed = snapshot?.Alarm.State == AlarmState.Armed;
                if (Execute(() => repository.SimulateMotion(zone.Id)))
                {
                    _ = PublishSecurityAlertAsync(new SecurityAlertPayload(
                        Title: wasArmed ? $"Security Alarm Triggered — {zone.Name}" : $"Motion Detected — {zone.Name}",
                        Message: wasArmed
                            ? $"Alarm triggered by motion detected in {zone.Name}."
                            : $"Motion detected in {zone.Name}.",
                        Severity: wasArmed ? "Critical" : "Warning",
                        EventType: wasArmed ? "AlarmTriggered" : "Motion",
                        Action: "MOTION_DETECTED",
                        ZoneId: zone.Id,
                        ZoneName: zone.Name,
                        Status: wasArmed ? "Triggered" : "Motion"));
                }
            }
        }

        private void btnDoor_Click(object? sender, EventArgs e)
        {
            if (sender is Button { Tag: SecurityZone zone })
            {
                bool opening = zone.Door != "Open";
                bool wasArmed = snapshot?.Alarm.State == AlarmState.Armed;
                if (Execute(() => repository.SimulateDoor(zone.Id, opening)))
                {
                    bool triggersAlarm = opening && wasArmed;
                    _ = PublishSecurityAlertAsync(new SecurityAlertPayload(
                        Title: triggersAlarm
                            ? $"Security Alarm Triggered — {zone.Name}"
                            : opening ? $"Door Opened — {zone.Name}" : $"Door Closed — {zone.Name}",
                        Message: triggersAlarm
                            ? $"Alarm triggered because a door opened in {zone.Name}."
                            : opening ? $"Door opened in {zone.Name}." : $"Door closed in {zone.Name}.",
                        Severity: triggersAlarm ? "Critical" : opening ? "Warning" : "Info",
                        EventType: triggersAlarm ? "AlarmTriggered" : "Door",
                        Action: opening ? "DOOR_OPENED" : "DOOR_CLOSED",
                        ZoneId: zone.Id,
                        ZoneName: zone.Name,
                        Status: triggersAlarm ? "Triggered" : opening ? "Open" : "Closed"));
                }
            }
        }

        private void btnCamera_Click(object? sender, EventArgs e)
        {
            if (sender is not Button { Tag: SecurityZone zone } button || snapshot is null)
                return;
            var cameras = snapshot.Cameras.Where(camera => camera.ZoneId == zone.Id).ToArray();
            OpenCameraMenu(button, cameras);
        }

        private bool cameraCommandPending;

        private void OpenCameraMenu(Button button, IReadOnlyList<SecurityCamera> cameras)
        {
            cameraMenu?.Dispose();
            var menu = new ContextMenuStrip { BackColor = Tile, ForeColor = Color.White, ShowImageMargin = false };
            cameraMenu = menu;
            foreach (var camera in cameras.OrderBy(item => item.Room).ThenBy(item => item.Name))
            {
                string status = !camera.IsOnline ? "Offline" : camera.IsOn ? "On" : "Off";
                string action = !camera.IsOnline ? "" : camera.IsOn ? " · Turn off" : " · Turn on";
                var item = new ToolStripMenuItem($"{camera.Room} / {camera.Name} · {status}{action}")
                {
                    Enabled = camera.IsOnline,
                    ForeColor = Color.White
                };
                item.Click += async (_, _) =>
                {
                    var latest = snapshot?.Cameras.FirstOrDefault(item => item.Id == camera.Id);
                    if (latest?.IsOnline != true || cameraCommandPending)
                        return;

                    cameraCommandPending = true;
                    try
                    {
                        bool nextOn = !latest.IsOn;
                        if (DeviceNetworkSync.UseServer)
                        {
                            await DeviceNetworkSync.SetPowerAsync(latest.Id, nextOn);
                            lastNetworkNotice = "Camera power confirmed by server.";
                        }
                        else if (Execute(() => repository.SetCameraPower(latest.Id, nextOn)))
                        {
                            lastNetworkNotice = "Camera power saved locally.";
                        }
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
                    {
                        lastNetworkNotice = ex.Message;
                    }
                    finally
                    {
                        cameraCommandPending = false;
                        if (CanUpdate)
                        {
                            RefreshSecurity(reportErrors: false);
                            UpdateNetworkSubtitle();
                        }
                    }
                };
                menu.Items.Add(item);
            }
            if (cameras.Count == 0)
                menu.Items.Add(new ToolStripMenuItem("No cameras") { Enabled = false });
            ThemeManager.StyleMenu(menu);
            menu.Show(button, new Point(0, button.Height));
        }

        private void btnReset_Click(object? sender, EventArgs e)
        {
            if (sender is Button { Tag: SecurityZone zone })
            {
                if (Execute(() => repository.ResetZone(zone.Id)))
                {
                    _ = PublishSecurityAlertAsync(new SecurityAlertPayload(
                        Title: $"Zone Reset — {zone.Name}",
                        Message: $"Security zone {zone.Name} was reset and secured.",
                        Severity: "Info",
                        EventType: "Reset",
                        Action: "RESET_ZONE",
                        ZoneId: zone.Id,
                        ZoneName: zone.Name,
                        Status: "Secure"));
                }
            }
        }

        private void tmrAuto_Tick(object? sender, EventArgs e)
        {
            if (refreshing || !CanUpdate || !tmrAuto.Enabled ||
                snapshot is not { Alarm: { AutoSimulate: true, State: AlarmState.Armed } } current || current.Zones.Count == 0)
                return;
            var zone = current.Zones[Random.Shared.Next(current.Zones.Count)];
            bool motion = Random.Shared.Next(2) == 0;
            bool opening = zone.Door != "Open";
            if (Execute(() => repository.SimulateAutomatically(zone.Id, motion, opening), reportErrors: false))
            {
                bool triggersAlarm = motion || opening;
                _ = PublishSecurityAlertAsync(new SecurityAlertPayload(
                    Title: triggersAlarm
                        ? $"Security Alarm Triggered — {zone.Name}"
                        : $"Door Closed — {zone.Name}",
                    Message: motion
                        ? $"Automated security simulation detected motion in {zone.Name}."
                        : opening
                            ? $"Automated security simulation detected door opened in {zone.Name}."
                            : $"Automated security simulation closed door in {zone.Name}.",
                    Severity: triggersAlarm ? "Critical" : "Info",
                    EventType: triggersAlarm ? "AlarmTriggered" : "Door",
                    Action: motion ? "MOTION_DETECTED" : opening ? "DOOR_OPENED" : "DOOR_CLOSED",
                    ZoneId: zone.Id,
                    ZoneName: zone.Name,
                    Status: triggersAlarm ? "Triggered" : "Closed"));
            }
        }

        private bool CanUpdate => Visible && !IsDisposed && !Disposing && Parent is not null &&
            sessionUserId > 0 && sessionUserId == UserSession.UserID;

        private void UpdateTimers()
        {
            tmrUi.Enabled = CanUpdate;
            tmrAuto.Enabled = CanUpdate && chkAutoSim.Checked &&
                snapshot is { Alarm: { AutoSimulate: true, State: AlarmState.Armed }, Zones.Count: > 0 };
        }

        private void tmrUi_Tick(object? sender, EventArgs e)
        {
            if (!CanUpdate)
                UpdateTimers();
            else if (!refreshing)
                RefreshSecurity(reportErrors: false);
        }

        private bool Execute(Action action, bool reportErrors = true)
        {
            if (snapshot is null || !CanUpdate)
                return false;
            bool succeeded = false;
            try
            {
                action();
                succeeded = true;
            }
            catch (SqlException ex)
            {
                ReportError(ex, reportErrors);
            }
            RefreshSecurity(reportErrors);
            return succeeded;
        }

        private async void SendManualAlert_Click(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing)
                return;

            var activeZone = snapshot?.Zones.FirstOrDefault(z => !z.IsSecure || z.Door is "Open" or "Unlocked")
                ?? snapshot?.Zones.FirstOrDefault();

            AlarmState state = snapshot?.Alarm.State ?? AlarmState.Disarmed;
            string zoneLabel = activeZone?.Name ?? "System";
            string severity = state == AlarmState.Triggered ? "Critical" : "Warning";
            string alertMessage = state == AlarmState.Triggered
                ? $"Security alarm triggered in {zoneLabel}."
                : $"Manual security alert issued for {zoneLabel} (Alarm: {state}).";

            sendAlertButton.Enabled = false;
            try
            {
                NetworkSendResult result = await PublishSecurityAlertAsync(new SecurityAlertPayload(
                    Title: $"Security Alert — {zoneLabel}",
                    Message: alertMessage,
                    Severity: severity,
                    EventType: state == AlarmState.Triggered ? "AlarmTriggered" : "SecurityAlert",
                    Action: "MANUAL_ALERT",
                    ZoneId: activeZone?.Id,
                    ZoneName: activeZone?.Name,
                    Status: state.ToString()));

                if (!IsDisposed && !Disposing && !result.Sent)
                {
                    MessageBox.Show(
                        this,
                        result.ErrorMessage ?? "Could not send security alert because the server is not connected.",
                        "Security Networking",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    sendAlertButton.Enabled = true;
            }
        }

        private async Task<NetworkSendResult> PublishSecurityAlertAsync(SecurityAlertPayload alert)
        {
            NetworkSendResult result = await SecurityNetworkingService.Instance.SendSecurityAlertAsync(alert);
            if (result.Sent && CanUpdate)
                RefreshSecurity(reportErrors: false);
            UiThreadHelper.RunSafe(this, () =>
            {
                lastNetworkNotice = result.Sent
                    ? $"Server confirmed alert at {DateTime.Now:HH:mm:ss}"
                    : (alert.Action == "MANUAL_ALERT" ? "" : "Saved locally. ") + (result.ErrorMessage ?? "Server disconnected");
                UpdateNetworkSubtitle();
            });
            return result;
        }

        private void OnNetworkCameraUpdate(DeviceUpdatePayload update)
        {
            UiThreadHelper.RunSafe(this, () =>
            {
                if (CanUpdate && snapshot?.Cameras.Any(camera => camera.Id == update.DeviceId) == true)
                    RefreshSecurity(reportErrors: false);
            });
        }

        private void OnNetworkSecurityAlertReceived(SecurityAlertPayload alert)
        {
            UiThreadHelper.RunSafe(this, () =>
            {
                lastNetworkNotice = $"Received: {alert.Title}";
                UpdateNetworkSubtitle();

                if (!CanUpdate)
                    return;

                RefreshSecurity(reportErrors: false);

                bool isCritical = alert.Severity.Equals("Critical", StringComparison.OrdinalIgnoreCase) ||
                    alert.EventType.Equals("AlarmTriggered", StringComparison.OrdinalIgnoreCase);

                if (isCritical)
                {
                    string details = string.IsNullOrWhiteSpace(alert.ZoneName)
                        ? alert.Message
                        : $"{alert.ZoneName}: {alert.Message}";
                    alarmPopup?.Close();
                    alarmPopup = new SecurityAlarmPopup(alert.Title, details, alert.EffectiveTimestamp);
                    CenterAlarm(alarmPopup);
                    alarmPopup.Show(FindForm());
                }
            });
        }

        private void OnNetworkConnectionStatusChanged(bool isConnected, string statusText)
        {
            UiThreadHelper.RunSafe(this, () =>
            {
                if (isConnected)
                    lastNetworkNotice = null;
                UpdateNetworkSubtitle();
            });
        }

        private void OnNetworkConnectionErrorOccurred(NetworkErrorInfo error)
        {
            UiThreadHelper.RunSafe(this, () =>
            {
                lastNetworkNotice = $"{error.Context}: {error.Message}";
                UpdateNetworkSubtitle();
            });
        }

        private void UpdateNetworkSubtitle()
        {
            if (IsDisposed || Disposing)
                return;

            bool connected = SecurityNetworkingService.Instance.IsConnected;
            string? error = SecurityNetworkingService.Instance.LastConnectionError;
            string statusPart = connected ? "Live server connected" : "Server offline (Local DB)";

            SetText(lblSubtitle, $"Monitor home security · {statusPart}");

            string fullTip = connected
                ? string.IsNullOrWhiteSpace(lastNetworkNotice)
                    ? "Connected to Smart Home Server for real-time security alerts."
                    : $"Connected · {lastNetworkNotice}"
                : string.IsNullOrWhiteSpace(error)
                    ? "Not connected to Smart Home Server. Local database features remain active."
                    : $"Server offline · {error}";

            if (tips.GetToolTip(lblSubtitle) != fullTip)
                tips.SetToolTip(lblSubtitle, fullTip);
        }

        private void RefreshSecurity(bool reportErrors)
        {
            if (!CanUpdate)
                return;
            if (refreshing)
            {
                refreshPending = true;
                reportPending |= reportErrors;
                return;
            }

            refreshing = true;
            _ = LoadSnapshotAsync(sessionUserId, reportErrors);
        }

        private async Task LoadSnapshotAsync(int userId, bool reportErrors)
        {
            SecuritySnapshot? next = null;
            SqlException? failure = null;
            try
            {
                next = await Task.Run(() => repository.LoadForUser(userId)).ConfigureAwait(false);
            }
            catch (SqlException ex)
            {
                failure = ex;
            }

            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            try
            {
                await InvokeAsync(() =>
                {
                    refreshing = false;
                    bool pending = refreshPending;
                    bool reportNext = reportPending;
                    refreshPending = reportPending = false;
                    if (!CanUpdate)
                        return;

                    if (pending)
                        RefreshSecurity(reportNext || reportErrors);
                    else if (failure is not null)
                        ReportError(failure, reportErrors);
                    else if (next is not null)
                        ApplySnapshot(next);
                }).ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (IsDisposed || Disposing || !IsHandleCreated)
            {
            }
        }

        private void ApplySnapshot(SecuritySnapshot current)
        {
            var old = snapshot;
            snapshot = current;
            updating = true;
            try
            {
                btnArm.Enabled = current?.Alarm.State == AlarmState.Disarmed;
                btnDisarm.Enabled = current is not null && current.Alarm.State != AlarmState.Disarmed;
                chkAutoSim.Enabled = current is not null;
                chkAutoSim.Checked = current?.Alarm.AutoSimulate == true;
                cameraList.Enabled = current?.Cameras.Count > 0;
                btnsystem.Enabled = current is not null && diagnosticRun is null;
            }
            finally
            {
                updating = false;
            }

            UpdateTimers();
            RenderAlarm();
            RenderZones();
            if (old is null || old.Health != current.Health || old.TodayEvents != current.TodayEvents ||
                old.TodayAlerts != current.TodayAlerts)
                RenderHealth();
            RenderHistory(old);
            if (old is null || old.Zones.Count != current.Zones.Count)
                ArrangeContent();
        }

        private void RenderAlarm()
        {
            AlarmState? state = snapshot?.Alarm.State;
            Color color = state switch { AlarmState.Disarmed => Good, AlarmState.Armed => Warning,
                AlarmState.Triggered => Danger, _ => Muted };
            string status = state?.ToString() ?? "Unavailable";
            SetText(lblAlarmState, status);
            SetText(lblStatAlarm, status);
            lblAlarmState.ForeColor = lblStatAlarm.ForeColor = color;
            SetText(lblAlarmHint, state switch
            {
                AlarmState.Armed => "Monitoring. Motion or an open door can trigger the alarm.",
                AlarmState.Triggered => "Alarm triggered. Press Disarm to clear it.",
                AlarmState.Disarmed => "System is not monitoring. Press Arm to start.",
                _ => UserSession.IsLoggedIn ? "Security data is unavailable." : "Sign in to view security status."
            });

            if (state != AlarmState.Triggered)
            {
                shownAlarm = null;
                alarmPopup?.Close();
                return;
            }
            var alarm = snapshot?.History.FirstOrDefault(item => item.Type == "AlarmTriggered");
            if (alarm is null || shownAlarm == alarm.Id)
                return;

            shownAlarm = alarm.Id;
            alarmPopup?.Close();
            alarmPopup = new SecurityAlarmPopup(alarm.Zone, alarm.Time, alarm.Simulated);
            CenterAlarm(alarmPopup);
            alarmPopup.Show(FindForm());
        }

        private void CenterAlarm(SecurityAlarmPopup popup)
        {
            var viewport = RectangleToScreen(ClientRectangle);
            popup.StartPosition = FormStartPosition.Manual;
            popup.Location = new Point(viewport.Left + Math.Max(0, (viewport.Width - popup.Width) / 2),
                viewport.Top + Math.Max(0, (viewport.Height - popup.Height) / 2));
        }

        private void RenderZones()
        {
            Panel[] cards = ZoneCards;
            Label[] names = [lblLivingName, lblBedroomName, lblKitchenName, lblBathroomName, lblGarageName];
            Label[] descriptions = [lblLivingSubtitle, lblBedroomSubtitle, lblKitchenSubtitle, lblBathroomSubtitle, lblGarageSubtitle];
            Label[] statuses = [lblLivingStatus, lblBedroomStatus, lblKitchenStatus, lblBathroomStatus, lblGarageStatus];
            Label[] online = [lblLivingOnline, lblBedroomOnline, lblKitchenOnline, lblBathroomOnline, lblGarageOnline];
            Label[] counts = [lblLivingCameras, lblBedroomCameras, lblKitchenCameras, lblBathroomCameras, lblGarageCameras];
            Label[] sensors = [lblLivingSensors, lblBedroomSensors, lblKitchenSensors, lblBathroomSensors, lblGarageSensors];
            Button[] motions = [btnLivingMotion, btnBedroomMotion, btnKitchenMotion, btnBathroomMotion, btnGarageMotion];
            Button[] doors = [btnLivingDoor, btnBedroomDoor, btnKitchenDoor, btnBathroomDoor, btnGarageDoor];
            Button[] cameras = [btnLivingCamera, btnBedroomCamera, btnKitchenCamera, btnBathroomCamera, btnGarageCamera];
            Button[] resets = [btnLivingReset, btnBedroomReset, btnKitchenReset, btnBathroomReset, btnGarageReset];
            var zones = snapshot?.Zones ?? [];
            int pages = (zones.Count + cards.Length - 1) / cards.Length;
            pageIndex = Math.Clamp(pageIndex, 0, Math.Max(0, pages - 1));
            zonePager.Visible = pages > 1;
            previous.Enabled = pageIndex > 0;
            next.Enabled = pageIndex + 1 < pages;
            pageNumber.Text = $"{pageIndex + 1} / {pages}";
            lblStatZones.Text = snapshot is null ? "—" : zones.Count.ToString();

            for (int i = 0; i < cards.Length; i++)
            {
                int index = pageIndex * cards.Length + i;
                SecurityZone? zone = index < zones.Count ? zones[index] : null;
                cards[i].Visible = zone is not null || (i == 0 && zones.Count == 0);
                if (!cards[i].Visible && Visible)
                    continue;
                SetText(names[i], zone?.Name ?? "No monitored zones");
                names[i].AutoEllipsis = true;
                SetText(descriptions[i], zone?.Description ?? "No zones are configured for this account.");
                descriptions[i].AutoEllipsis = true;
                if (tips.GetToolTip(names[i]) != names[i].Text)
                    tips.SetToolTip(names[i], names[i].Text);

                var zoneCameras = snapshot?.Cameras.Where(camera => camera.ZoneId == zone?.Id && zone is not null).ToArray() ?? [];
                bool moving = zone?.MotionTime is { } time && time >= DateTime.Now.AddSeconds(-6) && time <= DateTime.Now;
                string door = zone?.Door ?? "Unknown";
                bool alert = moving || door is "Open" or "Unlocked" || zone?.IsSecure == false;
                SetText(statuses[i], moving ? "Motion" : door == "Open" ? "Door open" :
                    door == "Unlocked" ? "Unlocked" : zone is null ? "Unavailable" : alert ? "Zone alert" : "Secure");
                statuses[i].ForeColor = alert ? Warning : zone is null ? Muted : Good;
                SetText(online[i], zone is null ? "—" : alert ? "● Alert" : "● Monitored");
                online[i].ForeColor = alert ? Danger : zone is null ? Muted : Good;
                SetText(counts[i], $"{zoneCameras.Length} cameras");
                SetText(sensors[i], zone is null ? "—" : "Simulated controls");
                motions[i].Tag = doors[i].Tag = cameras[i].Tag = resets[i].Tag = zone;
                motions[i].Enabled = doors[i].Enabled = resets[i].Enabled = zone is not null;
                SetText(motions[i], moving ? "Motion\nDetected" : "Simulate\nMotion");
                SetText(doors[i], $"Door\n{door}");
                int active = zoneCameras.Count(camera => camera.IsOn && camera.IsOnline);
                SetText(cameras[i], zoneCameras.Length > 1 ? $"Cameras\n{active} on" :
                    zoneCameras.Length == 0 ? "No\nCamera" : !zoneCameras[0].IsOnline ? "Camera\nOffline" :
                    active > 0 ? "Camera\nOn" : "Camera\nOff");
                cameras[i].Enabled = zoneCameras.Length > 0;
                motions[i].BackColor = moving ? Color.FromArgb(150, 92, 20) : Tile;
                doors[i].BackColor = door == "Open" ? Color.FromArgb(150, 92, 20) : Tile;
                cameras[i].BackColor = active > 0 ? Color.FromArgb(124, 77, 255) : Tile;
                if (tips.GetToolTip(doors[i]) is null or "")
                    tips.SetToolTip(doors[i], "Simulate opening or closing this door.");
                if (tips.GetToolTip(resets[i]) is null or "")
                    tips.SetToolTip(resets[i], "Simulate clearing this zone and closing its door.");
            }
        }

        private static void SetText(Control control, string value)
        {
            if (control.Text != value)
                control.Text = value;
        }

        private void RenderHistory(SecuritySnapshot? old)
        {
            int count = snapshot?.EventCount ?? 0;
            SetText(lblStatEvents, snapshot is null ? "—" : count.ToString());
            SetText(historyTitle, snapshot is null ? "Security event history unavailable" : count == 0 ?
                "Security event history · No events" : $"Security event history · Showing {snapshot.History.Count} of {count}");
            var records = snapshot?.History ?? [];
            if (old is not null && records.SequenceEqual(old.History))
                return;
            historyGrid.SuspendLayout();
            try
            {
                historyGrid.Rows.Clear();
                foreach (var item in records)
                {
                    string detail = item.Description.Length == 0 ? item.Type : item.Description;
                    bool userAction = item.Type is "AlarmArmed" or "AlarmDisarmed" ||
                        item.Type == "Camera" && item.Description.StartsWith("Camera turned ", StringComparison.Ordinal);
                    string source = item.Simulated ? "Simulated" : item.FromNetwork ? "Network" : userAction ? "User action" : "Unspecified";
                    int index = historyGrid.Rows.Add(item.Time.ToString("g"), detail, item.Zone, item.Severity, source);
                    historyGrid.Rows[index].Tag = item.Id;
                }
            }
            finally { historyGrid.ResumeLayout(); }
        }

        private void RenderHealth()
        {
            var health = snapshot?.Health;
            lbl66.Text = health is null ? "System integrity: no reading" : $"System integrity: {health.Integrity:0.##}%";
            lblpower.Text = health is null ? "Power reserve: no reading" : $"Power reserve: {health.Reserve:0.##}%";
            lblnet.Text = health is null ? "Network status: no reading" :
                $"Network: {SignalStatus(health.Signal)} ({health.Signal} dBm)";
            lblpower.Width = lblnet.Width = 265;
            int integrity = Math.Clamp((int)Math.Round(health?.Integrity ?? 0), 0, 100);
            SetHealthBar(progressBar2, integrity, Good);
            SetHealthBar(progressBar1, Math.Clamp((int)Math.Round(health?.Reserve ?? 0), 0, 100), Warning);
            SetHealthBar(progressBar3, health is null ? 0 : (int)Math.Clamp(((long)health.Signal + 100) * 100 / 70, 0, 100),
                Color.FromArgb(150, 125, 235));
            lbl58.Text = $"{snapshot?.TodayEvents.ToString() ?? "—"}\r\n\r\n" +
                $"{snapshot?.TodayAlerts.ToString() ?? "—"}\r\n\r\n" +
                (health is null ? "No reading" : $"{health.Integrity:0.##}% integrity");
            lbl95.Text = health is null ? "—" : $"{health.Integrity:0.##}%";
            panel4.SetBounds(0, 0, panel2.ClientSize.Width * integrity / 100, panel2.ClientSize.Height);
        }

        private static string SignalStatus(int signal) => signal >= -60 ? "Strong" :
            signal >= -75 ? "Fair" : "Weak";

        private static void SetHealthBar(ProgressBar bar, int value, Color color)
        {
            if (bar.Value == value && bar.ForeColor == color)
                return;
            bar.Value = value;
            bar.ForeColor = color;
            bar.Invalidate();
        }

        private async void btnsystem_Click(object sender, EventArgs e)
        {
            if (diagnosticRun is not null || snapshot is null || !UserSession.IsLoggedIn)
                return;

            int userId = UserSession.UserID;
            using var run = new CancellationTokenSource();
            diagnosticRun = run;
            btnsystem.Enabled = false;
            try
            {
                var result = await repository.RunDiagnosticsAsync(run.Token);
                if (result is null || run.IsCancellationRequested || IsDisposed || UserSession.UserID != userId)
                    return;

                var health = result.Health;
                if (snapshot is not null)
                    snapshot = snapshot with { Health = health };
                RenderHealth();

                string source = result.Created ? "Simulated diagnostic saved." :
                    "Showing the recently saved reading.";
                string report = $"{source}\nRecorded: {health.Time:g}\nSystem integrity: {health.Integrity:0.##}%\n" +
                    $"Power reserve: {health.Reserve:0.##}%\nNetwork: {SignalStatus(health.Signal)} ({health.Signal} dBm)\n" +
                    $"Firewall: {(health.Firewall ? "Active" : "Inactive")}";
                MessageBox.Show(this, report, "System Health Diagnostics", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (OperationCanceledException) when (run.IsCancellationRequested)
            {
            }
            catch (SqlException ex)
            {
                ReportError(ex, !run.IsCancellationRequested && !IsDisposed && UserSession.UserID == userId);
            }
            finally
            {
                diagnosticRun = null;
                if (!IsDisposed && !Disposing)
                    btnsystem.Enabled = snapshot is not null && UserSession.UserID == userId;
            }
        }

        private void ReportError(SqlException ex, bool show)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (show)
                MessageBox.Show(this, "The security operation could not be completed. Try again.",
                    "Security Center", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void panel1_Paint(object sender, PaintEventArgs e) { }
        private void panel6_Paint(object sender, PaintEventArgs e) { }

        private sealed class BufferedHistoryGrid : DataGridView
        {
            public BufferedHistoryGrid() => DoubleBuffered = true;
        }

        private sealed class HealthProgressBar : ProgressBar
        {
            public HealthProgressBar() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer, true);

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent?.BackColor ?? ThemeManager.Surface(Tile));
                using var track = new SolidBrush(ThemeManager.Surface(Tile));
                using var fill = new SolidBrush(ForeColor);
                using var border = new Pen(ThemeManager.Line(Color.FromArgb(84, 68, 132)));
                var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    return;
                e.Graphics.FillRectangle(track, bounds);
                e.Graphics.FillRectangle(fill, bounds.X, bounds.Y, bounds.Width * Value / Maximum, bounds.Height);
                e.Graphics.DrawRectangle(border, bounds);
            }
        }
    }

    // Kept in the approved Security files so no extra project files are required.
    internal partial class SecurityAlarmPopup : Form
    {
        public SecurityAlarmPopup()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);
        }

        public SecurityAlarmPopup(string source, DateTime time, bool simulated) : this()
        {
            lblPopupTitle.Text = simulated ? "Simulated alarm" : "Alarm triggered";
            lblPopupMessage.Text = "Source: " + source + "\r\n" + time.ToString("HH:mm:ss");
        }

        public SecurityAlarmPopup(string title, string details, DateTime time) : this()
        {
            lblPopupTitle.AutoEllipsis = true;
            lblPopupMessage.AutoEllipsis = true;
            lblPopupTitle.Text = string.IsNullOrWhiteSpace(title) ? "Security Alert" : title;
            lblPopupMessage.Text = details + "\r\n" + time.ToString("HH:mm:ss");
        }

        protected override bool ShowWithoutActivation => true;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            popupTimer.Start();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
                Close();
            base.OnKeyDown(e);
        }

        private void btnDismiss_Click(object? sender, EventArgs e)
        {
            Close();
        }

        private void popupTimer_Tick(object? sender, EventArgs e)
        {
            Close();
        }
    }
}
