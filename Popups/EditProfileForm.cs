using System;
using System.Data;
using System.Net.Mail;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class EditProfileForm : Form
    {
        public EditProfileForm()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);

            Load += EditProfileForm_Load;
            btnsave.Click += btnsave_Click;

            CancelButton = btnCancel;
            btnChangePicture.Visible = false;
            txtEmail.ForeColor = txtFullName.ForeColor = txtPhone.ForeColor = Color.White;
        }

        private void EditProfileForm_Load(object? sender, EventArgs e)
        {
            LoadUserData();
        }

        private void LoadUserData()
        {
            if (!UserSession.IsLoggedIn)
            {
                Close();
                return;
            }

            try
            {
                using DataTable dt = DatabaseHelper.ExecuteQuery(
                    @"SELECT FullName, Email, PhoneNumber
                      FROM dbo.Users
                      WHERE UserID = @UserID",

                    new SqlParameter(
                        "@UserID", UserSession.UserID)
                );

                if (dt.Rows.Count == 0)
                {
                    MessageBox.Show("User not found.");
                    Close();
                    return;
                }

                DataRow user = dt.Rows[0];

                txtFullName.Text =
                    user["FullName"].ToString() ?? "";

                txtEmail.Text =
                    user["Email"].ToString() ?? "";

                txtPhone.Text =
                    user["PhoneNumber"].ToString() ?? "";
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to load user data: " + ex.Message);

                Close();
            }
        }

        private void btnsave_Click(object? sender, EventArgs e)
        {
            string fullName = txtFullName.Text.Trim();
            string email = txtEmail.Text.Trim();
            string phone = txtPhone.Text.Trim();

            if (!UserSession.IsLoggedIn)
                return;

            // Validate required fields
            if (string.IsNullOrWhiteSpace(fullName) ||
                string.IsNullOrWhiteSpace(email))
            {
                MessageBox.Show(
                    "Name and email are required.");
                return;
            }

            // Validate field lengths
            if (fullName.Length > 100 ||
                email.Length > 150 ||
                phone.Length > 20)
            {
                MessageBox.Show("Input is too long.");
                return;
            }

            // Validate email address
            if (!MailAddress.TryCreate(email, out var address) ||
                address.Address != email)
            {
                MessageBox.Show(
                    "Please enter a valid email address.");
                return;
            }

            try
            {
                using SqlConnection connection =
                    DatabaseConnection.GetConnection();

                connection.Open();

                using SqlTransaction transaction =
                    connection.BeginTransaction(
                        IsolationLevel.Serializable);

                // Check duplicate email
                using SqlCommand checkCommand =
                    new SqlCommand(
                        @"SELECT COUNT(*)
                          FROM dbo.Users
                          WHERE Email = @Email
                          AND UserID <> @UserID",
                        connection, transaction);

                checkCommand.Parameters.Add(
                    "@Email", SqlDbType.NVarChar, 150).Value = email;

                checkCommand.Parameters.Add(
                    "@UserID", SqlDbType.Int).Value =
                    UserSession.UserID;

                int count = Convert.ToInt32(
                    checkCommand.ExecuteScalar());

                if (count > 0)
                {
                    transaction.Rollback();

                    MessageBox.Show(
                        "This email is already registered.");

                    return;
                }

                // Update user information
                using SqlCommand updateCommand =
                    new SqlCommand(
                        @"UPDATE dbo.Users
                          SET FullName = @FullName,
                              Email = @Email,
                              PhoneNumber = @PhoneNumber
                          WHERE UserID = @UserID",
                        connection, transaction);

                updateCommand.Parameters.Add(
                    "@FullName", SqlDbType.NVarChar, 100).Value =
                    fullName;

                updateCommand.Parameters.Add(
                    "@Email", SqlDbType.NVarChar, 150).Value =
                    email;

                updateCommand.Parameters.Add(
                    "@PhoneNumber", SqlDbType.NVarChar, 20).Value =
                    string.IsNullOrWhiteSpace(phone)
                    ? (object)DBNull.Value
                    : phone;

                updateCommand.Parameters.Add(
                    "@UserID", SqlDbType.Int).Value =
                    UserSession.UserID;

                int rows = updateCommand.ExecuteNonQuery();

                if (rows != 1)
                {
                    transaction.Rollback();
                    MessageBox.Show("Unable to update profile.");
                    return;
                }

                transaction.Commit();

                // Refresh current session
                UserSession.Login(
                    UserSession.UserID,
                    fullName,
                    email
                );

                MessageBox.Show(
                    "Profile updated successfully!",
                    "Success",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (SqlException ex)
                when (ex.Number == 2601 || ex.Number == 2627)
            {
                MessageBox.Show(
                    "This email is already registered.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to save changes: " + ex.Message);
            }
        }
    }
}
