namespace DesignOps.Core.Contracts;

public interface IOverlayService
{
    void ShowOverlay();
    void HideOverlay();
    void ShowQuickMenu(double x, double y);
    void HideQuickMenu();
    void ShowCursorLoader(string message);
    void ShowCursorSuccess(string message);
    void HideCursorLoader();
    void ShowToast(string title, string message);
    void ShowCommandPalette();
    void ShowTypographyPalette();
}
