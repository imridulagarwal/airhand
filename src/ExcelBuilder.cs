using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Airhand;

/// Writes straight into cells. Typing them would let Excel's autocomplete change the words.
sealed partial class ExcelBuilder : IBuilder
{
    [GeneratedRegex(@"^\$?([A-Z]{1,3})\$?(\d{1,7})(?::\$?([A-Z]{1,3})\$?(\d{1,7}))?\s*:\s*(.*)$")]
    private static partial Regex CellLine();
    [GeneratedRegex(@"^\$?[A-Z]{1,3}\$?\d{1,7}(:\$?[A-Z]{1,3}\$?\d{1,7})?$")]
    private static partial Regex Address();
    [GeneratedRegex(@"'((?:[^']|'')+)'!|\b([A-Za-z_][\w.]*)!")]
    private static partial Regex OtherSheet();
    // These fetch addresses, run programs or open other files. Text on the screen could trick the model into one.
    [GeneratedRegex(@"\b(WEBSERVICE|FILTERXML|HYPERLINK|IMAGE|RTD|CALL|REGISTER(\.ID)?|EXEC|PY|COPILOT|DDE)\s*\(|https?:|\\\\|\[[^\]]*\.xl\w*\]", RegexOptions.IgnoreCase)]
    private static partial Regex Reaches();
    [GeneratedRegex(@"^[-+]?[₹$€£]?\s?\d[\d,]*(\.\d+)?$|^[-+]?\.\d+$|^\([₹$€£]?\d[\d,]*(\.\d+)?\)$")]
    private static partial Regex Number();
    [GeneratedRegex(@"^-?\d+(\.\d+)?%$")]
    private static partial Regex Percent();

    /// What was in the cells before, to put back.
    sealed record Old(string Sheet, string Address, object? Formula);
    sealed record Undo(string Book, List<Old> Cells);
    static Undo? last;

    readonly CancellationToken stop;
    readonly dynamic app, book;
    dynamic sheet;
    readonly Undo undo;
    readonly List<Old> cells = [];
    readonly HashSet<string> written = [], made = [];
    /// Every sheet we met, for its spelling.
    readonly HashSet<string> names = [];
    readonly List<(string Sheet, string Address)> checks = [];
    readonly HashSet<string> touched = [];
    /// The one empty sheet that a new workbook starts with.
    bool spare;

    internal (object App, object File, string Ending) Parts => (app, book, ".xlsx");
    public string FileName => Do(() => (string)book.Name);
    public bool Follow { get; set; } = true;
    public string Doing { get; private set; } = "Building in Excel…";

    T Do<T>(Func<T> f) => Office.Patiently(f, stop);
    void Do(Action f) => Office.Patiently(f, stop);

    public ExcelBuilder(bool fresh, IntPtr window, CancellationToken stop)
    {
        this.stop = stop;
        var was = Native.GetForegroundWindow();
        Follow = !Office.PersonBusy();
        dynamic? front = Do(() => Office.SheetWindow(window));
        if (!fresh && front is not null)
        {
            app = front.Application;
            book = Do(() => (object)front.Parent);
        }
        else
        {
            app = front is not null ? front.Application : Office.Start("Excel.Application", "Excel", out _);
            Do(() => { app.Visible = true; app.UserControl = true; });
            dynamic? open = Do(() => (object?)app.ActiveWorkbook);
            // An empty new workbook that's already open is as good as another one.
            bool empty = open is not null && Do(() => (string)open.Path == "" && (int)open.Sheets.Count == 1 && Convert.ToDouble(Office.Call((object)app.WorksheetFunction, "CountA", (object)open.Sheets[1].Cells)) == 0);
            if (!fresh && !empty) throw new StepFailed("Excel isn't in front, so I don't know which workbook to use.");
            book = empty ? open! : Do(() => (object)app.Workbooks.Add());
            spare = Do(() => (int)book.Sheets.Count) == 1;
        }
        if (Do(() => (bool)book.ReadOnly) && !fresh) throw new StepFailed("This workbook is read-only.");
        sheet = Do(() => (object)book.ActiveSheet);
        undo = last = new(Do(() => (string)book.Name), cells);
        try { Office.Front(new IntPtr(Convert.ToInt64(Do(() => (object)app.Hwnd))), was); } catch (StepFailed) { }
        if (spare) { Prepare((object)sheet); made.Add(Name()); }
    }

