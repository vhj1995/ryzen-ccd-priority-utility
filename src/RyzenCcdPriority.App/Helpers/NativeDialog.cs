using System.Runtime.InteropServices;

namespace RyzenCcdPriority.App.Helpers;

/// <summary>
/// Pure Win32 dialogs that work even when WinUI 3 / XAML / Windows App SDK fail to load.
/// </summary>
internal static class NativeDialog
{
    private const uint MB_OK = 0x00000000;
    private const uint MB_YESNO = 0x00000004;
    private const uint MB_YESNOCANCEL = 0x00000003;
    private const uint MB_ICONERROR = 0x00000010;
    private const uint MB_ICONWARNING = 0x00000030;
    private const uint MB_ICONINFORMATION = 0x00000040;
    private const uint MB_TOPMOST = 0x00040000;
    private const uint MB_SETFOREGROUND = 0x00010000;

    public const int IDYES = 6;
    public const int IDNO = 7;
    public const int IDCANCEL = 2;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    public static int ShowErrorYesNoCancel(string title, string message) =>
        MessageBoxW(IntPtr.Zero, message, title, MB_YESNOCANCEL | MB_ICONERROR | MB_TOPMOST | MB_SETFOREGROUND);

    public static int ShowWarningYesNoCancel(string title, string message) =>
        MessageBoxW(IntPtr.Zero, message, title, MB_YESNOCANCEL | MB_ICONWARNING | MB_TOPMOST | MB_SETFOREGROUND);

    public static int ShowYesNo(string title, string message, bool isError = false) =>
        MessageBoxW(IntPtr.Zero, message, title, MB_YESNO | (isError ? MB_ICONERROR : MB_ICONWARNING) | MB_TOPMOST | MB_SETFOREGROUND);

    public static void ShowInfo(string title, string message) =>
        MessageBoxW(IntPtr.Zero, message, title, MB_OK | MB_ICONINFORMATION | MB_TOPMOST | MB_SETFOREGROUND);

    public static void ShowError(string title, string message) =>
        MessageBoxW(IntPtr.Zero, message, title, MB_OK | MB_ICONERROR | MB_TOPMOST | MB_SETFOREGROUND);
}
