using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace Airhand;

sealed class Settings
{
    /// "local", or the ChatGPT model that does every task.
    public string Model { get; set; } = LocalAi.Id;
    public string ChatGptModel { get; set; } = "gpt-6-luna";
    /// The model file on this computer. Null is the one that came with the app.
    public string? LocalModel { get; set; }
    /// Where downloaded models go. Null until the person has chosen.
    public string? ModelFolder { get; set; }
    /// Who makes Office files: "ask", "local" or "Claude".
    public string OfficeBy { get; set; } = "ask";
    public bool Agreed { get; set; }
    /// They have seen the first window.
    public bool Welcomed { get; set; }
    /// Quicker answers that use more of the plan.
    public bool Fast { get; set; }
    /// Read answers aloud when the request was spoken.
    public bool Speak { get; set; } = true;
    /// The language they speak, such as "en" or "hi". "auto" works it out each time, slower.
    public string Language { get; set; } = "en";
    /// The keys to hold while talking, as Windows key codes.
    public int[] TalkKeys { get; set; } = Airhand.TalkKeys.Default;
    /// Held, they write down what is said where the cursor is. Empty switches it off.
    public int[] DictateKeys { get; set; } = [0xA5];

    /// Show what will be done before it starts: "never", "bigger" for requests with several parts, or "always".
    public string Preview { get; set; } = "bigger";
    /// Point at each step and let the person do it.
    public bool ShowMe { get; set; }
    /// Programs, or words in a window's title, that are never looked at or touched.
    public List<string> Private { get; set; } = [];
    /// Listen for "Hey Airhand". The microphone is then always on.
    public bool WakeWord { get; set; }
    /// Ask GitHub once a day whether there is a newer version.
    public bool Updates { get; set; } = true;
    public DateTime UpdateAsked { get; set; }
    public string UpdateTold { get; set; } = "";
    /// Other AI tools on this computer may hand over tasks.
    public bool Remote { get; set; }

    /// Opens the bar, and stops the running task. Esc alone means Esc twice.
    public int[] OpenKeys { get; set; } = [0xA2, 0xA0, 0x20];
    public int[] StopKeys { get; set; } = [0x1B];

    /// Keeps requests, replies and times on this computer, for the activity window.
    public bool KeepLog { get; set; } = true;
    public string Theme { get; set; } = "Midnight";
    /// The bar leaves by itself and comes back with the talk key.
    public bool AutoHide { get; set; } = true;
    /// Notices names and apps from use.
    public bool Learn { get; set; } = true;
    /// Gives fitting notes from the memory to ChatGPT and the add-ins, when one of them does a task.
    public bool ShareNotes { get; set; } = true;

    static readonly string File = Path.Combine(Product.Roaming, "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(File)) ?? new(); }
        catch (Exception) { return new(); }
    }

    /// Tests change settings only for themselves.
    internal static bool Forget;

    public void Save()
    {
        if (Forget) return;
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args is ["--fixture"]) { app.ShutdownMode = ShutdownMode.OnLastWindowClose; return app.Run(new Fixture()); }
        if (args is ["--selftest", var output, ..])
        {
            int failed = 1;
            app.Startup += async (_, _) => { failed = await SelfTest.RunAsync(app.Dispatcher, output, args.Length > 2 ? args[2] : null); app.Shutdown(); };
            app.Run();
            return failed;
        }
        // The bar keeps out of screen pictures, so this draws it to files to look at.
        if (args is ["--barshot", var folder]) { app.Startup += async (_, _) => { await Bar.DrawAsync(folder); app.Shutdown(); }; return app.Run(); }
        if (args is ["--mictest", var into, var play])
        {
            app.Startup += async (_, _) => { await SelfTest.MicAsync(into, play); app.Shutdown(); };
            return app.Run();
        }
        if (args is ["--voicetest", var log, ..])
        {
            int bad = 1;
            app.Startup += async (_, _) => { bad = await SelfTest.VoiceAsync(log, args[2..]); app.Shutdown(); };
            app.Run();
            return bad;
        }
        // Another AI tool started this to talk to the running app.
        if (args is ["--mcp"]) { Remote.SpeakAsync(Console.OpenStandardInput(), Console.OpenStandardOutput()).GetAwaiter().GetResult(); return 0; }
        if (args is ["--waketest", var heardlog, ..])
        {
            app.Startup += async (_, _) => { await Task.Run(() => SelfTest.WakeAsync(heardlog, args[2..])); app.Shutdown(); };
            return app.Run();
        }
        if (args is ["--buildtest", var report, var wish, ..])
        {
            app.Startup += async (_, _) => { await Task.Run(() => SelfTest.BuildAsync(report, wish, args.Length > 3 ? args[3] : null)); app.Shutdown(); };
            return app.Run();
        }
        if (args is ["--localtest", var notes, var image])
        {
            int wrong = 1;
            app.Startup += async (_, _) => { wrong = await SelfTest.LocalAsync(notes, image); app.Shutdown(); };
            app.Run();
            return wrong;
        }
        if (args is ["--braintest", var thoughts, ..])
        {
            app.Startup += async (_, _) => { await Task.Run(() => SelfTest.BrainAsync(thoughts, args.Length > 2 ? args[2] : null, args.Length > 3 ? args[3] : null)); app.Shutdown(); };
            return app.Run();
        }
        if (args is ["--tasktest", var diary, var wishes])
        {
            app.Startup += async (_, _) => { using (var m = new Main(app, new Settings { OfficeBy = "local", Speak = false })) await m.TryAsync(diary, wishes); app.Shutdown(); };
            return app.Run();
        }
        if (args is ["--addintest", var story, var which])
        {
            app.Startup += async (_, _) => { await Task.Run(() => SelfTest.AddinAsync(story, which)); app.Shutdown(); };
            return app.Run();
        }
        using var one = new Mutex(true, @"Local\" + Product.Name + (Product.Apart is null ? "" : " apart"), out var first);
        if (!first) return 0;
        Product.MoveIn();
        Main main = null!;
        app.Startup += (_, _) => main = new Main(app);
        app.Exit += (_, _) => main.Dispose();
        return app.Run();
    }
}

