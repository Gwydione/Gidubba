using System.IO;
using System.Xml.Linq;
using TableForge.Data;
using TableForge.Domain;
using TableForge.Export;
using TableForge.Export.Fgu;
using TableForge.Portable;
using TableForge.ViewModels;

namespace TableForge.Tests;

/// <summary>
/// FGU export identity from the Gidubba library (spec §11, §14): the module name stays the Collection's, record ids come from table
/// ids, and Unique keys from row keys, through renames, reordering, folder moves, added tables and rows, and text edits. Used
/// results never reach the module. A Collection imported from a .tfcollection file gets new identities (the known limitation).
/// Also the app flow: review, save, settings remembered.
/// </summary>
public class FguIdentityTests
{
    private static TableEntry E(int min, int max, string text, bool unique = false) => new() { Min = min, Max = max, Text = text, IsUnique = unique };

    private sealed class World : IDisposable
    {
        private readonly TempDatabase _temp = new();
        public AppDatabase Db { get; }
        public Collection Collection { get; }
        public Folder Roads { get; }
        public RollableTable Encounters { get; private set; }
        public RollableTable Rumours { get; private set; }
        public RollableTable Strangers { get; private set; }
        public string Folder { get; } = Path.Combine(Path.GetTempPath(), $"tableforge-fgu-{Guid.NewGuid():N}");
        public FguExportSettingsStore Store { get; }

        public World()
        {
            Directory.CreateDirectory(Folder);
            Store = new FguExportSettingsStore(Folder);
            Db = _temp.Open();
            Collection = Db.CreateCollection("Tales");
            Roads = Db.CreateFolder(Collection.Id, "Roads");
            Encounters = Db.SaveTable(new RollableTable
            {
                CollectionId = Collection.Id, Name = "Road Encounters", Dice = DiceExpression.Parse("d10"), FolderId = Roads.Id,
                ResultSets = [new ResultSet { Entries = [E(1, 5, "Wolves"), E(6, 8, "Old hermit", true), E(9, 9, "Lost caravan", true), E(10, 10, "Dragon", true)] }],
            });
            Rumours = Db.SaveTable(new RollableTable
            {
                CollectionId = Collection.Id, Name = "Tavern Rumours", Dice = DiceExpression.Parse("2d6"),
                ResultSets = [new ResultSet { Entries = Enumerable.Range(2, 11).Select(v => E(v, v, $"Rumour {v}", true)).ToList() }],
            });
            Strangers = Db.SaveTable(new RollableTable
            {
                CollectionId = Collection.Id, Name = "Strangers", Dice = DiceExpression.Parse("d6"),
                ResultSets =
                [
                    new ResultSet { Name = "Who", Entries = [E(1, 3, "Ferryman", true), E(4, 6, "Widow", true)] },
                    new ResultSet { Name = "Where", SortOrder = 1, Entries = [E(1, 2, "Old pier", true), E(3, 6, "Salt flats")] },
                ],
            });
        }

        public FguExportResult Export(FguExportSettings? settings = null)
        {
            var request = FguExportSource.ForCollection(Db, Collection, Store.LoadAll());
            return FguExporter.Export(settings is null ? request : request with { Settings = settings });
        }

        public RollableTable Reload(RollableTable table) => Db.LoadTable(table.Id)!;

        public void Dispose()
        {
            _temp.Dispose();
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }
    }

    /// <summary>Record id → (name, every Unique key in the table).</summary>
    private static Dictionary<string, (string Name, HashSet<string> Keys)> Identity(byte[] module) =>
        FguExportTests.Db(module).Root!.Element("reference")!.Element("tables")!.Descendants().Where(e => e.Element("tablerows") is not null)
            .ToDictionary(e => e.Name.LocalName, e => (e.Element("name")!.Value,
                e.Descendants("uniqueresultkeys").SelectMany(k => k.Value.Split(' ')).ToHashSet()));

