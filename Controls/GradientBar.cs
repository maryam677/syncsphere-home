using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.ComponentModel;
using System.Numerics;

namespace WinFormsApp2.Controls
{
    // A rainbow color bar. Click on it to pick a custom color.
    public class GradientBar : Control
    {
        // The colors of the bar from left to right
        private readonly Color[] colors =
        {
            Color.FromArgb(124, 58, 237),   // purple
            Color.FromArgb(59, 130, 246),   // blue
            Color.FromArgb(6, 182, 212),    // cyan
            Color.FromArgb(16, 185, 129),   // green
            Color.FromArgb(245, 158, 11),   // yellow
            Color.FromArgb(249, 115, 22),   // orange
            Color.FromArgb(236, 72, 153)    // pink
        };

        private float markerPosition = 0f;
        private bool picking;

        public event EventHandler? ColorPicked;
        internal event EventHandler? ColorPreviewChanged;
        internal event EventHandler? PickCanceled;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color PickedColor { get; private set; } = Color.FromArgb(124, 58, 237);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public float MarkerPosition
        {
            get { return markerPosition; }
            set
            {
                float next = Math.Clamp(value, 0f, 1f);
                SetMarker(next, GetColorAt(next));
            }
        }

        public GradientBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);

            BackColor = Color.Transparent;
            Size = new Size(300, 22);
            Cursor = Cursors.Hand;
        }

        // Returns the color at a position between 0 and 1
        public Color GetColorAt(float position)
        {
            float scaled = position * (colors.Length - 1);
            int index = (int)Math.Floor(scaled);
            if (index >= colors.Length - 1) return colors[colors.Length - 1];
            if (index < 0) return colors[0];

            float t = scaled - index;
            Color a = colors[index];
            Color b = colors[index + 1];
            return Color.FromArgb(
                (int)MathF.Round(a.R + (b.R - a.R) * t),
                (int)MathF.Round(a.G + (b.G - a.G) * t),
                (int)MathF.Round(a.B + (b.B - a.B) * t));
        }

        // Restore the actual color on the thumb at the closest point on the gradient.
        // Programmatic changes neither preview nor commit a user selection.
        internal void ShowColor(Color color)
        {
            float position = 0f;
            float bestDistance = float.MaxValue;
            var target = new Vector3(color.R, color.G, color.B);
            for (int i = 0; i < colors.Length - 1; i++)
            {
                var start = new Vector3(colors[i].R, colors[i].G, colors[i].B);
                var end = new Vector3(colors[i + 1].R, colors[i + 1].G, colors[i + 1].B);
                var segment = end - start;
                float offset = Math.Clamp(Vector3.Dot(target - start, segment) / segment.LengthSquared(), 0f, 1f);
                float distance = Vector3.DistanceSquared(target, start + segment * offset);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    position = (i + offset) / (colors.Length - 1);
                }
            }
            SetMarker(position, color);
        }

        private void SetMarker(float position, Color color)
        {
            if (markerPosition == position && PickedColor.ToArgb() == color.ToArgb()) return;
            markerPosition = position;
            PickedColor = color;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            picking = true;
            Capture = true;
            PreviewAt(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (picking) PreviewAt(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (picking && e.Button == MouseButtons.Left)
            {
                PreviewAt(e.X);
                picking = false;
                Capture = false;
                ColorPicked?.Invoke(this, EventArgs.Empty);
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && picking)
            {
                picking = false;
                PickCanceled?.Invoke(this, EventArgs.Empty);
            }
            base.OnMouseCaptureChanged(e);
        }

        private void PreviewAt(int x)
        {
            int span = Math.Max(1, Width - Height);
            float position = Math.Clamp((float)(x - Height / 2) / span, 0f, 1f);
            float stop = MathF.Round(position * (colors.Length - 1)) / (colors.Length - 1);
            if (Math.Abs(position - stop) * span <= 2f)
                position = stop;
            var color = GetColorAt(position);
            if (position == markerPosition && color.ToArgb() == PickedColor.ToArgb()) return;
            SetMarker(position, color);
            ColorPreviewChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int barHeight = Height - 8;
            Rectangle bar = new Rectangle(Height / 2, 4, Width - Height, barHeight);
            if (bar.Width <= 0 || bar.Height <= 0) return;

            using (LinearGradientBrush brush = new LinearGradientBrush(bar, colors[0], colors[colors.Length - 1], 0f))
            using (GraphicsPath path = RoundedPanel.GetRoundedRectPath(bar, barHeight / 2))
            {
                ColorBlend blend = new ColorBlend();
                blend.Colors = colors;
                blend.Positions = new float[] { 0f, 1f / 6, 2f / 6, 3f / 6, 4f / 6, 5f / 6, 1f };
                brush.InterpolationColors = blend;
                g.FillPath(brush, path);
            }

            // White marker circle
            int x = bar.Left + (int)(bar.Width * markerPosition);
            int size = Height - 2;
            using (SolidBrush fill = new SolidBrush(PickedColor))
            using (Pen ring = new Pen(ThemeManager.Accent(Color.White), 2.5f))
            {
                g.FillEllipse(fill, x - size / 2, 1, size - 1, size - 1);
                g.DrawEllipse(ring, x - size / 2, 1, size - 1, size - 1);
            }
        }
    }
}
