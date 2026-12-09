using TableForge.Domain;

namespace TableForge.Export.Fgu;

/// <summary>
/// Fantasy Grounds Unity export: a Collection from the Gidubba library as one read-only CoreRPG table module, with
/// the Unique Results extension's row fields (GIDUBBA-INTEGRATION-SPEC 1.0.1). It names and identifies every table
/// (<see cref="FguNames"/>), decides how each link is written, converts each table (<see cref="FguTableConverter"/>), writes the
/// module (<see cref="FguModuleWriter"/>) and reads it back (<see cref="FguModuleValidator"/>). It only reads the request's tables.
/// </summary>
public static class FguExporter
{
    public const string ExtensionWarning = "Unique rows need the Unique Results extension in Fantasy Grounds Unity. Without it (not installed, or not "
        + "enabled in the campaign), they repeat like ordinary rows.";

    public const string LibraryWarning = "Used Unique results carry over to existing FGU campaigns only when you export from this same Gidubba library, under "
        + "the same module name. A Collection imported from a .tfcollection file gets new row keys, so a module exported after an import "
        + "starts its Unique tables fresh.";

    public const string VisibleD66Warning = "Visible d66 is on: d66 tables are rolled as two d6 (tens, then units) and REQUIRE the Unique Results "
        + "extension 0.10 or later, enabled in the campaign. Without it FGU rolls one 66-sided die: rolls of 1–10 show a warning row and some others "
        + "\"Unable to find result row or column\", but the rest show ordinary-looking results with the wrong odds. Nothing in the module can "
        + "prevent that, so only use this mode where the extension is always enabled.";

    public const string ModifierWarning = "Modifiers and Clamp to Range: FGU looks up any total beyond a table's first or last row at that row, as if "
        + "Clamp to Range were always on. So a total that a modifier pushes past the dice (FGU's modifier box adds to the Roll button; /rollon and "
        + "links add none) shows the first or last row in FGU, where Gidubba without Clamp shows No Match. Gaps, and rolls of the dice themselves "
        + "that FGU shows differently, are listed against each table; no rows were added to hide them.";

    public static readonly IReadOnlyList<string> GeneralNotes =
    [
        "Tables are read-only module data (reference.tables). Each table's record id comes from its Gidubba table id, and each Unique row's key "
            + "from its Gidubba row key, so exporting again from this library updates the same FGU tables, whatever was renamed, reordered or moved.",
        "Install the module by copying the saved file into Fantasy Grounds' modules folder, keeping its file name: FGU knows a module by it.",
        "A total in a gap between rows prints \"Unable to find result row or column\" in FGU.",
        "Links to tables in this module are rolled automatically after the row (FGU's cascade). Links to manual-selection tables, links from them, "
            + "links that lead round a loop, and links to tables outside the module are written as text (\"→ table\").",
        "Authored [brackets] are kept as text with an invisible character after \"[\" (FGU would otherwise roll or link them). How FGU displays "
            + "that character, and story or parcel output, are still to be checked in FGU.",
        "Bold and italic are not exported: an FGU result is plain text. Line breaks are kept.",
        "Results go to the chat window (no story or parcel output).",
        "Table descriptions are exported (FGU shows them under the table name).",
        "Ruleset tags: whether a module tagged CoreRPG appears in a campaign using a ruleset built on CoreRPG (such as ArgosaSolo) is still to be "
            + "checked in FGU. Add that ruleset's name if it doesn't.",
        "No used results are ever exported: they belong to each FGU campaign.",
    ];

