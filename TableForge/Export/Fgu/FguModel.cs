using System.Text;
using TableForge.Domain;

namespace TableForge.Export.Fgu;

/// <summary>
/// The person's choices for a Fantasy Grounds Unity module, remembered per Collection (<see cref="FguExportSettingsStore"/>).
/// <see cref="ModuleName"/> is the module's identity in FGU: the same name (with the same table ids) updates the same FGU
/// tables, and keeps the used state the Unique Results extension recorded for them in existing campaigns.
/// </summary>
/// <param name="Rulesets">The rulesets written into definition.xml, one <c>&lt;ruleset&gt;</c> each, in this order.</param>
/// <param name="WrapInlineDice">
/// Opt-in: dice Gidubba detects in result text ("2d6+1") are written as FGU inline rolls ("[2d6+1]"), so FGU rolls them in place.
/// Never for d66. Off by default: inline dice stay text, exactly as written.
/// </param>
/// <param name="VisibleD66">
/// Opt-in: d66 tables keep their own ranges (11–66) and are rolled in FGU as two visible d6, tens then units. Requires the Unique
/// Results extension 0.10 or later, which turns on CoreRPG's d66 handling; without it FGU rolls one 66-sided die and some results
/// look valid, so this mode does not fail safe. Off by default: d66 tables are written as d36 (the accepted export).
/// Changes no record id, table path or Unique key.
/// </param>
public sealed record FguExportSettings(string ModuleName, string Author, string Category, IReadOnlyList<string> Rulesets, bool WrapInlineDice = false,
    bool VisibleD66 = false)
{
    public const string DefaultAuthor = "Gidubba";
    public const string DefaultCategory = "Gidubba";
    public static IReadOnlyList<string> DefaultRulesets { get; } = ["CoreRPG"];

    /// <summary>The settings a Collection starts with: its own name as the module name.</summary>
    public static FguExportSettings Defaults(string collectionName) =>
        new(FguNames.DefaultModuleName(collectionName), DefaultAuthor, DefaultCategory, DefaultRulesets);

    /// <summary>"CoreRPG, ArgosaSolo" for a text box.</summary>
    public string RulesetText => string.Join(", ", Rulesets);

    /// <summary>Rulesets typed as "CoreRPG, ArgosaSolo": split at commas and semicolons, trimmed, blanks and repeats dropped.</summary>
    public static IReadOnlyList<string> ParseRulesets(string? text) =>
        (text ?? "").Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public bool Equals(FguExportSettings? other) => other is not null && ModuleName == other.ModuleName && Author == other.Author
        && Category == other.Category && Rulesets.SequenceEqual(other.Rulesets) && WrapInlineDice == other.WrapInlineDice
        && VisibleD66 == other.VisibleD66;

    public override int GetHashCode() => HashCode.Combine(ModuleName, Author, Category, RulesetText, WrapInlineDice, VisibleD66);
}

/// <summary>
/// One saved table offered for an FGU export. <paramref name="Key"/> is the table's database id: its persistent identity in this
/// Gidubba library, which its FGU record id is made from, and what a <see cref="TableEntry.LinkedTableId"/> refers to.
/// </summary>
/// <param name="FolderName">The table's folder (an FGU category), or null for Unfiled.</param>
public sealed record FguSourceTable(long Key, RollableTable Table, string? FolderName = null);

/// <summary>
/// What to export: the tables of one Collection, read from the Gidubba library. Only library-backed exports exist in this
/// beta: a <c>.tfcollection</c> file has no persistent table or row identity, so it can't keep FGU used state (§11, §14).
/// </summary>
/// <param name="OtherTableNames">Names of link targets that are not being exported (another Collection), by key.</param>
/// <param name="LastModuleName">The module name this Collection was last saved with, if any: changing it is reported.</param>
/// <param name="TakenModuleNames">Module names other Collections of this library are exported as, with that Collection's name.</param>
public sealed record FguExportRequest(
    string CollectionName,
    IReadOnlyList<FguSourceTable> Tables,
    FguExportSettings Settings,
    IReadOnlyDictionary<long, string>? OtherTableNames = null,
    string? LastModuleName = null,
    IReadOnlyDictionary<string, string>? TakenModuleNames = null);

/// <summary>One result cell: its text, and the table record a link rolls (null for none).</summary>
public sealed record FguCell(string Text, string? LinkRecord = null);

/// <summary>
/// One FGU table row. <see cref="UniqueKeys"/> is empty for a repeatable row; for a Unique row it holds the keys of every Unique
/// Gidubba row covering it, ascending, without repeats (spec M5, M6, M9).
/// </summary>
public sealed record FguRow(int From, int To, IReadOnlyList<FguCell> Cells, IReadOnlyList<string> UniqueKeys)
{
    public bool IsUnique => UniqueKeys.Count > 0;
}

