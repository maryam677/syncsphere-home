using WinFormsApp2.classes;
using WinFormsApp2.Controls;

namespace WinFormsApp2.Popups;

internal sealed class RoomDetailsForm : Form
{
    private readonly Label heading = new();
    private readonly ListView rows = new();
    private readonly Button close = new();
    private readonly Button confirm = new();
    private readonly int? watchedRoomId;
    private readonly string? watchedRoomName;
    private readonly string? watchedRoomType;
    private readonly List<DeviceRecord>? watchedDevices;
    private readonly bool subscribedToDeviceUpdates;

    private RoomDetailsForm(string title, string description)
    {
        Text = title;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(780, 460);
        MinimumSize = new Size(570, 360);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = RoomsTheme.Page;
        ForeColor = Color.White;

        heading.Text = description;
        heading.Bounds = new Rectangle(20, 16, 740, 66);
        heading.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        rows.Bounds = new Rectangle(20, 88, 740, 309);
        rows.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        rows.BackColor = RoomsTheme.Card;
        rows.ForeColor = Color.White;
        rows.View = View.Details;
        rows.FullRowSelect = true;
        rows.HeaderStyle = ColumnHeaderStyle.Nonclickable;

        close.Text = "Close";
        close.DialogResult = DialogResult.Cancel;
        close.Bounds = new Rectangle(644, 410, 116, 34);
        close.BackColor = RoomsTheme.Card;
        close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        close.FlatStyle = FlatStyle.Flat;
        CancelButton = close;
        Controls.AddRange([heading, rows, close]);
        RoundedUIHelper.ApplyToForm(this, popup: true);
    }

    internal RoomDetailsForm(RoomSummary room, IReadOnlyList<DeviceRecord> devices)
        : this("Room Details", BuildRoomSummaryText(room.Name, room.Type, devices))
    {
        watchedRoomId = room.Id;
        watchedRoomName = room.Name;
        watchedRoomType = room.Type;
        watchedDevices = devices.ToList();

        rows.Columns.Add("Device", 250);
        rows.Columns.Add("Type", 160);
        rows.Columns.Add("Connection", 120);
        rows.Columns.Add("Availability", 100);
        rows.Columns.Add("Power", 90);
        rows.Items.AddRange(watchedDevices.Select(device => new ListViewItem(
            [device.Name, device.Type, device.Connection, device.IsOnline ? "Online" : "Offline",
                device.IsOn ? "On" : "Off"])
        {
            Tag = device.DeviceId
        }).ToArray());

        SecurityNetworkingService.Instance.DeviceUpdateReceived += OnDeviceUpdateReceived;
        subscribedToDeviceUpdates = true;
        Disposed += OnDetailsFormDisposed;
    }

    private void OnDetailsFormDisposed(object? sender, EventArgs e)
    {
        Disposed -= OnDetailsFormDisposed;
        if (subscribedToDeviceUpdates)
            SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnDeviceUpdateReceived;
    }

    private static string BuildRoomSummaryText(string name, string type, IReadOnlyList<DeviceRecord> devices) =>
        $"\"{name}\" — {type}\n" +
        $"{devices.Count} devices · {devices.Count(device => device.IsOnline)} online · " +
        $"{devices.Count(device => device.IsOn)} powered on";

    private void OnDeviceUpdateReceived(DeviceUpdatePayload update)
    {
        UiThreadHelper.RunSafe(this, () => ApplyLiveDeviceUpdate(update));
    }

    private void ApplyLiveDeviceUpdate(DeviceUpdatePayload update)
    {
        if (watchedDevices == null || update.DeviceId is not int targetDeviceId)
            return;

        if (watchedRoomId.HasValue && update.RoomId.HasValue && update.RoomId.Value != watchedRoomId.Value)
            return;

        int index = watchedDevices.FindIndex(device => device.DeviceId == targetDeviceId);
        if (index < 0)
            return;

        DeviceRecord current = watchedDevices[index];
        bool nextIsOn = update.IsOn ?? current.IsOn;
        bool nextIsOnline = update.IsOnline ?? current.IsOnline;
        DeviceRecord updated = current with { IsOn = nextIsOn, IsOnline = nextIsOnline };
        watchedDevices[index] = updated;

        foreach (ListViewItem item in rows.Items)
        {
            if (item.Tag is int id && id == targetDeviceId)
            {
                if (item.SubItems.Count >= 5)
                {
                    item.SubItems[3].Text = updated.IsOnline ? "Online" : "Offline";
                    item.SubItems[4].Text = updated.IsOn ? "On" : "Off";
                }
                break;
            }
        }

        if (watchedRoomName != null && watchedRoomType != null)
            heading.Text = BuildRoomSummaryText(watchedRoomName, watchedRoomType, watchedDevices);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (subscribedToDeviceUpdates)
            SecurityNetworkingService.Instance.DeviceUpdateReceived -= OnDeviceUpdateReceived;
        base.OnFormClosed(e);
    }

    internal RoomDetailsForm(RoomDeletePreview preview)
        : this("Delete Room", $"Permanently delete \"{preview.Name}\" (room #{preview.RoomId}) and the " +
            $"{preview.Records.Count:N0} records listed below? Parent routines, schedules, and execution history are preserved.")
    {
        rows.Columns.Add("Record type", 140);
        rows.Columns.Add("ID", 70);
        rows.Columns.Add("Record details", 510);
        rows.Items.AddRange(preview.Records.Select(record => new ListViewItem(
            [record.Table, record.Id.ToString(), record.Description])).ToArray());
        close.Text = "Cancel";
        confirm.Text = "Delete permanently";
        confirm.DialogResult = DialogResult.Yes;
        confirm.Bounds = new Rectangle(480, 410, 152, 34);
        confirm.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        confirm.FlatStyle = FlatStyle.Flat;
        confirm.BackColor = Color.FromArgb(100, 40, 55);
        Controls.Add(confirm);
        ActiveControl = close;
    }
}
