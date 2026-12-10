using System.ComponentModel;
using System.Data;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Data.SqlClient;
using Microsoft.Win32;
using WinFormsApp2.Controls;

namespace WinFormsApp2.classes;

internal static class ThemeManager
{
    internal const string Dark = "Dark";
    internal const string Light = "Light";
    internal const string SystemDefault = "System Default";

    private static readonly Color Canvas = Color.FromArgb(246, 245, 250);
    private static readonly Color Paper = Color.White;
    private static readonly Color TintedSurface = Color.FromArgb(239, 234, 248);
    private static readonly Color Ink = Color.FromArgb(35, 26, 54);
    private static readonly Color MutedInk = Color.FromArgb(86, 76, 106);
    private static readonly Color Purple = Color.FromArgb(103, 54, 185);
    private static readonly Color HoverPurple = Color.FromArgb(80, 40, 151);
    private static readonly Color Outline = Color.FromArgb(200, 187, 220);
    private static readonly ConditionalWeakTable<Control, ControlColors> Controls = new();
    private static readonly HashSet<Form> Forms = new();
    private static readonly SemaphoreSlim SaveGate = new(1, 1);

    private static Control? dispatcher;
    private static bool applying;
    private static int preferenceVersion;
    private static int preferenceUser;
    private static string savedPreference = Dark;

    internal static string Preference { get; private set; } = Dark;
    internal static bool IsLight { get; private set; }

