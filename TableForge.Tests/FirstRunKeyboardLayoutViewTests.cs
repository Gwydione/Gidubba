using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using TableForge.Domain;
using TableForge.ViewModels;

namespace TableForge.Tests;

/// <summary>The whole V1 workflow from a brand-new installation, driven through the real window like a person would.</summary>
[Collection("UI")]
public class FirstRunViewTests
{
    [Fact]
    public void First_launch_to_a_saved_rolled_and_found_again_table_through_the_real_views()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(9);                       // an empty database: nothing exists yet

            // ---- what a new user sees ----------------------------------------------------------
            var empty = ui.One<TextBlock>(t => t.Name == "EmptyStateBlock");
            Assert.True(empty.IsVisible);
            Assert.StartsWith("Welcome to Gidubba.", empty.Text);
            var nameBox = ui.One<TextBox>(t => t.Name == "NewCollectionBox");
            Assert.Same(nameBox, ui.Focused);                      // the cursor is already where the first thing to do is
            Assert.False(ui.One<Button>(b => b.Content as string == "Paste Table…").IsEnabled);
            nameBox.Text = "Unsubmitted";
            ui.Press(nameBox, Key.Escape);
            Assert.True(nameBox.IsVisible);
            Assert.Empty(nameBox.Text);

            // ---- create the first collection with the keyboard ----------------------------------
            nameBox.Text = "Solo Play";
            ui.Press(nameBox, Key.Enter, until: () => ui.Main.SelectedCollection is not null);
            Assert.Equal("Solo Play", ui.Main.SelectedCollection?.Name);
            var pasteButton = ui.One<Button>(b => b.Name == "PasteTableButton");
            Assert.True(pasteButton.IsEnabled);                    // Paste Table is available immediately
            Assert.Same(pasteButton, ui.Focused);                  // ...and is the natural next step
            Assert.Contains("no tables yet", empty.Text);

            // ---- paste, interpret, review --------------------------------------------------------
            ui.Click("Paste Table…");
            var pasteBox = ui.One<TextBox>(t => t.Name == "PasteSourceBox");
            Assert.Same(pasteBox, ui.Focused);                     // ready to paste
            pasteBox.Text = Fixtures.RandomStartingGear;
            ui.Click("Interpret");

            Assert.Same(ui.One<TextBox>(t => t.Name == "NameBox"), ui.Focused);
            Assert.Equal("Random Starting Gear", ui.One<TextBox>(t => t.Name == "NameBox").Text);
            Assert.Equal(8, ui.One<ItemsControl>(i => i.Name == "RowsList").Items.Count);
            Assert.Contains(ui.All<TextBlock>(), t => t.Name == "NotesText" && t.IsVisible && t.Text.Contains("Supplies")); // the joined line is flagged

            // ---- save, roll, manual roll -----------------------------------------------------------
            ui.Click("Save Table");
            Assert.Same(ui.One<Button>(b => b.Name == "RollButton"), ui.Focused);   // Enter/Space now rolls
            Assert.Equal("Saved \"Random Starting Gear\".", ui.Main.Status);
            ui.Click("Roll");
            Assert.Contains(ui.Texts(), t => t.Text == "Rolled 9");
            Assert.Contains(ui.Texts(), t => t.Text == "D20 Construction Supplies" && t.Name == "ResultText");

            var manual = ui.One<TextBox>(t => t.Name == "ManualBox");
            manual.Text = "1";
            ui.Press(manual, Key.Enter, until: () => ui.Texts().Any(t => t.Text == "Rolled 1"));   // Enter resolves the typed roll
            Assert.Contains(ui.Texts(), t => t.Text == "Rolled 1");
            Assert.Contains(ui.Texts(), t => t.Text == "Backpack" && t.Name == "ResultText");

            // ---- leave, then find the table again ------------------------------------------------
            ui.Click("Paste Table…");
            ui.Click("Cancel");
            Assert.Null(ui.Main.Current);
            Assert.StartsWith("Choose a table on the left", empty.Text);

