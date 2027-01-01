using System.Runtime.InteropServices;
using Point = System.Drawing.Point;

namespace Airhand;

/// Sends mouse and keyboard input.
static class Input
{
    const uint MOVE = 1, LDOWN = 2, LUP = 4, RDOWN = 8, RUP = 16, WHEEL = 0x800, VIRTUALDESK = 0x4000, ABSOLUTE = 0x8000;
    const uint KEYUP = 2, UNICODE = 4, EXTENDED = 1;

    static readonly Dictionary<string, ushort> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B, ["enter"] = 0x0D, ["return"] = 0x0D,
        ["tab"] = 0x09, ["esc"] = 0x1B, ["escape"] = 0x1B, ["space"] = 0x20, ["backspace"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E,
        ["insert"] = 0x2D, ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22, ["left"] = 0x25, ["up"] = 0x26,
        ["right"] = 0x27, ["down"] = 0x28, ["volumeup"] = 0xAF, ["volumedown"] = 0xAE, ["mute"] = 0xAD, ["playpause"] = 0xB3,
    };
    static readonly HashSet<ushort> Extended = [0x2E, 0x2D, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28, 0x5B];

    static Native.INPUT Mouse(uint flags, int x = 0, int y = 0, int data = 0) => new()
    {
        type = 0,
        u = new() { mi = new() { dx = x, dy = y, mouseData = unchecked((uint)data), dwFlags = flags, dwExtraInfo = Native.Tag } },
    };
    static Native.INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = 1,
        u = new() { ki = new() { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Native.Tag } },
    };

    static void MoveTo(Point p)
    {
        int left = Native.GetSystemMetrics(76), top = Native.GetSystemMetrics(77), w = Native.GetSystemMetrics(78), h = Native.GetSystemMetrics(79);
        // Half a pixel in, so rounding never lands on the neighbour.
        int x = (int)(((p.X - left) * 65536L + 32768) / w), y = (int)(((p.Y - top) * 65536L + 32768) / h);
        Native.Send(Mouse(MOVE | ABSOLUTE | VIRTUALDESK, x, y));
    }

    /// Only for tests: a click without our mark, so the app takes it for the person's.
    internal static void AsPerson(int x, int y)
    {
        MoveTo(new Point(x, y));
        foreach (var flag in new[] { LDOWN, LUP }) { var i = Mouse(flag); i.u.mi.dwExtraInfo = IntPtr.Zero; Native.Send(i); Thread.Sleep(60); }
    }

    static bool HandBusy => new[] { 1, 2, 4 }.Any(vk => (Native.GetAsyncKeyState(vk) & 0x8000) != 0);

    /// Uses the real pointer for a moment and puts it back where the person had it.
    static async Task BorrowAsync(Point target, CancellationToken stop, Func<Task> act)
    {
        // Never click in the middle of somebody's drag.
        for (int i = 0; HandBusy; i++)
        {
            if (i > 100) throw new StepFailed("The mouse button is being held down.");
            await Task.Delay(50, stop);
        }
        Native.GetCursorPos(out var home);
        MoveTo(target);
        try
        {
            await Task.Delay(40, stop);
            Native.GetCursorPos(out var now);
            if (now.X != target.X || now.Y != target.Y) MoveTo(target);
            stop.ThrowIfCancellationRequested();
            await act();
            await Task.Delay(100, CancellationToken.None);
        }
        finally { MoveTo(new Point(home.X, home.Y)); }
    }

    public static Task ClickAsync(Point p, bool right, int times, CancellationToken stop) => BorrowAsync(p, stop, async () =>
    {
        for (int i = 0; i < times; i++)
        {
            if (i > 0) await Task.Delay(60, CancellationToken.None);
            // PowerPoint, for one, misses a press that ends at once or a pointer that has already left.
            Native.Send(Mouse(right ? RDOWN : LDOWN));
            await Task.Delay(40, CancellationToken.None);
            Native.Send(Mouse(right ? RUP : LUP));
        }
    });

    public static Task DragAsync(Point from, Point to, CancellationToken stop) => BorrowAsync(from, stop, async () =>
    {
        Native.Send(Mouse(LDOWN));
        try
        {
            await Task.Delay(120, stop);
            const int parts = 20;
            for (int i = 1; i <= parts; i++)
            {
                MoveTo(new Point(from.X + (to.X - from.X) * i / parts, from.Y + (to.Y - from.Y) * i / parts));
                await Task.Delay(14, stop);
            }
            await Task.Delay(120, stop);
        }
        finally { Native.Send(Mouse(LUP)); }
    });

    /// Positive goes down, in notches of the wheel.
    public static Task ScrollAsync(Point at, int notches, CancellationToken stop) => BorrowAsync(at, stop, async () =>
    {
        for (int i = 0; i < Math.Abs(notches); i++)
        {
            Native.Send(Mouse(WHEEL, data: notches > 0 ? -120 : 120));
            await Task.Delay(12, stop);
        }
    });

    /// A shortcut such as "ctrl+shift+s".
    public static void Press(string combo)
    {
        var codes = Parse(combo);
        var down = codes.Select(vk => Key(vk, 0, Extended.Contains(vk) ? EXTENDED : 0));
        var up = codes.AsEnumerable().Reverse().Select(vk => Key(vk, 0, KEYUP | (Extended.Contains(vk) ? EXTENDED : 0)));
        Native.Send([.. down, .. up]);
    }

    /// A key code that no app uses.
    public static void Nothing() => Native.Send(Key(0xE8, 0, 0), Key(0xE8, 0, KEYUP));

    public static List<ushort> Parse(string combo)
    {
        var parts = combo.Trim() == "+" ? ["+"] : combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > 4) throw new StepFailed($"Unknown shortcut \"{combo}\".");
        var codes = new List<ushort>();
        foreach (var k in parts)
        {
            if (Keys.TryGetValue(k, out var vk)) codes.Add(vk);
            else if (k.Length is 2 or 3 && (k[0] is 'f' or 'F') && int.TryParse(k[1..], out var n) && n is >= 1 and <= 24) codes.Add((ushort)(0x6F + n));
            else if (k.Length == 1 && Native.VkKeyScan(char.ToLowerInvariant(k[0])) is var s && s != -1)
            {
                if ((s & 0x100) != 0 && !codes.Contains(0x10)) codes.Add(0x10);
                codes.Add((ushort)(s & 0xFF));
            }
            else throw new StepFailed($"Unknown key \"{k}\".");
        }
        return codes;
    }

    /// Types one character at a time. Sent all at once, Windows 11 Notepad loses and repeats some.
    public static async Task TypeAsync(string text, IntPtr window, CancellationToken stop, Func<bool>? taken = null)
    {
        int done = 0;
        // Without this, Windows rounds each short pause up to 16 ms.
        Native.timeBeginPeriod(1);
        try
        {
            foreach (var ch in text.Replace("\r\n", "\n"))
            {
                stop.ThrowIfCancellationRequested();
                // Two people typing at once would mix their letters.
                if (taken?.Invoke() == true) throw new StepFailed($"{Desktop.Interrupted}, so typing stopped after {done} of {text.Length} characters. Look at the field before typing the rest.");
                done++;
                if (Native.GetForegroundWindow() != window) throw new StepFailed("Another window came to the front while typing, so typing stopped.");
                if (ch == '\n') Native.Send(Key(0x0D, 0, 0), Key(0x0D, 0, KEYUP));
                else if (ch == '\t') Native.Send(Key(0x09, 0, 0), Key(0x09, 0, KEYUP));
                else Native.Send(Key(0, ch, UNICODE), Key(0, ch, UNICODE | KEYUP));
                await Task.Delay(8, stop);
            }
        }
        finally { Native.timeEndPeriod(1); }
    }
}

