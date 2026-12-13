
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.ComponentModel;
namespace WinFormsApp2.classes
{
    public class AutomationDonutChart : Control
    {
        private int enabledCount;
        private int disabledCount;

        public event EventHandler? CountsChanged;

        [DefaultValue(0)]
        public int EnabledCount
        {
            get => enabledCount;
            set => SetCount(ref enabledCount, value);
        }

        [DefaultValue(0)]
        public int DisabledCount
        {
            get => disabledCount;
            set => SetCount(ref disabledCount, value);
        }

        private void SetCount(ref int count, int value)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (count == value)
                return;

            count = value;
            Invalidate();
            CountsChanged?.Invoke(this, EventArgs.Empty);
        }

        public AutomationDonutChart()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(22, 29, 63);
            Size = new Size(180, 180);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            long total = EnabledCount + (long)DisabledCount;

            int side = Math.Min(ClientSize.Width, ClientSize.Height);
            int stroke = Math.Clamp(side / 12, 2, 15 * DeviceDpi / 96);
            int diameter = side - 2 * stroke - 4;
            if (diameter <= 0)
                return;

            Rectangle circle = new Rectangle(
                (ClientSize.Width - diameter) / 2,
                (ClientSize.Height - diameter) / 2, diameter, diameter);

            using Pen backgroundPen =
                new Pen(ThemeManager.Line(Color.FromArgb(60, 65, 95)), stroke);

            using Pen greenPen =
                new Pen(Color.FromArgb(49, 227, 128), stroke);

            using Pen redPen =
                new Pen(Color.FromArgb(255, 90, 110), stroke);

            g.DrawEllipse(backgroundPen, circle);

            if (total > 0)
            {
                float angle = 360f * EnabledCount / total;

                if (EnabledCount == total)
                {
                    g.DrawEllipse(greenPen, circle);
                }
                else if (DisabledCount == total)
                {
                    g.DrawEllipse(redPen, circle);
                }
                else
                {
                    g.DrawArc(greenPen, circle, -90, angle);
                    g.DrawArc(redPen, circle,
                        -90 + angle, 360f - angle);
                }
            }

            using Font numberFont =
                new Font("Segoe UI", Math.Clamp(diameter / 4f, 6, 34), FontStyle.Bold, GraphicsUnit.Pixel);

            using Font labelFont =
                new Font("Segoe UI", Math.Clamp(diameter / 10f, 5, 13), GraphicsUnit.Pixel);

            using Brush brush = new SolidBrush(ThemeManager.Text(Color.White, BackColor));

            using StringFormat format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };

            g.DrawString(total.ToString(), numberFont, brush,
                new Rectangle(0, ClientSize.Height / 2 - 30, ClientSize.Width, 40), format);

            g.DrawString(total == 0 ? "No data" : "Total", labelFont, brush,
                new Rectangle(0, ClientSize.Height / 2 + 10, ClientSize.Width, 25), format);
        }
    }
}