    internal static void Initialize()
    {
        if (dispatcher != null || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        dispatcher = new Control();
        _ = dispatcher.Handle;
        SystemEvents.UserPreferenceChanged += OnWindowsPreferenceChanged;
        Application.ApplicationExit += OnApplicationExit;
    }

    private static void OnApplicationExit(object? sender, EventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnWindowsPreferenceChanged;
        Application.ApplicationExit -= OnApplicationExit;
        dispatcher?.Dispose();
        dispatcher = null;
    }

    private static void OnWindowsPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        UiThreadHelper.RunSafe(dispatcher, () =>
        {
            if (Preference == SystemDefault)
                ApplyPreference();
        });

    internal static string Normalize(object? value) => value?.ToString()?.Trim().ToUpperInvariant() switch
    {
        "LIGHT" or "LIGHT MODE" => Light,
        "SYSTEM DEFAULT" => SystemDefault,
        _ => Dark
    };

    internal static async Task RestoreAsync(int userId, CancellationToken token)
    {
        int version = ++preferenceVersion;
        string preference = Dark;
        await SaveGate.WaitAsync(token);
        try
        {
            preference = Normalize(await DatabaseHelper.ExecuteScalarAsync(
                "SELECT Theme FROM dbo.UserSettings WHERE UserID = @UserID;", token,
                new SqlParameter("@UserID", userId)));
        }
        catch (SqlException ex) when (!token.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine("Unable to read theme preference: " + ex.Message);
        }
        finally
        {
            SaveGate.Release();
        }

        token.ThrowIfCancellationRequested();
        if (UserSession.UserID == userId && version == preferenceVersion)
        {
            preferenceUser = userId;
            savedPreference = Preference = preference;
            ApplyPreference();
        }
    }

    internal static void Reset()
    {
        preferenceVersion++;
        preferenceUser = 0;
        savedPreference = Preference = Dark;
        ApplyPreference();
    }

    internal static async Task SaveAsync(int userId, string preference)
    {
        if (userId <= 0 || userId != UserSession.UserID)
            return;

        int version = ++preferenceVersion;
        preferenceUser = userId;
        Preference = Normalize(preference);
        string selected = Preference;
        ApplyPreference();

        // Keep writes ordered when the selection changes several times before SQL replies.
        await SaveGate.WaitAsync();
        try
        {
            int rows = await DatabaseHelper.ExecuteNonQueryAsync("""
                UPDATE dbo.UserSettings SET Theme = @Theme, UpdatedAt = SYSDATETIME()
                WHERE UserID = @UserID;
                """, CancellationToken.None,
                new SqlParameter("@Theme", SqlDbType.NVarChar, 20) { Value = selected },
                new SqlParameter("@UserID", userId));
            if (rows != 1)
                throw new InvalidOperationException("Account settings could not be found.");

            if (preferenceUser == userId)
                savedPreference = selected;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Unable to save theme preference: " + ex.Message);
            if (version == preferenceVersion && preferenceUser == userId && UserSession.UserID == userId)
            {
                Preference = savedPreference;
                ApplyPreference();
                throw;
            }
        }
        finally
        {
            SaveGate.Release();
        }
    }

    private static void ApplyPreference()
    {
        bool light = Preference == Light || (Preference == SystemDefault && WindowsUsesLightApps());
        if (light == IsLight)
            return;

        IsLight = light;
        foreach (Form form in Forms.ToArray())
        {
            if (form.IsDisposed)
                continue;
            form.SuspendLayout();
            try { RefreshTree(form); }
            finally { form.ResumeLayout(false); }
            ApplyTitleBar(form);
            form.Invalidate(true);
        }
    }

    private static bool WindowsUsesLightApps()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is not int mode || mode != 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

    // Called after the existing rounded-control setup has established the original dark colors.
    internal static void Attach(Form form)
    {
        if (dispatcher == null || form.Site?.DesignMode == true || !Forms.Add(form))
            return;

        form.Disposed += (_, _) => Forms.Remove(form);
        form.HandleCreated += (_, _) => ApplyTitleBar(form);
        RefreshTree(form);
        ApplyTitleBar(form);
    }

    private static void RefreshTree(Control root)
    {
        if (applying || root.IsDisposed)
            return;

        applying = true;
        try { Visit(root); }
        finally { applying = false; }
    }

    private static bool HasManagedChildren(Control control) =>
        control is not (DataGridView or UpDownBase or DateTimePicker or ToolStrip);

    private static void Visit(Control control)
    {
        if (control.IsDisposed)
            return;

        if (!Controls.TryGetValue(control, out var state))
        {
            state = new ControlColors();
            Controls.Add(control, state);
            control.BackColorChanged += OnBackgroundChanged;
            control.ForeColorChanged += OnForegroundChanged;
            if (control is Button)
                control.EnabledChanged += OnButtonEnabledChanged;
            if (HasManagedChildren(control))
                control.ControlAdded += (_, e) => { if (e.Control is { } child) RefreshTree(child); };
        }

        if (IsLight)
        {
            if (!state.Themed)
                state.Capture(control);
            state.ApplyLight(control);
        }
        else if (state.Themed)
        {
            state.Restore(control);
        }

        if (HasManagedChildren(control))
        {
            foreach (Control child in control.Controls)
                Visit(child);
        }
    }

    private static void OnButtonEnabledChanged(object? sender, EventArgs e)
    {
        if (IsLight && sender is Button button)
            RefreshTree(button);
    }

    private static void OnBackgroundChanged(object? sender, EventArgs e) => OnColorChanged(sender, background: true);
    private static void OnForegroundChanged(object? sender, EventArgs e) => OnColorChanged(sender, background: false);

    private static void OnColorChanged(object? sender, bool background)
    {
        if (!IsLight || applying || sender is not Control control || control.Disposing ||
            !Controls.TryGetValue(control, out var state) || !state.Themed)
            return;

        if (background)
        {
            Color color = LocalColor(control, nameof(Control.BackColor));
            if (color == state.AppliedBackground)
                return;
            state.Background = color;
        }
        else
        {
            Color color = LocalColor(control, nameof(Control.ForeColor));
            if (color == state.AppliedForeground)
                return;
            state.Foreground = color;
        }

        RefreshTree(control);
    }

    private static Color LocalColor(Control control, string name)
    {
        var property = TypeDescriptor.GetProperties(control)[name];
        return property?.ShouldSerializeValue(control) == true && property.GetValue(control) is Color color
            ? color : Color.Empty;
    }

    // Templates may be copied while Light mode is active.
    internal static Color OriginalBackground(Control control) => OriginalColor(control, background: true);
    internal static Color OriginalForeground(Control control) => OriginalColor(control, background: false);

    private static Color OriginalColor(Control control, bool background)
    {
        if (!Controls.TryGetValue(control, out var state) || !state.Themed)
            return background ? control.BackColor : control.ForeColor;

        Color original = background ? state.Background : state.Foreground;
        if (!original.IsEmpty)
            return original;
        return control.Parent is { } parent ? OriginalColor(parent, background) :
            background ? Control.DefaultBackColor : Control.DefaultForeColor;
    }

    internal static void StyleMenu(ContextMenuStrip menu)
    {
        if (!IsLight)
            return;

        menu.Renderer = new ToolStripProfessionalRenderer(new LightMenuColors());
        menu.BackColor = Paper;
        foreach (ToolStripItem item in menu.Items)
        {
            item.BackColor = Paper;
            item.ForeColor = Text(item.ForeColor, Paper);
        }
    }

    private sealed class LightMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Paper;
        public override Color MenuItemBorder => Outline;
        public override Color MenuBorder => Outline;
        public override Color MenuItemSelected => TintedSurface;
        public override Color MenuItemSelectedGradientBegin => TintedSurface;
        public override Color MenuItemSelectedGradientEnd => TintedSurface;
    }