    [Fact]
    public void Record_ids_and_Unique_keys_survive_renames_reordering_folder_moves_added_tables_and_rows_and_text_edits()
    {
        using var w = new World();
        var before = w.Export();
        Assert.NotNull(before.Module);
        var first = Identity(before.Module!);
        Assert.Equal([FguNames.RecordId(w.Encounters.Id), FguNames.RecordId(w.Rumours.Id), FguNames.RecordId(w.Strangers.Id)], first.Keys.Order());

        // Rename and move to another folder, reverse row order and edit text, toggle one row off, add a row, add a table.
        var encounters = w.Reload(w.Encounters);
        encounters.Name = "Encounters on the Road";
        encounters.FolderId = w.Db.CreateFolder(w.Collection.Id, "Wilds").Id;
        w.Db.SaveTable(encounters);
        var rumours = w.Reload(w.Rumours);
        rumours.ResultSets[0].Entries.Reverse();
        rumours.ResultSets[0].Entries.ForEach(e => e.Text += " (revised)");
        rumours.ResultSets[0].Entries.Single(e => e.Min == 7).IsUnique = false;
        w.Db.SaveTable(rumours);
        var strangers = w.Reload(w.Strangers);
        strangers.FolderId = w.Roads.Id;
        strangers.ResultSets[0].Entries[1].Max = 5;
        strangers.ResultSets[0].Entries.Add(E(6, 6, "Priest", true));
        w.Db.SaveTable(strangers);
        var added = w.Db.SaveTable(new RollableTable { CollectionId = w.Collection.Id, Name = "Aardvarks", Dice = DiceExpression.Parse("d4"),
            ResultSets = [new ResultSet { Entries = [E(1, 4, "One", true)] }] });

        var after = w.Export();
        var second = Identity(after.Module!);
        foreach (var (id, (_, keys)) in first)
        {
            Assert.True(second.ContainsKey(id), $"{id} is gone");
            var kept = second[id].Keys;
            if (id == FguNames.RecordId(w.Rumours.Id)) Assert.Equal(keys.Count - 1, keys.Intersect(kept).Count());   // only the row made repeatable
            else Assert.Subset(kept, keys);
        }
        Assert.Equal("Encounters on the Road", second[FguNames.RecordId(w.Encounters.Id)].Name);
        Assert.Contains(FguNames.RecordId(added.Id), second.Keys);
        Assert.Equal(first[FguNames.RecordId(w.Rumours.Id)].Keys.Count - 1, second[FguNames.RecordId(w.Rumours.Id)].Keys.Count);
        Assert.Equal(before.Report.ModuleName, after.Report.ModuleName);
    }

    [Fact]
    public void Used_results_never_reach_the_module_and_exporting_leaves_them_as_they_were()
    {
        using var w = new World();
        var clean = w.Export().Module!;
        var keys = w.Reload(w.Rumours).ResultSets[0].Entries.Take(3).Select(e => e.RowKey).ToList();
        w.Db.MarkRowsUsed(w.Rumours.Id, keys);
        var withUsed = w.Export().Module!;
        Assert.Equal(clean, withUsed);
        Assert.Equal(keys.ToHashSet(), w.Db.GetUsedRowKeys(w.Rumours.Id).ToHashSet());
    }

    [Fact]
    public void Every_Unique_key_is_the_rows_own_key_and_rows_are_only_read()
    {
        using var w = new World();
        var before = w.Db.LoadTable(w.Strangers.Id)!;
        var module = w.Export().Module!;
        var expected = before.ResultSets.SelectMany(s => s.Entries).Where(e => e.IsUnique).Select(e => FguTableConverter.UniqueKey(e.RowKey)).ToHashSet();
        Assert.Equal(expected, Identity(module)[FguNames.RecordId(w.Strangers.Id)].Keys);
        var after = w.Db.LoadTable(w.Strangers.Id)!;
        Assert.Equal(before.UpdatedUtc, after.UpdatedUtc);
        Assert.Equal(before.ResultSets.SelectMany(s => s.Entries).Select(e => e.RowKey), after.ResultSets.SelectMany(s => s.Entries).Select(e => e.RowKey));
    }

