using System;
using System.Data;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.Popups;

namespace WinFormsApp2.UserControls
{
    public partial class AccountSettingsControl : UserControl
    {
        private bool isLoading = false;
        private bool settingsLoaded = false;
        private readonly CancellationTokenSource lifetime = new();
        private readonly CancellationToken loadToken;

        public AccountSettingsControl()
        {
            loadToken = lifetime.Token;
            InitializeComponent();
            DoubleBuffered = true;
            AutoScroll = true;
            if (System.ComponentModel.LicenseManager.UsageMode != System.ComponentModel.LicenseUsageMode.Designtime)
            {
                Resize += (_, _) => ArrangeSettings();
                ArrangeSettings();
            }
            Disposed += (_, _) =>
            {
                lifetime.Cancel();
                lifetime.Dispose();
            };

            lblSettingsSubtitle.Text = "Account Settings";
            lblSettingsTitle.Text = "Manage your account, security and preferences";
            lblSettingsTitle.Top = lblSettingsSubtitle.Bottom + 2;
            txtName.ReadOnly = true;
            txtEmail.ReadOnly = true;

            cmbTheme.Items.Clear();
            cmbTheme.Items.AddRange(new object[]
            {
                ThemeManager.SystemDefault, ThemeManager.Dark, ThemeManager.Light
            });

            chk2FA.Enabled = false;
            chk2FA.Text = "Not available yet";

            Load += AccountSettingsControl_Load;

            btnEditInformation.Click += btnEditInformation_Click;

            chkSecurityAlerts.CheckedChanged += SettingsChanged;
            chkDeviceNotifications.CheckedChanged += SettingsChanged;
            chkAutomationUpdates.CheckedChanged += SettingsChanged;

            cmbTheme.SelectedIndexChanged += ThemeChanged;
        }

        private void ArrangeSettings()
        {
            int Scale(int pixels) => WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(this, pixels);
            int inset = Scale(25);
            int gap = Scale(18);
            int width = Math.Max(Scale(560), ClientSize.Width - 2 * inset - SystemInformation.VerticalScrollBarWidth);
            int columnWidth = (width - 2 * inset - gap) / 2;
            int rightColumn = inset + columnWidth + gap;

            SuspendLayout();
            try
            {
                AutoScrollMinSize = new Size(width + 2 * inset, 0);
                pnlPersonalSettings.Width = pnlSecuritySettings.Width = pnlNotificationSettings.Width =
                    pnlAppearanceSettings.Width = width;
                txtEmail.Left = lblEmail.Left = rightColumn;
                txtName.Width = txtEmail.Width = columnWidth;
                btnEditInformation.Left = width - inset - btnEditInformation.Width;
                btnChangePassword.Left = width - inset - btnChangePassword.Width;
                chk2FA.Left = width - inset - chk2FA.Width;
            }
            finally
            {
                ResumeLayout();
            }
        }

        private async void AccountSettingsControl_Load(
            object? sender, EventArgs e)
        {
            await LoadAccountSettingsAsync();
        }

        private async Task LoadAccountSettingsAsync()
        {
            if (!UserSession.IsLoggedIn || isLoading || loadToken.IsCancellationRequested)
                return;

            isLoading = true;
            settingsLoaded = false;
            int userId = UserSession.UserID;
            UpdateSettingsAvailability();

            try
            {
                using DataTable dt = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT U.FullName,
                             U.Email,
                             S.TwoFactorEnabled,
                             S.SecurityAlerts,
                             S.DeviceNotifications,
                             S.AutomationUpdates
                      FROM dbo.Users U
                      INNER JOIN dbo.UserSettings S
                          ON U.UserID = S.UserID
                      WHERE U.UserID = @UserID", loadToken,

                    new SqlParameter(
                        "@UserID", userId)
                );

                if (IsDisposed || Disposing || loadToken.IsCancellationRequested || userId != UserSession.UserID)
                    return;

                if (dt.Rows.Count == 0)
                {
                    MessageBox.Show("Account settings not found.");
                    return;
                }

                DataRow row = dt.Rows[0];

                txtName.Text = row["FullName"].ToString();
                txtEmail.Text = row["Email"].ToString();

                chk2FA.Checked =
                    Convert.ToBoolean(row["TwoFactorEnabled"]);

                chkSecurityAlerts.Checked =
                    Convert.ToBoolean(row["SecurityAlerts"]);

                chkDeviceNotifications.Checked =
                    Convert.ToBoolean(row["DeviceNotifications"]);

                chkAutomationUpdates.Checked =
                    Convert.ToBoolean(row["AutomationUpdates"]);

                cmbTheme.SelectedItem =
                    ThemeManager.Preference;

                settingsLoaded = true;
            }
            catch (OperationCanceledException) when (loadToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing || loadToken.IsCancellationRequested)
                    return;
                MessageBox.Show(
                    "Unable to load settings: " + ex.Message);
            }
            finally
            {
                isLoading = false;

                if (!IsDisposed && !Disposing)
                    UpdateSettingsAvailability();
            }
        }

        private void UpdateSettingsAvailability()
        {
            pnlNotificationSettings.Enabled = settingsLoaded;
            pnlAppearanceSettings.Enabled = settingsLoaded;
            btnEditInformation.Enabled = settingsLoaded;
        }

        private async void ThemeChanged(object? sender, EventArgs e)
        {
            int userId = UserSession.UserID;
            if (isLoading || !settingsLoaded || userId <= 0 || cmbTheme.SelectedItem is not string selected)
                return;

            try
            {
                await ThemeManager.SaveAsync(userId, selected);
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing || userId != UserSession.UserID)
                    return;

                isLoading = true;
                try { cmbTheme.SelectedItem = ThemeManager.Preference; }
                finally { isLoading = false; }
                MessageBox.Show(this, "Unable to save the theme: " + ex.Message,
                    "Appearance Preferences", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SettingsChanged(object? sender, EventArgs e)
        {
            if (isLoading || !settingsLoaded ||
                !UserSession.IsLoggedIn)
                return;

            _ = SaveAccountSettingsAsync();
        }

        private async Task SaveAccountSettingsAsync()
        {
            try
            {
                int rows = DatabaseHelper.ExecuteNonQuery(
                    @"UPDATE dbo.UserSettings
                      SET SecurityAlerts = @SecurityAlerts,
                          DeviceNotifications = @DeviceNotifications,
                          AutomationUpdates = @AutomationUpdates,
                          UpdatedAt = SYSDATETIME()
                      WHERE UserID = @UserID",

                    new SqlParameter(
                        "@SecurityAlerts",
                        chkSecurityAlerts.Checked),

                    new SqlParameter(
                        "@DeviceNotifications",
                        chkDeviceNotifications.Checked),

                    new SqlParameter(
                        "@AutomationUpdates",
                        chkAutomationUpdates.Checked),

                    new SqlParameter(
                        "@UserID", UserSession.UserID)
                );

                if (rows != 1)
                {
                    MessageBox.Show("Settings were not saved.");
                    await LoadAccountSettingsAsync();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to save settings: " + ex.Message);

                await LoadAccountSettingsAsync();
            }
        }

        private async void btnEditInformation_Click(
            object? sender, EventArgs e)
        {
            using (EditProfileForm form = new EditProfileForm())
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    await LoadAccountSettingsAsync();
                }
            }
        }

        private void btnChangePassword_Click(
            object sender, EventArgs e)
        {
            using (ChangePasswordForm form = new ChangePasswordForm())
            {
                form.ShowDialog(this);
            }
        }
    }
}