    private static Color VisibleBackground(Control control)
    {
        for (Control? current = control; current != null; current = current.Parent)
        {
            Color color = current is RoundedPanel rounded ? Surface(rounded.FillColor) : current.BackColor;
            if (color.A == 255)
                return color;
        }
        return Canvas;
    }

    internal static Color Surface(Color dark)
    {
        if (!IsLight || dark.IsEmpty || dark.A == 0 || dark.GetBrightness() >= .82f)
            return dark;
        return Color.FromArgb(dark.A, dark.GetBrightness() < .125f ? Canvas :
            dark.GetBrightness() < .26f ? Paper : TintedSurface);
    }

    internal static Color Tinted(Color dark) =>
        IsLight ? Color.FromArgb(dark.A, TintedSurface) : dark;

    internal static Color Text(Color dark, Color? background = null)
    {
        if (!IsLight || dark.IsEmpty)
            return dark;

        Color surface = background ?? Paper;
        if (Contrast(dark, surface) >= 4.5)
            return dark;

        Color desired = dark.GetSaturation() < .30f
            ? dark.GetBrightness() > .84f ? Ink : MutedInk
            : dark.GetHue() switch
            {
                < 18 or > 340 => Color.FromArgb(157, 33, 57),
                < 68 => Color.FromArgb(126, 73, 14),
                < 162 => Color.FromArgb(22, 106, 72),
                < 198 => Color.FromArgb(10, 103, 121),
                _ => Purple
            };
        if (Contrast(desired, surface) >= 4.5)
            return desired;
        return Contrast(Paper, surface) > Contrast(Ink, surface) ? Paper : Ink;
    }

    internal static Color Line(Color dark) => !IsLight || dark.IsEmpty ? dark : Color.FromArgb(dark.A, Outline);

    internal static Color Accent(Color dark, bool hovered = false) =>
        IsLight ? Color.FromArgb(dark.A, hovered ? HoverPurple : Purple) : dark;

    private static double Contrast(Color foreground, Color background)
    {
        static double Linear(byte value)
        {
            double channel = value / 255.0;
            return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
        }
        static double Luminance(Color color) => .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        double first = Luminance(foreground);
        double second = Luminance(background);
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }

    private static Color ButtonSurface(Color dark)
    {
        if (dark.A < 255 || dark.IsEmpty)
            return dark;
        if (dark.GetBrightness() < .30f)
            return Tinted(dark);
        if (dark.GetSaturation() < .42f)
            return Surface(dark);

        return dark.GetHue() switch
        {
            < 18 or > 340 => Color.FromArgb(169, 39, 67),
            < 68 => Color.FromArgb(135, 78, 16),
            < 162 => Color.FromArgb(22, 110, 75),
            < 198 => Color.FromArgb(15, 112, 126),
            _ => Purple
        };
    }

