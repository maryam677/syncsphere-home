using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Smarthome_net9
{
    public partial class DevicePopup : Form
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsOn { get; private set; }

        public DevicePopup()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);
            btnon.Click += btnOn_Click;
            btnoff.Click += btnOff_Click;
            CancelButton = btnclose;

            foreach (Label label in new[] { lblname, lblroom })
            {
                label.AutoSize = false;
                label.AutoEllipsis = true;
                label.Width = ClientSize.Width - label.Left - 12;
            }

            Paint += (_, e) =>
            {
                using var border = new Pen(ThemeManager.Line(Color.MediumPurple));
                e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            };
        }

        public DevicePopup(string deviceName, string room, bool currentState) : this()
        {
            lblname.Text = deviceName;
            lblroom.Text = room;
            IsOn = currentState;
            UpdateButtons();

        }

        private void UpdateButtons()
        {
            btnon.BackColor = IsOn ? Color.MediumPurple : Color.Transparent;
            btnoff.BackColor = !IsOn ? Color.MediumPurple : Color.Transparent;
        }

        private void btnOn_Click(object? sender, EventArgs e)
        {
            IsOn = true;
            DialogResult = DialogResult.OK;
        }

        private void btnOff_Click(object? sender, EventArgs e)
        {
            IsOn = false;
            DialogResult = DialogResult.OK;
        }

       
    }
}
