namespace DesignOps.Windows.Services;

internal readonly record struct PushToTalkDecision(bool Suppress = false, bool? Requested = null);

/// <summary>Only modifier/CapsLock state; no text, scan-code history or ordinary keys are retained.</summary>
internal sealed class PushToTalkKeyState
{
    private readonly HashSet<uint> _down = [];
    private bool _capsClaimed;
    private bool _active;
    private bool _armed = true;
    public bool Enabled { get; private set; }
    internal static bool IsRelevant(uint key) => key is 0x14 or 0x5B or 0x5C or 0xA2 or 0xA3 or 0xA4 or 0xA5;
    public void SeedHeld(uint key) { if (IsRelevant(key)) { _down.Add(key); _armed = false; } }

    public bool? SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return null;
        Enabled = enabled;
        if (enabled) _armed = _down.Count == 0;
        if (!enabled && _active) { _active = false; return false; }
        return null; // Enabling never starts a recording from keys already held.
    }

    public PushToTalkDecision Process(uint key, bool isDown, bool injected = false)
    {
        if (injected || !IsRelevant(key)) return default;
        var changed = isDown ? _down.Add(key) : _down.Remove(key);
        if (!changed) return new(key == 0x14 && _capsClaimed); // Ignore auto-repeat, preserve paired suppression.
        var suppress = key == 0x14 && _capsClaimed;
        var control = _down.Contains(0xA2) || _down.Contains(0xA3);
        var windows = _down.Contains(0x5B) || _down.Contains(0x5C);
        var alt = _down.Contains(0xA4) || _down.Contains(0xA5);
        if (key == 0x14)
        {
            if (isDown && Enabled && !control && !windows && !alt) _capsClaimed = suppress = true;
            if (!isDown) _capsClaimed = false;
        }
        if (_down.Count == 0) _armed = true;
        var requested = Enabled && _armed && (_capsClaimed || (windows && control && !alt));
        if (requested == _active) return new(suppress);
        _active = requested;
        return new(suppress, requested);
    }
}