    private static void ApplyTitleBar(Form form)
    {
        if (!form.IsHandleCreated || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            return;
        int dark = IsLight ? 0 : 1;
        if (DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(form.Handle, 19, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private sealed class ControlColors
    {
        internal bool Themed { get; private set; }
        internal Color Background { get; set; }
        internal Color Foreground { get; set; }
        internal Color AppliedBackground { get; private set; }
        internal Color AppliedForeground { get; private set; }
        private bool visualBackColor;
        private Color hover, pressed, border, checkedColor;
        private GridColors? gridColors;

        internal void Capture(Control control)
        {
            Background = LocalColor(control, nameof(Control.BackColor));
            Foreground = LocalColor(control, nameof(Control.ForeColor));
            if (control is ButtonBase button)
            {
                visualBackColor = button.UseVisualStyleBackColor;
                hover = button.FlatAppearance.MouseOverBackColor;
                pressed = button.FlatAppearance.MouseDownBackColor;
                border = button.FlatAppearance.BorderColor;
                checkedColor = button.FlatAppearance.CheckedBackColor;
            }
            if (control is DataGridView grid)
                gridColors = new GridColors(grid);
            Themed = true;
        }

        internal void ApplyLight(Control control)
        {
            Color background = Background;
            if (control is TextBoxBase or ComboBox or ListBox or UpDownBase)
                background = Paper;
            else if (control is Button { Enabled: false } && background.A == 255)
                background = TintedSurface;
            else if (control is Button button && (button.BackgroundImage != null || button.Image != null))
                background = Purple;
            else if (control is ButtonBase || (control is Label && background == Color.FromArgb(220, 38, 38)))
                background = ButtonSurface(background);
            else
                background = Surface(background);

            if (!background.IsEmpty && control.BackColor != background)
                control.BackColor = background;

            Color text = Text(Foreground.IsEmpty ? Ink : Foreground, VisibleBackground(control));
            if (control.ForeColor != text)
                control.ForeColor = text;

            AppliedBackground = LocalColor(control, nameof(Control.BackColor));
            AppliedForeground = LocalColor(control, nameof(Control.ForeColor));

            if (control is ButtonBase buttonBase)
            {
                Color actual = VisibleBackground(control);
                Color hoverColor = Contrast(Paper, actual) > 4.5
                    ? ControlPaint.Dark(actual, .12f) : TintedSurface;
                buttonBase.FlatAppearance.MouseOverBackColor = hoverColor;
                buttonBase.FlatAppearance.MouseDownBackColor = hoverColor;
                buttonBase.FlatAppearance.CheckedBackColor = checkedColor.IsEmpty ? checkedColor : hoverColor;
                buttonBase.FlatAppearance.BorderColor = Line(border);
            }
            if (control is DataGridView grid)
                gridColors?.Apply(grid);
        }

        internal void Restore(Control control)
        {
            control.BackColor = Background;
            control.ForeColor = Foreground;
            if (control is ButtonBase button)
            {
                button.FlatAppearance.MouseOverBackColor = hover;
                button.FlatAppearance.MouseDownBackColor = pressed;
                button.FlatAppearance.BorderColor = border;
                button.FlatAppearance.CheckedBackColor = checkedColor;
                button.UseVisualStyleBackColor = visualBackColor;
            }
            if (control is DataGridView grid)
                gridColors?.Restore(grid);
            gridColors = null;
            Themed = false;
        }
    }

    private sealed class GridColors(DataGridView grid)
    {
        private readonly Color background = grid.BackgroundColor;
        private readonly Color gridLine = grid.GridColor;
        private readonly bool nativeHeaders = grid.EnableHeadersVisualStyles;
        private readonly DataGridViewCellStyle columns = grid.ColumnHeadersDefaultCellStyle.Clone();
        private readonly DataGridViewCellStyle rows = grid.RowHeadersDefaultCellStyle.Clone();

        internal void Apply(DataGridView target)
        {
            target.BackgroundColor = Canvas;
            target.GridColor = Outline;
            target.EnableHeadersVisualStyles = false;
            ApplyCells(target.ColumnHeadersDefaultCellStyle, TintedSurface, false);
            ApplyCells(target.RowHeadersDefaultCellStyle, TintedSurface, false);
            target.CellFormatting -= FormatCell;
            target.CellFormatting += FormatCell;
        }

        internal void Restore(DataGridView target)
        {
            target.CellFormatting -= FormatCell;
            target.BackgroundColor = background;
            target.GridColor = gridLine;
            target.EnableHeadersVisualStyles = nativeHeaders;
            target.ColumnHeadersDefaultCellStyle = columns;
            target.RowHeadersDefaultCellStyle = rows;
        }

        private static void FormatCell(object? sender, DataGridViewCellFormattingEventArgs e) =>
            ApplyCells(e.CellStyle, e.RowIndex % 2 == 0 ? Paper : Canvas, true);

        private static void ApplyCells(DataGridViewCellStyle style, Color background, bool preserveStatus)
        {
            style.BackColor = background;
            style.ForeColor = preserveStatus ? Text(style.ForeColor.IsEmpty ? Ink : style.ForeColor, background) : Ink;
            style.SelectionBackColor = Purple;
            style.SelectionForeColor = Paper;
        }
    }
}
