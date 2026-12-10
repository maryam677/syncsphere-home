using System.ComponentModel;
using System.Drawing.Drawing2D;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.Controls;
using WinFormsApp2.Popups;

namespace WinFormsApp2.UserControls
{
    public partial class DevicesControl : UserControl
    {
        private static readonly ComponentResourceManager deviceArtwork =
            new(typeof(Smarthome_.net9.dashboard));

        private readonly TextBox search = new();
        private readonly ComboBox roomFilter = new();
        private readonly ComboBox statusFilter = new();
        private readonly Label emptyMessage = new();
        private readonly TableLayoutPanel cardsHost = new();
        private readonly FlowLayoutPanel filtersHost = new();
        private RoundedInputFrame[] filterFrames = [];
        private readonly List<Panel> renderedCards = [];
        private readonly Dictionary<int, DeviceCard> cardCache = [];
        private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 5000 };
        private readonly CancellationTokenSource pageLifetime = new();
        private List<DeviceRoom> rooms = [];
        private List<DeviceRecord> devices = [];
        private bool refreshing;
        private bool refreshRequested;
        private bool hasSnapshot;
        private bool updatingFilters;
        private string? loadError;
        private int sessionUserId;
        private int gridColumns;
        private int gridRows = -1;
        private int gridRowHeight;

        public DevicesControl()
        {
            InitializeComponent();
            DoubleBuffered = true;
            Disposed += DisposeRefresh;

            foreach (Panel summary in new[] { pnlTotalDevices, pnlOnlineDevices, pnlOfflineDevices })
                StylePanel(summary, RoundedUIHelper.CardRadius);
            RoundedUIHelper.Apply(btnAddDevice, RoundedUIHelper.ButtonRadius);

            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime)
                return;

            foreach (Panel template in new[] { pnlCamera, pnlSmartLock, pnlGarage, pnlCurtains, pnlSmartPlug, pnlBackyardCamera })
                template.Hide();

            search.PlaceholderText = "Search devices";
            search.AccessibleName = "Search devices";
            search.BorderStyle = BorderStyle.FixedSingle;
            search.BackColor = Color.FromArgb(32, 38, 77);
            search.ForeColor = ForeColor;

            ConfigureFilter(roomFilter, "Filter by room");
            roomFilter.DisplayMember = nameof(DeviceRoom.Name);
            roomFilter.Items.Add(new DeviceRoom(0, "All rooms"));
            roomFilter.SelectedIndex = 0;

            ConfigureFilter(statusFilter, "Filter by online status");
            statusFilter.Items.AddRange(["All statuses", "Online", "Offline"]);
            statusFilter.SelectedIndex = 0;

            emptyMessage.AutoSize = true;
            emptyMessage.Hide();
            btnAddDevice.Enabled = false;
            filterFrames = [new(search), new(roomFilter), new(statusFilter)];
            filtersHost.Controls.AddRange(filterFrames);
            Controls.AddRange([filtersHost, cardsHost, emptyMessage]);
            Resize += (_, _) => LayoutDevices();
            LayoutDevices();

            search.TextChanged += (_, _) => RenderDevices();
            roomFilter.SelectedIndexChanged += (_, _) => RenderDevices();
            statusFilter.SelectedIndexChanged += (_, _) => RenderDevices();
            refreshTimer.Tick += RefreshTimerTick;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
                return;

            SecurityNetworkingService.Instance.Initialize();
            SecurityNetworkingService.Instance.DeviceUpdateReceived += OnNetworkDeviceUpdated;

