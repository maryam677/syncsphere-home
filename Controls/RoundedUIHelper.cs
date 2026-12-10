using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WinFormsApp2.Controls
{
    public static class RoundedUIHelper
    {
        public const int CardRadius = 16;
        public const int ButtonRadius = 8;
        public const int InputRadius = 8;
        public const int PopupRadius = CardRadius;

        private static readonly ConditionalWeakTable<Control, CornerStyle> styles = new();
        private static readonly ConditionalWeakTable<Control, object> watched = new();
        private static readonly ConditionalWeakTable<Panel, object> customPanels = new();
        private static readonly ConditionalWeakTable<Control, object> exclusions = new();

        public static GraphicsPath CreatePath(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return path;

            float diameter = Math.Min(Math.Max(0, 2 * radius), Math.Min(bounds.Width, bounds.Height));
            if (diameter == 0)
            {
                path.AddRectangle(bounds);
                return path;
            }

            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static float ScaleRadius(Control control, int radius) => radius * control.DeviceDpi / 96f;

        internal static void ApplyToForm(Form form, bool popup = false)
        {
            if (LicenseManager.UsageMode != LicenseUsageMode.Designtime)
                form.Load += (_, _) =>
                {
                    form.SuspendLayout();
                    try
                    {
                        Watch(form, popup);
                        ThemeManager.Attach(form);
                    }
                    finally { form.ResumeLayout(); }
                };
        }

        private static void Watch(Control control, bool popup)
        {
            if (control.Site?.DesignMode == true || watched.TryGetValue(control, out _))
                return;

            watched.Add(control, new object());
            ApplyPalette(control);
            // Composite WinForms controls own the layout of their embedded editors.
            if (control is UpDownBase or DateTimePicker or DataGridView or ToolStrip)
                return;
            control.ControlAdded += (_, e) =>
            {
                if (e.Control is { } child)
                    Watch(child, popup);
            };
            foreach (Control child in control.Controls.Cast<Control>().ToArray())
                Watch(child, popup);

            int radius = popup && control.Parent is Form ? PopupRadius : CardRadius;
            switch (control)
            {
                case RoundedPanel rounded:
                    rounded.BorderRadius = radius;
                    break;
                case Panel panel when IsCard(panel):
                    Apply(panel, radius);
                    break;
                case Button button when button.GetType() == typeof(Button) &&
                    button.FlatStyle is FlatStyle.Flat or FlatStyle.Standard &&
                    button.Image is null && button.ImageList is null && button.BackgroundImage is null &&
                    button.Text.Any(char.IsLetterOrDigit):
                    Apply(button, ButtonRadius);
                    break;
            }
        }

        private static void ApplyPalette(Control control)
        {
            if (SystemInformation.HighContrast)
                return;

            Color background = control.BackColor;
            Color surface = background.ToArgb() switch
            {
                unchecked((int)0xFF0A0F26) => Color.FromArgb(16, 12, 31),
                unchecked((int)0xFF141B3B) => Color.FromArgb(27, 22, 48),
                unchecked((int)0xFF252A50) => Color.FromArgb(38, 30, 65),
                unchecked((int)0xFF263052) => Color.FromArgb(44, 35, 72),
                _ => background
            };
            if (surface.ToArgb() != background.ToArgb())
                control.BackColor = surface;

            if (control is Button { FlatStyle: FlatStyle.Flat, UseVisualStyleBackColor: false } button &&
                button.Image is null && button.BackgroundImage is null && surface.A == 255 &&
                !surface.IsSystemColor && surface.GetBrightness() < .6f)
            {
                if (button.FlatAppearance.MouseOverBackColor.IsEmpty)
                    button.FlatAppearance.MouseOverBackColor = BlendSurface(surface, Color.White, 13);
                if (button.FlatAppearance.MouseDownBackColor.IsEmpty)
                    button.FlatAppearance.MouseDownBackColor = BlendSurface(surface, Color.Black, 16);
            }

            if (control is DataGridView grid && grid.SelectionMode == DataGridViewSelectionMode.FullRowSelect &&
                grid.DefaultCellStyle.SelectionBackColor == SystemColors.Highlight)
            {
                grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(86, 59, 143);
                grid.DefaultCellStyle.SelectionForeColor = Color.White;
            }
        }

        private static Color BlendSurface(Color start, Color end, int percent)
        {
            int Mix(int from, int to) => from + (to - from) * percent / 100;
            return Color.FromArgb(Mix(start.R, end.R), Mix(start.G, end.G), Mix(start.B, end.B));
        }

        private static bool IsCard(Panel panel) =>
            panel.GetType() == typeof(Panel) && !panel.AutoScroll &&
            !customPanels.TryGetValue(panel, out _) &&
            panel.Dock != DockStyle.Fill &&
            !panel.Name.Contains("Chart", StringComparison.OrdinalIgnoreCase) &&
            !panel.Name.EndsWith("Host", StringComparison.OrdinalIgnoreCase) &&
            (panel.BackgroundImage != null || panel.BorderStyle != BorderStyle.None ||
             (panel.BackColor.A == 255 && panel.BackColor != panel.Parent?.BackColor));

        internal static void UseCustomPanelPainting(Panel panel) =>
            customPanels.GetValue(panel, _ => new object());

        internal static void Exclude(Control control) => exclusions.GetValue(control, _ => new object());

        internal static void Apply(Control control, int radius, bool clip = true)
        {
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime || exclusions.TryGetValue(control, out _))
                return;
            var style = styles.GetValue(control, target => new CornerStyle(target));
            style.Update(radius, clip);
        }

        internal static int ScalePixels(Control control, int pixels) => (int)Math.Round(ScaleRadius(control, pixels));

        private sealed class CornerStyle
        {
            private readonly Control control;
            private readonly NativeSurfacePaint? nativePaint;
            private GraphicsPath? corners;
            private GraphicsPath? buttonBorder;
            private Rectangle[] cornerContent = [];
            private int radius;
            private bool clip;

            internal CornerStyle(Control control)
            {
                this.control = control;
                if (control is Button button)
                {
                    int borderWidth = button.FlatAppearance.BorderSize;
                    nativePaint = new NativeSurfacePaint(button,
                        graphics => PaintButtonBorder(button, borderWidth, graphics));
                }
                else if (control is Panel)
                    nativePaint = new NativeSurfacePaint(control, PaintCorners);
                else
                    control.Paint += (_, e) => PaintCorners(e.Graphics);

                control.SizeChanged += (_, _) => Rebuild();
                control.DpiChangedAfterParent += (_, _) => Rebuild();
                if (control is Panel)
                    control.Layout += (_, _) =>
                    {
                        if (clip && !cornerContent.SequenceEqual(GetCornerContent()))
                            Rebuild();
                    };
                control.Disposed += (_, _) =>
                {
                    nativePaint?.Detach();
                    corners?.Dispose();
                    buttonBorder?.Dispose();
                };
            }

            internal void Update(int newRadius, bool newClip)
            {
                if (radius == newRadius && clip == newClip)
                    return;
                if (clip && !newClip)
                    control.Region = null;
                radius = newRadius;
                clip = newClip;
                Rebuild();
            }

            private void Rebuild()
            {
                corners?.Dispose();
                corners = null;
                buttonBorder?.Dispose();
                buttonBorder = null;
                var bounds = new RectangleF(0, 0, control.Width, control.Height);
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    float scaled = ScaleRadius(control, radius);
                    if (control is Button)
                        buttonBorder = CreatePath(new RectangleF(.7f, .7f, bounds.Width - 1.4f, bounds.Height - 1.4f),
                            Math.Max(0, scaled - 1));
                    else
                    {
                        corners = CreatePath(bounds, scaled);
                        corners.AddRectangle(RectangleF.Inflate(bounds, 2, 2));
                    }
                    if (clip)
                    {
                        // Leave a narrow edge for antialiasing inside the native window region.
                        using var clipPath = CreatePath(bounds, control is Button ? scaled : Math.Max(0, scaled - 2));
                        var region = new Region(clipPath);
                        cornerContent = control is Panel ? GetCornerContent() : [];
                        foreach (Rectangle childBounds in cornerContent)
                            region.Union(childBounds);
                        control.Region = region;
                    }
                }
                else if (clip)
                {
                    control.Region = null;
                }
                control.Invalidate();
            }

            private Rectangle[] GetCornerContent()
            {
                float inset = Math.Min(ScaleRadius(control, radius), Math.Min(control.Width, control.Height) / 2f);
                return control.Controls.Cast<Control>().Select(child => child.Bounds)
                    .Where(bounds =>
                        (bounds.Left < inset || bounds.Right > control.Width - inset) &&
                        (bounds.Top < inset || bounds.Bottom > control.Height - inset))
                    .ToArray();
            }

            private void PaintCorners(Graphics graphics)
            {
                if (corners is null || control.Parent is not { } parent)
                    return;

                Color background = parent is RoundedPanel rounded ? ThemeManager.Surface(rounded.FillColor) : parent.BackColor;
                while (background.A < 255 && parent.Parent is { } ancestor)
                {
                    parent = ancestor;
                    background = parent is RoundedPanel surface ? ThemeManager.Surface(surface.FillColor) : parent.BackColor;
                }

                var state = graphics.Save();
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var brush = new SolidBrush(background);
                graphics.FillPath(brush, corners);
                graphics.Restore(state);
            }

            private void PaintButtonBorder(Button button, int borderWidth, Graphics graphics)
            {
                if (buttonBorder is null || button.Width < 3 || button.Height < 3)
                    return;
                Color border = button.FlatAppearance.BorderColor;
                if (border.IsEmpty)
                {
                    int opacity = borderWidth == 0 ? 100 : 220;
                    border = Color.FromArgb(opacity, button.ForeColor);
                }
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(border, Math.Max(1, ScalePixels(button, borderWidth)));
                graphics.DrawPath(pen, buttonBorder);
            }
        }

        // Keep the native window responsible for its normal painting and input messages.
        private sealed class NativeSurfacePaint : NativeWindow
        {
            private const int PaintMessage = 0x000F;
            private const int NonClientPaintMessage = 0x0085;
            private const uint WindowDc = 0x00000001;
            private const uint CachedDc = 0x00000002;
            private const uint ClipChildren = 0x00000008;
            private readonly Action<Graphics> paint;

            internal NativeSurfacePaint(Control control, Action<Graphics> paint)
            {
                this.paint = paint;
                control.HandleCreated += (_, _) => AssignHandle(control.Handle);
                control.HandleDestroyed += (_, _) => Detach();
                if (control.IsHandleCreated)
                    AssignHandle(control.Handle);
            }

            internal void Detach()
            {
                if (Handle != IntPtr.Zero)
                    ReleaseHandle();
            }

            protected override void WndProc(ref Message message)
            {
                base.WndProc(ref message);
                if (message.Msg is not (PaintMessage or NonClientPaintMessage) || Handle == IntPtr.Zero)
                    return;

                IntPtr window = Handle;
                IntPtr dc = GetDCEx(window, IntPtr.Zero, WindowDc | CachedDc | ClipChildren);
                if (dc == IntPtr.Zero)
                    return;
                try
                {
                    using var graphics = Graphics.FromHdc(dc);
                    paint(graphics);
                }
                finally
                {
                    ReleaseDC(window, dc);
                }
            }

            [DllImport("user32.dll", ExactSpelling = true)]
            private static extern IntPtr GetDCEx(IntPtr window, IntPtr clipRegion, uint flags);

            [DllImport("user32.dll", ExactSpelling = true)]
            private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        }
    }
}
