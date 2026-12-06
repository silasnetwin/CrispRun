namespace CrispRun;

internal sealed class HotkeyManager : IDisposable
{
    private readonly IntPtr _handle;
    private readonly int _id;
    private bool _registered;

    public HotkeyManager(IntPtr handle, int id = 1)
    {
        _handle = handle;
        _id = id;
    }

    public bool Register(string hotkey)
    {
        Unregister();
        if (!TryParse(hotkey, out uint modifiers, out uint key)) return false;
        _registered = NativeMethods.RegisterHotKey(_handle, _id, modifiers | NativeMethods.MOD_NOREPEAT, key);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_handle, _id);
            _registered = false;
        }
    }

    public static bool TryParse(string hotkey, out uint modifiers, out uint key)
    {
        modifiers = 0;
        key = 0;
        if (string.IsNullOrWhiteSpace(hotkey)) return false;

        var parts = hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        foreach (var part in parts)
        {
            var p = part.ToUpperInvariant();
            switch (p)
            {
                case "ALT": modifiers |= NativeMethods.MOD_ALT; break;
                case "CTRL":
                case "CONTROL": modifiers |= NativeMethods.MOD_CONTROL; break;
                case "SHIFT": modifiers |= NativeMethods.MOD_SHIFT; break;
                case "WIN":
                case "WINDOWS": modifiers |= NativeMethods.MOD_WIN; break;
                default:
                    if (!TryParseKey(p, out key)) return false;
                    break;
            }
        }

        return key != 0 && modifiers != 0;
    }

    private static bool TryParseKey(string token, out uint key)
    {
        key = 0;
        if (token.Length == 1)
        {
            char c = token[0];
            if (c >= 'A' && c <= 'Z') { key = (uint)c; return true; }
            if (c >= '0' && c <= '9') { key = (uint)c; return true; }
        }

        if (token.StartsWith("F", StringComparison.Ordinal) && int.TryParse(token[1..], out int fn) && fn >= 1 && fn <= 24)
        {
            key = (uint)(0x70 + (fn - 1)); // VK_F1 = 0x70
            return true;
        }

        key = token switch
        {
            "SPACE" => 0x20,
            "TAB" => 0x09,
            "ENTER" or "RETURN" => 0x0D,
            "ESC" or "ESCAPE" => 0x1B,
            "UP" => 0x26,
            "DOWN" => 0x28,
            "LEFT" => 0x25,
            "RIGHT" => 0x27,
            "DELETE" or "DEL" => 0x2E,
            "BACKSPACE" => 0x08,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" => 0x21,
            "PAGEDOWN" => 0x22,
            "INSERT" or "INS" => 0x2D,
            _ => 0
        };
        return key != 0;
    }

    public static string Normalize(string hotkey)
    {
        if (!TryParse(hotkey, out uint mods, out uint key)) return hotkey.Trim();
        var parts = new List<string>();
        if ((mods & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & NativeMethods.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(KeyName(key));
        return string.Join("+", parts);
    }

    private static string KeyName(uint vk)
    {
        if (vk >= 'A' && vk <= 'Z') return ((char)vk).ToString();
        if (vk >= '0' && vk <= '9') return ((char)vk).ToString();
        if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1);
        return vk switch
        {
            0x20 => "Space",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Esc",
            _ => "Key" + vk
        };
    }

    public void Dispose() => Unregister();
}
