using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;

namespace DesignOps.App;

internal sealed class VoiceStatusWindow : Window
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    private readonly System.Windows.Controls.TextBlock _text;
    public VoiceStatusWindow()
    {
        Width = 360; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; AllowsTransparency = true; Background = Brushes.Transparent;
        _text = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontSize = 14, MaxHeight = 130 };
        Content = new System.Windows.Controls.Border { Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(32, 67, 55)), CornerRadius = new CornerRadius(8), Padding = new Thickness(16), Child = _text };
        SourceInitialized += (_, _) => { var hwnd = new WindowInteropHelper(this).Handle; SetWindowLongPtr(hwnd, -20, GetWindowLongPtr(hwnd, -20) | 0x20 | 0x08000000); };
    }
    public void Update(string text)
    {
        _text.Text = text.Length > 260 ? text[..260] + "…" : text;
        var area = SystemParameters.WorkArea;
        Left = Math.Max(area.Left, area.Right - Width - 24); Top = Math.Max(area.Top, area.Bottom - 170);
        if (!IsVisible) Show();
    }
}
