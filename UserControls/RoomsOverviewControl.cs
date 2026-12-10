using System.ComponentModel;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.Controls;
using WinFormsApp2.Popups;

namespace WinFormsApp2;

public partial class RoomsOverviewControl : UserControl
{
    private readonly Panel cardsHost = new();
    private readonly RoomEnergyChart energyChart = new();
    private readonly DeviceStatusDonut statusDonut = new();
    private readonly AddRoomButton addButton = new();
    private readonly TextBox search = new();
    private readonly ComboBox typeFilter = new();
    private readonly Label roomCount = new();
    private readonly Label empty = new();
    private List<RoomSummary> rooms = [];
    private List<DeviceRecord> deviceList = [];
    private ILookup<int, DeviceRecord> devices = Array.Empty<DeviceRecord>().ToLookup(device => device.Room.RoomId);
    private bool refreshing;
    private bool loadFailed;
    private int pendingNetworkReload;
    private int networkReloadQueued;
    private string? networkNotice;

    public RoomsOverviewControl()
    {
        InitializeComponent();
        DoubleBuffered = true;
        BackColor = RoomsTheme.Page;
        ForeColor = Color.White;
        AutoScroll = true;
        cardsHost.BackColor = RoomsTheme.Page;

        search.PlaceholderText = "Search rooms";
        search.AccessibleName = "Search rooms by name";
        search.BackColor = RoomsTheme.Card;
        search.ForeColor = ForeColor;
        search.BorderStyle = BorderStyle.FixedSingle;
        typeFilter.AccessibleName = "Filter by room type";
        typeFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        typeFilter.FlatStyle = FlatStyle.Flat;
        typeFilter.BackColor = RoomsTheme.Card;
        typeFilter.ForeColor = ForeColor;
        typeFilter.Items.Add("All room types");
        typeFilter.SelectedIndex = 0;
        roomCount.ForeColor = RoomsTheme.Muted;
        empty.ForeColor = RoomsTheme.Muted;
        empty.AutoSize = true;
        empty.Location = new Point(16, 14);
        cardsHost.Controls.Add(empty);

        Controls.AddRange([energyChart, statusDonut, cardsHost, search, typeFilter, roomCount, addButton]);
        addButton.AccessibleName = "Add Room";
        addButton.Click += (_, _) => EditRoom(null);
        search.TextChanged += (_, _) => RenderCards();
        typeFilter.SelectedIndexChanged += (_, _) => RenderCards();
        Resize += (_, _) => LayoutDashboard();
        Paint += PaintHeader;
        SubscribeToRoomNetworking();
        LayoutDashboard();
    }

