namespace WorldDesk.PlayMode;

/// <summary>
/// Maps Windows Virtual-Key codes to the DOM KeyboardEvent properties
/// (key, code, keyCode) that a web page expects.
/// </summary>
internal static class VkCodes
{
    /// <summary>
    /// Returns (key, code, keyCode) for a given VK code and scan code.
    /// </summary>
    public static (string key, string code, int keyCode) Get(ushort vk, ushort scanCode, bool shift)
    {
        if (vk >= 0x41 && vk <= 0x5A)
        {
            char c = (char)vk;
            return (shift ? c.ToString() : c.ToString().ToLower(), $"Key{c}", vk);
        }
        if (vk >= 0x30 && vk <= 0x39)
        {
            string ch = ((char)vk).ToString();
            string shiftKey = ")!@#$%^&*("[vk - 0x30].ToString();
            return (shift ? shiftKey : ch, $"Digit{ch}", vk);
        }
        if (vk >= 0x60 && vk <= 0x69)
        {
            int n = vk - 0x60;
            return (n.ToString(), $"Numpad{n}", vk);
        }
        if (vk >= 0x70 && vk <= 0x7B)
        {
            int f = vk - 0x6F;
            return ($"F{f}", $"F{f}", vk);
        }

        return vk switch
        {
            0x08 => ("Backspace",  "Backspace",    8),
            0x09 => ("Tab",        "Tab",           9),
            0x0D => ("Enter",      "Enter",        13),
            0x10 => ("Shift",      scanCode == 0x36 ? "ShiftRight"   : "ShiftLeft",   16),
            0x11 => ("Control",    scanCode == 0x11D ? "ControlRight" : "ControlLeft", 17),
            0x12 => ("Alt",        scanCode == 0x138 ? "AltRight"    : "AltLeft",     18),
            0x13 => ("Pause",      "Pause",        19),
            0x14 => ("CapsLock",   "CapsLock",     20),
            0x1B => ("Escape",     "Escape",       27),
            0x20 => (" ",          "Space",        32),
            0x21 => ("PageUp",     "PageUp",       33),
            0x22 => ("PageDown",   "PageDown",     34),
            0x23 => ("End",        "End",          35),
            0x24 => ("Home",       "Home",         36),
            0x25 => ("ArrowLeft",  "ArrowLeft",    37),
            0x26 => ("ArrowUp",    "ArrowUp",      38),
            0x27 => ("ArrowRight", "ArrowRight",   39),
            0x28 => ("ArrowDown",  "ArrowDown",    40),
            0x2D => ("Insert",     "Insert",       45),
            0x2E => ("Delete",     "Delete",       46),
            0xA0 => ("Shift",      "ShiftLeft",    16),
            0xA1 => ("Shift",      "ShiftRight",   16),
            0xA2 => ("Control",    "ControlLeft",  17),
            0xA3 => ("Control",    "ControlRight", 17),
            0xA4 => ("Alt",        "AltLeft",      18),
            0xA5 => ("Alt",        "AltRight",     18),
            0xBC => (shift ? "<" : ",",   "Comma",        shift ? 60  : 188),
            0xBE => (shift ? ">" : ".",   "Period",       shift ? 62  : 190),
            0xBF => (shift ? "?" : "/",   "Slash",        shift ? 63  : 191),
            0xBA => (shift ? ":" : ";",   "Semicolon",    shift ? 58  : 186),
            0xDE => (shift ? "\"" : "'",  "Quote",        shift ? 34  : 222),
            0xDB => (shift ? "{" : "[",   "BracketLeft",  shift ? 123 : 219),
            0xDD => (shift ? "}" : "]",   "BracketRight", shift ? 125 : 221),
            0xDC => (shift ? "|" : "\\",  "Backslash",    shift ? 124 : 220),
            0xBD => (shift ? "_" : "-",   "Minus",        shift ? 95  : 189),
            0xBB => (shift ? "+" : "=",   "Equal",        shift ? 43  : 187),
            0xC0 => (shift ? "~" : "`",   "Backquote",    shift ? 126 : 192),
            _    => ("Unidentified", "Unidentified", vk),
        };
    }

    /// <summary>
    /// Converts a DOM key name ("w", "ArrowLeft", "F1", " ", "Space") to a Windows VK code.
    /// Returns null if unrecognised.
    /// </summary>
    public static uint? KeyNameToVk(string keyName)
    {
        if (string.IsNullOrEmpty(keyName)) return null;
        if (keyName.Length == 1)
        {
            char u = char.ToUpper(keyName[0]);
            if (u >= 'A' && u <= 'Z') return (uint)u;
            if (u >= '0' && u <= '9') return (uint)u;
            if (keyName[0] == ' ')    return 0x20u;
        }
        return keyName switch
        {
            "Space"      => 0x20u,
            "ArrowLeft"  => 0x25u, "ArrowUp"    => 0x26u,
            "ArrowRight" => 0x27u, "ArrowDown"  => 0x28u,
            "Shift"      => 0x10u, "Control"    => 0x11u, "Alt" => 0x12u,
            "Enter"      => 0x0Du, "Escape"     => 0x1Bu,
            "Backspace"  => 0x08u, "Tab"        => 0x09u,
            "PageUp"     => 0x21u, "PageDown"   => 0x22u,
            "Home"       => 0x24u, "End"        => 0x23u,
            "Insert"     => 0x2Du, "Delete"     => 0x2Eu,
            "F1"  => 0x70u, "F2"  => 0x71u, "F3"  => 0x72u,  "F4"  => 0x73u,
            "F5"  => 0x74u, "F6"  => 0x75u, "F7"  => 0x76u,  "F8"  => 0x77u,
            "F9"  => 0x78u, "F10" => 0x79u, "F11" => 0x7Au,  "F12" => 0x7Bu,
            _ => null,
        };
    }
}
