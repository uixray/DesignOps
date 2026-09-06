using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using DesignOps.Core.Contracts;

namespace DesignOps.Windows.Services;

public static class DesktopActions
{
    private static readonly HashSet<string> LinkSchemes = new(StringComparer.OrdinalIgnoreCase) { "http", "https", "figma", "obsidian", "eagle" };

    /// <summary>Explicit Windows voice typing in the currently focused field, including our own editor.</summary>
    public static async Task<SelectionActionResult> OpenSystemDictationAsync(CancellationToken cancellationToken = default)
    {
        var target = DesktopInput.GetForegroundWindow();
        var pid = DesktopInput.ProcessId(target);
        var focus = DesktopInput.FocusedWindow(target);
        if (target == 0 || pid == 0) return new(false, "Сначала выберите текстовое поле для голосового ввода.");
        var entered = false;
        try
        {
            entered = await DesktopInput.Gate.WaitAsync(0, cancellationToken);
            if (!entered) return new(false, "Другая команда ввода ещё выполняется.");
            for (var attempt = 0; attempt < 30; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (DesktopInput.GetForegroundWindow() != target || DesktopInput.ProcessId(target) != pid ||
                    (focus != 0 && DesktopInput.FocusedWindow(target) != focus))
                    return new(false, "Поле ввода изменилось. Голосовой ввод не открыт.");
                if (DesktopInput.ModifiersReleased())
                {
                    DesktopInput.SendGesture(new(HotkeyModifiers.Win, 0x48));
                    return new(true, "Сочетание Win+H передано Windows. Проверьте панель голосового ввода.");
                }
                await Task.Delay(30, cancellationToken);
            }
            return new(false, "Отпустите Ctrl, Alt, Shift и Win и повторите команду.");
        }
        catch (OperationCanceledException) { return new(false, "Открытие голосового ввода отменено."); }
        catch (InvalidOperationException ex) { return new(false, ex.Message); }
        finally { if (entered) DesktopInput.Gate.Release(); }
    }

    public static SelectionActionResult OpenLink(string url, bool preferFigma = false)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 8192 || url.Any(char.IsControl) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || !LinkSchemes.Contains(uri.Scheme) || !string.IsNullOrEmpty(uri.UserInfo))
            return new(false, "Поддерживаются только ссылки http, https, figma, obsidian и eagle без встроенных паролей.");
        if ((uri.Scheme is "http" or "https") && string.IsNullOrEmpty(uri.Host)) return new(false, "В ссылке отсутствует адрес сайта.");
        if (preferFigma && (uri.Scheme is "http" or "https") &&
            (uri.Host.Equals("figma.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".figma.com", StringComparison.OrdinalIgnoreCase)))
            uri = new Uri("figma://" + uri.PathAndQuery.TrimStart('/') + uri.Fragment);
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return new(true, "Ссылка передана приложению.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException)
        { return new(false, "Не удалось открыть ссылку. Проверьте наличие приложения для этого протокола."); }
    }

    public static SelectionActionResult Launch(string path, string arguments = "")
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || arguments.Contains('\0') || arguments.Length > 32768)
            return new(false, "Укажите путь к приложению и корректные аргументы.");
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(path.Trim());
            var fullPath = Path.GetFullPath(expanded);
            if (!Path.IsPathFullyQualified(expanded) || fullPath.StartsWith("\\\\", StringComparison.Ordinal) ||
                !File.Exists(fullPath) || !Path.GetExtension(fullPath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                return new(false, "Выберите существующий локальный EXE-файл приложения.");
            // Never concatenate a command line or invoke cmd/PowerShell to launch another application.
            Process.Start(new ProcessStartInfo(fullPath) { Arguments = arguments, UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(fullPath)! });
            return new(true, "Приложение запущено.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or IOException or NotSupportedException)
        { return new(false, "Не удалось запустить приложение. Проверьте путь и доступ к файлу."); }
    }

    /// <summary>Explicit UI automation only. Figma must stay foreground throughout. Shortcut is configurable.</summary>
    public static async Task<SelectionActionResult> FigmaPluginAsync(string command, string? submenu = null,
        CancellationToken cancellationToken = default, string shortcut = "Ctrl+/")
    {
        if (!ValidCommand(command) || (submenu is not null && submenu.Length > 0 && !ValidCommand(submenu)) || !GestureParser.TryParse(shortcut, out var gesture))
            return new(false, "Укажите однострочное имя команды Figma и корректное сочетание Quick Actions.");
        var target = DesktopInput.GetForegroundWindow();
        var pid = DesktopInput.ProcessId(target);
        if (!IsFigma(pid)) return new(false, "Сначала активируйте Figma Desktop.");
        bool entered = false;
        try
        {
            entered = await DesktopInput.Gate.WaitAsync(0, cancellationToken);
            if (!entered) return new(false, "Другая команда ввода ещё выполняется.");
            for (var attempt = 0; !DesktopInput.ModifiersReleased() && attempt < 30; attempt++) await Task.Delay(30, cancellationToken);
            CheckTarget(); DesktopInput.SendGesture(gesture);
            await Task.Delay(450, cancellationToken);
            CheckTarget(); DesktopInput.SendUnicode(command);
            await Task.Delay(750, cancellationToken);
            CheckTarget(); DesktopInput.SendGesture(new(HotkeyModifiers.None, 0x0D));
            if (!string.IsNullOrEmpty(submenu))
            {
                await Task.Delay(1500, cancellationToken);
                CheckTarget(); DesktopInput.SendUnicode(submenu);
                await Task.Delay(300, cancellationToken);
                CheckTarget(); DesktopInput.SendGesture(new(HotkeyModifiers.None, 0x0D));
            }
            return new(true, "Команда отправлена в Figma. Выполнение плагина проверьте в приложении.");
        }
        catch (OperationCanceledException) { return new(false, "Действие Figma отменено; уже введённый текст остаётся в приложении."); }
        catch (InvalidOperationException ex) { return new(false, ex.Message); }
        finally { if (entered) DesktopInput.Gate.Release(); }

        void CheckTarget()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DesktopInput.GetForegroundWindow() != target || DesktopInput.ProcessId(target) != pid || !DesktopInput.ModifiersReleased())
                throw new InvalidOperationException("Фокус Figma изменился или нажаты модификаторы. Дальнейший ввод отменён.");
        }
    }

    private static bool ValidCommand(string value) => value.Length is > 0 and <= 512 && !value.Any(char.IsControl) && DesktopInput.ValidUnicode(value);
    private static bool IsFigma(uint pid)
    {
        try { using var process = Process.GetProcessById((int)pid); return process.ProcessName.Equals("Figma", StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }
}
