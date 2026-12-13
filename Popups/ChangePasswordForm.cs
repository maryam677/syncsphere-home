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
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);

            btnUpdatePassword.Click += btnUpdatePassword_Click;

            AcceptButton = btnUpdatePassword;
            CancelButton = btnCancel;
        }

        private void btnUpdatePassword_Click(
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
                // Get current password hash
                object? result = DatabaseHelper.ExecuteScalar(
                    @"SELECT PasswordHash
                      FROM dbo.Users
                      WHERE UserID = @UserID",

                    new SqlParameter(
                        "@UserID", UserSession.UserID)
                );

                if (result == null || result == DBNull.Value)
                {
                    MessageBox.Show("User not found.");
                    return;
                }

                string storedHash = result.ToString() ?? "";

                // Verify current password
                if (!PasswordHelper.VerifyPassword(
                    currentPassword, storedHash))
                {
                    MessageBox.Show(
                        "Current password is incorrect.");

                    txtCurrentPassword.Clear();
                    txtCurrentPassword.Focus();
                    return;
                }

                // Hash new password
                string newHash =
                    PasswordHelper.HashPassword(newPassword);

                // Update password
                int rows = DatabaseHelper.ExecuteNonQuery(
                    @"UPDATE dbo.Users
                      SET PasswordHash = @NewHash
                      WHERE UserID = @UserID
                        AND PasswordHash = @OldHash",

                    new SqlParameter("@NewHash", newHash),

                    new SqlParameter(
                        "@UserID", UserSession.UserID),

                    new SqlParameter("@OldHash", storedHash)
                );

                if (rows != 1)
                {
                    MessageBox.Show(
                        "Password could not be updated. Please try again.");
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
        }
    }
}
