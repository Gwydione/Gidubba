using TableForge.Data;
using TableForge.Domain;
using TableForge.Export.Fgu;

namespace TableForge.Export;

/// <summary>
/// What an FGU export reads: a Collection's saved tables (keyed by their database ids, their persistent identity in this
/// library), their folder names, the names of link targets in other Collections, and the module names already used by this
/// library's other Collections. It only reads: nothing in the database is written.
/// </summary>
public static class FguExportSource
{
    /// <param name="saved">Every Collection's saved FGU settings (<see cref="FguExportSettingsStore.LoadAll"/>).</param>
    public static FguExportRequest ForCollection(AppDatabase db, Collection collection, IReadOnlyDictionary<long, FguExportSettings> saved)
    {
        var folders = db.GetFolders(collection.Id).ToDictionary(f => f.Id, f => f.Name);
        var tables = db.GetTableSummaries(collection.Id)
            .Select(s => db.LoadTable(s.Id) ?? throw new InvalidOperationException($"The table \"{s.Name}\" could not be read."))
            .ToList();
        var sources = tables.Select(t => new FguSourceTable(t.Id, t, t.FolderId is { } f && folders.TryGetValue(f, out var name) ? name : null)).ToList();

        var included = tables.Select(t => t.Id).ToHashSet();
        var others = new Dictionary<long, string>();
        foreach (var id in tables.SelectMany(t => t.ResultSets).SelectMany(s => s.Entries).Select(e => e.LinkedTableId).OfType<long>().Distinct())
            if (!included.Contains(id) && db.LoadTable(id) is { } target)
                others[id] = target.Name;

        var collections = db.GetCollections().ToDictionary(c => c.Id);
        var taken = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, settings) in saved)
            if (id != collection.Id && collections.TryGetValue(id, out var other))
                taken.TryAdd(settings.ModuleName, other.Name);

        var last = saved.GetValueOrDefault(collection.Id);
        var current = last ?? Defaults(collection.Name, taken);
        return new FguExportRequest(collection.Name, sources, current, others, last?.ModuleName, taken);
    }

    /// <summary>The Collection's name as the module name, or "Name (2)"… when another Collection already uses it.</summary>
    public static FguExportSettings Defaults(string collectionName, IReadOnlyDictionary<string, string> taken)
    {
        var settings = FguExportSettings.Defaults(collectionName);
        var name = settings.ModuleName;
        for (var n = 2; taken.ContainsKey(name); n++) name = $"{settings.ModuleName} ({n})";
        return settings with { ModuleName = name };
    }
}
