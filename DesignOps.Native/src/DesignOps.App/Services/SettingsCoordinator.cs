using System.IO;
using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;

namespace DesignOps.App.Services;

public sealed record SettingsChangeResult(bool Success, string Message);

/// <summary>Keeps the old registration until the candidate has been registered and persisted.</summary>
public sealed class SettingsCoordinator(ISettingsStore store, IHotkeyService hotkeys, SettingsLoadResult loaded, Action openWindow)
{
    private int? _activeId;
    private int _nextId = 100;
    private bool _busy;
    private readonly HashSet<int> _unreleasedCandidates = [];
    public AppSettings Current { get; private set; } = loaded.Settings;
    public bool IsReadOnly { get; private set; } = loaded.Status == SettingsLoadStatus.UnsupportedSchema;
    public bool IsPaused { get; private set; }
    public bool HotkeyAvailable => _activeId.HasValue;
    public event Action? StateChanged;

    public string? Notice { get; private set; } = loaded.Status switch
    {
        SettingsLoadStatus.DefaultsInvalidFile => "Настройки не удалось прочитать. Использованы значения по умолчанию; файл будет заменён только после сохранения в настройках.",
        SettingsLoadStatus.UnsupportedSchema => "Файл настроек создан более новой версией DesignOps. Работа продолжается с настройками по умолчанию, сохранение отключено.",
        _ => null
    };

    public void Start()
    {
        if (_activeId.HasValue || IsPaused) return;
        var id = _nextId++;
        if (hotkeys.RegisterHotkey(id, Current.PrimaryHotkey.Modifiers, Current.PrimaryHotkey.VirtualKey, openWindow))
            _activeId = id;
        else Notice = "Горячая клавиша уже занята или недоступна. Выберите другую в настройках. Окно можно открыть из трея.";
        StateChanged?.Invoke();
    }

    public SettingsChangeResult TogglePause()
    {
        if (_busy) return new(false, "Дождитесь сохранения настроек.");
        foreach (var candidateId in _unreleasedCandidates.ToArray())
            if (!ReleaseCandidate(candidateId)) return new(false, "Не удалось освободить горячую клавишу. Закройте DesignOps и запустите снова.");
        if (IsPaused)
        {
            IsPaused = false;
            Start();
            if (!_activeId.HasValue)
            {
                IsPaused = true;
                StateChanged?.Invoke();
                return new(false, "Не удалось включить горячую клавишу. Выберите другую в настройках.");
            }
        }
        else
        {
            if (_activeId is int id)
            {
                try { hotkeys.UnregisterHotkey(id); }
                catch (System.ComponentModel.Win32Exception)
                {
                    return new(false, "Не удалось приостановить горячую клавишу. Попробуйте ещё раз.");
                }
            }
            _activeId = null;
            IsPaused = true;
        }
        Notice = IsReadOnly ? "Сохранение отключено: файл настроек создан более новой версией DesignOps." : null;
        StateChanged?.Invoke();
        return new(true, IsPaused ? "Горячая клавиша приостановлена." : "Горячая клавиша включена.");
    }

    public async Task<SettingsChangeResult> ApplyAsync(AppSettings candidate, CancellationToken cancellationToken = default)
    {
        if (IsReadOnly) return new(false, "Эта версия не может изменить файл настроек более новой версии.");
        if (_busy) return new(false, "Настройки уже сохраняются.");
        if (_unreleasedCandidates.Count > 0) return new(false, "Предыдущее изменение горячей клавиши не завершено. Закройте DesignOps и запустите снова.");
        if (!SettingsValidator.IsValid(candidate)) return new(false, "Выберите корректную горячую клавишу и профиль.");
        _busy = true;
        int? candidateId = null;
        var previous = Current;
        try
        {
            if (!IsPaused && (_activeId is null || candidate.PrimaryHotkey != Current.PrimaryHotkey))
            {
                var id = _nextId++;
                if (!hotkeys.RegisterHotkey(id, candidate.PrimaryHotkey.Modifiers, candidate.PrimaryHotkey.VirtualKey, openWindow))
                    return new(false, "Эта горячая клавиша уже занята или недоступна. Прежние настройки сохранены.");
                candidateId = id;
            }

            try { await store.SaveAsync(candidate, cancellationToken); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException or InvalidOperationException)
            {
                var released = candidateId is not int id || ReleaseCandidate(id);
                candidateId = null;
                if (ex is InvalidOperationException)
                {
                    IsReadOnly = true;
                    Notice = "Файл настроек изменён другой версией DesignOps. Сохранение отключено; файл не перезаписан.";
                }
                if (!released)
                {
                    Notice = "Настройки не сохранены, но новую горячую клавишу не удалось освободить. Закройте DesignOps и запустите снова.";
                    return new(false, Notice);
                }
                if (IsReadOnly) return new(false, Notice!);
                return new(false, ex is OperationCanceledException
                    ? "Сохранение отменено. Прежние настройки сохранены."
                    : "Не удалось сохранить настройки. Прежние настройки продолжают действовать.");
            }

            if (candidateId is int replacement)
            {
                try
                {
                    if (_activeId is int oldId) hotkeys.UnregisterHotkey(oldId);
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    var released = ReleaseCandidate(replacement);
                    candidateId = null;
                    try { await store.SaveAsync(previous, CancellationToken.None); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
                    {
                        if (ex is InvalidOperationException) IsReadOnly = true;
                        Notice = "Изменение горячей клавиши не завершено. Настройки на диске и в приложении могут отличаться; закройте DesignOps и проверьте настройки после запуска.";
                        return new(false, Notice);
                    }
                    if (!released)
                    {
                        Notice = "Прежние настройки восстановлены, но новая горячая клавиша ещё действует. Закройте DesignOps и запустите снова.";
                        return new(false, Notice);
                    }
                    return new(false, "Не удалось заменить горячую клавишу. Восстановлены прежние настройки.");
                }
                _activeId = replacement;
                candidateId = null;
            }
            Current = candidate;
            Notice = null;
            return new(true, "Настройки сохранены.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            if (candidateId is int id) ReleaseCandidate(id);
            Notice = "Не удалось завершить изменение горячей клавиши. Закройте DesignOps и запустите снова.";
            return new(false, Notice);
        }
        finally
        {
            _busy = false;
            StateChanged?.Invoke();
        }
    }

    private bool ReleaseCandidate(int id)
    {
        try
        {
            hotkeys.UnregisterHotkey(id);
            _unreleasedCandidates.Remove(id);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Do not pretend the failed rollback removed a live registration.
            _unreleasedCandidates.Add(id);
            return false;
        }
    }
}
