using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class AddDeviceForm : Form
    {
        private readonly int? deviceId;

        public AddDeviceForm()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);
            AcceptButton = btnAddDevice;
            CancelButton = btnCancel;
            txtDeviceName.MaxLength = 100;
            cmbDeviceType.MaxLength = 50;
            cmbConnection.MaxLength = 50;
            cmbDeviceType.Items.Insert(0, "Lighting");
            cmbDeviceType.Items.Insert(1, "Temperature");
            cmbDeviceType.Items.Insert(2, "Entertainment");
            cmbDeviceType.Items.Insert(3, "Security");
            cmbRoom.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbRoom.DisplayMember = nameof(DeviceRoom.Name);
            cmbConnection.Text = "Wi-Fi";
            btnAddDevice.Click += SaveDevice;
        }

        internal AddDeviceForm(IReadOnlyList<DeviceRoom> rooms, DeviceRecord? device = null) : this()
        {
            cmbRoom.Items.AddRange(rooms.Cast<object>().ToArray());

            if (device is null)
                return;

            deviceId = device.DeviceId;
            Text = lblTitle.Text = "Edit Device";
            lblSubtitle.Text = "Update this device's settings";
            btnAddDevice.Text = "Save Changes";
            txtDeviceName.Text = device.Name;
            cmbDeviceType.Text = device.Type;
            cmbConnection.Text = device.Connection;
            cmbRoom.SelectedItem = rooms.FirstOrDefault(room => room.RoomId == device.Room.RoomId);
        }

        private void SaveDevice(object? sender, EventArgs e)
        {
            if (cmbRoom.SelectedItem is not DeviceRoom room)
            {
                MessageBox.Show(this, "Select a room.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                cmbRoom.Focus();
                return;
            }

            try
            {
                var input = new DeviceInput(room.RoomId, txtDeviceName.Text,
                    cmbDeviceType.Text, cmbConnection.Text);
                if (!DeviceRepository.Save(input, deviceId))
                {
                    MessageBox.Show(this, "Check that the room and device are available and the name is unique in this room.", Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                DialogResult = DialogResult.OK;
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (SqlException ex)
            {
                MessageBox.Show(this, $"Could not save the device. {ex.Message}", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
