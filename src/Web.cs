using System.Text.RegularExpressions;

namespace Airhand;

/// A search that an address can do. Play means that a result has to be opened too.
sealed record WebSearch(string Site, string Url, string What, bool Play, string? Browser);

/// Searches on well-known sites go straight to the right address, instead of clicking through the page.
static partial class Web
{
    static readonly (string Name, string Words, string Url)[] Sites =
    [
        ("YouTube", "you ?tube", "https://www.youtube.com/results?search_query="), ("Google Maps", "google maps?|maps?", "https://www.google.com/maps/search/"), ("Google", "google", "https://www.google.com/search?q="),
        ("Wikipedia", "wikipedia|wiki", "https://en.wikipedia.org/w/index.php?search="), ("Amazon", "amazon", "https://www.amazon.in/s?k="), ("Flipkart", "flipkart", "https://www.flipkart.com/search?q="),
        ("LinkedIn", "linked ?in", "https://www.linkedin.com/search/results/all/?keywords="), ("GitHub", "git ?hub", "https://github.com/search?q="), ("Bing", "bing", "https://www.bing.com/search?q="), ("Spotify", "spotify", "https://open.spotify.com/search/"),
    ];
    static readonly string Names = string.Join('|', Sites.Select(s => s.Words));
    const string Start = @"^\W*(?:(?:please|can you|could you|okay|ok|hey|now)[,\s]+)*";
    const string In = @"(?:\s+(?:in|on|using|with)\s+(?:the\s+|a\s+|my\s+)?(?<browser>browser|chrome|edge|firefox))?";

    static readonly Regex[] Ways =
    [
        // "open YouTube in a browser and play the … video", "go to YouTube and search for …"
        new(Start + $@"(?:open|go to|launch|start|visit)\s+(?<site>{Names})(?:\.com)?{In}\s*(?:,|\band\b|\bthen\b)[\s,]*(?:then\s+)?(?<do>search(?:\s+for)?|find|look\s+(?:for|up)|play|watch|show(?:\s+me)?)\s+(?<what>.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline),
        // "search YouTube for …", "look on Amazon for …"
        new(Start + $@"(?<do>search|look|check)\s+(?:on\s+|in\s+)?(?<site>{Names}){In}\s+for\s+(?<what>.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline),
        // "play … on YouTube", "search for … on Google"
        new(Start + $@"(?<do>search(?:\s+for)?|find|look\s+(?:for|up)|play|watch)\s+(?<what>.+?)\s+(?:on|in|from|at)\s+(?<site>{Names})(?:\.com)?{In}\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline),
        new(Start + @"(?<do>google)\s+(?<what>(?!maps|drive|docs|sheets|chrome|calendar|photos|meet)\S.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline),
        new(Start + @"(?<do>search)\s+(?:the\s+)?(?:web|internet|online)\s+for\s+(?<what>.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline),
    ];

    public static WebSearch? Find(string request)
    {
        foreach (var way in Ways)
        {
            if (way.Match(request.Trim().TrimEnd('.', '!', '?')) is not { Success: true } m) continue;
            var what = m.Groups["what"].Value.Trim();
            // People go on talking about it: "the … video, which is new. I only saw half of it." Only the title helps the search.
            what = Regex.Split(what, @"(?<!\b(?:mr|mrs|ms|dr|st|vs|ft|feat|vol|no|ep))[.!?]\s+(?=\p{L})|\s*,?\s+(?:which|because|since|that)\s+(?:is|are|was|were|has|had|i|we|you|he|she|it|they)\b", RegexOptions.IgnoreCase)[0].Trim(' ', ',');
            // More than one thing to do needs somebody who can think.
            if (Regex.IsMatch(what, @"(,|\band\b|\bthen\b)\s*(then\s+)?(open|click|play|send|copy|tell|write|make|download|add|buy|go|save|summari[sz]e|compare|find|close|pause|like|subscribe|mail|email)\b", RegexOptions.IgnoreCase) || what.Length > 120) return null;
            bool play = m.Groups["do"].Value.ToLowerInvariant() is "play" or "watch";
            // "Play" opens something. A search for it has no use for "the" and "video for me".
            what = Regex.Replace(what, @"^(?:the|a|an|some|any|me)\s+|\s+(?:for me|please)$", "", RegexOptions.IgnoreCase);
            var site = m.Groups["site"].Success ? Sites.First(s => Regex.IsMatch(m.Groups["site"].Value, $"^(?:{s.Words})$", RegexOptions.IgnoreCase)) : Sites.First(s => s.Name == "Google");
            var query = play ? Regex.Replace(what, @"\s+videos?\b|\bvideos?\s+(?:of|about|on|called|by)\s+", " ", RegexOptions.IgnoreCase).Trim() : what;
            query = Regex.Replace(query, @"\s+", " ");
            if (query.Length < 2) return null;
            var browser = m.Groups["browser"].Value.ToLowerInvariant();
            return new(site.Name, site.Url + Uri.EscapeDataString(query), query, play, browser is "" or "browser" ? null : browser);
        }
        return null;
    }

    internal static List<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\p{N}]{2,}").Select(m => m.Value).Where(w => w is not ("the" or "and" or "of" or "by" or "in" or "on" or "to" or "for" or "video" or "song" or "latest" or "new" or "me")).ToList();

    /// Speech recognition writes names as they sound, so a word may differ by a letter or two.
    internal static bool Near(string a, string b)
    {
        if (a == b || a.Length > 3 && b.StartsWith(a) || b.Length > 3 && a.StartsWith(b)) return true;
        if (Math.Min(a.Length, b.Length) < 4) return false;
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length] <= Math.Max(a.Length, b.Length) / 4;
    }

    /// The result whose name fits best. Null if none really fits, so nobody gets a random video.
    public static Control? Best(ControlMap map, string what)
    {
        var want = Words(what);
        if (want.Count == 0) return null;
        return map.All.Where(c => c.Role == "link" && c.Name.Length > 5 && !Regex.IsMatch(c.Name, @"^(sponsored|ad\b|skip|search|sign in|filters?|go to channel)", RegexOptions.IgnoreCase))
            .Select(c => (Control: c, Fit: want.Count(w => Words(c.Name).Any(x => Near(w, x))) / (double)want.Count))
            .Where(x => x.Fit >= 0.6).OrderByDescending(x => x.Fit).ThenBy(x => x.Control.Box.Y).FirstOrDefault().Control;
    }
}
