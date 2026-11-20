using System.IO;
using System.Security.Cryptography;
using System.Text;
using TableForge.Data;
using TableForge.Domain;
using TableForge.Export;
using TableForge.Export.Fgu;
using TableForge.Portable;

namespace TableForge.Tests;

/// <summary>
/// Writes private test modules and their review reports for checking outside the test run (the Unique Results project's
/// check_unique_export.py, and live FGU acceptance). Does nothing unless GIDUBBA_FGU_OUT names a folder, so the ordinary suite
/// never writes outside its temporary files. With GIDUBBA_FGU_LIBRARY (a COPY of a Gidubba library, never the working one) and
/// GIDUBBA_FGU_COLLECTION (a name to look for), it also exports that Collection with the settings remembered beside that library; with GIDUBBA_FGU_TFCOLLECTION it imports that
/// file into a disposable library and exports it too.
/// </summary>
public class FguFixtureGeneration
{
    private static TableEntry E(int min, int max, string text, bool unique = false, long? link = null) =>
        new() { Min = min, Max = max, Text = text, IsUnique = unique, LinkedTableId = link };

    private static readonly FguExportSettings BetaSettings = new("Gidubba FGU Beta Fixtures", "Gidubba", "Gidubba", ["CoreRPG", "ArgosaSolo"]);

