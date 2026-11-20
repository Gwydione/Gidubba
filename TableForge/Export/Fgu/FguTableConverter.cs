using System.Globalization;
using TableForge.Domain;

namespace TableForge.Export.Fgu;

/// <summary>How a link is written, as the exporter decides for the whole module (<see cref="FguExporter"/>).</summary>
public enum FguLinkMode
{
    /// <summary>A resultlink: FGU rolls the linked table after the row (a cascade).</summary>
    Rolled,

    /// <summary>The linked table is a manual-selection table: rolling it would choose for the person, so the link stays text.</summary>
    TargetIsManualSelection,

    /// <summary>The linking table is a manual-selection table: its links stay text (P1 rule).</summary>
    SourceIsManualSelection,

    /// <summary>Following the link leads back to this table (a self-link or a loop): FGU would cascade without end.</summary>
    Loop,

    /// <summary>The linked table is in this Collection but was refused, so it isn't in the module.</summary>
    Refused,

    /// <summary>The linked table is in another Collection.</summary>
    NotExported,
}

/// <summary>A link's destination: its name, and how it is written; <paramref name="Record"/> is the recordname for <see cref="FguLinkMode.Rolled"/>.</summary>
public sealed record FguLink(string Name, FguLinkMode Mode, string? Record = null);

/// <summary>
/// One Gidubba table as one FGU table, or the reason it can't be one. Nothing here changes the source table.
/// <list type="bullet">
/// <item>Each result set is a result column. Rows are split at every boundary of every set, so each FGU row lies inside exactly one
/// Gidubba row of each set (or none); that is also what the Unique keys rely on (spec §7).</item>
/// <item>An open-ended row ("1 or less", "26+") becomes a first or last row ending at the dice's bound; CoreRPG looks totals
/// beyond the first and last rows up at those rows, so it is exact.</item>
/// <item>A d66 table becomes a d36 table: the 36 legal results numbered 11→1 … 66→36, each with weight 1/36, and every result
/// labelled with its d66 numbers.</item>
/// <item>With the opt-in visible d66 (<see cref="FguExportSettings.VisibleD66"/>) the same d36 rows are built, so every split, row
/// order and Unique key is the d36 export's, and only then is each row's range written back as d66 numbers (d36 1–6 → 11–16).
/// The dice are "d66", which the Unique Results extension (0.10+) rolls as two visible d6. A safety row 1–10 comes first: it
/// is the only row an absent extension's single 66-sided die can reach silently otherwise (CoreRPG shows the lowest row for
/// totals below it). It does not make absence safe: 11–66 still look valid without the extension.</item>
/// <item>Gaps and differences at the ends are reported, never filled: FGU has no "No Match". (The safety row is not a gap
/// filler: no d66 value reaches it.)</item>
/// </list>
/// </summary>
public static class FguTableConverter
{
    /// <summary>The FGU table (null when refused), its report, and for each FGU row the Gidubba row each column shows.</summary>
    /// <param name="IdentityError">An internal identity error (a Unique row without a row key): the whole export is refused.</param>
    public sealed record Conversion(FguTable? Table, FguTableReport Report, IReadOnlyList<TableEntry?[]> Covering, string? IdentityError = null);

    public const string D66Separator = " · ";
    public const string UniqueNote = "Unique rows need the Unique Results extension in Fantasy Grounds. Without it, they repeat like ordinary rows.";
    /// <summary>The review's d66 conversion note (live FGU acceptance, 2026-11-19).</summary>
    public const string D66ReviewNote = "Exported as d36 with original d66 labels and equivalent probabilities. In the tested FGU setup, rolls show a "
        + "total without 3D dice animation.";

    public const string D66Note ="Converted from a d66 table: it is rolled as a d36, and each result starts with its d66 number.";

    /// <summary>The review's note for the opt-in visible d66 (not yet live-accepted).</summary>
    public const string VisibleD66ReviewNote = "Visible d66: kept as a d66 table with its own ranges (11–66), rolled as two d6, tens then units. "
        + "Requires the Unique Results extension 0.10 or later in the campaign.";