    // Our own methods take Excel's objects as "object", and callers cast them. A dynamic argument makes .NET
    // keep the object for good, and then Excel stays in memory after its window is closed.
    void Prepare(object made) => Do(() =>
    {
        dynamic s = made;
        s.Columns[1].ColumnWidth = 32;
        s.Range["B:Z"].ColumnWidth = 11;
        try { if (Follow) { s.Activate(); app.ActiveWindow.DisplayGridlines = false; } } catch (Exception) { /* Only looks. */ }
    });

    public void Line(string line)
    {
        // Excel repaints after every change, which takes longer than the change itself.
        if (!still) { Do(() => { app.ScreenUpdating = false; }); still = true; }
        Run(line);
    }

    bool still;

    public void Paint()
    {
        if (!still) return;
        still = false;
        for (int i = 0; i < 30; i++)
            try { app.ScreenUpdating = true; return; }
            catch (Exception) { Thread.Sleep(100); /* A cell is being edited, or Excel has closed. */ }
    }

    void Run(string line)
    {
        if (line[0] == '@') { GoTo(line[1..].Trim().Trim('\'')); return; }
        if (line[0] == '~') { Look(line[1..]); return; }
        if (CellLine().Match(line) is { Success: true } m)
        {
            Write(int.Parse(m.Groups[2].Value), Column(m.Groups[1].Value), m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : null, m.Groups[3].Success ? Column(m.Groups[3].Value) : null, m.Groups[5].Value);
            return;
        }
        var i = line.IndexOf(':');
        var rest = i < 0 ? "" : line[(i + 1)..].Trim();
        switch (i < 0 ? "" : line[..i].Trim().ToLowerInvariant())
        {
            case "sheets": foreach (var name in rest.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) Sheet(name.Trim('\'')); break;
            case "check":
                foreach (var part in rest.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var at = part.LastIndexOf('!');
                    checks.Add((at < 0 ? Name() : part[..at].Trim('\''), At(part[(at + 1)..])));
                }
                break;
            case "chart": Chart(Office.Cells(rest)); break;
            default: throw new StepFailed("Unknown line. Use A1: value | value, @sheet, ~look A1:B1, check: or chart:");
        }
    }

    static string At(string s) => Address().IsMatch(s.Trim()) ? s.Trim() : throw new StepFailed($"\"{s}\" isn't a range such as B4:G8.");
    string? name;
    string Name() => name ??= Do(() => (string)sheet.Name);

    /// The sheet with this name, made if there is none.
    dynamic Sheet(string name)
    {
        name = Regex.Replace(name, @"[\\/?*\[\]:]", " ").Trim();
        names.Add(name);
        if (name.Length is 0 or > 31) throw new StepFailed("A sheet name has 1 to 31 characters.");
        foreach (dynamic s in Do(() => (object)book.Worksheets) as dynamic) if (string.Equals((string)s.Name, name, StringComparison.OrdinalIgnoreCase)) return s;
        dynamic n;
        if (spare) { n = sheet; spare = false; made.Remove(Name()); }
        else
        {
            n = Do(() => (object)Office.Call((object)book.Worksheets, "Add", Type.Missing, (object)book.Sheets[book.Sheets.Count])!);
            Prepare((object)n);
            // Adding a sheet also goes to it.
            if (Follow) Do(() => sheet.Activate());
        }
        Do(() => { n.Name = name; });
        this.name = null;
        made.Add(Do(() => (string)n.Name));
        return n;
    }

    void GoTo(string name)
    {
        sheet = Sheet(name);
        this.name = null;
        high = 0;
        spare = false;
        Doing = $"Building “{Name()}”…";
        if (Follow) Do(() => { sheet.Activate(); app.ActiveWindow.DisplayGridlines = app.ActiveWindow.DisplayGridlines && !made.Contains(name); });
    }

