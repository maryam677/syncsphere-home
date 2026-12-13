using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using WinFormsApp2.classes;
using WinFormsApp2.Forms;


namespace WinFormsApp2.UserControls
{
    // One room card on the Lighting dashboard.
    // The properties below (RoomName, RoomImage, Brightness, ...) can be changed
    // in the Properties window when the card is selected in the Designer.
    public partial class LightingCardUserControl : UserControl
    {
        private string roomName = "Living Room";
        private string roomSubtitle = "Relax & Enjoy";
        private string roomIcon = "\uE7F4";
        private bool isFavorite = true;
        private bool lightsOn = true;
        private int brightness = 75;
        private Color lightColor = AppColors.AccentPurple;
        private LightingDevice? device;
        private readonly System.Windows.Forms.Timer brightnessDelay = new() { Interval = 350 };
        internal event Action<LightingChange>? ChangeRequested;
        internal bool HasBrightnessPreview => brightnessDelay.Enabled || trackBrightness.Capture;

        public LightingCardUserControl()
        {
            InitializeComponent();
            DoubleBuffered = true;
            brightnessDelay.Tick += (_, _) =>
            {
                if (!trackBrightness.Capture)
                    CommitBrightness();
            };
            Disposed += (_, _) => brightnessDelay.Dispose();
        }

        internal void BindDevice(LightingDevice item, bool busy)
        {
            bool changed = device != item;
            device = item;
            btnToggle.Enabled = trackBrightness.Enabled = btnSettings.Enabled = item.Online && !busy;
            lblFavorite.Enabled = item.Online && !busy;
            if (!changed || HasBrightnessPreview)
                return;
            roomName = item.Name;
            roomSubtitle = item.Room;
            lblRoomName.AutoSize = lblRoomSubtitle.AutoSize = false;
            lblRoomName.Width = lblRoomSubtitle.Width = 235;
            lblRoomName.Height = 32;
            lblRoomSubtitle.Height = 22;
            lblRoomName.AutoEllipsis = lblRoomSubtitle.AutoEllipsis = true;
            lblOnline.Text = item.Online ? "Online" : "Offline";
            lblOnline.ForeColor = item.Online ? AppColors.OnlineGreen : AppColors.SecondaryText;
            isFavorite = item.Favorite;
            lightsOn = item.On;
            brightness = item.Brightness;
            lightColor = ColorTranslator.FromHtml(item.Color);
            UpdateView();
        }

        internal void RestoreDevice(LightingDevice item)
        {
            device = null;
            BindDevice(item, false);
        }

        private void CommitBrightness()
        {
            brightnessDelay.Stop();
            if (device is { Online: true } item)
                ChangeRequested?.Invoke(new(LightingAction.Brightness, item.Id, Brightness: trackBrightness.Value,
                    ExpectedPower: item.On, ExpectedLevel: item.Level));
        }

        // The room that this card controls (set by the dashboard at runtime)
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public RoomData? Room { get; set; }