    public const string VisibleD66Note = "Rolled as d66: two d6, the first for tens and the second for units (3 then 5 is 35). REQUIRES the Unique Results "
        + "extension 0.10 or later. Without it FGU rolls one 66-sided die: some rolls show the first row's warning or \"Unable to find result row "
        + "or column\", but others show an ordinary-looking result. Results are not reliable without the extension.";

    /// <summary>
    /// The first row of a visible-d66 table (1–10): no valid d66 roll reaches it; a single 66-sided die (extension missing) or a
    /// mistyped manual entry can. It catches only some such rolls, so it is no proof that support is enabled (see <see cref="VisibleD66Note"/>).
    /// </summary>
    public const string SafetyRowText = "Invalid d66 total. Check that visible-d66 support is enabled and that manual tens/units entries are valid.";

    public const int SafetyRowFrom = 1;
    public const int SafetyRowTo = 10;
    public const string ManualSelectionNote = "In Gidubba this is a manual-selection table: you choose its result rather than rolling it.";

    /// <summary>W4: a Unique table whose least likely row is below this probability can give up after 1,000 rerolls (spec R6).</summary>
    public const double RareRowProbability = 0.007;

    private static readonly int[] D66Values = [.. Enumerable.Range(1, 6).SelectMany(t => Enumerable.Range(1, 6).Select(o => t * 10 + o))];

    /// <summary>The d36 number of a legal d66 result (11 → 1, 66 → 36).</summary>
    public static int D36(int d66) => Array.IndexOf(D66Values, d66) + 1;

    /// <summary>The d66 result a d36 number stands for.</summary>
    public static int D66(int d36) => D66Values[d36 - 1];

    /// <param name="link">How a link to the table with this key is written; null when the target doesn't exist.</param>
    public static Conversion Convert(FguSourceTable source, string fguName, string recordId, FguExportSettings settings, Func<long, FguLink?> link)
    {
        var table = source.Table;
        var sets = table.ResultSets;
        var sourceName = table.Name.Trim();
        var setOf = new Dictionary<TableEntry, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < sets.Count; i++)
            foreach (var entry in sets[i].Entries) setOf[entry] = i;
        string Label(TableEntry entry) => sets.Count == 1 ? $"\"{entry.RangeLabel}\"" : $"\"{entry.RangeLabel}\" ({SetName(sets, setOf[entry])})";
        var category = string.IsNullOrWhiteSpace(source.FolderName) ? null : FguNames.TableName(source.FolderName);

        Conversion Refuse(string reason, string? identityError = null) =>
            new(null, new FguTableReport(source.Key, sourceName, fguName, recordId, reason, []), [], identityError);

        // ---- What can't be an FGU table ------------------------------------------------------------------------------------
        if (setOf.Count == 0) return Refuse("It has no rows.");
        if (setOf.Keys.FirstOrDefault(e => e.Min > e.Max) is { } backwards) return Refuse($"The row {Label(backwards)} has a range that runs backwards.");
        foreach (var set in sets)
        {
            var entries = set.Entries.OrderBy(e => e.Min).ToList();
            var reach = 0;
            for (var i = 1; i < entries.Count; i++)
            {
                if (entries[i].Min <= entries[reach].Max)
                    return Refuse($"The rows {Label(entries[reach])} and {Label(entries[i])} overlap, so Gidubba reports an ambiguous result there. "
                        + "FGU would silently show the first one.");
                if (entries[i].Max > entries[reach].Max) reach = i;
            }
        }
        if (setOf.Keys.FirstOrDefault(e => e.IsUnique && e.RowKey == Guid.Empty) is { } keyless)
            return Refuse($"The Unique row {Label(keyless)} has no row key.", $"\"{sourceName}\": the Unique row {Label(keyless)} has no row key (internal error).");
        var shared = setOf.Keys.Where(e => e.RowKey != Guid.Empty).GroupBy(e => e.RowKey).FirstOrDefault(g => g.Count() > 1);
        if (shared is not null)
            return Refuse($"The rows {string.Join(" and ", shared.Select(Label))} have the same row key (internal error), so their Unique results can't be told apart.");

