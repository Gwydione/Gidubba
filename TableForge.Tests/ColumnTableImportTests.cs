using System.Windows.Controls;
using System.Windows.Input;
using TableForge.Domain;
using TableForge.Import;
using TableForge.ViewModels;

namespace TableForge.Tests;

[Collection("UI")]
public class ColumnTableImportTests
{
    private static string RepeatedSource => "Travel Events\n1d6 1-2 3-4 5-6\n1d20 Coast Forest Hills\n" +
        string.Join('\n', Enumerable.Range(1, 20).Select(n => $"{n} Watch the tide {n} Meet 40 hikers {n} Rest by a cairn"));

    [Theory]
    [InlineData("\t", false)]
    [InlineData("   ", false)]
    [InlineData("\t", true)]
    [InlineData("   ", true)]
    public void Separate_delimited_header_identifies_the_dice_and_multiword_columns(string gap, bool repeated)
    {
        var source = "Travel Events\n" + string.Join(gap, "d20", "On the Coast", "In the Hills") + "\n" +
            (repeated ? $"1 Watch 2 boats{gap}1 Find a cairn\n2 Meet a sailor{gap}2 Cross the ridge"
                      : $"1{gap}Watch 2 boats{gap}Find a cairn\n2{gap}Meet a sailor{gap}Cross the ridge");

        var draft = TableTextParser.Parse(source);

        Assert.Equal("Travel Events", draft.TableName);
        Assert.Equal("d20", draft.DiceText);
        Assert.Equal(["On the Coast", "In the Hills"], draft.ResultSets.Select(s => s.Name));
        Assert.Equal(["Watch 2 boats", "Find a cairn"], draft.ResultSets.Select(s => s.Entries[0].Text));
        Assert.All(draft.ResultSets, s => Assert.Equal(["1", "2"], s.Entries.Select(e => e.RangeText)));
        Assert.All(draft.ResultSets, s => Assert.Equal(3, s.Entries[0].SourceLineStart));
        Assert.Null(draft.RepeatedRollProposal);
    }

    [Fact]
    public void Dice_on_its_own_line_supports_explicit_columns_and_shared_ranges()
    {
        var draft = TableTextParser.Parse("Travel Events\nd6\nRoll\tWeather\tTerrain\n1-3 Rain\tMud\n4-6 Sun\tSand");

        Assert.Equal("d6", draft.DiceText);
        Assert.Equal(["Weather", "Terrain"], draft.ResultSets.Select(s => s.Name));
        Assert.All(draft.ResultSets, s => Assert.Equal(["1-3", "4-6"], s.Entries.Select(e => e.RangeText)));
    }

    [Theory]
    [InlineData("   ", "Roll")]
    [InlineData("\t", "rOlL")]
    public void Repeated_roll_headings_leave_sequential_columns_to_the_continuation_parser(string gap, string secondRoll)
    {
        var source = "Encounters (d6)\n" + string.Join(gap, "Roll", "Day", secondRoll, "Night") + "\n" +
            string.Join('\n', string.Join(gap, "1", "Wolves", "4", "Ghosts"),
                string.Join(gap, "2", "Bears", "5", "Bats"), string.Join(gap, "3", "Elk", "6", "Owls"));

        var draft = TableTextParser.Parse(source);

        var set = Assert.Single(draft.ResultSets);
        Assert.Equal(["1", "2", "3", "4", "5", "6"], set.Entries.Select(e => e.RangeText));
        Assert.Equal(["Wolves", "Bears", "Elk", "Ghosts", "Bats", "Owls"], set.Entries.Select(e => e.Text));
        Assert.Contains(draft.Issues, issue => issue.Code == ParseIssueCode.SideBySideSplit);
        Assert.Null(draft.RepeatedRollProposal);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("\t")]
    public void Delimited_range_result_pairs_with_matching_rolls_still_create_named_sets(string gap)
    {
        var source = "Encounters (d6)\n" + string.Join(gap, "Roll", "Day", "Night") + "\n" +
            string.Join('\n', string.Join(gap, "1-3", "Wolves", "1-3", "Ghosts"),
                string.Join(gap, "4-6", "Bears", "4-6", "Bats"));

        var draft = TableTextParser.Parse(source);

        Assert.Equal(["Day", "Night"], draft.ResultSets.Select(set => set.Name));
        Assert.All(draft.ResultSets, set => Assert.Equal(["1-3", "4-6"], set.Entries.Select(e => e.RangeText)));
        Assert.Equal(["Wolves", "Ghosts"], draft.ResultSets.Select(set => set.Entries[0].Text));
        Assert.Null(draft.RepeatedRollProposal);
    }

