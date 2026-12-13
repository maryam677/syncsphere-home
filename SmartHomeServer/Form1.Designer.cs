namespace SmartHomeServer
{
    partial class SmartHomeServer
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        ///  Clean up any resources being used.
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
        ///  Required method for Designer support - do not modify
        ///  the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            pnlHeader = new Panel();
            lblSubtitle = new Label();
            lblTitle = new Label();
            pnlConnection = new WinFormsApp2.Controls.RoundedCard();
            lblServerStatus = new Label();
            btnStopServer = new Button();
            btnStartServer = new Button();
            txtPort = new TextBox();
            lblPort = new Label();
            pnlClients = new WinFormsApp2.Controls.RoundedCard();
            lstClients = new ListBox();
            lblClientCount = new Label();
            lblClientsTitle = new Label();
            pnlActivityLog = new WinFormsApp2.Controls.RoundedCard();
            rtbServerLog = new RichTextBox();
            lblActivityTitle = new Label();
            pnlBroadcast = new WinFormsApp2.Controls.RoundedCard();
            btnBroadcast = new Button();
            txtBroadcastMessage = new TextBox();
            lblBroadcastTitle = new Label();
            pnlHeader.SuspendLayout();
            pnlConnection.SuspendLayout();
            pnlClients.SuspendLayout();
            pnlActivityLog.SuspendLayout();
            pnlBroadcast.SuspendLayout();
            SuspendLayout();
            // 
            // pnlHeader
            // 
            pnlHeader.BackColor = Color.FromArgb(20, 27, 59);
            pnlHeader.Controls.Add(lblSubtitle);
            pnlHeader.Controls.Add(lblTitle);
            pnlHeader.Dock = DockStyle.Top;
            pnlHeader.Location = new Point(0, 0);
            pnlHeader.Name = "pnlHeader";
            pnlHeader.Size = new Size(1105, 85);
            pnlHeader.TabIndex = 0;
            // 
            // lblSubtitle
            // 
            lblSubtitle.AutoSize = true;
            lblSubtitle.Location = new Point(24, 53);
            lblSubtitle.Name = "lblSubtitle";
            lblSubtitle.Size = new Size(269, 23);
            lblSubtitle.TabIndex = 2;
            lblSubtitle.Text = "Network Management Dashboard";
            // 
            // lblTitle
            // 
            lblTitle.AutoSize = true;
            lblTitle.Font = new Font("Segoe UI", 22.2F, FontStyle.Bold, GraphicsUnit.Point, 0);
            lblTitle.Location = new Point(20, 10);
            lblTitle.Name = "lblTitle";
            lblTitle.Size = new Size(364, 50);
            lblTitle.TabIndex = 1;
            lblTitle.Text = "Smart Home Server";
            // 
            // pnlConnection
            // 
            pnlConnection.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            pnlConnection.BackColor = Color.FromArgb(20, 27, 59);
            pnlConnection.Controls.Add(lblServerStatus);
            pnlConnection.Controls.Add(btnStopServer);
            pnlConnection.Controls.Add(btnStartServer);
            pnlConnection.Controls.Add(txtPort);
            pnlConnection.Controls.Add(lblPort);
            pnlConnection.Location = new Point(20, 105);
            pnlConnection.Name = "pnlConnection";
            pnlConnection.Size = new Size(940, 110);
            pnlConnection.TabIndex = 1;
            // 
            // lblServerStatus
            // 
            lblServerStatus.AutoSize = true;
            lblServerStatus.Font = new Font("Segoe UI", 10.8F, FontStyle.Bold, GraphicsUnit.Point, 0);
            lblServerStatus.ForeColor = Color.FromArgb(255, 87, 87);
            lblServerStatus.Location = new Point(15, 73);
            lblServerStatus.Name = "lblServerStatus";
            lblServerStatus.Size = new Size(147, 25);
            lblServerStatus.TabIndex = 4;
            lblServerStatus.Text = "● Server Offline";
            // 
            // btnStopServer
            // 
            btnStopServer.BackColor = Color.FromArgb(163, 45, 73);
            btnStopServer.Cursor = Cursors.Hand;
            btnStopServer.Enabled = false;
            btnStopServer.FlatAppearance.BorderSize = 0;
            btnStopServer.FlatStyle = FlatStyle.Flat;
            btnStopServer.Font = new Font("Segoe UI", 10.2F, FontStyle.Bold, GraphicsUnit.Point, 0);
            btnStopServer.Location = new Point(405, 15);
            btnStopServer.Name = "btnStopServer";
            btnStopServer.Size = new Size(150, 42);
            btnStopServer.TabIndex = 3;
            btnStopServer.Text = "Stop Server";
            btnStopServer.UseVisualStyleBackColor = false;
            // 
            // btnStartServer
            // 
            btnStartServer.BackColor = Color.FromArgb(123, 72, 246);
            btnStartServer.Cursor = Cursors.Hand;
            btnStartServer.FlatAppearance.BorderSize = 0;
            btnStartServer.FlatStyle = FlatStyle.Flat;
            btnStartServer.Location = new Point(240, 15);
            btnStartServer.Name = "btnStartServer";
            btnStartServer.Size = new Size(150, 42);
            btnStartServer.TabIndex = 2;
            btnStartServer.Text = "Start Server";
            btnStartServer.UseVisualStyleBackColor = false;
            // 
            // txtPort
            // 
            txtPort.BackColor = Color.FromArgb(38, 48, 82);
            txtPort.BorderStyle = BorderStyle.FixedSingle;
            txtPort.Font = new Font("Segoe UI", 10.8F, FontStyle.Regular, GraphicsUnit.Point, 0);
            txtPort.ForeColor = Color.White;
            txtPort.Location = new Point(85, 23);
            txtPort.Name = "txtPort";
            txtPort.Size = new Size(130, 31);
            txtPort.TabIndex = 1;
            txtPort.Text = "5000";
            // 
            // lblPort
            // 
            lblPort.AutoSize = true;
            lblPort.BackColor = Color.FromArgb(20, 27, 59);
            lblPort.Font = new Font("Segoe UI", 10.8F, FontStyle.Bold, GraphicsUnit.Point, 0);
            lblPort.Location = new Point(20, 25);
            lblPort.Name = "lblPort";
            lblPort.Size = new Size(53, 25);
            lblPort.TabIndex = 0;
            lblPort.Text = "\tPort:";
            // 
            // pnlClients
            // 
            pnlClients.BackColor = Color.FromArgb(20, 27, 59);
            pnlClients.Controls.Add(lstClients);
            pnlClients.Controls.Add(lblClientCount);
            pnlClients.Controls.Add(lblClientsTitle);
            pnlClients.Location = new Point(20, 235);
            pnlClients.Name = "pnlClients";
            pnlClients.Size = new Size(300, 300);
            pnlClients.TabIndex = 2;
            // 
            // lstClients
            // 
            lstClients.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lstClients.BackColor = Color.FromArgb(10, 15, 38);
            lstClients.BorderStyle = BorderStyle.None;
            lstClients.ForeColor = Color.White;
            lstClients.FormattingEnabled = true;
            lstClients.IntegralHeight = false;
            lstClients.Location = new Point(15, 105);
            lstClients.Name = "lstClients";
            lstClients.Size = new Size(270, 180);
            lstClients.TabIndex = 2;
            // 
            // lblClientCount
            // 
            lblClientCount.AutoSize = true;
            lblClientCount.Font = new Font("Segoe UI", 25.8000011F, FontStyle.Bold, GraphicsUnit.Point, 0);
            lblClientCount.ForeColor = Color.FromArgb(49, 227, 128);
            lblClientCount.Location = new Point(15, 45);
            lblClientCount.Name = "lblClientCount";
            lblClientCount.Size = new Size(50, 60);
            lblClientCount.TabIndex = 1;
            lblClientCount.Text = "0";
            // 
            // lblClientsTitle
            // 
            lblClientsTitle.AutoSize = true;
            lblClientsTitle.Font = new Font("Segoe UI", 13.8F, FontStyle.Bold, GraphicsUnit.Point, 0);
            lblClientsTitle.Location = new Point(15, 15);
            lblClientsTitle.Name = "lblClientsTitle";
            lblClientsTitle.Size = new Size(207, 31);
            lblClientsTitle.TabIndex = 0;
            lblClientsTitle.Text = "Connected Clients";
            // 
            // pnlActivityLog
            // 
            pnlActivityLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            pnlActivityLog.BackColor = Color.FromArgb(20, 27, 59);
            pnlActivityLog.Controls.Add(rtbServerLog);
            pnlActivityLog.Controls.Add(lblActivityTitle);
            pnlActivityLog.Location = new Point(340, 235);
            pnlActivityLog.Name = "pnlActivityLog";
            pnlActivityLog.Size = new Size(620, 300);
            pnlActivityLog.TabIndex = 3;
            // 
            // rtbServerLog
            // 
            rtbServerLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            rtbServerLog.BackColor = Color.FromArgb(10, 15, 38);
            rtbServerLog.BorderStyle = BorderStyle.None;
            rtbServerLog.Font = new Font("Consolas", 10.2F, FontStyle.Regular, GraphicsUnit.Point, 0);
            rtbServerLog.ForeColor = Color.FromArgb(169, 177, 207);
            rtbServerLog.Location = new Point(15, 55);
            rtbServerLog.Name = "rtbServerLog";
            rtbServerLog.ScrollBars = RichTextBoxScrollBars.Vertical;
            rtbServerLog.Size = new Size(590, 230);
            rtbServerLog.TabIndex = 1;
            rtbServerLog.Text = "";
            // 
            // lblActivityTitle
            // 
            lblActivityTitle.AutoSize = true;
            lblActivityTitle.Font = new Font("Segoe UI", 13.8F, FontStyle.Bold, GraphicsUnit.Point, 0);
            lblActivityTitle.Location = new Point(15, 15);
            lblActivityTitle.Name = "lblActivityTitle";
            lblActivityTitle.Size = new Size(217, 31);
            lblActivityTitle.TabIndex = 0;
            lblActivityTitle.Text = "Server Activity Log";
            // 
            // pnlBroadcast
            // 
            pnlBroadcast.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            pnlBroadcast.BackColor = Color.FromArgb(20, 27, 59);
            pnlBroadcast.Controls.Add(btnBroadcast);
            pnlBroadcast.Controls.Add(txtBroadcastMessage);
            pnlBroadcast.Controls.Add(lblBroadcastTitle);
            pnlBroadcast.Location = new Point(20, 550);
            pnlBroadcast.Name = "pnlBroadcast";
            pnlBroadcast.Size = new Size(940, 95);
            pnlBroadcast.TabIndex = 2;
            // 
            // btnBroadcast
            // 
            btnBroadcast.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBroadcast.BackColor = Color.FromArgb(123, 72, 246);
            btnBroadcast.Cursor = Cursors.Hand;
            btnBroadcast.Enabled = false;
            btnBroadcast.FlatAppearance.BorderSize = 0;
            btnBroadcast.FlatStyle = FlatStyle.Flat;
            btnBroadcast.Font = new Font("Segoe UI", 10.2F, FontStyle.Bold, GraphicsUnit.Point, 0);
            btnBroadcast.Location = new Point(745, 40);
            btnBroadcast.Name = "btnBroadcast";
            btnBroadcast.Size = new Size(180, 38);
            btnBroadcast.TabIndex = 2;
            btnBroadcast.Text = "Broadcast";
            btnBroadcast.UseVisualStyleBackColor = false;
            // 
            // txtBroadcastMessage
            // 
            txtBroadcastMessage.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            txtBroadcastMessage.BackColor = Color.FromArgb(38, 48, 82);
            txtBroadcastMessage.BorderStyle = BorderStyle.FixedSingle;
            txtBroadcastMessage.Enabled = false;
            txtBroadcastMessage.Font = new Font("Segoe UI", 10.8F, FontStyle.Regular, GraphicsUnit.Point, 0);
            txtBroadcastMessage.ForeColor = Color.White;
            txtBroadcastMessage.Location = new Point(15, 45);
            txtBroadcastMessage.Name = "txtBroadcastMessage";
            txtBroadcastMessage.PlaceholderText = "Enter your message...";
            txtBroadcastMessage.Size = new Size(710, 31);
            txtBroadcastMessage.TabIndex = 1;
            // 
            // lblBroadcastTitle
            // 
            lblBroadcastTitle.AutoSize = true;
            lblBroadcastTitle.Font = new Font("Segoe UI", 12F, FontStyle.Bold, GraphicsUnit.Point, 0);
            lblBroadcastTitle.Location = new Point(15, 10);
            lblBroadcastTitle.Name = "lblBroadcastTitle";
            lblBroadcastTitle.Size = new Size(194, 28);
            lblBroadcastTitle.TabIndex = 0;
            lblBroadcastTitle.Text = "Broadcast Message";
            // 
            // SmartHomeServer
            // 
            AutoScaleDimensions = new SizeF(9F, 23F);
            AutoScaleMode = AutoScaleMode.Font;
            BackColor = Color.FromArgb(10, 15, 38);
            ClientSize = new Size(1105, 751);
            Controls.Add(pnlBroadcast);
            Controls.Add(pnlActivityLog);
            Controls.Add(pnlClients);
            Controls.Add(pnlConnection);
            Controls.Add(pnlHeader);
            Font = new Font("Segoe UI", 10.2F, FontStyle.Regular, GraphicsUnit.Point, 0);
            ForeColor = Color.White;
            MinimumSize = new Size(1010, 683);
            Name = "SmartHomeServer";
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Smart Home Server";
            pnlHeader.ResumeLayout(false);
            pnlHeader.PerformLayout();
            pnlConnection.ResumeLayout(false);
            pnlConnection.PerformLayout();
            pnlClients.ResumeLayout(false);
            pnlClients.PerformLayout();
            pnlActivityLog.ResumeLayout(false);
            pnlActivityLog.PerformLayout();
            pnlBroadcast.ResumeLayout(false);
            pnlBroadcast.PerformLayout();
            ResumeLayout(false);
        }

        #endregion

        private Panel pnlHeader;
        private Label lblSubtitle;
        private Label lblTitle;
        private WinFormsApp2.Controls.RoundedCard pnlConnection;
        private Label lblServerStatus;
        private Button btnStopServer;
        private Button btnStartServer;
        private TextBox txtPort;
        private Label lblPort;
        private WinFormsApp2.Controls.RoundedCard pnlClients;
        private Label lblClientsTitle;
        private ListBox lstClients;
        private Label lblClientCount;
        private WinFormsApp2.Controls.RoundedCard pnlActivityLog;
        private RichTextBox rtbServerLog;
        private Label lblActivityTitle;
        private WinFormsApp2.Controls.RoundedCard pnlBroadcast;
        private Label lblBroadcastTitle;
        private Button btnBroadcast;
        private TextBox txtBroadcastMessage;
    }
}
