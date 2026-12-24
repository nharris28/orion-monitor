using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>Asks Windows to draw a window's title bar dark, to match the app theme.
/// Shared by every top-level window. Harmless no-op where Windows doesn't support it.</summary>
internal static class DarkTitleBar
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string app, string? idList);

    /// <summary>Same idea for a scrolling panel: dark scroll bars.</summary>
    internal static void DarkScrollBars(Control control)
    {
        try { SetWindowTheme(control.Handle, "DarkMode_Explorer", null); }
        catch { /* cosmetic only */ }
    }

    internal static void Apply(Form form)
    {
        try
        {
            int on = 1;
            DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        }
        catch { /* cosmetic only */ }
    }
}