    [Theory]
    [InlineData("Travel Events (d6)\nd20\tCoast\tHills\n1\tRain\tMud\n2\tSun\tSand")]
    [InlineData("Travel Events\nd20\tCoast\tHills\n1\tRain\t\tMud\n2\tSun\tSand")]
    [InlineData("Travel Events\nd20\tCoast\tHills\n1\tRain\tMud\t\n2\tSun\tSand")]
    [InlineData("Travel Events\nd20\tCoast\tHills\n1\tRain\tMud\n2  Sun  Sand")]
    [InlineData("Travel Events\nd20   Coast   Hills\n1   Rain   Mud\npart of the result\n2   Sun   Sand")]
    public void Inconsistent_delimited_tables_fall_back_to_one_set(string source)
    {
        var draft = TableTextParser.Parse(source);

        Assert.Single(draft.ResultSets);
        Assert.Null(draft.RepeatedRollProposal);
        Assert.Equal(source, draft.SourceText);
    }

    [Fact]
    public void Complete_flattened_repeated_rolls_offer_a_proposal_alongside_the_default()
    {
        var draft = TableTextParser.Parse(RepeatedSource);
        Assert.Equal("Watch the tide 1 Meet 40 hikers 1 Rest by a cairn", Assert.Single(draft.ResultSets).Entries[0].Text);

        var proposed = Assert.IsType<TableImportDraft>(draft.RepeatedRollProposal);
        Assert.Equal("d20", proposed.DiceText);
        Assert.Equal(draft.SourceText, proposed.SourceText);
        Assert.Equal(["Coast", "Forest", "Hills"], proposed.ResultSets.Select(s => s.Name));
        Assert.Equal(["Watch the tide", "Meet 40 hikers", "Rest by a cairn"], proposed.ResultSets.Select(s => s.Entries[0].Text));
        Assert.All(proposed.ResultSets, s => Assert.Equal(23, s.Entries[^1].SourceLineStart));
        var selectorWarning = Assert.Single(proposed.Issues, i => i.Severity == ParseIssueSeverity.Warning);
        Assert.Equal((ParseIssueCode.UnrecognizedLine, ParseIssueTarget.Source, 2),
            (selectorWarning.Code, selectorWarning.Target, selectorWarning.SourceLine));
        Assert.Contains("selection rules were not imported", selectorWarning.Message);
    }

    [Theory]
    [InlineData("1 Watch the tide 1 Meet 40 hikers 1 Rest by a cairn", "1 Watch 1 heron 1 Meet 40 hikers 1 Rest by a cairn")]
    [InlineData("1 Watch the tide 1 Meet 40 hikers 1 Rest by a cairn", "1 Watch the tide Meet 40 hikers 1 Rest by a cairn")]
    [InlineData("1 Watch the tide 1 Meet 40 hikers 1 Rest by a cairn", "1 Watch the tide 1 1 Rest by a cairn")]
    [InlineData("\n20 Watch the tide 20 Meet 40 hikers 20 Rest by a cairn", "")]
    [InlineData("1d20 Coast Forest Hills", "1d20 Coast Hills")]
    public void Flattened_repeated_rows_need_a_unique_complete_pattern(string before, string after)
    {
        var draft = TableTextParser.Parse(RepeatedSource.Replace(before, after));

        Assert.Single(draft.ResultSets);
        Assert.Null(draft.RepeatedRollProposal);
    }

    [Fact]
    public void Flattened_free_text_with_a_single_roll_marker_per_row_stays_combined()
    {
        var source = "Travel Events\nd20 Coast Forest Hills\n" +
            string.Join('\n', Enumerable.Range(1, 20).Select(n => $"{n} Watch the tide Meet hikers Rest by a cairn"));

        var draft = TableTextParser.Parse(source);

        Assert.Null(draft.RepeatedRollProposal);
        Assert.Equal("Watch the tide Meet hikers Rest by a cairn", Assert.Single(draft.ResultSets).Entries[0].Text);
    }

