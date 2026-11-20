using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using TableForge.Domain;
using TableForge.Export.Fgu;
using static TableForge.Tests.FguExportTests;

namespace TableForge.Tests;

/// <summary>
/// The opt-in visible d66 (FguExportSettings.VisibleD66): d66 tables keep their own ranges and dice, and nothing that identifies a
/// table or a Unique result changes from the accepted d36 export. Rolled as two d6 only with Unique Results 0.10+ (not checked here).
/// </summary>
public class FguVisibleD66Tests
{
    private static readonly FguExportSettings Visible = Settings with { VisibleD66 = true };

    private static FguTableConverter.Conversion Convert(RollableTable table, FguExportSettings settings)
    {
        var c = FguTableConverter.Convert(new FguSourceTable(7, table), FguNames.TableName(table.Name), "id-00007", settings, _ => null);
        Assert.True(c.Table is not null, c.Report.RefusalReason);
        return c;
    }

    private static readonly int[] Legal = [.. Enumerable.Range(1, 36).Select(FguTableConverter.D66)];

    /// <summary>For each of the 36 legal d66 results, the visible export's row shows exactly what Gidubba shows.</summary>
    private static void AssertLegalOutcomes(RollableTable table, FguTableConverter.Conversion c)
    {
        var fgu = c.Table!.Rows.Select(r => (r.From, r.To)).ToList();
        foreach (var v in Legal)
        {
            var row = FguLookup.Row(fgu, v);
            Assert.True(row is not null, $"d66 {v}: no row");
            Assert.NotEqual(0, row);   // never the safety row
            Assert.Equal(FguTableConverter.GidubbaShows(table, v), c.Covering[row!.Value], ReferenceEqualityComparer.Instance);
        }
    }

    private static RollableTable Sample() => T("d66", E(11, 16, "Mill"), E(21, 23, "Candles", unique: true), E(24, 26, "Two people", unique: true),
        E(31, 46, "Nothing"), E(51, 56, "Toll", unique: true), E(61, 66, "Road"));

    [Fact]
    public void Off_by_default_so_d66_stays_the_accepted_d36_export()
    {
        Assert.False(Settings.VisibleD66);
        Assert.False(FguExportSettings.Defaults("Tales").VisibleD66);
        Assert.Equal("d36", Convert(Sample(), Settings).Table!.Dice);
    }

    [Fact]
    public void Visible_d66_keeps_the_original_ranges_with_a_safety_row_first()
    {
        var table = Sample();
        var c = Convert(table, Visible);
        var fgu = c.Table!;
        Assert.Equal("d66", fgu.Dice);
        Assert.Equal(0, fgu.Modifier);
        Assert.Equal([(1, 10), (11, 16), (21, 23), (24, 26), (31, 46), (51, 56), (61, 66)], fgu.Rows.Select(r => (r.From, r.To)));
        Assert.Equal(FguTableConverter.SafetyRowText, fgu.Rows[0].Cells[0].Text);
        Assert.Empty(fgu.Rows[0].UniqueKeys);
        Assert.All(c.Covering[0], Assert.Null);
        Assert.Equal("Mill", fgu.Rows[1].Cells[0].Text);   // no "d66 11–16 · " prefix: the range column shows it
        Assert.Contains(FguTableConverter.VisibleD66Note, fgu.Notes);
        Assert.DoesNotContain(FguTableConverter.D66Note, fgu.Notes);
        Assert.Contains(c.Report.Messages, m => m.Topic == FguTopic.D66 && m.Kind == FguMessageKind.Warning && m.Text.StartsWith(FguTableConverter.VisibleD66ReviewNote));
        Assert.DoesNotContain(c.Report.Messages, m => m.Topic is FguTopic.Gap or FguTopic.Ends);   // 17–20 etc. can't be rolled
        AssertLegalOutcomes(table, c);
    }

    [Fact]
    public void Each_of_the_36_results_has_a_one_in_36_chance_and_the_safety_row_none()
    {
        var table = Sample();
        var fgu = Convert(table, Visible).Table!;
        var p = FguTableConverter.RowProbabilities(fgu.Rows, table.Dice, visibleD66: true);
        Assert.Equal(0, p[0]);
        Assert.Equal(1.0, p.Sum(), 12);
        Assert.Equal([6, 3, 3, 12, 6, 6], p.Skip(1).Select(x => (int)Math.Round(x * 36)));
        var d36 = Convert(table, Settings).Table!;
        Assert.Equal(FguTableConverter.RowProbabilities(d36.Rows, table.Dice), p.Skip(1));
    }