    private void SubscribeToRoomNetworking()
    {
        if (LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        SecurityNetworkingService.Instance.Initialize();
        SecurityNetworkingService.Instance.DeviceUpdateReceived += OnNetworkDeviceUpdateReceived;
        SecurityNetworkingService.Instance.ConnectionStatusChanged += OnNetworkConnectionStatusChanged;
        SecurityNetworkingService.Instance.ConnectionErrorOccurred += OnNetworkConnectionErrorOccurred;
        Disposed += OnRoomsOverviewDisposed;
    }

    private void OnRoomsOverviewDisposed(object? sender, EventArgs e)
    {
        Disposed -= OnRoomsOverviewDisposed;
        SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnNetworkDeviceUpdateReceived;
        SecurityNetworkingService.Instance.ConnectionStatusChanged -= OnNetworkConnectionStatusChanged;
        SecurityNetworkingService.Instance.ConnectionErrorOccurred -= OnNetworkConnectionErrorOccurred;
    }

    private void OnNetworkDeviceUpdateReceived(DeviceUpdatePayload update)
    {
        UiThreadHelper.RunSafe(this, () =>
        {
            ApplyDeviceUpdateInMemory(update);
            networkNotice = string.IsNullOrWhiteSpace(update.Message)
                ? $"Device updated at {update.Timestamp:HH:mm:ss}"
                : update.Message;
            Invalidate(new Rectangle(0, 0, Width, 72));
            ScheduleBackgroundReload();
        });
    }

    private void OnNetworkConnectionStatusChanged(bool isConnected, string statusText)
    {
        UiThreadHelper.RunSafe(this, () =>
        {
            if (isConnected)
                networkNotice = null;
            Invalidate(new Rectangle(0, 0, Width, 72));
        });
    }

    private void OnNetworkConnectionErrorOccurred(NetworkErrorInfo error)
    {
        UiThreadHelper.RunSafe(this, () =>
        {
            networkNotice = $"{error.Context}: {error.Message}";
            Invalidate(new Rectangle(0, 0, Width, 72));
        });
    }

    private void ApplyDeviceUpdateInMemory(DeviceUpdatePayload update)
    {
        if (update.DeviceId is not int targetDeviceId || deviceList.Count == 0)
            return;

        int deviceIndex = deviceList.FindIndex(item => item.DeviceId == targetDeviceId);
        if (deviceIndex < 0)
            return;

        DeviceRecord current = deviceList[deviceIndex];
        bool nextIsOn = update.IsOn ?? current.IsOn;
        bool nextIsOnline = update.IsOnline ?? current.IsOnline;

        if (nextIsOn == current.IsOn && nextIsOnline == current.IsOnline)
            return;

        deviceList[deviceIndex] = current with { IsOn = nextIsOn, IsOnline = nextIsOnline };
        devices = deviceList.ToLookup(device => device.Room.RoomId);

        int roomId = current.Room.RoomId;
        int roomIndex = rooms.FindIndex(room => room.Id == roomId);
        if (roomIndex >= 0)
        {
            var roomDevices = devices[roomId].ToArray();
            rooms[roomIndex] = rooms[roomIndex] with
            {
                Devices = roomDevices.Length,
                Online = roomDevices.Count(device => device.IsOnline),
                PoweredOn = roomDevices.Count(device => device.IsOn)
            };
        }

        statusDonut.SetCounts(rooms.Sum(room => room.PoweredOn), rooms.Sum(room => room.Devices - room.PoweredOn));
        RenderCards();
    }

    private void ScheduleBackgroundReload()
    {
        if (!UserSession.IsLoggedIn || IsDisposed || Disposing)
            return;

        if (Interlocked.Exchange(ref pendingNetworkReload, 1) != 0)
        {
            Interlocked.Exchange(ref networkReloadQueued, 1);
            return;
        }

        int userId = UserSession.UserID;
        _ = Task.Run(() =>
        {
            try
            {
                var loadedRooms = RoomRepository.LoadRooms();
                var loadedDevices = DeviceRepository.LoadDevices();

                UiThreadHelper.RunSafe(this, () =>
                {
                    if (UserSession.UserID == userId)
                        ApplyLoadedRooms(loadedRooms, loadedDevices);
                });
            }
            catch (SqlException ex)
            {
                System.Diagnostics.Debug.WriteLine($"Background room sync failed: {ex.Message}");
            }
            catch (InvalidOperationException)
            {
                // Signed-in user session changed while reloading.
            }
            finally
            {
                Interlocked.Exchange(ref pendingNetworkReload, 0);
                if (Interlocked.Exchange(ref networkReloadQueued, 0) != 0 &&
                    !IsDisposed && !Disposing && UserSession.UserID == userId)
                {
                    ScheduleBackgroundReload();
                }
            }
        });
    }

    private void ApplyLoadedRooms(List<RoomSummary> loadedRooms, List<DeviceRecord> loadedDevices)
    {
        refreshing = true;
        loadFailed = false;
        try
        {
            string? previousType = typeFilter.SelectedIndex > 0 ? typeFilter.SelectedItem as string : null;
            rooms = loadedRooms;
            deviceList = loadedDevices;
            devices = deviceList.ToLookup(device => device.Room.RoomId);

            typeFilter.Items.Clear();
            typeFilter.Items.Add("All room types");
            string[] types = rooms.Select(room => room.Type).Distinct(StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(type => type, StringComparer.CurrentCultureIgnoreCase).ToArray();
            typeFilter.Items.AddRange(types.Cast<object>().ToArray());
            typeFilter.SelectedIndex = Array.FindIndex(types,
                type => string.Equals(type, previousType, StringComparison.CurrentCultureIgnoreCase)) + 1;
        }
        finally
        {
            refreshing = false;
        }

        addButton.Enabled = UserSession.IsLoggedIn && !loadFailed;
        energyChart.SetRows(rooms.Select(room => (room.Name, (double)room.EnergyKwh)).ToArray());
        statusDonut.SetCounts(rooms.Sum(room => room.PoweredOn), rooms.Sum(room => room.Devices - room.PoweredOn));
        RenderCards();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode && LicenseManager.UsageMode != LicenseUsageMode.Designtime)
            ReloadRooms();
    }

    internal void RefreshSimulatedEnergy()
    {
        if (!UserSession.IsLoggedIn)
            return;

        try
        {
            var latest = RoomRepository.LoadRooms();
            energyChart.SetRows(latest.Select(room => (room.Name, (double)room.EnergyKwh)).ToArray());
            statusDonut.SetCounts(latest.Sum(room => room.PoweredOn), latest.Sum(room => room.Devices - room.PoweredOn));
        }
        catch (SqlException ex)
        {
            System.Diagnostics.Debug.WriteLine($"Could not refresh room energy. {ex}");
        }
    }

    private void ReloadRooms()
    {
        refreshing = true;
        loadFailed = false;
        try
        {
            string? previousType = typeFilter.SelectedIndex > 0 ? typeFilter.SelectedItem as string : null;
            rooms = UserSession.IsLoggedIn ? RoomRepository.LoadRooms() : [];
            deviceList = UserSession.IsLoggedIn ? DeviceRepository.LoadDevices() : [];
            devices = deviceList.ToLookup(device => device.Room.RoomId);
            typeFilter.Items.Clear();
            typeFilter.Items.Add("All room types");
            string[] types = rooms.Select(room => room.Type).Distinct(StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(type => type, StringComparer.CurrentCultureIgnoreCase).ToArray();
            typeFilter.Items.AddRange(types.Cast<object>().ToArray());
            typeFilter.SelectedIndex = Array.FindIndex(types,
                type => string.Equals(type, previousType, StringComparison.CurrentCultureIgnoreCase)) + 1;
        }
        catch (SqlException ex)
        {
            loadFailed = true;
            rooms = [];
            deviceList = [];
            devices = Array.Empty<DeviceRecord>().ToLookup(device => device.Room.RoomId);
            ShowDatabaseError("Could not load rooms.", ex);
        }
        finally
        {
            refreshing = false;
        }

        addButton.Enabled = UserSession.IsLoggedIn && !loadFailed;
        energyChart.SetRows(rooms.Select(room => (room.Name, (double)room.EnergyKwh)).ToArray());
        statusDonut.SetCounts(rooms.Sum(room => room.PoweredOn), rooms.Sum(room => room.Devices - room.PoweredOn));
        RenderCards();
    }

    private void EditRoom(RoomSummary? room)
    {
        if (!UserSession.IsLoggedIn)
            return;
        using var dialog = room is null ? new AddRoomForm() : new AddRoomForm(room);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            ReloadRooms();
    }

    private void ShowDetails(RoomSummary room)
    {
        try
        {
            var current = RoomRepository.LoadRooms().Find(candidate => candidate.Id == room.Id);
            if (current is null)
            {
                ReloadRooms();
                return;
            }
            using var dialog = new RoomDetailsForm(current, DeviceRepository.LoadDevices(room.Id));
            dialog.ShowDialog(FindForm());
        }
        catch (SqlException ex)
        {
            ShowDatabaseError("Could not load room details.", ex);
        }
    }

    private void DeleteRoom(RoomSummary room)
    {
        try
        {
            var preview = RoomRepository.PreviewDelete(room.Id);
            if (preview is null)
            {
                MessageBox.Show(this, "The room is no longer available.", "Delete Room");
                ReloadRooms();
                return;
            }
            if (preview.Records.Any(record => record.Shared))
            {
                ShowSharedDependencyWarning();
                return;
            }

            using var dialog = new RoomDetailsForm(preview);
            if (dialog.ShowDialog(FindForm()) != DialogResult.Yes)
                return;
            switch (RoomRepository.Delete(preview))
            {
                case RoomDeleteResult.Changed:
                    MessageBox.Show(this, "The room or its related records changed. Review the current list before deleting.", "Delete Room");
                    ReloadRooms();
                    break;
                case RoomDeleteResult.SharedDependency:
                    ShowSharedDependencyWarning();
                    break;
                case RoomDeleteResult.Unavailable:
                    MessageBox.Show(this, "The room is no longer available.", "Delete Room");
                    ReloadRooms();
                    break;
                case RoomDeleteResult.Deleted:
                    ReloadRooms();
                    break;
            }
        }
        catch (SqlException ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            string message = ex.Number switch
            {
                547 => "A related record still references this room. No records were deleted. Refresh the room and try again.",
                1205 or -2 => "The database is busy. No records were deleted. Please try again.",
                _ => "Could not confirm the room deletion. Refresh Rooms before trying again."
            };
            MessageBox.Show(this, message, "Delete Room", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowSharedDependencyWarning() => MessageBox.Show(this,
        "This room cannot be deleted because a related record also belongs to another room or account.",
        "Delete Room", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private void RenderCards()
    {
        if (refreshing)
            return;

        string query = search.Text.Trim();
        string? type = typeFilter.SelectedIndex > 0 ? typeFilter.SelectedItem as string : null;
        var visible = rooms.Where(room => room.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
            (type is null || string.Equals(type, room.Type, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        cardsHost.SuspendLayout();
        try
        {
            foreach (Control card in cardsHost.Controls.OfType<RoomCardControl>().ToArray())
                card.Dispose();
            foreach (var room in visible)
                cardsHost.Controls.Add(CreateCard(room));

            empty.Text = loadFailed ? "Rooms could not be loaded." : !UserSession.IsLoggedIn ? "Sign in to view your rooms."
                : rooms.Count == 0 ? "No rooms yet." : "No rooms match your search and filter.";
            empty.Visible = visible.Length == 0;
            roomCount.Text = $"{visible.Length} of {rooms.Count} rooms";
        }
        finally
        {
            cardsHost.ResumeLayout(false);
        }
        LayoutDashboard();
    }

    private RoomCardControl CreateCard(RoomSummary room)
    {
        var groups = devices[room.Id].GroupBy(device => GetGlyph(device.Type))
            .Select(group => (Glyph: group.Key, Devices: group.ToArray())).ToArray();
        var card = new RoomCardControl
        {
            RoomName = room.Name,
            RoomType = room.Type,
            DeviceCount = room.Devices,
            OnlineCount = room.Online,
            PoweredOnCount = room.PoweredOn,
            Photo = GetPhoto(room.Type),
            Marks = groups.Select(group => new RoomDevice(group.Glyph, group.Devices.Length,
                group.Devices.Any(device => device.IsOn))).ToArray(),
            Tag = room
        };
        card.PowerRequested += index => SetGroupPower(room.Id, groups[index].Devices);
        card.DetailsRequested += (_, _) => ShowDetails(room);
        card.EditRequested += (_, _) => EditRoom(room);
        card.DeleteRequested += (_, _) => DeleteRoom(room);
        return card;
    }

    private bool groupPowerPending;

    private async void SetGroupPower(int roomId, DeviceRecord[] group)
    {
        if (groupPowerPending)
            return;

        var online = group.Where(device => device.IsOnline).ToArray();
        if (online.Length == 0)
        {
            MessageBox.Show(this, "These devices are offline.", "Room Devices");
            return;
        }

        groupPowerPending = true;
        try
        {
            bool targetState = online.Any(device => !device.IsOn);
            var ids = online.Select(device => device.DeviceId);
            if (DeviceNetworkSync.UseServer)
            {
                await DeviceNetworkSync.SetGroupPowerAsync(ids, targetState, roomId);
                networkNotice = "Room device power confirmed by server.";
            }
            else
            {
                RoomRepository.SetPower(roomId, ids, targetState);
                networkNotice = "Room device power saved locally.";
            }
        }
        catch (Exception ex) when (ex is SqlException or IOException or InvalidOperationException or TimeoutException)
        {
            if (!IsDisposed)
                MessageBox.Show(this, ex.Message, "Room Devices", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            groupPowerPending = false;
            if (!IsDisposed && !Disposing)
                ReloadRooms();
        }
    }

    private static RoomPhotoKind GetPhoto(string type) => type.Trim().ToUpperInvariant() switch
    {
        "BEDROOM" or "MASTER BEDROOM" or "GUEST BEDROOM" => RoomPhotoKind.Bedroom,
        "KITCHEN" => RoomPhotoKind.Kitchen,
        "BATHROOM" or "RESTROOM" => RoomPhotoKind.Bathroom,
        "OFFICE" or "HOME OFFICE" => RoomPhotoKind.Office,
        "KIDS ROOM" or "CHILDREN'S ROOM" => RoomPhotoKind.Kids,
        _ => RoomPhotoKind.Living
    };

    private static RoomDeviceGlyph GetGlyph(string type) => type.Trim().ToUpperInvariant() switch
    {
        "TV" or "SMART TV" or "ENTERTAINMENT" => RoomDeviceGlyph.Screen,
        "AC" or "SMART AC" or "AIR CONDITIONER" => RoomDeviceGlyph.Snowflake,
        "TEMPERATURE" or "THERMOSTAT" or "SMART THERMOSTAT" => RoomDeviceGlyph.Thermo,
        "CAMERA" or "SECURITY CAMERA" => RoomDeviceGlyph.Camera,
        "FAN" or "SMART FAN" => RoomDeviceGlyph.Fan,
        "FRIDGE" or "REFRIGERATOR" => RoomDeviceGlyph.Fridge,
        "LIGHT" or "LIGHTING" or "SMART LIGHT" or "SMART BULB" => RoomDeviceGlyph.Bulb,
        _ => RoomDeviceGlyph.Faucet
    };

    private void LayoutDashboard()
    {
        const int pad = 16;
        const int gap = 12;
        const int header = 106;
        const int cardHeight = 176;
        const int minimumCardWidth = 340;
        Point scroll = AutoScrollPosition;
        int width = Math.Max(425, ClientSize.Width - pad * 2);
        int columns = Math.Clamp((width + gap) / (minimumCardWidth + gap), 1, 3);
        var cards = cardsHost.Controls.OfType<RoomCardControl>().ToArray();
        int rows = (cards.Length + columns - 1) / columns;
        int cardsHeight = rows == 0 ? 48 : rows * cardHeight + (rows - 1) * gap;

        addButton.SetBounds(pad + width - 148 + scroll.X, 12 + scroll.Y, 148, 40);
        search.SetBounds(pad + scroll.X, 66 + scroll.Y, 156, search.Height);
        typeFilter.SetBounds(pad + 164 + scroll.X, 66 + scroll.Y, 168, typeFilter.Height);
        roomCount.SetBounds(pad + 344 + scroll.X, 66 + scroll.Y, Math.Max(0, width - 344), 24);
        cardsHost.SetBounds(pad + scroll.X, header + scroll.Y, width, cardsHeight);
        int cardWidth = (width - gap * (columns - 1)) / columns;
        for (int index = 0; index < cards.Length; index++)
        {
            cards[index].SetBounds(index % columns * (cardWidth + gap),
                index / columns * (cardHeight + gap), cardWidth, cardHeight);
        }

        int chartTop = header + cardsHeight + gap;
        int chartHeight = Math.Max(210, ClientSize.Height - chartTop - pad);
        bool stack = width < 540;
        int chartWidth = stack ? width : (int)((width - gap) * 0.64);
        energyChart.SetBounds(pad + scroll.X, chartTop + scroll.Y, chartWidth, chartHeight);
        statusDonut.SetBounds(pad + scroll.X + (stack ? 0 : chartWidth + gap),
            chartTop + scroll.Y + (stack ? chartHeight + gap : 0), stack ? width : width - chartWidth - gap, chartHeight);
    }

    private void PaintHeader(object? sender, PaintEventArgs e)
    {
        int y = AutoScrollPosition.Y;
        TextRenderer.DrawText(e.Graphics, "Rooms Overview", RoomsTheme.Title,
            new Rectangle(16, y + 8, Math.Max(0, Width - 190), 32), ThemeManager.Text(Color.White, BackColor),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        string liveState = SecurityNetworkingService.Instance.IsConnected
            ? (string.IsNullOrWhiteSpace(networkNotice) ? "Live sync connected" : networkNotice)
            : "Server offline (Local DB)";
        TextRenderer.DrawText(e.Graphics,
            $"Manage your rooms, view devices, and monitor energy consumption. · {liveState}",
            RoomsTheme.Subtitle,
            new Rectangle(18, y + 40, Math.Max(0, Width - 190), 22), ThemeManager.Text(RoomsTheme.Muted, BackColor),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }

    private void ShowDatabaseError(string message, SqlException exception) =>
        MessageBox.Show(this, $"{message} {exception.Message}", "Rooms",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
}
