using System;
using DesignOps.Core.Contracts;
using DesignOps.App.Views;
using Wpf.Ui;

namespace DesignOps.App.Services;

public class OverlayService : IOverlayService
{
    private readonly QuickMenuWindow _quickMenuWindow;
    private readonly ToastOverlayWindow _toastOverlayWindow;
    private readonly CommandPaletteWindow _commandPaletteWindow;
    private readonly TypographyPaletteWindow _typographyPaletteWindow;
    private readonly CursorLoaderWindow _cursorLoaderWindow;
    private readonly ISnackbarService _snackbarService;

    public OverlayService(
        QuickMenuWindow quickMenuWindow,
        ToastOverlayWindow toastOverlayWindow,
        CommandPaletteWindow commandPaletteWindow,
        TypographyPaletteWindow typographyPaletteWindow,
        CursorLoaderWindow cursorLoaderWindow,
        ISnackbarService snackbarService)
    {
        _quickMenuWindow = quickMenuWindow;
        _toastOverlayWindow = toastOverlayWindow;
        _commandPaletteWindow = commandPaletteWindow;
        _typographyPaletteWindow = typographyPaletteWindow;
        _cursorLoaderWindow = cursorLoaderWindow;
        _snackbarService = snackbarService;

        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _toastOverlayWindow.Show();
            _snackbarService.SetSnackbarPresenter(_toastOverlayWindow.RootSnackbarPresenter);
        });
    }

    public void ShowOverlay()
    {
    }

    public void HideOverlay()
    {
    }

    public void ShowQuickMenu(double x, double y)
    {
        var mainWindow = System.Windows.Application.Current.MainWindow;
        var source = System.Windows.PresentationSource.FromVisual(mainWindow != null && mainWindow.IsVisible ? mainWindow : _quickMenuWindow);

        if (source == null)
        {
            // Fallback: force creation of HWND to get DPI
            _quickMenuWindow.Show();
            source = System.Windows.PresentationSource.FromVisual(_quickMenuWindow);
        }

        double targetX = x;
        double targetY = y;

        if (source?.CompositionTarget != null)
        {
            var transform = source.CompositionTarget.TransformFromDevice;
            var dpiPoint = transform.Transform(new System.Windows.Point(x, y));
            targetX = dpiPoint.X;
            targetY = dpiPoint.Y;
        }

        // Measure desired size if not yet rendered
        if (double.IsNaN(_quickMenuWindow.Width) || _quickMenuWindow.ActualWidth == 0)
        {
            _quickMenuWindow.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        double width = _quickMenuWindow.ActualWidth > 0 ? _quickMenuWindow.ActualWidth : _quickMenuWindow.DesiredSize.Width;
        double height = _quickMenuWindow.ActualHeight > 0 ? _quickMenuWindow.ActualHeight : _quickMenuWindow.DesiredSize.Height;

        double screenWidth = System.Windows.SystemParameters.VirtualScreenWidth;
        double screenHeight = System.Windows.SystemParameters.VirtualScreenHeight;

        if (targetX + width > screenWidth) targetX = screenWidth - width;
        if (targetY + height > screenHeight) targetY = screenHeight - height;

        if (targetX < 0) targetX = 0;
        if (targetY < 0) targetY = 0;

        _quickMenuWindow.Left = targetX;
        _quickMenuWindow.Top = targetY;

        _quickMenuWindow.Show();
        _quickMenuWindow.Activate();
    }

    public void HideQuickMenu()
    {
        _quickMenuWindow.Hide();
    }

    public void ShowToast(string title, string message)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _snackbarService.Show(title, message, Wpf.Ui.Controls.ControlAppearance.Secondary, new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.Info24), TimeSpan.FromSeconds(3));
        });
    }

    public void ShowCommandPalette()
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _commandPaletteWindow.Show();
            _commandPaletteWindow.Activate();
        });
    }

    public void ShowTypographyPalette()
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _typographyPaletteWindow.Show();
            _typographyPaletteWindow.Activate();
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private int _loaderToken = 0;

    public void ShowCursorLoader(string message)
    {
        System.Threading.Interlocked.Increment(ref _loaderToken);
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            if (GetCursorPos(out POINT pt))
            {
                double targetX = pt.X + 15;
                double targetY = pt.Y + 15;

                var source = System.Windows.PresentationSource.FromVisual(_cursorLoaderWindow);
                if (source?.CompositionTarget != null)
                {
                    var transform = source.CompositionTarget.TransformFromDevice;
                    var dpiPoint = transform.Transform(new System.Windows.Point(pt.X + 15, pt.Y + 15));
                    targetX = dpiPoint.X;
                    targetY = dpiPoint.Y;
                }

                if (double.IsNaN(_cursorLoaderWindow.Width) || _cursorLoaderWindow.ActualWidth == 0)
                {
                    _cursorLoaderWindow.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                }

                double width = _cursorLoaderWindow.ActualWidth > 0 ? _cursorLoaderWindow.ActualWidth : _cursorLoaderWindow.DesiredSize.Width;
                double height = _cursorLoaderWindow.ActualHeight > 0 ? _cursorLoaderWindow.ActualHeight : _cursorLoaderWindow.DesiredSize.Height;

                double screenWidth = System.Windows.SystemParameters.VirtualScreenWidth;
                double screenHeight = System.Windows.SystemParameters.VirtualScreenHeight;

                if (targetX + width > screenWidth) targetX = screenWidth - width;
                if (targetY + height > screenHeight) targetY = screenHeight - height;

                if (targetX < 0) targetX = 0;
                if (targetY < 0) targetY = 0;

                _cursorLoaderWindow.Left = targetX;
                _cursorLoaderWindow.Top = targetY;
            }

            _cursorLoaderWindow.SetState(false);
            _cursorLoaderWindow.Message = message;
            _cursorLoaderWindow.Show();
        });
    }

    public async void ShowCursorSuccess(string message)
    {
        int currentToken = System.Threading.Interlocked.Increment(ref _loaderToken);
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _cursorLoaderWindow.SetState(true);
            _cursorLoaderWindow.Message = message;
            _cursorLoaderWindow.Show();
        });

        await System.Threading.Tasks.Task.Delay(1500);

        if (currentToken == _loaderToken)
        {
            HideCursorLoader();
        }
    }

    public void HideCursorLoader()
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _cursorLoaderWindow.Hide();
        });
    }
}
