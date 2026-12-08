using TableForge.Domain;

namespace TableForge.Import;

public static partial class TableTextParser
{
    // Delimiters must agree with the headings and every body row. Flattened rows need a complete
    // roll sequence and matching markers in every column, and are only offered as a proposal.
    private static TableImportDraft? ReadColumnTable(TableImportDraft original, string[] raw, int start,
        DiceExpression? titleDice, out bool requiresConfirmation)
    {
        requiresConfirmation = false;
        if (original.TableName.Length == 0 || original.Issues.Count != (titleDice is null ? 1 : 0)
            || (titleDice is null && original.Issues[0].Code != ParseIssueCode.NoDiceExpression)) return null;

        var lines = Enumerable.Range(start, raw.Length - start).Where(i => !string.IsNullOrWhiteSpace(raw[i])).ToArray();
        if (lines.Length < 3) return null;

        var headerIndex = 0;
        var prelude = Collapse(raw[lines[0]]).Split(' ');
        var hasPreludeDice = DiceExpression.TryParse(prelude[0], out var preludeDice);
        var selector = hasPreludeDice && prelude.Length >= 3 && prelude.Skip(1).All(p => SpanToken().IsMatch(p));
        var separateDice = hasPreludeDice && prelude.Length == 1;
        if (selector || separateDice) headerIndex++;

        var headerLine = lines[headerIndex];
        var header = raw[headerLine];
        var tabs = header.Contains('\t');
        var fields = SplitCells(header, tabs);
        var explicitlyDelimited = fields.Length > 1;
        if (!explicitlyDelimited) fields = Collapse(header).Split(' ');

        var hasHeaderDice = DiceExpression.TryParse(fields[0], out var headerDice);
        if (hasHeaderDice && ((titleDice is { } named && named != headerDice) || (separateDice && preludeDice != headerDice))) return null;
        if (separateDice && titleDice is { } titled && titled != preludeDice) return null;
        var dice = hasHeaderDice ? headerDice : separateDice ? preludeDice : titleDice;
        if (dice is not { } roll || (selector && !hasHeaderDice)) return null;

        var hasRollLabel = fields[0].Equals("Roll", StringComparison.OrdinalIgnoreCase);
        if (!hasHeaderDice && !hasRollLabel && !separateDice) return null;
        var names = hasHeaderDice || hasRollLabel ? fields[1..] : fields;
        // A second Roll label belongs to a range column. Leave that layout to the continuation parser.
        if (names.Length is < 2 or > 4 || names.Any(n => !n.Any(char.IsLetter) || DiceWord().IsMatch(n)
            || n.Equals("Roll", StringComparison.OrdinalIgnoreCase))) return null;
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length) return null;

        var body = lines[(headerIndex + 1)..];
        if (body.Length < 2 || body[^1] - body[0] + 1 != body.Length) return null;
        var sets = names.Select(name => new ResultSetDraft { Name = NormalizeName(name) }).ToList();
        var layout = ColumnRowLayout.None;
        int? previous = null;
        foreach (var line in body)
        {
            var cells = explicitlyDelimited
                ? ReadDelimitedRow(raw[line], tabs, sets.Count, roll, ref layout)
                : ReadRepeatedRollRow(raw[line], sets.Count, roll);
            if (cells is null || !RangeText.TryParse(cells[0], roll, out var range, out _)
                || !roll.IsLegal(range.Min) || !roll.IsLegal(range.Max)
                || (previous is { } end && roll.NextLegal(end) != range.Min)) return null;
            if (!explicitlyDelimited && previous is null && range.Min != roll.Min) return null;
            previous = range.Max;
            for (var c = 0; c < sets.Count; c++)
                sets[c].Entries.Add(new EntryDraft { RangeText = cells[0], Text = cells[c + 1], SourceLineStart = line + 1, SourceLineEnd = line + 1 });
        }

