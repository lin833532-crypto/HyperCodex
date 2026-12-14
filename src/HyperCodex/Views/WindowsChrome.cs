using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace HyperCodex.Views;

// Windows 深色原生标题栏（与旧版 Dwm.Dark 相同）；其他平台标题栏跟随系统外观
public static class WindowsChrome
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void DarkTitleBar(Window win)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var handle = win.TryGetPlatformHandle();
            if (handle == null || handle.Handle == IntPtr.Zero) return;
            int on = 1;
            // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE（Win10 20H1+）；19 = 旧版内部编号
            if (DwmSetWindowAttribute(handle.Handle, 20, ref on, 4) != 0)
                DwmSetWindowAttribute(handle.Handle, 19, ref on, 4);
        }
        catch { }
    }
}