    public static FguExportResult Export(FguExportRequest request)
    {
        var settings = request.Settings;
        var errors = new List<string>();
        var warnings = new List<string>();

        if (FguNames.ModuleNameProblem(settings.ModuleName) is { } nameProblem) errors.Add(nameProblem);
        if (request.TakenModuleNames is { } taken && taken.FirstOrDefault(t => string.Equals(t.Key, settings.ModuleName, StringComparison.OrdinalIgnoreCase)) is { Key: not null } clash)
            errors.Add($"The Collection \"{clash.Value}\" is already exported as the module \"{clash.Key}\". Two Collections must never share a module "
                + "name: FGU would treat their tables as one module's, used results included (M13). Choose another name.");
        if (settings.Rulesets.Count == 0) errors.Add("The module needs at least one ruleset (for example CoreRPG).");
        if (string.IsNullOrWhiteSpace(settings.Author) || string.IsNullOrWhiteSpace(settings.Category)) errors.Add("The module needs an author and a category.");
        if (request.LastModuleName is { } last && last != settings.ModuleName)
            warnings.Add($"This Collection was last exported as the module \"{last}\". A different module name is a different module to FGU: existing "
                + "campaigns keep the old one, and its used Unique results don't carry over.");

        var sources = request.Tables;
        if (sources.Any(t => t.Key <= 0)) errors.Add("A table without a saved identity can't be exported (internal error).");
        if (sources.Select(t => t.Key).Distinct().Count() != sources.Count) errors.Add("Two tables in the export have the same identity (internal error, E6).");
        if (errors.Count > 0) return new(null, [], new FguExportReport(settings.ModuleName, [], errors, warnings, GeneralNotes));

        var names = FguNames.MakeUnique(sources.Select(t => FguNames.TableName(t.Table.Name)).ToList());
        var records = sources.Select(t => FguNames.RecordId(t.Key)).ToList();
        var byKey = sources.Select((t, i) => (t, i)).ToDictionary(x => x.t.Key, x => x.i);
        var others = request.OtherTableNames ?? new Dictionary<long, string>();

        // A link names its destination whether or not that table converts, so whether a table converts never depends on others;
        // the second pass only marks links to refused tables. Loops are found among the links that would otherwise be rolled.
        var included = sources.Select(t => t.Key).ToHashSet();
        FguTableConverter.Conversion[] conversions = [];
        for (var pass = 0; pass < 2; pass++)
        {
            var modes = LinkModes(sources, included);
            conversions = sources.Select((t, i) => FguTableConverter.Convert(t, names[i], records[i], settings, key => Target(t.Key, key, modes))).ToArray();
            included = sources.Where((_, i) => conversions[i].Table is not null).Select(t => t.Key).ToHashSet();
        }

        errors.AddRange(conversions.Select(c => c.IdentityError).OfType<string>());
        var tables = conversions.Select(c => c.Table).OfType<FguTable>().ToList();
        if (tables.Select(t => t.RecordId).Distinct(StringComparer.Ordinal).Count() != tables.Count) errors.Add("Two tables map to the same record id (internal error, E6).");
        if (tables.Any(t => t.HasUniqueRows))
        {
            warnings.Insert(0, LibraryWarning);
            warnings.Insert(0, ExtensionWarning);
        }
        if (settings.VisibleD66 && sources.Any(source => source.Table.Dice.IsD66 && included.Contains(source.Key)))
            warnings.Insert(0, VisibleD66Warning);
        if (tables.Count > 0) warnings.Add(ModifierWarning);

        byte[]? module = null;
        if (errors.Count == 0 && tables.Count > 0)
        {
            module = FguModuleWriter.Write(settings, tables);
            var problems = FguModuleValidator.Validate(module, settings.ModuleName);
            if (problems.Count > 0)
            {
                errors.Add("The written module failed its own check (internal error), so it can't be saved:");
                errors.AddRange(problems.Take(10));
                module = null;
            }
        }
        var report = new FguExportReport(settings.ModuleName, conversions.Select(c => c.Report).ToList(), errors, warnings, GeneralNotes);
        return new(errors.Count == 0 ? module : null, tables, report);

        FguLink? Target(long from, long key, Dictionary<(long, long), FguLinkMode> modes)
        {
            if (!byKey.TryGetValue(key, out var index))
                return others.TryGetValue(key, out var other) ? new FguLink(FguNames.TableName(other), FguLinkMode.NotExported) : null;
            var name = names[index];
            if (!included.Contains(key)) return new FguLink(name, FguLinkMode.Refused);
            var mode = modes.GetValueOrDefault((from, key), FguLinkMode.Rolled);
            return new FguLink(name, mode, mode == FguLinkMode.Rolled ? $"reference.tables.{records[index]}@{settings.ModuleName}" : null);
        }
    }

    /// <summary>
    /// For every link between two included tables: rolled, or why it stays text. Only the tables' flags and links decide. A link
    /// that would be rolled and can lead back to its own table stays text, so FGU never cascades round a loop (a self-link
    /// included, even though Unique Results would end some of them: the P1 safeguard is kept as it is).
    /// </summary>
    private static Dictionary<(long From, long To), FguLinkMode> LinkModes(IReadOnlyList<FguSourceTable> sources, HashSet<long> included)
    {
        var tables = sources.Where(t => included.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Table);
        var result = new Dictionary<(long, long), FguLinkMode>();
        var rolled = new Dictionary<long, HashSet<long>>();
        foreach (var (from, table) in tables)
            foreach (var to in table.ResultSets.SelectMany(s => s.Entries).Select(e => e.LinkedTableId).OfType<long>().Distinct())
            {
                if (!tables.TryGetValue(to, out var target)) continue;
                var mode = table.IsManualSelection ? FguLinkMode.SourceIsManualSelection
                    : target.IsManualSelection ? FguLinkMode.TargetIsManualSelection
                    : FguLinkMode.Rolled;
                result[(from, to)] = mode;
                if (mode == FguLinkMode.Rolled) (rolled.TryGetValue(from, out var next) ? next : rolled[from] = []).Add(to);
            }

        foreach (var (from, targets) in rolled)
            foreach (var to in targets)
                if (Reaches(to, from)) result[(from, to)] = FguLinkMode.Loop;
        return result;

        bool Reaches(long start, long goal)
        {
            var seen = new HashSet<long> { start };
            var stack = new Stack<long>([start]);
            while (stack.TryPop(out var at))
            {
                if (at == goal) return true;
                if (rolled.TryGetValue(at, out var next))
                    foreach (var n in next)
                        if (seen.Add(n)) stack.Push(n);
            }
            return false;
        }
    }
}
