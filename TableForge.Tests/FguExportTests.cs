using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Xml.Linq;
using TableForge.Domain;
using TableForge.Export.Fgu;

namespace TableForge.Tests;

/// <summary>
/// The Fantasy Grounds Unity export engine (private beta): rows, splitting, d66, Unique Results fields (GIDUBBA-INTEGRATION-SPEC
/// 1.0.1), links, text protection, the module files, and the comparison with Gidubba. CoreRPG's row choice is
/// <see cref="FguLookup"/>; every exported table is checked against Gidubba's own resolution value by value, and by exact probability.
/// </summary>
public class FguExportTests
{
    internal static readonly FguExportSettings Settings = new("Test Module", "Gidubba", "Gidubba", ["CoreRPG"]);

    internal static TableEntry E(int min, int max, string text, bool unique = false, long? link = null) =>
        new() { Min = min, Max = max, Text = text, IsUnique = unique, RowKey = Guid.NewGuid(), LinkedTableId = link };

    internal static RollableTable T(string dice, params TableEntry[] entries) => new()
    {
        Name = "Test Table", Dice = DiceExpression.Parse(dice), ResultSets = [new ResultSet { Entries = [.. entries] }],
    };

    internal static RollableTable Sets(string dice, params (string Name, TableEntry[] Entries)[] sets) => new()
    {
        Name = "Test Table", Dice = DiceExpression.Parse(dice), ResultSets = sets.Select((s, i) => new ResultSet { Name = s.Name, SortOrder = i, Entries = [.. s.Entries] }).ToList(),
    };

    private static FguTableConverter.Conversion Convert(RollableTable table, FguExportSettings? settings = null, Func<long, FguLink?>? links = null) =>
        FguTableConverter.Convert(new FguSourceTable(7, table), FguNames.TableName(table.Name), "id-00007", settings ?? Settings, links ?? (_ => null));

    private static (FguTable Table, FguTableReport Report, IReadOnlyList<TableEntry?[]> Covering) Exported(RollableTable table, FguExportSettings? settings = null,
        Func<long, FguLink?>? links = null)
    {
        var c = Convert(table, settings, links);
        Assert.True(c.Table is not null, c.Report.RefusalReason);
        return (c.Table!, c.Report, c.Covering);
    }

    private static string Refused(RollableTable table)
    {
        var c = Convert(table);
        Assert.Null(c.Table);
        return c.Report.RefusalReason!;
    }

    private static string Messages(FguTableReport report) => string.Join("\n", report.Messages.Select(m => m.Text));

    // ---- Exact equivalence with Gidubba ---------------------------------------------------------------------------------

    /// <summary>The exact number of ways NdS (no modifier) gives each sum, from N to N·S.</summary>
    internal static BigInteger[] Ways(int count, int sides)
    {
        BigInteger[] ways = [BigInteger.One];
        for (var n = 0; n < count; n++)
        {
            var next = new BigInteger[ways.Length + sides - 1];
            for (var i = 0; i < ways.Length; i++)
                for (var f = 0; f < sides; f++) next[i + f] += ways[i];
            ways = next;
        }
        return ways;
    }

    /// <summary>
    /// For every legal value of the dice: FGU (CoreRPG's lookup over the written rows) shows exactly the Gidubba rows that Gidubba
    /// resolves, except where <paramref name="allowed"/> says a difference is expected (and reported). Then the exact chance of each
    /// outcome (the tuple of Gidubba rows shown) is the same both ways.
    /// </summary>
    internal static void AssertEquivalent(RollableTable table, FguTable fgu, IReadOnlyList<TableEntry?[]> covering, Func<int, bool>? allowed = null)
    {
        var dice = table.Dice;
        var gidubba = new Dictionary<string, BigInteger>();
        var fguWays = new Dictionary<string, BigInteger>();
        string Key(TableEntry?[] shown) => string.Join("|", shown.Select(e => e is null ? "-" : e.RowKey.ToString()));

        if (dice.IsD66)
        {
            Assert.Equal("d36", fgu.Dice);
            for (var v = 11; v <= 66; v++)
            {
                if (!dice.IsLegal(v)) continue;
                var g = FguTableConverter.GidubbaShows(table, v);
                var row = FguLookup.Row(fgu.Rows, FguTableConverter.D36(v));
                var f = row is { } r ? covering[r] : [];
                if (allowed?.Invoke(v) != true) Assert.True(Key(g) == Key(f), $"d66 {v}: Gidubba {Key(g)} vs FGU {Key(f)}");
                gidubba[Key(g)] = gidubba.GetValueOrDefault(Key(g)) + 1;
                fguWays[Key(f)] = fguWays.GetValueOrDefault(Key(f)) + 1;
            }
        }
        else
        {
            Assert.Equal(dice.Modifier, fgu.Modifier);
            var ways = Ways(dice.Count, dice.Sides);
            for (var s = 0; s < ways.Length; s++)
            {
                var v = dice.Count + s + dice.Modifier;
                var g = FguTableConverter.GidubbaShows(table, v);
                var row = FguLookup.Row(fgu.Rows, v);
                var f = row is { } r ? covering[r] : [];
                if (allowed?.Invoke(v) != true) Assert.True(Key(g) == Key(f), $"{v}: Gidubba {Key(g)} vs FGU {Key(f)}");
                gidubba[Key(g)] = gidubba.GetValueOrDefault(Key(g)) + ways[s];
                fguWays[Key(f)] = fguWays.GetValueOrDefault(Key(f)) + ways[s];
            }
        }
        if (allowed is null) Assert.Equal(gidubba.OrderBy(x => x.Key), fguWays.OrderBy(x => x.Key));
    }

