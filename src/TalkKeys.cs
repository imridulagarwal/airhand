namespace Airhand;

/// The key, or the keys together, that mean "listen" while they are held.
static class TalkKeys
{
    public static readonly int[] Default = [0xA4];

    static readonly Dictionary<int, string> Names = new()
    {
        [0xA0] = "Left Shift", [0xA1] = "Right Shift", [0xA2] = "Left Ctrl", [0xA3] = "Right Ctrl", [0xA4] = "Left Alt", [0xA5] = "Right Alt",
        [0x5B] = "Left Windows", [0x5C] = "Right Windows", [0x14] = "Caps Lock", [0x20] = "Space", [0x09] = "Tab", [0x0D] = "Enter", [0x08] = "Backspace",
        [0x1B] = "Esc", [0x2D] = "Insert", [0x2E] = "Delete", [0x24] = "Home", [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down",
        [0x25] = "Left arrow", [0x26] = "Up arrow", [0x27] = "Right arrow", [0x28] = "Down arrow", [0x13] = "Pause", [0x91] = "Scroll Lock",
        [0x90] = "Num Lock", [0x5D] = "Menu", [0x2C] = "Print Screen",
    };

    public static bool Modifier(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    public static string Name(int vk) =>
        Names.TryGetValue(vk, out var n) ? n :
        vk is >= 0x70 and <= 0x87 ? "F" + (vk - 0x6F) :
        vk is >= 0x30 and <= 0x5A ? ((char)vk).ToString() :
        vk is >= 0x60 and <= 0x69 ? "Numpad " + (vk - 0x60) :
        Native.MapVirtualKey((uint)vk, 2) is var c and > 32 and < 0xFFFF ? ((char)c).ToString() : $"key {vk:X2}";

    public static string Name(int[] keys) => string.Join(" + ", keys.Select(Name));

    /// For the key that opens the bar and the one that stops a task. These are pressed, not held.
    public static string? PressProblem(int[] keys, bool stop)
    {
        if (stop && keys is [0x1B]) return null;
        if (keys.Contains(0x1B)) return "Esc has its own meaning. Pick another key.";
        if (keys.All(Modifier)) return "Add a letter, number or F key to it.";
        if (keys.Count(k => !Modifier(k)) > 1) return "Use one letter, number or F key, with Ctrl, Alt, Shift or Windows.";
        return Problem(keys) is { } p && !p.StartsWith("Ctrl + Shift + Space") ? p : null;
    }

    /// How Windows wants a shortcut: its modifiers and one key.
    public static (uint Modifiers, uint Key) Shortcut(int[] keys)
    {
        uint m = 0;
        foreach (var k in keys) m |= k switch { 0xA4 or 0xA5 or 0x12 => 1u, 0xA2 or 0xA3 or 0x11 => 2u, 0xA0 or 0xA1 or 0x10 => 4u, 0x5B or 0x5C => 8u, _ => 0u };
        return (m, (uint)keys.First(k => !Modifier(k)));
    }

    /// Null if the keys can be used, else why not.
    public static string? Problem(int[] keys)
    {
        if (keys.Length is 0 or > 3) return "Use one to three keys.";
        if (keys.Contains(0x1B)) return "Esc is for stopping.";
        if (keys.All(Modifier)) return null;
        if (keys.Length == 1)
            return keys[0] is 0x14 or 0x2D or 0x13 or 0x91 or 0x5D or (>= 0x70 and <= 0x87) ? null
                : $"You need {Name(keys[0])} for typing. Combine it with Ctrl, Alt, Shift or Windows.";
        if (!keys.Any(Modifier)) return "A combination needs Ctrl, Alt, Shift or Windows.";
        return null;
    }
}
