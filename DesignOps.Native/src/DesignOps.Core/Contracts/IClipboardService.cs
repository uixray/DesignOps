namespace DesignOps.Core.Contracts;

public interface IClipboardService
{
    string GetText();
    void SetText(string text);
    Task TriggerCopy();
    Task TriggerPaste();
    Task TypeText(string text);
}
