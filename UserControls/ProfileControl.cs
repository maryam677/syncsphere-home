using System.Data;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.Popups;

namespace WinFormsApp2.UserControls
{
    public partial class ProfileControl : UserControl
    {
        private readonly CancellationTokenSource lifetime = new();
        private readonly CancellationToken loadToken;

        public ProfileControl()
        {
            loadToken = lifetime.Token;
            InitializeComponent();
            DoubleBuffered = true;
            if (System.ComponentModel.LicenseManager.UsageMode != System.ComponentModel.LicenseUsageMode.Designtime)
            {
                lblUserName.Text = "Loading profile…";
                lblEmail.Text = lblUserRole.Text = "";
                lblFullNameValue.Text = lblEmailValue.Text = lblPhoneValue.Text = lblRoleValue.Text = "—";
                lblDevicesCount.Text = lblroomscount.Text = lblactiveroutinescount.Text = "—";
                Resize += (_, _) => ArrangeProfile();
                ArrangeProfile();
            }
            Disposed += (_, _) =>
            {
                lifetime.Cancel();
                lifetime.Dispose();
            };
            Load += ProfileControl_Load;
        }

        private void ArrangeProfile()
        {
            int Scale(int pixels) => WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(this, pixels);
            int inset = Scale(25);
            int gap = Scale(16);
            int width = Math.Max(Scale(610), ClientSize.Width - 2 * inset - SystemInformation.VerticalScrollBarWidth);
            int offset = AutoScrollPosition.X;
            int cardWidth = (width - 2 * gap) / 3;
            SuspendLayout();
            try
            {
                AutoScrollMinSize = new Size(width + 2 * inset, 0);
                lblProfileSubtitle.Top = lblProfileTitle.Bottom + Scale(3);
                btnEditProfile.Left = offset + inset + width - btnEditProfile.Width;
                pnlProfileInfo.Width = pnlPersonalInfo.Width = width;
                foreach (Label label in new[] { lblUserName, lblEmail, lblUserRole })
                {
                    label.AutoSize = false;
                    label.AutoEllipsis = true;
                    label.Width = width - label.Left - inset;
                }
                int left = inset + offset;
                foreach (Panel card in new[] { pnlDevicesStat, pnlRoomsStat, pnlRoutinesStat })
                {
                    card.Left = left;
                    card.Width = cardWidth;
                    var lines = card.Controls.OfType<Label>().OrderByDescending(l => l.Font.Size).ToArray();
                    if (lines.Length == 2)
                    {
                        lines[0].Top = Math.Max(0, (card.Height - lines[0].Height - lines[1].Height) / 2);
                        lines[1].Top = lines[0].Bottom;
                    }
                    foreach (Label label in card.Controls.OfType<Label>())
                        label.Left = Math.Max(0, (cardWidth - label.Width) / 2);
                    left += cardWidth + gap;
                }

                int secondColumn = width / 2 + gap / 2;
                lblEmailTitle.Left = lblEmailValue.Left = lblRoleTitle.Left = lblRoleValue.Left = secondColumn;
                foreach (Label label in new[] { lblFullNameValue, lblPhoneValue, lblEmailValue, lblRoleValue })
                {
                    label.AutoSize = false;
                    label.AutoEllipsis = true;
                    label.Width = width / 2 - inset - gap;
                    label.Height = label.Font.Height + 5;
                    label.UseMnemonic = false;
                    label.TextAlign = ContentAlignment.MiddleLeft;
                }
            }
            finally
            {
                ResumeLayout();
            }
        }

        private async void ProfileControl_Load(object? sender, EventArgs e) =>
            await LoadProfileAsync();

        private async Task LoadProfileAsync()
        {
            if (!UserSession.IsLoggedIn || loadToken.IsCancellationRequested)
                return;

            int userId = UserSession.UserID;
            btnEditProfile.Enabled = false;
            try
            {
                using DataTable profile = await DatabaseHelper.ExecuteQueryAsync(
                    """
                    SELECT U.FullName, U.Email, U.PhoneNumber, U.AccountType,
                           (SELECT COUNT(*) FROM dbo.Devices D INNER JOIN dbo.Rooms R
                            ON D.RoomID = R.RoomID WHERE R.UserID = U.UserID AND D.IsOnline = 1) AS ConnectedDevices,
                           (SELECT COUNT(*) FROM dbo.Rooms WHERE UserID = U.UserID) AS RoomsCount,
                           (SELECT COUNT(*) FROM dbo.Routines WHERE UserID = U.UserID AND IsEnabled = 1) AS ActiveRoutines
                    FROM dbo.Users U
                    WHERE U.UserID = @UserID
                    """, loadToken, new SqlParameter("@UserID", userId));

                if (!CanDisplay(userId))
                    return;

                if (profile.Rows.Count == 0)
                {
                    lblUserName.Text = "Profile unavailable";
                    MessageBox.Show(this, "User not found.", "My Profile");
                    return;
                }

                DataRow row = profile.Rows[0];
                string name = row["FullName"].ToString() ?? "";
                string email = row["Email"].ToString() ?? "";
                string phone = row["PhoneNumber"].ToString() ?? "";
                string role = row["AccountType"].ToString() ?? "";

                SuspendLayout();
                try
                {
                    lblUserName.Text = lblFullNameValue.Text = name;
                    lblEmail.Text = lblEmailValue.Text = email;
                    lblUserRole.Text = "● " + role;
                    lblRoleValue.Text = role;
                    lblPhoneValue.Text = string.IsNullOrWhiteSpace(phone) ? "Not provided" : phone;
                    lblDevicesCount.Text = row["ConnectedDevices"].ToString();
                    lblroomscount.Text = row["RoomsCount"].ToString();
                    lblactiveroutinescount.Text = row["ActiveRoutines"].ToString();
                }
                finally
                {
                    ResumeLayout();
                }

                ArrangeProfile();
            }
            catch (OperationCanceledException) when (loadToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (CanDisplay(userId))
                {
                    if (lblUserName.Text == "Loading profile…")
                        lblUserName.Text = "Profile unavailable";
                    MessageBox.Show(this, "Unable to load profile: " + ex.Message, "My Profile");
                }
            }
            finally
            {
                if (CanDisplay(userId))
                    btnEditProfile.Enabled = true;
            }
        }

        private bool CanDisplay(int userId) =>
            !IsDisposed && !Disposing && !loadToken.IsCancellationRequested && userId == UserSession.UserID;

        private async void btnEditProfile_Click(object sender, EventArgs e)
        {
            using var form = new EditProfileForm();
            if (form.ShowDialog(this) == DialogResult.OK)
                await LoadProfileAsync();
        }
    }
}
