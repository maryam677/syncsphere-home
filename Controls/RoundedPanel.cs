using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinFormsApp2.Controls
{
    // A panel with rounded corners and a border, used for all the cards.
    // Drag it from the Toolbox like a normal Panel and change FillColor, BorderColor and BorderRadius.
    public class RoundedPanel : Panel
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public int BorderRadius { get; set; } = RoundedUIHelper.CardRadius;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color BorderColor { get; set; } = Color.FromArgb(56, 43, 99);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public float BorderThickness { get; set; } = 1f;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color FillColor { get; set; } = Color.FromArgb(27, 21, 56);

        public RoundedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);

            BackColor = Color.Transparent;
            Padding = new Padding(12);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float stroke = Math.Clamp(BorderThickness, 0f, Math.Min(Width, Height));
            float inset = Math.Max(0.5f, stroke / 2f);
            var rect = new RectangleF(inset, inset, Width - 2 * inset, Height - 2 * inset);
            if (rect.Width <= 0 || rect.Height <= 0) return;

            using (GraphicsPath path = RoundedUIHelper.CreatePath(rect, RoundedUIHelper.ScaleRadius(this, BorderRadius)))
            {
                // Background fill
                using (SolidBrush brush = new SolidBrush(ThemeManager.Surface(FillColor)))
                {
                    g.FillPath(brush, path);
                }

                // Border outline
                if (stroke > 0)
                {
                    using (Pen pen = new Pen(ThemeManager.Line(BorderColor), stroke))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }
        }

        public static GraphicsPath GetRoundedRectPath(Rectangle rect, int radius) =>
            RoundedUIHelper.CreatePath(rect, radius);
    }
}