/// Watches for the person using the mouse or keyboard. Never blocks or records what they type.
sealed class InputWatch : IDisposable
{
    public event Action? EscTwice, UserActed, TalkStart;
    /// The talk key went down, or turned out to be only a tap or a shortcut. Handlers must return at once, and are called in order.
    public event Action? TalkMaybe, TalkNever;
    /// The talk key went down and up again quickly, with nothing else pressed.
    public event Action? Tapped;
    /// Where the person clicked with the left button.
    public event Action<System.Drawing.Point>? Clicked;
    internal void Click(System.Drawing.Point p) => Clicked?.Invoke(p);
    /// True if the key was held alone. False if it was part of a shortcut, so nothing should be sent.
    public event Action<bool>? TalkEnd;
    /// Why listening was cancelled. Doesn't say which letter.
    public string Why { get; private set; } = "";

    /// Held on their own, they mean "listen".
    public int[] Talk
    {
        get => talk;
        set { lock (gate) { EndTalk(false); talkHeld = false; talk = value; } }
    }
    int[] talk = TalkKeys.Default;

    /// Held on their own, they mean "write down what I say". Empty if that isn't wanted. Shares no key with the others.
    public int[] Dictate
    {
        get => dictate;
        set { lock (gate) { EndTalk(false); talkHeld = false; dictate = value; } }
    }
    int[] dictate = [];
    /// Which of the two is held now.
    public bool Dictating { get; private set; }
    /// When the person last pressed a key or clicked, and last moved the mouse. Our own windows don't count.
    public long LastActed { get; internal set; } = -100000;
    public long LastMoved { get; private set; } = -100000;
    long movedCheck;

    /// Stops the running task. Esc alone means Esc twice.
    public int[] StopKeys { get => stopKeys; set { lock (gate) stopKeys = value; } }
    int[] stopKeys = [0x1B];
    bool stopDown;

