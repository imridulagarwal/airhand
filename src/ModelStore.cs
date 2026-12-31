using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Airhand;

/// A model file on this computer. `Eyes` is the extra file that lets it see pictures.
sealed record LocalModel(string Name, string File, string? Eyes, long Bytes, string From, bool Ours);

/// A model that can be downloaded.
sealed record Offer(string Repo, string Name, string What, string File, long Bytes, string Hash, string? EyesFile, long EyesBytes, string EyesHash, string Licence, long Downloads, bool Picked)
{
    public long Total => Bytes + EyesBytes;
}

/// Local models: what is here, what could be downloaded, and what this computer can run.
static partial class ModelStore
{
    /// The person chooses it before the first download. Bionic and LM Studio use the same layout, so either app sees the other's files.
    public static string Suggested => Path.Combine(Product.Apart ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Product.Name + " models");
    /// Easier to read than a path through the person's own folder.
    public static string Short(string folder) => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } me && folder.StartsWith(me + "\\", StringComparison.OrdinalIgnoreCase) ? $"“{folder[(me.Length + 1)..]}” in your user folder" : folder;

    /// Pictures of the window leave out what other apps have here.
    internal static bool OnlyOurs;
    static string Bionic => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".lmstudio", "models");
    static readonly string Cache = Path.Combine(Product.Local, "catalog.json");
    static readonly TimeSpan Fresh = TimeSpan.FromDays(3);
    /// Tests use a small server on this computer instead.
    internal static string Site = "https://huggingface.co";

    static readonly HttpClient Http = MakeHttp();
    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"{Product.Name}/{Product.Version}");
        return h;
    }

    // --- On this computer

    public static List<LocalModel> Installed(string? folder)
    {
        var all = new List<LocalModel>();
        if (Files.Find(@"local-ai\model.gguf", "models", "built-in", "model.gguf") is { } built)
            all.Add(new("Built-in: " + BuiltInName(built), built, EyesBeside(built), new FileInfo(built).Length, Product.Name, false));
        foreach (var (root, from, ours) in new[] { (folder, "Your model folder", true), (Bionic, "Bionic", false) })
        {
            if (root is null || OnlyOurs && !ours || !Directory.Exists(root) || all.Any(m => m.From == from)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*.gguf", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
            catch (IOException) { continue; }
            foreach (var f in files)
            {
                var name = Path.GetFileNameWithoutExtension(f);
                if (name.Contains("mmproj", StringComparison.OrdinalIgnoreCase)) continue;
                // A big model can come in numbered parts. The first one stands for all.
                var part = Part().Match(name);
                if (part.Success && part.Groups[1].Value != "00001") continue;
                long bytes = part.Success ? Directory.GetFiles(Path.GetDirectoryName(f)!, name[..part.Index] + "-*.gguf").Sum(x => new FileInfo(x).Length) : new FileInfo(f).Length;
                if (all.Any(m => m.File.Equals(f, StringComparison.OrdinalIgnoreCase))) continue;
                all.Add(new(part.Success ? name[..part.Index] : name, f, EyesBeside(f), bytes, from, ours));
            }
        }
        return all;
    }

    static string BuiltInName(string file)
    {
        try { return System.IO.File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "model.txt")).Trim(); } catch (IOException) { return "small model"; }
    }

    static string? EyesBeside(string file) => Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*mmproj*.gguf").OrderBy(f => new FileInfo(f).Length).FirstOrDefault();

    [GeneratedRegex(@"-(\d{5})-of-\d{5}$")] private static partial Regex Part();
    [GeneratedRegex(@"[-_ ](?:A|a)(\d+(?:\.\d+)?)[Bb](?![a-z])")] private static partial Regex Active();
    [GeneratedRegex(@"(?<![A-Za-z\d.])E?(\d+(?:\.\d+)?)[Bb](?![a-z])")] private static partial Regex Size();

    /// The chosen model, or else the built-in one.
    public static LocalModel? Choose(string? file, string? folder)
    {
        var all = Installed(folder);
        return all.FirstOrDefault(m => m.File.Equals(file, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(m => m.From == Product.Name) ?? all.FirstOrDefault(m => m.Ours);
    }

    // --- What this computer can run

    public static double MemoryGb { get; } = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1e9;

    public enum Fit { Good, Slow, TooBig }

    /// A mixture model reads all of itself into memory but uses only a part for each word, so it writes faster than its size suggests.
    public static double WordsPerSecond(string name, long bytes)
    {
        double share = 1;
        if (name.Contains("gpt-oss-20b", StringComparison.OrdinalIgnoreCase)) share = 3.6 / 20.9;
        else if (Active().Match(name) is { Success: true } a && Size().Match(name) is { Success: true } s) share = Math.Clamp(Number(a) / Math.Max(Number(s), 0.1), 0.02, 1);
        // Measured on a laptop without a graphics card, plugged in: about 27 GB of model read per second on the graphics chip,
        // 20 GB on the processor, and about 0.75 words per token. On battery it is up to half as fast.
        return (bytes < 3_500_000_000 ? 27 : 20) / Math.Max(0.5, bytes / 1e9 * share) * 0.75;
        static double Number(Match m) => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// Seconds for a step on the screen and for a short email. Writing is only a part of it: the model reads first, and some think before they answer.
    public static (double Step, double Mail) Seconds(string name, long bytes)
    {
        double write = WordsPerSecond(name, bytes) / 0.75, part = (bytes < 3_500_000_000 ? 27 : 20) / write;
        double read = bytes < 3_500_000_000 ? 440 / part : 130 / part;
        double think = Regex.IsMatch(name, "gpt-oss|think|reason|-r1", RegexOptions.IgnoreCase) ? 45 : 0;
        return (StepTokens / read + (20 + think) / write, 80 / read + (70 + think) / write);
    }

    /// Measured with the short list of controls.
    const int StepTokens = 450;

    public static (Fit Fit, string Words) Judge(string name, long bytes)
    {
        double gb = bytes / 1e9;
        // Windows and the person's own apps need the rest.
        if (gb > MemoryGb * 0.62) return (Fit.TooBig, $"Too big: needs about {gb * 1.15:0} GB of memory, this laptop has {MemoryGb / 1.0737:0}");
        var (step, mail) = Seconds(name, bytes);
        var memory = gb > MemoryGb * 0.3 ? $", uses {gb * 1.1:0} GB of memory while it works" : "";
        var times = $"about {Math.Max(1, step):0} s for a step on the screen, {Math.Max(1, mail):0} s for a short email{memory}";
        return step <= 8 ? (Fit.Good, "Quick here: " + times) : (Fit.Slow, "Slow here: " + times);
    }

    // --- What can be downloaded

    /// Chosen for this app. Sizes and checksums come from Hugging Face, so a newer upload is picked up by itself.
    static readonly (string Repo, string Name, string What)[] Picks =
    [
        ("unsloth/Qwen3.5-2B-GGUF", "Qwen3.5 2B", "Small and quick. Good for commands, short emails and templates."),
        ("unsloth/Qwen3.5-4B-GGUF", "Qwen3.5 4B", "The best balance for most laptops. Understands longer requests and writes better text."),
        ("ibm-granite/granite-4.2-3b-GGUF", "IBM Granite 4.2 3B", "Made for business text and structured answers. "),
        ("unsloth/gemma-4-E4B-it-GGUF", "Google Gemma 4 E4B", "Good at writing and many languages, including Hindi."),
        ("ggml-org/gpt-oss-20b-GGUF", "OpenAI gpt-oss 20B", "Open model by OpenAI. Thinks before each answer, so it needs patience on a laptop, and it fills 12 GB of memory."),
        ("unsloth/gemma-4-26B-A4B-it-GGUF", "Google Gemma 4 26B", "One of the smartest that a 32 GB laptop can hold. Writes well."),
        ("unsloth/Qwen3.5-9B-GGUF", "Qwen3.5 9B", "Careful and accurate, but slow without a graphics card."),
    ];

    /// For somebody who has none yet. The smaller one where memory is short.
    public static (string Repo, string Name, string Size) First => MemoryGb > 14 ? (Picks[1].Repo, Picks[1].Name, "3.4 GB") : (Picks[0].Repo, Picks[0].Name, "2 GB");

    public static async Task<Offer?> FirstAsync(CancellationToken stop) { var p = Picks.First(x => x.Repo == First.Repo); return await TryAsync(() => LookUpAsync(p.Repo, p.Name, p.What, true, stop)); }

    /// Publishers that are known for converting models correctly. New popular models by anybody else can still be found by searching.
    static readonly string[] Publishers = ["unsloth", "ggml-org", "lmstudio-community", "ibm-granite", "google", "Qwen", "microsoft", "mistralai", "LiquidAI", "nvidia", "openai"];

    sealed record Saved(DateTime When, List<Offer> Offers);

    public static DateTime? Updated { get; private set; }

    /// The list from last time, at once. Null if there is none yet.
    public static List<Offer>? Known()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(Cache));
            Updated = s?.When;
            // Our own descriptions may have changed since.
            return s?.Offers.Select(o => Picks.FirstOrDefault(p => p.Repo == o.Repo) is { What: { } what } ? o with { What = what } : o).ToList();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static bool IsOld => Updated is not { } u || DateTime.UtcNow - u > Fresh;

    /// Asks Hugging Face what is new: our picks, then popular models that this computer can run.
    public static async Task<List<Offer>> RefreshAsync(CancellationToken stop)
    {
        var picked = (await Task.WhenAll(Picks.Select(p => TryAsync(() => LookUpAsync(p.Repo, p.Name, p.What, true, stop))))).OfType<Offer>().ToList();
        using var list = await JsonAsync("https://huggingface.co/api/models?filter=gguf&sort=trendingScore&direction=-1&limit=100", stop);
        var more = list.RootElement.EnumerateArray().Select(m => m.GetProperty("id").GetString()!)
            .Where(id => Publishers.Contains(id.Split('/')[0], StringComparer.OrdinalIgnoreCase) && picked.All(p => p.Repo != id) && Suitable(id)).Take(16);
        var found = (await Task.WhenAll(more.Select(id => TryAsync(() => LookUpAsync(id, Friendly(id), "New and popular on Hugging Face this week.", false, stop))))).OfType<Offer>()
            .Where(o => Judge(o.File, o.Bytes).Fit != Fit.TooBig).Take(8);
        var all = picked.Concat(found).ToList();
        if (all.Count == 0) throw new StepFailed("Hugging Face didn't answer. Try again later.");
        Updated = DateTime.UtcNow;
        try { Directory.CreateDirectory(Path.GetDirectoryName(Cache)!); File.WriteAllText(Cache, JsonSerializer.Serialize(new Saved(Updated.Value, all))); } catch (IOException) { }
        return all;
    }

    public static async Task<List<Offer>> SearchAsync(string words, CancellationToken stop)
    {
        // A pasted link works too.
        if (Regex.Match(words.Trim(), @"^(?:https?://)?huggingface\.co/([\w.-]+/[\w.-]+)") is { Success: true } link) words = link.Groups[1].Value;
        if (Regex.IsMatch(words, @"^[\w.-]+/[\w.-]+$") && await TryAsync(() => LookUpAsync(words, Friendly(words), About(words), false, stop)) is { } exact) return [exact];
        using var list = await JsonAsync("https://huggingface.co/api/models?filter=gguf&sort=downloads&direction=-1&limit=24&search=" + Uri.EscapeDataString(words.Trim()), stop);
        var ids = list.RootElement.EnumerateArray().Select(m => m.GetProperty("id").GetString()!).Take(16);
        return (await Task.WhenAll(ids.Select(id => TryAsync(() => LookUpAsync(id, Friendly(id), About(id), false, stop))))).OfType<Offer>().ToList();
    }

    static string About(string id) => Publishers.Contains(id.Split('/')[0], StringComparer.OrdinalIgnoreCase) ? $"Published by {id.Split('/')[0]}." : $"Published by {id.Split('/')[0]}, whom we don't know. Read its page first.";

    /// Not for text, or with its safety training removed.
    static bool Suitable(string id) => !Regex.IsMatch(id, "uncensored|abliterat|heretic|image|tts|audio|speech|embed|rerank|ocr|coder|music|video|whisper", RegexOptions.IgnoreCase);
    static string Friendly(string id) => Regex.Replace(id.Split('/')[^1], "-?GGUF$", "", RegexOptions.IgnoreCase).Replace('-', ' ').Replace('_', ' ');

    static async Task<T?> TryAsync<T>(Func<Task<T?>> f) where T : class { try { return await f(); } catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException or InvalidOperationException) { return null; } }

    static async Task<JsonDocument> JsonAsync(string url, CancellationToken stop)
    {
        using var r = await Http.GetAsync(url, stop);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"Hugging Face answered {(int)r.StatusCode}.");
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(stop));
    }

    /// Finds the file in the repository that suits this app: four bits per number, the usual balance of size and quality.
    static async Task<Offer?> LookUpAsync(string repo, string name, string what, bool picked, CancellationToken stop)
    {
        var info = JsonAsync($"https://huggingface.co/api/models/{repo}", stop);
        using var tree = await JsonAsync($"https://huggingface.co/api/models/{repo}/tree/main", stop);
        using var about = await info;
        var files = new List<(string Path, long Bytes, string Hash)>();
        foreach (var f in tree.RootElement.EnumerateArray())
            if (f.GetProperty("path").GetString() is { } path && path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && !Part().IsMatch(Path.GetFileNameWithoutExtension(path)) && f.TryGetProperty("lfs", out var lfs))
                files.Add((path, f.GetProperty("size").GetInt64(), lfs.GetProperty("oid").GetString() ?? ""));
        bool Is(string path, string word) => path.Contains(word, StringComparison.OrdinalIgnoreCase);
        var models = files.Where(f => !Is(f.Path, "mmproj") && !Is(f.Path, "mtp") && !Is(f.Path, "eagle") && !Is(f.Path, "draft") && !Is(f.Path, "imatrix")).ToList();
        // A helper file for the same model can carry its name. Four bits a number means at least 0.4 GB for each billion.
        if (Size().Match(repo.Split('/')[1]) is { Success: true } full && double.Parse(full.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) is var billions) models.RemoveAll(f => f.Bytes / 1e9 < billions * 0.33);
        (string Path, long Bytes, string Hash) file = default;
        foreach (var kind in new[] { "Q4_K_M", "MXFP4", "Q4_K_S", "Q4_0", "IQ4_XS", "Q4", "Q5_K_M", "Q3_K_M" })
            if (models.Where(f => Is(f.Path, kind)).OrderBy(f => f.Bytes).FirstOrDefault() is { Path: not null } hit) { file = hit; break; }
        if (file.Path is null) return null;
        var eyes = files.Where(f => Is(f.Path, "mmproj") && !Is(f.Path, "F32")).OrderBy(f => Is(f.Path, "BF16") ? 1 : 0).ThenBy(f => f.Bytes).FirstOrDefault();
        var a = about.RootElement;
        var licence = a.TryGetProperty("tags", out var tags) ? tags.EnumerateArray().Select(t => t.GetString() ?? "").FirstOrDefault(t => t.StartsWith("license:"))?[8..] ?? "" : "";
        if (a.TryGetProperty("gated", out var gated) && gated.ValueKind != JsonValueKind.False) return null;
        return new(repo, name, what, file.Path, file.Bytes, file.Hash ?? "", eyes.Path, eyes.Path is null ? 0 : eyes.Bytes, eyes.Hash ?? "", licence, a.TryGetProperty("downloads", out var d) ? d.GetInt64() : 0, picked);
    }

    // --- Downloading

    public static string PlaceOf(Offer o, string folder) => Path.Combine(folder, o.Repo.Split('/')[0], o.Repo.Split('/')[1], Path.GetFileName(o.File));

    /// Continues where an earlier try ended. A file counts only when its checksum is right.
    public static async Task DownloadAsync(Offer o, string folder, Action<long, string> progress, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        var place = Path.GetDirectoryName(PlaceOf(o, folder))!;
        var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        long here = Directory.Exists(place) ? Directory.EnumerateFiles(place, "*.part").Sum(f => new FileInfo(f).Length) : 0;
        if (free < o.Total - here + 5_000_000_000) throw new StepFailed($"Not enough space on that drive. This needs {o.Total / 1e9:0.0} GB, and 5 GB should stay free.");
        Directory.CreateDirectory(place);
        long before = 0;
        foreach (var (file, bytes, hash) in new[] { (o.EyesFile, o.EyesBytes, o.EyesHash), (o.File, o.Bytes, o.Hash) })
        {
            if (file is null) continue;
            await GetAsync($"{Site}/{o.Repo}/resolve/main/{Uri.EscapeDataString(file).Replace("%2F", "/")}", Path.Combine(place, Path.GetFileName(file)), bytes, hash, n => progress(before + n, ""), () => progress(before + bytes, "Checking the file…"), stop);
            before += bytes;
        }
    }

    static async Task GetAsync(string url, string to, long bytes, string hash, Action<long> progress, Action checking, CancellationToken stop)
    {
        if (File.Exists(to) && new FileInfo(to).Length == bytes) { progress(bytes); return; }
        var part = to + ".part";
        for (int tries = 0; ; tries++)
        {
            try
            {
                long have = File.Exists(part) ? new FileInfo(part).Length : 0;
                if (have > bytes) { File.Delete(part); have = 0; }
                if (have < bytes)
                {
                    using var ask = new HttpRequestMessage(HttpMethod.Get, url);
                    if (have > 0) ask.Headers.Range = new(have, null);
                    using var r = await Http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
                    if (!r.IsSuccessStatusCode) throw new HttpRequestException($"Hugging Face answered {(int)r.StatusCode}.");
                    if (have > 0 && r.StatusCode != System.Net.HttpStatusCode.PartialContent) have = 0;
                    await using var from = await r.Content.ReadAsStreamAsync(stop);
                    await using var file = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20, true);
                    var piece = new byte[1 << 20];
                    var shown = System.Diagnostics.Stopwatch.StartNew();
                    while (true)
                    {
                        // A connection that died silently would wait forever.
                        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop);
                        quiet.CancelAfter(TimeSpan.FromSeconds(45));
                        int n;
                        try { n = await from.ReadAsync(piece, quiet.Token); }
                        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new IOException("The connection went quiet."); }
                        if (n == 0) break;
                        await file.WriteAsync(piece.AsMemory(0, n), stop);
                        have += n;
                        if (shown.ElapsedMilliseconds > 250) { progress(have); shown.Restart(); }
                    }
                }
                if (new FileInfo(part).Length < bytes) throw new IOException("The download ended early.");
                checking();
                await using (var done = File.OpenRead(part))
                    if (!Convert.ToHexString(await SHA256.HashDataAsync(done, stop)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    {
                        done.Close();
                        File.Delete(part);
                        throw new StepFailed("The file arrived damaged, so I deleted it. Try again.");
                    }
                File.Move(part, to, true);
                return;
            }
            catch (Exception e) when (e is IOException or HttpRequestException && !stop.IsCancellationRequested)
            {
                if (tries >= 5) throw new StepFailed("The download stopped: " + e.Message + " Press Download again to continue where it ended.");
                await Task.Delay(TimeSpan.FromSeconds(2 << tries), stop);
            }
        }
    }

    /// Only files in the person's own model folder. What belongs to Bionic stays.
    public static void Remove(LocalModel m, string folder)
    {
        var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        if (!m.Ours || !Path.GetFullPath(m.File).StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new StepFailed("This model belongs to another app. Remove it there.");
        File.Delete(m.File);
        var place = Path.GetDirectoryName(m.File)!;
        if (!Directory.EnumerateFiles(place, "*.gguf").Any(f => !Path.GetFileName(f).Contains("mmproj", StringComparison.OrdinalIgnoreCase)))
            foreach (var f in Directory.GetFiles(place, "*mmproj*.gguf")) File.Delete(f);
        if (!Directory.EnumerateFileSystemEntries(place).Any()) Directory.Delete(place);
    }
}
