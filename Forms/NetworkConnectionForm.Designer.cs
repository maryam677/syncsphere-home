namespace WinFormsApp2.Forms
{
    partial class NetworkConnectionForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            lblTitle = new Label();
            lblSubtitle = new Label();
            pnlConnection = new WinFormsApp2.Controls.RoundedCard();
            lblIpTitle = new Label();
            txtServerIP = new TextBox();
            lblPortTitle = new Label();
            txtPort = new TextBox();
            btnConnect = new Button();
            btnDisconnect = new Button();
            btnPing = new Button();
            lblConnectionStatus = new Label();
            pnlLog = new WinFormsApp2.Controls.RoundedCard();
            lblLogTitle = new Label();
            rtbActivityLog = new RichTextBox();
            txtMessage = new TextBox();
            btnSend = new Button();
            pnlConnection.SuspendLayout();
            pnlLog.SuspendLayout();
            SuspendLayout();
            this.Text = "Network Connection";
            this.ClientSize = new Size(745, 530);

            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(10, 15, 38);
            this.ForeColor = Color.White;
            this.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
            this.FormBorderStyle = FormBorderStyle.Sizable;

            lblTitle.Name = "lblTitle";
            lblTitle.Text = "Network Connection";
            lblTitle.Font = new Font("Segoe UI", 18F, FontStyle.Bold);
            lblTitle.ForeColor = Color.White;
            lblTitle.Location = new Point(25, 18);
            lblTitle.AutoSize = true;

            lblSubtitle.Name = "lblSubtitle";
            lblSubtitle.Text = "Smart Home Server Connection";
            lblSubtitle.Font = new Font("Segoe UI", 10F);
            lblSubtitle.ForeColor = Color.FromArgb(160, 170, 200);
            lblSubtitle.Location = new Point(27, 52);
            lblSubtitle.AutoSize = true;

            pnlConnection.Name = "pnlConnection";
            pnlConnection.BackColor = Color.FromArgb(20, 27, 59);
            pnlConnection.Location = new Point(25, 85);
            pnlConnection.Size = new Size(695, 115);
            pnlConnection.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            lblIpTitle.Name = "lblIpTitle";
            lblIpTitle.Text = "Server IP Address";
            lblIpTitle.ForeColor = Color.FromArgb(190, 200, 230);
            lblIpTitle.Location = new Point(18, 15);
            lblIpTitle.AutoSize = true;

            txtServerIP.Name = "txtServerIP";
            txtServerIP.Text = "127.0.0.1";
            txtServerIP.BackColor = Color.FromArgb(10, 15, 38);
            txtServerIP.ForeColor = Color.White;
            txtServerIP.BorderStyle = BorderStyle.FixedSingle;
            txtServerIP.Font = new Font("Segoe UI", 10.5F);
            txtServerIP.Location = new Point(18, 40);
            txtServerIP.Size = new Size(180, 28);

            lblPortTitle.Name = "lblPortTitle";
            lblPortTitle.Text = "Port Number";
            lblPortTitle.ForeColor = Color.FromArgb(190, 200, 230);
            lblPortTitle.Location = new Point(215, 15);
            lblPortTitle.AutoSize = true;

            txtPort.Name = "txtPort";
            txtPort.Text = "5000";
            txtPort.BackColor = Color.FromArgb(10, 15, 38);
            txtPort.ForeColor = Color.White;
            txtPort.BorderStyle = BorderStyle.FixedSingle;
            txtPort.Font = new Font("Segoe UI", 10.5F);
            txtPort.Location = new Point(215, 40);
            txtPort.Size = new Size(90, 28);

            btnConnect.Name = "btnConnect";
            btnConnect.Text = "Connect";
            btnConnect.BackColor = Color.FromArgb(123, 72, 246);
            btnConnect.ForeColor = Color.White;
            btnConnect.FlatStyle = FlatStyle.Flat;
            btnConnect.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            btnConnect.Location = new Point(325, 38);
            btnConnect.Size = new Size(105, 32);
            btnConnect.Cursor = Cursors.Hand;
            btnConnect.FlatAppearance.BorderSize = 0;
            btnConnect.Click += BtnConnect_Click;

            btnDisconnect.Name = "btnDisconnect";
            btnDisconnect.Text = "Disconnect";
            btnDisconnect.BackColor = Color.FromArgb(163, 45, 73);
            btnDisconnect.ForeColor = Color.White;
            btnDisconnect.FlatStyle = FlatStyle.Flat;
            btnDisconnect.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            btnDisconnect.Location = new Point(440, 38);
            btnDisconnect.Size = new Size(110, 32);
            btnDisconnect.Enabled = false;
            btnDisconnect.Cursor = Cursors.Hand;
            btnDisconnect.FlatAppearance.BorderSize = 0;
            btnDisconnect.Click += BtnDisconnect_Click;

            btnPing.Name = "btnPing";
            btnPing.Text = "Ping";
            btnPing.BackColor = Color.FromArgb(45, 55, 95);
            btnPing.ForeColor = Color.White;
            btnPing.FlatStyle = FlatStyle.Flat;
            btnPing.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            btnPing.Location = new Point(560, 38);
            btnPing.Size = new Size(80, 32);
            btnPing.Enabled = false;
            btnPing.Cursor = Cursors.Hand;
            btnPing.FlatAppearance.BorderSize = 0;
            btnPing.Click += BtnPing_Click;

            lblConnectionStatus.Name = "lblConnectionStatus";
            lblConnectionStatus.Text = "● Disconnected";
            lblConnectionStatus.ForeColor = Color.FromArgb(235, 87, 87);
            lblConnectionStatus.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            lblConnectionStatus.Location = new Point(18, 80);
            lblConnectionStatus.AutoSize = true;

            pnlConnection.Controls.Add(lblIpTitle);
            pnlConnection.Controls.Add(txtServerIP);
            pnlConnection.Controls.Add(lblPortTitle);
            pnlConnection.Controls.Add(txtPort);
            pnlConnection.Controls.Add(btnConnect);
            pnlConnection.Controls.Add(btnDisconnect);
            pnlConnection.Controls.Add(btnPing);
            pnlConnection.Controls.Add(lblConnectionStatus);

            pnlLog.Name = "pnlLog";
            pnlLog.BackColor = Color.FromArgb(20, 27, 59);
            pnlLog.Location = new Point(25, 215);
            pnlLog.Size = new Size(695, 290);
            pnlLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            lblLogTitle.Name = "lblLogTitle";
            lblLogTitle.Text = "Communication Log";
            lblLogTitle.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            lblLogTitle.ForeColor = Color.White;
            lblLogTitle.Location = new Point(18, 12);
            lblLogTitle.AutoSize = true;

            rtbActivityLog.Name = "rtbActivityLog";
            rtbActivityLog.Text = "";
            rtbActivityLog.BackColor = Color.FromArgb(10, 15, 38);
            rtbActivityLog.ForeColor = Color.FromArgb(220, 225, 245);
            rtbActivityLog.BorderStyle = BorderStyle.None;
            rtbActivityLog.Font = new Font("Consolas", 9.5F);
            rtbActivityLog.Location = new Point(18, 42);
            rtbActivityLog.Size = new Size(658, 185);
            rtbActivityLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            rtbActivityLog.ReadOnly = true;

            txtMessage.Name = "txtMessage";
            txtMessage.Text = "";
            txtMessage.PlaceholderText = "Enter message to send...";
            txtMessage.BackColor = Color.FromArgb(10, 15, 38);
            txtMessage.ForeColor = Color.White;
            txtMessage.BorderStyle = BorderStyle.FixedSingle;
            txtMessage.Font = new Font("Segoe UI", 10.5F);
            txtMessage.Location = new Point(18, 240);
            txtMessage.Size = new Size(540, 30);
            txtMessage.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            txtMessage.KeyDown += MessageKeyDown;

            btnSend.Name = "btnSend";
            btnSend.Text = "Send";
            btnSend.BackColor = Color.FromArgb(123, 72, 246);
            btnSend.ForeColor = Color.White;
            btnSend.FlatStyle = FlatStyle.Flat;
            btnSend.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            btnSend.Location = new Point(568, 239);
            btnSend.Size = new Size(108, 32);
            btnSend.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnSend.Enabled = false;
            btnSend.Cursor = Cursors.Hand;
            btnSend.FlatAppearance.BorderSize = 0;
            btnSend.Click += BtnSend_Click;

            pnlLog.Controls.Add(lblLogTitle);
            pnlLog.Controls.Add(rtbActivityLog);
            pnlLog.Controls.Add(txtMessage);
            pnlLog.Controls.Add(btnSend);

            this.Controls.Add(lblTitle);
            this.Controls.Add(lblSubtitle);
            this.Controls.Add(pnlConnection);
            this.Controls.Add(pnlLog);
            pnlConnection.ResumeLayout(false);
            pnlConnection.PerformLayout();
            pnlLog.ResumeLayout(false);
            pnlLog.PerformLayout();
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private Label lblTitle;
        private Label lblSubtitle;
        private WinFormsApp2.Controls.RoundedCard pnlConnection;
        private Label lblIpTitle;
        private TextBox txtServerIP;
        private Label lblPortTitle;
        private TextBox txtPort;
        private Button btnConnect;
        private Button btnDisconnect;
        private Button btnPing;
        private Label lblConnectionStatus;
        private WinFormsApp2.Controls.RoundedCard pnlLog;
        private Label lblLogTitle;
        private RichTextBox rtbActivityLog;
        private TextBox txtMessage;
        private Button btnSend;
    }
}
