using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2
{
    public partial class main
    {
        private Label? notificationBadge;

        private System.Windows.Forms.Timer?
            notificationBadgeTimer;

        private void InitializeNotificationBadge()
        {
            if (notificationBadge != null)
                return;

            notificationBadge = new Label
            {
                Size = new Size(24, 24),
                BackColor = Color.FromArgb(220, 38, 38),
                ForeColor = Color.White,
                Font = new Font(
                    "Segoe UI",
                    8,
                    FontStyle.Bold
                ),
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Visible = false,
                Cursor = Cursors.Hand
            };

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, 24, 24);

                notificationBadge.Region =
                    new Region(path);
            }

            pnlHeader.Controls.Add(notificationBadge);

            notificationBadge.Click += (_, _) =>
            {
                btnNotifications.PerformClick();
            };

            btnNotifications.LocationChanged += (_, _) =>
            {
                UpdateNotificationBadgePosition();
            };

            btnNotifications.SizeChanged += (_, _) =>
            {
                UpdateNotificationBadgePosition();
            };

            UpdateNotificationBadgePosition();

            notificationBadgeTimer =
                new System.Windows.Forms.Timer
                {
                    Interval = 5000
                };

            notificationBadgeTimer.Tick += (_, _) =>
            {
                RefreshNotificationBadge();
            };

            Disposed += (_, _) =>
            {
                DisposeNotificationBadge();
            };

            NotificationService.NotificationsChanged -= OnNotificationsChanged;
            NotificationService.NotificationsChanged += OnNotificationsChanged;

            RefreshNotificationBadge();

            notificationBadgeTimer.Start();
        }

        private void OnNotificationsChanged(int userId)
        {
            if (userId > 0 && userId == UserSession.UserID)
                RefreshNotificationsUiSafe();
        }

        internal void RefreshNotificationsUiSafe()
        {
            UiThreadHelper.RunSafe(this, () =>
            {
                RefreshNotificationBadge();
                if (pnlNotificationsMenu.Visible)
                    LoadNotificationPopup();
            });
        }

        private void UpdateNotificationBadgePosition()
        {
            if (notificationBadge == null)
                return;

            Point position = pnlHeader.PointToClient(
                btnNotifications.PointToScreen(Point.Empty)
            );

            notificationBadge.Location = new Point(
                position.X + btnNotifications.Width - 14,
                Math.Max(0, position.Y - 5)
            );

            notificationBadge.BringToFront();
        }

        private void RefreshNotificationBadge()
        {
            if (notificationBadge == null ||
                notificationBadge.IsDisposed)
                return;

            int liveUnsavedCount =
                SecurityNetworkingService.Instance.GetRecentUnsavedNotifications().Count;

            if (!UserSession.IsLoggedIn)
            {
                notificationBadge.Text = liveUnsavedCount > 99 ? "99+" : liveUnsavedCount.ToString();
                notificationBadge.Visible = liveUnsavedCount > 0;
                if (notificationBadge.Visible)
                    notificationBadge.BringToFront();
                return;
            }

            try
            {
                object? result =
                    DatabaseHelper.ExecuteScalar(

                    @"SELECT COUNT(*)
                      FROM dbo.Notifications
                      WHERE UserID = @UserID
                        AND IsRead = 0",

                    new SqlParameter(
                        "@UserID",
                        UserSession.UserID
                    )
                );

                int unreadCount = Convert.ToInt32(result) + liveUnsavedCount;

                notificationBadge.Text =
                    unreadCount > 99
                    ? "99+"
                    : unreadCount.ToString();

                notificationBadge.Visible =
                    unreadCount > 0;

                notificationBadge.BringToFront();
            }
            catch (Exception ex)
            {
                notificationBadge.Text = liveUnsavedCount > 99 ? "99+" : liveUnsavedCount.ToString();
                notificationBadge.Visible = liveUnsavedCount > 0;
                if (notificationBadge.Visible)
                    notificationBadge.BringToFront();

                System.Diagnostics.Debug.WriteLine(
                    "Notification Badge Error: "
                    + ex.Message
                );
            }
        }

        private void DisposeNotificationBadge()
        {
            NotificationService.NotificationsChanged -= OnNotificationsChanged;

            if (notificationBadgeTimer != null)
            {
                notificationBadgeTimer.Stop();

                notificationBadgeTimer.Dispose();

                notificationBadgeTimer = null;
            }
        }
    }
}