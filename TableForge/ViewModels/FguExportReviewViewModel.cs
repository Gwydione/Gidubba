using System.Windows.Input;
using TableForge.Export.Fgu;

namespace TableForge.ViewModels;

/// <summary>
/// The review shown before a Fantasy Grounds Unity module is saved: the module settings (name, author, category, rulesets, inline
/// dice), what will be exported and refused, what applies to the whole module (the Unique Results dependency and the same-library
/// rule), and a list of the tables each kind of change affects, so each one can be looked at before saving. Changing a setting
/// builds the export again in memory. It only shows; whether to save is the window's answer.
/// </summary>
public sealed class FguExportReviewViewModel : ObservableObject
{
    public const int ImportantShown = 8;

    private readonly Func<FguExportSettings, FguExportResult> _export;
    private readonly Action<string> _copyText;
    private string _moduleName, _author, _category, _rulesets;
    private bool _wrapInlineDice;
    private bool _visibleD66;
    private bool _visibleD66Acknowledged;
    private string _copyMessage = "";
    private FguTopicFilter? _selectedFilter;
    private FguTableReport? _selectedTable;

    /// <param name="what">The Collection's name, for the title line.</param>
    /// <param name="export">Builds the export with the given settings.</param>
    /// <param name="settings">The settings the review starts with (remembered from the last save, or the defaults).</param>
    public FguExportReviewViewModel(string what, Func<FguExportSettings, FguExportResult> export, FguExportSettings settings, Action<string> copyText)
    {
        _export = export;
        _copyText = copyText;
        Heading = $"Export \"{what}\" to Fantasy Grounds Unity";
        _moduleName = settings.ModuleName;
        _author = settings.Author;
        _category = settings.Category;
        _rulesets = settings.RulesetText;
        _wrapInlineDice = settings.WrapInlineDice;
        _visibleD66 = settings.VisibleD66;
        CopyReportCommand = new RelayCommand(CopyReport);
        Rebuild();
    }

    public string Heading { get; }

    public string ModuleName { get => _moduleName; set { if (Set(ref _moduleName, value)) Rebuild(); } }
    public string Author { get => _author; set { if (Set(ref _author, value)) Rebuild(); } }
    public string Category { get => _category; set { if (Set(ref _category, value)) Rebuild(); } }

    /// <summary>"CoreRPG, ArgosaSolo": one ruleset tag each.</summary>
    public string Rulesets { get => _rulesets; set { if (Set(ref _rulesets, value)) Rebuild(); } }

    /// <summary>Opt-in: inline dice become FGU rolls (never d66). Off by default.</summary>
    public bool WrapInlineDice { get => _wrapInlineDice; set { if (Set(ref _wrapInlineDice, value)) Rebuild(); } }

    /// <summary>Opt-in: d66 tables keep their ranges and are rolled as two d6; requires Unique Results 0.10+. Off by default (d36).</summary>
    public bool VisibleD66 { get => _visibleD66; set { if (Set(ref _visibleD66, value)) Rebuild(); } }

    /// <summary>The settings as the review shows them now (what a save remembers).</summary>
    public FguExportSettings Settings => new(ModuleName, Author.Trim(), Category.Trim(),
        FguExportSettings.ParseRulesets(Rulesets), WrapInlineDice, VisibleD66);

    public FguExportResult Result { get; private set; } = null!;
    public FguExportReport Report => Result.Report;

    /// <summary>"40 tables will be exported (12 with Unique rows). 2 will be refused." or why nothing can be saved.</summary>
    public string Summary { get; private set; } = "";

    /// <summary>What stops the export as a whole (shown in red). Nothing can be saved while there is any.</summary>
    public IReadOnlyList<string> Errors { get; private set; } = [];
    public bool HasErrors => Errors.Count > 0;

    /// <summary>The Unique Results dependency, the same-library rule and any identity change: they apply to the whole module.</summary>
    public IReadOnlyList<string> ModuleWarnings { get; private set; } = [];
    public bool HasModuleWarnings => ModuleWarnings.Count > 0;

