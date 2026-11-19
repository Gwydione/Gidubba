namespace TableForge.Export.Fgu;

/// <summary>
/// The row CoreRPG's table code (v5.1.15) shows for a total, as observed from its behaviour (P1 §2, the Unique Results lookup
/// specification L1–L5). Written from that description, not from CoreRPG's code. A row's end is its <c>torange</c>, or its
/// <c>fromrange</c> when <c>torange</c> is 0; the exporter always writes both.
/// <list type="number">
/// <item>No rows: none.</item>
/// <item>The first row, in order, whose range holds the total.</item>
/// <item>Otherwise the "low" row (the first with the smallest start), if the total is below its start.</item>
/// <item>Otherwise the "high" row, if the total is above its start. The high row starts as the first row; each later row whose
/// end is above the current high row's start replaces it.</item>
/// <item>Otherwise none: CoreRPG prints "Unable to find result row or column" (an interior gap).</item>
/// </list>
/// </summary>
public static class FguLookup
{
    /// <summary>The index of the row shown for <paramref name="total"/>, or null for none.</summary>
    public static int? Row(IReadOnlyList<(int From, int To)> rows, long total)
    {
        if (rows.Count == 0) return null;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].From <= total && total <= End(rows[i])) return i;

        var low = 0;
        for (var i = 1; i < rows.Count; i++)
            if (rows[i].From < rows[low].From) low = i;
        if (total < rows[low].From) return low;

        var high = 0;
        for (var i = 1; i < rows.Count; i++)
            if (End(rows[i]) > rows[high].From) high = i;
        if (total > rows[high].From) return high;
        return null;
    }

    public static int? Row(IReadOnlyList<FguRow> rows, long total) => Row(rows.Select(r => (r.From, r.To)).ToList(), total);

    private static int End((int From, int To) row) => row.To == 0 ? row.From : row.To;
}