        // ---- Columns: each Gidubba row as an FGU range -----------------------------------------------------------------------
        var dice = table.Dice;
        var visible = dice.IsD66 && settings.VisibleD66;
        var messages = new List<FguMessage>();
        void Add(FguMessageKind kind, FguTopic topic, string text) => messages.Add(new(kind, topic, text));

        var columns = new List<List<(int From, int To, TableEntry Entry)>>();
        var unreachableD66 = new List<string>();
        foreach (var set in sets)
        {
            var column = new List<(int, int, TableEntry)>();
            foreach (var entry in set.Entries)
            {
                if (dice.IsD66)
                {
                    var lo = entry.IsOpenBelow ? 11 : entry.Min;
                    var hi = entry.IsOpenAbove ? 66 : entry.Max;
                    var legal = D66Values.Where(v => v >= lo && v <= hi).ToList();
                    if (legal.Count == 0) unreachableD66.Add(Label(entry));
                    else column.Add((D36(legal[0]), D36(legal[^1]), entry));
                }
                else
                {
                    var from = entry.IsOpenBelow ? Math.Min(dice.Min, entry.IsOpenAbove ? dice.Min : entry.Max) : entry.Min;
                    var to = entry.IsOpenAbove ? Math.Max(dice.Max, from) : entry.Max;
                    column.Add((from, to, entry));
                }
            }
            columns.Add(column);
        }
        if (columns.All(c => c.Count == 0)) return Refuse("None of its rows covers a result a d66 can roll.");

        // ---- Rows: split at every boundary of every column -------------------------------------------------------------------
        var cuts = new SortedSet<long>();
        foreach (var (from, to, _) in columns.SelectMany(c => c))
        {
            cuts.Add(from);
            cuts.Add(to + 1L);
        }
        var points = cuts.ToList();
        var spans = new List<(int From, int To, TableEntry?[] Covering)>();
        for (var i = 0; i + 1 < points.Count; i++)
        {
            long a = points[i], b = points[i + 1];
            var covering = columns.Select(c => c.Where(x => x.From <= a && b - 1 <= x.To).Select(x => x.Entry).FirstOrDefault()).ToArray();
            if (covering.All(e => e is null)) continue;   // a gap: reported below, never filled
            spans.Add(((int)a, (int)(b - 1), covering));
        }

        // ---- Cell texts ------------------------------------------------------------------------------------------------------
        var protectedRows = new List<string>();
        var wrappedRows = new List<string>();
        var diceRows = new List<string>();
        var d66Kept = new List<string>();
        var bracketKept = new List<string>();
        var removedRows = new List<string>();
        var styledRows = new List<string>();
        var emptyRows = new List<string>();
        var linkNotes = new List<FguMessage>();
        int links = 0, rolledLinks = 0, fromManual = 0;
        var cells = new Dictionary<TableEntry, FguCell>(ReferenceEqualityComparer.Instance);
        foreach (var entry in setOf.Keys)
        {
            var text = FguText.Prepare(entry.Text, settings.WrapInlineDice, out var changes);
            if (changes.Protected > 0) protectedRows.Add(Label(entry));
            if (changes.Wrapped > 0) wrappedRows.Add(Label(entry));
            if (changes.Detected > changes.KeptD66 + changes.KeptInBrackets + changes.Wrapped) diceRows.Add(Label(entry));
            if (changes.KeptD66 > 0) d66Kept.Add(Label(entry));
            if (changes.KeptInBrackets > 0) bracketKept.Add(Label(entry));
            if (changes.Removed > 0) removedRows.Add(Label(entry));
            if (!entry.Styles.IsEmpty) styledRows.Add(Label(entry));

            string? record = null;
            var line = LinkLine(entry, link, Label, linkNotes, ref links, ref rolledLinks, ref fromManual, out record);
            if (line is not null)
            {
                var linkText = FguText.Prepare(line, false, out var linkChanges);
                if (linkChanges.Protected > 0) protectedRows.Add(Label(entry));
                text = text.Length == 0 ? linkText : $"{text}\n{linkText}";
            }
            if (text.Length == 0 && record is null) emptyRows.Add(Label(entry));
            if (dice.IsD66 && !visible && columns.SelectMany(c => c).FirstOrDefault(c => ReferenceEquals(c.Entry, entry)) is { Entry: not null } mapped)
                text = D66Label(D66(mapped.From), D66(mapped.To)) + D66Separator + text;
            cells[entry] = new FguCell(text, record);
        }