/// <summary>A table exactly as it is written into db.xml.</summary>
/// <param name="Dice">The dice field: "d6", "2d6", "d36"; never empty.</param>
/// <param name="Notes">Paragraphs for the Notes tab; empty for none.</param>
public sealed record FguTable(
    long Key,
    string RecordId,
    string Name,
    string? Category,
    string Description,
    string Dice,
    int Modifier,
    IReadOnlyList<string> Labels,
    IReadOnlyList<FguRow> Rows,
    IReadOnlyList<string> Notes)
{
    public bool HasUniqueRows => Rows.Any(r => r.IsUnique);
}

public enum FguMessageKind
{
    /// <summary>Written differently from Gidubba, without changing what a roll gives.</summary>
    Conversion,

    /// <summary>Something that will behave or look different in FGU: check it.</summary>
    Warning,

    /// <summary>Information.</summary>
    Note,
}

/// <summary>What a message is about, so the review can list the tables a kind of change affects.</summary>
public enum FguTopic
{
    General,
    Name,
    D66,
    Columns,
    Gap,
    Ends,
    Brackets,
    InlineDice,
    Formatting,
    Text,
    Link,
    ManualSelection,
    Unique,
}

public sealed record FguMessage(FguMessageKind Kind, FguTopic Topic, string Text);

/// <summary>What happened to one table. An exported table has a record id; a refused one has <see cref="RefusalReason"/>.</summary>
public sealed record FguTableReport(long Key, string SourceName, string FguName, string RecordId, string? RefusalReason, IReadOnlyList<FguMessage> Messages)
{
    public bool Exported => RefusalReason is null;
    public int UniqueRows { get; init; }
    public int Links { get; init; }
    public int RolledLinks { get; init; }
    public bool HasTopic(FguTopic topic) => Messages.Any(m => m.Topic == topic);
    public bool HasWarnings => Messages.Any(m => m.Kind == FguMessageKind.Warning);

    /// <summary>How the review lists the table (and what a screen reader reads).</summary>
    public override string ToString() => Exported ? SourceName : $"{SourceName} (refused)";
}

/// <summary>
/// The whole export. <see cref="Errors"/> refuse the export as a whole (identity problems, internal errors): nothing can be saved
/// while there are any. <see cref="Warnings"/> apply to the whole module (Unique Results dependency, identity changes).
/// </summary>
public sealed record FguExportReport(
    string ModuleName,
    IReadOnlyList<FguTableReport> Tables,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> GeneralNotes)
{
    public int ExportedCount => Tables.Count(t => t.Exported);
    public int RefusedCount => Tables.Count(t => !t.Exported);
    public int UniqueTableCount => Tables.Count(t => t.Exported && t.UniqueRows > 0);
    public bool CanSave => Errors.Count == 0 && ExportedCount > 0;

    /// <summary>How many exported tables have a message about <paramref name="topic"/>.</summary>
    public int Affected(FguTopic topic) => Tables.Count(t => t.Exported && t.HasTopic(topic));

    public string ToText()
    {
        var text = new StringBuilder();
        text.Append($"Fantasy Grounds Unity export, module \"{ModuleName}\": {ExportedCount} exported, {RefusedCount} refused");
        text.Append(UniqueTableCount > 0 ? $", {UniqueTableCount} with Unique rows.\n" : ".\n");
        if (Errors.Count > 0)
        {
            text.Append("\nCannot export\n");
            foreach (var error in Errors) text.Append($"  - {error}\n");
        }
        if (Warnings.Count > 0)
        {
            text.Append("\nModule\n");
            foreach (var warning in Warnings) text.Append($"  - Warning: {warning}\n");
        }
        if (ExportedCount > 0) text.Append("\nExported\n");
        foreach (var table in Tables.Where(t => t.Exported))
        {
            var renamed = table.FguName == table.SourceName ? "" : $" → \"{table.FguName}\"";
            text.Append($"  {table.SourceName}{renamed} [{table.RecordId}]\n");
            foreach (var message in table.Messages) text.Append($"    - {Label(message.Kind)}{message.Text}\n");
        }
        if (RefusedCount > 0) text.Append("\nRefused\n");
        foreach (var table in Tables.Where(t => !t.Exported)) text.Append($"  {table.SourceName}: {table.RefusalReason}\n");
        if (GeneralNotes.Count > 0) text.Append("\nNotes\n");
        foreach (var note in GeneralNotes) text.Append($"  - {note}\n");
        return text.ToString();

        static string Label(FguMessageKind kind) => kind switch
        {
            FguMessageKind.Warning => "Warning: ",
            FguMessageKind.Note => "Note: ",
            _ => "",
        };
    }
}

/// <param name="Module">The <c>.mod</c> bytes; null when nothing can be saved (the report says why).</param>
public sealed record FguExportResult(byte[]? Module, IReadOnlyList<FguTable> Tables, FguExportReport Report);
