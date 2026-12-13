using System.ComponentModel;

namespace WinFormsApp2.Popups;

public partial class AddRoomForm : Form
{
    private readonly int? roomId;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string RoomName { get; private set; } = string.Empty;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string RoomType { get; private set; } = string.Empty;

    public AddRoomForm()
    {
        InitializeComponent();
        WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);
        cmbRoomType.SelectedIndex = 0;
        txtRoomName.MaxLength = 100;
    }

    internal AddRoomForm(RoomSummary room) : this()
    {
        roomId = room.Id;
        Text = lblTitle.Text = "Edit Room";
        btnAdd.Text = "Save";
        txtRoomName.Text = room.Name;
        if (!cmbRoomType.Items.Contains(room.Type))
            cmbRoomType.Items.Add(room.Type);
        cmbRoomType.SelectedItem = room.Type;
    }

    private void Add_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(txtRoomName.Text))
        {
            MessageBox.Show(this, "Please enter a room name.", "Add Room",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            txtRoomName.Focus();
            return;
        }

        try
        {
            RoomName = txtRoomName.Text.Trim();
            RoomType = cmbRoomType.Text;
            if (!RoomRepository.Save(roomId, RoomName, RoomType))
            {
                MessageBox.Show(this, "Choose a unique room name and check that the room is still available.", Text);
                return;
            }
            DialogResult = DialogResult.OK;
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            MessageBox.Show(this, $"Could not save the room. {ex.Message}", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