    /// Left and right count as the same key here.
    static int Side(int vk) => vk switch { 0xA0 or 0xA1 => 0x10, 0xA2 or 0xA3 => 0x11, 0xA4 or 0xA5 => 0x12, 0x5C => 0x5B, _ => vk };
    bool Held(int vk) => Side(vk) switch { 0x10 => IsDown(0xA0) || IsDown(0xA1), 0x11 => IsDown(0xA2) || IsDown(0xA3), 0x12 => IsDown(0xA4) || IsDown(0xA5), 0x5B => IsDown(0x5B) || IsDown(0x5C), var x => IsDown(x) };

    /// Replaced in the self-test, which doesn't touch the keyboard.
    internal Func<int, bool> IsDown = vk => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    readonly Native.HookProc keyProc, mouseProc;
    readonly Thread thread;
    IntPtr keyHook, mouseHook;
    System.Windows.Threading.Dispatcher? loop;
    long lastEsc;
    bool escDown, escEaten, talkDown, talking, talkHeld, maybe;
    System.Threading.Timer? holdTimer;
    readonly object gate = new();
    readonly HashSet<int> eaten = [];

    public InputWatch()
    {
        keyProc = OnKey;
        mouseProc = OnMouse;
        var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            loop = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var module = Native.GetModuleHandle(null);
            keyHook = Native.SetWindowsHookEx(13, keyProc, module, 0);
            mouseHook = Native.SetWindowsHookEx(14, mouseProc, module, 0);
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
            Native.UnhookWindowsHookEx(keyHook);
            Native.UnhookWindowsHookEx(mouseHook);
        }) { IsBackground = true, Name = "input watch", Priority = ThreadPriority.AboveNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
    }

    public bool Working => keyHook != IntPtr.Zero && mouseHook != IntPtr.Zero;

    // Windows drops a hook that answers slowly, so everything else happens elsewhere.
    static void Later(Action? a) { if (a is not null) ThreadPool.QueueUserWorkItem(_ => a()); }

    IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(l);
            bool up = (k.flags & 0x80) != 0;
            if (k.extra != Native.Tag && Handle((int)k.vk, up, (k.flags & 0x10) != 0)) return 1;
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    Action<int[]?>? chosen;
    readonly List<int> choosing = [];

    Action<int[]>? choosingNow;

    /// Takes the next key or combination that is pressed, instead of passing it on. Null if they press Esc. `now` hears what is held so far.
    public void Choose(Action<int[]?> done, Action<int[]>? now = null) { lock (gate) { EndTalk(false); choosing.Clear(); chosen = done; choosingNow = now; } }
    public void ChooseNothing() { lock (gate) { var done = chosen; chosen = null; done?.Invoke(null); } }

    // The Copilot key can be set to act as right Ctrl. While it's held it still repeats as F23, which nobody typed.
    static bool Extra(int vk) => vk is 0 or 0xFF or 0xE7 or (>= 0xA6 and <= 0xB7) or (>= 0x7C and <= 0x87);

    /// True if the key must not reach the app in front.
    internal bool Handle(int vk, bool up, bool injected)
    {
        lock (gate)
        {
            if (chosen is not null) return ChooseKey(vk, up);
            if (stopKeys is not [0x1B] && vk == stopKeys[^1])
            {
                if (up) { bool was = stopDown; stopDown = false; if (was) return true; }
                else if (stopDown) return true;
                else if (stopKeys.All(k => k == vk || Held(k))) { stopDown = true; Later(EscTwice); return true; }
            }
            // What went down unseen also comes up unseen.
            if (up && !talk.Contains(vk) && !dictate.Contains(vk) && eaten.Remove(vk)) return true;
            if (vk == 0x1B)
            {
                if (up) { escDown = false; bool e = escEaten; escEaten = false; return e; }
                if (escDown) return escEaten; // held, not pressed again
                escDown = true;
                // What they see isn't what they meant. With Ctrl or Alt held, Windows would do something else with Esc.
                if (talking) { Why = "Esc"; EndTalk(false); return escEaten = true; }
                var now = Environment.TickCount64;
                if (now - lastEsc < 1000) { lastEsc = 0; if (stopKeys is [0x1B]) Later(EscTwice); }
                else lastEsc = now;
                return false;
            }
            // While one of them is held, the other one is an ordinary key.
            if (talk.Contains(vk) && !(Dictating && talkHeld)) return TalkKey(vk, up, false);
            if (dictate.Contains(vk) && (Dictating || !talkHeld)) return TalkKey(vk, up, true);
            if (up) return false;
            bool modifier = TalkKeys.Modifier(vk);
            // Other programs, volume keys and laptop hotkeys send keys too. Only a key that the person types makes this a shortcut.
            if (talkDown && !injected && !Extra(vk) && !(modifier && talking)) { Why = vk is >= 0x30 and <= 0x5A ? "a letter or number" : TalkKeys.Name(vk); EndTalk(false); }
            // Modifiers alone don't change anything.
            if (!modifier && !Extra(vk) && !Native.IsOurs(Native.GetForegroundWindow())) { LastActed = Environment.TickCount64; Later(UserActed); }
            return false;
        }
    }

    bool TalkKey(int vk, bool up, bool writes)
    {
        if (!up && !talkHeld) Dictating = writes;
        var talk = writes ? dictate : this.talk;
        // A key that types something mustn't type while it means "listen".
        bool types = !TalkKeys.Modifier(vk);
        if (up)
        {
            talkHeld = false;
            EndTalk(true);
            return eaten.Remove(vk) && types;
        }
        // A held key repeats. After a cancel it must come up before it counts again.
        if (talkHeld) return eaten.Contains(vk);
        if (!talk.All(k => k == vk || IsDown(k))) return false;
        // With another modifier it's some other shortcut. Right Alt brings a left Ctrl along on some keyboards.
        int[] others = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C];
        if (others.Any(k => !talk.Contains(k) && !(k == 0xA2 && talk.Contains(0xA5)) && IsDown(k))) return false;
        talkHeld = talkDown = true;
        if (types) eaten.Add(vk);
        // The left keys start many shortcuts, such as Alt+Tab, so those wait a little longer.
        bool common = talk is [0xA0 or 0xA2 or 0xA4 or 0x5B];
        int first = common ? 110 : 0, hold = common ? 300 : 220;
        holdTimer?.Dispose();
        System.Threading.Timer? mine = null;
        void Next()
        {
            // Alt or Windows let go on its own opens a menu. A key that means nothing in between prevents that.
            if (maybe && talk.Any(k => k is 0xA4 or 0xA5 or 0x5B or 0x5C)) Input.Nothing();
            lock (gate)
            {
                if (!talkDown || talking || holdTimer != mine) return;
                if (!maybe) { maybe = true; TalkMaybe?.Invoke(); mine!.Change(hold - first, Timeout.Infinite); return; }
                talking = true;
                TalkStart?.Invoke();
            }
        }
        holdTimer = mine = new System.Threading.Timer(_ => Next(), null, Timeout.Infinite, Timeout.Infinite);
        if (first == 0) Next(); else mine.Change(first, Timeout.Infinite);
        return types;
    }

    bool ChooseKey(int vk, bool up)
    {
        if (!up)
        {
            if (vk == 0x1B) { Finish(null); escDown = escEaten = true; return true; }
            if (Extra(vk) && choosing.Count > 0) return true;
            if (!choosing.Contains(vk) && choosing.Count < 4)
            {
                choosing.Add(vk);
                int[] held = [.. choosing.OrderBy(k => TalkKeys.Modifier(k) ? 0 : 1)];
                var tell = choosingNow;
                Later(() => tell?.Invoke(held));
            }
            eaten.Add(vk);
            return true;
        }
        if (!choosing.Contains(vk)) return false; // it was down before we asked
        eaten.Remove(vk);
        Finish([.. choosing.OrderBy(k => TalkKeys.Modifier(k) ? 0 : 1)]);
        return true;

        void Finish(int[]? keys) { var done = chosen; chosen = null; Later(() => done?.Invoke(keys)); }
    }

    void EndTalk(bool whole)
    {
        if (!talkDown && !talking) return;
        talkDown = false;
        holdTimer?.Dispose();
        holdTimer = null;
        bool begun = maybe;
        maybe = false;
        if (talking) { talking = false; TalkEnd?.Invoke(whole); } else if (begun) { TalkNever?.Invoke(); if (whole) Later(Tapped); }
    }

    IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        // A click or the wheel means that they are working. Moves come hundreds of times a second, so only a few are looked at.
        if (code >= 0 && (int)w == 0x200 && Environment.TickCount64 is var now && now - movedCheck > 100)
        {
            movedCheck = now;
            var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(l);
            if (m.extra != Native.Tag && !Native.IsOurs(Native.WindowFromPoint(m.pt))) LastMoved = now;
        }
        if (code >= 0 && (int)w == 0x202 && Clicked is not null)
        {
            var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(l);
            if (m.extra != Native.Tag) Later(() => Click(new(m.pt.X, m.pt.Y)));
        }
        if (code >= 0 && (int)w is 0x201 or 0x204 or 0x207 or 0x20A)
        {
            var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(l);
            if (m.extra != Native.Tag && !Native.IsOurs(Native.WindowFromPoint(m.pt))) { LastActed = Environment.TickCount64; Later(UserActed); }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    public void Dispose()
    {
        holdTimer?.Dispose();
        loop?.InvokeShutdown();
    }
}