    [Fact]
    public void An_imported_copy_of_the_Collection_gets_new_record_ids_and_keys_the_known_tfcollection_limitation()
    {
        using var w = new World();
        var original = Identity(w.Export().Module!);
        Assert.True(PortableCollectionExporter.TryBuild(w.Db, w.Collection, out var portable, out var problems), string.Join("; ", problems));
        var imported = w.Db.ImportCollection(portable!);
        Assert.Equal("Tales (2)", imported.Name);

        var request = FguExportSource.ForCollection(w.Db, imported, w.Store.LoadAll());
        Assert.Equal("Tales (2)", request.Settings.ModuleName);
        var copy = Identity(FguExporter.Export(request).Module!);
        Assert.Empty(original.Keys.Intersect(copy.Keys));
        Assert.Empty(original.Values.SelectMany(v => v.Keys).Intersect(copy.Values.SelectMany(v => v.Keys)));
    }

    // ---- Settings and module names ----------------------------------------------------------------------------------

    [Fact]
    public void Settings_are_remembered_per_Collection_and_a_damaged_file_gives_none()
    {
        using var w = new World();
        var settings = new FguExportSettings("Tales of the Road", "Me", "Solo", ["CoreRPG", "ArgosaSolo"], WrapInlineDice: true);
        w.Store.Save(w.Collection.Id, settings);
        w.Store.Save(99, FguExportSettings.Defaults("Other"));
        Assert.Equal(settings, w.Store.Load(w.Collection.Id));
        Assert.Equal("Other", w.Store.Load(99)!.ModuleName);

        var request = FguExportSource.ForCollection(w.Db, w.Collection, w.Store.LoadAll());
        Assert.Equal(settings, request.Settings);
        Assert.Equal("Tales of the Road", request.LastModuleName);

        File.WriteAllText(w.Store.FilePath, "{ not json");
        Assert.Empty(w.Store.LoadAll());
        Assert.Equal("Tales", FguExportSource.ForCollection(w.Db, w.Collection, w.Store.LoadAll()).Settings.ModuleName);
    }

    [Fact]
    public void A_Collections_default_module_name_avoids_names_other_Collections_are_exported_as()
    {
        using var w = new World();
        var other = w.Db.CreateCollection("Elsewhere");
        w.Store.Save(other.Id, FguExportSettings.Defaults("Tales"));   // Elsewhere was exported as "Tales"
        var request = FguExportSource.ForCollection(w.Db, w.Collection, w.Store.LoadAll());
        Assert.Equal("Tales (2)", request.Settings.ModuleName);
        Assert.Equal("Elsewhere", request.TakenModuleNames!["Tales"]);

        var forced = FguExporter.Export(request with { Settings = request.Settings with { ModuleName = "TALES" } });
        Assert.Null(forced.Module);
    }

    [Fact]
    public void A_link_to_another_Collection_names_its_table_as_text()
    {
        using var w = new World();
        var other = w.Db.CreateCollection("Elsewhere");
        var far = w.Db.SaveTable(new RollableTable { CollectionId = other.Id, Name = "Far Table", Dice = DiceExpression.Parse("d2"), ResultSets = [new ResultSet { Entries = [E(1, 2, "x")] }] });
        var encounters = w.Reload(w.Encounters);
        encounters.ResultSets[0].Entries[0].LinkedTableId = far.Id;
        w.Db.SaveTable(encounters);
        var cell = w.Export().Tables.Single(t => t.Key == w.Encounters.Id).Rows[0].Cells[0];
        Assert.Equal(new FguCell("Wolves\n→ Far Table (not included in this export)"), cell);
    }

    // ---- The app flow ----------------------------------------------------------------------------------------------------

