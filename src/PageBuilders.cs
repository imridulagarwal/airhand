using System.Text.RegularExpressions;

namespace Airhand;

/// Writes headings, paragraphs, lists and tables into Word. One Ctrl+Z takes it all back.
sealed class WordBuilder : IBuilder
{
    readonly CancellationToken stop;
    readonly dynamic app, doc, at;
    dynamic? table;

    internal (object App, object File, string Ending) Parts => (app, doc, ".docx");
    public string FileName => Office.Patiently(() => (string)doc.Name, stop);
    public bool Follow { get; set; } = true;
    public string Doing => "Writing in Word…";

    void Do(Action f) => Office.Patiently(f, stop);

    public WordBuilder(bool fresh, CancellationToken stop)
    {
        this.stop = stop;
        var was = Native.GetForegroundWindow();
        app = Office.Start("Word.Application", "Word", out bool started);
        Do(() => app.Visible = true);
        if (!fresh && (started || Office.Patiently(() => (int)app.Documents.Count, stop) == 0)) throw new StepFailed("No Word document is open.");
        doc = Office.Patiently(() => (object)(fresh ? app.Documents.Add() : app.ActiveDocument), stop);
        at = Office.Patiently(() => (object)doc.ActiveWindow.Selection, stop);
        Do(() => { at.Collapse(0); app.UndoRecord.StartCustomRecord(Product.Name); });
        // Text in the middle of a paragraph would take its style along.
        Do(() => { if (!fresh && (int)at.Start > (int)at.Paragraphs[1].Range.Start) at.TypeParagraph(); });
        try { Office.Front(new IntPtr(Convert.ToInt64((object)doc.ActiveWindow.Hwnd)), was); } catch (Exception) { /* Only looks. */ }
    }

    public void Line(string line)
    {
        if (line[0] == '|') { Row(line); return; }
        if (table is not null) Leave();
        var (style, text) =
            line.StartsWith("title:", StringComparison.OrdinalIgnoreCase) ? (-63, line[6..]) :
            line.StartsWith("### ") ? (-4, line[4..]) : line.StartsWith("## ") ? (-3, line[3..]) : line.StartsWith("# ") ? (-2, line[2..]) :
            Regex.IsMatch(line, @"^[-*•] ") ? (-49, line[2..]) :
            Regex.Match(line, @"^\d+[.)] ") is { Success: true } n ? (-50, line[n.Length..]) : (-1, line);
        Do(() => at.Style = style);
        // **Bold** words.
        var parts = text.Trim().Split("**");
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0) continue;
            int bold = i % 2;
            if (parts.Length > 1) Do(() => at.Font.Bold = bold);
            var piece = parts[i];
            Do(() => at.TypeText(piece));
        }
        Do(() => at.TypeParagraph());
        Do(() => at.Style = -1);
    }

    void Row(string line)
    {
        var cells = Office.Cells(line.Trim().Trim('|'));
        if (cells.All(c => Regex.IsMatch(c, @"^:?-{2,}:?$"))) return;
        if (table is null)
        {
            Do(() => at.Style = -1);
            table = Office.Patiently(() => Office.Call((object)doc.Tables, "Add", (object)at.Range, 1, Math.Min(cells.Count, 20))!, stop);
            Do(() => { try { table.Style = "Grid Table 4 - Accent 1"; } catch (Exception) { table.Borders.Enable = 1; } });
        }
        else Do(() => table!.Rows.Add());
        int row = Office.Patiently(() => (int)table!.Rows.Count, stop), columns = Office.Patiently(() => (int)table!.Columns.Count, stop);
        for (int i = 0; i < Math.Min(cells.Count, columns); i++) { int c = i; Do(() => table!.Cell(row, c + 1)!.Range!.Text = cells[c].Replace("**", "")); }
    }

    void Leave()
    {
        Do(() => { int end = table!.Range.End; at.SetRange(end, end); });
        table = null;
        Do(() => at.TypeParagraph());
    }

    public void Paint() { }
    public List<string> Check() => [];
    public void Finish() { if (table is not null) Leave(); Do(() => app.UndoRecord.EndCustomRecord()); }
}

/// Makes slides with a title and bullets or a table.
sealed class SlidesBuilder : IBuilder
{
    readonly CancellationToken stop;
    readonly dynamic app, deck;
    dynamic? slide, table;
    int bullets;

