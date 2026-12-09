using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TableForge.Domain;
using TableForge.ViewModels;

namespace TableForge.Tests;

[Collection("UI")]
public class UnsavedWorkTests
{
    [Fact]
    public void Empty_paste_is_free_and_keep_editing_preserves_pasted_and_interpreted_drafts()
    {
        using var temp = new TempDatabase();
        using var db = temp.Open();
        db.CreateCollection("Drafts");
        var prompts = 0;
        var discard = false;
        var main = new MainViewModel(db, new FixedDice(1), confirmDiscard: () => { prompts++; return discard; });

        main.PasteTableCommand.Execute(null);
        Assert.IsType<PasteViewModel>(main.Current).CancelCommand.Execute(null);
        Assert.Null(main.Current);
        Assert.Equal(0, prompts);

        main.PasteTableCommand.Execute(null);
        var paste = Assert.IsType<PasteViewModel>(main.Current);
        paste.SourceText = "Signals (d6)\n1-6 Bell";
        main.PasteTableCommand.Execute(null);
        Assert.Same(paste, main.Current);
        Assert.Equal("Signals (d6)\n1-6 Bell", paste.SourceText);
        Assert.Equal(1, prompts);

        paste.InterpretCommand.Execute(null);
        var review = Assert.IsType<ReviewViewModel>(main.Current);
        review.SelectedRow = Assert.Single(review.Rows);
        review.CancelCommand.Execute(null);
        Assert.Same(review, main.Current);
        Assert.Same(review.Rows[0], review.SelectedRow);
        Assert.Equal(2, prompts);

        discard = true;
        review.CancelCommand.Execute(null);
        Assert.Null(main.Current);
        Assert.Equal(3, prompts);
        Assert.Empty(main.Tables);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("dice")]
    [InlineData("description")]
    [InlineData("folder")]
    [InlineData("set name")]
    [InlineData("add set")]
    [InlineData("range")]
    [InlineData("text")]
    [InlineData("link")]
    [InlineData("format")]
    [InlineData("unique")]
    [InlineData("clamp")]
    [InlineData("manual")]
    [InlineData("row paste")]
    public void Existing_editor_warns_for_editable_data(string change)
    {
        using var temp = new TempDatabase();
        using var db = temp.Open();
        var collection = db.CreateCollection("Drafts");
        db.CreateFolder(collection.Id, "Filed");
        db.SaveTable(Fixtures.RoomFeatures(collection.Id));
        var calls = 0;
        var main = new MainViewModel(db, new FixedDice(1), confirmDiscard: () => { calls++; return false; });
        main.SelectedTable = Assert.Single(main.Tables);
        main.EditTableCommand.Execute(null);
        var review = Assert.IsType<ReviewViewModel>(main.Current);
        var row = review.Rows[0];
        var set = review.SelectedResultSet;
        review.SelectedRow = row;
        Assert.True(main.ConfirmLeaveWorkspace());
        Assert.Equal(0, calls);

        switch (change)
        {
            case "name": review.TableName = "Revised"; break;
            case "dice": review.DiceText = "invalid"; break;
            case "description": review.Description = "A note"; break;
            case "folder": review.SelectedFolder = review.FolderOptions.Single(f => f.Id is not null); break;
            case "set name": set.Name = "Changed"; break;
            case "add set": review.AddResultSetCommand.Execute(null); break;
            case "range": row.RangeText = "invalid"; break;
            case "text": row.Text = "New text"; break;
            case "link": row.SelectedLink = row.LinkChoices.Single(l => l.Kind == LinkChoiceKind.Unresolved); break;
            case "format": Assert.True(row.ToggleStyle(0, 1, TextStyle.Bold)); break;
            case "unique": row.IsUnique = !row.IsUnique; break;
            case "clamp": review.ClampResultsToRange = !review.ClampResultsToRange; break;
            case "manual": review.IsManualSelection = !review.IsManualSelection; break;
            case "row paste": review.PasteRowsText = "2 Another result"; break;
        }

        Assert.False(main.ConfirmLeaveWorkspace());
        Assert.Equal(1, calls);
        Assert.Same(review, main.Current);
    }

