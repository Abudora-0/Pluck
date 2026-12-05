namespace Pluck.Core.Settings;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>A key combination, written like "Ctrl+Shift+Space". Modifier values match RegisterHotKey.</summary>
public sealed record HotkeySpec(HotkeyModifiers Modifiers, int VirtualKey, string Text)
{
    private static readonly Dictionary<string, int> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["`"] = 0xC0, [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE,
        ["/"] = 0xBF, ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE,
    };

    public static HotkeySpec Default { get; } = new(HotkeyModifiers.Ctrl, 0x20, "Ctrl+Space");

    public static HotkeySpec? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return null;

        var modifiers = HotkeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            if (!Enum.TryParse<HotkeyModifiers>(part, true, out var modifier) || modifier == HotkeyModifiers.None)
                return null;
            modifiers |= modifier;
        }

        var key = parts[^1];
        var code = KeyCode(key);
        if (code == 0) return null;

        // A bare letter or Shift+letter would swallow ordinary typing. Function keys are fine alone.
        var isFunctionKey = code is >= 0x70 and <= 0x87;
        if (!isFunctionKey && (modifiers & ~HotkeyModifiers.Shift) == 0) return null;

        var names = new[] { HotkeyModifiers.Ctrl, HotkeyModifiers.Alt, HotkeyModifiers.Shift, HotkeyModifiers.Win }
            .Where(m => modifiers.HasFlag(m)).Select(m => m.ToString());
        var keyName = NamedKeys.Keys.FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? key.ToUpperInvariant();
        return new HotkeySpec(modifiers, code, string.Join('+', names.Append(keyName)));
    }

    private static int KeyCode(string key)
    {
        if (NamedKeys.TryGetValue(key, out var named)) return named;
        if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) return char.ToUpperInvariant(key[0]);
        if (key.Length is 2 or 3 && key[0] is 'F' or 'f' && int.TryParse(key[1..], out var n) && n is >= 1 and <= 24)
            return 0x6F + n;
        return 0;
    }
}