    /// <summary>Refused tables, then table warnings, at most <see cref="ImportantShown"/>.</summary>
    public IReadOnlyList<string> Important { get; private set; } = [];
    public bool HasImportant => Important.Count > 0;

    /// <summary>"All tables", then one entry per kind of change with how many tables it affects (only kinds that occur).</summary>
    public IReadOnlyList<FguTopicFilter> Filters { get; private set; } = [];

    public FguTopicFilter? SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (!Set(ref _selectedFilter, value)) return;
            Raise(nameof(FilteredTables));
            SelectedTable = FilteredTables.FirstOrDefault();
        }
    }

    /// <summary>The tables the chosen filter affects (refused tables are listed under "All tables" and "Refused").</summary>
    public IReadOnlyList<FguTableReport> FilteredTables => SelectedFilter is not { } filter ? Report.Tables
        : filter.Topic is { } topic ? Report.Tables.Where(t => t.Exported && t.HasTopic(topic)).ToList()
        : filter.Refused ? Report.Tables.Where(t => !t.Exported).ToList()
        : Report.Tables;

    public FguTableReport? SelectedTable
    {
        get => _selectedTable;
        set { if (Set(ref _selectedTable, value)) Raise(nameof(SelectedTableDetails)); }
    }

    /// <summary>Everything about the selected table: its FGU name and record, then each message (the filter's kind first).</summary>
    public IReadOnlyList<string> SelectedTableDetails
    {
        get
        {
            if (SelectedTable is not { } table) return [];
            if (!table.Exported) return [$"{table.SourceName}: refused.", table.RefusalReason!];
            var lines = new List<string> { $"\"{table.FguName}\", record {table.RecordId}" + (table.UniqueRows > 0 ? $", {table.UniqueRows} Unique rows" : "") };
            var topic = SelectedFilter?.Topic;
            lines.AddRange(table.Messages.OrderBy(m => m.Topic == topic ? 0 : 1).Select(m => (m.Kind switch
            {
                FguMessageKind.Warning => "⚠ ",
                FguMessageKind.Note => "Note: ",
                _ => "",
            }) + m.Text));
            if (table.Messages.Count == 0) lines.Add("Exported as it is: every roll of its dice gives what Gidubba gives.");
            return lines;
        }
    }

    /// <summary>The full report, exactly what Copy Report copies.</summary>
    public string ReportText { get; private set; } = "";

    public bool CanSave => Result.Module is not null;
    // Reuse the exporter's warning condition, which distinguishes visible d66 from a literal 66-sided die.
    public bool RequiresVisibleD66Acknowledgment => CanSave && ModuleWarnings.Contains(FguExporter.VisibleD66Warning);
    public bool VisibleD66Acknowledged
    {
        get => _visibleD66Acknowledged;
        set { if (Set(ref _visibleD66Acknowledged, value)) Raise(nameof(CanConfirmSave)); }
    }
    public bool CanConfirmSave => CanSave && (!RequiresVisibleD66Acknowledgment || VisibleD66Acknowledged);
    public string CancelLabel => CanSave ? "Cancel" : "Close";

    /// <summary>The file name to suggest: the module name, which FGU uses to know the module.</summary>
    public string SuggestedFileName => FguNames.FileName(Settings.ModuleName);

    public ICommand CopyReportCommand { get; }
    public string CopyMessage { get => _copyMessage; private set { if (Set(ref _copyMessage, value)) Raise(nameof(HasCopyMessage)); } }
    public bool HasCopyMessage => CopyMessage.Length > 0;

    private void Rebuild()
    {
        Result = _export(Settings);
        var report = Result.Report;
        ReportText = report.ToText();
        Errors = report.Errors;
        ModuleWarnings = report.Warnings;
        VisibleD66Acknowledged = false;

        var exported = report.ExportedCount;
        var refused = report.RefusedCount;
        Summary = !CanSave
            ? (Errors.Count > 0 ? "The module can't be saved until the problems below are fixed." : $"Nothing can be exported, so no file will be saved. {Tables(refused)} {(refused == 1 ? "was" : "were")} refused.")
            : $"{Tables(exported)} will be exported" + (report.UniqueTableCount > 0 ? $" ({report.UniqueTableCount} with Unique rows)." : ".")
                + (refused > 0 ? $" {Tables(refused)} will be refused." : "");

        var important = report.Tables.Where(t => !t.Exported).Select(t => $"Refused: {t.SourceName}: {t.RefusalReason}")
            .Concat(report.Tables.Where(t => t.Exported).SelectMany(t => t.Messages.Where(m => m.Kind == FguMessageKind.Warning)
                .Select(m => $"{t.SourceName}: {m.Text}")))
            .ToList();
        Important = important.Count <= ImportantShown ? important
            : [.. important.Take(ImportantShown), $"…and {important.Count - ImportantShown} more (choose a kind of change below, or see the full report)."];

        var filters = new List<FguTopicFilter> { new("All tables", null, report.Tables.Count) };
        if (refused > 0) filters.Add(new("Refused", null, refused, Refused: true));
        foreach (var (topic, label) in TopicLabels)
            if (report.Affected(topic) is var n and > 0) filters.Add(new(label, topic, n));
        Filters = filters;
        var keep = _selectedFilter is { } old ? filters.FirstOrDefault(f => f.Label == old.Label) : null;
        _selectedFilter = keep ?? filters[0];
        var keepTable = _selectedTable is { } t0 ? FilteredTables.FirstOrDefault(t => t.Key == t0.Key) : null;
        _selectedTable = keepTable ?? FilteredTables.FirstOrDefault();

        foreach (var name in (string[])[nameof(Result), nameof(Report), nameof(ReportText), nameof(Errors), nameof(HasErrors), nameof(ModuleWarnings),
                     nameof(HasModuleWarnings), nameof(Summary), nameof(Important), nameof(HasImportant), nameof(Filters), nameof(SelectedFilter),
                     nameof(FilteredTables), nameof(SelectedTable), nameof(SelectedTableDetails), nameof(CanSave), nameof(CancelLabel), nameof(SuggestedFileName),
                     nameof(RequiresVisibleD66Acknowledgment), nameof(CanConfirmSave)])
            Raise(name);
    }

    /// <summary>The kinds of change the review lists, in order, with the label of their filter.</summary>
    public static readonly IReadOnlyList<(FguTopic Topic, string Label)> TopicLabels =
    [
        (FguTopic.Unique, "Unique rows"),
        (FguTopic.Gap, "Gaps (FGU error line)"),
        (FguTopic.Ends, "Ends and modifiers differ"),
        (FguTopic.D66, "d66 tables"),
        (FguTopic.Brackets, "[Brackets] kept as text"),
        (FguTopic.Formatting, "Bold or italic lost"),
        (FguTopic.Link, "Links written as text"),
        (FguTopic.ManualSelection, "Manual-selection tables"),
        (FguTopic.InlineDice, "Inline dice"),
        (FguTopic.Columns, "Several result sets"),
        (FguTopic.Name, "Renamed"),
        (FguTopic.Text, "Text problems"),
    ];

    private void CopyReport()
    {
        try
        {
            _copyText(ReportText);
            CopyMessage = "Report copied.";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            CopyMessage = $"The report could not be copied: {ex.Message}";
        }
    }

    private static string Tables(int count) => count == 1 ? "1 table" : $"{count} tables";
}

/// <summary>One entry of the review's "Show" list: a kind of change and how many tables it affects.</summary>
public sealed record FguTopicFilter(string Label, FguTopic? Topic, int Count, bool Refused = false)
{
    public override string ToString() => $"{Label} ({Count})";
}
