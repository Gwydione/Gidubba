using TableForge.Domain;
using TableForge.Export.Fgu;

namespace TableForge.Tests;

/// <summary>
/// Random tables (1–3 result sets, mixed Unique and repeatable rows, gaps, Clamp on and off, dN/2d6/3d6/d100/modifiers and d66),
/// converted and checked against independent statements of the rules:
/// <list type="bullet">
/// <item>every roll of the dice gives in FGU (CoreRPG's lookup) what Gidubba gives, with exact probabilities, unless the report
/// warns about a gap or an end difference;</item>
/// <item>the Unique keys follow the spec's split-key reference algorithm (M9) and its format rules (M5, M6);</item>
/// <item>the written module passes the validator.</item>
/// </list>
/// </summary>
public class FguPropertyTests
{
    private static readonly string[] DiceChoices = ["d6", "d8", "2d6", "3d6", "d10", "d20", "d100", "d6+2", "2d6-1", "d12+1", "d66"];

    private static RollableTable Random(Random random, int index)
    {
        var dice = DiceExpression.Parse(DiceChoices[random.Next(DiceChoices.Length)]);
        var sets = new List<ResultSet>();
        var setCount = random.Next(1, 4);
        for (var s = 0; s < setCount; s++)
        {
            var entries = new List<TableEntry>();
            var at = dice.Min - (random.Next(4) == 0 ? random.Next(1, 3) : 0);
            var end = dice.Max + (random.Next(4) == 0 ? random.Next(1, 3) : 0);
            if (random.Next(5) == 0) at += random.Next(1, 3);   // rows start above the dice's minimum
            while (at <= end)
            {
                var width = random.Next(1, Math.Max(2, (dice.Max - dice.Min) / 3));
                var to = Math.Min(end, at + width - 1);
                entries.Add(new TableEntry { Min = at, Max = to, Text = $"T{index}S{s}R{entries.Count}", IsUnique = random.Next(3) == 0, RowKey = Guid.NewGuid() });
                at = to + 1 + (random.Next(8) == 0 ? random.Next(1, 3) : 0);   // sometimes a gap
            }
            sets.Add(new ResultSet { Name = setCount == 1 ? "" : $"Set {s + 1}", SortOrder = s, Entries = entries });
        }
        return new RollableTable { Name = $"Random {index}", Dice = dice, ResultSets = sets, ClampResultsToRange = !dice.IsD66 && random.Next(2) == 0 };
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_tables_roll_alike_carry_the_reference_split_keys_and_validate(int seed)
    {
        var random = new Random(seed);
        var sources = new List<FguSourceTable>();
        for (var i = 0; i < 150; i++)
        {
            var table = Random(random, i);
            sources.Add(new FguSourceTable(i + 1, table));
            var conversion = FguTableConverter.Convert(sources[^1], table.Name, FguNames.RecordId(i + 1), FguExportTests.Settings, _ => null);
            Assert.True(conversion.Table is not null, conversion.Report.RefusalReason);
            var fgu = conversion.Table!;

            var differs = conversion.Report.Messages.Any(m => m.Kind == FguMessageKind.Warning && m.Topic is FguTopic.Gap or FguTopic.Ends);
            if (differs) FguExportTests.AssertEquivalent(table, fgu, conversion.Covering, allowed: _ => true);
            else FguExportTests.AssertEquivalent(table, fgu, conversion.Covering);
            if (!differs) Assert.DoesNotContain(conversion.Report.Messages, m => m.Topic is FguTopic.Gap);

            // Any difference at all for a roll of the dice must have been warned about.
            var anyDifference = Values(table.Dice).Any(v =>
            {
                var g = FguTableConverter.GidubbaShows(table, v);
                var row = FguLookup.Row(fgu.Rows, table.Dice.IsD66 ? FguTableConverter.D36(v) : v);
                return row is not { } r || !g.SequenceEqual(conversion.Covering[r], ReferenceEqualityComparer.Instance);
            });
            Assert.Equal(anyDifference, differs);

            if (!table.Dice.IsD66) Assert.Equal(ReferenceKeys(table, fgu), fgu.Rows.Select(r => string.Join(" ", r.UniqueKeys)).ToList());
            foreach (var row in fgu.Rows)
            {
                Assert.All(row.UniqueKeys, k => Assert.Matches("^g[0-9a-f]{32}$", k));
                Assert.Equal(row.UniqueKeys.Distinct().Order(StringComparer.Ordinal), row.UniqueKeys);
            }
        }
        var result = FguExporter.Export(new FguExportRequest("Random", sources, FguExportTests.Settings));
        Assert.True(result.Module is not null, string.Join("\n", result.Report.Errors));
        Assert.Empty(FguModuleValidator.Validate(result.Module!, FguExportTests.Settings.ModuleName));
    }

    private static IEnumerable<int> Values(DiceExpression dice)
    {
        for (var v = dice.Min; v <= dice.Max; v++)
            if (dice.IsLegal(v)) yield return v;
    }

    /// <summary>The spec's §7 reference algorithm, as written there (rows here have no open ends).</summary>
    private static List<string> ReferenceKeys(RollableTable table, FguTable fgu)
    {
        var rows = table.ResultSets.SelectMany(s => s.Entries).ToList();
        var cuts = rows.SelectMany(r => new[] { r.Min, r.Max + 1 }).Distinct().Order().ToList();
        var result = new List<string>();
        for (var i = 0; i + 1 < cuts.Count; i++)
        {
            int a = cuts[i], b = cuts[i + 1];
            var covering = rows.Where(r => r.Min <= a && b - 1 <= r.Max).ToList();
            if (covering.Count == 0) continue;
            result.Add(string.Join(" ", covering.Where(r => r.IsUnique).Select(r => "g" + r.RowKey.ToString("N")).Distinct().Order(StringComparer.Ordinal)));
        }
        Assert.Equal(result.Count, fgu.Rows.Count);
        return result;
    }
}
