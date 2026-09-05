using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DesignOps.App.Views;

public partial class CursorLoaderWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    public string Message
    {
        get => MessageText.Text;
        set => MessageText.Text = value;
    }

    public void SetState(bool isSuccess)
    {
        if (isSuccess)
        {
            LoaderRing.Visibility = Visibility.Collapsed;
            SuccessIcon.Visibility = Visibility.Visible;
        }
        else
        {
            LoaderRing.Visibility = Visibility.Visible;
            SuccessIcon.Visibility = Visibility.Collapsed;
        }
    }

    private readonly System.Windows.Threading.DispatcherTimer _trackingTimer;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    public CursorLoaderWindow()
    {
        InitializeComponent();
        Wpf.Ui.Appearance.SystemThemeWatcher.Watch(this);
        Wpf.Ui.Controls.WindowBackdrop.ApplyBackdrop(this, Wpf.Ui.Controls.WindowBackdropType.Acrylic);
        _trackingTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16) // ~60fps
        };
        _trackingTimer.Tick += TrackingTimer_Tick;

        IsVisibleChanged += (s, e) =>
        {
            if (IsVisible) _trackingTimer.Start();
            else _trackingTimer.Stop();
        };
    }

    private void TrackingTimer_Tick(object? sender, EventArgs e)
    {
        if (GetCursorPos(out POINT pt))
        {
            double targetX = pt.X + 15;
            double targetY = pt.Y + 15;

            var source = System.Windows.PresentationSource.FromVisual(this);
            if (source?.CompositionTarget != null)
            {
                var transform = source.CompositionTarget.TransformFromDevice;
                var dpiPoint = transform.Transform(new System.Windows.Point(pt.X + 15, pt.Y + 15));
                targetX = dpiPoint.X;
                targetY = dpiPoint.Y;
            }

            double width = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
            double height = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

            double screenWidth = System.Windows.SystemParameters.VirtualScreenWidth;
            double screenHeight = System.Windows.SystemParameters.VirtualScreenHeight;

            if (targetX + width > screenWidth) targetX = screenWidth - width;
            if (targetY + height > screenHeight) targetY = screenHeight - height;

            if (targetX < 0) targetX = 0;
            if (targetY < 0) targetY = 0;

            Left = targetX;
            Top = targetY;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int extendedStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, extendedStyle | WS_EX_TRANSPARENT);
    }
}
