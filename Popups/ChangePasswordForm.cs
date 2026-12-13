using System;
using System.Data;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class ChangePasswordForm : Form
    {
        public ChangePasswordForm()
        {
            InitializeComponent();
            lblSubtitle.Top = lblTitle.Bottom + 2;
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);

            btnUpdatePassword.Click += btnUpdatePassword_Click;

            AcceptButton = btnUpdatePassword;
            CancelButton = btnCancel;
        }

        private async void btnUpdatePassword_Click(
            object? sender, EventArgs e)
        {
            if (!UserSession.IsLoggedIn)
            {
                MessageBox.Show("Please login first.");
                return;
            }

            string currentPassword = txtCurrentPassword.Text;
            string newPassword = txtNewPassword.Text;
            string confirmPassword = txtConfirmPassword.Text;

            // Validate required fields
            if (string.IsNullOrWhiteSpace(currentPassword) ||
                string.IsNullOrWhiteSpace(newPassword) ||
                string.IsNullOrWhiteSpace(confirmPassword))
            {
                MessageBox.Show("Please complete all fields.");
                return;
            }

            // Validate password length
            if (newPassword.Length < 8)
            {
                MessageBox.Show(
                    "Password must contain at least 8 characters.");
                return;
            }

            // Confirm new password
            if (newPassword != confirmPassword)
            {
                MessageBox.Show("Passwords do not match.");
                return;
            }

            // Prevent using the same password
            if (currentPassword == newPassword)
            {
                MessageBox.Show(
                    "New password must be different from current password.");
                return;
            }

            try
            {
                Enabled = false;
                bool changed = await TryChangeAsync(UserSession.UserID, currentPassword, newPassword);
                if (IsDisposed) return;
                if (!changed)
                {
                    txtCurrentPassword.Clear();
                    MessageBox.Show(this, "Check your current password and try again.", Text);
                    return;
                }

                txtCurrentPassword.Clear();
                txtNewPassword.Clear();
                txtConfirmPassword.Clear();

                MessageBox.Show(
                    "Password updated successfully.",
                    "Success",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to update password: " + ex.Message,
                    "Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed) Enabled = true;
            }
        }

        internal static async Task<bool> TryChangeAsync(int userId, string current, string next)
        {
            if (userId <= 0 || UserSession.UserID != userId || next.Length < 8 ||
                string.IsNullOrWhiteSpace(next) || current == next) return false;

            object? stored = await DatabaseHelper.ExecuteScalarAsync(
                "SELECT PasswordHash FROM dbo.Users WHERE UserID = @id", default,
                new SqlParameter("@id", userId));
            if (stored is not string hash) return false;
            string? replacement = await Task.Run(() => PasswordHelper.VerifyPassword(current, hash)
                ? PasswordHelper.HashPassword(next) : null);
            if (replacement is null || UserSession.UserID != userId) return false;

            return await DatabaseHelper.ExecuteNonQueryAsync("""
                UPDATE dbo.Users SET PasswordHash = @newHash
                WHERE UserID = @id AND PasswordHash COLLATE Latin1_General_100_BIN2 = @oldHash;
                """, default, new SqlParameter("@id", userId),
                new SqlParameter("@newHash", replacement), new SqlParameter("@oldHash", hash)) == 1;
        }
    }
}