    [Fact]
    public void Reverting_edits_and_successful_save_leave_freely_but_invalid_save_does_not()
    {
        using var temp = new TempDatabase();
        using var db = temp.Open();
        var collection = db.CreateCollection("Drafts");
        db.SaveTable(Fixtures.RoomFeatures(collection.Id));
        var calls = 0;
        var main = new MainViewModel(db, new FixedDice(1), confirmDiscard: () => { calls++; return false; });
        main.SelectedTable = Assert.Single(main.Tables);
        main.EditTableCommand.Execute(null);
        var review = Assert.IsType<ReviewViewModel>(main.Current);
        var name = review.TableName;
        review.TableName = "";
        review.SaveCommand.Execute(null);
        Assert.Same(review, main.Current);
        Assert.False(main.ConfirmLeaveWorkspace());
        Assert.Equal(1, calls);

        review.TableName = name;
        review.CancelCommand.Execute(null);
        Assert.IsType<RollViewModel>(main.Current);
        Assert.Equal(1, calls);

        main.EditTableCommand.Execute(null);
        review = Assert.IsType<ReviewViewModel>(main.Current);
        review.TableName = "Stored";
        review.SaveCommand.Execute(null);
        Assert.IsType<RollViewModel>(main.Current);
        Assert.Equal("Stored", Assert.Single(db.GetTableSummaries(collection.Id)).Name);
        Assert.True(main.ConfirmLeaveWorkspace());
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deletion_warns_about_the_draft_in_its_existing_confirmation(bool deleteCollection)
    {
        using var temp = new TempDatabase();
        using var db = temp.Open();
        var collection = db.CreateCollection("Drafts");
        db.SaveTable(Fixtures.RoomFeatures(collection.Id));
        var prompts = new List<string>();
        var ordinaryPrompts = new List<string>();
        var delete = false;
        var main = new MainViewModel(db, new FixedDice(1),
            confirm: (message, _) => { ordinaryPrompts.Add(message); return false; },
            confirmDiscard: () => throw new InvalidOperationException("Deletion should ask only once."),
            confirmDiscardingDelete: (message, _) => { prompts.Add(message); return delete; });
        main.SelectedTable = Assert.Single(main.Tables);
        main.EditTableCommand.Execute(null);
        var review = Assert.IsType<ReviewViewModel>(main.Current);
        var command = deleteCollection ? main.DeleteCollectionCommand : main.DeleteTableCommand;

        command.Execute(null);
        Assert.DoesNotContain("Your unsaved work will be lost", Assert.Single(ordinaryPrompts));
        Assert.Empty(prompts);

        review.TableName = "Unsaved";
        command.Execute(null);
        Assert.Contains("Your unsaved work will be lost", Assert.Single(prompts));
        Assert.Same(review, main.Current);
        Assert.Single(main.Tables);

        delete = true;
        command.Execute(null);
        Assert.Equal(2, prompts.Count);
        Assert.Single(ordinaryPrompts);
        Assert.Null(main.Current);
        Assert.Empty(main.Tables);
    }

    [Fact]
    public void Cancel_returns_to_the_edited_table_even_after_the_sidebar_highlight_moves()
    {
        using var temp = new TempDatabase();
        using var db = temp.Open();
        var collection = db.CreateCollection("Drafts");
        db.SaveTable(Fixtures.RoomFeatures(collection.Id));
        db.SaveTable(Fixtures.ScavengedItems(collection.Id));
        var main = new MainViewModel(db, new FixedDice(1), confirmDiscard: () => true);
        main.SelectedTable = main.Tables.Single(t => t.Name == "Room Features");
        main.EditTableCommand.Execute(null);
        var review = Assert.IsType<ReviewViewModel>(main.Current);
        review.Description = "Discard this";
        main.HighlightedTable = main.Tables.Single(t => t.Name == "Scavenged Items");

        review.CancelCommand.Execute(null);

        Assert.Equal("Room Features", Assert.IsType<RollViewModel>(main.Current).Title);
        Assert.Equal("Room Features", main.HighlightedTable!.Name);
    }

    [Fact]
    public void Wpf_switching_and_creating_collections_keep_the_draft_and_its_original_destination()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (db, _) => db.CreateCollection("Second"),
                confirmDiscard: () => throw new InvalidOperationException("Collection changes should preserve the draft."));
            var main = ui.Main;
            var original = main.SelectedCollection!;
            var second = main.Collections.Single(c => c.Name == "Second");
            var collectionBox = ui.One<ComboBox>(c => c.Name == "CollectionBox");