/// Connects the bar, the keys, the task list and those who do the work.
sealed partial class Main : IDisposable
{
    readonly Application app;
    readonly Settings settings;
    readonly Bar bar = new();
    readonly Overlay overlay = new();
    readonly InputWatch watch = new();
    readonly Voice voice = new();
    readonly Speaker speaker = new();
    readonly System.Windows.Threading.DispatcherTimer meter = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly Hands hands;
    readonly Desktop desktop;
    readonly Agent agent;
    readonly LocalAi local = new();
    readonly Brain brain;
    readonly Jobs jobs;
    readonly TaskPanel panel;
    readonly SettingsWindow page;
    readonly Forms.NotifyIcon tray;
    readonly HwndSource keys;
    readonly Memory memory;
    readonly ActivityWindow activity;
    readonly Plans plans;
    readonly Remote remote;
    readonly System.Windows.Threading.DispatcherTimer clockwork = new() { Interval = TimeSpan.FromSeconds(5) };
    Wake? wake;
    ModelsWindow? models;
    /// The build that this computer writes now.
    Build? building;
    readonly SemaphoreSlim sorting = new(1, 1);
    bool listening, wasOpen;
    int meterTicks;

    /// For tests: gets each finished file.
    Action<IBuilder>? made;

    public Main(Application app, Settings? given = null)
    {
        this.app = app;
        settings = given ?? Settings.Load();
        Look.Use(settings.Theme);
        hands = new Hands(watch);
        Office.PersonBusy = () => hands.Working;
        Office.WhilePaused = hands.HeldAsync;
        // Tests start with an empty memory of their own.
        var place = given is null ? Memory.Usual : Path.Combine(Path.GetTempPath(), "airhand-test-memory.json");
        if (given is not null) foreach (var f in Directory.GetFiles(Path.GetDirectoryName(place)!, "airhand-test-memory*")) File.Delete(f);
        memory = new Memory(place);
        plans = new Plans(given is null ? Plans.Usual : place + ".plans");
        remote = new Remote(ErrandAsync);
        Apps.Remembered = memory.ProcessOf;
        Apps.Came = memory.Opened;
        voice.Expect = memory.Expect;
        desktop = new Desktop(app.Dispatcher, overlay, (q, stop) => app.Dispatcher.InvokeAsync(() => bar.AskAsync(q, stop)).Task.Unwrap()) { Hands = hands };
        if (settings.Model != LocalAi.Id) settings.ChatGptModel = settings.Model;
        agent = new Agent(desktop);
        brain = new Brain(local, desktop) { Memory = memory };
        jobs = new Jobs { Run = RunAsync };
        panel = new TaskPanel(jobs) { Held = () => hands.Held };
        Use();
        agent.Status += Doing;
        local.Status += s => app.Dispatcher.BeginInvoke(() => { if (jobs.Running is not null) Doing(s); });
        brain.Status += Doing;
        hands.Waiting += on => app.Dispatcher.BeginInvoke(() =>
        {
            if (jobs.Running is not { Over: false } j) return;
            j.State = on ? JobState.Paused : JobState.Running;
            if (on && hands.Held) j.Note = HeldNote;
            else if (on) { j.Note = "Paused while you work. I go on when you stop."; if (!listening) bar.Waiting($"Task {j.Number} is paused while you work."); }
            else j.Note = "Going on…";
            jobs.Tell();
        });
        agent.Used += u => app.Dispatcher.BeginInvoke(() => bar.Cost($"{u.Seconds:0.0} s · {u.Input + u.Output:N0} tokens ({u.Cached:N0} reused) · {u.Pictures} picture{(u.Pictures == 1 ? "" : "s")}"));

        panel.Cancelled += j => { if (j.Over) jobs.Dismiss(j); else jobs.Cancel(j); };
        panel.Sooner += jobs.First;
        panel.PausePressed += _ => Hold(!hands.Held);
        bar.PausePressed += () => Hold(!hands.Held);
        jobs.Changed += () => bar.Holding(jobs.Running is { Over: false } ? hands.Held : null);
        panel.Chosen += Choose;
        panel.Opened += j => { if (j.File is { } f) _ = Task.Run(() => Office.Show(f.App, f.Name)).ContinueWith(x => { if (!x.Result) app.Dispatcher.BeginInvoke(() => bar.Finished("That file isn't open any more.", false)); }); };
        jobs.Ended += Ended;
        jobs.Changed += Log;
        Diary.On = Activity.On = given is null && settings.KeepLog;
        Diary.Note($"--- started, version {Product.Version}, {(IsLocal ? local.Model?.Name ?? "no local model" : settings.Model)}");

        bar.Asked += t => _ = SubmitAsync(t, false);
        bar.Stopped += Stop;
        bar.Typing += () => { if (local.Ready) _ = Quietly(local.WarmAsync()); };
        bar.SettingsWanted += () => page!.Open();
        activity = new ActivityWindow(memory, settings, plans, t => { bar.Open(false); _ = SubmitAsync(t, false); });
        bar.ActivityWanted += () => activity.Open("talk");
        // Who asked by voice may not look at the bar.
        bar.Questioned += q => { if (jobs.Running is { Spoken: true } && settings.Speak && !listening) speaker.Say(q); };
        watch.EscTwice += () => app.Dispatcher.BeginInvoke(Stop);
        // They can go on working. A build only stops following itself on the screen.
        watch.UserActed += () => app.Dispatcher.BeginInvoke(() => { building?.LookAway(); agent.LookAway(); });

        if (TalkKeys.Problem(settings.TalkKeys) is not null) settings.TalkKeys = TalkKeys.Default;
        if (TalkKeys.PressProblem(settings.StopKeys, true) is not null) settings.StopKeys = [0x1B];
        if (TalkKeys.PressProblem(settings.OpenKeys, false) is not null) settings.OpenKeys = new Settings().OpenKeys;
        watch.StopKeys = settings.StopKeys;
        if (settings.DictateKeys.Length > 0 && (TalkKeys.Problem(settings.DictateKeys) is not null || settings.DictateKeys.Intersect(settings.TalkKeys).Any())) settings.DictateKeys = [];
        if (Voice.Available)
        {
            watch.Talk = settings.TalkKeys;
            watch.Dictate = settings.DictateKeys;
            meter.Tick += (_, _) =>
            {
                if (!listening) { meter.Stop(); bar.Level(null); return; }
                var (loud, heard) = voice.Hearing();
                bar.Level(loud);
                if (++meterTicks == 55 && !heard) bar.Listening("I can't hear you yet. Speak a little louder, or check the microphone.");
            };
            voice.Heard += text => app.Dispatcher.BeginInvoke(() => { if (listening) { bar.Words(text); bar.Listening(Prompt); } });
            voice.GetReady();
            watch.TalkMaybe += () => { hands.Talking = true; app.Dispatcher.BeginInvoke(() => { try { voice.Begin(); } catch (Exception) { /* Listen says why. */ } }); };
            watch.TalkNever += () => { hands.Talking = false; app.Dispatcher.BeginInvoke(() => { if (!listening) voice.Cancel(); }); };
            watch.Tapped += () => app.Dispatcher.BeginInvoke(() => { if (!listening) bar.Peek(jobs.Running is { } j ? $"Task {j.Number}: {j.Note}" : $"Hold {TalkName} and talk, or click above to type.", jobs.Running is null ? Suggestions() : null); });
            watch.TalkStart += () => { hands.Talking = true; if (local.Ready) _ = Quietly(local.WarmAsync()); app.Dispatcher.BeginInvoke(Listen); };
            watch.TalkEnd += whole => { hands.Talking = false; app.Dispatcher.BeginInvoke(() => _ = HeardAsync(whole)); };
        }
        // Reminders, timed tasks and the question for a newer version.
        clockwork.Tick += (_, _) => Tick();
        if (given is null) clockwork.Start();
        UseMore();
        Microsoft.Win32.SystemEvents.SessionSwitch += Locked;

        // An invisible window that receives the shortcut. Without these styles Windows makes it the active one.
        keys = new HwndSource(new HwndSourceParameters(Product.Name + " keys") { ParentWindow = new IntPtr(-3), WindowStyle = 0, ExtendedWindowStyle = Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW, Width = 0, Height = 0 });
        keys.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) => { if (msg == 0x312) { handled = true; bar.Toggle(); } return IntPtr.Zero; });
        bool shortcut = Register(settings.OpenKeys);

        page = new SettingsWindow { Settings = settings, Watch = watch, SetKeys = SetKeys, Changed = () => { settings.Save(); Diary.On = Activity.On = settings.KeepLog; Use(); UseMore(); }, OpenModels = OpenModels, OpenMemory = () => activity.Open("memory"), OpenActivity = () => activity.Open("done"), OpenPlans = () => activity.Open("plans"), ClearRequests = memory.ClearRequests, ChatGptModels = agent.ModelsAsync, SignIn = async () => { await SignInAsync(CancellationToken.None); } };
        tray = new Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!), Text = Product.Name, Visible = true, ContextMenuStrip = Menu() };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) bar.Open(true); };

        Apps.Warm();
        Controls.Warm();
        _ = WarmAsync();
        bar.Open(false);
        bar.Finished((shortcut ? $"Ready. {(Voice.Available ? $"Hold {TalkName} and talk, or press" : "Press")} {OpenName} to type." : $"Ready. Another app already uses {OpenName}. Click this bar to type, or record other keys in the settings.") + $" {StopName} stops the running task.", true);
        if (given is null && !settings.Welcomed && local.Model is null && IsLocal) Greet();
    }

    /// The model takes a while to load. It does that now if there is plenty of memory, and leaves after twenty quiet minutes.
    async Task WarmAsync()
    {
        await Task.Delay(4000);
        if (local.Ready && IsLocal && Native.FreeMemoryGb() > (local.Model!.Bytes / 1e9) + 5) await Quietly(local.WarmAsync());
    }

    void Log()
    {
        if (!Diary.On) return;
        foreach (var j in jobs.All)
        {
            var now = $"{j.State}: {(j.State == JobState.Choice ? j.Question?.Text : j.Note)}{(j.State is JobState.Choice or JobState.Waiting ? $" [{j.Plan?.Kind}, {j.Engine}]" : "")}";
            if (j.Logged == now) continue;
            j.Logged = now;
            Diary.Note($"#{j.Number} at {(DateTime.UtcNow - j.Asked).TotalSeconds:0.0} s  {now}");
        }
    }

    string TalkName => TalkKeys.Name(settings.TalkKeys);
    string OpenName => settings.OpenKeys.SequenceEqual(new Settings().OpenKeys) ? "Ctrl+Shift+Space" : TalkKeys.Name(settings.OpenKeys);
    string StopName => settings.StopKeys is [0x1B] ? "Esc twice" : TalkKeys.Name(settings.StopKeys);
    bool IsLocal => settings.Model == LocalAi.Id;

    static async Task Quietly(Task t) { try { await t; } catch (Exception) { /* The request itself says what's wrong. */ } }

    /// Puts the settings to use.
    void Use()
    {
        agent.Model = settings.ChatGptModel;
        agent.Tier = settings.Fast ? "priority" : null;
        voice.Language = settings.Language;
        local.Model = ModelStore.Choose(settings.LocalModel, settings.ModelFolder);
        if (!settings.Speak) speaker.Hush();
        if (Look.Theme != settings.Theme) Look.Use(settings.Theme);
        bar.AutoHide = settings.AutoHide;
        memory.Learns = settings.Learn;
    }

    const string HeldNote = "Paused. Press Continue, or say “continue”, when I should go on.";

    /// The Pause button and its opposite. The task keeps its place, and what the model is writing just now is kept too.
    void Hold(bool on)
    {
        if (jobs.Running is not { Over: false } j) return;
        hands.Hold(on);
        j.State = on ? JobState.Paused : JobState.Running;
        j.Note = on ? HeldNote : "Going on…";
        jobs.Tell();
        if (listening) return;
        if (on) bar.Waiting($"Task {j.Number} is paused."); else bar.Working("Going on…");
    }

    bool Register(int[] combo)
    {
        Native.UnregisterHotKey(keys.Handle, 1);
        var (mods, key) = TalkKeys.Shortcut(combo);
        return Native.RegisterHotKey(keys.Handle, 1, 0x4000 | mods, key); // once per press
    }

    string? SetKeys(string what, int[] combo)
    {
        if (what == "dictate" && combo.Length == 0) { watch.Dictate = settings.DictateKeys = []; settings.Save(); return null; }
        if ((what is "talk" or "dictate" ? TalkKeys.Problem(combo) : TalkKeys.PressProblem(combo, what == "stop")) is { } no) return no;
        // Both are held, so one of them can't be a part of the other.
        if (what is "talk" or "dictate" && (what == "talk" ? settings.DictateKeys : settings.TalkKeys).Intersect(combo).Any()) return what == "talk" ? "This is a part of the keys for dictating." : "This is a part of the keys for talking to me.";
        foreach (var (name, other) in new[] { ("talk", settings.TalkKeys), ("open", settings.OpenKeys), ("stop", settings.StopKeys), ("dictate", settings.DictateKeys) })
            if (name != what && other.Length > 0 && other.ToHashSet().SetEquals(combo)) return name switch { "talk" => "You already hold this to talk.", "dictate" => "You already hold this to dictate.", "open" => "This already opens the bar.", _ => "This already stops a task." };
        switch (what)
        {
            case "talk": watch.Talk = settings.TalkKeys = combo; break;
            case "dictate": watch.Dictate = settings.DictateKeys = combo; break;
            case "stop": watch.StopKeys = settings.StopKeys = combo; break;
            default:
                if (!Register(combo)) { Register(settings.OpenKeys); return "Another app already uses these keys. Try others."; }
                settings.OpenKeys = combo;
                break;
        }
        settings.Save();
        return null;
    }

    void OpenModels() => (models ??= new ModelsWindow(settings, Use)).Open();

    /// Somebody who has no model yet chooses who thinks.
    void Greet() => new Welcome
    {
        Settings = settings,
        GetModel = () => { OpenModels(); _ = models!.GetFirstAsync(); },
        UseChatGpt = async () => { if (!await SignInAsync(CancellationToken.None)) return; settings.Model = settings.ChatGptModel; settings.Save(); Use(); },
    }.Open();

    Forms.ContextMenuStrip Menu()
    {
        var m = new Forms.ContextMenuStrip();
        m.Items.Add("Settings and keys…", null, (_, _) => page.Open());
        m.Items.Add("Models on this computer…", null, (_, _) => OpenModels());
        m.Items.Add("Conversation…", null, (_, _) => activity.Open("talk"));
        m.Items.Add("What was done…", null, (_, _) => activity.Open("done"));
        m.Items.Add("Performance…", null, (_, _) => activity.Open("speed"));
        m.Items.Add("Routines and reminders…", null, (_, _) => activity.Open("plans"));
        m.Items.Add("Memory…", null, (_, _) => activity.Open("memory"));
        m.Items.Add(new Forms.ToolStripSeparator());
        m.Items.Add("Pause or continue", null, (_, _) => Hold(!hands.Held));
        m.Items.Add("Cancel all tasks", null, (_, _) => jobs.CancelAll());
        m.Items.Add("Clear drawings", null, (_, _) => overlay.ClearMarks());
        m.Items.Add("New ChatGPT conversation", null, (_, _) => { agent.NewConversation(); bar.Finished("Started fresh.", true); });
        m.Items.Add(new Forms.ToolStripSeparator());
        m.Items.Add("Quit " + Product.Name, null, (_, _) => app.Shutdown());
        return m;
    }

    async Task<bool> SignInAsync(CancellationToken stop)
    {
        try
        {
            bar.Open(false);
            bar.Working("Finish signing in on the page that opened in your browser.", stop.CanBeCanceled);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromMinutes(5));
            await agent.SignInAsync(limit.Token);
            bar.Finished($"Signed in ({agent.Plan}).", true);
            return true;
        }
        catch (OperationCanceledException) { bar.Finished("Sign-in cancelled.", false); }
        catch (Exception e) { bar.Finished(e.Message, false); }
        return false;
    }

    // --- Talking

    void Listen()
    {
        speaker.Hush();
        wasOpen = bar.IsVisible;
        bar.Open(false);
        try { dictating = watch.Dictating; woken = false; voice.Writing = dictating; bar.Words(""); voice.Start(); listening = true; meterTicks = 0; meter.Start(); bar.Listening(dictating ? "Dictating… let go and I write it where your cursor is." : "Listening… let go when you're done."); }
        catch (Exception e) { bar.Finished(e.Message, false); }
    }

    /// The key that is held writes instead of asking. Or nobody holds a key, because they said "Hey Airhand".
    bool dictating, woken;
    string Prompt => woken ? "I run this when you stop talking. Press Esc twice to cancel." : dictating ? "Let go of the key and I write this where your cursor is. Press Esc to cancel." : "Let go of the key to run this. Press Esc to cancel.";

    async Task HeardAsync(bool whole)
    {
        if (!listening) return;
        listening = false;
        meter.Stop();
        bar.Level(null);
        // Where they were when they stopped talking. Recognising takes a moment.
        var window = Front();
        if (!whole)
        {
            Voice.Note("cancelled by " + watch.Why);
            voice.Cancel();
            bar.Words("");
            // A slow Alt+Tab isn't worth a message.
            if (watch.Why == "Esc") bar.Finished("Cancelled. Nothing new was started.", true);
            else if (meterTicks > 24) bar.Finished($"I stopped listening because {watch.Why} was pressed too. Hold only {TalkName}.", true);
            else { bar.Finished("Ready.", true); if (!wasOpen) bar.Hide(); }
            Back();
            return;
        }
        try
        {
            bar.Working("One moment…", false);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool writes = dictating;
            var text = await voice.FinishAsync(limit.Token);
            if (text is null) { bar.Finished(woken ? "I didn't hear any words after that." : $"I didn't hear any words. Keep holding {TalkKeys.Name(writes ? settings.DictateKeys : settings.TalkKeys)} while you talk.", false); Back(); return; }
            if (writes) await WriteDownAsync(text, window); else await SubmitAsync(text, true, window, clock.Elapsed.TotalSeconds);
        }
        catch (OperationCanceledException) { bar.Finished("That took too long. Say it again.", false); }
        catch (Exception e) { bar.Finished(e.Message, false); }
    }

    /// Shows the running task again after something else was in the bar.
    void Back() { if (jobs.Running is { } j) bar.Working($"Task {j.Number}: {j.Note}"); }

    // --- The task list

    void Doing(string what) => app.Dispatcher.BeginInvoke(() =>
    {
        if (jobs.Running is not { State: JobState.Running } j || j.Note == what) return;
        j.Note = what;
        jobs.Tell();
        if (!listening) bar.Working(jobs.All.Count(x => !x.Over) > 1 ? $"Task {j.Number}: {what}" : what);
    });

    /// Stops what runs now. The next one in line starts.
    void Stop()
    {
        speaker.Hush();
        if (listening && woken) { listening = false; meter.Stop(); bar.Level(null); voice.Cancel(); hands.Talking = false; bar.Words(""); bar.Finished("Cancelled. Nothing new was started.", true); Back(); return; }
        if (jobs.Running is { } j) { bar.Finished("Stopping…", false); jobs.Cancel(j); }
    }

    IntPtr Front()
    {
        var h = Native.GetForegroundWindow();
        return h != IntPtr.Zero && !Native.IsOurs(h) ? h : desktop.Window;
    }

    /// `heard` is how long the speech recognition took after the key went up.
    async Task SubmitAsync(string text, bool spoken, IntPtr window = default, double heard = 0)
    {
        speaker.Hush();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var track = Track.Now = new Track();
        if (heard > 0) track.Add(new("speech", "Whisper", "", 0, Math.Round(heard, 2)));
        void Quick(string kind, string end, bool good)
        {
            var at = window == IntPtr.Zero ? Front() : window;
            var where = Private.Which(at) is null ? Native.ProcessName(at) : "";
            Activity.Add(new(DateTime.Now, text, Brain.Tidy(text), kind, "none", good ? "Done" : "Failed", end, spoken, where, Math.Round(clock.Elapsed.TotalSeconds + heard, 2), [.. track.Parts], track.Notes));
            memory.Used(new(DateTime.Now, text, end, good ? "done" : "failed", where, null, kind == "command" ? [end] : [], spoken, kind, "none"));
        }
        // "Okay" to an open question isn't a request.
        if (bar.Asking && bar.Answer(text)) { bar.Words(""); return; }
        bar.Words(spoken ? text : "");
        Diary.Note($"» {(spoken ? "said" : "typed")} in {Native.ProcessName(window == IntPtr.Zero ? Front() : window)}: {text}");
        try
        {
            if (LocalCommands.IsStop(text))
            {
                if (jobs.Running is not null) Stop(); else bar.Finished("Nothing is running.", true);
                return;
            }
            if (jobs.Running is not null && !hands.Held && LocalCommands.IsPause(text)) { Hold(true); return; }
            if (hands.Held && LocalCommands.IsContinue(text)) { Hold(false); return; }
            if (TaskTalk.Read(text, jobs.All) is { } talk) { Manage(talk); return; }
            if (Toggle(text) is { } set) { bar.Finished(set, true); Quick("setting", set, true); return; }
            if (Timed.Asks(text))
            {
                var all = plans.Timed;
                var end = Regex.IsMatch(text, @"\broutines?\b", RegexOptions.IgnoreCase) ? plans.Routines.Count == 0 ? "You have no routines yet. Say for example “When I say start my day, open Outlook and Teams”." : "Your routines: " + string.Join(", ", plans.Routines.Select(r => r.Name)) + "."
                    : all.Count == 0 ? "You have no reminders. Say for example “Remind me at 4 to call Priya”." : string.Join("\n", all.Take(6).Select(t => $"{char.ToUpper(t.When[0])}{t.When[1..]}: {t.Text}"));
                bar.Finished(end, true);
                activity.Open("plans");
                Quick("reminder", end, true);
                return;
            }
            if (Timed.ToDrop(text) is { } timed) { var end = plans.DropReminder(timed); bar.Finished(end, true); Quick("reminder", end, true); return; }
            if (Routine.ToDrop(text) is { } old) { var end = plans.DropRoutine(old); bar.Finished(end, true); Quick("memory", end, true); return; }
            if (Routine.Read(text, n => memory.History.All.Where(t => t.Kind is "screen" or "command" or "budget" or "table" or "document" or "slides" && t.End is "done" or "unsure").TakeLast(n).Select(t => t.Ask).ToList()) is { } routine)
            {
                plans.Put(routine);
                var end = $"Saved. When you say “{routine.Name}”, I do this:\n" + string.Join("\n", routine.Steps.Select((s, i) => $"{i + 1}. {char.ToUpper(s[0])}{s[1..]}"));
                bar.Finished(end, true);
                Quick("memory", end, true);
                return;
            }
            if (Memory.Asks(text)) { bar.Finished("Here is what I remember.", true); activity.Open("memory"); return; }
            if (Memory.ToForget(text) is { } gone) { var end = memory.Forget(gone); bar.Finished(end, true); Quick("memory", end, true); return; }
            if (Memory.Told(text) is { } told)
            {
                bar.Working("Noting that…", false);
                var windows = Apps.Open().Select(w => (w.Process, w.Title)).ToList();
                var end = await Task.Run(() => memory.LearnAsync(told, windows, IsLocal ? local : null, CancellationToken.None));
                bar.Finished(end, true);
                Quick("memory", end, true);
                return;
            }
            if (Timed.Read(text, DateTime.Now) is { } later)
            {
                plans.Put(later);
                var end = later.Task ? $"I'll do this {later.When}: {later.Text}. The computer must be on then." : $"I'll remind you {later.When}: {later.Text}.";
                bar.Finished(end, true);
                if (spoken && settings.Speak) speaker.Say(end);
                Quick("reminder", end, true);
                return;
            }
            if (memory.History.Again(text) is { } again) { text = again.Ask; bar.Words(text); Diary.Note("   again: " + text); }
            if (window == IntPtr.Zero)
            {
                // Let the app they were in get the keyboard back first.
                await Task.Delay(120);
                window = Front();
            }
            bool guided = settings.ShowMe;
            if (Coach.Wanted(text) is { } wish) (guided, text) = (true, wish);
            var named = plans.Find(text);
            // Another wording for what is selected. Without a selection it is an ordinary request.
            string? selected = null;
            if (named is null && Rewrite.Wants(text) && local.Ready && !Native.ProcessName(window).Equals("EXCEL", StringComparison.OrdinalIgnoreCase)) selected = await Selection.ReadAsync(app.Dispatcher, window);
            // Small commands happen at once, unless a task is using the screen.
            bool taken = jobs.Running is { Plan: { } now } busy && (now.NeedsHands || busy.Engine == "chatgpt");
            if (named is null && selected is null && !guided && !taken)
            {
                if (LocalCommands.IsUndo(text) && await Task.Run(() => ExcelBuilder.UndoLast(window)) is { } undone) { bar.Finished(undone, true); return; }
                if (jobs.Running is null && await LocalCommands.MatchAsync(text) is { } step)
                {
                    desktop.Point(window);
                    var said = await desktop.RunAsync([step], new View(new Shot([], 0, Native.MonitorOf(window).Bounds, window), ControlMap.Empty), CancellationToken.None);
                    bar.Finished(said.Contains(Desktop.Interrupted) ? "You were using the computer, so I left it. Ask again." : said, !said.Contains("didn't run") && !said.Contains(Desktop.Interrupted));
                    bar.Cost("On this computer · no tokens");
                    Diary.Note("   small command, no model: " + said);
                    Quick("command", said, !said.Contains("didn't run") && !said.Contains(Desktop.Interrupted));
                    return;
                }
            }
            var j = jobs.Add(text, spoken, window);
            j.Track = track;
            j.Heard = heard;
            (j.Guided, j.Selection, j.Routine) = (guided, selected, named);
            if (jobs.Running is null) bar.Working("Reading your request…", false); else bar.Working($"Added as task {j.Number}.");
            await SortAsync(j);
        }
        catch (Exception e) { bar.Finished(e is StepFailed ? e.Message : "Something went wrong: " + e.Message, false); }
    }

    void Manage(TaskTalk talk)
    {
        Diary.Note($"   about the list: {talk.What} {talk.Number}");
        if (talk.What == "cancel all") { jobs.CancelAll(); bar.Finished("Cancelled all tasks.", true); return; }
        if (jobs.All.FirstOrDefault(j => j.Number == talk.Number && !j.Over) is not { } j) { bar.Finished($"There is no open task {talk.Number}.", false); return; }
        if (talk.What == "cancel") { jobs.Cancel(j); bar.Finished($"Cancelled task {j.Number}, {j.Title}.", true); }
        else if (talk.What == "first")
        {
            if (j == jobs.Running) { bar.Working($"Task {j.Number} is already running."); return; }
            jobs.First(j);
            var words = jobs.Running is { } now ? $"Task {j.Number} comes right after task {now.Number}." : $"Task {j.Number} comes first now.";
            if (jobs.Running is not null) bar.Working(words); else bar.Finished(words, true);
        }
        else Choose(j, talk.What["choose ".Length..]);
    }

    string List() => string.Join("; ", jobs.All.Where(j => !j.Over).Select(j => $"{j.Number} = {j.Title}"));

    /// Finds out what it is. Other tasks go on meanwhile.
    async Task SortAsync(Job j)
    {
        Track.Now = j.Track;
        var others = string.Join("; ", jobs.All.Where(x => !x.Over && x != j).Select(x => $"{x.Number} = {x.Title}"));
        var front = $"{Native.ProcessName(j.Window)}, {Native.Title(j.Window)}";
        Plan plan;
        // One after the other, so they stand in line as they were asked.
        await sorting.WaitAsync();
        try
        {
            if (j.Over) return;
            // "No, the other one" only makes sense with what was said before.
            if (j.Routine is null && j.Selection is null && j.From is null && !History.Asks(j.Text) && memory.History.Follows(j.Text))
            {
                j.Meant = await Task.Run(() => brain.ResolveAsync(j.Text, j.Stop.Token));
                if (j.Meant != j.Text) Diary.Note("   understood: " + j.Meant);
            }
            plan = j.Routine is { } r ? new("routine", r.Name, Plan.Nothing) : j.Selection is not null ? new("rewrite", Brain.Tidy(j.Text), Plan.Nothing)
                : j.Guided ? new("screen", Brain.Tidy(j.Meant), Plan.Nothing) : await Task.Run(() => brain.SortAsync(j.Meant, front, others, j.Stop.Token));
        }
        catch (OperationCanceledException) { return; }
        // The list must work even when the model doesn't.
        catch (StepFailed) { plan = Brain.Guess(j.Meant, front); }
        finally { sorting.Release(); }
        if (j.Over) return;
        if (plan.Kind is "prioritize" or "cancel")
        {
            jobs.Withdraw(j);
            Manage(new(plan.Kind == "cancel" ? "cancel" : "first", int.TryParse(plan.Text("task"), out var n) ? n : 0));
            return;
        }
        j.Plan = plan;
        j.Title = plan.Title;
        // The history, routines and the wording of a text stay on this computer, whoever does the other tasks.
        j.Engine = IsLocal || plan.Kind is "recall" or "routine" or "rewrite" || j.Guided && local.Ready || Web.Find(j.Meant) is not null ? "local" : "chatgpt";
        bool pane = plan.App is { } a && Addins.Apps.Contains(a);
        if (IsLocal && plan.Kind is "edit_word" or "edit_powerpoint" && IsLocal) { Ask(j, $"Changing an open {Addins.AppName(plan.App!)} file is too hard for the model here. Who should do it?", false); return; }
        if (IsLocal && !local.Ready && plan.Kind is not ("financial_model" or "loan" or "recall" or "routine") && Web.Find(j.Meant) is null) { Ask(j, "There is no model on this computer yet. Who should do this?", false); return; }
        if (pane && settings.OfficeBy == "ask") { Ask(j, $"Who should {(plan.Kind.StartsWith("edit") ? "change" : "make")} this in {Addins.AppName(plan.App!)}?", true); return; }
        if (pane && settings.OfficeBy == "Claude") j.Engine = "Claude";
        jobs.Ready(j);
    }

    /// Lets the person decide who does it. Nothing leaves the computer before that.
    void Ask(Job j, string question, bool here, bool failed = false)
    {
        var options = new List<(string, string)>();
        if (j.Plan?.App is { } a && Addins.Apps.Contains(a))
        {
            options.Add(("Claude add-in", "Claude"));
            if (Addins.HasChatGpt) options.Add(("ChatGPT add-in", "ChatGPT"));
        }
        if (here) options.Add(IsLocal ? ("This computer", "local") : ("ChatGPT", "chatgpt"));
        else { options.Add(("ChatGPT", "chatgpt")); if (local.Ready) options.Add(("Try here", "local")); }
        j.Question = (question, [.. options]);
        j.State = JobState.Choice;
        j.Since = DateTime.UtcNow;
        jobs.Tell();
        if (jobs.Running is null && !listening) bar.Finished($"{j.Title}: {question} Click it in the list, or say it.", !failed);
    }

    void Choose(Job j, string engine)
    {
        if (j.State != JobState.Choice) return;
        j.Track.Add(new("wait", "Your choice", "", 0, Math.Round((DateTime.UtcNow - j.Since).TotalSeconds, 1)));
        j.Failure = null;
        j.Engine = engine;
        if (jobs.Running is null) bar.Working("Starting…");
        jobs.Ready(j);
    }

    void Ended(Job j)
    {
        overlay.HidePointer();
        building = null;
        hands.Hold(false);
        // After a failure that is noted already, there is only something new if somebody tried again.
        if (j.State == JobState.Done || j.Failure is null && (j.State == JobState.Failed || j.Track.Parts.Count > 0)) Keep(j, j.State.ToString(), j.Note);
        int left = jobs.All.Count(x => !x.Over);
        if (listening) return;
        bar.Finished((left > 0 || j.Number > 1 ? $"Task {j.Number}: " : "") + j.Note, j.State == JobState.Done, j.Sure);
        if (j.State == JobState.Done && j.Engine == "local") bar.Cost("On this computer · no tokens");
        if (j.State == JobState.Done && j.Spoken && settings.Speak) speaker.Say(j.Note);
    }

    /// Writes down what was done, and lets the memory learn from it.
    void Keep(Job j, string state, string note)
    {
        var parts = j.Track.Parts;
        var where = parts.LastOrDefault(p => p.Kind == "tool" && p.Where.Length > 0)?.Where ?? (Private.Which(j.Window) is null ? Native.ProcessName(j.Window) : "");
        if (state == "Done" && !j.Sure) state = "Unsure";
        Activity.Add(new(DateTime.Now, j.Text, j.Title, j.Plan?.Kind ?? "", j.Engine, state, note, j.Spoken, where, Math.Round((DateTime.UtcNow - j.Begun).TotalSeconds + j.Heard, 2), [.. parts], [.. j.Track.Notes.Distinct()]));
        // What was done, in words, so that "why did you click that" has an answer later.
        var steps = parts.Where(p => p.Kind == "tool" && p.Name != "look" && p.Note.Length > 0).Select(p => p.Failed ? $"Tried to {p.Name.Replace('_', ' ')}: {p.Note}" : p.Note.Trim()).ToList();
        memory.Used(new(DateTime.Now, j.Text, note, state switch { "Done" => "done", "Unsure" => "unsure", "Cancelled" => "stopped", _ => "failed" }, where, j.File?.Name, steps, j.Spoken, j.Plan?.Kind ?? "", j.Engine));
    }

    /// For ChatGPT and the add-ins: only what the person said themselves, and only what fits.
    List<string> Shared(Job j)
    {
        var notes = settings.ShareNotes ? memory.For(j.Meant, j.Plan?.Kind ?? "") : [];
        j.Track.Notes.AddRange(notes);
        return notes;
    }

    // --- Doing one task

    async Task<string> RunAsync(Job j)
    {
        var stop = j.Stop.Token;
        var plan = j.Plan!;
        Track.Now = j.Track;
        hands.Hold(false);
        if ((DateTime.UtcNow - j.Since).TotalSeconds is var line && line > 0.3) j.Track.Add(new("wait", "In line", "", 0, Math.Round(line, 1)));
        overlay.ClearMarks();
        bar.Stay = plan.Kind is "question" or "recall";
        if (!listening) bar.Working("Starting…");
        try
        {
            string end;
            j.Sure = true;
            await PreviewAsync(j, plan, stop);
            switch (j.Engine)
            {
                case "chatgpt": end = await WithChatGptAsync(j, stop); break;
                case "Claude" or "ChatGPT": end = await Addins.HandOverAsync(j.Engine, plan.App!, j.Meant + (Shared(j) is { Count: > 0 } notes ? $" (Please note: {string.Join(" ", notes)})" : ""), j.Window, hands, Doing, stop); break;
                default: end = await Task.Run(() => HereAsync(j, plan, j.Meant, stop), stop); break;
            }
            // Paused while the last answer was being written: it comes after Continue.
            await hands.HeldAsync(stop);
            return end;
        }
        // It couldn't. The person decides who tries next.
        catch (StepFailed e) when (!stop.IsCancellationRequested && j.Engine != "chatgpt" && !Private.Refused(e.Message))
        {
            Keep(j, "Failed", e.Message);
            j.Track = new();
            j.Begun = DateTime.UtcNow;
            j.Heard = 0;
            hands.Hold(false);
            Ask(j, "This failed. " + e.Message + " Who should try next?", false, true);
            j.Failure = e.Message;
            jobs.Tell();
            return "";
        }
    }

    async Task<string> WithChatGptAsync(Job j, CancellationToken stop)
    {
        if (!settings.Agreed)
        {
            if (!await bar.AskAsync("To do this, I send your request, pictures of your screen, the cells you can see in Excel and notes from the memory that fit to OpenAI, using your ChatGPT plan. This happens only for tasks that you give to ChatGPT. Is that okay?", stop)) return "Okay, nothing was sent.";
            settings.Agreed = true;
            settings.Save();
        }
        if (!await agent.ConnectAsync() && !await SignInAsync(stop)) throw new OperationCanceledException();
        Private.Check(j.Window);
        desktop.Meant = null;
        desktop.Coach = null;
        await desktop.UseAsync(j.Window, stop);
        agent.Built = b => { try { j.File = (Kind(b), b.FileName); } catch (Exception) { } };
        desktop.MayClose = Controls.AsksToClose(j.Meant);
        // After a pause ChatGPT starts with an empty conversation. It gets back only what it did itself.
        var before = memory.History.BeforeWith("chatgpt", j.Text);
        return await agent.AskAsync(j.Meant, stop, before.Length > 0 ? [.. Shared(j), before] : Shared(j));
    }

    static string Kind(IBuilder b) => b is ExcelBuilder ? "excel" : b is WordBuilder ? "word" : "powerpoint";

    async Task<string> HereAsync(Job j, Plan plan, string text, CancellationToken stop)
    {
        if (plan.Kind == "recall") return await brain.RecallAsync(text, stop);
        if (plan.Kind == "routine") return await AllAsync(j, j.Routine!.Steps, stop);
        if (plan.Kind == "rewrite") return await RewordAsync(j, stop);
        if (plan.Kind == "email")
        {
            bool answer = Mail.IsAnswer(text), all = text.Contains("reply all", StringComparison.OrdinalIgnoreCase);
            var old = answer ? Mail.Selected() ?? throw new StepFailed("Select the mail in Outlook first, then ask again.") : null;
            var (to, subject, body) = await brain.MailAsync(plan, text, old, stop);
            stop.ThrowIfCancellationRequested();
            Doing("Making the draft in Outlook…");
            return Mail.Draft(to, subject, body, answer, all);
        }
        if (plan.Kind is "question" or "screen" or "step")
        {
            // A question about the world needs neither the screen nor its turn.
            if (plan.Kind == "question" && Brain.Knowledge(text)) return await brain.AnswerAsync(text, stop);
            if (Web.Find(text) is null) { if (Native.GetForegroundWindow() == j.Window) desktop.Point(j.Window); else await desktop.UseAsync(j.Window, stop); }
            if (plan.Kind == "question") return await brain.AnswerAsync(text, stop);
            desktop.Coach = j.Guided ? new Coach(app.Dispatcher, overlay, watch, (q, o, s) => app.Dispatcher.InvokeAsync(() => bar.PickAsync(q, o, s)).Task.Unwrap()) : null;
            try
            {
                // One thing after the other is easier for a small model than everything at once.
                if (Several(text) is { } parts) return await AllAsync(j, parts, stop);
                var done = await brain.DoAsync(text, stop);
                j.Sure &= done.Sure;
                return j.Guided && done.Sure ? "That's it. You did it." : done.Text;
            }
            finally { desktop.Coach = null; }
        }
        if (plan.Kind.StartsWith("edit")) Private.Check(j.Window);
        // A file. Its lines run while they are written, without mouse or keyboard.
        _ = Task.Run(() => Office.GetReady("make " + plan.App), CancellationToken.None);
        var b = building = new Build(j.Window, null, stop);
        b.Status += Doing;
        try
        {
            await brain.BuildAsync(plan, text, j.Window, b.Add, stop);
            var wrong = await b.FinishAsync();
            if (b.Builder is not { } file) throw new StepFailed("Nothing was built.");
            j.File = (Kind(file), file.FileName);
            made?.Invoke(file);
            if (b.Lines == 0) throw new StepFailed("The model here didn't find a change to make. Say exactly which column or row you mean.");
            return wrong.Count > 0 ? $"{b.Said} But please check it: {wrong[0]}" : file is ExcelBuilder x && plan.Kind != "table" ? $"{b.Said} {x.Checked}" : b.Said;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new StepFailed("The file was closed, so I stopped."); }
        finally
        {
            building = null;
            // A moment later nothing here points to the file any more.
            _ = Task.Run(async () => { await Task.Delay(1000); Office.NotNeeded(); Office.Release(); }, CancellationToken.None);
        }
    }


    /// Runs requests like a person who doesn't wait for the first one to end. Files are saved beside the log and closed.
    internal async Task TryAsync(string log, string wishes)
    {
        Settings.Forget = true;
        Office.Separate = true;
        Diary.Place = System.IO.Path.ChangeExtension(log, null) + "-diary.txt";
        Diary.On = true;
        Activity.Place = System.IO.Path.ChangeExtension(log, null) + "-activity.jsonl";
        System.IO.File.Delete(Activity.Place);
        Activity.On = true;
        var lines = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var seen = new Dictionary<Job, string>();
        void Say(string s) => lines.Add($"{clock.Elapsed.TotalSeconds,6:0.0} s  {s}");
        int n = 0;
        string? only = null;
        made = b => app.Dispatcher.Invoke(() => Say(Office.SaveAndClose(b, System.IO.Path.ChangeExtension(log, null) + "-" + ++n)));
        jobs.Changed += () =>
        {
            foreach (var j in jobs.All) { var now = $"task {j.Number} {j.State}: {j.Title}{(j.Over || j.State is JobState.Choice or JobState.Paused ? " | " + (j.Question?.Text ?? j.Note) : "")}"; if (seen.GetValueOrDefault(j) != now) { seen[j] = now; Say(now); } }
        };
        foreach (var w in wishes.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // "wait" lets the others get sorted first.
            if (w == "wait") { for (int i = 0; i < 400 && jobs.All.Any(j => j.State == JobState.Sorting); i++) await Task.Delay(100); continue; }
            if (w == "sleep") { await Task.Delay(6000); continue; }
            // Waits until everything is done, as most people do. Questions get a spoken "okay".
            if (w == "until")
            {
                for (int i = 0; i < 600 && jobs.All.Any(j => !j.Over && j.State != JobState.Choice); i++)
                {
                    await Task.Delay(100);
                    if (bar.Asking && i % 10 == 9) { Say("asks: " + bar.Shown.ReplaceLineEndings(" / ")); await SubmitAsync("Okay, go on.", true); }
                }
                await Task.Delay(300);
                Say("shows: " + bar.Shown.ReplaceLineEndings(" / "));
                continue;
            }
            if (w == "clock") { clockwork.Start(); continue; }
            // The wake word with the real microphone, for its cost. Nothing that it hears is written down.
            if (w == "listen")
            {
                settings.WakeWord = true;
                UseMore();
                await Task.Delay(4000);
                var me = System.Diagnostics.Process.GetCurrentProcess();
                var (cpu, from) = (me.TotalProcessorTime, clock.Elapsed);
                await Task.Delay(25000);
                me.Refresh();
                Say($"listening: {(me.TotalProcessorTime - cpu).TotalMilliseconds / (clock.Elapsed - from).TotalMilliseconds * 100:0.0}% of one core, {(me.TotalProcessorTime - cpu).TotalMilliseconds / (clock.Elapsed - from).TotalMilliseconds * 100 / Environment.ProcessorCount:0.00}% of the processor, {me.WorkingSet64 / 1048576} MB, bar: {bar.Shown}");
                settings.WakeWord = false;
                UseMore();
                continue;
            }
            // Everything after this only runs in that window, so a test never clicks in somebody's own work.
            if (w.StartsWith("only:"))
            {
                only = w[5..];
                var mine = System.Diagnostics.Process.GetProcesses().Select(p => p.MainWindowHandle).FirstOrDefault(h => h != IntPtr.Zero && Native.Title(h).StartsWith(only));
                if (mine != IntPtr.Zero) await Desktop.BringAsync(mine);
            }
            if (only is not null && !Native.Title(Front()).StartsWith(only)) { Say("STOPPED: another window is in front"); break; }
            if (w.StartsWith("only:")) continue;
            if (w == "refuse")
            {
                for (int i = 0; i < 400 && !bar.Asking; i++) await Task.Delay(100);
                Say("asks: " + bar.Shown.ReplaceLineEndings(" / "));
                await SubmitAsync("no", true);
                await Task.Delay(500);
                continue;
            }
            if (w == "updates") { var (newer, answered) = await Updates.LookAsync(); Say($"updates: answered {answered}, newer: {newer ?? "none"}"); continue; }
            if (w.StartsWith("private:")) { Private.List = w[8..].Split(',', StringSplitOptions.RemoveEmptyEntries); continue; }
            // Does by hand what show-me mode points at, with a click that looks like a person's.
            if (w == "learner")
            {
                for (int i = 0; i < 400 && !bar.Asking; i++) await Task.Delay(100);
                var point = System.Text.RegularExpressions.Regex.Match(bar.Shown, "“([^”]+)”").Groups[1].Value;
                Say("points: " + bar.Shown.ReplaceLineEndings(" / "));
                await Task.Delay(700);
                var front = Front();
                var box = await Task.Run(() => System.Windows.Automation.AutomationElement.FromHandle(front).FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, point))?.Current.BoundingRectangle);
                if (box is { } b) Input.AsPerson((int)(b.X + b.Width / 2), (int)(b.Y + b.Height / 2)); else Say("nothing is called " + point);
                continue;
            }
            Say("» " + w);
            if (w.StartsWith("dictate:")) { await WriteDownAsync(w[8..], Front()); Say("shows: " + bar.Shown); continue; }
            _ = SubmitAsync(w, false);
            await Task.Delay(400);
        }
        Say("open cards: " + string.Join(", ", app.Windows.OfType<Notice>().Select(x => x.Title)));
        while (jobs.All.Any(j => !j.Over && j.State != JobState.Choice) && clock.Elapsed.TotalSeconds < 150) await Task.Delay(200);
        Say("order that ended: " + string.Join(", ", jobs.All.Where(j => j.Over).OrderBy(j => j.Ended).Select(j => j.Number)));
        await System.IO.File.WriteAllLinesAsync(log, lines);
    }

    public void Dispose()
    {
        Microsoft.Win32.SystemEvents.SessionSwitch -= Locked;
        jobs.CancelAll();
        clockwork.Stop();
        wake?.Dispose();
        remote.Dispose();
        tray.Dispose();
        keys.Dispose();
        watch.Dispose();
        voice.Dispose();
        agent.Dispose();
        local.Dispose();
    }
}