            var filter = ui.One<TextBox>(t => t.Name == "TableFilterBox");
            var filterHint = ui.One<TextBlock>(t => t.Name == "TableFilterHint");
            Assert.True(filterHint.IsVisible);
            Assert.Equal("", filter.Text);
            filter.Text = "starting";
            ui.Layout();
            Assert.False(filterHint.IsVisible);
            ui.Press(filter, Key.Enter, until: () => ui.Main.Current is RollViewModel);   // Enter opens the first match
            Assert.Equal("Random Starting Gear", ((RollViewModel)ui.Main.Current!).Title);

            Assert.Equal(["Random Starting Gear"], ui.Main.RecentTables.Select(t => t.Name).ToArray());
            Assert.Equal(2, ui.Main.RecentRolls.Count);            // the random roll and the manual one
            Assert.Equal(["1", "9"], ui.Main.RecentRolls.Select(r => r.RollDisplay).ToArray());

            ui.Press(filter, Key.Escape, until: () => filter.Text == "");   // Escape clears the search
            Assert.Equal("", filter.Text);
            Assert.True(filterHint.IsVisible);
        });
    }
}

/// <summary>Keyboard behavior of the primary controls.</summary>
[Collection("UI")]
public class KeyboardViewTests
{
    [Fact]
    public void Manage_collection_opens_with_Down_and_new_collection_keeps_the_Enter_workflow()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (_, _) => { });
            var menuButton = ui.One<Button>(b => b.Name == "ManageCollectionButton");
            var name = ui.One<TextBox>(t => t.Name == "NewCollectionBox");
            Assert.False(name.IsVisible);

            menuButton.Focus();
            ui.Press(menuButton, Key.Down);
            var menu = menuButton.ContextMenu;
            Assert.True(menu.IsOpen);
            ui.Press(menu, Key.Escape, until: () => !menu.IsOpen);
            Assert.False(menu.IsOpen);

            ui.ChooseCollectionAction("New collection…");
            ui.Layout();
            Assert.True(name.IsVisible);
            Assert.Same(name, ui.Focused);
            name.Text = "Second collection";
            ui.Press(name, Key.Enter, until: () => ui.Main.Collections.Count == 2);
            Assert.Equal("Second collection", ui.Main.SelectedCollection!.Name);
            Assert.False(name.IsVisible);
            Assert.Same(ui.One<Button>(b => b.Name == "PasteTableButton"), ui.Focused);

            ui.ChooseCollectionAction("New collection…");
            var hint = ui.One<TextBlock>(t => t.Name == "NewCollectionHint");
            Assert.True(hint.IsVisible);
            name.Text = "Unsubmitted";
            ui.Layout();
            Assert.False(hint.IsVisible);
            ui.Press(name, Key.Escape, until: () => !name.IsVisible);
            Assert.False(name.IsVisible);
            Assert.Empty(ui.Main.NewCollectionName);
            Assert.Same(menuButton, ui.Focused);
            ui.ChooseCollectionAction("New collection…");
            Assert.Empty(name.Text);
            Assert.True(hint.IsVisible);
        });
    }

    [Fact]
    public void The_folder_hint_never_becomes_input_and_Enter_creates_the_named_folder()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (_, _) => { });
            var box = ui.One<TextBox>(t => t.Name == "NewFolderBox");
            var hint = ui.One<TextBlock>(t => t.Name == "NewFolderHint");
            Assert.True(hint.IsVisible);
            Assert.False(hint.IsHitTestVisible);
            Assert.Empty(box.Text);
            box.Text = "Travel";
            ui.Layout();
            Assert.False(hint.IsVisible);
            ui.Press(box, Key.Enter, until: () => ui.Main.FolderNav.Any(f => f.Name == "Travel"));
            Assert.Contains(ui.Main.FolderNav, f => f.Name == "Travel");
            Assert.Empty(box.Text);
            Assert.True(hint.IsVisible);
        });
    }

    [Fact]
    public void Arrowing_through_the_table_list_only_highlights_and_Enter_opens()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            var list = ui.One<ListBox>(l => l.Name == "TablesList");

            list.SelectedItem = list.Items[0];                     // an arrow key moves the selection like this
            list.SelectedItem = list.Items[1];
            ui.Layout();
            Assert.Null(ui.Main.Current);                          // nothing opened while browsing
            Assert.Empty(ui.Main.RecentTables);

            ui.Press(list, Key.Enter, until: () => ui.Main.Current is RollViewModel);
            Assert.Equal(((TableSummary)list.SelectedItem).Name, ((RollViewModel)ui.Main.Current!).Title);
            Assert.Same(ui.One<Button>(b => b.Name == "RollButton"), ui.Focused);
            Assert.Single(ui.Main.RecentTables);
        });
    }

    [Fact]
    public void The_search_box_is_where_the_cursor_starts_when_collections_exist()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));

            Assert.Same(ui.One<TextBox>(t => t.Name == "TableFilterBox"), ui.Focused);
        });
    }

    [Fact]
    public void Escape_closes_the_paste_rows_area_and_returns_focus_to_its_button()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (db, c) => db.SaveTable(Fixtures.RoomFeatures(c.Id)));
            ui.SelectTable("Room Features");
            ui.Click("Edit table");
            var box = ui.One<TextBox>(t => t.Name == "PasteRowsBox");
            Assert.False(box.IsVisible);

            ui.Click("Paste rows…");
            Assert.True(box.IsVisible);
            Assert.Same(box, ui.Focused);                          // typing/pasting can start immediately

            ui.Press(box, Key.Escape, until: () => !box.IsVisible);

            Assert.False(box.IsVisible);
            Assert.Same(ui.One<Button>(b => b.Name == "PasteRowsToggle"), ui.Focused);
            Assert.False(((ReviewViewModel)ui.Main.Current!).IsPasteRowsOpen);
        });
    }

    [Fact]
    public void Applying_pasted_rows_that_change_alignment_returns_focus_to_the_paste_box()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (_, _) => { });
            ui.Click("Paste Table…");
            ui.One<TextBox>(t => t.Name == "PasteSourceBox").Text = "Signals\nd6\nRoll\tPlace\tSound\n1-3 Hill\tBell\n4-6 Shore\tWhistle";
            ui.Click("Interpret");
            var review = Assert.IsType<ReviewViewModel>(ui.Main.Current);
            Assert.True(review.IsAligned);
            ui.Click("Paste rows…");
            var box = ui.One<TextBox>(t => t.Name == "PasteRowsBox");
            box.Text = "1-2 Path\n3-6 Port";
            ui.Layout();
            var replace = ui.One<Button>(b => Equals(b.Content, "Replace all rows"));
            replace.Focus();
            Assert.Same(replace, ui.Focused);
            ui.Click("Replace all rows");
            Assert.False(review.IsAligned);
            Assert.Same(box, ui.Focused);
        });
    }

    [Fact]
    public void Ctrl_Enter_is_bound_to_interpret_and_to_adding_pasted_rows()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (db, c) => db.SaveTable(Fixtures.RoomFeatures(c.Id)));
            ui.Click("Paste Table…");
            var pasteBox = ui.One<TextBox>(t => t.Name == "PasteSourceBox");
            var interpret = pasteBox.InputBindings.OfType<KeyBinding>().Single();
            Assert.Equal((Key.Return, ModifierKeys.Control), (interpret.Key, interpret.Modifiers));
            Assert.Same(((PasteViewModel)ui.Main.Current!).InterpretCommand, interpret.Command);
            ui.Click("Cancel");

            ui.SelectTable("Room Features");
            ui.Click("Edit table");
            var panel = ui.One<Border>(b => b.Child is StackPanel && b.InputBindings.Count == 2);
            var keys = panel.InputBindings.OfType<KeyBinding>().ToList();
            Assert.Contains(keys, k => k.Key == Key.Escape && k.Modifiers == ModifierKeys.None);
            Assert.Contains(keys, k => k.Key == Key.Return && k.Modifiers == ModifierKeys.Control
                                       && ReferenceEquals(k.Command, ((ReviewViewModel)ui.Main.Current!).AppendPastedRowsCommand));
        });
    }

    [Fact]
    public void Delete_row_buttons_are_not_tab_stops_so_tab_walks_across_each_row()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (db, c) => db.SaveTable(Fixtures.RoomFeatures(c.Id)));
            ui.SelectTable("Room Features");
            ui.Click("Edit table");
            var rows = ui.One<ItemsControl>(i => i.Name == "RowsList");

            var deleteButtons = ui.All<Button>().Where(b => b.Content as string == "✕" && rows.IsAncestorOf(b)).ToList();
            Assert.Equal(4, deleteButtons.Count);
            Assert.All(deleteButtons, b => Assert.False(b.IsTabStop));

            // Tab order inside a row: range → text → link chooser → Unique checkbox → next row's range.
            var firstRow = (ContentPresenter)rows.ItemContainerGenerator.ContainerFromIndex(0);
            var boxes = ViewTests.FindAll<TextBox>(firstRow).ToList();
            var combo = ViewTests.FindAll<ComboBox>(firstRow).Single();
            var unique = ViewTests.FindAll<CheckBox>(firstRow).Single(b => b.Name == "UniqueBox");
            var nextRange = ViewTests.FindAll<TextBox>((ContentPresenter)rows.ItemContainerGenerator.ContainerFromIndex(1)).First();

            boxes[0].Focus();
            Assert.Same(boxes[0], ui.Focused);
            boxes[0].MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Assert.Same(boxes[1], ui.Focused);
            boxes[1].MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Assert.Same(combo, ui.Focused);
            combo.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Assert.Same(unique, ui.Focused);
            unique.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Assert.Same(nextRange, ui.Focused);
        });
    }

    [Fact]
    public void Following_a_link_moves_focus_to_Roll_and_a_manual_roll_keeps_the_cursor_in_the_box()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.SelectTable("Scavenging");
            ui.Click("Roll");

            var manual = ui.One<TextBox>(t => t.Name == "ManualBox");
            manual.Focus();
            manual.Text = "9";
            ui.Press(manual, Key.Enter, until: () => ui.Texts().Any(t => t.Text == "Rolled 9"));
            Assert.Same(manual, ui.Focused);                       // ready for the next number without touching the mouse

            ui.Click("Open Scavenged Items");
            Assert.Same(ui.One<Button>(b => b.Name == "RollButton"), ui.Focused);
        });
    }
}