        var rows = spans.Select(s => new FguRow(s.From, s.To,
            s.Covering.Select(e => e is null ? new FguCell("") : cells[e]).ToList(),
            s.Covering.OfType<TableEntry>().Where(e => e.IsUnique).Select(e => UniqueKey(e.RowKey)).Distinct().Order(StringComparer.Ordinal).ToList()))
            .ToList();
        var rowCovering = spans.Select(s => s.Covering).ToList();
        if (visible)
        {
            // The d36 rows above, unchanged but for their ranges in d66 numbers; then the safety row first (ascending order).
            rows = rows.Select(r => r with { From = D66(r.From), To = D66(r.To) }).ToList();
            rows.Insert(0, new FguRow(SafetyRowFrom, SafetyRowTo, sets.Select(_ => new FguCell(SafetyRowText)).ToList(), []));
            rowCovering.Insert(0, new TableEntry?[sets.Count]);
        }

        // ---- The report --------------------------------------------------------------------------------------------------
        if (fguName != FguNames.TableName(table.Name))
            Add(FguMessageKind.Warning, FguTopic.Name, $"Named \"{fguName}\" in FGU: another table in this export has the same name, and /rollon finds a table by its name.");
        else if (fguName != sourceName)
            Add(FguMessageKind.Conversion, FguTopic.Name, $"Named \"{fguName}\" in FGU (on one line).");
        if (visible)
        {
            Add(FguMessageKind.Warning, FguTopic.D66, VisibleD66ReviewNote + " Without it FGU rolls one 66-sided die and some results look valid; "
                + $"a first row {SafetyRowFrom}–{SafetyRowTo} shows a warning for the rolls it can catch.");
            Warn(messages, FguTopic.D66, unreachableD66, "covers no result a d66 can roll, so it isn't in the FGU table", "cover no result a d66 can roll, so they aren't in the FGU table");
        }
        else if (dice.IsD66)
        {
            Add(FguMessageKind.Conversion, FguTopic.D66, D66ReviewNote + " Its 36 results are numbered 1–36 in order (11 → 1 … 66 → 36); "
                + "each result starts with its d66 number, and FGU's chat shows the d36 number rolled.");
            Warn(messages, FguTopic.D66, unreachableD66, "covers no result a d66 can roll, so it isn't in the FGU table", "cover no result a d66 can roll, so they aren't in the FGU table");
        }
        if (sets.Count > 1)
        {
            var split = spans.Count > sets.Max(s => s.Entries.Count);
            Add(FguMessageKind.Conversion, FguTopic.Columns, $"Its {sets.Count} result sets are {sets.Count} result columns"
                + (split ? $", with rows split where the sets' ranges differ ({spans.Count} FGU rows)." : "."));
            foreach (var (from, to, covering) in spans)
                for (var c = 0; c < covering.Length; c++)
                    if (covering[c] is null)
                        Add(FguMessageKind.Note, FguTopic.Columns, $"For {(dice.IsD66 ? RangeText(dice, D66(from), D66(to)) : RangeText(dice, from, to))}, \"{SetName(sets, c)}\" has no row: Gidubba shows No Match for it, FGU an empty cell.");
        }

        Compare(table, rows, rowCovering, messages, visible);