    // ---- Rows, dice and weights -------------------------------------------------------------------------------------

    [Fact]
    public void A_weighted_d100_table_keeps_its_rows_dice_and_exact_probabilities()
    {
        var table = T("d100", E(1, 40, "Rusted nails"), E(41, 70, "Rope"), E(71, 85, "Oil"), E(86, 95, "Cup"), E(96, 99, "Compass"), E(100, 100, "Star chart"));
        var (fgu, report, covering) = Exported(table);
        Assert.Equal("d100", fgu.Dice);
        Assert.Equal(0, fgu.Modifier);
        Assert.Equal([(1, 40), (41, 70), (71, 85), (86, 95), (96, 99), (100, 100)], fgu.Rows.Select(r => (r.From, r.To)));
        Assert.Equal(["Result"], fgu.Labels);
        Assert.All(fgu.Rows, r => Assert.Empty(r.UniqueKeys));
        Assert.Empty(report.Messages);
        AssertEquivalent(table, fgu, covering);
        Assert.Equal([0.40, 0.30, 0.15, 0.10, 0.04, 0.01], FguTableConverter.RowProbabilities(fgu.Rows, table.Dice).Select(p => Math.Round(p, 10)));
    }

    [Theory]
    [InlineData("2d6")]
    [InlineData("3d6")]
    [InlineData("2d6+1")]
    [InlineData("d20-2")]
    [InlineData("3d8+4")]
    public void Non_uniform_and_modified_dice_are_written_as_dice_plus_mod_and_match_exactly(string diceText)
    {
        var dice = DiceExpression.Parse(diceText);
        var third = (dice.Max - dice.Min) / 3;
        var table = T(diceText, E(dice.Min, dice.Min + third, "Low"), E(dice.Min + third + 1, dice.Max - third, "Middle", unique: true), E(dice.Max - third + 1, dice.Max, "High"));
        var (fgu, _, covering) = Exported(table);
        Assert.Equal(FguTableConverter.DiceText(dice), fgu.Dice);
        Assert.Equal(dice.Modifier, fgu.Modifier);
        AssertEquivalent(table, fgu, covering);
    }

    [Fact]
    public void Open_ended_rows_end_at_the_dice_bounds_and_match_even_with_a_modifier()
    {
        var table = T("d20", new TableEntry { Min = RangeBounds.OpenBelow, Max = 1, Text = "Breaks", RowKey = Guid.NewGuid() },
            E(2, 19, "Holds"), new TableEntry { Min = 20, Max = RangeBounds.OpenAbove, Text = "Shines", RowKey = Guid.NewGuid() });
        var (fgu, report, covering) = Exported(table);
        Assert.Equal([(1, 1), (2, 19), (20, 20)], fgu.Rows.Select(r => (r.From, r.To)));
        AssertEquivalent(table, fgu, covering);
        Assert.DoesNotContain(report.Messages, m => m.Topic == FguTopic.Ends);   // beyond the dice FGU's end rows are exactly the open rows
        foreach (var total in new[] { -5, 0, 25, 40 })
            Assert.Equal(FguTableConverter.GidubbaShows(table, total), covering[FguLookup.Row(fgu.Rows, total)!.Value]);
    }

    // ---- Several result sets: split rows and keys (spec §7) ------------------------------------------------------------

    private static readonly Guid Ferryman = Guid.Parse("c109b04c-0f05-101f-29c0-add94d5a0018");
    private static readonly Guid Widow = Guid.Parse("051b62e3-2011-68f2-38c0-3d14af8fb652");
    private static readonly Guid OldPier = Guid.Parse("f320cde3-bd24-3a3f-cf7d-9b5abd767818");

    internal static RollableTable Strangers() => new()
    {
        Name = "Strangers",
        Dice = DiceExpression.Parse("d6"),
        ResultSets =
        [
            new ResultSet { Name = "Who", Entries = [
                new TableEntry { Min = 1, Max = 3, Text = "Ferryman", IsUnique = true, RowKey = Ferryman },
                new TableEntry { Min = 4, Max = 6, Text = "Widow", IsUnique = true, RowKey = Widow }] },
            new ResultSet { Name = "Where", SortOrder = 1, Entries = [
                new TableEntry { Min = 1, Max = 2, Text = "Old pier", IsUnique = true, RowKey = OldPier },
                new TableEntry { Min = 3, Max = 6, Text = "Salt flats", RowKey = Guid.NewGuid() }] },
        ],
    };

