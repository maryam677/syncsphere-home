using System;
using System.Data;
using System.Net.Mail;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Forms
{
    public partial class RegesterForm : Form
    {
        public RegesterForm()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this);
            Load += (_, _) =>
            {
                int height = WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(this, 38);
                foreach (TextBox input in new[] { txtFullName, txtEmail, txtPassword, txtConfirmPassword })
                    WinFormsApp2.Controls.RoundedInputFrame.Wrap(input, height);
            };

            btnRegister.Click += btnRegister_Click;
            btnGoLogin.Click += btnGoLogin_Click;
        }

        private async void btnRegister_Click(object? sender, EventArgs e)
        {
            string fullName = txtFullName.Text.Trim();
            string email = txtEmail.Text.Trim();
            string password = txtPassword.Text;
            string confirmPassword = txtConfirmPassword.Text;

            // Validate required fields
            if (string.IsNullOrWhiteSpace(fullName) ||
                string.IsNullOrWhiteSpace(email) ||
                string.IsNullOrWhiteSpace(password))
            {
                MessageBox.Show("Please complete all fields.");
                return;
            }

            // Validate field lengths
            if (fullName.Length > 100 || email.Length > 150)
            {
                MessageBox.Show("Name or email is too long.");
                return;
            }

            // Validate email
            if (!MailAddress.TryCreate(email, out var address) ||
                address.Address != email)
            {
                MessageBox.Show("Please enter a valid email.");
                return;
            }

            // Validate password
            if (password.Length < 8)
            {
                MessageBox.Show(
                    "Password must contain at least 8 characters.");
                return;
            }

            if (password != confirmPassword)
            {
                MessageBox.Show("Passwords do not match.");
                return;
            }

            if (!chkTerms.Checked)
            {
                MessageBox.Show("Please accept the Terms.");
                return;
            }

            try
            {
                Enabled = false;
                int? id = await Task.Run(() => Registration.Create(fullName, email, password));
                if (IsDisposed) return;
                if (id is null)
                {
                    MessageBox.Show(this, "Email already registered.");
                    return;
                }

                MessageBox.Show(
                    "Account created successfully!",
                    "Success",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);

                this.Close();
            }
            catch (SqlException ex)
                when (ex.Number == 2601 || ex.Number == 2627)
            {
                MessageBox.Show("Account already exists.");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("Registration failed: {0}", ex.GetType().Name);
                MessageBox.Show(
                    "Registration failed. Check your database connection and try again.");
            }
            finally
            {
                if (!IsDisposed) Enabled = true;
            }
        }

        private void btnGoLogin_Click(object? sender, EventArgs e)
        {
            this.Close();
        }
    }
}
