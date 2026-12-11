using System.Runtime.InteropServices;

namespace CpuSimulator.UI;

/// <summary>Win32 interop used for dark title bars, dark scrollbars and flicker-free RichTextBox updates.</summary>
internal static partial class NativeMethods
{
    public const int WM_SETREDRAW = 0x000B;
    public const int WM_USER = 0x0400;
    public const int EM_GETSCROLLPOS = WM_USER + 221;
    public const int EM_SETSCROLLPOS = WM_USER + 222;
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("uxtheme.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    public static partial IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    public static partial IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref NativePoint lParam);

    /// <summary>Blittable POINT used with EM_GETSCROLLPOS / EM_SETSCROLLPOS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct NativePoint
    {
        public int X;
        public int Y;
    }

    /// <summary>Requests a dark (or light) title bar on Windows 10 1809+ / Windows 11.</summary>
    public static void SetDarkTitleBar(IntPtr handle, bool dark)
    {
        try
        {
            int value = dark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref value, sizeof(int));
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    /// <summary>Switches native scrollbars of a control to the dark or light Explorer theme.</summary>
    public static void SetScrollbarTheme(Control control, bool dark)
    {
        try
        {
            if (control.IsHandleCreated) SetWindowTheme(control.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    /// <summary>Stops a control from repainting until <see cref="ResumeDrawing"/> is called.</summary>
    public static void SuspendDrawing(Control control)
    {
        if (control.IsHandleCreated) SendMessage(control.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Re-enables painting and invalidates the control.</summary>
    public static void ResumeDrawing(Control control)
    {
        if (!control.IsHandleCreated) return;
        SendMessage(control.Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
        control.Invalidate(true);
    }
}