    private static MainViewModel Shell(World w, Func<FguExportReviewViewModel, bool> review, Func<SaveFileRequest, string?> choose) =>
        new(w.Db, new FixedDice(3), (_, _) => true, copyText: _ => { }, showMessage: _ => { },
            reviewFguExport: review, chooseFguFile: choose, fguSettings: w.Store);

    [Fact]
    public void Saving_writes_the_reviewed_module_and_remembers_its_settings_and_cancelling_writes_nothing()
    {
        using var w = new World();
        var path = Path.Combine(w.Folder, "Tales.mod");
        FguExportReviewViewModel? seen = null;
        var main = Shell(w, r => { seen = r; return false; }, _ => path);
        main.SelectedCollection = main.Collections.Single(c => c.Id == w.Collection.Id);
        Assert.True(main.ExportFguCommand.CanExecute(null));
        main.ExportFguCommand.Execute(null);
        Assert.NotNull(seen);
        Assert.False(File.Exists(path));
        Assert.Null(w.Store.Load(w.Collection.Id));

        var requests = new List<SaveFileRequest>();
        main = Shell(w, r => { r.Rulesets = "CoreRPG, ArgosaSolo"; return true; }, request => { requests.Add(request); return path; });
        main.SelectedCollection = main.Collections.Single(c => c.Id == w.Collection.Id);
        main.ExportFguCommand.Execute(null);
        Assert.Equal("Tales.mod", requests.Single().SuggestedName);
        Assert.True(File.Exists(path));
        Assert.Empty(FguModuleValidator.Validate(File.ReadAllBytes(path), "Tales"));
        Assert.Equal(["CoreRPG", "ArgosaSolo"], w.Store.Load(w.Collection.Id)!.Rulesets);
        Assert.Contains("Exported 3 tables", main.Status);
        var definition = FguExportTests.Entry(File.ReadAllBytes(path), "definition.xml").Root!;
        Assert.Equal(["CoreRPG", "ArgosaSolo"], definition.Elements("ruleset").Select(r => r.Value));
    }

    [Fact]
    public void The_command_is_off_without_a_review_or_a_settings_store()
    {
        using var w = new World();
        var main = new MainViewModel(w.Db, new FixedDice(3));
        main.SelectedCollection = main.Collections.First();
        Assert.False(main.ExportFguCommand.CanExecute(null));
    }

    [Fact]
    public void The_review_rebuilds_on_every_setting_lists_affected_tables_and_blocks_saving_on_errors()
    {
        using var w = new World();
        var request = FguExportSource.ForCollection(w.Db, w.Collection, w.Store.LoadAll());
        var review = new FguExportReviewViewModel("Tales", s => FguExporter.Export(request with { Settings = s }), request.Settings, _ => { });
        Assert.True(review.CanSave);
        Assert.Equal("3 tables will be exported (3 with Unique rows).", review.Summary);
        Assert.Equal([FguExporter.ExtensionWarning, FguExporter.LibraryWarning, FguExporter.ModifierWarning], review.ModuleWarnings);

        var unique = review.Filters.Single(f => f.Topic == FguTopic.Unique);
        Assert.Equal(3, unique.Count);
        review.SelectedFilter = review.Filters.Single(f => f.Topic == FguTopic.Columns);
        Assert.Equal(["Strangers"], review.FilteredTables.Select(t => t.SourceName));
        Assert.Equal(review.FilteredTables[0], review.SelectedTable);
        Assert.Contains(review.SelectedTableDetails, l => l.Contains("result columns"));

        review.ModuleName = "Bad@Name";
        Assert.False(review.CanSave);
        Assert.Equal("Close", review.CancelLabel);
        Assert.Contains(review.Errors, e => e.Contains("@"));
        review.ModuleName = "Tales";
        Assert.True(review.CanSave);
        Assert.Equal("Tales.mod", review.SuggestedFileName);
    }
}