        if (!explicitlyDelimited && (body.Length < 4 || previous != roll.Max)) return null;
        requiresConfirmation = !explicitlyDelimited;
        var result = new TableImportDraft { SourceText = original.SourceText, TableName = original.TableName, DiceText = roll.ToString(), ResultSets = sets };
        result.Issues.Add(new(ParseIssueCode.ParallelOutputsSplit, ParseIssueSeverity.Info, ParseIssueTarget.Source,
            requiresConfirmation
                ? "These columns come from matching roll markers on each row. One roll returns a result from every result set."
                : "The column headings and row delimiters identify separate result sets. One roll produces an output from every set.", SourceLine: headerLine + 1));
        if (selector)
            result.Issues.Add(new(ParseIssueCode.UnrecognizedLine, ParseIssueSeverity.Warning, ParseIssueTarget.Source,
                $"Line {lines[0] + 1} contains a separate dice header and was left in the original text. Its selection rules were not imported.", SourceLine: lines[0] + 1));
        return result;
    }

    private enum ColumnRowLayout { None, Shared, SharedInline, Paired, Repeated }

    private static string[] SplitCells(string line, bool tabs) =>
        (tabs ? line.Split('\t') : ColumnGap().Split(line.Trim(' '))).Select(Collapse).ToArray();

    // Returns the shared range followed by one result per set. Every row must use the same layout.
    private static string[]? ReadDelimitedRow(string line, bool tabs, int columns, DiceExpression dice, ref ColumnRowLayout layout)
    {
        if (line.Contains('\t') != tabs) return null;
        var cells = SplitCells(line, tabs);
        if (cells.Any(string.IsNullOrEmpty)) return null;
        if (cells.Length == columns + 1 && UseLayout(ColumnRowLayout.Shared, ref layout)) return cells;

        // Some readers keep the later column gaps but put a single space after the leading roll.
        if (cells.Length == columns && cells.Skip(1).All(cell => !EntryLine().IsMatch(cell)))
        {
            var leading = EntryLine().Match(cells[0]);
            if (!leading.Success || !leading.Groups["text"].Success || !UseLayout(ColumnRowLayout.SharedInline, ref layout)) return null;
            return [leading.Groups["range"].Value, leading.Groups["text"].Value, .. cells.Skip(1)];
        }

        var pairs = cells.Length == columns * 2;
        if (!pairs && cells.Length != columns) return null;
        if (!UseLayout(pairs ? ColumnRowLayout.Paired : ColumnRowLayout.Repeated, ref layout)) return null;

        var result = new string[columns + 1];
        ParsedRange first = default;
        for (var c = 0; c < columns; c++)
        {
            var row = pairs ? EntryLine().Match(cells[c * 2]) : EntryLine().Match(cells[c]);
            var text = pairs ? cells[c * 2 + 1] : row.Groups["text"].Value;
            var written = row.Groups["range"].Value;
            if (!row.Success || text.Length == 0 || (pairs && row.Groups["text"].Success)
                || !RangeText.TryParse(written, dice, out var range, out _)) return null;
            if (c == 0) { first = range; result[0] = written; }
            else if (range.Min != first.Min || range.Max != first.Max) return null;
            result[c + 1] = text;
        }
        return result;
    }

    private static bool UseLayout(ColumnRowLayout next, ref ColumnRowLayout layout)
    {
        if (layout != ColumnRowLayout.None && layout != next) return false;
        layout = next;
        return true;
    }

    private static string[]? ReadRepeatedRollRow(string line, int columns, DiceExpression dice)
    {
        if (ColumnGap().IsMatch(line.Trim(' '))) return null;
        var words = Collapse(line).Split(' ');
        if (!RangeText.TryParseValue(words[0], dice, out var roll)) return null;
        var markers = Enumerable.Range(0, words.Length)
            .Where(i => RangeText.TryParseValue(words[i], dice, out var value) && value == roll).ToArray();
        if (markers.Length != columns) return null;
        var result = new string[columns + 1];
        result[0] = words[0];
        for (var c = 0; c < columns; c++)
        {
            var end = c + 1 < columns ? markers[c + 1] : words.Length;
            var text = string.Join(' ', words[(markers[c] + 1)..end]);
            if (!text.Any(char.IsLetter)) return null;
            result[c + 1] = text;
        }
        return result;
    }
}
