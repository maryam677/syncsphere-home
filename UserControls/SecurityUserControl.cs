using System.Data;
using System.Text.Json;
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
        private readonly WinFormsApp2.Controls.RoundedPanel historyCard = new();
        private readonly DataTable history = new();
        private readonly TextBox search = new();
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
        private bool commandPending;
        private int commandVersion;
        private bool stale;
        private readonly CancellationTokenSource securityLifetime = new();
        private readonly CancellationToken securityToken;
        private bool securityDetached;
        private readonly Button zoneSettings = new();
        private readonly Button alarmActions = new();
        private string? lastNetworkNotice;
        private bool networkSubscribed;

        public SecurityUserControl()
        {
            securityToken = securityLifetime.Token;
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
                    if (cameraMenu is { IsDisposed: false } activeMenu)
                        activeMenu.Close();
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
            if (securityDetached)
                return;
            securityDetached = true;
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
            securityLifetime.Cancel();
            securityLifetime.Dispose();
            alarmPopup?.Dispose();
            cameraMenu?.Dispose();
            historyGrid.DataSource = null;
            history.Dispose();
            tips.Dispose();
        }

        private void BuildHistory()
        {
            historyCard.FillColor = zoneLiving.BackColor;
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

            search.Bounds = new Rectangle(16, 50, historyCard.Width - 32, 28);
            search.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            search.PlaceholderText = "Filter recent events by detail, zone, severity, source, device or type (Esc clears)";
            search.AccessibleName = "Filter security history";
            search.TextChanged += (_, _) => FilterHistory();
            search.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Escape) return;
                search.Clear();
                e.SuppressKeyPress = true;
            };
            historyGrid.Bounds = new Rectangle(16, 86, historyCard.Width - 32, 185);
            historyGrid.AutoGenerateColumns = false;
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
            historyGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Device", FillWeight = 90 });
            historyGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Type", FillWeight = 85 });
            tips.SetToolTip(sendAlertButton, "Save an alert to the account history. Connected clients use server confirmation.");
            tips.SetToolTip(cameraList, "View and control all your cameras, including cameras without a security zone.");
            string[] fields = ["Occurred", "Detail", "Zone", "Severity", "Source", "Device", "EventType"];
            for (int i = 0; i < fields.Length; i++)
            {
                history.Columns.Add(fields[i], i == 0 ? typeof(DateTime) : typeof(string));
                var column = historyGrid.Columns[i];
                column.DataPropertyName = fields[i];
                column.SortMode = DataGridViewColumnSortMode.Automatic;
                column.MinimumWidth = i == 0 ? 140 : 78;
            }
            col1.DefaultCellStyle.Format = "g";
            historyGrid.DataSource = history.DefaultView;
            historyCard.Controls.AddRange([search, historyTitle, sendAlertButton, cameraList, historyGrid]);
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
            ConfigureButton(zoneSettings, "Zones / Locks", 108);
            ConfigureButton(alarmActions, "Alarm", 66);
            zoneSettings.Click += OpenZoneSettings;
            alarmActions.Click += (_, _) =>
            {
                cameraMenu?.Dispose();
                var menu = cameraMenu = new ContextMenuStrip();
                menu.Items.Add("Acknowledge simulated alarm", null, async (_, _) => await RunTransitionAsync("ACK_ALARM"));
                menu.Items.Add("Clear simulated alarm", null, async (_, _) => await RunTransitionAsync("CLEAR_ALARM"));
                ThemeManager.StyleMenu(menu);
                menu.Show(alarmActions, new Point(0, alarmActions.Height));
            };
            zonePager.Controls.AddRange([previous, pageNumber, next, zoneSettings, alarmActions]);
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
                bool inline = width >= 560 + 432 + zonePager.PreferredSize.Width + margin;
                int top = inline ? 104 : 178;
                int statLeft = inline ? 560 : margin;
                int statTop = inline ? 12 : 94;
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

        private async void btnArm_Click(object? sender, EventArgs e) => await RunTransitionAsync("ARM");

        private async void btnDisarm_Click(object? sender, EventArgs e) => await RunTransitionAsync("DISARM");

        private async void chkAutoSim_CheckedChanged(object? sender, EventArgs e)
        {
            if (!updating && !DesignMode && LicenseManager.UsageMode != LicenseUsageMode.Designtime)
                await RunTransitionAsync(chkAutoSim.Checked ? "AUTO_ON" : "AUTO_OFF");
        }

        private async void btnMotion_Click(object? sender, EventArgs e)
        {
            if (sender is Button { Tag: SecurityZone zone })
                await RunTransitionAsync("MOTION_DETECTED", zoneId: zone.Id);
        }

        private async void btnDoor_Click(object? sender, EventArgs e)
        {
            if (sender is not Button { Tag: SecurityZone zone } button || snapshot is null)
                return;

            var contacts = snapshot.Devices.Where(d => d.ZoneId == zone.Id && d.Capability == "Door").ToArray();
            if (contacts.Length <= 1)
            {
                await RunTransitionAsync(zone.Door == "Open" ? "DOOR_CLOSED" : "DOOR_OPENED", zoneId: zone.Id);
                return;
            }

            cameraMenu?.Dispose();
            var menu = cameraMenu = new ContextMenuStrip();
            foreach (var contact in contacts)
            {
                var item = new ToolStripMenuItem($"{contact.Name} · " +
                    (!contact.IsOnline ? "Offline" : contact.IsOn ? "Ready" : "Off")) { Enabled = contact.Available };
                item.DropDownItems.Add("Simulate open", null, async (_, _) =>
                    await RunTransitionAsync("DOOR_OPENED", zone.Id, contact.Id));
                item.DropDownItems.Add("Simulate closed", null, async (_, _) =>
                    await RunTransitionAsync("DOOR_CLOSED", zone.Id, contact.Id));
                menu.Items.Add(item);
            }
            ThemeManager.StyleMenu(menu);
            menu.Show(button, new Point(0, button.Height));
        }

        private void btnCamera_Click(object? sender, EventArgs e)
        {
            if (sender is not Button { Tag: SecurityZone zone } button || snapshot is null)
                return;
            var cameras = snapshot.Cameras.Where(camera => camera.ZoneId == zone.Id).ToArray();
            OpenCameraMenu(button, cameras);
        }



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
                    if (latest?.IsOnline == true)
                        await RunTransitionAsync(latest.IsOn ? "CAMERA_OFF" : "CAMERA_ON", deviceId: latest.Id);
                };
                menu.Items.Add(item);
            }
            if (cameras.Count == 0)
                menu.Items.Add(new ToolStripMenuItem("No cameras") { Enabled = false });
            ThemeManager.StyleMenu(menu);
            menu.Show(button, new Point(0, button.Height));
        }

        private async void btnReset_Click(object? sender, EventArgs e)
        {
            if (sender is Button { Tag: SecurityZone zone })
                await RunTransitionAsync("RESET_ZONE", zoneId: zone.Id);
        }

        private async void tmrAuto_Tick(object? sender, EventArgs e)
        {
            if (refreshing || !CanUpdate || commandPending || stale ||
                snapshot is not { Alarm: { AutoSimulate: true, State: AlarmState.Armed } } current)
                return;

            var sensors = current.Devices.Where(d => d.Available && d.ZoneId.HasValue &&
                d.Capability is "Motion" or "Door").ToArray();
            if (sensors.Length == 0)
                return;
            var sensor = sensors[Random.Shared.Next(sensors.Length)];
            var zone = current.Zones.FirstOrDefault(item => item.Id == sensor.ZoneId);
            await RunTransitionAsync(sensor.Capability == "Motion" ? "MOTION_DETECTED" :
                zone?.Door == "Open" ? "DOOR_CLOSED" : "DOOR_OPENED",
                zoneId: sensor.ZoneId, deviceId: sensor.Id, automatic: true);
        }

        private bool CanUpdate => Visible && !IsDisposed && !Disposing && Parent is not null &&
            sessionUserId > 0 && sessionUserId == UserSession.UserID;

        private void UpdateTimers()
        {
            tmrUi.Enabled = CanUpdate;
            tmrAuto.Enabled = CanUpdate && !commandPending && !stale &&
                snapshot is { Alarm: { AutoSimulate: true, State: AlarmState.Armed } } current &&
                current.Devices.Any(d => d.Available && d.ZoneId.HasValue && d.Capability is "Motion" or "Door");
        }

        private void tmrUi_Tick(object? sender, EventArgs e)
        {
            if (!CanUpdate)
                UpdateTimers();
            else if (!refreshing)
                RefreshSecurity(reportErrors: false);
        }

        private async Task RunTransitionAsync(string action, int? zoneId = null, int? deviceId = null,
            int? roomId = null, bool automatic = false, string? body = null, string severity = "Warning")
        {
            if (!CanUpdate || commandPending || stale)
                return;

            int userId = sessionUserId;
            CancellationToken token = securityToken;
            commandPending = true;
            commandVersion++;
            UpdateCommandButtons();
            UpdateTimers();
            try
            {
                if (DeviceNetworkSync.UseServer)
                {
                    var reply = await NetworkManager.Instance.RequestAsync(new NetworkMessage
                    {
                        Type = "SECURITY_EVENT", RequestId = Guid.NewGuid().ToString("N"), Action = action,
                        ZoneId = zoneId, DeviceId = deviceId, RoomId = roomId, Message = body, Severity = severity,
                        AdditionalData = new()
                        {
                            ["transition"] = JsonSerializer.SerializeToElement(true),
                            ["automatic"] = JsonSerializer.SerializeToElement(automatic)
                        }
                    }, token);
                    if (reply.Success != true)
                        throw new InvalidOperationException(reply.Message ?? "Security command rejected.");
                    lastNetworkNotice = $"Server confirmed: {reply.Message}";
                    NotificationService.NotifyNotificationsChanged(userId);
                }
                else
                {
                    using var connection = DatabaseConnection.GetConnection();
                    await connection.OpenAsync(token);
                    var result = await SecurityTransitions.ApplyAsync(connection, userId, action,
                        zoneId, deviceId, roomId, automatic, body, severity, token);
                    lastNetworkNotice = $"Local SQL: {result.Message}";
                    if (result.Notified)
                        NotificationService.NotifyNotificationsChanged(userId);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is SqlException or TimeoutException or IOException or InvalidOperationException)
            {
                lastNetworkNotice = ex.Message;
            }
            finally
            {
                if (CanUpdate)
                {
                    try
                    {
                        var latest = await repository.LoadForUserAsync(userId, cancellationToken: token);
                        if (CanUpdate)
                            ApplySnapshot(latest);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                    catch (SqlException)
                    {
                        MarkStale();
                    }
                }
                commandPending = false;
                if (CanUpdate)
                {
                    UpdateCommandButtons();
                    RenderZones();
                    UpdateTimers();
                    UpdateNetworkSubtitle();
                }
            }
        }

        private async void SendManualAlert_Click(object? sender, EventArgs e)
        {
            if (!CanUpdate || commandPending)
                return;
            using var dialog = new Form
            {
                Text = "Manual security alert", ClientSize = new Size(430, 156),
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false
            };
            var message = new TextBox { Bounds = new Rectangle(16, 14, 398, 58), Multiline = true,
                MaxLength = 250, AccessibleName = "Alert message" };
            var severity = new ComboBox { Bounds = new Rectangle(16, 96, 118, 28),
                DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Alert severity" };
            severity.Items.AddRange(["Info", "Warning", "Critical"]);
            severity.SelectedIndex = 1;
            var send = new Button { Text = "Send", Bounds = new Rectangle(240, 96, 78, 30), Enabled = false,
                DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", Bounds = new Rectangle(330, 96, 84, 30),
                DialogResult = DialogResult.Cancel };
            message.TextChanged += (_, _) => send.Enabled = !string.IsNullOrWhiteSpace(message.Text);
            dialog.Controls.AddRange([message, severity, send, cancel]);
            dialog.AcceptButton = send;
            dialog.CancelButton = cancel;
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(dialog, popup: true);
            if (dialog.ShowDialog(this) == DialogResult.OK)
                await RunTransitionAsync("MANUAL_ALERT", body: message.Text.Trim(), severity: (string)severity.SelectedItem!);
        }

        private async void OpenZoneSettings(object? sender, EventArgs e)
        {
            if (!CanUpdate || snapshot is null || commandPending)
                return;
            try
            {
                using var rooms = await DatabaseHelper.ExecuteQueryAsync("""
                    SELECT R.RoomID,R.RoomName,Z.ZoneID FROM dbo.Rooms R
                    LEFT JOIN dbo.SecurityZones Z ON Z.RoomID=R.RoomID
                    WHERE R.UserID=@UserID ORDER BY R.RoomName,R.RoomID;
                    """, securityToken, new SqlParameter("@UserID", sessionUserId));
                if (!CanUpdate)
                    return;
                cameraMenu?.Dispose();
                var menu = cameraMenu = new ContextMenuStrip();
                foreach (DataRow room in rooms.Rows)
                {
                    int roomId = room.Field<int>("RoomID");
                    string name = room.Field<string>("RoomName")!;
                    if (room.Field<int?>("ZoneID") is int zoneId)
                    {
                        var item = new ToolStripMenuItem(name);
                        item.DropDownItems.Add("Edit description", null, async (_, _) =>
                        {
                            using var dialog = new Form { Text = "Zone Description", ClientSize = new Size(390, 113),
                                FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent };
                            var input = new TextBox { Left = 14, Top = 14, Width = 360, MaxLength = 250,
                                AccessibleName = "Zone description",
                                Text = snapshot?.Zones.FirstOrDefault(z => z.Id == zoneId)?.Description ?? "" };
                            var ok = new Button { Text = "Save", Left = 282, Top = 58, Width = 90, DialogResult = DialogResult.OK };
                            dialog.Controls.AddRange([input, ok]);
                            dialog.AcceptButton = ok;
                            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(dialog, popup: true);
                            if (dialog.ShowDialog(this) == DialogResult.OK)
                                await RunTransitionAsync("ZONE_EDIT", zoneId: zoneId, body: input.Text.Trim());
                        });
                        item.DropDownItems.Add("Remove empty zone", null,
                            async (_, _) => await RunTransitionAsync("ZONE_REMOVE", zoneId: zoneId));
                        menu.Items.Add(item);
                    }
                    else
                        menu.Items.Add($"Configure zone · {name}", null, async (_, _) => await RunTransitionAsync("ZONE_ADD", roomId: roomId));
                }
                foreach (var device in snapshot.Devices.Where(d => d.Capability == "Lock"))
                {
                    var item = new ToolStripMenuItem($"{device.Room} / {device.Name} · " +
                        (!device.IsOnline ? "Offline" : !device.IsOn ? "Off" : device.Observation ?? "Status unknown"));
                    item.Enabled = device.Available && device.ZoneId.HasValue;
                    item.DropDownItems.Add("Simulate lock", null, async (_, _) => await RunTransitionAsync("LOCK", deviceId: device.Id));
                    item.DropDownItems.Add("Simulate unlock", null, async (_, _) => await RunTransitionAsync("UNLOCK", deviceId: device.Id));
                    menu.Items.Add(item);
                }
                if (menu.Items.Count == 0)
                    menu.Items.Add("No rooms configured").Enabled = false;
                ThemeManager.StyleMenu(menu);
                menu.Show(zoneSettings, new Point(0, zoneSettings.Height));
            }
            catch (OperationCanceledException) { }
            catch (SqlException ex)
            {
                if (CanUpdate)
                    ReportError(ex, false);
            }
        }

        private void OnNetworkCameraUpdate(DeviceUpdatePayload update)
        {
            UiThreadHelper.RunSafe(this, () =>
            {
                if (CanUpdate)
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

                if (isCritical && alert.EventType != "AlarmTriggered")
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
                if (CanUpdate) RefreshSecurity(reportErrors: false);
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
            string statusPart = stale ? "SQL unavailable · Stale" :
                connected ? "Authenticated TCP" : "Local SQL";
            string coverage = snapshot is { } current
                ? $" · {current.Devices.Count} security devices · {current.Cameras.Count(c => c.IsOnline && c.IsOn)} cameras on"
                : "";

            SetText(lblSubtitle, $"Simulated security · {statusPart}{coverage}");

            string fullTip = connected
                ? string.IsNullOrWhiteSpace(lastNetworkNotice)
                    ? "Connected to Smart Home Server for real-time security alerts."
                    : $"Connected · {lastNetworkNotice}"
                : string.IsNullOrWhiteSpace(error)
                    ? "Not connected to Smart Home Server. Local database features remain active."
                    : $"Server offline · {error}";

            if (!string.IsNullOrWhiteSpace(lastNetworkNotice))
                fullTip = lastNetworkNotice;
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
            _ = LoadSnapshotAsync(sessionUserId, commandVersion, reportErrors);
        }

        private async Task LoadSnapshotAsync(int userId, int version, bool reportErrors)
        {
            SecuritySnapshot? next = null;
            SqlException? failure = null;
            try
            {
                next = await repository.LoadForUserAsync(userId, cancellationToken: securityToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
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
                    if (!CanUpdate || version != commandVersion || commandPending)
                        return;

                    if (pending)
                        RefreshSecurity(reportNext || reportErrors);
                    else if (failure is not null)
                    {
                        MarkStale();
                        ReportError(failure, false);
                    }
                    else if (next is not null)
                        ApplySnapshot(next);
                }).ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (IsDisposed || Disposing || !IsHandleCreated)
            {
            }
        }

        private void MarkStale()
        {
            stale = true;
            lastNetworkNotice = "SQL unavailable. Displayed values are the last saved snapshot.";
            UpdateNetworkSubtitle();
            UpdateTimers();
            UpdateCommandButtons();
            RenderAlarm();
            RenderZones();
        }

        private void UpdateCommandButtons()
        {
            bool ready = snapshot is not null && !commandPending && !stale;
            btnArm.Enabled = ready && snapshot!.Alarm.State == AlarmState.Disarmed &&
                snapshot.Devices.Any(d => d.Available && d.ZoneId.HasValue && d.Capability is "Door" or "Motion");
            btnDisarm.Enabled = ready && snapshot!.Alarm.State != AlarmState.Disarmed;
            chkAutoSim.Enabled = ready;
            cameraList.Enabled = ready && snapshot!.Cameras.Count > 0;
            sendAlertButton.Enabled = ready && snapshot!.Zones.Count > 0;
            btnsystem.Enabled = ready && diagnosticRun is null;
            zoneSettings.Enabled = ready;
            alarmActions.Enabled = ready && snapshot!.Alarm.State == AlarmState.Triggered;
        }

        private void ApplySnapshot(SecuritySnapshot current)
        {
            var old = snapshot;
            snapshot = current;
            updating = true;
            try
            {
                stale = false;
                chkAutoSim.Checked = current.Alarm.AutoSimulate;
                UpdateCommandButtons();
                btnsystem.Enabled = current is not null && diagnosticRun is null;
            }
            finally
            {
                updating = false;
            }

            UpdateTimers();
            RenderAlarm();
            RenderZones();
            tips.SetToolTip(lblStatZones, $"{current.Devices.Count} security devices · " +
                $"{current.Devices.Count(d => d.IsOnline)} online · {current.Devices.Count(d => !d.IsOnline)} offline · " +
                $"{current.Devices.Count(d => d.Capability == "Lock")} locks · " +
                $"{current.Devices.Count(d => d.Capability == "Motion")} motion sensors · " +
                $"{current.Devices.Count(d => d.Capability == "Door")} contact sensors.");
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
            string status = stale ? "Stale · SQL unavailable" : snapshot is { Zones.Count: 0 } &&
                state == AlarmState.Disarmed ? "Unconfigured" : snapshot?.Alarm.Acknowledged == true
                    ? "Alarm acknowledged" : state == AlarmState.Triggered ? "Alarm active" : state?.ToString() ?? "Unavailable";
            SetText(lblAlarmState, status);
            SetText(lblStatAlarm, status);
            lblAlarmState.ForeColor = lblStatAlarm.ForeColor = color;
            SetText(lblAlarmHint, state switch
            {
                AlarmState.Armed => "Simulated monitoring uses powered, online sensors in configured zones.",
                AlarmState.Triggered => "Simulated alarm. Use Alarm to acknowledge or clear it.",
                AlarmState.Disarmed => "Monitoring is off. Arm after configuring an eligible sensor.",
                _ => UserSession.IsLoggedIn ? "Security data is unavailable." : "Sign in to view security status."
            });

            if (state != AlarmState.Triggered)
            {
                shownAlarm = null;
                alarmPopup?.Close();
                return;
            }
            if (snapshot?.Alarm.Acknowledged == true)
            {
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
            zonePager.Visible = true;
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
                var sensorsHere = snapshot?.Devices.Where(d => zone is not null && d.ZoneId == zone.Id &&
                    d.Capability is "Door" or "Motion").ToArray() ?? [];
                bool alert = moving || door == "Open";
                bool observed = zone?.DoorTime.HasValue == true || zone?.MotionTime.HasValue == true;
                bool monitored = snapshot?.Alarm.State is AlarmState.Armed or AlarmState.Triggered &&
                    sensorsHere.Any(d => d.Available);
                SetText(statuses[i], moving ? "Motion" : door == "Open" ? "Door open" :
                    sensorsHere.Length == 0 ? "No sensors configured" :
                    !sensorsHere.Any(d => d.Available) ? "Sensors unavailable" :
                    !observed ? "No sensor observations" : "No current alert");
                statuses[i].ForeColor = alert ? Warning : observed ? Good : Muted;
                online[i].AutoSize = false;
                online[i].Width = Math.Min(210, online[i].Parent!.Width - 24);
                online[i].Height = online[i].Font.Height + 4;
                statuses[i].AutoSize = false;
                statuses[i].AutoEllipsis = true;
                statuses[i].Width = cards[i].Width - statuses[i].Left - 8;
                statuses[i].Height = descriptions[i].Top - statuses[i].Top;
                SetText(online[i], monitored ? "Monitored (simulated)" : "Not monitored");
                online[i].ForeColor = monitored ? Good : Muted;
                SetText(counts[i], $"{zoneCameras.Length} cameras");
                SetText(sensors[i], $"{sensorsHere.Count(d => d.Available)} of {sensorsHere.Length} sensors ready");
                motions[i].Tag = doors[i].Tag = cameras[i].Tag = resets[i].Tag = zone;
                motions[i].Enabled = !commandPending && !stale && sensorsHere.Any(d => d.Available && d.Capability == "Motion");
                doors[i].Enabled = !commandPending && !stale && sensorsHere.Any(d => d.Available && d.Capability == "Door");
                resets[i].Enabled = !commandPending && !stale && zone is not null;
                SetText(motions[i], moving ? "Motion\nDetected" : "Simulate\nMotion");
                SetText(doors[i], $"Door\n{door}");
                int active = zoneCameras.Count(camera => camera.IsOn && camera.IsOnline);
                SetText(cameras[i], zoneCameras.Length > 1 ? $"Cameras\n{active} on" :
                    zoneCameras.Length == 0 ? "No\nCamera" : !zoneCameras[0].IsOnline ? "Camera\nOffline" :
                    active > 0 ? "Camera\nOn" : "Camera\nOff");
                cameras[i].Enabled = !commandPending && !stale && zoneCameras.Length > 0;
                motions[i].BackColor = moving ? Color.FromArgb(150, 92, 20) : Tile;
                doors[i].BackColor = door == "Open" ? Color.FromArgb(150, 92, 20) : Tile;
                cameras[i].BackColor = active > 0 ? Color.FromArgb(124, 77, 255) : Tile;
                if (tips.GetToolTip(doors[i]) is null or "")
                    tips.SetToolTip(doors[i], "Simulate opening or closing this door.");
                if (tips.GetToolTip(resets[i]) is null or "")
                    tips.SetToolTip(resets[i], "Clear simulated observations without changing a door or lock.");
            }
        }

        private static void SetText(Control control, string value)
        {
            if (control.Text != value)
                control.Text = value;
        }

        private void FilterHistory()
        {
            string term = string.Concat(search.Text.Trim().Select(c => c switch
            {
                '\'' => "''",
                '[' or ']' or '*' or '%' => $"[{c}]",
                _ => c.ToString()
            }));
            history.DefaultView.RowFilter = term.Length == 0 ? "" : string.Join(" OR ",
                history.Columns.Cast<DataColumn>().Skip(1).Select(c => $"[{c.ColumnName}] LIKE '%{term}%'"));
            if (snapshot is { } data)
                SetText(historyTitle, $"Security events  |  {history.DefaultView.Count} shown of {data.EventCount}");
        }

        private void RenderHistory(SecuritySnapshot? old)
        {
            int count = snapshot?.EventCount ?? 0;
            SetText(lblStatEvents, snapshot is null ? "—" : count.ToString());
            SetText(historyTitle, snapshot is null ? "Security event history unavailable" : count == 0 ?
                "Security event history · No events" : $"Security event history · Showing {snapshot.History.Count} of {count}");
            var records = snapshot?.History ?? [];
            if (old is not null && records.SequenceEqual(old.History))
            {
                FilterHistory();
                return;
            }
            history.BeginLoadData();
            try
            {
                history.Clear();
                foreach (var item in records)
                {
                    string detail = item.Description.Length == 0 ? item.Type : item.Description;
                    bool userAction = item.Type is "AlarmArmed" or "AlarmDisarmed" ||
                        item.Type == "Camera" && item.Description.StartsWith("Camera turned ", StringComparison.Ordinal);
                    string source = item.Simulated ? "Simulated" : item.FromNetwork ? "Network" : userAction ? "User action" : "Unspecified";
                    history.Rows.Add(item.Time, detail, item.Zone, item.Severity, source, item.Device ?? "—", item.Type);
                }
            }
            finally { history.EndLoadData(); }
            FilterHistory();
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