        if (protectedRows.Count > 0)
            Warn(messages, FguTopic.Brackets, protectedRows.Distinct().ToList(),
                "has text in [brackets], which FGU would roll, multiply or treat as a table name: an invisible character (U+200B) after each \"[\" keeps it as text. "
                + "How FGU displays it is still to be checked in FGU", "have text in [brackets], which FGU would roll, multiply or treat as a table name: an invisible "
                + "character (U+200B) after each \"[\" keeps it as text. How FGU displays it is still to be checked in FGU", FguMessageKind.Conversion);
        if (wrappedRows.Count > 0)
            Warn(messages, FguTopic.InlineDice, wrappedRows, "has inline dice written as FGU rolls, so FGU shows a rolled number in their place",
                "have inline dice written as FGU rolls, so FGU shows a rolled number in their place", FguMessageKind.Conversion);
        if (diceRows.Count > 0)
            Warn(messages, FguTopic.InlineDice, diceRows, "has inline dice, kept as text: FGU doesn't roll them", "have inline dice, kept as text: FGU doesn't roll them", FguMessageKind.Note);
        if (settings.WrapInlineDice)
        {
            Warn(messages, FguTopic.InlineDice, d66Kept, "has d66 inline dice, kept as text: FGU would roll them as one 66-sided die",
                "have d66 inline dice, kept as text: FGU would roll them as one 66-sided die", FguMessageKind.Note);
            Warn(messages, FguTopic.InlineDice, bracketKept, "has inline dice inside [brackets], kept as text", "have inline dice inside [brackets], kept as text", FguMessageKind.Note);
        }
        Warn(messages, FguTopic.Formatting, styledRows, "has bold or italic text: FGU shows it plain", "have bold or italic text: FGU shows them plain");
        Warn(messages, FguTopic.Text, removedRows, "has control characters XML can't hold: they were left out", "have control characters XML can't hold: they were left out");
        Warn(messages, FguTopic.Text, emptyRows, "has no text, so FGU shows a blank result", "have no text, so FGU shows blank results");

        messages.AddRange(linkNotes);
        if (fromManual > 0)
            Add(FguMessageKind.Note, FguTopic.ManualSelection, $"It is a manual-selection table, so its {Count(fromManual, "link")} stay{(fromManual == 1 ? "s" : "")} text "
                + "(\"→ table\"): FGU would roll the linked table whenever this one is rolled.");
        if (table.IsManualSelection)
            Add(FguMessageKind.Note, FguTopic.ManualSelection, "FGU has no manual-selection tables: it is exported as an ordinary table, which FGU rolls. "
                + "Choose its result by reading the table.");

        var uniqueEntries = setOf.Keys.Count(e => e.IsUnique);
        var notes = new List<string>();
        if (uniqueEntries > 0)
        {
            notes.Add(UniqueNote);
            Add(FguMessageKind.Note, FguTopic.Unique, $"{Count(uniqueEntries, "Unique row")}: with the Unique Results extension each comes up once until it is reset; "
                + "without it, they repeat.");
            if (table.IsManualSelection)
                Add(FguMessageKind.Warning, FguTopic.Unique, "Unique applies to rolls only. Choosing a result by hand in FGU doesn't use it, and a manually entered used result is refused.");
            if (MinimumRowProbability(rows, dice, visible) is { } p && p < RareRowProbability)
                Add(FguMessageKind.Warning, FguTopic.Unique, $"Very unlikely Unique results: its least likely row has a {Percent(p)} chance. When only such rows are left, "
                    + $"a roll can give up after 1,000 rerolls without a result (a {Percent(Math.Pow(1 - p, 1000))} chance each time).");
        }
        if (dice.IsD66) notes.Add(visible ? VisibleD66Note : D66Note);
        if (table.IsManualSelection) notes.Add(ManualSelectionNote);

