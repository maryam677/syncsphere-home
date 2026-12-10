
using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes
{
    public class AutomationTimeline : Control
    {
        // ==========================================
        // SCHEDULE MODEL
        // ==========================================

        private class ScheduleItem
        {
            public int ScheduleID { get; set; }

            public string Name { get; set; } = "";

            public TimeSpan StartTime { get; set; }

            public TimeSpan? EndTime { get; set; }

            public bool IsEnabled { get; set; }

            public Color Color { get; set; }
        }


        // ==========================================
        // FIELDS
        // ==========================================

        private readonly object schedulesLock = new();

        private readonly List<ScheduleItem> schedules =
            new List<ScheduleItem>();

        private readonly Color[] scheduleColors =
        {
            Color.FromArgb(96, 58, 190),
            Color.FromArgb(255, 190, 30),
            Color.FromArgb(45, 119, 230),
            Color.FromArgb(200, 65, 185),
            Color.FromArgb(49, 180, 128),
            Color.FromArgb(230, 110, 60)
        };

        private readonly System.Windows.Forms.Timer clock;

        private readonly ToolTip scheduleToolTip;

        private readonly List<(RectangleF Bounds, string Text)>
            hitAreas = new();

        private CancellationTokenSource? loadCts;

        private float drawingScale = 1;

        private DateTime loadedDate = DateTime.MinValue;

        private string loadError = "";

        private string currentTooltip = "";


        // ==========================================
        // CONSTRUCTOR
        // ==========================================

        public AutomationTimeline()
        {
            DoubleBuffered = true;

            ResizeRedraw = true;

            BackColor = Color.FromArgb(22, 29, 63);

            Size = new Size(800, 202);

            scheduleToolTip = new ToolTip
            {
                AutoPopDelay = 10000,
                InitialDelay = 300,
                ReshowDelay = 100,
                ShowAlways = true
            };

            clock = new System.Windows.Forms.Timer
            {
                Interval = 30000
            };

            clock.Tick += async (_, _) =>
            {
                if (loadedDate != DateTime.Today)
                {
                    await LoadSchedulesAsync();
                }
                else
                {
                    Invalidate();
                }
            };

            clock.Start();

            _ = LoadSchedulesAsync();
        }


        // ==========================================
        // LOAD SCHEDULES FROM DATABASE (SYNC & ASYNC)
        // ==========================================

        private const string TodaySchedulesSql = @"
                        SELECT
                            S.ScheduleID,
                            R.RoutineName,
                            S.StartTime,
                            S.EndTime,

                            CAST(
                                CASE
                                    WHEN S.IsEnabled = 1
                                     AND R.IsEnabled = 1
                                    THEN 1
                                    ELSE 0
                                END
                            AS BIT) AS IsEnabled

                        FROM dbo.Schedules S

                        INNER JOIN dbo.Routines R
                            ON S.RoutineID = R.RoutineID

                        WHERE R.UserID = @UserID

                        AND
                        (
                            S.StartDate IS NULL
                            OR S.StartDate <= @Today
                        )

                        AND
                        (
                            S.EndDate IS NULL
                            OR S.EndDate >= @Today
                        )

                        AND
                        (
                            EXISTS
                            (
                                SELECT 1
                                FROM dbo.ScheduleDays SD

                                WHERE SD.ScheduleID =
                                      S.ScheduleID

                                AND SD.DayOfWeek =
                                    @DayOfWeek
                            )

                            OR

                            (
                                S.StartDate = @Today

                                AND S.EndDate = @Today

                                AND NOT EXISTS
                                (
                                    SELECT 1
                                    FROM dbo.ScheduleDays SD

                                    WHERE SD.ScheduleID =
                                          S.ScheduleID
                                )
                            )
                        )

                        ORDER BY
                            S.StartTime,
                            S.ScheduleID;";

        public void LoadSchedules()
        {
            _ = LoadSchedulesAsync();
        }

        public async Task LoadSchedulesAsync(CancellationToken externalToken = default)
        {
            if (IsDisposed || Disposing)
                return;

            CancellationTokenSource? previousCts = loadCts;
            if (previousCts != null)
            {
                try { previousCts.Cancel(); }
                catch (ObjectDisposedException) { }
            }

            CancellationTokenSource currentCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            loadCts = currentCts;
            CancellationToken token = currentCts.Token;

            DateTime today = DateTime.Today;
            loadedDate = today;

            try
            {
                if (!UserSession.IsLoggedIn)
                {
                    lock (schedulesLock)
                    {
                        schedules.Clear();
                        loadError = "";
                    }

                    SafeInvalidate();
                    return;
                }

                int userId = UserSession.UserID;
                int dayOfWeek = (int)today.DayOfWeek;

                using DataTable dt = await DatabaseHelper.ExecuteQueryAsync(
                    TodaySchedulesSql,
                    token,
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId },
                    new SqlParameter("@Today", SqlDbType.Date) { Value = today },
                    new SqlParameter("@DayOfWeek", SqlDbType.TinyInt) { Value = dayOfWeek }).ConfigureAwait(false);

                var loaded = new List<ScheduleItem>(dt.Rows.Count);
                foreach (DataRow row in dt.Rows)
                {
                    token.ThrowIfCancellationRequested();

                    int scheduleID = Convert.ToInt32(row["ScheduleID"]);
                    loaded.Add(new ScheduleItem
                    {
                        ScheduleID = scheduleID,
                        Name = row["RoutineName"].ToString() ?? "",
                        StartTime = (TimeSpan)row["StartTime"],
                        EndTime = row["EndTime"] == DBNull.Value ? null : (TimeSpan)row["EndTime"],
                        IsEnabled = Convert.ToBoolean(row["IsEnabled"]),
                        Color = scheduleColors[scheduleID % scheduleColors.Length]
                    });
                }

                lock (schedulesLock)
                {
                    schedules.Clear();
                    schedules.AddRange(loaded);
                    loadError = "";
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                lock (schedulesLock)
                {
                    schedules.Clear();
                    loadError = "Unable to load schedules.";
                }

                System.Diagnostics.Debug.WriteLine(ex.ToString());
            }
            finally
            {
                if (ReferenceEquals(loadCts, currentCts))
                    loadCts = null;

                currentCts.Dispose();
            }

            SafeInvalidate();
        }

        private void SafeInvalidate()
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (!IsDisposed && !Disposing)
                            Invalidate();
                    }));
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
            else
            {
                Invalidate();
            }
        }


        // ==========================================
        // DRAW TIMELINE
        // ==========================================

        protected override void OnPaint(
            PaintEventArgs e)
        {
            base.OnPaint(e);

            hitAreas.Clear();

            Graphics graphics = e.Graphics;

            graphics.SmoothingMode =
                SmoothingMode.AntiAlias;

            float scale = Math.Min(
                DeviceDpi / 96f,
                ClientSize.Height / 202f
            );

            if (scale <= 0)
                return;

            drawingScale = scale;

            graphics.ScaleTransform(scale, scale);

            float width =
                ClientSize.Width / scale;

            if (width < 120)
                return;

            using Font labelFont =
                new Font(
                    "Segoe UI",
                    14,
                    GraphicsUnit.Pixel
                );

            using Font badgeFont =
                new Font(
                    "Segoe UI",
                    14,
                    FontStyle.Bold,
                    GraphicsUnit.Pixel
                );

            using SolidBrush marker =
                new SolidBrush(ThemeManager.Accent(Color.White));
            using SolidBrush white =
                new SolidBrush(Color.White);

            using SolidBrush secondaryText =
                new SolidBrush(
                    ThemeManager.Text(Color.FromArgb(220, 225, 245), BackColor)
                );

            using StringFormat centered =
                new StringFormat
                {
                    Alignment =
                        StringAlignment.Center,

                    LineAlignment =
                        StringAlignment.Center,

                    FormatFlags =
                        StringFormatFlags.NoWrap,

                    Trimming =
                        StringTrimming.EllipsisCharacter
                };

            const float barTop = 68;

            const float barHeight = 56;

            float tickWidth =
                (float)Math.Ceiling(
                    graphics.MeasureString(
                        "12 AM",
                        labelFont
                    ).Width
                ) + 4;

            float inset =
                tickWidth / 2 + 8;

            float trackWidth =
                width - 2 * inset;

            if (trackWidth <= 0)
                return;

            float HourX(float hour)
            {
                return inset +
                       trackWidth * hour / 24f;
            }


            // ======================================
            // EMPTY TIMELINE BACKGROUND
            // ======================================

            RectangleF trackBounds =
                new RectangleF(
                    inset,
                    barTop,
                    trackWidth,
                    barHeight
                );

            using (GraphicsPath trackPath =
                RoundedRect(trackBounds, 10))
            using (SolidBrush trackBrush =
                new SolidBrush(
                    ThemeManager.Tinted(Color.FromArgb(38, 46, 85))
                ))
            {
                graphics.FillPath(
                    trackBrush,
                    trackPath
                );
            }


            // ======================================
            // DRAW REAL SCHEDULES
            // ======================================

            ScheduleItem[] scheduleSnapshot;
            string currentLoadError;
            lock (schedulesLock)
            {
                scheduleSnapshot = schedules.ToArray();
                currentLoadError = loadError;
            }

            List<List<(double Start, double End)>>
                lanes = new();

            List<(ScheduleItem Item,
                  double Start,
                  double End,
                  int Lane)> segments = new();

            foreach (ScheduleItem item in scheduleSnapshot)
            {
                double start =
                    item.StartTime.TotalHours;

                // No end time means a point event.
                double end =
                    item.EndTime?.TotalHours
                    ?? Math.Min(24, start + 0.25);

                if (end <= start)
                {
                    end = Math.Min(
                        24,
                        start + 0.25
                    );
                }

                int laneIndex = -1;

                for (int i = 0; i < lanes.Count; i++)
                {
                    bool overlaps =
                        lanes[i].Any(interval =>
                            start < interval.End &&
                            end > interval.Start);

                    if (!overlaps)
                    {
                        laneIndex = i;

                        break;
                    }
                }

                if (laneIndex == -1)
                {
                    laneIndex = lanes.Count;

                    lanes.Add(
                        new List<(double, double)>()
                    );
                }

                lanes[laneIndex].Add(
                    (start, end)
                );

                segments.Add(
                    (item, start, end, laneIndex)
                );
            }

            float laneHeight =
                barHeight / Math.Max(1, lanes.Count);

            foreach (var segment in segments)
            {
                ScheduleItem item =
                    segment.Item;

                float startX =
                    HourX((float)segment.Start);

                float endX =
                    HourX((float)segment.End);

                float segmentWidth =
                    Math.Min(
                        Math.Max(3, endX - startX - 2),
                        HourX(24) - startX
                    );

                if (segmentWidth <= 0)
                    continue;

                RectangleF bounds =
                    new RectangleF(
                        startX,
                        barTop +
                            segment.Lane * laneHeight,

                        segmentWidth,

                        Math.Max(1, laneHeight - 1)
                    );

                Color color = item.IsEnabled
                    ? item.Color
                    : Color.FromArgb(80, 85, 110);

                using GraphicsPath path =
                    RoundedRect(bounds, 8);

                using LinearGradientBrush gradient =
                    new LinearGradientBrush(
                        bounds,
                        ControlPaint.Light(color, 0.25f),
                        color,
                        LinearGradientMode.Vertical
                    );

                graphics.FillPath(
                    gradient,
                    path
                );

                if (bounds.Width > 60 &&
                    bounds.Height > 18)
                {
                    using var scheduleText = new SolidBrush(ThemeManager.Text(Color.White, ControlPaint.Light(color, .25f)));
                    graphics.DrawString(
                        item.Name,
                        labelFont,
                        scheduleText,
                        bounds,
                        centered
                    );
                }

                string startText =
                    FormatTime(item.StartTime);

                string endText =
                    item.EndTime.HasValue
                        ? FormatTime(item.EndTime.Value)
                        : "No end time";

                string status =
                    item.IsEnabled
                        ? "Enabled"
                        : "Disabled";

                string tooltip =
                    item.Name + "\n" +
                    startText + " - " + endText + "\n" +
                    status;

                hitAreas.Add(
                    (bounds, tooltip)
                );
            }


            // ======================================
            // EMPTY STATE
            // ======================================

            if (scheduleSnapshot.Length == 0)
            {
                string message =
                    string.IsNullOrEmpty(currentLoadError)
                        ? "No schedules for today"
                        : currentLoadError;

                graphics.DrawString(
                    message,
                    labelFont,
                    secondaryText,
                    trackBounds,
                    centered
                );
            }


            // ======================================
            // TIME LABELS
            // ======================================

            using Pen tickPen =
                new Pen(
                    ThemeManager.Line(Color.FromArgb(107, 120, 164))
                );

            int hourStep =
                trackWidth >= 8 * (tickWidth + 8)
                    ? 3
                    : trackWidth >= 4 * (tickWidth + 8)
                        ? 6
                        : trackWidth >= 2 * (tickWidth + 8)
                            ? 12
                            : 24;

            for (int hour = 0;
                 hour <= 24;
                 hour += 3)
            {
                float x = HourX(hour);

                graphics.DrawLine(
                    tickPen,
                    x,
                    barTop - 7,
                    x,
                    barTop - 3
                );

                if (hour % hourStep == 0)
                {
                    string label =
                        DateTime.Today
                            .AddHours(hour)
                            .ToString(
                                "h tt",
                                CultureInfo.InvariantCulture
                            );

                    graphics.DrawString(
                        label,
                        labelFont,
                        secondaryText,

                        new RectangleF(
                            x - tickWidth / 2,
                            34,
                            tickWidth,
                            22
                        ),

                        centered
                    );
                }
            }


            // ======================================
            // CURRENT TIME INDICATOR
            // ======================================

            DateTime now = DateTime.Now;

            float currentX =
                HourX(
                    (float)now.TimeOfDay.TotalHours
                );

            using Pen indicator =
                new Pen(ThemeManager.Accent(Color.White), 2)
                {
                    DashStyle = DashStyle.Dash
                };

            graphics.DrawLine(
                indicator,
                currentX,
                barTop - 3,
                currentX,
                barTop + barHeight + 4
            );

            graphics.FillEllipse(
                marker,
                currentX - 4,
                barTop + barHeight,
                8,
                8
            );


            // ======================================
            // CURRENT TIME BADGE
            // ======================================

            string currentTime =
                now.ToString(
                    "h:mm tt",
                    CultureInfo.InvariantCulture
                );

            float badgeWidth =
                (float)Math.Ceiling(
                    graphics.MeasureString(
                        currentTime,
                        badgeFont
                    ).Width
                ) + 24;

            badgeWidth =
                Math.Min(badgeWidth, width - 8);

            float badgeX =
                Math.Clamp(
                    currentX - badgeWidth / 2,
                    4,
                    width - badgeWidth - 4
                );

            RectangleF badge =
                new RectangleF(
                    badgeX,
                    3,
                    badgeWidth,
                    25
                );

            using GraphicsPath badgePath =
                RoundedRect(badge, 8);

            using SolidBrush purple =
                new SolidBrush(
                    ThemeManager.Accent(Color.FromArgb(103, 60, 213))
                );

            graphics.FillPath(
                purple,
                badgePath
            );

            graphics.DrawString(
                currentTime,
                badgeFont,
                white,
                badge,
                centered
            );


            // ======================================
            // DRAW SCHEDULE LEGEND
            // ======================================

            float legendWidth = width - 16;

            const float minimumItemWidth = 150;

            int columns =
                Math.Max(
                    1,
                    (int)(legendWidth /
                          minimumItemWidth)
                );

            float columnWidth =
                legendWidth / columns;

            int maximumVisibleItems =
                columns * 3;

            int visibleItems =
                Math.Min(
                    scheduleSnapshot.Length,
                    maximumVisibleItems
                );

            bool hasMore =
                scheduleSnapshot.Length > maximumVisibleItems;

            if (hasMore)
                visibleItems--;

            using StringFormat legendFormat =
                new StringFormat
                {
                    FormatFlags =
                        StringFormatFlags.NoWrap,

                    Trimming =
                        StringTrimming.EllipsisCharacter,

                    LineAlignment =
                        StringAlignment.Center
                };

            for (int i = 0;
                 i < visibleItems;
                 i++)
            {
                ScheduleItem item =
                    scheduleSnapshot[i];

                float x =
                    8 + i % columns * columnWidth;

                float y =
                    143 + i / columns * 19;

                Color color = item.IsEnabled
                    ? item.Color
                    : Color.FromArgb(80, 85, 110);

                using SolidBrush swatch =
                    new SolidBrush(color);

                using GraphicsPath swatchPath =
                    RoundedRect(
                        new RectangleF(
                            x,
                            y + 3,
                            12,
                            12
                        ),
                        3
                    );

                graphics.FillPath(
                    swatch,
                    swatchPath
                );

                string name = item.Name;

                if (!item.IsEnabled)
                {
                    name += " (Off)";
                }

                RectangleF legendBounds =
                    new RectangleF(
                        x + 18,
                        y,
                        columnWidth - 22,
                        19
                    );

                graphics.DrawString(
                    name,
                    labelFont,
                    secondaryText,
                    legendBounds,
                    legendFormat
                );

                hitAreas.Add(
                    (legendBounds, name)
                );
            }

            if (hasMore)
            {
                int i = visibleItems;

                float x =
                    8 + i % columns * columnWidth;

                float y =
                    143 + i / columns * 19;

                graphics.DrawString(
                    "+" +
                    (scheduleSnapshot.Length - visibleItems) +
                    " more",

                    labelFont,
                    secondaryText,
                    x,
                    y
                );
            }
        }


        // ==========================================
        // FORMAT TIME
        // ==========================================

        private static string FormatTime(
            TimeSpan time)
        {
            return DateTime.Today
                .Add(time)
                .ToString(
                    "h:mm tt",
                    CultureInfo.InvariantCulture
                );
        }


        // ==========================================
        // SHOW SCHEDULE DETAILS ON HOVER
        // ==========================================

        protected override void OnMouseMove(
            MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (drawingScale <= 0)
                return;

            PointF mousePoint =
                new PointF(
                    e.X / drawingScale,
                    e.Y / drawingScale
                );

            string tooltip = "";

            foreach (var area in hitAreas)
            {
                if (area.Bounds.Contains(mousePoint))
                {
                    tooltip = area.Text;

                    break;
                }
            }

            if (tooltip != currentTooltip)
            {
                currentTooltip = tooltip;

                scheduleToolTip.SetToolTip(
                    this,
                    tooltip
                );
            }

            Cursor = string.IsNullOrEmpty(tooltip)
                ? Cursors.Default
                : Cursors.Hand;
        }


        protected override void OnMouseLeave(
            EventArgs e)
        {
            base.OnMouseLeave(e);

            currentTooltip = "";

            scheduleToolTip.Hide(this);

            scheduleToolTip.SetToolTip(this, "");

            Cursor = Cursors.Default;
        }


        // ==========================================
        // DISPOSE
        // ==========================================

        protected override void Dispose(
            bool disposing)
        {
            if (disposing)
            {
                CancellationTokenSource? activeCts = loadCts;
                if (activeCts != null)
                {
                    try
                    {
                        activeCts.Cancel();
                    }
                    catch (ObjectDisposedException) { }
                }

                clock.Stop();

                clock.Dispose();

                scheduleToolTip.Dispose();
            }

            base.Dispose(disposing);
        }


        // ==========================================
        // ROUNDED RECTANGLE
        // ==========================================

        private static GraphicsPath RoundedRect(
            RectangleF rect,
            float radius)
        {
            GraphicsPath path =
                new GraphicsPath();

            float diameter =
                Math.Min(
                    radius * 2,
                    Math.Min(
                        rect.Width,
                        rect.Height
                    )
                );

            if (diameter <= 0)
                return path;

            path.AddArc(
                rect.X,
                rect.Y,
                diameter,
                diameter,
                180,
                90
            );

            path.AddArc(
                rect.Right - diameter,
                rect.Y,
                diameter,
                diameter,
                270,
                90
            );

            path.AddArc(
                rect.Right - diameter,
                rect.Bottom - diameter,
                diameter,
                diameter,
                0,
                90
            );

            path.AddArc(
                rect.X,
                rect.Bottom - diameter,
                diameter,
                diameter,
                90,
                90
            );

            path.CloseFigure();

            return path;
        }
    }
}
