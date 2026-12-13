using System.Drawing.Drawing2D;

namespace WinFormsApp2.Controls;

// Shared by both executables. Keep Panel background colors and images intact.
public sealed class RoundedCard : Panel
{
    private GraphicsPath? corners;

    public RoundedCard()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SizeChanged += (_, _) => RebuildCorners();
        DpiChangedAfterParent += (_, _) => RebuildCorners();
        RebuildCorners();
    }

    private void RebuildCorners()
    {
        corners?.Dispose();
        corners = null;
        if (Width < 2 || Height < 2)
        {
            Region = null;
            return;
        }

        float radius = 16f * DeviceDpi / 96;
        var bounds = new RectangleF(0, 0, Width, Height);
        using var clip = CreatePath(bounds, Math.Max(0, radius - 2));
        Region = new Region(clip);
        corners = CreatePath(bounds, radius);
        corners.AddRectangle(RectangleF.Inflate(bounds, 1, 1));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (corners is null || Parent is null) return;
        Control backdrop = Parent;
        while (backdrop.BackColor.A < 255 && backdrop.Parent is not null)
            backdrop = backdrop.Parent;
        using var fill = new SolidBrush(backdrop.BackColor);
        var state = e.Graphics.Save();
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillPath(fill, corners);
        e.Graphics.Restore(state);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) corners?.Dispose();
        base.Dispose(disposing);
    }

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
}
