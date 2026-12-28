using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using RyzenCcdPriority.Core.Models;

namespace RyzenCcdPriority.App.Helpers;

public static class UiHelpers
{
    public static readonly SolidColorBrush Ccd0Fg = new(Color.FromArgb(255, 251, 146, 60));
    public static readonly SolidColorBrush Ccd0Bg = new(Color.FromArgb(44, 245, 158, 11));
    public static readonly SolidColorBrush Ccd0Border = new(Color.FromArgb(110, 245, 158, 11));

    public static readonly SolidColorBrush Ccd1Fg = new(Color.FromArgb(255, 56, 189, 248));
    public static readonly SolidColorBrush Ccd1Bg = new(Color.FromArgb(44, 56, 189, 248));
    public static readonly SolidColorBrush Ccd1Border = new(Color.FromArgb(110, 56, 189, 248));

    public static readonly SolidColorBrush AllFg = new(Color.FromArgb(255, 52, 211, 153));
    public static readonly SolidColorBrush AllBg = new(Color.FromArgb(40, 16, 185, 129));
    public static readonly SolidColorBrush AllBorder = new(Color.FromArgb(100, 16, 185, 129));

    public static readonly SolidColorBrush ProtectedFg = new(Color.FromArgb(255, 148, 163, 184));
    public static readonly SolidColorBrush ProtectedBg = new(Color.FromArgb(42, 148, 163, 184));
    public static readonly SolidColorBrush ProtectedBorder = new(Color.FromArgb(95, 148, 163, 184));

    public static readonly SolidColorBrush CustomFg = new(Color.FromArgb(255, 192, 132, 252));
    public static readonly SolidColorBrush CustomBg = new(Color.FromArgb(42, 168, 85, 247));
    public static readonly SolidColorBrush CustomBorder = new(Color.FromArgb(100, 168, 85, 247));

    public static readonly SolidColorBrush ErrorFg = new(Color.FromArgb(255, 248, 113, 113));
    public static readonly SolidColorBrush ErrorBg = new(Color.FromArgb(42, 239, 68, 68));
    public static readonly SolidColorBrush ErrorBorder = new(Color.FromArgb(100, 239, 68, 68));

    public static (SolidColorBrush Fg, SolidColorBrush Bg, SolidColorBrush Border, string ShortLabel) GetBadgeStyle(CcdAssignmentTarget target)
    {
        return target switch
        {
            CcdAssignmentTarget.Ccd0 => (Ccd0Fg, Ccd0Bg, Ccd0Border, "CCD0"),
            CcdAssignmentTarget.Ccd1 => (Ccd1Fg, Ccd1Bg, Ccd1Border, "CCD1"),
            CcdAssignmentTarget.All => (AllFg, AllBg, AllBorder, "All"),
            CcdAssignmentTarget.Protected => (ProtectedFg, ProtectedBg, ProtectedBorder, "Protected"),
            CcdAssignmentTarget.Custom => (CustomFg, CustomBg, CustomBorder, "Custom"),
            _ => (ProtectedFg, ProtectedBg, ProtectedBorder, "Unknown")
        };
    }

    public static async Task<BitmapImage?> BytesToBitmapImageAsync(byte[]? pngBytes)
    {
        if (pngBytes is null || pngBytes.Length == 0)
            return null;

        try
        {
            var bmp = new BitmapImage();
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(pngBytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
            }
            stream.Seek(0);
            await bmp.SetSourceAsync(stream);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static string FormatTargetDisplay(CcdAssignmentTarget target) => target switch
    {
        CcdAssignmentTarget.Ccd0 => "CCD0",
        CcdAssignmentTarget.Ccd1 => "CCD1",
        CcdAssignmentTarget.All => "All (Default)",
        CcdAssignmentTarget.Protected => "Protected",
        CcdAssignmentTarget.Custom => "Custom",
        _ => "Unknown"
    };
}