    object? Value(string s, string where)
    {
        if (s.Length == 0) return null;
        if (s[0] == '=')
        {
            if (Reaches().IsMatch(s)) throw new StepFailed("Formulas that reach outside the workbook aren't allowed.");
            // P&L!B5 needs quotes, and is easily forgotten.
            foreach (var x in names) if (Regex.IsMatch(x, @"\W")) s = Regex.Replace(s, @"(?<!['\w])" + Regex.Escape(x) + "!", "'" + x.Replace("'", "''") + "'!", RegexOptions.IgnoreCase);
            // A sheet that isn't there yet would open a “choose a file” window.
            foreach (Match m in OtherSheet().Matches(s)) Sheet(m.Groups[1].Success ? m.Groups[1].Value.Replace("''", "'") : m.Groups[2].Value);
            return s;
        }
        if (Number().IsMatch(s))
        {
            bool minus = s[0] is '-' or '(';
            return double.Parse(Regex.Replace(s, @"[^\d.]", ""), CultureInfo.InvariantCulture) * (minus ? -1 : 1);
        }
        if (Percent().IsMatch(s)) { percents = true; return s; }
        if (DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) { Do(() => { sheet.Range[where].NumberFormat = "dd-mmm-yyyy"; }); return day.ToOADate(); }
        // Excel would turn "Jan-25" into a date and "+ capex" into a formula.
        return !char.IsLetter(s[0]) || Regex.IsMatch(s, @"\d") && DateTime.TryParse(s, CultureInfo.InvariantCulture, out _) ? "'" + s : s;
    }

    /// The line has a value written as 8%.
    bool percents;

    void Write(int row, int col, int? row2, int? col2, string content)
    {
        percents = false;
        var parts = Office.Cells(content);
        while (parts.Count > 1 && parts[^1].Length == 0) parts.RemoveAt(parts.Count - 1);
        int width = col2 is int w ? w - col + 1 : parts.Count, height = row2 is int h ? h - row + 1 : 1;
        if (width < 1 || height < 1) throw new StepFailed("The range runs backwards.");
        // The last part fills what is left of the range.
        if (col2 is not null && (parts.Count == 1 || height == 1 && parts.Count < width))
        {
            int before = parts.Count - 1;
            var fill = Value(parts[^1], Area(row, col + before));
            if (before > 0) Cells(row, col, parts[..before]);
            Put(row, col + before, row + height - 1, col + width - 1, fill);
        }
        else Cells(row, col, parts);
        if (made.Contains(Name())) try { Do(() => Dress(row, height, Math.Max(col + width, col + parts.Count) - 1)); } catch (StepFailed) { /* Only looks. */ }
    }

    // Places are written as addresses, which takes fewer calls than asking Excel for each corner.
    static string Area(int row, int col, int? row2 = null, int? col2 = null) =>
        Letters(col) + row + ((row2 ?? row) == row && (col2 ?? col) == col ? "" : ":" + Letters(col2 ?? col) + (row2 ?? row));

    static int Column(string letters) => letters.Aggregate(0, (n, c) => n * 26 + c - 'A' + 1);

