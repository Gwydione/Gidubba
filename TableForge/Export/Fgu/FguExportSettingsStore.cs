using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TableForge.Export.Fgu;

/// <summary>
/// The FGU export settings of each Collection (<see cref="FileName"/>, beside the database, so it belongs to this library), keyed
/// by the Collection's database id, which is never reused. Kept in its own file rather than the database so the private beta
/// needs no schema change. A missing or unreadable file, or a bad entry, gives no saved settings: it never stops an export.
/// Only a saved module writes it, so the module name remembered is the one existing FGU campaigns know.
/// </summary>
public sealed class FguExportSettingsStore(string dataFolder)
{
    public const string FileName = "fgu-export.json";
    private const int Format = 1;

    public string FilePath { get; } = Path.Combine(dataFolder, FileName);

    /// <summary>Every Collection's saved settings, by Collection id.</summary>
    public IReadOnlyDictionary<long, FguExportSettings> LoadAll()
    {
        var result = new Dictionary<long, FguExportSettings>();
        try
        {
            if (!File.Exists(FilePath)) return result;
            if (JsonNode.Parse(File.ReadAllText(FilePath)) is not JsonObject json || json["format"]?.GetValue<int>() != Format) return result;
            if (json["collections"] is not JsonObject collections) return result;
            foreach (var (key, value) in collections)
                if (long.TryParse(key, out var id) && value is JsonObject entry && Read(entry) is { } settings)
                    result[id] = settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return new Dictionary<long, FguExportSettings>();
        }
        return result;
    }

    public FguExportSettings? Load(long collectionId) => LoadAll().GetValueOrDefault(collectionId);

    /// <summary>Saves one Collection's settings, keeping the others. Throws (IO or access errors) if it can't; the old file is then left as it was.</summary>
    public void Save(long collectionId, FguExportSettings settings)
    {
        var all = LoadAll().ToDictionary();
        all[collectionId] = settings;
        var collections = new JsonObject();
        foreach (var (id, s) in all.OrderBy(x => x.Key))
            collections[id.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new JsonObject
            {
                ["moduleName"] = s.ModuleName,
                ["author"] = s.Author,
                ["category"] = s.Category,
                ["rulesets"] = new JsonArray(s.Rulesets.Select(r => (JsonNode?)JsonValue.Create(r)).ToArray()),
                ["wrapInlineDice"] = s.WrapInlineDice,
                ["visibleD66"] = s.VisibleD66,
            };
        var json = new JsonObject { ["format"] = Format, ["collections"] = collections };
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, FilePath, overwrite: true);
    }

    private static FguExportSettings? Read(JsonObject entry)
    {
        var name = entry["moduleName"]?.GetValue<string>();
        if (name is null || FguNames.ModuleNameProblem(name) is not null) return null;
        var rulesets = entry["rulesets"] is JsonArray array ? array.Select(r => r?.GetValue<string>()).OfType<string>().Where(r => r.Trim().Length > 0).ToList() : [];
        return new FguExportSettings(name,
            entry["author"]?.GetValue<string>() is { Length: > 0 } author ? author : FguExportSettings.DefaultAuthor,
            entry["category"]?.GetValue<string>() is { Length: > 0 } category ? category : FguExportSettings.DefaultCategory,
            rulesets.Count > 0 ? rulesets : FguExportSettings.DefaultRulesets,
            entry["wrapInlineDice"]?.GetValue<bool>() ?? false,
            entry["visibleD66"]?.GetValue<bool>() ?? false);
    }
}