    internal (object App, object File, string Ending) Parts => (app, deck, ".pptx");
    public string FileName => Office.Patiently(() => (string)deck.Name, stop);
    public bool Follow { get; set; } = true;
    public string Doing { get; private set; } = "Making slides…";

    void Do(Action f) => Office.Patiently(f, stop);

    public SlidesBuilder(bool fresh, CancellationToken stop)
    {
        this.stop = stop;
        var was = Native.GetForegroundWindow();
        app = Office.Start("PowerPoint.Application", "PowerPoint", out _);
        Do(() => app.Visible = -1);
        if (!fresh && Office.Patiently(() => (int)app.Presentations.Count, stop) == 0) throw new StepFailed("No presentation is open.");
        deck = Office.Patiently(() => (object)(fresh ? app.Presentations.Add() : app.ActivePresentation), stop);
        if (fresh) Do(() => { dynamic f = deck.SlideMaster.Shapes.Title.TextFrame.TextRange.Font; f.Bold = -1; f.Color.RGB = 0x5B2E12; });
        if (!Office.PersonBusy()) Do(() => app.Activate()); else if (Native.GetForegroundWindow() != was) Native.SetForegroundWindow(was);
    }

    void Add(int layout, string title)
    {
        table = null;
        bullets = 0;
        Do(() =>
        {
            int n = (int)deck.Slides.Count + 1;
            slide = Office.Call((object)deck.Slides, "AddSlide", n, (object)deck.SlideMaster.CustomLayouts[layout])!;
            if (Follow) try { deck.Windows[1].View.GotoSlide(n); } catch (Exception) { /* Only looks. */ }
        });
        Do(() => slide!.Shapes[1].TextFrame.TextRange.Text = title);
        Doing = $"Making “{title}”…";
    }

    public void Line(string line)
    {
        var i = line.IndexOf(':');
        var word = i < 0 ? "" : line[..i].Trim().ToLowerInvariant();
        var text = line[(i + 1)..].Trim().Replace("**", "");
        if (word == "title")
        {
            var p = Office.Cells(text);
            Add(1, p[0]);
            if (p.Count > 1) Do(() => slide!.Shapes[2].TextFrame.TextRange.Text = p[1]);
            else Do(() => slide!.Shapes[2].Delete());
            return;
        }
        if (word == "slide") { Add(2, text); return; }
        if (slide is null) throw new StepFailed("Start with title: or slide:");
        if (word == "notes") { Do(() => slide!.NotesPage.Shapes.Placeholders[2].TextFrame.TextRange.Text = text); return; }
        if (line[0] == '|') { Row(line); return; }
        var m = Regex.Match(line, @"^(-{1,2}|[*•]) (.+)$");
        if (!m.Success) throw new StepFailed("Unknown line. Use title:, slide:, - bullet, -- smaller bullet, | table | row | or notes:");
        int level = m.Groups[1].Value == "--" ? 2 : 1;
        var bullet = m.Groups[2].Value.Replace("**", "");
        if (table is not null) throw new StepFailed("This slide has a table. Put bullets on another slide.");
        Do(() =>
        {
            dynamic body = slide!.Shapes[2].TextFrame.TextRange;
            if (bullets == 0) body.Text = bullet; else body.InsertAfter("\r" + bullet);
            body.Paragraphs(bullets + 1).IndentLevel = level;
        });
        bullets++;
    }

    void Row(string line)
    {
        var cells = Office.Cells(line.Trim().Trim('|'));
        if (cells.All(c => Regex.IsMatch(c, @"^:?-{2,}:?$"))) return;
        if (bullets > 0) throw new StepFailed("This slide has bullets. Put the table on another slide.");
        if (table is null)
            Do(() =>
            {
                slide!.Shapes[2].Delete();
                double wide = deck.PageSetup.SlideWidth;
                table = slide!.Shapes.AddTable(1, Math.Min(cells.Count, 12), wide * 0.07, 130.0, wide * 0.86, 30.0).Table;
            });
        else Do(() => table!.Rows.Add());
        int row = Office.Patiently(() => (int)table!.Rows.Count, stop), columns = Office.Patiently(() => (int)table!.Columns.Count, stop);
        for (int i = 0; i < Math.Min(cells.Count, columns); i++)
        {
            int c = i;
            Do(() => { dynamic t = table!.Cell(row, c + 1).Shape.TextFrame.TextRange; t.Text = cells[c].Replace("**", ""); t.Font.Size = 16; });
        }
    }

    public void Paint() { }
    public List<string> Check() => [];
    public void Finish() { }
}