    [Fact]
    public void Write_fixture_modules_when_asked()
    {
        if (Environment.GetEnvironmentVariable("GIDUBBA_FGU_OUT") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        var sums = new StringBuilder();

        using (var temp = new TempDatabase())
        {
            var db = temp.Open();
            var collection = db.CreateCollection("Gidubba FGU Beta Fixtures");
            var tables = Seed(db, collection);
            sums.Append(Write(output, "v1", FguExporter.Export(FguExportSource.ForCollection(db, collection, new Dictionary<long, FguExportSettings>()) with { Settings = BetaSettings })));
            // The same v1 module with the opt-in visible d66: same name, record ids and Unique keys (compare with v1).
            sums.Append(Write(output, "v1-visible-d66", FguExporter.Export(FguExportSource.ForCollection(db, collection, new Dictionary<long, FguExportSettings>())
                with { Settings = BetaSettings with { VisibleD66 = true } })));

            // v2: the same library after renames, a folder move, reordered and edited rows, an added row and an added table.
            var hoard = db.LoadTable(tables["Treasure Hoard"])!;
            hoard.Name = "Treasure Hoard (revised)";
            hoard.FolderId = db.CreateFolder(collection.Id, "Loot").Id;
            db.SaveTable(hoard);
            var rumours = db.LoadTable(tables["Tavern Rumours"])!;
            rumours.ResultSets[0].Entries.Reverse();
            rumours.ResultSets[0].Entries.ForEach(e => e.Text += " (v2)");
            db.SaveTable(rumours);
            var road = db.LoadTable(tables["Road Encounters"])!;
            road.ResultSets[0].Entries[0].Max = 4;
            road.ResultSets[0].Entries.Insert(1, E(5, 5, "Pilgrims (new in v2)", unique: true));
            db.SaveTable(road);
            db.SaveTable(new RollableTable { CollectionId = collection.Id, Name = "Added in v2", Dice = DiceExpression.Parse("d4"),
                ResultSets = [new ResultSet { Entries = [E(1, 4, "New", unique: true)] }] });
            sums.Append(Write(output, "v2", FguExporter.Export(FguExportSource.ForCollection(db, collection, new Dictionary<long, FguExportSettings>()) with { Settings = BetaSettings })));
        }

        if (Environment.GetEnvironmentVariable("GIDUBBA_FGU_LIBRARY") is { Length: > 0 } library
            && Environment.GetEnvironmentVariable("GIDUBBA_FGU_COLLECTION") is { Length: > 0 } wanted)
        {
            using var db = new AppDatabase(library);
            var collection = db.GetCollections().Single(c => c.Name.Contains(wanted, StringComparison.Ordinal));
            // The library's own remembered settings (fgu-export.json beside it), as the app would use them.
            var saved = new FguExportSettingsStore(Path.GetDirectoryName(Path.GetFullPath(library))!).LoadAll();
            var request = FguExportSource.ForCollection(db, collection, saved);
            var settings = saved.ContainsKey(collection.Id) ? request.Settings : request.Settings with { Rulesets = ["CoreRPG", "ArgosaSolo"] };
            sums.Append(Write(output, "library", FguExporter.Export(request with { Settings = settings })));
            sums.Append(Write(output, "library-repeat", FguExporter.Export(request with { Settings = settings })));
            if (PortableCollectionExporter.TryBuild(db, collection, out var portable, out _))
                File.WriteAllBytes(Path.Combine(output, "library-collection.tfcollection"), PortableCollectionExporter.Write(portable!));

            if (Environment.GetEnvironmentVariable("GIDUBBA_FGU_TFCOLLECTION") is { Length: > 0 } file)
            {
                var read = PortableCollectionReader.ReadFile(file);
                Assert.True(read.Succeeded, read.Summary);
                using var temp = new TempDatabase();
                var scratch = temp.Open();
                var imported = scratch.ImportCollection(read.Collection!);
                var fromFile = FguExportSource.ForCollection(scratch, imported, new Dictionary<long, FguExportSettings>());
                sums.Append(Write(output, "imported", FguExporter.Export(fromFile with { Settings = settings })));
            }
        }
        using (var temp = new TempDatabase())
        {
            // A separate small module for live visible-d66 testing (its own name, so it never replaces the beta fixtures).
            var db = temp.Open();
            var lab = db.CreateCollection("Gidubba d66 Lab");
            SeedD66Lab(db, lab);
            sums.Append(Write(output, "d66-lab", FguExporter.Export(FguExportSource.ForCollection(db, lab, new Dictionary<long, FguExportSettings>())
                with { Settings = new FguExportSettings("Gidubba d66 Lab", "Gidubba", "Gidubba", ["CoreRPG"], VisibleD66: true) })));
        }
        File.WriteAllText(Path.Combine(output, "SHA256SUMS.txt"), sums.ToString());
    }

    private static string Write(string folder, string label, FguExportResult result)
    {
        var target = Path.Combine(folder, label);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "export-report.txt"), result.Report.ToText());
        Assert.True(result.Module is not null, string.Join("\n", result.Report.Errors));
        var path = Path.Combine(target, FguNames.FileName(result.Report.ModuleName));
        File.WriteAllBytes(path, result.Module!);
        return $"{Convert.ToHexStringLower(SHA256.HashData(result.Module!))}  {label}/{Path.GetFileName(path)}\n";
    }

    /// <summary>
    /// Visible-d66 live tests: six all-Unique rows (exhaustion in six results), a two-set table split where the sets differ, a
    /// wide-range table (rows over impossible numbers), and a d6 table whose rows link to the d66 tables.
    /// </summary>
    private static void SeedD66Lab(AppDatabase db, Collection collection)
    {
        long Save(RollableTable t) { t.CollectionId = collection.Id; return db.SaveTable(t).Id; }
        RollableTable T(string name, string dice, params TableEntry[] e) => new() { Name = name, Dice = DiceExpression.Parse(dice), ResultSets = [new ResultSet { Entries = [.. e] }] };

        var six = Save(T("Six Omens", "d66", [.. Enumerable.Range(1, 6).Select(t => E(t * 10 + 1, t * 10 + 6, $"Omen {t} (tens die {t})", true))]));
        var wide = Save(T("Wide Rows", "d66", E(11, 23, "Low (11-23)", true), E(24, 46, "Middle (24-46)"), E(51, 66, "High (51-66)", true)));
        Save(new RollableTable
        {
            Name = "Two Sets", Dice = DiceExpression.Parse("d66"),
            ResultSets =
            [
                new ResultSet { Name = "Who", Entries = [E(11, 36, "Pilgrim", true), E(41, 66, "Smuggler", true)] },
                new ResultSet { Name = "Where", SortOrder = 1, Entries = [E(11, 23, "Ford"), E(24, 66, "Ruined chapel")] },
            ],
        });
        Save(T("d66 Links", "d6", E(1, 3, "Roll an omen", link: six), E(4, 6, "Roll a wide row", link: wide)));
    }

    /// <summary>Original test tables covering the beta's features. Returns their ids by name.</summary>
    private static Dictionary<string, long> Seed(AppDatabase db, Collection collection)
    {
        var ids = new Dictionary<string, long>();
        var examples = db.CreateFolder(collection.Id, "Examples");
        var edges = db.CreateFolder(collection.Id, "Edges");
        long Save(RollableTable t, Folder? folder = null)
        {
            t.CollectionId = collection.Id;
            t.FolderId = folder?.Id;
            return ids[t.Name] = db.SaveTable(t).Id;
        }
        RollableTable T(string name, string dice, params TableEntry[] e) => new() { Name = name, Dice = DiceExpression.Parse(dice), ResultSets = [new ResultSet { Entries = [.. e] }] };

        Save(T("Weather", "d6", E(1, 2, "Clear skies"), E(3, 5, "Overcast"), E(6, 6, "Storm\nShelter, or each traveller takes 1 Fatigue."))
            .Also(t => t.Description = "Roll each morning.\nRoll again at dusk if the party camps outdoors."), examples);
        Save(T("Road Encounters", "d10", E(1, 5, "Wolves"), E(6, 8, "Old hermit", true), E(9, 9, "Lost caravan", true), E(10, 10, "Dragon", true)), examples);
        Save(T("Tavern Rumours", "2d6", [.. Enumerable.Range(2, 11).Select(v => E(v, v, $"Rumour {v}", true))]), examples);
        Save(new RollableTable
        {
            Name = "Strangers", Dice = DiceExpression.Parse("d6"),
            ResultSets =
            [
                new ResultSet { Name = "Who", Entries = [E(1, 3, "Ferryman", true), E(4, 6, "Widow", true)] },
                new ResultSet { Name = "Where", SortOrder = 1, Entries = [E(1, 2, "Old pier", true), E(3, 6, "Salt flats")] },
            ],
        }, examples);
        var trinkets = Save(T("Trinkets", "d3", E(1, 1, "Bone dice", true), E(2, 2, "Silver locket", true), E(3, 3, "Glass eye", true)), examples);
        Save(new RollableTable
        {
            Name = "Treasure Hoard", Dice = DiceExpression.Parse("d4"),
            ResultSets =
            [
                new ResultSet { Name = "Find", Entries = [E(1, 3, "Two trinkets", link: trinkets), E(4, 4, "One trinket", link: trinkets)] },
                new ResultSet { Name = "Lead", SortOrder = 1, Entries = [E(1, 3, "No lead"), E(4, 4, "A rumour", link: ids["Tavern Rumours"])] },
            ],
        }, examples);
        Save(T("Omens d66", "d66", E(11, 16, "The mill wheel turns at night", true), E(21, 26, "Someone buys every candle"), E(31, 46, "Nothing worth repeating"),
            E(51, 56, "The bridge toll doubled", true), E(61, 66, "The old road is open")), edges);
        Save(T("Brackets and Dice", "d6", E(1, 2, "Exhausted [-1] and [1d6] stay text"), E(3, 4, "Roll 2d6+1 coins; d66 stays"), E(5, 6, "[Weather] is not a link")), edges);
        Save(T("Gap and Ends", "d10", E(3, 4, "Low (3-4)"), E(6, 8, "Middle (6-8)"), E(9, 9, "High (9)")), edges);
        Save(T("Open Ended", "d20", new TableEntry { Min = RangeBounds.OpenBelow, Max = 1, Text = "1 or less: it breaks" }, E(2, 19, "It holds"),
            new TableEntry { Min = 20, Max = RangeBounds.OpenAbove, Text = "20+: it shines" }), edges);
        Save(T("Rare Crown", "3d6", E(3, 3, "The crown", true), E(4, 18, "Dust")), edges);
        var depth = Save(T("Depth Selector", "d4", E(1, 1, "Shallows"), E(2, 2, "Galleries"), E(3, 3, "The Drowned Hall"), E(4, 4, "Below")).Also(t => t.IsManualSelection = true), edges);
        Save(T("Delve", "d6", E(1, 3, "Go deeper", link: depth), E(4, 6, "Again", true)), edges);
        var delve = db.LoadTable(ids["Delve"])!;
        delve.ResultSets[0].Entries[1].LinkedTableId = delve.Id;   // a self-link on a Unique table stays text
        db.SaveTable(delve);
        var bold = E(1, 6, "Bold words here");
        bold.Styles = TextStyles.FromRuns([new StyleRun(0, 4, TextStyle.Bold)], bold.Text.Length);
        Save(T("Unfiled Æsir’s “Odd” & <Marks>", "d6", bold));
        return ids;
    }
}