    void Cells(int row, int col, List<string> parts)
    {
        // Neighbours go in together. An empty part leaves its cell alone.
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Length == 0) continue;
            int j = i;
            while (j < parts.Count && parts[j].Length > 0) j++;
            var values = new object?[1, j - i];
            for (int k = i; k < j; k++) values[0, k - i] = Value(parts[k], Area(row, col + k));
            Put(row, col + i, row, col + j - 1, j - i == 1 ? values[0, 0] : values);
            i = j;
        }
    }

    /// What we wrote in new sheets, so it needn't be read back.
    readonly Dictionary<(string Sheet, int Row, int Col), string> texts = [];
    int top = 1, high;

    void Put(int row, int col, int row2, int col2, object? value)
    {
        if (value is null) return;
        var where = Area(row, col, row2, col2);
        var name = Name();
        bool ours = made.Contains(name);
        dynamic range = Do(() => (object)sheet.Range[where]);
        cells.Add(new(name, where, ours ? "" : Do(() => (object?)range.Formula)));
        try { Do(() => { range.Formula2 = value; }); }
        catch (StepFailed) { throw new StepFailed($"Excel didn't accept the formula in {where}."); }
        if (ours)
            for (int r = row; r <= row2; r++)
                for (int c = col; c <= col2; c++) texts[(name, r, c)] = Convert.ToString(value is object?[,] many ? many[r - row, c - col] : value, CultureInfo.InvariantCulture) ?? "";
        written.Add(name + "!" + where);
        touched.Add(name);
        spare = false;
        if (!Follow) return;
        try
        {
            range.Select();
            if (high == 0) { dynamic seen = app.ActiveWindow.VisibleRange; top = seen.Row; high = seen.Rows.Count; }
            if (row > top + high - 4 || row < top) app.ActiveWindow.ScrollRow = top = Math.Max(1, row - 12);
        }
        catch (Exception) { /* They may be looking at another sheet. */ }
    }

    [GeneratedRegex(@"^(19|20)\d\d(\s?[-/]\s?\d{2,4})?\s?[AEFBP]?$|^(FY|CY|Q[1-4]|H[12]|Year|Month|Week|Day)\s*'?\d{0,4}(\s?[-/]\s?\d{2,4})?\s?[AEFBP]?$|^\d{2}[AEFBP]$|^(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*[- ]?'?\d{0,4}$", RegexOptions.IgnoreCase)]
    private static partial Regex Period();
    [GeneratedRegex(@"\w / \w|growth|margin|\brate\b|%|yield|payout|\bROE\b|\bROCE\b|\bIRR\b|percent|share of", RegexOptions.IgnoreCase)]
    private static partial Regex Share();
    [GeneratedRegex(@"^(total|gross profit|ebitda|ebit|ebt|pbt|pat|net (income|profit|change|cash)|profit|closing|ending|operating cash|cash (flow )?from|cash used|free cash|investing cash|financing cash)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Sum();

    readonly HashSet<(string Sheet, int Row)> tenths = [];
    readonly HashSet<string> large = [];

    /// Gives a new row the look that such a row has in a good model: typed numbers blue, totals bold, shares in %.
    void Dress(int row, int rows, int last)
    {
        if (rows > 60) return;
        var name = Name();
        object Place(int r, int c, int? c2 = null) => sheet.Range[Area(r, c, r, c2)];
        for (int r = row; r < row + rows; r++)
        {
            int line = r;
            string Text(int c) => texts.GetValueOrDefault((name, line, c), "").TrimStart('\'');
            var label = Text(1);
            var rest = Enumerable.Range(2, Math.Max(1, last - 1)).Where(c => Text(c).Length > 0).ToList();
            if (rest.Count == 0)
            {
                if (label.Length > 0) Style(Place(r, 1), r == 1 ? "title" : label.Length >= 45 || Regex.IsMatch(label, "illustrative|^note|^source", RegexOptions.IgnoreCase) ? "note" : "bold");
                continue;
            }
            bool Typed(int c) => double.TryParse(Text(c), NumberStyles.Float, CultureInfo.InvariantCulture, out _) || Percent().IsMatch(Text(c));
            if (r == 1 && !rest.Any(Typed)) { Style(Place(1, 1), "title"); Style(Place(1, 2, rest[^1]), "note"); continue; }
            if (rest.Count > 1 && rest.All(c => Period().IsMatch(Text(c))) || r is 3 or 4 && rest.All(c => char.IsLetter(Text(c)[0]))) { Style(Place(r, 1, rest[^1]), "head"); continue; }
            object values = Place(r, rest[0], rest[^1]);
            object? v = ((dynamic)values).Value2;
            double most = (v is object[,] many ? many.Cast<object?>() : [v]).OfType<double>().Select(Math.Abs).DefaultIfEmpty(0).Max();
            if (percents || Share().IsMatch(label) && most is > 0 and <= 3) Style(values, "pct");
            else if (label.Contains("days", StringComparison.OrdinalIgnoreCase) || most >= 1000) Style(values, "num");
            else { Style(values, "num1"); tenths.Add((name, r)); }
            if (most >= 1000) large.Add(name);
            var typed = string.Join(",", rest.Where(Typed).Select(c => Area(line, c)));
            if (typed.Length is > 0 and < 250) sheet.Range[typed].Font.Color = 0xFF0000;
            if (Sum().IsMatch(label) && !Share().IsMatch(label)) Style(Place(r, 1, rest[^1]), "total");
        }
    }

    void Look(string s)
    {
        var words = Regex.Split(s.Trim(), @"[\s,]+").Where(x => x.Length > 0).ToList();
        var looks = words.TakeWhile(w => !Address().IsMatch(w)).ToList();
        var ranges = words.Skip(looks.Count).Select(At).ToList();
        if (looks.Count == 0 || ranges.Count == 0) throw new StepFailed("Write it as ~head A3:G3");
        foreach (var at in ranges)
        {
            dynamic r = Do(() => (object)sheet.Range[at]);
            foreach (var look in looks) Do(() => Style((object)r, look.ToLowerInvariant()));
        }
    }

    const string Whole = "#,##0_);(#,##0);\"-\"_)";

    static void Style(object range, string look)
    {
        dynamic r = range;
        switch (look)
        {
            case "bold": r.Font.Bold = true; break;
            case "title": r.Font.Bold = true; r.Font.Size = 14; r.Font.Color = 0x5B2E12; break;
            case "head": r.Font.Bold = true; r.Font.Color = 0xFFFFFF; r.Interior.Color = 0x5B2E12; r.NumberFormat = "General"; if ((int)r.Columns.Count > 1) r.Offset[0, 1].Resize[r.Rows.Count, r.Columns.Count - 1].HorizontalAlignment = -4152; break;
            case "section": r.Font.Bold = true; r.Interior.Color = 0xF7EBDD; break;
            case "total": r.Font.Bold = true; r.Borders[8].LineStyle = 1; break;
            case "input": r.Font.Color = 0xFF0000; break; // blue: colours are BGR
            case "note": r.Font.Italic = true; r.Font.Color = 0x7F7F7F; break;
            case "pct": r.NumberFormat = "0.0%"; break;
            case "num": r.NumberFormat = Whole; break;
            case "num1": r.NumberFormat = "#,##0.0_);(#,##0.0);\"-\"_)"; break;
            case "date": r.NumberFormat = "dd-mmm-yyyy"; break;
            case "status": r.Validation.Delete(); r.Validation.Add(3, 1, 1, "Not started,In progress,Done"); break;
            case "table": dynamic list = Office.Call((object)r.Worksheet.ListObjects, "Add", 1, (object)r, Type.Missing, 1)!; list.TableStyle = "TableStyleMedium2"; break;
            case "left": r.HorizontalAlignment = -4131; break;
            // A new column or row looks like its neighbour, whatever style the person uses.
            case "likeleft": case "likeabove":
                dynamic from = look == "likeleft" ? r.Offset[0, -1] : r.Offset[-1, 0];
                if (look == "likeabove") { r.NumberFormat = from.NumberFormat; break; }
                r.Font.Bold = from.Font.Bold; r.Font.Color = from.Font.Color; r.HorizontalAlignment = from.HorizontalAlignment;
                if ((int)from.Interior.ColorIndex != -4142) r.Interior.Color = from.Interior.Color;
                break;
            case "times": r.NumberFormat = "0.0\"x\""; break;
            default: throw new StepFailed($"Unknown look \"{look}\".");
        }
    }

    void Chart(List<string> p)
    {
        if (p.Count != 4) throw new StepFailed("Write it as chart: column | Title | A3:G4 | I3");
        int kind = p[0].ToLowerInvariant() switch { "column" => 51, "bar" => 57, "line" => 4, "pie" => 5, _ => throw new StepFailed("A chart is column, bar, line or pie.") };
        var data = string.Join(",", p[2].Split(',').Select(At));
        var at = At(p[3]);
        Do(() =>
        {
            dynamic place = sheet.Range[at];
            dynamic chart = sheet.ChartObjects().Add((double)place.Left, (double)place.Top, 430.0, 240.0).Chart;
            chart.ChartType = kind;
            Office.Call((object)chart, "SetSourceData", (object)sheet.Range[data], kind == 5 ? 2 : 1 /* each row is a series, but a pie has its parts below each other */);
            chart.HasTitle = true;
            chart.ChartTitle.Text = p[1];
        });
    }

    public void Finish()
    {
        foreach (var name in touched)
            Do(() =>
            {
                dynamic s = book.Worksheets[name];
                if (!made.Contains(name)) return; // their own column widths stay
                // One sheet, one precision.
                if (large.Contains(name)) foreach (var x in tenths) if (x.Sheet == name) s.Range[$"B{x.Row}:Z{x.Row}"].NumberFormat = Whole;
                dynamic used = s.UsedRange;
                used.Columns.AutoFit();
                for (int c = 1; c <= Math.Min(30, (int)used.Columns.Count); c++)
                {
                    double w = used.Columns[c].ColumnWidth;
                    if (c == 1) used.Columns[c].ColumnWidth = Math.Clamp(w, 14, 42); else used.Columns[c].ColumnWidth = Math.Clamp(w + 1, 10, 24);
                }
            });
        if (Follow && made.Count > 0) try { dynamic s = book.Worksheets[touched.First()]; s.Activate(); app.ActiveWindow.ScrollRow = 1; s.Range["A1"].Select(); } catch (Exception) { }
    }

    static readonly Dictionary<int, string> Errors = new() { [2000] = "#NULL!", [2007] = "#DIV/0!", [2015] = "#VALUE!", [2023] = "#REF!", [2029] = "#NAME?", [2036] = "#NUM!", [2042] = "#N/A", [2045] = "#SPILL!" };

    public List<string> Check()
    {
        var bad = new List<string>();
        IEnumerable<(string At, object? Value, string Formula)> Each(string name, string at)
        {
            dynamic r = Do(() => (object)book.Worksheets[name].Range[at]);
            object? v = Do(() => (object?)r.Value2), f = Do(() => (object?)r.Formula);
            int row = r.Row, col = r.Column;
            if (v is not object[,] many) { yield return (Letters(col) + row, v, f as string ?? ""); yield break; }
            for (int i = 1; i <= many.GetLength(0); i++)
                for (int j = 1; j <= many.GetLength(1); j++) yield return (Letters(col + j - 1) + (row + i - 1), many[i, j], ((object[,])f!)[i, j] as string ?? "");
        }
        int more = 0;
        foreach (var w in written)
        {
            var cut = w.LastIndexOf('!');
            foreach (var (at, v, f) in Each(w[..cut], w[(cut + 1)..]))
                if (v is int code && Errors.TryGetValue(code & 0xFFFF, out var error)) { if (bad.Count < 8) bad.Add($"{w[..cut]}!{at} shows {error}: {f}"); else more++; }
        }
        if (more > 0) bad.Add($"{more} more cells show errors, probably because of these.");
        foreach (var (name, at) in checks)
        {
            try
            {
                var off = Each(name, at).Where(c => c.Value is double d && Math.Abs(d) > 0.01).Take(8).ToList();
                if (off.Count > 0) bad.Add($"The check in {name} isn't 0: " + string.Join(", ", off.Select(c => $"{c.At} is {(double)c.Value!:0.##}")) + ".");
            }
            catch (StepFailed) { bad.Add($"The check {name}!{at} couldn't be read."); }
        }
        bool balances = false;
        if (bad.Count == 0) try { balances = Balance(bad); } catch (StepFailed) { }
        Checked = bad.Count > 0 ? "" : checks.Count > 0 || balances ? "I checked: no formula errors" + (balances ? ", and the balance sheet balances." : ", and the check rows are 0.") : "I checked: no formula errors.";
        written.Clear();
        return bad;
    }

    /// Our own look at the statements, because a check row can be made to show 0. True if there is a balance sheet and it holds.
    bool Balance(List<string> bad)
    {
        // Every labelled row with its numbers, by column.
        var rows = new List<(string Sheet, int Row, string Label, Dictionary<int, double> Values)>();
        foreach (var name in made)
        {
            object? v = Do(() => (object?)book.Worksheets[name].Range["A1:P150"].Value2);
            if (v is not object[,] a) continue;
            for (int r = 1; r <= 150; r++)
                if (a[r, 1] is string label) rows.Add((name, r, label.Trim(), Enumerable.Range(2, 15).Where(c => a[r, c] is double).ToDictionary(c => c, c => (double)a[r, c]!)));
        }
        (string Sheet, int Row, string Label, Dictionary<int, double> Values)? Find(string pattern, string? where = null)
        {
            foreach (var x in rows) if ((where is null || x.Sheet == where) && x.Values.Count > 1 && Regex.IsMatch(x.Label, pattern, RegexOptions.IgnoreCase)) return x;
            return null;
        }
        if (Find(@"^total assets\b") is not { } assets || Find(@"^total .*(liabilit.*equity|equity.*liabilit)", assets.Sheet) is not { } other) return false;
        double close = assets.Values.Values.Select(Math.Abs).DefaultIfEmpty(1).Max() * 1e-6 + 0.01;
        var off = assets.Values.Where(x => other.Values.TryGetValue(x.Key, out var y) && Math.Abs(x.Value - y) > close).ToList();
        if (off.Count > 0) { bad.Add($"{assets.Sheet}: total assets (row {assets.Row}) and row {other.Row} differ in " + string.Join(", ", off.Select(x => $"{Letters(x.Key)} by {x.Value - other.Values[x.Key]:0.##}")) + "."); return false; }
        // Equity that follows from the other side always balances, and is wrong.
        if (Find(@"^(total |closing |shareholders.? |owners.? )?(equity|net worth)$", assets.Sheet) is { } equity && Find(@"^(PAT|net (income|profit)|profit after tax)\b(?!.*(margin|%))") is { } profit
            && !rows.Any(x => Regex.IsMatch(x.Label, "issu|buy-?back|share capital|equity raised|infusion", RegexOptions.IgnoreCase)))
        {
            // Any row about dividends may be the one that counts. A single value holds for every year.
            var paid = rows.Where(x => x.Values.Count > 0 && Regex.IsMatch(x.Label, "dividend", RegexOptions.IgnoreCase)).ToList();
            bool Follows(int c)
            {
                double kept = profit.Values[c] - (equity.Values[c] - equity.Values[c - 1]);
                if (paid.Count == 0) return Math.Abs(kept) <= close;
                return paid.Any(p => (p.Values.Count == 1 ? p.Values.Values.First() : p.Values.GetValueOrDefault(c)) is var v
                    && (Math.Abs(kept - Math.Abs(v)) <= close || Share().IsMatch(p.Label) && Math.Abs(kept - Math.Max(0, profit.Values[c]) * v) <= close));
            }
            var wrong = equity.Values.Keys.Where(c => equity.Values.ContainsKey(c - 1) && profit.Values.ContainsKey(c) && !Follows(c)).ToList();
            if (wrong.Count > 0) { bad.Add($"{equity.Sheet} row {equity.Row}: equity doesn't move by PAT less dividends in {string.Join(", ", wrong.Select(Letters))}, so it is a balancing figure or a flow is missing. Fix the links in cash flow, fixed assets and equity."); return false; }
        }
        return true;
    }

    /// What was checked, for the person.
    public string Checked { get; private set; } = "";

    static string Letters(int n) { var s = ""; for (; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s; return s; }

    /// Puts back what the last build changed in the workbook in front. Null if there is nothing to undo there. Excel's own undo doesn't cover this.
    public static string? UndoLast(IntPtr window)
    {
        if (last is not { Cells.Count: > 0 } u) return null;
        try
        {
            dynamic? w = Office.SheetWindow(window);
            if (w is null || (string)w.Parent.Name != u.Book) return null;
            foreach (var c in Enumerable.Reverse(u.Cells))
                Office.Patiently(() => { w!.Parent.Worksheets[c.Sheet].Range[c.Address].Formula = c.Formula; }, CancellationToken.None);
            last = null;
            return "Put the cells back as they were. New sheets and colours stay.";
        }
        catch (StepFailed) { return "I couldn't put everything back."; }
        finally { Office.Release(); }
    }

    /// What the person sees in the workbook in front, in the same words that a build uses. Exact, and far shorter than another picture.
    public static async Task<string> DescribeAsync(IntPtr window)
    {
        if (Native.ClassOf(window) != "XLMAIN") return "";
        var work = Task.Run(() => { try { return Describe(window); } catch (Exception) { return ""; } finally { Office.Release(); } });
        return await Task.WhenAny(work, Task.Delay(1500)) == work ? await work : "";
    }

    /// The table around the selected cell, or else the first one on the sheet. Read from Excel, so it is exact even when only a part is on the screen.
    public static async Task<SheetTable?> TableAsync(IntPtr window)
    {
        if (Native.ClassOf(window) != "XLMAIN") return null;
        var work = Task.Run(() => { try { return FindTable(window); } catch (Exception) { return null; } finally { Office.Release(); } });
        return await Task.WhenAny(work, Task.Delay(3000)) == work ? await work : null;
    }

    static SheetTable? FindTable(IntPtr window)
    {
        dynamic? w = Office.SheetWindow(window);
        if (w is null) return null;
        dynamic now = w.ActiveSheet;
        dynamic near = w.RangeSelection.Cells[1, 1].CurrentRegion;
        if ((int)near.Rows.Count < 2 || (int)near.Columns.Count < 2)
        {
            dynamic used = now.UsedRange;
            if ((int)used.Rows.Count < 2 || (int)used.Columns.Count < 2) return null;
            var all = (object?[,])used.Resize[Math.Min(200, (int)used.Rows.Count), Math.Min(60, (int)used.Columns.Count)].Value2;
            near = null!;
            for (int i = 1; i <= all.GetLength(0) && near is null; i++)
                for (int j = 1; j < all.GetLength(1); j++)
                    if (all[i, j] is not null && all[i, j + 1] is not null) { near = used.Cells[i, j].CurrentRegion; break; }
            if (near is null) return null;
        }
        int rows = near.Rows.Count, cols = near.Columns.Count, top = near.Row, left = near.Column;
        if (cols > 60 || rows < 2 || cols < 2) return null;
        var v = (object?[,])near.Resize[Math.Min(rows, 5000), cols].Value2;
        // A title right above the headings has only one cell.
        int head = 1;
        while (head < v.GetLength(0) && Enumerable.Range(1, cols).Count(c => v[head, c] is not null) < 2) head++;
        if (head >= v.GetLength(0)) return null;
        var heads = Enumerable.Range(1, cols).Select(c => Convert.ToString(v[head, c], CultureInfo.InvariantCulture) ?? "").ToArray();
        var numbers = new bool[cols];
        for (int c = 1; c <= cols; c++)
        {
            var filled = Enumerable.Range(head + 1, v.GetLength(0) - head).Select(i => v[i, c]).Where(x => x is not null).ToList();
            string format = Convert.ToString((object?)near.Cells[head + 1, c].NumberFormat, CultureInfo.InvariantCulture) ?? "";
            numbers[c - 1] = filled.Count > 0 && filled.All(x => x is double) && !format.Contains('%') && !Regex.IsMatch(format, "[dy]", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(heads[c - 1], @"%|per ?cent|\brate\b|margin|growth|\bdate\b|^year$|\bid\b|\bno\.?$|phone|mobile|\bpin\b|\bcode\b", RegexOptions.IgnoreCase);
        }
        bool total = Regex.IsMatch(Convert.ToString((object?)near.Cells[rows, 1].Value2, CultureInfo.InvariantCulture) ?? "", @"^\s*(grand |sub)?total", RegexOptions.IgnoreCase);
        return new(top + head - 1, top + rows - 1, left, left + cols - 1, heads, numbers, total);
    }

    static string Describe(IntPtr window)
    {
        dynamic? w = Office.SheetWindow(window);
        if (w is null) return "";
        var s = new StringBuilder("Sheets: ");
        foreach (dynamic x in w.Parent.Worksheets) s.Append((string)x.Name).Append(", ");
        s.Length -= 2;
        dynamic now = w.ActiveSheet;
        s.Append($". In front: {(string)now.Name}. Used: {(string)now.UsedRange.Address[false, false]}. Selected: {(string)w.RangeSelection.Address[false, false]}.\n");
        dynamic? seen = Office.Call((object)w.Application, "Intersect", (object)w.VisibleRange, (object)now.UsedRange);
        if (seen is null) return s.ToString();
        int row = seen.Row, col = seen.Column, rows = Math.Min(60, (int)seen.Rows.Count), cols = Math.Min(20, (int)seen.Columns.Count);
        if (rows * cols < 2) return s.ToString();
        dynamic part = seen.Resize[rows, cols];
        var a1 = (object[,])part.Formula;
        var same = (object[,])part.FormulaR1C1;
        s.Append("Visible cells:\n");
        for (int i = 1; i <= rows && s.Length < 5000; i++)
            for (int j = 1; j <= cols; j++)
            {
                string Text(object[,] from, int c) => c > cols ? "" : Convert.ToString(from[i, c], CultureInfo.InvariantCulture) ?? "";
                if (Text(a1, j).Length == 0) continue;
                int k = j;
                if (Text(a1, j).StartsWith('=')) while (Text(same, k + 1) == Text(same, j)) k++;
                s.Append(Letters(col + j - 1)).Append(row + i - 1);
                if (k > j) { s.Append(':').Append(Letters(col + k - 1)).Append(row + i - 1).Append(": ").Append(Text(a1, j)); j = k; }
                else
                {
                    s.Append(": ").Append(Text(a1, j));
                    while (Text(a1, j + 1).Length > 0 && !Text(a1, j + 1).StartsWith('=')) s.Append(" | ").Append(Text(a1, ++j));
                }
                s.Append('\n');
            }
        return s.ToString();
    }
}

/// Where a table is. All numbers are Excel's own row and column numbers.
public sealed record SheetTable(int Head, int Last, int Left, int Right, string[] Heads, bool[] Numbers, bool HasTotal);
