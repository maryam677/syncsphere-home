using Microsoft.Data.SqlClient;
using Smarthome_net9;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class DeviceDetailsForm : Form
    {
        private readonly Button editButton;
        private readonly Button powerButton;

        public DeviceDetailsForm()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);
            CancelButton = btnClose;
            editButton = new Button
            {
                Location = new Point(lblDeviceName.Left, btnClose.Top),
                Size = new Size(94, 29),
                BackColor = Color.DarkSlateBlue,
                FlatStyle = FlatStyle.Flat,
                Text = "Edit",
                TabIndex = 3
            };
            powerButton = new Button
            {
                Location = new Point(editButton.Right + 10, btnClose.Top),
                Size = new Size(110, 29),
                BackColor = Color.DarkSlateBlue,
                FlatStyle = FlatStyle.Flat,
                Text = "Set Power",
                TabIndex = 4
            };
            editButton.FlatAppearance.BorderSize = 0;
            powerButton.FlatAppearance.BorderSize = 0;
            Controls.Add(editButton);
            Controls.Add(powerButton);
            foreach (Label label in new[] { lblDeviceName, lblType, lblRoom, lblConnection })
            {
                label.AutoSize = false;
                label.AutoEllipsis = true;
                label.Size = new Size(ClientSize.Width - 2 * label.Left, label.Font.Height + 4);
            }
        }

        internal DeviceDetailsForm(DeviceRecord device, IReadOnlyList<DeviceRoom> rooms) : this()
        {
            lblDeviceName.Text = device.Name;
            lblRoom.Text = $"Room: {device.Room.Name}";
            lblType.Text = $"Device Type: {device.Type}";
            lblConnection.Text = $"Connection: {device.Connection}";
            lblDeviceStatus.Text = device.IsOnline ? "\u25CF Online" : "\u25CF Offline";
            lblDeviceStatus.ForeColor = device.IsOnline
                ? Color.FromArgb(90, 220, 150)
                : Color.FromArgb(240, 120, 120);
            lblcontrol.Text = device.IsOn ? "Power: On" : "Power: Off";
            powerButton.Enabled = device.IsOnline;
            editButton.Click += (_, _) => EditDevice(device, rooms);
            powerButton.Click += (_, _) => ChangePower(device);
        }

        private void EditDevice(DeviceRecord device, IReadOnlyList<DeviceRoom> rooms)
        {
            using var form = new AddDeviceForm(rooms, device);
            if (form.ShowDialog(this) == DialogResult.OK)
                DialogResult = DialogResult.OK;
        }

       
        private async void ChangePower(DeviceRecord device)
        {
            using var form = new DevicePopup(device.Name, device.Room.Name, device.IsOn);
            if (form.ShowDialog(this) != DialogResult.OK || form.IsOn == device.IsOn)
                return;

            powerButton.Enabled = false;
            try
            {
                if (DeviceNetworkSync.UseServer)
                    await DeviceNetworkSync.SetPowerAsync(device.DeviceId, form.IsOn, device.Room.RoomId);
                else if (DeviceRepository.SetPower(device, form.IsOn))
                    MessageBox.Show(this, "Device power saved locally. The server is disconnected.", Text);
                else
                    throw new InvalidOperationException("The device status changed or the device is unavailable.");

                if (!IsDisposed)
                    DialogResult = DialogResult.OK;
            }
            catch (Exception ex) when (ex is SqlException or IOException or InvalidOperationException or TimeoutException)
            {
                if (!IsDisposed)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.Retry;
                }
            }
        }

        private void ShowDatabaseError(string message, SqlException exception)
        {
            MessageBox.Show(this, $"{message} {exception.Message}", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