    [Fact]
    public void Split_rows_share_the_keys_of_every_Unique_row_covering_them_exactly_as_the_spec_example()
    {
        var table = Strangers();
        var (fgu, report, covering) = Exported(table);
        Assert.Equal(["Who", "Where"], fgu.Labels);
        Assert.Equal([(1, 2), (3, 3), (4, 6)], fgu.Rows.Select(r => (r.From, r.To)));
        Assert.Equal([["Ferryman", "Old pier"], ["Ferryman", "Salt flats"], ["Widow", "Salt flats"]], fgu.Rows.Select(r => r.Cells.Select(c => c.Text).ToArray()));
        Assert.Equal(["gc109b04c0f05101f29c0add94d5a0018 gf320cde3bd243a3fcf7d9b5abd767818", "gc109b04c0f05101f29c0add94d5a0018", "g051b62e3201168f238c03d14af8fb652"],
            fgu.Rows.Select(r => string.Join(" ", r.UniqueKeys)));
        Assert.Contains("split", Messages(report));
        AssertEquivalent(table, fgu, covering);

        // The table record matches the spec's example 4 (§16.4) field for field.
        var record = TableRecord(Module([new FguSourceTable(104, table)], Settings with { ModuleName = "Gidubba Example" }), "id-00104");
        Assert.Equal("d6", record.Element("dice")!.Value);
        Assert.Equal("2", record.Element("resultscols")!.Value);
        Assert.Equal("1", record.Element("uniqueresultsversion")!.Value);
        var rows = record.Element("tablerows")!.Elements().ToList();
        Assert.Equal(["id-00001", "id-00002", "id-00003"], rows.Select(r => r.Name.LocalName));
        Assert.All(rows, r => Assert.Equal(("number", "1"), (r.Element("uniqueresult")!.Attribute("type")!.Value, r.Element("uniqueresult")!.Value)));
        Assert.All(rows, r => Assert.Equal("string", r.Element("uniqueresultkeys")!.Attribute("type")!.Value));
    }

