using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TableForge.Export.Fgu;

/// <summary>
/// Names and identifiers in an FGU module. The module name is its identity (links and the Unique Results extension's used state
/// name it: <c>reference.tables.id-00042@Module</c>); a table's record id comes from its persistent Gidubba table id, never from
/// its position, name or content (spec M13, M14).
/// </summary>
public static partial class FguNames
{
    public const int MaxModuleNameLength = 100;
    public const string FallbackModuleName = "Gidubba tables";

    /// <summary>The module name a Collection gets until the person chooses another: its name, made usable as a file name.</summary>
    public static string DefaultModuleName(string? collectionName)
    {
        var safe = new StringBuilder();
        foreach (var c in Whitespace().Replace(collectionName ?? "", " ").Trim())
            safe.Append(Path.GetInvalidFileNameChars().Contains(c) || c == '@' || char.IsControl(c) ? ' ' : c);
        var name = Whitespace().Replace(safe.ToString(), " ").Trim().TrimEnd('.', ' ');
        if (name.Length > MaxModuleNameLength) name = name[..MaxModuleNameLength].TrimEnd('.', ' ');
        return name.Length == 0 ? FallbackModuleName : name;
    }

    /// <summary>Why a module name can't be used (null when it can): FGU uses it as the file name and after "@" in every link.</summary>
    public static string? ModuleNameProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The module needs a name.";
        if (name != name.Trim()) return "The module name can't start or end with a space.";
        if (name.Length > MaxModuleNameLength) return $"The module name can be at most {MaxModuleNameLength} characters.";
        if (name.Contains('@')) return "The module name can't contain \"@\": FGU links use it to name the module.";
        if (name.Any(c => char.IsControl(c) || Path.GetInvalidFileNameChars().Contains(c)))
            return "The module name can't contain \\ / : * ? \" < > | or control characters: it is also the module's file name.";
        if (name.EndsWith('.')) return "The module name can't end with a dot.";
        if (ReservedNames.Contains(name.Split('.')[0].TrimEnd(' '))) return $"\"{name}\" is a name Windows reserves.";
        return null;
    }

    /// <summary>The library node in db.xml: the module name's ASCII letters and digits, lowercase, starting with a letter.</summary>
    public static string LibraryNode(string moduleName)
    {
        var compact = new string(moduleName.ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9').ToArray());
        return compact.Length > 0 && compact[0] is >= 'a' and <= 'z' ? compact : "gidubba" + compact;
    }

    /// <summary>
    /// The record id of a table: <c>id-</c> and its database id, zero-padded to five digits (<c>id-00042</c>, like FGU's own
    /// records; spec R3). A database id is never reused in a library, so no two tables ever get the same record id.
    /// </summary>
    public static string RecordId(long tableKey) =>
        tableKey > 0 ? "id-" + tableKey.ToString("D5", CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(tableKey), "Only a saved table has a record id.");

    /// <summary>The <c>.mod</c> file name: FGU knows a module by its file name, so it is the module name itself.</summary>
    public static string FileName(string moduleName) => moduleName + ".mod";

    /// <summary>A table name as FGU shows it: one line, trimmed (line breaks and runs of spaces become one space).</summary>
    public static string TableName(string? name)
    {
        var line = Whitespace().Replace(name ?? "", " ").Trim();
        return line.Length == 0 ? "Untitled table" : line;
    }

    /// <summary>
    /// Makes names unique ignoring case, in order: the first keeps its name, later ones get " (2)", " (3)"… <c>/rollon</c> finds a
    /// table by its exact name, and the first one found wins.
    /// </summary>
    public static IReadOnlyList<string> MakeUnique(IReadOnlyList<string> names)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(names.Count);
        foreach (var name in names)
        {
            var unique = name;
            for (var n = 2; !used.Add(unique); n++) unique = $"{name} ({n})";
            result.Add(unique);
        }
        return result;
    }

    private static readonly HashSet<string> ReservedNames = new(
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })],
        StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
