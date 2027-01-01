using System.Text;
using System.Windows.Automation;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace Airhand;

sealed record Control(string Ref, string Role, string Name, Rectangle Box, bool Password, AutomationElement Element)
{
    public Point Center => new(Box.X + Box.Width / 2, Box.Y + Box.Height / 2);
}

/// Rest is what didn't fit into the list for ChatGPT. The local model gets a choice from both.
sealed record ControlMap(IntPtr Window, IReadOnlyList<Control> Items, IReadOnlyList<Control>? Rest = null)
{
    public IEnumerable<Control> All => Items.Concat(Rest ?? []);
    public static readonly ControlMap Empty = new(IntPtr.Zero, []);
    public Control? Find(string? id) => id is null ? null : All.FirstOrDefault(c => c.Ref == id);
}

/// Names and places of buttons and fields, from Windows UI Automation.
static class Controls
{
    /// More than this costs more tokens than it saves.
    public const int Limit = 60;

    static readonly Dictionary<ControlType, string> Roles = new()
    {
        [ControlType.Button] = "button", [ControlType.SplitButton] = "button", [ControlType.Hyperlink] = "link",
        [ControlType.Edit] = "field", [ControlType.Document] = "document", [ControlType.ComboBox] = "combo",
        [ControlType.CheckBox] = "checkbox", [ControlType.RadioButton] = "radio", [ControlType.TabItem] = "tab",
        [ControlType.MenuItem] = "menu", [ControlType.ListItem] = "item", [ControlType.TreeItem] = "item",
        [ControlType.Slider] = "slider",
    };

    static readonly CacheRequest Cache = MakeCache();
    static readonly Condition Wanted = new AndCondition(
        new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
        new PropertyCondition(AutomationElement.IsEnabledProperty, true),
        new OrCondition(Roles.Keys.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray()));

    static readonly HashSet<string> Chrome = ["Minimize", "Maximize", "Restore", "Restore Down", "More Options", "Customize Quick Access Toolbar"];

    static int next;
    static readonly Dictionary<IntPtr, Task<ControlMap>> reading = [];