    [Fact]
    public void A_set_with_no_row_somewhere_gives_an_empty_cell_there_and_the_review_says_so()
    {
        var table = Sets("d6", ("Who", [E(1, 6, "Anyone")]), ("Where", [E(1, 2, "Pier"), E(5, 6, "Flats")]));
        var (fgu, report, covering) = Exported(table);
        Assert.Equal([(1, 2), (3, 4), (5, 6)], fgu.Rows.Select(r => (r.From, r.To)));
        Assert.Equal("", fgu.Rows[1].Cells[1].Text);
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.Columns && m.Text.Contains("rolls of 3–4") && m.Text.Contains("\"Where\" has no row"));
        AssertEquivalent(table, fgu, covering);
    }

    [Fact]
    public void Mixed_tables_put_the_Unique_fields_on_Unique_rows_only()
    {
        var table = T("d10", E(1, 5, "Wolves"), E(6, 8, "Old hermit", unique: true), E(9, 9, "Lost caravan", unique: true), E(10, 10, "Dragon", unique: true));
        var record = TableRecord(Module([new FguSourceTable(102, table)]), "id-00102");
        var rows = record.Element("tablerows")!.Elements().ToList();
        Assert.Null(rows[0].Element("uniqueresult"));
        Assert.Null(rows[0].Element("uniqueresultkeys"));
        for (var i = 1; i < 4; i++)
            Assert.Equal(FguTableConverter.UniqueKey(table.ResultSets[0].Entries[i].RowKey), rows[i].Element("uniqueresultkeys")!.Value);
        Assert.Matches("^g[0-9a-f]{32}$", rows[1].Element("uniqueresultkeys")!.Value);
    }

    [Fact]
    public void A_table_without_Unique_rows_has_no_Unique_fields_at_all()
    {
        var bytes = Module([new FguSourceTable(1, T("d6", E(1, 3, "A"), E(4, 6, "B")))]);
        var db = Db(bytes);
        Assert.Empty(db.Descendants("uniqueresult"));
        Assert.Empty(db.Descendants("uniqueresultkeys"));
        Assert.Empty(db.Descendants("uniqueresultsversion"));
        Assert.DoesNotContain(FguTableConverter.UniqueNote, string.Join(" ", db.Descendants("p").Select(p => p.Value)));
    }

    [Fact]
    public void A_very_unlikely_Unique_row_is_warned_about_and_a_likely_one_is_not()
    {
        var rare = Exported(T("3d6", E(3, 3, "Crown", unique: true), E(4, 18, "Dust"))).Report;
        Assert.Contains(rare.Messages, m => m.Topic == FguTopic.Unique && m.Kind == FguMessageKind.Warning && m.Text.Contains("1,000 rerolls"));
        var common = Exported(T("d100", E(1, 1, "Crown", unique: true), E(2, 100, "Dust"))).Report;   // 1 % is above 0.7 %
        Assert.DoesNotContain(common.Messages, m => m.Text.Contains("1,000 rerolls"));
    }

    // ---- d66 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_d66_table_becomes_a_d36_table_with_d66_labels_and_exact_odds()
    {
        var table = T("d66", E(11, 16, "Mill"), E(21, 23, "Candles", unique: true), E(24, 26, "Two people"), E(31, 46, "Nothing"), E(51, 56, "Toll"), E(61, 66, "Road"));
        var (fgu, report, covering) = Exported(table);
        Assert.Equal("d36", fgu.Dice);
        Assert.Equal([(1, 6), (7, 9), (10, 12), (13, 24), (25, 30), (31, 36)], fgu.Rows.Select(r => (r.From, r.To)));
        Assert.Equal("d66 11–16 · Mill", fgu.Rows[0].Cells[0].Text);
        Assert.Equal("d66 31–46 · Nothing", fgu.Rows[3].Cells[0].Text);
        Assert.Single(fgu.Rows[1].UniqueKeys);
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.D66 && m.Text.StartsWith(FguTableConverter.D66ReviewNote));
        Assert.Contains(FguTableConverter.D66Note, fgu.Notes);
        AssertEquivalent(table, fgu, covering);
        Assert.All(FguTableConverter.RowProbabilities(fgu.Rows, table.Dice).Zip(fgu.Rows), x => Assert.Equal((x.Second.To - x.Second.From + 1) / 36.0, x.First, 12));
    }

    [Fact]
    public void A_d66_row_of_impossible_numbers_is_left_out_and_reported()
    {
        var (fgu, report, _) = Exported(T("d66", E(11, 16, "A"), E(17, 20, "Impossible"), E(21, 66, "B")));
        Assert.Equal(2, fgu.Rows.Count);
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.D66 && m.Text.Contains("covers no result a d66 can roll"));
    }

    // ---- Gaps and ends: reported, never filled -------------------------------------------------------------------------

    [Fact]
    public void An_interior_gap_is_reported_as_FGUs_error_line_and_no_row_is_added()
    {
        var table = T("d10", E(1, 4, "Low"), E(6, 10, "High"));
        var (fgu, report, covering) = Exported(table);
        Assert.Equal(2, fgu.Rows.Count);
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.Gap && m.Text.Contains("a roll of 5") && m.Text.Contains("Unable to find result row or column"));
        Assert.Null(FguLookup.Row(fgu.Rows, 5));
        AssertEquivalent(table, fgu, covering, allowed: v => v == 5);
    }

    [Fact]
    public void Without_Clamp_rolls_the_rows_dont_cover_are_reported_and_with_Clamp_they_match()
    {
        var table = T("d10", E(3, 4, "Low"), E(5, 9, "High"));
        var (_, report, _) = Exported(table);
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.Ends && m.Text.StartsWith("Rolls of 1–2") && m.Text.Contains("\"Low\""));
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.Ends && m.Text.StartsWith("A roll of 10") && m.Text.Contains("\"High\""));

        table.ClampResultsToRange = true;
        var (fgu, clamped, covering) = Exported(table);
        Assert.DoesNotContain(clamped.Messages, m => m.Topic == FguTopic.Ends);
        AssertEquivalent(table, fgu, covering);
    }

    [Fact]
    public void Modified_totals_beyond_the_dice_are_explained_once_for_the_module_not_per_table()
    {
        var (_, report, _) = Exported(T("d6", E(1, 3, "A"), E(4, 6, "B")));
        Assert.Empty(report.Messages);
        var result = Export([new(1, T("d6", E(1, 3, "A"), E(4, 6, "B"))), new(2, Named("Other", T("2d6", E(2, 12, "C"))))]);
        Assert.Equal([FguExporter.ModifierWarning], result.Report.Warnings);
        Assert.Contains("Clamp to Range", FguExporter.ModifierWarning);
    }

    // ---- Refusals ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Overlapping_backwards_and_empty_tables_are_refused()
    {
        Assert.Contains("overlap", Refused(T("d6", E(1, 4, "A"), E(3, 6, "B"))));
        Assert.Contains("runs backwards", Refused(T("d6", new TableEntry { Min = 5, Max = 2, Text = "X" })));
        Assert.Equal("It has no rows.", Refused(new RollableTable { Name = "Empty", Dice = DiceExpression.Parse("d6") }));
    }

    [Fact]
    public void A_Unique_row_without_a_row_key_refuses_the_whole_export_and_two_rows_sharing_a_key_refuse_the_table()
    {
        var keyless = T("d6", E(1, 3, "A"), new TableEntry { Min = 4, Max = 6, Text = "B", IsUnique = true });
        var c = Convert(keyless);
        Assert.Null(c.Table);
        Assert.NotNull(c.IdentityError);
        var result = FguExporter.Export(new FguExportRequest("C", [new FguSourceTable(1, keyless), new FguSourceTable(2, T("d6", E(1, 6, "Fine")))], Settings));
        Assert.Null(result.Module);
        Assert.Contains(result.Report.Errors, e => e.Contains("no row key"));

        var key = Guid.NewGuid();
        var shared = T("d6", new TableEntry { Min = 1, Max = 3, Text = "A", RowKey = key, IsUnique = true }, new TableEntry { Min = 4, Max = 6, Text = "B", RowKey = key, IsUnique = true });
        Assert.Contains("same row key", Refused(shared));
    }

    // ---- Text -------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("[1d6]")]
    [InlineData("Exhausted [-1]")]
    [InlineData("[2x] two")]
    [InlineData("[Some Table]")]
    [InlineData("[[1d6]]")]
    [InlineData("a [b] c [d] e")]
    [InlineData("[ open, then [2d6] closed]")]
    public void Every_authored_bracket_tag_starts_with_the_protector_so_CoreRPG_keeps_it_literal(string text)
    {
        var written = FguText.Prepare(text, wrapInlineDice: false, out var changes);
        Assert.True(changes.Protected > 0);
        Assert.All(FguText.Tags(written), t => Assert.Equal(FguText.Protector, t.Inside[0]));
        Assert.Equal(text, written.Replace(FguText.Protector.ToString(), ""));   // nothing else changes
    }

    [Theory]
    [InlineData("No brackets here")]
    [InlineData("[] empty")]
    [InlineData("Unclosed [ bracket")]
    [InlineData("Closing ] only")]
    public void Text_without_a_tag_is_written_unchanged(string text)
    {
        Assert.Equal(text, FguText.Prepare(text, false, out var changes));
        Assert.Equal(0, changes.Protected);
    }

    [Fact]
    public void Inline_dice_stay_text_by_default_and_the_opt_in_wraps_them_but_never_d66_or_dice_inside_brackets()
    {
        const string text = "Find 2d6+1 coins and d66 rumours [roll 1d4] then d8";
        Assert.Equal(text.Replace("[", "[" + FguText.Protector), FguText.Prepare(text, false, out var off));
        Assert.Equal((0, 4), (off.Wrapped, off.Detected));

        var on = FguText.Prepare(text, true, out var changes);
        Assert.Equal($"Find [2d6+1] coins and d66 rumours [{FguText.Protector}roll 1d4] then [1d8]", on);
        Assert.Equal((2, 1, 1), (changes.Wrapped, changes.KeptD66, changes.KeptInBrackets));
        var tags = FguText.Tags(on);
        Assert.Equal(["2d6+1", FguText.Protector + "roll 1d4", "1d8"], tags.Select(t => t.Inside));
    }

    [Fact]
    public void A_wrapped_roll_an_unclosed_authored_bracket_would_swallow_stays_text()
    {
        var on = FguText.Prepare("Pay [ then 2d6", true, out var changes);
        Assert.Equal("Pay [ then 2d6", on);
        Assert.Equal((0, 1), (changes.Wrapped, changes.KeptInBrackets));
    }

    [Fact]
    public void Control_characters_xml_cant_hold_are_removed_and_reported_and_line_breaks_are_kept()
    {
        var (fgu, report, _) = Exported(T("d6", E(1, 3, "Bell\u0007 rings\r\ntwice"), E(4, 6, "Ok")));
        Assert.Equal("Bell rings\ntwice", fgu.Rows[0].Cells[0].Text);
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.Text);
    }

    [Fact]
    public void Lost_formatting_and_empty_results_are_warned_about()
    {
        var bold = E(1, 3, "Bold words");
        bold.Styles = TextStyles.FromRuns([new StyleRun(0, 4, TextStyle.Bold)], bold.Text.Length);
        var (_, report, _) = Exported(T("d6", bold, E(4, 6, "")));
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.Formatting && m.Kind == FguMessageKind.Warning);
        Assert.Contains(report.Messages, m => m.Topic == FguTopic.Text && m.Text.Contains("no text"));
    }

    // ---- Links ---------------------------------------------------------------------------------------------------------

    private static FguExportResult Export(IEnumerable<FguSourceTable> tables, FguExportSettings? settings = null, IReadOnlyDictionary<long, string>? others = null) =>
        FguExporter.Export(new FguExportRequest("Collection", tables.ToList(), settings ?? Settings, others));

    private static FguCell Cell(FguExportResult result, long key, int row = 0) => result.Tables.Single(t => t.Key == key).Rows[row].Cells[0];

    private static RollableTable Named(string name, RollableTable table)
    {
        table.Name = name;
        return table;
    }

    [Fact]
    public void A_link_to_a_table_in_the_module_is_a_resultlink_with_a_module_qualified_record()
    {
        var result = Export([new(10, Named("Hoard", T("d4", E(1, 4, "Trinket", link: 11)))), new(11, Named("Trinkets", T("d3", E(1, 3, "Bone dice", unique: true))))]);
        Assert.Equal(new FguCell("Trinket", "reference.tables.id-00011@Test Module"), Cell(result, 10));
        Assert.Equal(1, result.Report.Tables[0].RolledLinks);
    }

    [Fact]
    public void Links_to_and_from_manual_selection_tables_are_text()
    {
        var manual = Named("Depth", T("d4", E(1, 4, "Shallows", link: 1)));
        manual.IsManualSelection = true;
        var result = Export([new(1, Named("Rooms", T("d6", E(1, 6, "Go deeper", link: 2)))), new(2, manual)]);
        Assert.Equal(new FguCell("Go deeper\n→ Depth"), Cell(result, 1));
        Assert.Equal(new FguCell("Shallows\n→ Rooms"), Cell(result, 2));
        Assert.Contains(result.Report.Tables[1].Messages, m => m.Topic == FguTopic.ManualSelection);
        Assert.Contains(FguTableConverter.ManualSelectionNote, result.Tables[1].Notes);
    }

    [Fact]
    public void Self_links_and_loops_are_text_even_on_Unique_tables_while_a_chain_without_a_loop_is_rolled()
    {
        var result = Export([
            new(1, Named("Self", T("d6", E(1, 6, "Again", unique: true, link: 1)))),
            new(2, Named("Ping", T("d6", E(1, 6, "To pong", link: 3)))),
            new(3, Named("Pong", T("d6", E(1, 6, "To ping", link: 2)))),
            new(4, Named("Start", T("d6", E(1, 6, "Into the loop", link: 2)))),
        ]);
        Assert.Equal(new FguCell("Again\n→ Self"), Cell(result, 1));
        Assert.Equal(new FguCell("To pong\n→ Pong"), Cell(result, 2));
        Assert.Equal(new FguCell("To ping\n→ Ping"), Cell(result, 3));
        Assert.Equal("reference.tables.id-00002@Test Module", Cell(result, 4).LinkRecord);   // reaches the loop, but never comes back to Start
        Assert.Contains(result.Report.Tables[0].Messages, m => m.Topic == FguTopic.Link && m.Text.Contains("leads back here"));
        AssertNoRolledCycle(result);
    }

    internal static void AssertNoRolledCycle(FguExportResult result)
    {
        var edges = result.Tables.ToDictionary(t => t.RecordId, t => t.Rows.SelectMany(r => r.Cells).Select(c => c.LinkRecord).OfType<string>()
            .Select(r => r["reference.tables.".Length..r.IndexOf('@')]).ToHashSet());
        foreach (var start in edges.Keys)
        {
            var seen = new HashSet<string>();
            var stack = new Stack<string>(edges[start]);
            while (stack.TryPop(out var at))
            {
                Assert.NotEqual(start, at);
                if (seen.Add(at)) foreach (var n in edges[at]) stack.Push(n);
            }
        }
    }

    [Fact]
    public void Links_outside_the_module_missing_unresolved_or_to_refused_tables_are_text_with_warnings()
    {
        var unresolved = E(5, 6, "Unknown");
        unresolved.UnresolvedLinkName = "Lost Table";
        var result = Export([
            new(1, Named("Links", T("d6", E(1, 2, "Other", link: 99), E(3, 3, "Gone", link: 98), E(4, 4, "Broken", link: 2), unresolved))),
            new(2, Named("Broken", T("d6", E(1, 4, "A"), E(3, 6, "B")))),
        ], others: new Dictionary<long, string> { [99] = "Elsewhere" });
        var cells = result.Tables[0].Rows.Select(r => r.Cells[0]).ToList();
        Assert.Equal(["Other\n→ Elsewhere (not included in this export)", "Gone\n→ (missing table)", "Broken\n→ Broken (not included in this export)",
            "Unknown\n→ Lost Table (unresolved link)"], cells.Select(c => c.Text));
        Assert.All(cells, c => Assert.Null(c.LinkRecord));
        Assert.Equal(4, result.Report.Tables[0].Messages.Count(m => m.Topic == FguTopic.Link && m.Kind == FguMessageKind.Warning));
        Assert.False(result.Report.Tables[1].Exported);
    }

    // ---- The module files ------------------------------------------------------------------------------------------

    internal static byte[] Module(IReadOnlyList<FguSourceTable> tables, FguExportSettings? settings = null)
    {
        var result = FguExporter.Export(new FguExportRequest("Collection", tables, settings ?? Settings));
        Assert.True(result.Module is not null, string.Join("\n", result.Report.Errors));
        return result.Module!;
    }

    internal static XDocument Db(byte[] module) => Entry(module, "db.xml");

    internal static XDocument Entry(byte[] module, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(module));
        using var stream = zip.GetEntry(name)!.Open();
        return XDocument.Load(stream);
    }

    internal static XElement TableRecord(byte[] module, string id) =>
        Db(module).Root!.Element("reference")!.Element("tables")!.Descendants(id).First();

    [Fact]
    public void The_module_is_a_zip_of_exactly_definition_and_db_xml_in_utf8_without_a_byte_order_mark()
    {
        var module = Module([new FguSourceTable(3, T("d6", E(1, 6, "Anything")))]);
        using var zip = new ZipArchive(new MemoryStream(module));
        Assert.Equal(["definition.xml", "db.xml"], zip.Entries.Select(e => e.FullName));
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            var data = bytes.ToArray();
            Assert.False(data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF);
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", Encoding.UTF8.GetString(data));
        }
        Assert.Empty(FguModuleValidator.Validate(module, Settings.ModuleName));
    }

    [Fact]
    public void Definition_xml_carries_the_settings_and_one_ruleset_tag_each()
    {
        var settings = new FguExportSettings("Argosa Tables", "Someone", "Solo", ["CoreRPG", "ArgosaSolo"]);
        var definition = Entry(Module([new FguSourceTable(3, T("d6", E(1, 6, "Anything")))], settings), "definition.xml").Root!;
        Assert.Equal(("4.7", "20241002", "1|CoreRPG:8"), (definition.Attribute("version")!.Value, definition.Attribute("dataversion")!.Value, definition.Attribute("release")!.Value));
        Assert.Equal(["Argosa Tables", "Argosa Tables", "Solo", "Someone"], ((string[])["name", "displayname", "category", "author"]).Select(n => definition.Element(n)!.Value));
        Assert.Equal(["CoreRPG", "ArgosaSolo"], definition.Elements("ruleset").Select(r => r.Value));
    }

    [Fact]
    public void Tables_are_read_only_reference_data_grouped_by_folder_with_typed_fields()
    {
        var table = Named("Weather & <Signs>", T("d6", E(1, 2, "Clear “skies” & sun"), E(3, 6, "Ærwyn’s storm\nat night")));
        table.Description = "When the wind turns.\nSecond line.";
        var db = Db(Module([new FguSourceTable(5, table, "Travel"), new FguSourceTable(6, Named("Loose", T("d4", E(1, 4, "x"))))]));
        var library = db.Root!.Element("library")!.Elements().Single();
        Assert.Equal(("testmodule", "true"), (library.Name.LocalName, library.Attribute("static")!.Value));
        var reference = db.Root.Element("reference")!;
        Assert.Equal("true", reference.Attribute("static")!.Value);
        var tables = reference.Element("tables")!;
        Assert.NotNull(tables.Element("id-00006"));   // Unfiled: directly under tables
        var category = tables.Element("category")!;
        Assert.Equal("Travel", category.Attribute("name")!.Value);
        var record = category.Element("id-00005")!;
        foreach (var (field, type) in new[] { ("name", "string"), ("description", "string"), ("dice", "dice"), ("mod", "number"), ("resultscols", "number"),
                     ("labelcol1", "string"), ("locked", "number") })
            Assert.Equal(type, record.Element(field)!.Attribute("type")!.Value);
        Assert.Equal("Weather & <Signs>", record.Element("name")!.Value);
        Assert.Equal("When the wind turns.\nSecond line.", record.Element("description")!.Value);
        var cells = record.Descendants("result").Select(r => r.Value).ToList();
        Assert.Equal(["Clear “skies” & sun", "Ærwyn’s storm\nat night"], cells);
        var row = record.Element("tablerows")!.Element("id-00001")!;
        Assert.Equal(("number", "number"), (row.Element("fromrange")!.Attribute("type")!.Value, row.Element("torange")!.Attribute("type")!.Value));
        var link = row.Descendants("resultlink").Single();
        Assert.Equal("windowreference", link.Attribute("type")!.Value);
        Assert.Equal(("", ""), (link.Element("class")!.Value, link.Element("recordname")!.Value));
        Assert.Null(record.Element("output"));   // chat
    }

    [Fact]
    public void Result_cells_are_zero_padded_in_column_order()
    {
        var table = Sets("d6", Enumerable.Range(1, 12).Select(i => ($"Set {i}", new[] { E(1, 6, $"Cell {i}") })).ToArray());
        var row = TableRecord(Module([new FguSourceTable(1, table)]), "id-00001").Element("tablerows")!.Elements().Single();
        Assert.Equal(Enumerable.Range(1, 12).Select(FguModuleWriter.NodeId), row.Element("results")!.Elements().Select(c => c.Name.LocalName));
        Assert.Equal(Enumerable.Range(1, 12).Select(i => $"Cell {i}"), row.Element("results")!.Elements().Select(c => c.Element("result")!.Value));
    }

    [Fact]
    public void The_same_tables_and_settings_always_give_the_same_bytes()
    {
        FguSourceTable[] Build() => [new(1, Strangers()), new(2, Named("Two", T("2d6", E(2, 6, "a [b]"), E(7, 12, "c", unique: true))), "Folder")];
        var first = Build();
        var second = first.Select(t => t with { }).ToArray();
        Assert.Equal(Module(first), Module(second));
    }

    [Fact]
    public void Used_results_are_never_written()
    {
        var db = Db(Module([new FguSourceTable(1, Strangers())]));
        Assert.Empty(db.Descendants("uniqueresults"));
        Assert.DoesNotContain(db.Descendants(), e => e.Name.LocalName.Contains("used", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(db.Descendants(), e => e.Name.LocalName.StartsWith("card", StringComparison.Ordinal) || e.Name.LocalName == "usecardtable");
    }

    // ---- The validator catches what it should ------------------------------------------------------------------------

    private static byte[] Tamper(byte[] module, Action<XDocument> change)
    {
        var db = Db(module);
        var definition = Entry(module, "definition.xml");
        change(db);
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var (name, doc) in new[] { ("definition.xml", definition), ("db.xml", db) })
            {
                using var output = zip.CreateEntry(name).Open();
                doc.Save(output);
            }
        }
        return stream.ToArray();
    }

    [Fact]
    public void The_validator_rejects_wrong_types_keys_order_card_fields_used_state_and_broken_links()
    {
        var good = Module([new FguSourceTable(1, Strangers()), new FguSourceTable(2, Named("Hoard", T("d4", E(1, 4, "x", link: 1))))]);
        Assert.Empty(FguModuleValidator.Validate(good, Settings.ModuleName));

        void Rejects(string expect, Action<XDocument> change)
        {
            var errors = FguModuleValidator.Validate(Tamper(good, change), Settings.ModuleName);
            Assert.True(errors.Any(e => e.Contains(expect)), $"expected \"{expect}\" in: {string.Join(" | ", errors)}");
        }

        Rejects("uniqueresult that isn't the number 1", d => d.Descendants("uniqueresult").First().SetAttributeValue("type", "string"));
        Rejects("isn't g and 32", d => d.Descendants("uniqueresultkeys").First().Value = "id-00001");
        Rejects("single-spaced, ascending", d =>
        {
            var k = d.Descendants("uniqueresultkeys").First();
            k.Value = string.Join(" ", k.Value.Split(' ').Reverse());
        });
        Rejects("aren't next to each other", d => d.Descendants("uniqueresultkeys").First().Value = d.Descendants("uniqueresultkeys").Last().Value);
        Rejects("Basic Card Tables", d => d.Descendants("id-00001").First(e => e.Element("tablerows") is not null).Add(new XElement("usecardtable", new XAttribute("type", "number"), "1")));
        Rejects("used Unique results", d => d.Root!.Add(new XElement("uniqueresults")));
        Rejects("isn't a table in this module", d => d.Descendants("recordname").First(r => r.Value.StartsWith("reference.", StringComparison.Ordinal)).Value = "reference.tables.id-09999@Test Module");
        Rejects("overlaps", d => d.Descendants("fromrange").ElementAt(1).Value = "1");
    }

    // ---- Names ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Same_named_tables_get_distinct_FGU_names_and_a_warning()
    {
        var result = Export([new(1, Named("Loot", T("d6", E(1, 6, "a")))), new(2, Named("loot", T("d6", E(1, 6, "b"))))]);
        Assert.Equal(["Loot", "loot (2)"], result.Tables.Select(t => t.Name));
        Assert.Contains(result.Report.Tables[1].Messages, m => m.Topic == FguTopic.Name && m.Kind == FguMessageKind.Warning);
    }

    [Theory]
    [InlineData("", "needs a name")]
    [InlineData(" Padded", "start or end")]
    [InlineData("A@B", "\"@\"")]
    [InlineData("A/B", "file name")]
    [InlineData("CON", "reserves")]
    public void Unusable_module_names_refuse_the_export(string name, string expect)
    {
        var result = Export([new(1, T("d6", E(1, 6, "a")))], Settings with { ModuleName = name });
        Assert.Null(result.Module);
        Assert.Contains(result.Report.Errors, e => e.Contains(expect));
    }

    [Fact]
    public void A_module_name_another_Collection_uses_refuses_the_export_and_a_changed_name_is_warned_about()
    {
        var tables = new List<FguSourceTable> { new(1, T("d6", E(1, 6, "a"))) };
        var clash = FguExporter.Export(new FguExportRequest("Mine", tables, Settings, TakenModuleNames: new Dictionary<string, string> { ["test module"] = "Theirs" }));
        Assert.Null(clash.Module);
        Assert.Contains(clash.Report.Errors, e => e.Contains("\"Theirs\"") && e.Contains("M13"));

        var renamed = FguExporter.Export(new FguExportRequest("Mine", tables, Settings, LastModuleName: "Old Name"));
        Assert.NotNull(renamed.Module);
        Assert.Contains(renamed.Report.Warnings, w => w.Contains("\"Old Name\""));
    }

    [Fact]
    public void Unique_tables_bring_the_extension_and_same_library_warnings_once_and_ordinary_ones_dont()
    {
        var unique = Export([new(1, Strangers()), new(2, Named("Also", T("d4", E(1, 4, "u", unique: true))))]);
        Assert.Equal([FguExporter.ExtensionWarning, FguExporter.LibraryWarning, FguExporter.ModifierWarning], unique.Report.Warnings);
        Assert.All(unique.Tables, t => Assert.Contains(FguTableConverter.UniqueNote, t.Notes));
        Assert.Equal([FguExporter.ModifierWarning], Export([new(1, T("d6", E(1, 6, "a")))]).Report.Warnings);
    }

    [Fact]
    public void Record_ids_come_from_the_table_identity_and_are_valid_node_names()
    {
        Assert.Equal("id-00042", FguNames.RecordId(42));
        Assert.Equal("id-123456", FguNames.RecordId(123456));
        Assert.Throws<ArgumentOutOfRangeException>(() => FguNames.RecordId(0));
        Assert.Equal("gidubba2d6dungeon", FguNames.LibraryNode("2D6 Dungeon"));
        var unsaved = FguExporter.Export(new FguExportRequest("C", [new FguSourceTable(0, T("d6", E(1, 6, "a")))], Settings));
        Assert.Null(unsaved.Module);
        Assert.Contains(unsaved.Report.Errors, e => e.Contains("saved identity"));
    }
}
