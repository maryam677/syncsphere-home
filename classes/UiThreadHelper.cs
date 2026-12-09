using System;
using System.Windows.Forms;

namespace WinFormsApp2.classes
{
    /// <summary>
    /// Provides safe, non-blocking marshaling onto the WinForms UI thread.
    /// </summary>
    public static class UiThreadHelper
    {
        public static void RunSafe(Control? control, Action action)
        {
            if (control == null || action == null)
                return;

            if (control.IsDisposed || control.Disposing || !control.IsHandleCreated)
                return;

            try
            {
                if (control.InvokeRequired)
                {
                    control.BeginInvoke(new Action(() =>
                    {
                        if (!control.IsDisposed && !control.Disposing)
                            action();
                    }));
                }
                else
                {
                    action();
                }
            }
            catch (ObjectDisposedException)
            {
                // Control was disposed between the check and BeginInvoke.
            }
            catch (InvalidOperationException)
            {
                // Handle was destroyed while closing.
            }
        }
    }
}