    [Fact]
    public void Rows_cells_keys_and_splits_are_the_d36_exports_but_for_ranges_prefix_and_the_safety_row()
    {
        var random = new Random(66);
        for (var i = 0; i < 200; i++)
        {
            var table = RandomD66(random);
            var d36 = Convert(table, Settings);
            var vis = Convert(table, Visible);
            var a = d36.Table!.Rows;
            var b = vis.Table!.Rows.Skip(1).ToList();
            Assert.Equal(a.Count, b.Count);
            for (var r = 0; r < a.Count; r++)
            {
                Assert.Equal((FguTableConverter.D66(a[r].From), FguTableConverter.D66(a[r].To)), (b[r].From, b[r].To));
                Assert.Equal(a[r].UniqueKeys, b[r].UniqueKeys);
                Assert.Equal(d36.Covering[r], vis.Covering[r + 1]);
                for (var col = 0; col < a[r].Cells.Count; col++)
                {
                    Assert.Equal(a[r].Cells[col].LinkRecord, b[r].Cells[col].LinkRecord);
                    var text = a[r].Cells[col].Text;
                    var cut = text.IndexOf(FguTableConverter.D66Separator, StringComparison.Ordinal);
                    Assert.Equal(text.StartsWith("d66 ", StringComparison.Ordinal) && cut > 0 ? text[(cut + FguTableConverter.D66Separator.Length)..] : text, b[r].Cells[col].Text);
                }
            }
            AssertLegalOutcomes(table, vis);
        }
    }

    [Fact]
    public void The_module_keeps_its_identity_paths_and_keys_and_validates()
    {
        var random = new Random(7);
        var sources = Enumerable.Range(1, 30).Select(i => new FguSourceTable(i * 3, i % 3 == 0 ? T("d8", E(1, 8, "Plain", unique: true)) : RandomD66(random))).ToList();
        var d36 = FguExporter.Export(new FguExportRequest("Lab", sources, Settings));
        var vis = FguExporter.Export(new FguExportRequest("Lab", sources, Visible));
        Assert.True(vis.Module is not null, string.Join("\n", vis.Report.Errors));
        Assert.Empty(FguModuleValidator.Validate(vis.Module!, Settings.ModuleName));
        Assert.Contains(FguExporter.VisibleD66Warning, vis.Report.Warnings);
        Assert.DoesNotContain(FguExporter.VisibleD66Warning, d36.Report.Warnings);

        var (defA, tablesA) = Read(d36.Module!);
        var (defB, tablesB) = Read(vis.Module!);
        Assert.Equal(defA.ToString(), defB.ToString());   // module name, author, rulesets: identical
        Assert.Equal(tablesA.Select(t => t.Name.LocalName), tablesB.Select(t => t.Name.LocalName));
        foreach (var (x, y) in tablesA.Zip(tablesB))
        {
            Assert.Equal(x.Element("name")!.Value, y.Element("name")!.Value);
            // The same Unique keys in the same order; a d66 table's first row is the keyless safety row (so its rows' node names move by one).
            var shifted = y.Element("dice")!.Value == "d66";
            Assert.Equal(x.Element("dice")!.Value == "d36", shifted);
            if (shifted) Assert.Equal("", Keys(y)[0]);
            Assert.Equal(Keys(x), shifted ? Keys(y).Skip(1) : Keys(y));
            Assert.Equal(x.Element("uniqueresultsversion")?.Value, y.Element("uniqueresultsversion")?.Value);
        }
    }

    [Fact]
    public void The_setting_is_remembered_and_compared()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"tableforge-fgu-{Guid.NewGuid():N}");
        try
        {
            var store = new FguExportSettingsStore(folder);
            store.Save(4, Visible);
            store.Save(5, Settings);
            var all = new FguExportSettingsStore(folder).LoadAll();
            Assert.True(all[4].VisibleD66);
            Assert.False(all[5].VisibleD66);
            Assert.Equal(Visible, all[4]);
            Assert.NotEqual(Settings, Visible);
            Assert.NotEqual(Settings.GetHashCode(), Visible.GetHashCode());
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    private static List<string> Keys(XElement table) =>
        (table.Element("tablerows")?.Elements() ?? []).Select(r => r.Element("uniqueresultkeys")?.Value ?? "").ToList();

    private static (XElement Definition, List<XElement> Tables) Read(byte[] module)
    {
        using var zip = new ZipArchive(new MemoryStream(module));
        XDocument Load(string name) { using var s = zip.GetEntry(name)!.Open(); return XDocument.Load(s); }
        var tables = Load("db.xml").Root!.Element("reference")!.Element("tables")!.Elements().ToList();
        return (Load("definition.xml").Root!, tables);
    }

    /// <summary>A random d66 table: 1–3 result sets of contiguous rows over 11–66 (some covering impossible numbers), mixed Unique.</summary>
    private static RollableTable RandomD66(Random random)
    {
        var sets = new List<ResultSet>();
        for (var s = 0; s < random.Next(1, 4); s++)
        {
            var entries = new List<TableEntry>();
            var from = 11;
            while (from <= 66)
            {
                var to = Math.Min(66, from + random.Next(0, 14));
                entries.Add(E(from, to, $"Set {s} {from}-{to}", unique: random.Next(2) == 0));
                from = to + 1;
            }
            sets.Add(new ResultSet { Name = $"Set {s}", SortOrder = s, Entries = entries });
        }
        return new RollableTable { Name = "Random d66", Dice = DiceExpression.Parse("d66"), ResultSets = sets };
    }
}
