using System.ComponentModel;
using System.Globalization;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.Controls;

namespace WinFormsApp2.UserControls;

public partial class LightingDashboardUserControl : UserControl
{
    private readonly LightingRepository repository = new();
    private readonly Dictionary<int, LightingCardUserControl> cards = new();
    private readonly List<LightingCardUserControl> visibleCards = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 2000 };
    private readonly ComboBox roomFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 205 };
    private readonly Button roomOn = new() { Text = "Room lights on" };
    private readonly Button roomOff = new() { Text = "Room lights off" };
    private readonly Button activity = new() { Text = "Activity" };
    private readonly Label status = new()
    {
        AutoEllipsis = true,
        BackColor = AppColors.CardBackground,
        ForeColor = AppColors.PrimaryText,
        Padding = new Padding(10, 0, 10, 0),
        TextAlign = ContentAlignment.MiddleLeft,
        Visible = false
    };
    private readonly FlowLayoutPanel toolbar = new BufferedToolbar();
    private LightingSnapshot snapshot = new([], [], []);
    private Task? pendingRefresh;
    private LightingCardUserControl[] templates = [];
    private int userId;
    private bool initialized;
    private bool loaded;
    private bool updatingRooms;
    private bool busy;
    private bool openingActivity;

    public LightingDashboardUserControl()
    {
        InitializeComponent();
        Disposed += DisposeLighting;
        if (LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        DoubleBuffered = true;
        templates = [cardLivingRoom, cardBedroom, cardKitchen, cardBathroom];
        foreach (var template in templates)
            template.Hide();

        lblSubtitle.Text = "Manage your simulated lighting devices";
        roomFilter.AccessibleName = "Filter lights by room";
        roomFilter.ForeColor = ForeColor;
        roomFilter.BackColor = BackColor;
        toolbar.Controls.Add(roomFilter);
        foreach (var button in new[] { roomOn, roomOff, activity })
        {
            button.Size = new Size(135, 32);
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = AppColors.PrimaryPurple;
            toolbar.Controls.Add(button);
        }
        Controls.AddRange([toolbar, status]);
        roomFilter.SelectedIndexChanged += (_, _) =>
        {
            if (!updatingRooms)
                Render();
        };
        roomFilter.DropDown += (_, _) => StartRefresh();
        roomOn.Click += (_, _) => ChangeRoomPower(true);
        roomOff.Click += (_, _) => ChangeRoomPower(false);
        activity.Click += ShowActivity;
        quickActions.ChangeRequested += RequestChange;
        colorControl.ChangeRequested += change => RequestChange(change with { RoomId = SelectedRoom });
        refreshTimer.Tick += (_, _) =>
        {
            if (Visible && !busy && !colorControl.IsPicking && !cards.Values.Any(card => card.HasBrightnessPreview))
                StartRefresh();
        };
        SizeChanged += (_, _) => ArrangeContent();
        systemOverview.RefreshDevices([]);
        UpdateAvailability();
    }

    private void DisposeLighting(object? sender, EventArgs e)
    {
        Disposed -= DisposeLighting;
        SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnNetworkDeviceUpdated;
        refreshTimer.Stop();
        refreshTimer.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
    }
    
    private void OnNetworkDeviceUpdated(DeviceUpdatePayload update)
    {
        UiThreadHelper.RunSafe(this, () =>
        {
            if (Active && !busy)
                StartRefresh();
        });
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (initialized || DesignMode || templates.Length == 0)
            return;
        initialized = true;
        SecurityNetworkingService.Instance.Initialize();
        SecurityNetworkingService.Instance.DeviceUpdateReceived += OnNetworkDeviceUpdated;
        userId = UserSession.UserID;
        UpdateClock();
        timerClock.Start();
        Render();
        if (Active)
        {
            StartRefresh();
            refreshTimer.Start();
        }
    }

    private bool Active => userId > 0 && userId == UserSession.UserID && !IsDisposed && !Disposing;
    private int? SelectedRoom => (roomFilter.SelectedItem as RoomChoice)?.Id;

    private void ChangeRoomPower(bool on)
    {
        if (SelectedRoom is int room)
            RequestChange(new(LightingAction.Power, RoomId: room, On: on));
    }
    private sealed record RoomChoice(int? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private sealed class BufferedToolbar : FlowLayoutPanel
    {
        internal BufferedToolbar() => DoubleBuffered = true;
    }

    private sealed class BufferedActivityGrid : DataGridView
    {
        internal BufferedActivityGrid() => DoubleBuffered = true;
    }

    private void StartRefresh()
    {
        if (Active && !busy && (pendingRefresh is null || pendingRefresh.IsCompleted))
            pendingRefresh = RefreshAsync(lifetime.Token);
    }

    private async Task RefreshAsync(CancellationToken token)
    {
        try
        {
            var next = await repository.LoadAsync(userId, token).ConfigureAwait(false);
            if (!token.IsCancellationRequested && !IsDisposed && IsHandleCreated)
                await InvokeAsync(() => { if (Active) ApplySnapshot(next); }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (InvalidOperationException) when (token.IsCancellationRequested || UserSession.UserID != userId) { }
        catch (SqlException ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (!token.IsCancellationRequested && !IsDisposed && IsHandleCreated)
                await InvokeAsync(() =>
                {
                    if (Active)
                        SetStatus(ex.Number is 207 or 208
                            ? "Lighting database setup is incomplete. Apply the Lighting migration."
                            : "Could not load lights. Check the database connection.");
                }, token).ConfigureAwait(false);
        }
    }

    private async void RequestChange(LightingChange change)
    {
        if (busy || !Active)
            return;

        busy = true;
        UpdateAvailability();
        var token = lifetime.Token;
        string? message = null;
        try
        {
            if (pendingRefresh is { } pending)
                await pending;
            token.ThrowIfCancellationRequested();

            bool online = DeviceNetworkSync.UseServer;
            var result = online ? await DeviceNetworkSync.ChangeLightingAsync(change, token) :
                await repository.ChangeAsync(userId, change, token);
            if (!Active || token.IsCancellationRequested)
                return;

            message = result.Matched == 0 ? "No matching lights are available for this account." :
                result.Online == 0 ? "The selected lights are offline." :
                result.Eligible == 0 ? "The light changed elsewhere or does not support this action." :
                result.Changed == 0 ? "The selected lights already have these settings." :
                $"Updated {result.Changed} light(s).";
            await RefreshAsync(token);

            if (!online && result.Changed > 0)
                message = $"Saved {result.Changed} light(s) locally. The server is disconnected.";

            if (!online && result.Changed > 0 && change.Action is LightingAction.Power or LightingAction.Night or LightingAction.Relax)
            {
                int owner = userId;
                string title = change.Action is LightingAction.Night or LightingAction.Relax
                    ? $"{change.Action} lighting preset" : change.On == true ? "Lights turned on" : "Lights turned off";
                string? name = snapshot.Devices.Find(item => item.Id == change.DeviceId)?.Name;
                string body = string.IsNullOrWhiteSpace(name)
                    ? $"Updated {result.Changed} of your lights."
                    : $"{name} was updated.";
                _ = Task.Run(() => NotificationService.CreateNotification(owner, title, body, "Lighting"));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException or IOException or TimeoutException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            message = ex is SqlException ? "Could not update the light. Refresh the page and try again." : ex.Message;
            if (Active && !token.IsCancellationRequested)
                StartRefresh();
        }
        finally
        {
            if (Active && !token.IsCancellationRequested)
            {
                busy = false;
                if (change.DeviceId is int id && cards.TryGetValue(id, out var card) &&
                    snapshot.Devices.Find(item => item.Id == id) is { } saved)
                    card.RestoreDevice(saved);
                UpdateAvailability();
                colorControl.RestoreSelection();
                if (message is not null)
                    SetStatus(message);
            }
        }
    }

    private void ApplySnapshot(LightingSnapshot next)
    {
        if (loaded && snapshot.Devices.SequenceEqual(next.Devices) &&
            snapshot.History.SequenceEqual(next.History) && snapshot.Rooms.SequenceEqual(next.Rooms))
            return;
        loaded = true;
        snapshot = next;
        var rooms = next.Rooms.Select(item => new RoomChoice(item.Id, item.Name)).ToList();
        rooms.Insert(0, new(null, "All rooms"));
        if (!roomFilter.Items.Cast<RoomChoice>().SequenceEqual(rooms))
        {
            var selected = SelectedRoom;
            updatingRooms = true;
            roomFilter.BeginUpdate();
            try
            {
                roomFilter.Items.Clear();
                roomFilter.Items.AddRange(rooms.Cast<object>().ToArray());
                roomFilter.SelectedIndex = Math.Max(0, rooms.FindIndex(room => room.Id == selected));
            }
            finally
            {
                roomFilter.EndUpdate();
                updatingRooms = false;
            }
        }

        var ids = next.Devices.Select(item => item.Id).ToHashSet();
        foreach (int id in cards.Keys.Where(id => !ids.Contains(id)).ToArray())
        {
            cards[id].Dispose();
            cards.Remove(id);
        }
        Render();
    }

    private async void ShowActivity(object? sender, EventArgs e)
    {
        if (!Active || openingActivity)
            return;
        openingActivity = true;
        UpdateAvailability();
        int? room = SelectedRoom;
        var token = lifetime.Token;
        try
        {
            using var rows = await Task.Run(() => repository.ReadActivity(userId, room), token);
            if (!Active || token.IsCancellationRequested)
                return;
            using var dialog = new Form
            {
                Text = "Lighting activity",
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(820, 390),
                MinimumSize = new Size(500, 250),
                BackColor = ThemeManager.OriginalBackground(this),
                ForeColor = ThemeManager.OriginalForeground(this),
                Font = Font,
                ShowInTaskbar = false
            };
            using var grid = new BufferedActivityGrid
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                BackgroundColor = dialog.BackColor,
                EnableHeadersVisualStyles = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                DataSource = rows
            };
            grid.DefaultCellStyle.BackColor = dialog.BackColor;
            grid.DefaultCellStyle.ForeColor = dialog.ForeColor;
            grid.ColumnHeadersDefaultCellStyle.BackColor = AppColors.PrimaryPurple;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            dialog.Controls.Add(grid);
            dialog.Controls.Add(new Label
            {
                Dock = DockStyle.Top,
                Padding = new Padding(10, 5, 0, 0),
                Height = 32,
                Text = rows.Rows.Count == 0 ? "No lighting activity for this selection." : "Latest saved activity · up to 100 entries"
            });
            RoundedUIHelper.ApplyToForm(dialog, popup: true);
            dialog.ShowDialog(FindForm());
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (Active)
                SetStatus("Could not load lighting activity.");
        }
        finally
        {
            openingActivity = false;
            if (Active)
                UpdateAvailability();
        }
    }

    private void Render()
    {
        var visible = snapshot.Devices.Where(item => SelectedRoom is null || SelectedRoom == item.RoomId).ToList();
        var visibleIds = visible.Select(item => item.Id).ToHashSet();
        SuspendLayout();
        try
        {
            visibleCards.Clear();
            foreach (var card in cards.Values)
            {
                if (card.Tag is int id && !visibleIds.Contains(id))
                    card.Hide();
            }

            foreach (var item in visible)
            {
                if (!cards.TryGetValue(item.Id, out var card))
                {
                    card = new LightingCardUserControl { Size = templates[0].Size, Tag = item.Id };
                    card.ChangeRequested += RequestChange;
                    cards.Add(item.Id, card);
                    Controls.Add(card);
                }
                var image = RoomImage(item.RoomType);
                if (card.RoomImage != image)
                    card.RoomImage = image;
                card.BindDevice(item, busy);
                card.Show();
                visibleCards.Add(card);
            }

            systemOverview.RefreshDevices(visible);
            ShowVisualization(visible);
            lblSystemOnline.Text = "Lighting devices";
            lblSystemOnlineSub.Text = $"{snapshot.Devices.Count(item => item.Online)} online";
            lblConnected.Text = $"{snapshot.Rooms.Count} rooms · {snapshot.Devices.Count} lights";
            colorControl.BindTargets(visible, restore: !busy);
            SetStatus(!Active ? "Sign in to view your lights." :
                !loaded ? "Loading lights…" : visible.Count == 0
                    ? SelectedRoom is null ? "No lighting devices found." : "No lighting devices in this room."
                    : "");
            UpdateAvailability();
            ArrangeContent();
        }
        finally { ResumeLayout(true); }
    }

    private void ShowVisualization(List<LightingDevice> devices)
    {
        var groups = devices.GroupBy(item => item.RoomId).ToArray();
        var rooms = groups.Select(group =>
        {
            var sample = group.First();
            return new RoomData(sample.Room, "", (int)Math.Round(group.Average(item => item.Online ? item.Brightness : 0),
                    MidpointRounding.AwayFromZero), group.Any(item => item.Online && item.On), false)
            {
                LightColor = ColorTranslator.FromHtml(sample.Color),
                EstimatedLightingWatts = (double)group.Where(item => item.Online)
                    .Sum(item => EnergyConsumptionSimulator.GetLightingWatts(item.Brightness))
            };
        }).ToArray();
        var roomIds = groups.Select(group => group.Key).ToArray();
        var visibleRooms = roomIds.ToHashSet();
        visualizationPanel.ShowSnapshot(rooms, roomIds,
            snapshot.History.AsEnumerable().Reverse().Where(sample => visibleRooms.Contains(sample.RoomId)));
    }

    private Image? RoomImage(string roomType) => (roomType.Trim().ToLowerInvariant() switch
    {
        "bedroom" => templates[1],
        "kitchen" => templates[2],
        "bathroom" => templates[3],
        _ => templates[0]
    }).RoomImage;

    private void UpdateAvailability()
    {
        bool ready = Active && !busy;
        var room = SelectedRoom;
        quickActions.Enabled = ready && snapshot.Devices.Any(item => item.Online);
        colorControl.SetAvailable(ready && snapshot.Devices.Any(item =>
            item.Online && item.SupportsColor && (room is null || item.RoomId == room)));
        roomOn.Enabled = roomOff.Enabled = ready && room.HasValue &&
            snapshot.Devices.Any(item => item.RoomId == room && item.Online);
        roomFilter.Enabled = ready && roomFilter.Items.Count > 0;
        activity.Enabled = ready && loaded && !openingActivity;
        foreach (var item in snapshot.Devices)
        {
            if (cards.TryGetValue(item.Id, out var card))
                card.BindDevice(item, !ready);
        }
    }

    private bool arranging;
    private void ArrangeContent()
    {
        if (arranging || templates.Length == 0)
            return;
        arranging = true;
        SuspendLayout();
        try
        {
            int available = Math.Max(475, ClientSize.Width - 54);
            int headerBottom = 112;
            if (available < 1280)
            {
                pnlSystemOnline.Location = new Point(27, 109);
                pnlTime.Location = new Point(235, 109);
                pnlConnected.Location = new Point(443, 109);
                headerBottom = 194;
            }
            else
            {
                pnlSystemOnline.Location = new Point(688, 27);
                pnlTime.Location = new Point(896, 27);
                pnlConnected.Location = new Point(1104, 27);
            }
            toolbar.SetBounds(27, headerBottom, available, available < 640 ? 76 : 40);
            status.SetBounds(27, toolbar.Bottom + 4, available, Math.Max(30, status.Font.Height + 10));
            int y = status.Bottom + 8;
            int columns = Math.Clamp((available + 20) / 324, 1, 4);
            for (int i = 0; i < visibleCards.Count; i++)
                visibleCards[i].Location = new Point(27 + i % columns * 324, y + i / columns * 508);
            y += ((visibleCards.Count + columns - 1) / columns) * 508;
            int x = 27;
            foreach (Control section in new Control[] { colorControl, quickActions, systemOverview })
            {
                if (x != 27 && x + section.Width > 27 + available)
                {
                    x = 27;
                    y += 300;
                }
                section.Location = new Point(x, y);
                x += section.Width + 20;
            }
            visualizationPanel.SetBounds(27, y + 300, available, 480);
            Height = visualizationPanel.Bottom + 30;
        }
        finally
        {
            ResumeLayout(true);
            arranging = false;
        }
    }

    private void SetStatus(string value)
    {
        if (status.Text != value)
            status.Text = value;
        status.Visible = value.Length != 0;
    }

    private void UpdateClock()
    {
        lblTime.Text = DateTime.Now.ToString("h:mm tt", CultureInfo.InvariantCulture);
        lblDate.Text = DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
    }

    private void timerClock_Tick(object sender, EventArgs e) => UpdateClock();
}