            sessionUserId = UserSession.UserID;
            if (sessionUserId <= 0)
            {
                RenderDevices();
                return;
            }
            _ = RefreshDevicesAsync();
            refreshTimer.Start();
        }

        private async void RefreshTimerTick(object? sender, EventArgs e)
        {
            if (Visible && !refreshing)
                await RefreshDevicesAsync();
        }

        private void DisposeRefresh(object? sender, EventArgs e)
        {
            Disposed -= DisposeRefresh;
            SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnNetworkDeviceUpdated;
            refreshTimer.Stop();
            refreshTimer.Tick -= RefreshTimerTick;
            refreshTimer.Dispose();
            pageLifetime.Cancel();
            pageLifetime.Dispose();
            foreach (DeviceCard card in cardCache.Values)
                card.Panel.Dispose();
            cardCache.Clear();
            renderedCards.Clear();
        }
        private void OnNetworkDeviceUpdated(DeviceUpdatePayload update)
        {
            UiThreadHelper.RunSafe(this, () => _ = RefreshDevicesAsync());
        }

        private void ConfigureFilter(ComboBox filter, string accessibleName)
        {
            filter.AccessibleName = accessibleName;
            filter.DropDownStyle = ComboBoxStyle.DropDownList;
            filter.FlatStyle = FlatStyle.Flat;
            filter.BackColor = search.BackColor;
            filter.ForeColor = ForeColor;
        }

        private async Task RefreshDevicesAsync()
        {
            if (IsDisposed || Disposing || sessionUserId <= 0 || sessionUserId != UserSession.UserID)
                return;
            if (refreshing)
            {
                refreshRequested = true;
                return;
            }

            var token = pageLifetime.Token;
            refreshing = true;
            try
            {
                do
                {
                    refreshRequested = false;
                    try
                    {
                        Task<DeviceSnapshot> load = DeviceRepository.LoadSnapshotAsync(sessionUserId, token);
                        if (!hasSnapshot && loadError is null &&
                            await Task.WhenAny(load, Task.Delay(250, token)) != load &&
                            !token.IsCancellationRequested)
                        {
                            SetText(emptyMessage, "Loading devices...");
                            emptyMessage.Show();
                        }

                        DeviceSnapshot snapshot = await load;
                        if (token.IsCancellationRequested || sessionUserId != UserSession.UserID)
                            return;
                        if (!refreshRequested)
                            ApplySnapshot(snapshot);
                    }
                    catch (SqlException ex)
                    {
                        if (token.IsCancellationRequested || sessionUserId != UserSession.UserID)
                            return;
                        System.Diagnostics.Debug.WriteLine(ex);
                        if (!hasSnapshot)
                        {
                            loadError = "Could not load devices. Retrying automatically.";
                            RenderDevices();
                        }
                    }
                }
                while (refreshRequested && !token.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            finally
            {
                refreshing = false;
            }

        }

        private void ApplySnapshot(DeviceSnapshot snapshot)
        {
            bool firstLoad = !hasSnapshot;
            bool roomsChanged = !rooms.SequenceEqual(snapshot.Rooms);
            bool devicesChanged = !devices.SequenceEqual(snapshot.Devices);
            if (!firstLoad && !roomsChanged && !devicesChanged)
                return;

            hasSnapshot = true;
            loadError = null;
            if (firstLoad)
                btnAddDevice.Enabled = true;

            if (roomsChanged)
            {
                int selectedRoomId = (roomFilter.SelectedItem as DeviceRoom)?.RoomId ?? 0;
                rooms = snapshot.Rooms;
                updatingFilters = true;
                roomFilter.BeginUpdate();
                try
                {
                    roomFilter.Items.Clear();
                    roomFilter.Items.Add(new DeviceRoom(0, "All rooms"));
                    roomFilter.Items.AddRange(rooms.Cast<object>().ToArray());
                    roomFilter.SelectedIndex = rooms.FindIndex(room => room.RoomId == selectedRoomId) + 1;
                }
                finally
                {
                    roomFilter.EndUpdate();
                    updatingFilters = false;
                }
            }

            devices = snapshot.Devices;
            int online = devices.Count(device => device.IsOnline);
            SetText(lblTotalCount, devices.Count.ToString());
            SetText(lblOnlineCount, online.ToString());
            SetText(lblOfflineCount, (devices.Count - online).ToString());
            RenderDevices();
        }

        private void RenderDevices()
        {
            if (updatingFilters || (!hasSnapshot && refreshing && loadError is null))
                return;

            int roomId = (roomFilter.SelectedItem as DeviceRoom)?.RoomId ?? 0;
            int status = statusFilter.SelectedIndex;
            string query = search.Text.Trim();
            var visible = devices.Where(device =>
                (roomId == 0 || device.Room.RoomId == roomId) &&
                (status != 1 || device.IsOnline) && (status != 2 || !device.IsOnline) &&
                (device.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                 device.Type.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                 device.Room.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))).ToList();
            var existingIds = devices.Select(device => device.DeviceId).ToHashSet();
            bool structureChanged = !renderedCards.Select(card => ((DeviceRecord)card.Tag!).DeviceId)
                .SequenceEqual(visible.Select(device => device.DeviceId));

            SuspendLayout();
            cardsHost.SuspendLayout();
            try
            {
                foreach (int id in cardCache.Keys.Where(id => !existingIds.Contains(id)).ToArray())
                {
                    cardCache[id].Panel.Dispose();
                    cardCache.Remove(id);
                }

                if (structureChanged)
                {
                    var visibleIds = visible.Select(device => device.DeviceId).ToHashSet();
                    foreach (Panel card in renderedCards)
                    {
                        if (!card.IsDisposed && !visibleIds.Contains(((DeviceRecord)card.Tag!).DeviceId))
                            cardsHost.Controls.Remove(card);
                    }
                    renderedCards.Clear();
                }

                foreach (var device in visible)
                {
                    if (!cardCache.TryGetValue(device.DeviceId, out DeviceCard? card))
                    {
                        card = CreateCard(device);
                        cardCache.Add(device.DeviceId, card);
                    }
                    else
                    {
                        UpdateCard(card, device);
                    }

                    if (structureChanged)
                    {
                        renderedCards.Add(card.Panel);
                        if (card.Panel.Parent is null)
                            cardsHost.Controls.Add(card.Panel);
                    }
                }

                SetText(emptyMessage, loadError ?? (!UserSession.IsLoggedIn ? "Sign in to view your devices." :
                    devices.Count == 0 ? "No devices yet." : "No devices match your search and filters."));
                if (emptyMessage.Visible != (renderedCards.Count == 0))
                    emptyMessage.Visible = renderedCards.Count == 0;
                if (structureChanged)
                    LayoutDeviceSections();
            }
            finally
            {
                cardsHost.ResumeLayout(true);
                ResumeLayout(true);
            }
        }

        private static void SetText(Control control, string text)
        {
            if (control.Text != text)
                control.Text = text;
        }

        private int Px(int pixels) => RoundedUIHelper.ScalePixels(this, pixels);

        private void LayoutDevices()
        {
            if (filterFrames.Length == 0)
                return;

            SuspendLayout();
            try
            {
                LayoutDeviceSections();
            }
            finally
            {
                ResumeLayout(true);
            }
            PerformLayout(cardsHost, nameof(Bounds));
        }

        private void LayoutDeviceSections()
        {
            Point scroll = AutoScrollPosition;
            int pad = Px(25);
            int gap = Px(12);
            int width = Math.Max(Px(280), ClientSize.Width - pad * 2 - SystemInformation.VerticalScrollBarWidth);
            int x = pad + scroll.X;
            int y = scroll.Y;
            bool stackFilters = width < Px(495);
            int addWidth = Px(stackFilters ? 125 : 150);
            lblDevicesTitle.Location = new Point(x, y + Px(20));
            lblDevicesSubtitle.AutoSize = false;
            lblDevicesSubtitle.AutoEllipsis = true;
            bool compactHeader = stackFilters && lblDevicesTitle.Width + gap + addWidth <= width;
            lblDevicesSubtitle.SetBounds(x, y + Px(60), compactHeader ? width : width - addWidth - gap, Px(26));
            btnAddDevice.SetBounds(x + width - addWidth, y + Px(compactHeader ? 16 : 42), addWidth, Px(38));

            Panel[] summaries = [pnlTotalDevices, pnlOnlineDevices, pnlOfflineDevices];
            int summaryWidth = (width - gap * 2) / 3;
            for (int i = 0; i < summaries.Length; i++)
            {
                Panel summary = summaries[i];
                summary.SetBounds(x + i * (summaryWidth + gap), y + Px(110), summaryWidth, Px(92));
                foreach (Label label in summary.Controls.OfType<Label>())
                {
                    label.AutoSize = false;
                    bool isCount = label == lblTotalCount || label == lblOnlineCount || label == lblOfflineCount;
                    label.SetBounds(0, Px(isCount ? 9 : 57), summaryWidth, Px(isCount ? 46 : 25));
                    label.AutoEllipsis = true;
                }
            }

            int filterHeight = Px(38);
            filtersHost.SuspendLayout();
            filtersHost.SetFlowBreak(filterFrames[0], stackFilters);
            int filtersHeight = stackFilters ? filterHeight * 2 + gap : filterHeight;
            filtersHost.SetBounds(x, y + Px(218), width, filtersHeight);
            int filterWidth = stackFilters ? (width - gap) / 2 : (width - gap * 2) / 3;
            for (int i = 0; i < filterFrames.Length; i++)
            {
                var frame = filterFrames[i];
                frame.Margin = new Padding(0, 0, i == 2 || (stackFilters && i == 0) ? 0 : gap,
                    stackFilters && i == 0 ? gap : 0);
                frame.Size = new Size(stackFilters && i == 0 ? width : filterWidth, filterHeight);
            }
            filtersHost.ResumeLayout(true);

            int gridTop = filtersHost.Bottom + gap;
            int columns = width >= Px(860) ? 2 : 1;
            int cardHeight = Px(184);
            int rows = (renderedCards.Count + columns - 1) / columns;
            cardsHost.SuspendLayout();
            try
            {
                // The trailing table gutter is reserved in the child margins.
                if (columns != gridColumns || rows != gridRows || cardHeight + gap != gridRowHeight)
                {
                    gridColumns = columns;
                    gridRows = rows;
                    gridRowHeight = cardHeight + gap;
                    cardsHost.ColumnCount = columns;
                    cardsHost.RowCount = rows;
                    cardsHost.ColumnStyles.Clear();
                    cardsHost.RowStyles.Clear();
                    for (int column = 0; column < columns; column++)
                        cardsHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
                    for (int row = 0; row < rows; row++)
                        cardsHost.RowStyles.Add(new RowStyle(SizeType.Absolute, gridRowHeight));
                }
                cardsHost.SetBounds(x, gridTop, width + gap, rows * (cardHeight + gap));
                for (int i = 0; i < renderedCards.Count; i++)
                {
                    Panel card = renderedCards[i];
                    card.Margin = new Padding(0, 0, gap, gap);
                    card.Dock = DockStyle.Fill;
                    var position = new TableLayoutPanelCellPosition(i % columns, i / columns);
                    if (!cardsHost.GetCellPosition(card).Equals(position))
                        cardsHost.SetCellPosition(card, position);
                }
            }
            finally
            {
                cardsHost.ResumeLayout(true);
            }
            emptyMessage.Location = new Point(x, gridTop);
            AutoScrollMinSize = new Size(cardsHost.Right - scroll.X, cardsHost.Bottom - scroll.Y + pad);
        }

        private sealed class CardPanel : Panel
        {
            public CardPanel() => DoubleBuffered = true;
        }

        private sealed record DeviceCard(Panel Panel, PictureBox Image, Label Name, Label RoomType, Label Power, Label Status);

        private DeviceCard CreateCard(DeviceRecord device)
        {
            var card = new CardPanel
            {
                Size = pnlCamera.Size,
                Font = pnlCamera.Font,
                ForeColor = ThemeManager.OriginalForeground(this),
                BackColor = ThemeManager.OriginalBackground(pnlCamera),
                Tag = device,
                Padding = new Padding(Px(16))
            };

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var image = new PictureBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, Px(16), 0),
                Image = GetDeviceImage(device.Type),
                SizeMode = PictureBoxSizeMode.Zoom
            };
            body.Controls.Add(image, 0, 0);

            var info = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty,
                ColumnCount = 1, RowCount = 4, BackColor = Color.Transparent
            };
            info.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 29, 22, 22, 24 })
                info.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(height)));
            body.Controls.Add(info, 1, 0);

            Label TextLine(string text) => new()
            {
                Text = text, AutoEllipsis = true, Dock = DockStyle.Fill, Margin = Padding.Empty
            };
            var name = TextLine(device.Name);
            name.Font = lblCameraName.Font;
            info.Controls.Add(name, 0, 0);
            var roomType = TextLine($"{device.Room.Name}  ·  {device.Type}");
            var power = TextLine(device.IsOn ? "Power: On" : "Power: Off");
            info.Controls.Add(roomType, 0, 1);
            info.Controls.Add(power, 0, 2);
            var status = new Label
            {
                Text = device.IsOnline ? "\u25CF Online" : "\u25CF Offline",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = Padding.Empty,
                Padding = new Padding(4, 0, 4, 0),
                ForeColor = ThemeManager.OriginalForeground(device.IsOnline ? lblCameraStatus : lblOffline),
                BackColor = device.IsOnline ? Color.FromArgb(25, 61, 55) : Color.FromArgb(69, 38, 54)
            };
            info.Controls.Add(status, 0, 3);
            RoundedUIHelper.Apply(status, 5);

            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, Height = Px(34), BackColor = Color.Transparent,
                FlowDirection = FlowDirection.RightToLeft, WrapContents = false
            };
            actions.Controls.Add(CreateActionButton(btnDeleteDevice0, 80, 0, 1, DeleteDevice_Click));
            actions.Controls.Add(CreateActionButton(btnCameraDetails, 120, 12, 0, btnViewDevice_Click));
            card.Controls.Add(body);
            card.Controls.Add(actions);
            StylePanel(card, RoundedUIHelper.CardRadius);
            return new DeviceCard(card, image, name, roomType, power, status);
        }

        private void UpdateCard(DeviceCard card, DeviceRecord device)
        {
            var previous = (DeviceRecord)card.Panel.Tag!;
            if (previous == device)
                return;

            card.Panel.Tag = device;
            SetText(card.Name, device.Name);
            SetText(card.RoomType, $"{device.Room.Name}  ·  {device.Type}");
            SetText(card.Power, device.IsOn ? "Power: On" : "Power: Off");
            if (previous.Type != device.Type)
                card.Image.Image = GetDeviceImage(device.Type);
            if (previous.IsOnline != device.IsOnline)
            {
                card.Status.Text = device.IsOnline ? "\u25CF Online" : "\u25CF Offline";
                card.Status.ForeColor = ThemeManager.OriginalForeground(device.IsOnline ? lblCameraStatus : lblOffline);
                card.Status.BackColor = device.IsOnline ? Color.FromArgb(25, 61, 55) : Color.FromArgb(69, 38, 54);
            }
        }

        private Image GetDeviceImage(string deviceType)
        {
            string type = string.Join(" ", deviceType.ToUpperInvariant()
                .Split([' ', '-', '_', '\t'], StringSplitOptions.RemoveEmptyEntries));

            Image? image = type switch
            {
                "TV" or "SMART TV" or "TELEVISION" or "ENTERTAINMENT" => DashboardImage("picsmarttv.Image"),
                "LIGHTING" or "SMART LIGHT" or "LIGHT" or "SMART BULB" or "BULB" => DashboardImage("piclight.Image"),
                "AC" or "SMART AC" or "AIR CONDITIONER" or "SMART AIR CONDITIONER" => DashboardImage("picsnow.Image"),
                "TEMPERATURE" or "THERMOSTAT" or "SMART THERMOSTAT" or "CLIMATE" => DashboardImage("picthermostat.Image"),
                "SECURITY CAMERA" or "CAMERA" or "SMART CAMERA" => piccamera1.Image,
                "SECURITY" or "ALARM" or "SMOKE DETECTOR" => DashboardImage("picalarm.Image"),
                "MOTION SENSOR" => DashboardImage("picmotion.Image"),
                "SMART SPEAKER" or "SPEAKER" or "SOUNDBAR" => DashboardImage("pictsoundbar.Image"),
                "SMART DOOR LOCK" or "DOOR LOCK" or "SMART LOCK" or "LOCK" => picdoorlock.Image,
                "GARAGE DOOR" or "GARAGE CONTROLLER" or "GARAGE" => picphoto3.Image,
                "SMART CURTAINS" or "CURTAINS" or "CURTAIN CONTROLLER" => picsmartcurtins.Image,
                "SMART PLUG" or "PLUG" or "SMART OUTLET" => picsmartplug1.Image,
                _ => null
            };

            return image ?? picsmartplug1.Image ?? Properties.Resources.btn_power;
        }

        private static Image? DashboardImage(string resourceName) =>
            deviceArtwork.GetObject(resourceName) as Image;

        private Button CreateActionButton(Button template, int width, int rightGap, int tabIndex, EventHandler click)
        {
            var button = new Button
            {
                Size = new Size(Px(width), Px(34)),
                Margin = new Padding(0, 0, Px(rightGap), 0),
                TabIndex = tabIndex,
                Text = template.Text,
                Font = template.Font,
                BackColor = ThemeManager.OriginalBackground(template),
                ForeColor = ThemeManager.OriginalForeground(template),
                Cursor = Cursors.Hand,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = 0;
            button.Click += click;
            RoundedUIHelper.Apply(button, RoundedUIHelper.ButtonRadius);
            return button;
        }

        private static void StylePanel(Panel panel, int radius)
        {
            Color start = panel.BackColor;
            Color end = Color.FromArgb(Math.Min(start.R + 4, 255), Math.Max(start.G - 6, 0), Math.Min(start.B + 5, 255));
            panel.BackColor = Color.Transparent;
            panel.SizeChanged += (_, _) => panel.Invalidate();
            panel.Paint += (_, e) =>
            {
                Rectangle bounds = Rectangle.Inflate(panel.ClientRectangle, -1, -1);
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    return;

                var state = e.Graphics.Save();
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using GraphicsPath path = RoundedUIHelper.CreatePath(bounds, RoundedUIHelper.ScaleRadius(panel, radius));
                using var fill = new LinearGradientBrush(bounds, ThemeManager.Surface(start), ThemeManager.Surface(end),
                    LinearGradientMode.ForwardDiagonal);
                using var border = new Pen(ThemeManager.Line(Color.FromArgb(84, 68, 132)));
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(border, path);
                e.Graphics.Restore(state);
            };
        }

        private static DeviceRecord? FindDevice(object? sender)
        {
            for (Control? control = sender as Button; control is not null; control = control.Parent)
            {
                if (control.Tag is DeviceRecord device)
                    return device;
            }
            return null;
        }

        private async void DeleteDevice_Click(object? sender, EventArgs e)
        {
            if (FindDevice(sender) is not { } device)
                return;
            try
            {
                var dependencies = DeviceRepository.PreviewDelete(device.DeviceId);
                if (dependencies is null)
                {
                    MessageBox.Show(this, "The device is no longer available.", "Delete Device");
                    await RefreshDevicesAsync();
                    return;
                }

                string message = $"Permanently delete \"{device.Name}\"?";
                var related = new (long Count, string Label)[]
                {
                    (dependencies.EnergyReadings, "Energy readings"),
                    (dependencies.RoutineActions, "Routine actions"),
                    (dependencies.AutomationRules, "Automation rules"),
                    (dependencies.SecurityEvents, "Security events")
                };
                var lines = related.Where(item => item.Count > 0)
                    .Select(item => $"{item.Label} — {item.Count:N0}").ToArray();
                if (lines.Length > 0)
                {
                    string records = string.Join(Environment.NewLine, lines);
                    message += $"\n\nThese related records will also be permanently deleted:\n{records}";
                }

                if (MessageBox.Show(this, message, "Delete Device",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;

                DeviceDeleteResult result = DeviceRepository.Delete(device.DeviceId, dependencies);
                if (result == DeviceDeleteResult.DependenciesChanged)
                {
                    MessageBox.Show(this, "The related records changed. Review the updated counts before deleting.",
                        "Delete Device", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (result == DeviceDeleteResult.Unavailable)
                    MessageBox.Show(this, "The device is no longer available.", "Delete Device");
                await RefreshDevicesAsync();
            }
            catch (SqlException ex)
            {
                System.Diagnostics.Debug.WriteLine($"Device delete SQL error for DeviceID={device.DeviceId}: {ex}");
                ShowDatabaseError($"Could not delete device \"{device.Name}\" (ID {device.DeviceId}).", ex);
            }
        }

        private async void btnViewDevice_Click(object? sender, EventArgs e)
        {
            if (FindDevice(sender) is not { } device)
                return;

            using var form = new DeviceDetailsForm(device, rooms);
            if (form.ShowDialog(this) is DialogResult.OK or DialogResult.Retry)
                await RefreshDevicesAsync();
        }

        private async void btnAddDevice_Click(object? sender, EventArgs e)
        {
            if (rooms.Count == 0)
            {
                MessageBox.Show(this, "Create a room before adding a device.", "Add Device",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var form = new AddDeviceForm(rooms);
            if (form.ShowDialog(this) == DialogResult.OK)
                await RefreshDevicesAsync();
        }

        private void ShowDatabaseError(string message, SqlException exception)
        {
            MessageBox.Show(this, $"{message} {exception.Message}", "Devices",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