    /// A button that takes the window away. Nobody gets to press one of these unless they asked for it.
    public static bool Closes(string name) => System.Text.RegularExpressions.Regex.IsMatch(name, @"^(close|exit|quit)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    public static bool AsksToClose(string request) => System.Text.RegularExpressions.Regex.IsMatch(request, @"\b(clos(e|ing)|exit|quit|dismiss|shut|get rid of)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static CacheRequest MakeCache()
    {
        var c = new CacheRequest { AutomationElementMode = AutomationElementMode.Full };
        c.Add(AutomationElement.NameProperty);
        c.Add(AutomationElement.ControlTypeProperty);
        c.Add(AutomationElement.BoundingRectangleProperty);
        c.Add(AutomationElement.IsPasswordProperty);
        return c;
    }

    /// Loads UI Automation, which takes about a second the first time. Looks at the desktop itself, not at a window.
    public static void Warm() => _ = Task.Run(() => { try { _ = AutomationElement.RootElement.FindFirst(TreeScope.Children, Wanted); } catch (Exception) { } });

    /// Never waits longer than `maxMs`. An app that doesn't answer gives an empty map, and the picture is used alone.
    public static async Task<ControlMap> ReadAsync(IntPtr window, int maxMs)
    {
        if (window == IntPtr.Zero || Native.IsOurs(window)) return ControlMap.Empty;
        Task<ControlMap>? work;
        // Big windows like Outlook's take a second or two. If one is still being read, that result will do.
        lock (reading)
            if (!reading.TryGetValue(window, out work))
                reading[window] = work = Task.Run(() =>
                {
                    try { return Read(window); }
                    catch (Exception) { return ControlMap.Empty; }
                    finally { lock (reading) reading.Remove(window); }
                });
        return await Task.WhenAny(work, Task.Delay(maxMs)) == work ? await work : ControlMap.Empty;
    }

    static ControlMap Read(IntPtr window)
    {
        AutomationElementCollection found;
        using (Cache.Activate())
            found = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, Wanted);
        var frame = Native.VisibleRect(window);
        var seen = new HashSet<(string, int, int)>();
        var all = new List<(int Rank, Control Item)>();
        foreach (AutomationElement e in found)
        {
            var c = e.Cached;
            var b = c.BoundingRectangle;
            if (b.IsEmpty || b.Width < 4 || b.Height < 4 || double.IsInfinity(b.Width)) continue;
            var box = Rectangle.Intersect(new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height), frame);
            if (box.Width < 4 || box.Height < 4 || !Roles.TryGetValue(c.ControlType, out var role)) continue;
            var name = Clean(c.Name);
            bool typing = role is "field" or "document" or "combo";
            if (name.Length == 0 && !typing) continue;
            if (!seen.Add((name, box.X / 4, box.Y / 4))) continue;
            all.Add((typing ? 0 : role == "item" ? 2 : 1, new Control("", role, name, box, c.IsPassword, e)));
        }
        // Fields and buttons first when there are too many, but always listed in reading order.
        // A ribbon alone can fill the list, so with too many it gets half, and the document gets the rest.
        int ribbon = frame.Top + frame.Height / 4;
        var ranked = all.Where(a => all.Count <= Limit || !Chrome.Contains(a.Item.Name)).OrderBy(a => a.Rank).Select(a => a.Item).ToList();
        var above = ranked.Where(c => c.Box.Bottom < ribbon).ToList();
        var below = ranked.Where(c => c.Box.Bottom >= ribbon).Take(Math.Max(Limit / 2, Limit - above.Count)).ToList();
        var chosen = below.Concat(above.Take(Limit - below.Count)).ToHashSet();
        return new ControlMap(window, InOrder(chosen), InOrder(ranked.Where(c => !chosen.Contains(c)).Take(400)));
        static List<Control> InOrder(IEnumerable<Control> some) => some.OrderBy(c => c.Box.Y / 12).ThenBy(c => c.Box.X).Select(c => c with { Ref = "c" + Interlocked.Increment(ref next) }).ToList();
    }

    /// People and programs use different words for the same thing.
    static readonly string[][] Same = [["mail", "email", "message", "inbox"], ["new", "compose", "write", "create", "start"], ["search", "find", "look"], ["settings", "options", "preferences"], ["close", "exit", "dismiss"], ["photo", "picture", "image"], ["remove", "delete", "trash"], ["next", "forward"], ["back", "previous"], ["join", "attend"], ["answer", "reply"]];
    static readonly HashSet<string> Empty = ["the", "and", "for", "with", "this", "that", "then", "from", "into", "please", "can", "you", "what", "where", "how", "open", "click", "press", "show", "tell", "was", "are", "its", "all", "any", "button", "app"];

    static List<string> Words(string s) => System.Text.RegularExpressions.Regex.Matches(s.ToLowerInvariant(), @"\p{L}{3,}|\d+").Select(m => m.Value).Where(w => !Empty.Contains(w)).ToList();
    static bool Alike(string a, string b) => a == b || a.Length > 3 && b.Length > 3 && (a.StartsWith(b[..Math.Min(b.Length, 6)]) || b.StartsWith(a[..Math.Min(a.Length, 6)]));

    /// The short list for the model on this computer, which reads slowly: what the request names, the fields, the first entries of a list, then the rest until it is full.
    public static (string Text, int Hidden) Brief(ControlMap map, Shot shot, string request, int most)
    {
        bool mayClose = AsksToClose(request);
        // The tabs of a browser are other pages. Nobody searches or plays anything there.
        bool noTabs = Apps.IsBrowser(map.Window) && !System.Text.RegularExpressions.Regex.IsMatch(request, @"\b(tabs?|switch|go (?:back )?to)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var all = map.All.Where(c => (mayClose || !Closes(c.Name)) && !(noTabs && c.Role == "tab")).OrderBy(c => c.Box.Y / 12).ThenBy(c => c.Box.X).ToList();
        if (all.Count == 0) return ("", 0);
        var asked = Words(request);
        var wide = asked.Concat(Same.Where(g => g.Any(w => asked.Any(a => Alike(a, w)))).SelectMany(g => g)).Distinct().ToList();
        double Score(Control c) { var n = Words(c.Name); return n.Count == 0 ? 0 : asked.Count(a => n.Any(w => Alike(a, w))) * 3 + wide.Count(a => n.Any(w => Alike(a, w))) + 1.0 / n.Count; }
        var chosen = new List<Control>();
        void Take(IEnumerable<Control> some, int n) => chosen.AddRange(some.Where(c => !chosen.Contains(c)).Take(Math.Min(n, most - chosen.Count)).ToList());
        Take(all.Where(c => Score(c) > 1).OrderByDescending(Score), most / 2);
        Take(all.Where(c => c.Role is "field" or "combo" or "document"), most / 4);
        Take(all.Where(c => c.Role == "item"), most / 5);
        Take(all.Where(c => c.Role != "item" && map.Items.Contains(c) && !Chrome.Contains(c.Name)), most);
        Take(all, most);
        var s = new StringBuilder("Controls in the front window (ref role \"name\"):\n");
        foreach (var c in chosen.OrderBy(all.IndexOf))
        {
            s.Append(c.Ref).Append(' ').Append(c.Password ? "password" : c.Role).Append(" \"").Append(c.Name).Append('"');
            // Only where two look the same does the place help.
            if (chosen.Count(x => x.Name == c.Name) > 1) { var (x, y) = shot.ToModel(c.Center); s.Append(' ').Append(x).Append(',').Append(y); }
            s.Append('\n');
        }
        int hidden = all.Count - chosen.Count;
        if (hidden > 0) s.Append($"{hidden} more controls are not listed. If none of these fits the request, answer with no steps.\n");
        return (s.ToString(), hidden);
    }

    static string Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var b = new StringBuilder();
        foreach (var ch in s) b.Append(char.IsControl(ch) || ch == '"' ? ' ' : ch);
        var t = string.Join(' ', b.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        // Browsers add this to the names of their tabs. It says nothing about the page.
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\s+[-–]\s+(?:High )?[Mm]emory usage\b.*$|\s+[-–]\s+(?:Audio playing|Audio muted|Inactive tab|Pinned)\b.*$", "");
        return t.Length > 60 ? t[..57] + "..." : t;
    }

    /// The compact list that goes to the model.
    public static string Describe(ControlMap map, Shot shot)
    {
        if (map.Items.Count == 0) return "";
        var s = new StringBuilder("Controls in the front window (ref role \"name\" x,y):\n");
        foreach (var c in map.Items)
        {
            var (x, y) = shot.ToModel(c.Center);
            s.Append(c.Ref).Append(' ').Append(c.Password ? "password" : c.Role).Append(" \"").Append(c.Name).Append("\" ").Append(x).Append(',').Append(y).Append('\n');
        }
        return s.ToString();
    }

    /// Where the control is now, or null if it has gone.
    public static async Task<Rectangle?> LocateAsync(Control c)
    {
        var work = Task.Run<Rectangle?>(() =>
        {
            try
            {
                var b = c.Element.Current.BoundingRectangle;
                return b.IsEmpty || double.IsInfinity(b.Width) || b.Width < 1 ? null : new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height);
            }
            catch (Exception) { return null; }
        });
        return await Task.WhenAny(work, Task.Delay(800)) == work ? await work : null;
    }

    /// Presses a button through the app itself, so the mouse isn't needed. False if the app has no such way.
    public static async Task<bool> PressAsync(Control c)
    {
        if (c.Role is not ("button" or "link")) return false;
        var asked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(() =>
        {
            try
            {
                if (!c.Element.TryGetCurrentPattern(InvokePattern.Pattern, out var p)) { asked.TrySetResult(false); return; }
                // An app can hold this call until its new dialog closes. It has the press by then.
                _ = Task.Delay(500).ContinueWith(_ => asked.TrySetResult(true));
                ((InvokePattern)p).Invoke();
                asked.TrySetResult(true);
            }
            catch (Exception) { asked.TrySetResult(false); }
        });
        return await asked.Task;
    }

    public sealed record Focus(string Role, string Name, bool Password)
    {
        /// Keys would do something else here than write.
        public bool CantType => Role is "button" or "link" or "tab" or "checkbox" or "radio" or "menu" or "slider";
    }

    /// What is written in the field that has the keys. Null if the app doesn't say.
    public static async Task<string?> WrittenAsync()
    {
        var work = Task.Run(() =>
        {
            try { return AutomationElement.FocusedElement.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.Value : null; }
            catch (Exception) { return null; }
        });
        return await Task.WhenAny(work, Task.Delay(500)) == work ? await work : null;
    }

    /// What gets the keys now. Null if the app doesn't say.
    public static async Task<Focus?> FocusedAsync()
    {
        var work = Task.Run<Focus?>(() =>
        {
            try
            {
                var c = AutomationElement.FocusedElement.Current;
                return new Focus(Roles.GetValueOrDefault(c.ControlType, "other"), Clean(c.Name), c.IsPassword);
            }
            catch (Exception) { return null; }
        });
        return await Task.WhenAny(work, Task.Delay(600)) == work ? await work : null;
    }
}
