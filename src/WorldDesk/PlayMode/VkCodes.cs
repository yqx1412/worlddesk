namespace WorldDesk.PlayMode;

/// <summary>
/// Maps Windows Virtual-Key codes to the DOM KeyboardEvent properties
/// (key, code, keyCode) that a web page expects.
/// This fixes the Lively bug where keys like 'D' arrived as 'AudioVolumeMute'.
/// </summary>
internal static class VkCodes
{
    /// <summary>
    /// Returns (key, code, keyCode) for a given VK code and scan code.
    /// key   = printable character or named key ("d", "Shift", "Escape")
    /// code  = physical key location ("KeyD", "ShiftLeft", "Escape")
    /// keyCode = legacy integer (68 for D, 16 for Shift, 27 for Escape)
    /// </summary>
    public static (string key, string code, int keyCode) Get(ushort vk, ushort scanCode, bool shift)
    {
        // Letters A–Z
        if (vk >= 0x41 && vk <= 0x5A)
        {
            char c = (char)vk;
            string lower = c.ToString().ToLower();
            return (shift ? c.ToString() : lower, $"Key{c}", vk);
        }

        // Digits 0–9 (top row, not numpad)
        if (vk >= 0x30 && vk <= 0x39)
        {
            string ch = ((char)vk).ToString();
            string shiftKey = ")!@#$%^&*("[vk - 0x30].ToString();
            return (shift ? shiftKey : ch, $"Digit{ch}", vk);
        }

        // Numpad 0–9
        if (vk >= 0x60 && vk <= 0x69)
        {
            int n = vk - 0x60;
            return (n.ToString(), $"Numpad{n}", vk);
        }

        // F1–F12
        if (vk >= 0x70 && vk <= 0x7B)
        {
            int f = vk - 0x6F;
            return ($"F{f}", $"F{f}", vk);
        }

        // Well-known single keys
        return vk switch
        {
            0x08 => ("Backspace",   "Backspace",   8),
            0x09 => ("Tab",         "Tab",         9),
            0x0D => ("Enter",       "Enter",      13),
            0x10 => (scanCode == 0x36 ? "Shift"   : "Shift",   scanCode == 0x36 ? "ShiftRight"   : "ShiftLeft",   16),
            0x11 => (scanCode == 0x1D ? "Control" : "Control", scanCode == 0x11D ? "ControlRight" : "ControlLeft", 17),
            0x12 => ("Alt",         scanCode == 0x138 ? "AltRight" : "AltLeft", 18),
            0x13 => ("Pause",       "Pause",      19),
            0x14 => ("CapsLock",    "CapsLock",   20),
            0x1B => ("Escape",      "Escape",     27),
            0x20 => (" ",           "Space",      32),
            0x21 => ("PageUp",      "PageUp",     33),
            0x22 => ("PageDown",    "PageDown",   34),
            0x23 => ("End",         "End",        35),
            0x24 => ("Home",        "Home",       36),
            0x25 => ("ArrowLeft",   "ArrowLeft",  37),
            0x26 => ("ArrowUp",     "ArrowUp",    38),
            0x27 => ("ArrowRight",  "ArrowRight", 39),
            0x28 => ("ArrowDown",   "ArrowDown",  40),
            0x2D => ("Insert",      "Insert",     45),
            0x2E => ("Delete",      "Delete",     46),
            0xA0 => ("Shift",       "ShiftLeft",  16),
            0xA1 => ("Shift",       "ShiftRight", 16),
            0xA2 => ("Control",     "ControlLeft",17),
            0xA3 => ("Control",     "ControlRight",17),
            0xA4 => ("Alt",         "AltLeft",    18),
            0xA5 => ("Alt",         "AltRight",   18),
            0xBC => (shift ? "<" : ",",  "Comma",       shift ? 60 : 188),
            0xBE => (shift ? ">" : ".",  "Period",      shift ? 62 : 190),
            0xBF => (shift ? "?" : "/",  "Slash",       shift ? 63 : 191),
            0xBA => (shift ? ":" : ";",  "Semicolon",   shift ? 58 : 186),
            0xDE => (shift ? "\"" : "'", "Quote",       shift ? 34 : 222),
            0xDB => (shift ? "{" : "[",  "BracketLeft", shift ? 123 : 219),
            0xDD => (shift ? "}" : "]",  "BracketRight",shift ? 125 : 221),
            0xDC => (shift ? "|" : "\\", "Backslash",   shift ? 124 : 220),
            0xBD => (shift ? "_" : "-",  "Minus",       shift ? 95 : 189),
            0xBB => (shift ? "+" : "=",  "Equal",       shift ? 43 : 187),
            0xC0 => (shift ? "~" : "`",  "Backquote",   shift ? 126 : 192),
            _    => ("Unidentified", "Unidentified", vk),
        };
    }
}
