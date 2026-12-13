
using System;
using System.Data;
using System.IO;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Forms
{
    public partial class LoginForm : Form
    {
        private readonly string rememberMeFile;
        private readonly int serverPort;

        public LoginForm() : this(
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData
                ),
                "SmartHome",
                "RememberMe.txt"
            ), 5000) { }

        internal LoginForm(string rememberMeFile, int serverPort)
        {
            this.rememberMeFile = rememberMeFile;
            this.serverPort = serverPort;
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this);
            Load += (_, _) =>
            {
                int height = WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(this, 38);
                WinFormsApp2.Controls.RoundedInputFrame.Wrap(txtEmail, height);
                WinFormsApp2.Controls.RoundedInputFrame.Wrap(txtPassword, height);
            };

            LoadRememberMe();
        }

        // ==========================================
        // LOAD REMEMBER ME
        // ==========================================

        private void LoadRememberMe()
        {
            try
            {
                if (File.Exists(rememberMeFile))
                {
                    string savedEmail =
                        File.ReadAllText(rememberMeFile).Trim();

                    if (!string.IsNullOrWhiteSpace(savedEmail))
                    {
                        txtEmail.Text = savedEmail;

                        chkRemember.Checked = true;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "Remember Me load error: " + ex.Message
                );
            }
        }

        // ==========================================
        // SAVE REMEMBER ME
        // ==========================================

        private void SaveRememberMe(string email)
        {
            try
            {
                if (chkRemember.Checked)
                {
                    string? folder =
                        Path.GetDirectoryName(rememberMeFile);

                    if (!string.IsNullOrEmpty(folder))
                    {
                        Directory.CreateDirectory(folder);
                    }

                    File.WriteAllText(
                        rememberMeFile,
                        email
                    );
                }
                else
                {
                    if (File.Exists(rememberMeFile))
                    {
                        File.Delete(rememberMeFile);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to save Remember Me settings: "
                    + ex.Message,

                    "Remember Me",

                    MessageBoxButtons.OK,

                    MessageBoxIcon.Warning
                );
            }
        }

        // ==========================================
        // LOGIN
        // ==========================================

        private async void btnLogin_Click(
            object sender,
            EventArgs e)
        {
            string email = txtEmail.Text.Trim();

            string password = txtPassword.Text;

            if (email.Length > 150 || string.IsNullOrWhiteSpace(email) ||
                string.IsNullOrWhiteSpace(password))
            {
                MessageBox.Show(
                    "Please enter email and password."
                );

                return;
            }

            btnGoRegister.Enabled = btnLogin.Enabled = false;
            txtPassword.Clear();
            using var loginCancellation = new CancellationTokenSource();
            FormClosingEventHandler cancelLogin = (_, _) => loginCancellation.Cancel();
            FormClosing += cancelLogin;
            try
            {
                using DataTable users =
                    await DatabaseHelper.ExecuteQueryAsync(

                    @"SELECT
                        UserID,
                        FullName,
                        Email,
                        PasswordHash
                      FROM dbo.Users
                      WHERE Email = @Email",

                    loginCancellation.Token, new SqlParameter("@Email", SqlDbType.NVarChar, 150) { Value = email }
                );

                if (users.Rows.Count != 1)
                {
                    MessageBox.Show(
                        "Invalid email or password."
                    );

                    return;
                }

                DataRow user = users.Rows[0];

                string storedHash = user["PasswordHash"].ToString() ?? "";
                bool valid = await Task.Run(() => PasswordHelper.VerifyPassword(
                    password,
                    storedHash), loginCancellation.Token);
                loginCancellation.Token.ThrowIfCancellationRequested();
                if (!valid)
                {
                    MessageBox.Show(
                        "Invalid email or password."
                    );

                    return;
                }

                // Save Remember Me

                SaveRememberMe(
                    user["Email"].ToString() ?? email
                );

                // Create user session

                UserSession.Login(
                    Convert.ToInt32(user["UserID"]),

                    user["FullName"].ToString() ?? "",

                    user["Email"].ToString() ?? ""
                );

                try
                {
                    await ThemeManager.RestoreAsync(UserSession.UserID, loginCancellation.Token);
                    var network = NetworkManager.Instance;
                    try
                    {
                        await network.DisconnectAsync();
                        await network.ConnectAsync("127.0.0.1", serverPort, loginCancellation.Token);
                        Task authentication = network.AuthenticateAsync(password, loginCancellation.Token);
                        password = string.Empty;
                        await authentication;
                    }
                    catch (Exception) when (!loginCancellation.IsCancellationRequested)
                    {
                        MessageBox.Show(this,
                            "Smart Home Server authentication is unavailable. You can use local features and retry from Network Connection.",
                            "Server Authentication", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    finally
                    {
                        password = string.Empty;
                    }

                    loginCancellation.Token.ThrowIfCancellationRequested();
                    Hide();
                    using (main dashboard = new main())
                    {
                        dashboard.ShowDialog();
                    }
                }
                finally
                {
                    await NetworkManager.Instance.DisconnectAsync();
                    UserSession.Logout();
                    ThemeManager.Reset();

                    if (!IsDisposed)
                        Show();
                }
            }
            catch (Exception) when (loginCancellation.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (!loginCancellation.IsCancellationRequested)
            {
                MessageBox.Show("Login failed: " + ex.Message);
            }
            finally
            {
                password = string.Empty;
                FormClosing -= cancelLogin;
                if (!IsDisposed)
                    btnGoRegister.Enabled = btnLogin.Enabled = true;
            }
        }

        // ==========================================
        // OPEN REGISTER FORM
        // ==========================================

        private void btnGoRegister_Click(
            object sender,
            EventArgs e)
        {
            using (RegesterForm register =
                new RegesterForm())
            {
                register.ShowDialog(this);
            }
        }
    }
}
