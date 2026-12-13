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
            int gap = WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(this, 12);
            int buttonWidth = (ClientSize.Width - gap * 3) / 2;
            int buttonHeight = Math.Max(btnon.Font.Height + 12, btnon.Height);
            int top = lblroom.Bottom + gap;
            btnon.SetBounds(gap, top, buttonWidth, buttonHeight);
            btnoff.SetBounds(btnon.Right + gap, top, buttonWidth, buttonHeight);
            btnclose.SetBounds(gap, btnon.Bottom + gap, ClientSize.Width - gap * 2, buttonHeight);
            ClientSize = new Size(ClientSize.Width, btnclose.Bottom + gap);
            WinFormsApp2.Controls.RoundedUIHelper.Apply(this, WinFormsApp2.Controls.RoundedUIHelper.PopupRadius);
            foreach (Button button in new[] { btnon, btnoff, btnclose })
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Color.MediumPurple;
                button.FlatAppearance.BorderSize = 1;
            }

            foreach (Label label in new[] { lblname, lblroom })
            {
                label.AutoSize = false;
                label.AutoEllipsis = true;
                label.Width = ClientSize.Width - label.Left - 12;
            }

            Paint += (_, e) =>
            {
                using var border = new Pen(ThemeManager.Line(Color.MediumPurple));
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var outline = WinFormsApp2.Controls.RoundedUIHelper.CreatePath(
                    new Rectangle(0, 0, Width - 1, Height - 1), WinFormsApp2.Controls.RoundedUIHelper.ScaleRadius(this, 16));
                e.Graphics.DrawPath(border, outline);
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