    [Fact]
    public void Review_previews_rejects_and_accepts_a_split_before_saving_and_rolling()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (_, _) => { });
            ui.Click("Paste Table…");
            ui.One<TextBox>(t => t.Name == "PasteSourceBox").Text = RepeatedSource;
            ui.Click("Interpret");

            var original = Assert.IsType<ReviewViewModel>(ui.Main.Current);
            var originalSet = Assert.Single(original.ResultSets);
            var originalRow = originalSet.Rows[0];
            original.TableName = "Travel Notes";
            original.Description = "Use on travel days.";
            original.DiceText = "d12";
            originalSet.Name = "Edited set";
            originalRow.Text = "An edited result";
            var rowNotes = originalRow.Notes;
            original.TogglePasteRowsCommand.Execute(null);
            original.PasteRowsText = "2 Unapplied";
            original.TogglePasteRowsCommand.Execute(null);

            Assert.Contains(original.InfoNotes, note => note.StartsWith("A possible multi-column table was detected."));
            ui.Click("Preview 3 columns");
            var preview = Assert.IsType<ReviewViewModel>(ui.Main.Current);
            Assert.True(preview.IsAligned);
            Assert.False(preview.CanSave);
            preview.SelectedRow = preview.ResultSets[0].Rows[0];
            preview.PasteRowsText = "1 Changed";
            ICommand[] editCommands = [preview.SaveCommand, preview.AddAlignedRowCommand, preview.AddResultSetCommand,
                preview.DeleteResultSetCommand, preview.RemoveEmptyRowsCommand, preview.NormalizeTextCommand,
                preview.AlignedRows[0].DeleteCommand, preview.SelectedRow.DeleteCommand, preview.ResultSets[0].AddRowCommand,
                preview.ReplacePastedRowsCommand, preview.AppendPastedRowsCommand, preview.ToggleUniqueSelectedCommand,
                preview.MarkAllUniqueCommand, preview.ClearUniqueCommand, preview.JoinWithPreviousRowCommand,
                preview.DehyphenateSelectedCommand, preview.UndoCleanupCommand, preview.TogglePasteRowsCommand];
            foreach (var command in editCommands)
            {
                Assert.False(command.CanExecute(null));
                command.Execute(null);
            }
            Assert.Equal(["Coast", "Forest", "Hills"], preview.ResultSets.Select(set => set.Name));
            Assert.All(preview.ResultSets, set => Assert.Equal(20, set.Rows.Count));
            Assert.Equal("Watch the tide", preview.ResultSets[0].Rows[0].Text);
            Assert.False(preview.ResultSets[0].Rows[0].IsUnique);
            Assert.False(preview.IsPasteRowsOpen);
            Assert.Equal("", preview.CleanupMessage);
            Assert.All(ui.All<TextBox>().Where(t => t.Name == "ResultTextBox" && t.IsVisible), t => Assert.True(t.IsReadOnly));
            Assert.Contains(ui.Texts(), t => t.Text.Contains("including edits to their names and rows"));
            Assert.Equal(RepeatedSource, preview.SourceText);
            Assert.False(preview.DeleteResultSetCommand.CanExecute(preview.ResultSets[0]));
            preview.DeleteResultSetCommand.Execute(preview.ResultSets[0]);
            Assert.Equal(3, preview.ResultSets.Count);
            ui.Click("Keep original");

            Assert.Same(original, ui.Main.Current);
            Assert.Same(originalSet, Assert.Single(original.ResultSets));
            Assert.Equal("2 Unapplied", original.PasteRowsText);
            Assert.Same(originalSet, original.PasteDestination);
            Assert.Equal("Edited set", originalSet.Name);
            Assert.Same(originalRow, originalSet.Rows[0]);
            Assert.Equal("An edited result", originalRow.Text);
            Assert.Equal(rowNotes, originalRow.Notes);
            Assert.Equal("d12", original.DiceText);
            Assert.True(originalSet.AddRowCommand.CanExecute(null));
            originalSet.AddRowCommand.Execute(null);
            Assert.Equal(21, originalSet.Rows.Count);
            Assert.True(originalSet.Rows[^1].DeleteCommand.CanExecute(null));
            originalSet.Rows[^1].DeleteCommand.Execute(null);
            Assert.Equal(20, originalSet.Rows.Count);

            ui.Click("Preview 3 columns");
            ui.Click("Use columns");
            var accepted = Assert.IsType<ReviewViewModel>(ui.Main.Current);
            Assert.True(accepted.CanSave);
            Assert.Equal("2 Unapplied", accepted.PasteRowsText);
            Assert.Null(accepted.PasteDestination);
            Assert.True(accepted.HasClosedPasteRowsText);
            Assert.False(accepted.CanPreviewSplit);
            Assert.Contains(accepted.InfoNotes, note => note.Contains("One roll returns a result from every result set."));
            Assert.DoesNotContain(accepted.InfoNotes, note => note.Contains("Preview the columns"));
            Assert.Equal("d20", accepted.DiceText);
            Assert.Equal("Travel Notes", accepted.TableName);
            Assert.Equal("Use on travel days.", accepted.Description);
            Assert.True(accepted.AddAlignedRowCommand.CanExecute(null));
            accepted.AddAlignedRowCommand.Execute(null);
            Assert.Equal(21, accepted.AlignedRows.Count);
            Assert.True(accepted.AlignedRows[^1].DeleteCommand.CanExecute(null));
            accepted.AlignedRows[^1].DeleteCommand.Execute(null);
            Assert.Equal(20, accepted.AlignedRows.Count);
            ui.Click("Save Table"); // Review reloads the persisted table before opening it for rolling.
            ui.Click("Roll");
            Assert.Equal(["Watch the tide", "Meet 40 hikers", "Rest by a cairn"],
                ui.Texts().Where(t => t.Name == "ResultText").Select(t => t.Text).ToArray());
        });
    }
}
