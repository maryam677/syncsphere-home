using System;
using System.Drawing;
using System.Windows.Forms;
using WinFormsApp2.classes;
using WinFormsApp2.Controls;

namespace WinFormsApp2.Forms
{
    // Dialog that lets the user change the settings of one room.
    public partial class RoomSettingsForm : Form
    {
        private RoomData? room;
        private Color selectedColor = AppColors.PrimaryPurple;

        public RoomSettingsForm()
        {
            InitializeComponent();
            DoubleBuffered = true;
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);
        }

        // Fill the form with the values of the room
        public void LoadRoom(RoomData roomToEdit)
        {
            room = roomToEdit;

            txtRoomName.Text = room.Name;
            trackBrightness.Value = room.Brightness;
            lblBrightnessValue.Text = room.Brightness + "%";

            selectedColor = room.LightColor;
            ColorSwatchButton[] swatches = GetSwatches();
            foreach (ColorSwatchButton swatch in swatches)
            {
                swatch.Selected = swatch.SwatchColor.ToArgb() == selectedColor.ToArgb();
            }
        }

        internal void LoadDevice(RoomData draft, bool supportsColor)
        {
            LoadRoom(draft);
            txtRoomName.ReadOnly = true;
            lblRoomName.Text = "Device Name";
            foreach (var swatch in GetSwatches())
                swatch.Enabled = supportsColor;
        }

        private ColorSwatchButton[] GetSwatches()
        {
            return new ColorSwatchButton[]
            {
                swatchPurple, swatchBlue, swatchCyan, swatchGreen, swatchYellow, swatchOrange, swatchPink
            };
        }

        private void trackBrightness_Scroll(object sender, EventArgs e)
        {
            lblBrightnessValue.Text = trackBrightness.Value + "%";
        }

        private void Swatch_Click(object sender, EventArgs e)
        {
            ColorSwatchButton clicked = (ColorSwatchButton)sender;
            selectedColor = clicked.SwatchColor;

            foreach (ColorSwatchButton swatch in GetSwatches())
            {
                swatch.Selected = (swatch == clicked);
            }
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            if (room != null)
            {
                if (txtRoomName.Text.Trim() != "")
                {
                    room.Name = txtRoomName.Text.Trim();
                }
                room.SetBrightness(trackBrightness.Value);
                room.LightColor = selectedColor;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }
}
