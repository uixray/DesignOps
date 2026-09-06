using System.Globalization;
using System.Text;

namespace DesignOps.Core.AI;

public static class LegacyIni
{
    public static IReadOnlyDictionary<string, Dictionary<string, string>> Parse(string text)
    {
        if (text.Length > 2_000_000) throw new ArgumentException("INI file is too large.");
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? section = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var name = line[1..^1].Trim();
                if (!sections.TryGetValue(name, out section)) sections[name] = section = new(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            var separator = line.IndexOf('=');
            if (section is not null && separator > 0) section[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }
        return sections;
    }

    // Legacy Config.ahk used XOR 165 and hexadecimal encoding, not encryption.
    // Only used for an explicit user-selected migration, immediately followed by DPAPI protection.
    public static string DecodeLegacyKey(string text)
    {
        if (text.Length == 0 || text.Length % 2 != 0 || text.Any(c => !Uri.IsHexDigit(c))) return text;
        var result = new StringBuilder();
        for (var i = 0; i < text.Length; i += 2)
            result.Append((char)(byte.Parse(text.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) ^ 165));
        return result.ToString();
    }
}