        [Category("SmartHome")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public string RoomName
        {
            get { return roomName; }
            set { roomName = value; UpdateView(); }
        }

        [Category("SmartHome")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public string RoomSubtitle
        {
            get { return roomSubtitle; }
            set { roomSubtitle = value; UpdateView(); }
        }

        [Category("SmartHome")]
        [Description("Icon character from the 'Segoe MDL2 Assets' font")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public string RoomIcon
        {
            get { return roomIcon; }
            set { roomIcon = value; UpdateView(); }
        }

        [Category("SmartHome")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Image? RoomImage
        {
            get { return picRoom.Image; }
            set { picRoom.Image = value; }
        }

        [Category("SmartHome")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public bool IsFavorite
        {
            get { return isFavorite; }
            set { isFavorite = value; UpdateView(); }
        }

        [Category("SmartHome")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public bool LightsOn
        {
            get { return lightsOn; }
            set { lightsOn = value; UpdateView(); }
        }

        [Category("SmartHome")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public int Brightness
        {
            get { return brightness; }
            set { brightness = Math.Max(0, Math.Min(100, value)); UpdateView(); }
        }

        // Copies the values of the Room object into the card
        public void RefreshFromRoom()
        {
            if (Room == null) return;

            roomName = Room.Name;
            roomSubtitle = Room.Subtitle;
            isFavorite = Room.IsFavorite;
            lightsOn = Room.IsOn;
            brightness = Room.Brightness;
            lightColor = Room.LightColor;
            UpdateView();
        }

        // Updates all labels, the track bar and the buttons
        private void UpdateView()
        {
            lblRoomName.Text = roomName;
            lblRoomSubtitle.Text = roomSubtitle;
            lblRoomIcon.Text = roomIcon;

            lblFavorite.Text = isFavorite ? "\uE735" : "\uE734";   // filled / empty star
            lblFavorite.ForeColor = isFavorite ? AppColors.FavoriteYellow : AppColors.SecondaryText;

            trackBrightness.Value = brightness;
            lblBrightnessValue.Text = brightness + "%";

            if (lightsOn)
            {
                lblLightStatus.Text = "Lights On";
                lblLightStatus.ForeColor = lightColor;
                lblBulbIcon.ForeColor = lightColor;
                btnToggle.Text = "Turn Off";
                btnToggle.BackColor = AppColors.PrimaryPurple;
                btnToggle.ForeColor = Color.FromArgb(248, 250, 252);
                btnToggle.FlatAppearance.BorderSize = 0;
            }
            else
            {
                lblLightStatus.Text = "Lights Off";
                lblLightStatus.ForeColor = AppColors.SecondaryText;
                lblBulbIcon.ForeColor = AppColors.SecondaryText;
                btnToggle.Text = "Turn On";
                btnToggle.BackColor = Color.FromArgb(27, 21, 56);
                btnToggle.ForeColor = Color.FromArgb(216, 204, 255);
                btnToggle.FlatAppearance.BorderSize = 1;
                btnToggle.FlatAppearance.BorderColor = AppColors.PrimaryPurple;
            }
        }

        private void trackBrightness_Scroll(object sender, EventArgs e)
        {
            if (device is not null)
            {
                lblBrightnessValue.Text = trackBrightness.Value + "%";
                brightnessDelay.Stop();
                brightnessDelay.Start();
                return;
            }
            if (Room != null)
            {
                Room.SetBrightness(trackBrightness.Value);
                RefreshFromRoom();
                AppData.NotifyDataChanged();
            }
            else
            {
                brightness = trackBrightness.Value;
                lightsOn = brightness > 0;
                UpdateView();
            }
        }

        private void btnToggle_Click(object sender, EventArgs e)
        {
            if (device is { } item)
            {
                brightnessDelay.Stop();
                ChangeRequested?.Invoke(new(LightingAction.Power, item.Id, On: !item.On, ExpectedPower: item.On));
                return;
            }
            if (Room == null) return;

            if (Room.IsOn)
            {
                Room.TurnOff();
            }
            else
            {
                Room.TurnOn();
            }
            RefreshFromRoom();
            AppData.NotifyDataChanged();
        }

        private void btnSettings_Click(object sender, EventArgs e)
        {
            if (device is { } item)
            {
                using var editor = new RoomSettingsForm();
                var draft = new RoomData(item.Name, item.Room, item.Brightness, item.On, item.Favorite)
                {
                    LightColor = lightColor
                };
                editor.LoadDevice(draft, item.SupportsColor);
                if (editor.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    var selectedColor = $"#{draft.LightColor.R:X2}{draft.LightColor.G:X2}{draft.LightColor.B:X2}";
                    string? color = item.SupportsColor && selectedColor != item.Color ? selectedColor : null;
                    int? level = draft.Brightness != item.Brightness ? draft.Brightness : null;
                    if (color is not null || level.HasValue)
                        ChangeRequested?.Invoke(new(LightingAction.Settings, item.Id, Brightness: level, Color: color,
                            ExpectedPower: level.HasValue ? item.On : null,
                            ExpectedLevel: level.HasValue ? item.Level : null,
                            ExpectedColor: color is null ? null : item.Color));
                }
                return;
            }
            if (Room == null) return;

            using (RoomSettingsForm settingsForm = new RoomSettingsForm())
            {
                settingsForm.LoadRoom(Room);
                if (settingsForm.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    AppData.NotifyDataChanged();
                }
            }
        }

        private void lblFavorite_Click(object sender, EventArgs e)
        {
            if (device is { } item)
            {
                ChangeRequested?.Invoke(new(LightingAction.Favorite, item.Id));
                return;
            }
            if (Room != null)
            {
                Room.IsFavorite = !Room.IsFavorite;
            }
            IsFavorite = !IsFavorite;
        }

        private void pnlCard_Paint(object sender, PaintEventArgs e)
        {

        }
    }
}