            main.PasteTableCommand.Execute(null);
            var paste = Assert.IsType<PasteViewModel>(main.Current);
            paste.SourceText = "Signals (d6)\n1-6 Bell";
            collectionBox.SetCurrentValue(ComboBox.SelectedItemProperty, second);
            ui.Layout();
            Assert.Same(second, main.SelectedCollection);
            Assert.Same(paste, main.Current);
            Assert.Equal(original.Id, paste.CollectionId);

            paste.InterpretCommand.Execute(null);
            var review = Assert.IsType<ReviewViewModel>(main.Current);
            review.Description = "Keep me";
            main.NewCollectionName = "Third";
            main.CreateCollectionCommand.Execute(null);
            ui.Layout();
            var third = main.Collections.Single(c => c.Name == "Third");
            Assert.Same(third, main.SelectedCollection);
            Assert.Same(third, collectionBox.SelectedItem);
            Assert.Same(review, main.Current);
            Assert.Equal("Keep me", review.Description);
            Assert.Equal(original.Id, review.CollectionId);

            review.SaveCommand.Execute(null);
            var saved = Assert.Single(ui.Db.GetTableSummaries(original.Id));
            Assert.Equal("Keep me", ui.Db.LoadTable(saved.Id)!.Description);
            Assert.Empty(ui.Db.GetTableSummaries(second.Id));
            Assert.Empty(ui.Db.GetTableSummaries(third.Id));
        });
    }

    [Fact]
    public void Wpf_rejected_table_click_and_close_preserve_the_draft_and_selection()
    {
        Sta.Run(() =>
        {
            var discard = false;
            var prompts = 0;
            using var ui = new UiHarness(1, (db, collection) =>
            {
                db.SaveTable(Fixtures.RoomFeatures(collection.Id));
                var other = Fixtures.RoomFeatures(collection.Id);
                other.Name = "Another table";
                db.SaveTable(other);
            }, confirmDiscard: () => { prompts++; return discard; });
            ui.SelectTable("Room Features");
            ui.Main.EditTableCommand.Execute(null);
            var review = Assert.IsType<ReviewViewModel>(ui.Main.Current);
            review.Description = "Keep me";
            var originalSelection = ui.Main.HighlightedTable;
            var list = ui.One<ListBox>(l => l.Name == "TablesList");
            var other = ui.Main.Tables.Single(t => t.Name == "Another table");
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(other);
            RaiseMouse(item, UIElement.PreviewMouseLeftButtonDownEvent);
            list.SelectedItem = other;
            RaiseMouse(item, UIElement.PreviewMouseLeftButtonUpEvent);
            Assert.Same(originalSelection, ui.Main.HighlightedTable);
            Assert.Same(originalSelection, list.SelectedItem);
            Assert.Equal(1, prompts);

            ui.Window.Close();
            Assert.True(ui.Window.IsVisible);
            Assert.Same(review, ui.Main.Current);
            Assert.Equal("Keep me", review.Description);
            Assert.Equal(2, prompts);

            discard = true;
            ui.Window.Close();
            Assert.False(ui.Window.IsVisible);
            Assert.Equal(3, prompts);
        });
    }

    [Theory]
    [InlineData("Keep editing", false)]
    [InlineData("Discard changes", true)]
    [InlineData(null, false)]
    public void Dialog_requires_explicit_discard(string? action, bool discard)
    {
        Sta.Run(() =>
        {
            var dialog = new DiscardChangesWindow { Left = -20000, Top = -20000 };
            dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                var buttons = ViewTests.FindAll<Button>(dialog).ToArray();
                var keep = buttons.Single(b => Equals(b.Content, "Keep editing"));
                Assert.True(keep.IsDefault);
                Assert.True(keep.IsCancel);
                if (action is null) dialog.Close();
                else
                {
                    var button = buttons.Single(b => Equals(b.Content, action));
                    ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                }
            });
            Assert.Equal(discard, dialog.ShowDialog() == true);
        });
    }

    private static void RaiseMouse(ListBoxItem item, RoutedEvent routedEvent) =>
        item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = routedEvent, Source = item });
}