        var fgu = new FguTable(source.Key, recordId, fguName, category, TableDescription.Normalize(table.Description),
            visible ? "d66" : dice.IsD66 ? "d36" : DiceText(dice), dice.IsD66 ? 0 : dice.Modifier,
            sets.Select((s, i) => SetName(sets, i, single: "Result")).ToList(), rows, notes);
        return new(fgu, new FguTableReport(source.Key, sourceName, fguName, recordId, null, messages)
        {
            UniqueRows = uniqueEntries, Links = links, RolledLinks = rolledLinks,
        }, rowCovering);
    }

    /// <summary>"g" and the row key's 32 lowercase hexadecimal digits (spec M5).</summary>
    public static string UniqueKey(Guid rowKey) => "g" + rowKey.ToString("N");

    /// <summary>The dice field without the modifier: "d6", "2d6", "d100".</summary>
    public static string DiceText(DiceExpression dice) => dice.Count == 1 ? $"d{dice.Sides}" : $"{dice.Count}d{dice.Sides}";

    public static string D66Label(int first, int last) => first == last ? $"d66 {first}" : $"d66 {first}–{last}";

    // ---- Links ---------------------------------------------------------------------------------------------------------------

    private static string? LinkLine(TableEntry entry, Func<long, FguLink?> resolve, Func<TableEntry, string> label, List<FguMessage> notes,
        ref int links, ref int rolled, ref int fromManual, out string? record)
    {
        record = null;
        if (entry.LinkedTableId is { } id)
        {
            links++;
            if (resolve(id) is not { } target)
            {
                notes.Add(new(FguMessageKind.Warning, FguTopic.Link, $"The row {label(entry)} links to a table that couldn't be found: written as text."));
                return "→ (missing table)";
            }
            var row = $"The row {label(entry)} links to \"{target.Name}\"";
            switch (target.Mode)
            {
                case FguLinkMode.Rolled:
                    rolled++;
                    record = target.Record;
                    return null;
                case FguLinkMode.SourceIsManualSelection:
                    fromManual++;
                    break;
                case FguLinkMode.TargetIsManualSelection:
                    notes.Add(new(FguMessageKind.Note, FguTopic.Link, $"{row}, a manual-selection table: written as text, so FGU doesn't roll it for you."));
                    break;
                case FguLinkMode.Loop:
                    notes.Add(new(FguMessageKind.Warning, FguTopic.Link, $"{row}, which leads back here: written as text, because FGU would keep rolling round the loop."));
                    break;
                case FguLinkMode.Refused:
                    notes.Add(new(FguMessageKind.Warning, FguTopic.Link, $"{row}, which can't be exported (see Refused): written as text."));
                    return $"→ {target.Name} (not included in this export)";
                case FguLinkMode.NotExported:
                    notes.Add(new(FguMessageKind.Warning, FguTopic.Link, $"{row}, which is in another Collection: written as text."));
                    return $"→ {target.Name} (not included in this export)";
            }
            return $"→ {target.Name}";
        }
        if (entry.UnresolvedLinkName is null) return null;
        links++;
        var name = entry.UnresolvedLinkName.Trim();
        notes.Add(new(FguMessageKind.Warning, FguTopic.Link, name.Length > 0
            ? $"The row {label(entry)} has an unresolved link to \"{name}\": written as text."
            : $"The row {label(entry)} has an unresolved link: written as text."));
        return name.Length > 0 ? $"→ {name} (unresolved link)" : "→ (unresolved link)";
    }

    // ---- What a roll gives in Gidubba and in FGU ------------------------------------------------------------------------------

    /// <summary>The Gidubba row each result set shows for a value (null for No Match), exactly as a roll is resolved.</summary>
    public static TableEntry?[] GidubbaShows(RollableTable table, int value) =>
        TableResolver.Resolve(table, TableClamp.LookupValue(table, value)).Results.Select(r => r.Entry).ToArray();

    /// <summary>
    /// Reports where FGU shows something different from Gidubba for the dice's own results: gaps, and the ends when rows don't
    /// cover the dice. Totals beyond the dice (only a modifier gets there) behave the same way in every table, so they are explained
    /// once, in <see cref="FguExporter.ModifierWarning"/>. Outcomes only change at a bound, so one value per stretch stands for it.
    /// </summary>
    private static void Compare(RollableTable table, List<FguRow> rows, List<TableEntry?[]> covering, List<FguMessage> messages, bool visibleD66)
    {
        var dice = table.Dice;
        var fgu = rows.Select(r => (r.From, r.To)).ToList();
        TableEntry?[] FguShows(long total) => FguLookup.Row(fgu, total) is { } i ? covering[i] : [];
        var gaps = new List<(long, long)>();
        var ends = new List<(long, long, string)>();
        var other = new List<(long, long, string)>();

        void Check(long start, long end, int value, long fguTotal)
        {
            var gidubba = GidubbaShows(table, value);
            var shown = FguShows(fguTotal);
            if (shown.Length == 0) { gaps.Add((start, end)); return; }
            if (gidubba.SequenceEqual(shown, ReferenceEqualityComparer.Instance)) return;
            var describe = Describe(shown);
            if (gidubba.All(e => e is null)) ends.Add((start, end, describe));
            else other.Add((start, end, $"\"{Describe(gidubba)}\" in Gidubba but \"{describe}\" in FGU"));
        }

        if (dice.IsD66)
        {
            foreach (var v in D66Values) Check(v, v, v, visibleD66 ? v : D36(v));
        }
        else
        {
            foreach (var (start, end) in Stretches(table, rows).Where(s => s.End >= dice.Min && s.Start <= dice.Max))
            {
                var from = Math.Max(start, dice.Min);
                Check(from, Math.Min(end, dice.Max), (int)from, from);
            }
        }

        foreach (var (start, end) in Merge(gaps))
            messages.Add(new(FguMessageKind.Warning, FguTopic.Gap, $"No row covers {RangeText(dice, start, end)}: Gidubba shows No Match, and FGU prints "
                + "\"Unable to find result row or column\" (a Unique roll there uses nothing)."));
        foreach (var (start, end, shows) in MergeText(ends))
            messages.Add(new(FguMessageKind.Warning, FguTopic.Ends, $"{Capital(RangeText(dice, start, end))} can be rolled but no row covers {(start == end ? "it" : "them")}: "
                + $"Gidubba shows No Match, FGU shows \"{shows}\" (CoreRPG looks totals beyond the first and last rows up at those rows)."));
        foreach (var (start, end, what) in MergeText(other))
            messages.Add(new(FguMessageKind.Warning, FguTopic.Ends, $"{Capital(RangeText(dice, start, end))} shows {what}."));

    }

    /// <summary>Stretches of totals (start, end) between every bound of the source rows, the FGU rows, the dice and the clamp range.</summary>
    private static List<(long Start, long End)> Stretches(RollableTable table, List<FguRow> rows)
    {
        var dice = table.Dice;
        var points = new SortedSet<long> { dice.Min, dice.Max + 1L };
        foreach (var row in rows)
        {
            points.Add(row.From);
            points.Add(row.To + 1L);
        }
        foreach (var entry in table.ResultSets.SelectMany(s => s.Entries))
        {
            if (!entry.IsOpenBelow) points.Add(entry.Min);
            if (!entry.IsOpenAbove) points.Add(entry.Max + 1L);
        }
        if (table.ClampResultsToRange && TableClamp.TryGetRange(table, out var min, out var max))
        {
            if (!RangeBounds.IsOpen(min)) points.Add(min);
            if (!RangeBounds.IsOpen(max)) points.Add(max + 1L);
        }
        var starts = points.ToList();
        var result = new List<(long, long)> { (Math.Max(int.MinValue + 1L, starts[0] - 1000), starts[0] - 1) };
        for (var i = 0; i < starts.Count; i++)
            result.Add((starts[i], i + 1 < starts.Count ? starts[i + 1] - 1 : Math.Min(int.MaxValue - 1L, starts[i] + 1000)));
        return result;
    }

    private static IEnumerable<(long, long)> Merge(List<(long Start, long End)> runs)
    {
        var merged = new List<(long Start, long End)>();
        foreach (var run in runs)
            if (merged.Count > 0 && merged[^1].End + 1 >= run.Start) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, run.End));
            else merged.Add(run);
        return merged;
    }

    private static IEnumerable<(long, long, string)> MergeText(List<(long Start, long End, string Text)> runs)
    {
        var merged = new List<(long Start, long End, string Text)>();
        foreach (var run in runs)
            if (merged.Count > 0 && merged[^1].Text == run.Text && merged[^1].End + 1 >= run.Start) merged[^1] = (merged[^1].Start, run.End, run.Text);
            else merged.Add(run);
        return merged;
    }

    private static string Describe(TableEntry?[] shown) =>
        string.Join(" / ", shown.Select(e => e is null ? "(no result)" : Short(e.Text)));

    private static string Short(string text)
    {
        var line = string.Join(" ", text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        if (line.Length == 0) return "(blank)";
        return line.Length <= 60 ? line : line[..59].TrimEnd() + "…";
    }

    /// <summary>"a roll of 5" / "rolls of 1–2" (a d66 table's are d66 numbers).</summary>
    private static string RangeText(DiceExpression dice, long start, long end) => start == end ? $"a roll of {start}" : $"rolls of {start}–{end}";

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // ---- Probabilities (W4) ---------------------------------------------------------------------------------------------

    /// <summary>The smallest chance among the rows the dice can reach (null when none can).</summary>
    public static double? MinimumRowProbability(IReadOnlyList<FguRow> rows, DiceExpression dice, bool visibleD66 = false)
    {
        var p = RowProbabilities(rows, dice, visibleD66);
        var reached = p.Where(x => x > 0).ToList();
        return reached.Count == 0 ? null : reached.Min();
    }

    /// <summary>
    /// The chance of each FGU row for one roll of the FGU dice, by CoreRPG's lookup: for a d66 table, d36 1–36, or with
    /// <paramref name="visibleD66"/> the 36 d66 values 11–66 (the safety row 1–10 gets none).
    /// </summary>
    public static double[] RowProbabilities(IReadOnlyList<FguRow> rows, DiceExpression dice, bool visibleD66 = false)
    {
        var result = new double[rows.Count];
        var fgu = rows.Select(r => (r.From, r.To)).ToList();
        if (dice.IsD66)
        {
            for (var n = 1; n <= 36; n++)
                if (FguLookup.Row(fgu, visibleD66 ? D66(n) : n) is { } i) result[i] += 1.0 / 36;
            return result;
        }
        var distribution = Distribution(dice);
        for (var s = 0; s < distribution.Length; s++)
            if (distribution[s] > 0 && FguLookup.Row(fgu, dice.Min + s) is { } i) result[i] += distribution[s];
        return result;
    }

    /// <summary>The chance of each total from <see cref="DiceExpression.Min"/> to <see cref="DiceExpression.Max"/> (sums of the dice).</summary>
    public static double[] Distribution(DiceExpression dice)
    {
        var current = new double[] { 1.0 };
        for (var n = 0; n < dice.Count; n++)
        {
            var next = new double[current.Length + dice.Sides - 1];
            // a running window sum: each new total is the average of Sides consecutive old ones
            double window = 0;
            for (var t = 0; t < next.Length; t++)
            {
                if (t < current.Length) window += current[t];
                if (t - dice.Sides >= 0) window -= current[t - dice.Sides];
                next[t] = window / dice.Sides;
            }
            current = next;
        }
        return current;
    }

    private static string Percent(double p) =>
        p >= 0.01 ? p.ToString("P1", CultureInfo.InvariantCulture) : p >= 0.0001 ? p.ToString("P3", CultureInfo.InvariantCulture) : "less than 0.01 %";

    // ---- Wording ----------------------------------------------------------------------------------------------------------

    private static string SetName(IReadOnlyList<ResultSet> sets, int index, string? single = null) =>
        sets[index].Name.Trim() is { Length: > 0 } name ? FguNames.TableName(name)
            : sets.Count == 1 && single is not null ? single : $"Result set {index + 1}";

    private static string Count(int n, string thing) => n == 1 ? $"1 {thing}" : $"{n} {thing}s";

    /// <summary>One message for all the rows with the same issue: the first five by label, then how many more.</summary>
    private static void Warn(List<FguMessage> messages, FguTopic topic, List<string> labels, string one, string many, FguMessageKind kind = FguMessageKind.Warning)
    {
        if (labels.Count == 0) return;
        var shown = labels.Take(5).ToList();
        var list = shown.Count == 1 ? shown[0] : $"{string.Join(", ", shown[..^1])} and {shown[^1]}";
        if (labels.Count > 5) list = $"{string.Join(", ", shown)} and {labels.Count - 5} more";
        messages.Add(new(kind, topic, labels.Count == 1 ? $"The row {list} {one}." : $"The rows {list} {many}."));
    }
}
