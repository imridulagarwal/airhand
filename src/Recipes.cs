using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Airhand;

/// Workbooks that are always linked correctly. The model only says what the request asks for. The result is the same lines that ChatGPT writes in a build.
static partial class Recipes
{
    static string N(double v) => Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
    static string Col(int n) { var s = ""; for (; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s; return s; }
    static string Clean(string s) => s.ReplaceLineEndings(" ").Replace("|", "/").Trim();

    [GeneratedRegex(@"(\d[\d,]*(?:\.\d+)?)\s*(crores?|cr|lakhs?|lacs?|lac|million|mn|m|billion|bn|b|thousand|k)?(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex Amount();

    /// "250 crore" is 250 in crore. Null if there is no number.
    public static (double Value, string Unit)? Sum(string? s)
    {
        if (s is null || Amount().Match(s) is not { Success: true } m || !double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        var unit = m.Groups[2].Value.ToLowerInvariant() switch { "" => "", "crore" or "crores" or "cr" => "crore", "million" or "mn" or "m" => "million", "billion" or "bn" or "b" => "billion", "thousand" or "k" => "thousand", _ => "lakh" };
        return (v, unit);
    }

    static double Times(string unit) => unit switch { "crore" => 1e7, "lakh" => 1e5, "million" => 1e6, "billion" => 1e9, "thousand" => 1e3, _ => 1 };
    public static double? Percent(string? s) => Sum(s) is { Value: > 0 and < 200 } n ? n.Value : null;
    public static int? Whole(string? s) => Sum(s) is { Value: >= 1 and < 100 } n ? (int)n.Value : null;

    /// The model sometimes drops the unit or mixes up two numbers. What stands next to the word in the request wins.
    static string? Said(string request, string pattern) => Regex.Match(request, pattern, RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;
    const string Figure = @"((?:rs\.?|inr|usd|₹|\$|€|£)?\s*\d[\d,]*(?:\.\d+)?\s*(?:crores?|cr|lakhs?|lacs?|million|mn|billion|bn|thousand|k)?)(?![\w.]\d|\w)(?!\s*(?:%|per ?cent|years?|yrs?|months?|people|slides?))";
    /// An amount that stands on its own: with a unit, a currency, or at least five digits.
    static string? Alone(string request) => Regex.Match(request, @"(?:rs\.?|inr|usd|₹|\$|€|£)\s*\d[\d,]*(?:\.\d+)?(?:\s*(?:crores?|cr|lakhs?|lacs?|million|mn|billion|bn|thousand|k)\b)?|\b\d[\d,]*(?:\.\d+)?\s*(?:crores?|cr|lakhs?|lacs?|million|mn|billion|bn|thousand|k)\b|\b\d[\d,]{4,}\b", RegexOptions.IgnoreCase) is { Success: true } m ? m.Value : null;
    const string Rate = @"(\d+(?:\.\d+)?)\s*(?:%|per ?cent)";

    static string Money(string request) => Regex.IsMatch(request, @"\$|\busd\b|dollar", RegexOptions.IgnoreCase) ? "$" : Regex.IsMatch(request, @"€|\beur", RegexOptions.IgnoreCase) ? "€" : Regex.IsMatch(request, @"£|\bgbp|pounds?", RegexOptions.IgnoreCase) ? "£" : "₹";

    /// Rupees are grouped in lakhs and crores.
    static string Say(string money, double v) => money + v.ToString("#,0.##", CultureInfo.GetCultureInfo(money == "₹" ? "en-IN" : "en-US"));

    /// Common changes to an open sheet that must be right every time: total row or column, growth, difference, share. Null: the model has to do it.
    public static string? Change(SheetTable t, string request)
    {
        bool Has(string p) => Regex.IsMatch(request, p, RegexOptions.IgnoreCase);
        // More than these simple things, or only a part of the table.
        if (request.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 16 || Has(@"\b(chart|graph|sort|colou?r|format|delete|remove|filter|bold|highlight|only|except|where|if|above|average|mean|max\w*|min\w*|count|month\w*|year)\b") || !Has(@"\b(add|insert|put|make|give|need|want|calculate|show|include|sum|total)\b")) return null;
        bool share = Has(@"\bshare\b|(%|per ?cent(age)?) of (the )?total"), growth = !share && Has(@"\bgrowth\b|(change|increase|difference) (in|as) (%|per ?cent)|(%|per ?cent(age)?) (change|increase|difference)"), gap = !share && !growth && Has(@"\b(difference|variance)\b");
        bool totalColumn = Has(@"\btotals? column|column (with|for|of) (the |a )?(row )?totals?\b"), totalRow = !share && !totalColumn && Has(@"\btotals?\b|\bsum\b") || Has(@"\btotals? row");
        if (!(share || growth || gap || totalColumn || totalRow)) return null;
        var sums = Enumerable.Range(0, t.Heads.Length).Where(i => t.Numbers[i]).Select(i => t.Left + i).ToList();
        if (sums.Count == 0) return null;
        int first = t.Head + 1, last = t.Last, data = t.HasTotal ? t.Last - 1 : t.Last, next = t.Right + 1;
        if (data < first) return null;
        if (totalRow && t.HasTotal && !(share || growth || gap || totalColumn)) throw new StepFailed($"The table already has a total in row {t.Last}.");
        var s = new StringBuilder();
        void L(string line) => s.Append(line).Append('\n');
        if (totalRow && !t.HasTotal)
        {
            last++;
            if (!sums.Contains(t.Left)) L($"{Col(t.Left)}{last}: Total");
            foreach (var c in sums) { L($"{Col(c)}{last}: =SUM({Col(c)}{first}:{Col(c)}{data})"); L($"~likeabove {Col(c)}{last}"); }
            L($"~total {Col(t.Left)}{last}:{Col(t.Right)}{last}");
        }
        void Column(string name, string formula, string look, int end)
        {
            var c = Col(next++);
            L($"{c}{t.Head}: {name}");
            L($"~likeleft {c}{t.Head}");
            L($"{c}{first}:{c}{end}: ={formula}");
            L($"~{look} {c}{first}:{c}{end}");
            if (end == last && last > data) L($"~total {c}{last}");
        }
        var named = sums.Where(c => t.Heads[c - t.Left].Trim() is { Length: > 1 } h && Has(@"(?<!\w)" + Regex.Escape(h) + @"(?!\w)")).ToList();
        if (totalColumn) Column("Total", $"SUM({Col(sums[0])}{first}:{Col(sums[^1])}{first})", "num1", last);
        if (totalColumn && sums[^1] - sums[0] + 1 != sums.Count) return null; // something else stands between them
        if (growth || gap)
        {
            var two = named.Count == 2 ? named : named.Count == 0 && sums.Count >= 2 ? sums[^2..] : null;
            if (two is null) return null;
            string a = Col(two[0]) + first, b = Col(two[1]) + first;
            if (growth) Column("Growth", $"IF({a}=0,\"\",{b}/{a}-1)", "pct", last); else Column("Difference", $"{b}-{a}", "num1", last);
        }
        if (share)
        {
            var c = Col(named.Count == 1 ? named[0] : sums[^1]);
            Column("Share", $"IF(SUM({c}${first}:{c}${data})=0,\"\",{c}{first}/SUM({c}${first}:{c}${data}))", "pct", data);
        }
        return s.ToString();
    }

    /// Where the model may write. It can't count rows well.
    public static string Around(SheetTable? t) => t is null ? "" : $"The table: headings in {Col(t.Left)}{t.Head}:{Col(t.Right)}{t.Head}, data in rows {t.Head + 1} to {t.Last}. A new column goes in {Col(t.Right + 1)}, heading in {Col(t.Right + 1)}{t.Head}, formulas in {Col(t.Right + 1)}{t.Head + 1}:{Col(t.Right + 1)}{t.Last}. A new row goes in row {t.Last + 1}, from {Col(t.Left)}{t.Last + 1} to the right.\n";

    public static string FinancialModel(Plan p, string request)
    {
        int years = Math.Clamp(Whole(Said(request, @"(\d+)[- ]*(?:year|yr)")) ?? Whole(p.Text("years")) ?? 5, 1, 10);
        var sales = Sum(Said(request, Figure + @"\s*(?:rupees |dollars )?(?:in |of |as )?(?:annual |yearly )?(?:revenue|sales|turnover|topline)\b")) ?? Sum(Said(request, @"(?:revenue|sales|turnover|topline)\D{0,24}" + Figure)) ?? Sum(Alone(request)) ?? Sum(p.Text("revenue"));
        double revenue = sales?.Value is > 0 and var r ? r : 1000;
        var unit = Money(request) + (sales is { Unit.Length: > 0 } u ? " " + u.Unit : sales is null ? " crore" : "");
        double growth = Percent(Said(request, Rate + @"\s*(?:revenue |sales |annual |yearly )?growth")) ?? Percent(Said(request, @"(?:grow\w*|growth|up)\D{0,16}" + Rate)) ?? Percent(Said(request, Rate + @"\s*(?:growth|yoy|a year|per year|annual)")) ?? Percent(p.Text("growth")) ?? 10;
        double margin = Percent(Said(request, Rate + @"\s*(?:ebitda|margin)")) ?? Percent(Said(request, @"(?:ebitda|margin)\D{0,24}" + Rate)) ?? Percent(p.Text("ebitda_margin")) ?? 20;
        var company = p.Text("company") is { } c && request.Contains(c, StringComparison.OrdinalIgnoreCase) ? Clean(c) + " – " : "";

        // The opening year is typed and must balance by itself: equity is what is left after debt.
        double cash = Round(revenue * 0.10), plant = Round(revenue * 0.50), capital = Round(revenue * 0.15), debt = Round(revenue * 0.35), equity = cash + plant + capital - debt;
        int first = DateTime.Now.Month >= 4 ? DateTime.Now.Year : DateTime.Now.Year - 1; // last full financial year, April to March
        var last = Col(2 + years);
        var head = "Year | " + string.Join(" | ", Enumerable.Range(0, years + 1).Select(i => $"FY{(first + i) % 100:00}{(i == 0 ? "A" : "E")}"));
        var s = new StringBuilder("BUILD excel new\nsheets: Assumptions, P&L, Cash flow, Balance sheet\n");
        void L(string line) => s.Append(line).Append('\n');
        void Row(int row, string label, string opening, string rest) => L($"A{row}:{last}{row}: {label} | {opening} | {rest}");

        L("@Assumptions");
        L($"A1: {company}Assumptions");
        L("A2: Change the blue numbers. Everything else follows. Figures that you didn't give are illustrative.");
        L("A3: Assumption | Value");
        L($"A4: Revenue growth | {N(growth)}%");
        L($"A5: EBITDA margin | {N(margin)}%");
        L("A6: Depreciation, % of opening fixed assets | 10%");
        L("A7: Interest rate on opening debt | 9%");
        L("A8: Tax rate | 25%");
        L("A9: Capex, % of revenue | 8%");
        L("A10: Working capital, % of revenue | 15%");
        L("A11: Change in debt each year | 0");
        L("A12: Dividends, % of PAT | 20%");

        L("@P&L");
        L($"A1: {company}Profit and loss ({unit})");
        L("A3: " + head);
        Row(4, "Revenue", N(revenue), "=B4*(1+Assumptions!$B$4)");
        L($"A5:{last}5: Operating costs | =B4-B6");
        L($"A6:{last}6: EBITDA | =B4*Assumptions!$B$5");
        Row(7, "Depreciation", N(Round(plant * 0.10)), "='Balance sheet'!B5*Assumptions!$B$6");
        L($"A8:{last}8: EBIT | =B6-B7");
        Row(9, "Interest", N(Round(debt * 0.09)), "='Balance sheet'!B9*Assumptions!$B$7");
        L($"A10:{last}10: Profit before tax | =B8-B9");
        L($"A11:{last}11: Tax | =MAX(0,B10*Assumptions!$B$8)");
        L($"A12:{last}12: PAT | =B10-B11");
        L($"A14:{last}14: EBITDA margin | =B6/B4");
        L($"A15:{last}15: PAT margin | =B12/B4");

        L("@Cash flow");
        L($"A1: {company}Cash flow ({unit})");
        L("A3: " + head);
        void Flow(int row, string label, string rest) => L($"A{row}:{last}{row}: {label} |  | {rest}");
        Flow(4, "PAT", "='P&L'!C12");
        Flow(5, "Depreciation", "='P&L'!C7");
        Flow(6, "Increase in working capital", "='Balance sheet'!C6-'Balance sheet'!B6");
        Flow(7, "Operating cash flow", "=C4+C5-C6");
        Flow(8, "Capex", "='P&L'!C4*Assumptions!$B$9");
        Flow(9, "Change in debt", "=Assumptions!$B$11");
        Flow(10, "Dividends", "=MAX(0,C4)*Assumptions!$B$12");
        Flow(11, "Net change in cash", "=C7-C8+C9-C10");
        Flow(12, "Opening cash", "=B13");
        Row(13, "Closing cash", N(cash), "=C12+C11");

        L("@Balance sheet");
        L($"A1: {company}Balance sheet ({unit})");
        L("A3: " + head);
        L($"A4:{last}4: Cash | ='Cash flow'!B13");
        Row(5, "Net fixed assets", N(plant), "=B5+'Cash flow'!C8-'P&L'!C7");
        Row(6, "Net working capital", N(capital), "='P&L'!C4*Assumptions!$B$10");
        L($"A7:{last}7: Total assets | =SUM(B4:B6)");
        Row(9, "Debt", N(debt), "=B9+'Cash flow'!C9");
        Row(10, "Equity", N(equity), "=B10+'P&L'!C12-'Cash flow'!C10");
        L($"A11:{last}11: Total liabilities and equity | =B9+B10");
        L($"A12:{last}12: Balance check | =ROUND(B7-B11,4)");
        L($"check: B12:{last}12");
        L("@P&L");
        L($"chart: column | Revenue, EBITDA and PAT ({unit}) | A3:{last}4,A6:{last}6,A12:{last}12 | A18");
        L($"END {years} years, revenue from {Say(Money(request), revenue)}{(unit.IndexOf(' ') is var cut and >= 0 ? unit[cut..] : "")}, growing {N(growth)}% with {N(margin)}% EBITDA margin. Change the blue numbers on Assumptions.");
        return s.ToString();

        double Round(double v) => revenue >= 100 ? Math.Round(v) : Math.Round(v, 2);
    }

    public static string Loan(Plan p, string request)
    {
        var said = Sum(Said(request, Figure + @"\s*(?:rupees? )?(?:home |car |personal |business )?(?:loan|mortgage|borrow)")) ?? Sum(Said(request, @"(?:loan|mortgage|borrow\w*|amount|principal)\D{0,16}" + Figure)) ?? Sum(Alone(request)) ?? Sum(p.Text("amount"));
        double amount = said is { } a ? a.Value * Times(a.Unit) : 1_000_000;
        double rate = Percent(Said(request, Rate)) ?? Percent(p.Text("rate")) ?? 9;
        double months = Said(request, @"(\d+)[- ]*months?") is { } mo ? double.Parse(mo, CultureInfo.InvariantCulture) : Math.Round((Sum(Said(request, @"(\d+(?:\.\d+)?)[- ]*(?:years?|yrs?)"))?.Value ?? Sum(p.Text("years"))?.Value ?? 5) * 12);
        months = Math.Clamp(months, 1, 480);
        int end = 11 + (int)months - 1;
        var given = said is null ? " The amount is only an example." : "";
        return $"""
            BUILD excel new
            sheets: Loan
            A1: {Clean(p.Title)} ({Money(request)})
            A3: Assumption | Value
            A4: Loan amount | {N(amount)}
            A5: Interest rate a year | {N(rate)}%
            A6: Months | {N(months)}
            A7: EMI, paid each month | =PMT(B5/12,B6,-B4)
            A8: Total interest | =SUM(D11:D{end})
            A10: Month | Opening balance | EMI | Interest | Principal | Closing balance
            A11: 1 | =$B$4 | =$B$7 | =B11*$B$5/12 | =C11-D11 | =B11-E11
            {(end > 11 ? $"A12:A{end}: =A11+1\nB12:B{end}: =F11\nC12:C{end}: =$B$7\nD12:D{end}: =B12*$B$5/12\nE12:E{end}: =C12-D12\nF12:F{end}: =B12-E12" : "")}
            ~head A10:F10
            ~num B4,B7:B8,B11:F{end}
            ~total A7:B7
            END EMI for {Say(Money(request), amount)} at {N(rate)}% over {months:0} months.{given} Change the blue numbers to try others.
            """.Replace("\r", "").Replace("\n\n", "\n");
    }

    public static string Budget(Plan p, string request, List<(string Name, int Percent)> items)
    {
        var said = Sum(Said(request, @"(?:budget|total|around|about|under|within|of|for)\D{0,24}" + @"((?:rs\.?|inr|usd|₹|\$|€|£)?\s*\d[\d,]*(?:\.\d+)?\s*(?:crores?|cr|lakhs?|lacs?|million|mn|billion|bn|thousand|k))\b")) ?? Sum(p.Text("total"));
        double total = said is { } a ? a.Value * Times(a.Unit) : 100_000;
        items = items.Where(i => i.Name.Trim().Length > 0).DistinctBy(i => i.Name.Trim().ToLowerInvariant()).ToList();
        double all = items.Sum(i => i.Percent);
        // The parts must make exactly 100, whatever the model's sums were.
        var parts = items.Select(i => Math.Round(i.Percent / all * 100)).ToList();
        parts[0] += 100 - parts.Sum();
        int end = 6 + items.Count;
        var s = new StringBuilder($"BUILD excel new\nsheets: Budget\nA1: {Clean(p.Title)} ({Money(request)})\nA2: {(said is null ? "The total and the split are illustrative. " : "The split is a suggestion. ")}Change the blue numbers.\nA4: Total budget | {N(total)}\nA6: Item | Share | Planned | Actual | Left\n");
        for (int i = 0; i < items.Count; i++) s.Append($"A{7 + i}: {Clean(items[i].Name)} | {N(parts[i])}% | =$B$4*B{7 + i} |  | =C{7 + i}-D{7 + i}\n");
        s.Append($"A{end + 1}: Total | =SUM(B7:B{end}) | =SUM(C7:C{end}) | =SUM(D7:D{end}) | =C{end + 1}-D{end + 1}\n");
        s.Append($"~head A6:E6\n~pct B7:B{end + 1}\n~num B4,C7:E{end + 1}\n~total A{end + 1}:E{end + 1}\nchart: pie | Where the money goes | A7:B{end} | G4\n");
        s.Append($"END The budget is ready. {(said is null ? "I used an example total, so change it. " : "")}Fill in Actual as you spend.");
        return s.ToString();
    }

    public static string Table(Plan p, List<(string Name, string Type)> columns, List<List<string>> rows)
    {
        columns = columns.Where(c => c.Name.Trim().Length > 0).DistinctBy(c => c.Name.Trim().ToLowerInvariant()).ToList();
        var last = Col(columns.Count);
        int end = Math.Max(24, 3 + rows.Count);
        var sheet = Regex.Replace(Clean(p.Title), @"[\\/*?:\[\],'…]", " ").Trim();
        sheet = sheet.Length == 0 ? "Table" : sheet[..Math.Min(sheet.Length, 28)].Trim();
        var s = new StringBuilder($"BUILD excel new\nsheets: {sheet}\nA1: {Clean(p.Title)}\nA3: {string.Join(" | ", columns.Select(c => Clean(c.Name)))}\n");
        foreach (var (row, i) in rows.Select((r, i) => (r, i))) if (row.Any(x => x.Trim().Length > 0)) s.Append($"A{4 + i}: {string.Join(" | ", row.Take(columns.Count).Select(Clean))}\n");
        s.Append($"~table A3:{last}{end}\n~left A3:{last}3\n");
        for (int i = 0; i < columns.Count; i++)
        {
            var t = columns[i].Type;
            if (t is "money" or "number" or "date") s.Append($"~{(t == "date" ? "date" : "num")} {Col(i + 1)}4:{Col(i + 1)}{end}\n");
            else if (t == "status") s.Append($"~status {Col(i + 1)}4:{Col(i + 1)}{end}\n");
        }
        s.Append($"END The table is ready to fill in{(columns.Any(c => c.Type == "status") ? ". Status has a list to choose from" : "")}.");
        return s.ToString();
    }
}