/// <summary>The window at realistic desktop sizes: everything stays reachable and readable, using ordinary scrolling.</summary>
[Collection("UI")]
public class LayoutViewTests
{
    private static Rect BoundsIn(FrameworkElement element, UIElement ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static bool InView(ScrollViewer scroller, FrameworkElement element)
    {
        var b = BoundsIn(element, scroller);
        return b.Top >= -1 && b.Bottom <= scroller.ViewportHeight + 1;
    }

    private static UiHarness Busy(int width, int height)
    {
        var ui = new UiHarness(6, (db, c) =>
        {
            Fixtures.SeedScavenging(db, c.Id);
            db.SaveTable(Fixtures.RoomFeatures(c.Id));
            for (var i = 1; i <= 8; i++)
                db.SaveTable(Fixtures.ScavengedItems(c.Id).Also(t => t.Name = $"A fairly long table name number {i} for testing"));
        });
        ui.Window.Width = width;
        ui.Window.Height = height;
        ui.Layout();
        return ui;
    }

    [Theory]
    [InlineData(1000, 640)]
    [InlineData(1024, 768)]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    public void The_left_pane_and_the_Recent_Rolls_panel_stay_usable_with_a_full_set_of_recent_tables_and_rolls(int width, int height)
    {
        Sta.Run(() =>
        {
            using var ui = Busy(width, height);
            foreach (var name in new[] { "Room Features", "Scavenging", "A fairly long table name number 1 for testing",
                                          "A fairly long table name number 2 for testing", "A fairly long table name number 3 for testing" })
            {
                ui.SelectTable(name);
                ui.Click("Roll");
            }
            var session = Assert.IsType<RollViewModel>(ui.Main.Current);
            for (var i = 0; i < 45; i++) session.RollCommand.Execute(null);
            ui.Layout();

            var scroller = ui.One<ScrollViewer>(s => s.Name == "LeftScroll");
            scroller.ScrollToTop();                                     // selecting a list row can scroll the sidebar
            ui.Layout();
            Assert.Equal(5, ui.Main.RecentTables.Count);                              // still tracked, no longer listed
            Assert.Equal(50, ui.Main.RecentRolls.Count);
            Assert.DoesNotContain(ui.All<Button>(), b => scroller.IsAncestorOf(b) && b.DataContext is RecentRollViewModel or TableSummary);
            Assert.True(InView(scroller, ui.One<Button>(b => b.Name == "PasteTableButton")));
            Assert.True(InView(scroller, ui.One<Button>(b => b.Name == "ManageCollectionButton")));
            Assert.True(InView(scroller, ui.One<TextBox>(t => t.Name == "TableFilterBox")));
            Assert.True(ui.One<ListBox>(l => l.Name == "TablesList").ActualHeight >= 90, "the table list must keep a usable height");

            // If everything does not fit, the pane scrolls; nothing is clipped without a way to reach it.
            if (scroller.ExtentHeight > scroller.ViewportHeight + 1)
                Assert.Equal(Visibility.Visible, scroller.ComputedVerticalScrollBarVisibility);
            scroller.ScrollToBottom();
            ui.Layout();
            Assert.True(InView(scroller, ui.One<Button>(b => b.Content as string == "Delete table")));

            // Long names are trimmed rather than pushing the pane wider.
            Assert.All(ui.All<TextBlock>().Where(t => scroller.IsAncestorOf(t) && t.Text.StartsWith("A fairly long") && t.IsVisible), t => Assert.Equal(TextTrimming.CharacterEllipsis, t.TextTrimming));
            Assert.True(scroller.ExtentWidth <= scroller.ViewportWidth + 1, "no horizontal scrolling in the left pane");

            // Recent Rolls open: its list takes at most 240 px and 40% of the main area, and the Roll button stays on screen above it.
            ui.Main.IsRecentRollsExpanded = true;
            ui.Layout();
            var main = ui.One<Grid>(g => g.Name == "MainArea");
            var rolls = ui.One<ScrollViewer>(s => s.Name == "RecentRollsScroller");
            Assert.True(rolls.ActualHeight <= Math.Min(240, main.ActualHeight * 0.4) + 1, $"Recent Rolls is {rolls.ActualHeight:0} px of {main.ActualHeight:0}");
            var panelTop = BoundsIn(ui.One<Expander>(e => e.Name == "RecentRollsPanel"), ui.Window).Top;
            var roll = BoundsIn(ui.One<Button>(b => b.Name == "RollButton"), ui.Window);
            Assert.True(roll.Top >= 0 && roll.Bottom <= panelTop, $"the Roll button ({roll}) must stay above Recent Rolls ({panelTop:0})");
            rolls.ScrollToBottom();                                                    // the oldest roll is reachable in its own scroll
            ui.Layout();
            var oldest = ui.All<Button>().Last(b => b.DataContext is RecentRollViewModel && b.IsVisible);
            Assert.True(InView(rolls, oldest));
            Assert.True(rolls.ExtentWidth <= rolls.ViewportWidth + 1, "long results wrap: no horizontal scrolling");
        });
    }

    [Theory]
    [InlineData(1000, 640)]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    public void The_review_screen_never_clips_its_controls_and_long_text_wraps(int width, int height)
    {
        Sta.Run(() =>
        {
            using var ui = Busy(width, height);
            ui.SelectTable("Room Features");
            ui.Click("Edit table");
            ui.Click("Paste rows…");            // the tallest state of the screen
            var review = (ReviewViewModel)ui.Main.Current!;
            review.SelectedResultSet.Rows[0].Text = "A very long piece of result text that keeps going and going " + string.Concat(Enumerable.Repeat("so that it has to wrap onto another line to stay readable and readable and readable ", 8));
            ui.Layout();

            var clientWidth = ui.Window.ActualWidth;
            foreach (var name in new[] { "Result sets ▾", "Paste rows…", "Unique ▾", "Cleanup ▾", "Add row", "Save Table", "Cancel", "Add to end", "Close" })
            {
                var button = ui.One<Button>(b => b.IsVisible && b.Content as string == name);
                var b = BoundsIn(button, ui.Window);
                Assert.True(b.Left >= 0 && b.Right <= clientWidth + 1, $"'{name}' is clipped horizontally at {width}x{height}: {b}");
            }

            var save = BoundsIn(ui.One<Button>(b => b.Content as string == "Save Table"), ui.Window);
            Assert.True(save.Bottom <= ui.Window.ActualHeight, "the Save button must stay on screen");

            // Every row's ✕ (the rightmost control) is inside the window; the long text wrapped instead of overflowing.
            var rows = ui.One<ItemsControl>(i => i.Name == "RowsList");
            Assert.All(ui.All<Button>().Where(b => b.Content as string == "✕" && rows.IsAncestorOf(b)),
                b => Assert.True(BoundsIn(b, ui.Window).Right <= clientWidth + 1));
            var longBox = ui.All<TextBox>().First(t => rows.IsAncestorOf(t) && t.Text.StartsWith("A very long piece"));
            Assert.True(longBox.ActualHeight > 30, "long text should wrap onto more lines");
            Assert.True(BoundsIn(longBox, ui.Window).Right <= clientWidth + 1);

            var source = ui.One<TextBox>(t => t.Name == "SourceBox");
            var editorGrid = Assert.IsType<Grid>(Assert.IsType<DockPanel>(source.Parent).Parent);
            Assert.False(source.IsVisible);
            Assert.False(ui.One<GridSplitter>(_ => true).IsVisible);
            Assert.Equal(0, editorGrid.ColumnDefinitions[0].ActualWidth);
            Assert.Equal(0, editorGrid.ColumnDefinitions[1].ActualWidth);
            Assert.Equal(editorGrid.ActualWidth, editorGrid.ColumnDefinitions[2].ActualWidth, 1);
            Assert.True(longBox.ActualWidth >= 150);
        });
    }

    [Theory]
    [InlineData("single edit")]
    [InlineData("unaligned edit")]
    [InlineData("import")]
    public void Review_rows_fill_the_viewport_and_result_text_absorbs_extra_width(string workspace)
    {
        Sta.Run(() =>
        {
            using var ui = Busy(1000, 640);
            if (workspace == "single edit")
            {
                ui.SelectTable("Scavenged Items");
                ui.Click("Edit table");
            }
            else if (workspace == "unaligned edit")
            {
                ui.SelectTable("Room Features");
                ui.Click("Edit table");
            }
            else
            {
                ui.Click("Paste Table…");
                ui.One<TextBox>(t => t.Name == "PasteSourceBox").Text = "Signals (d6)\n1-3 Hill\n4-6 Shore";
                ui.Click("Interpret");
            }

            var review = Assert.IsType<ReviewViewModel>(ui.Main.Current);
            Assert.False(review.IsAligned);
            Assert.Equal(workspace == "unaligned edit", review.ResultSets.Count > 1);
            var source = ui.One<TextBox>(t => t.Name == "SourceBox");
            Assert.Equal(workspace == "import", source.IsVisible);

            var scroller = ui.One<ScrollViewer>(s => s.Name == "RowsScroller");
            var pane = Assert.IsType<DockPanel>(scroller.Parent);
            var rows = ui.One<ItemsControl>(i => i.Name == "RowsList");
            var result = ui.All<TextBox>().First(t => t.Name == "ResultTextBox" && rows.IsAncestorOf(t));
            var resultHeader = ui.One<TextBlock>(t => t.IsVisible && t.Text == "Result text");
            var link = ui.All<ComboBox>().First(c => rows.IsAncestorOf(c));
            var linkHeader = ui.One<TextBlock>(t => t.IsVisible && t.Text == "Linked table");
            var rightmost = ui.All<Button>().First(b => Equals(b.Content, "✕") && rows.IsAncestorOf(b));

            void AssertColumnsFillPane()
            {
                Assert.Equal(pane.ActualWidth, scroller.ActualWidth, 1);
                Assert.Equal(scroller.ViewportWidth, BoundsIn(rightmost, scroller).Right, 1);
                Assert.Equal(BoundsIn(result, pane).Left + 4, BoundsIn(resultHeader, pane).Left, 1);
                Assert.Equal(BoundsIn(link, pane).Left, BoundsIn(linkHeader, pane).Left, 1);
            }

            AssertColumnsFillPane();
            var originalWidth = result.ActualWidth;
            var originalLinkWidth = link.ActualWidth;
            var originalViewportWidth = scroller.ViewportWidth;
            ui.Window.Width = 1180;
            ui.Window.Height = 870;
            ui.Layout();
            AssertColumnsFillPane();
            Assert.True(result.ActualWidth - originalWidth >= 100);
            Assert.Equal(scroller.ViewportWidth - originalViewportWidth, result.ActualWidth - originalWidth, 1);
            Assert.Equal(originalLinkWidth, link.ActualWidth, 1);

            if (source.IsVisible)
            {
                var splitter = ui.One<GridSplitter>(s => s.IsVisible);
                var previousSourceWidth = source.ActualWidth;
                var previousResultWidth = result.ActualWidth;
                ui.Press(splitter, Key.Right, until: () => source.ActualWidth > previousSourceWidth);
                Assert.True(source.ActualWidth > previousSourceWidth);
                Assert.True(result.ActualWidth < previousResultWidth);
                AssertColumnsFillPane();
            }
        });
    }

    [Theory]
    [InlineData(1000, 640)]
    [InlineData(1180, 870)]
    public void Import_keeps_warnings_rows_and_paste_controls_reachable_with_options_open(int width, int height)
    {
        Sta.Run(() =>
        {
            using var ui = Busy(width, height);
            ui.Click("Paste Table…");
            ui.One<TextBox>(t => t.Name == "PasteSourceBox").Text = "Signals (d6)\n1-6 Bell";
            ui.Click("Interpret");
            var review = Assert.IsType<ReviewViewModel>(ui.Main.Current);
            var options = ui.One<Expander>(e => e.Name == "TableOptions");
            Assert.False(options.IsExpanded);
            Assert.False(ui.One<ListBox>(l => l.Name == "ResultSetTabs").IsVisible);
            Assert.Contains(ui.All<Label>(), l => l.IsVisible && Equals(l.Content, "Result set name (optional)"));
            review.ClampResultsToRange = true;
            review.IsManualSelection = true;
            ui.Layout();
            Assert.Equal("Table Options · Clamp on, Manual-selection on", options.Header);
            Assert.Equal(options.Header, System.Windows.Automation.AutomationProperties.GetName(options));
            review.DiceText = "d66";
            ui.Layout();
            Assert.Contains(ui.Texts(), t => t.Text.Contains("Clamp will be off"));

            var header = ui.One<ToggleButton>(b => b.Name == "HeaderSite" && options.IsAncestorOf(b));
            var chevron = ui.One<System.Windows.Shapes.Path>(p => p.Name == "Chevron" && header.IsAncestorOf(p));
            Assert.Equal(FontWeights.SemiBold, header.FontWeight);
            Assert.True(chevron.Data.Bounds.Height > chevron.Data.Bounds.Width);
            Assert.True(header.IsTabStop && header.Focusable);
            header.Focus();
            Assert.Same(header, ui.Focused);
            var toggle = Assert.IsAssignableFrom<IToggleProvider>(new ToggleButtonAutomationPeer(header).GetPattern(PatternInterface.Toggle));
            toggle.Toggle();
            ui.Layout();
            Assert.True(options.IsExpanded);
            Assert.True(chevron.Data.Bounds.Width > chevron.Data.Bounds.Height);
            toggle.Toggle();
            ui.Layout();
            Assert.False(options.IsExpanded);
            Assert.Same(header, ui.Focused);
            toggle.Toggle();
            ui.Layout();
            ui.Click("Paste rows…");
            ui.One<TextBox>(t => t.Name == "PasteRowsBox").Text = "11 Bell";
            ui.Layout();
            Assert.True(ui.One<TextBox>(t => t.Name == "SourceBox").IsVisible);
            Assert.Contains(ui.Texts(), t => t.Text == "1 existing row(s)");
            var replace = ui.One<Button>(b => Equals(b.Content, "Replace all rows"));
            Assert.Equal("Replace removes 1 existing row(s) from Result set 1.", System.Windows.Automation.AutomationProperties.GetHelpText(replace));
            var rowScroller = ui.One<ScrollViewer>(s => s.Name == "RowsScroller");
            var dock = Assert.IsType<DockPanel>(rowScroller.Parent);
            Assert.True(rowScroller.ViewportHeight >= 24,
                $"Rows have {rowScroller.ViewportHeight:0}px of {dock.ActualHeight:0}px in the edit pane. " +
                string.Join(", ", dock.Children.OfType<FrameworkElement>().Select(c =>
                    $"{c.Name}/{c.GetType().Name}: {c.ActualWidth:0}×{c.ActualHeight:0} ({c.Visibility})")));
            replace.BringIntoView();
            ui.Layout();
            var pasteScroller = ui.One<ScrollViewer>(s => s.Name == "PasteRowsScroller");
            var replaceBounds = BoundsIn(replace, pasteScroller);
            Assert.True(replaceBounds.Top >= -1 && replaceBounds.Bottom <= pasteScroller.ViewportHeight + 1);
            foreach (var name in new[] { "Replace all rows", "Save Table", "Cancel" })
            {
                var bounds = BoundsIn(ui.One<Button>(b => b.IsVisible && Equals(b.Content, name)), ui.Window);
                Assert.True(bounds.Right <= ui.Window.ActualWidth + 1 && bounds.Bottom <= ui.Window.ActualHeight + 1);
            }
        });
    }

    [Theory]
    [InlineData(1000, 640)]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    public void The_roll_trail_and_the_roll_control_stay_reachable_and_long_results_wrap(int width, int height)
    {
        Sta.Run(() =>
        {
            using var ui = Busy(width, height);
            ui.SelectTable("Scavenging");
            ui.Click("Roll");
            ui.Click("Open Scavenged Items");
            ui.Dice.Value = 12;
            ui.Click("Roll");

            var scroller = ui.One<ScrollViewer>(s => s.Name == "TrailScroller");
            var roll = ui.One<Button>(b => b.IsVisible && b.Content as string == "Roll");
            Assert.True(BoundsIn(roll, ui.Window).Bottom <= BoundsIn(scroller, ui.Window).Top, $"Roll must stay pinned at {width}x{height}");
            Assert.True(InView(scroller, ui.Texts().Single(t => t.Text == "Rolled 12")));
            Assert.True(scroller.ExtentWidth <= scroller.ViewportWidth + 1, "no horizontal scrolling in the trail");

            // A long result wraps within the width instead of running off the edge.
            var longText = "An extremely long result that goes on and on " + string.Concat(Enumerable.Repeat("about the many things a party might find in a dusty old chest in the corner ", 8)).TrimEnd();
            ui.SelectTable("Room Features");
            ui.Click("Edit table");
            ((ReviewViewModel)ui.Main.Current!).SelectedResultSet.Rows[2].Text = longText; // covers roll 66-70
            ui.Click("Save Table");
            ui.Dice.Value = 68;
            ui.Click("Roll");
            var shown = ui.Texts().First(t => t.Text == longText && t.Name == "ResultText");
            Assert.True(shown.ActualHeight > 40, "the long result should wrap over several lines");
            Assert.True(BoundsIn(shown, ui.Window).Right <= ui.Window.ActualWidth + 1);
        });
    }
}
