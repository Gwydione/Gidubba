using System.Windows;
using System.Windows.Controls;
using TableForge.Domain;
using TableForge.ViewModels;

namespace TableForge.Tests;

[Collection("UI")]
public class ImportViewTests
{
    [Fact]
    public void Room_features_copy_travels_Paste_Review_Save_Roll_through_the_real_views_as_three_sets()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(68, (_, _) => { });

            // Paste → Interpret
            ui.Click("Paste Table…");
            ui.One<TextBox>(t => t.AcceptsReturn).Text = MultiSetParserTests.RoomFeatures;
            ui.Click("Interpret");

            // Review: three sets on one screen, none needing attention.
            var source = ui.One<TextBox>(t => t.Name == "SourceBox");
            Assert.True(source.IsVisible);
            Assert.True(source.IsReadOnly);
            Assert.Equal(MultiSetParserTests.RoomFeatures, source.Text);
            Assert.True(ui.One<GridSplitter>(_ => true).IsVisible);
            var tabs = ui.One<ListBox>(l => l.Name == "ResultSetTabs");
            var rows = ui.One<ItemsControl>(i => i.Name == "RowsList");
            Assert.Equal("Room Features", ui.One<TextBox>(t => t.Name == "NameBox").Text);
            Assert.Equal(["Ambient", "Noise", "General Feature"], tabs.Items.Cast<ResultSetEditorViewModel>().Select(s => s.DisplayName).ToArray());
            Assert.Equal(4, rows.Items.Count);
            Assert.Equal("Ambient", ui.One<TextBox>(t => t.Name == "SetNameBox").Text);
            Assert.DoesNotContain(ui.Texts(), t => t.Text.StartsWith("⚠"));

            tabs.SelectedIndex = 1;
            ui.Layout();
            Assert.Equal(5, rows.Items.Count);
            Assert.Equal("Noise", ui.One<TextBox>(t => t.Name == "SetNameBox").Text);
            Assert.Contains(ui.All<TextBox>(), t => rows.IsAncestorOf(t) && t.Text == "Low chanting");

            // Save → Roll: one number, three outputs.
            ui.Click("Save Table");
            ui.Click("Roll");
            Assert.Equal(["Rolled 68"], ui.Texts().Where(t => t.Text.StartsWith("Rolled")).Select(t => t.Text).ToArray());
            Assert.Equal(["Smell of burning flesh", "Hissing", "Grated floors reveal dozens of people below"],
                ui.Texts().Where(t => t.Name == "ResultText").Select(t => t.Text).ToArray());
        });
    }

    [Fact]
    public void Uncertain_structure_is_visible_on_the_review_screen_and_side_by_side_text_is_split()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (_, _) => { });
            ui.Click("Paste Table…");
            ui.One<TextBox>(t => t.AcceptsReturn).Text = "d100 Names\n01-25 Ash        51-75 Kel\n26-50 Bar        76-00 Lor";
            ui.Click("Interpret");

            var rows = ui.One<ItemsControl>(i => i.Name == "RowsList");
            Assert.Equal(4, rows.Items.Count);
            Assert.Contains(ui.All<TextBlock>(), t => t.Name == "NotesText" && t.IsVisible && t.Text.Contains("side-by-side")); // the split is reported on its row
            Assert.Equal(["Ash", "Bar", "Kel", "Lor"], ui.All<TextBox>().Where(t => rows.IsAncestorOf(t) && t.Text.Length is > 0 and < 5 && !char.IsDigit(t.Text[0])).Select(t => t.Text).ToArray());
        });
    }

    [Fact]
    public void Rows_can_be_pasted_into_the_selected_result_set_from_the_review_screen()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1, (_, _) => { });
            ui.Click("Paste Table…");
            ui.One<TextBox>(t => t.AcceptsReturn).Text = MultiSetParserTests.RoomFeatures;
            ui.Click("Interpret");
            var tabs = ui.One<ListBox>(l => l.Name == "ResultSetTabs");
            var rows = ui.One<ItemsControl>(i => i.Name == "RowsList");

            Assert.False(ui.One<TextBox>(t => t.Name == "PasteRowsBox").IsVisible);   // the panel is inline and closed by default
            tabs.SelectedIndex = 1;
            ui.Layout();
            ui.Click("Paste rows into this set…");
            Assert.True(ui.One<TextBox>(t => t.Name == "PasteRowsBox").IsVisible);
            Assert.Contains(ui.Texts(), t => t.Text.Contains("Noise") && t.Text == "Noise");

            ui.One<TextBox>(t => t.Name == "PasteRowsBox").Text = "01-50 Quiet\n51-00 Loud";
            ui.Click("Replace all rows");

            Assert.Equal(2, rows.Items.Count);
            Assert.Contains(ui.Texts(), t => t.Text == "Replaced the rows of Noise with 2 pasted rows.");
            Assert.Equal(["Cold stale air", "Damp stone", "Smell of burning flesh", "Heavy incense"],
                ((ReviewViewModel)ui.Main.Current!).ResultSets[0].Rows.Select(r => r.Text).ToArray());   // other sets untouched
            Assert.Equal("Room Features", ui.One<TextBox>(t => t.Name == "NameBox").Text);
            Assert.Equal("d100", ui.One<TextBox>(t => t.Name == "DiceBox").Text);

            ui.Click("Close");
            Assert.False(ui.One<TextBox>(t => t.Name == "PasteRowsBox").IsVisible);
        });
    }

    // ---- long roll trails -----------------------------------------------------------------

    /// <summary>True when the element lies fully inside the scroll viewer's visible area.</summary>
    private static bool IsInView(ScrollViewer scroller, FrameworkElement element)
    {
        var bounds = element.TransformToAncestor(scroller).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        return bounds.Top >= -1 && bounds.Bottom <= scroller.ViewportHeight + 1;
    }

    [Fact]
    public void Repeated_rolls_replace_the_visible_outcome_and_keep_Roll_pinned()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(12, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.SelectTable("Scavenged Items");
            var scroller = ui.One<ScrollViewer>(s => s.Name == "TrailScroller");
            Assert.Equal(0, scroller.VerticalOffset);
            var rollButton = ui.One<Button>(b => b.Name == "RollButton");
            var rollPosition = rollButton.TranslatePoint(new Point(), ui.Window);

            for (var i = 0; i < 14; i++) ui.Click("Roll");

            Assert.Equal(rollPosition, rollButton.TranslatePoint(new Point(), ui.Window));
            Assert.True(IsInView(scroller, ui.Texts().Single(t => t.Text.StartsWith("Rolled"))), "the newest roll must be visible");
            Assert.Single(Assert.IsType<RollViewModel>(ui.Main.Current).Current.Outcomes);
            Assert.Equal(14, ui.Db.GetRollHistory().Count);
        });
    }

    [Fact]
    public void Following_a_link_from_a_long_trail_brings_the_new_step_and_its_roll_button_into_view()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.SelectTable("Scavenging");
            var scroller = ui.One<ScrollViewer>(s => s.Name == "TrailScroller");
            var rollButton = ui.One<Button>(b => b.Name == "RollButton");
            var rollPosition = rollButton.TranslatePoint(new Point(), ui.Window);
            var roll = Assert.IsType<RollViewModel>(ui.Main.Current);
            roll.RollCount = 10;
            ui.Layout();
            ui.Click("Roll 10 Times");                                       // one action with ten results
            Assert.True(scroller.ExtentHeight > scroller.ViewportHeight);

            roll.Results.Single().FollowCommand!.Execute(null);
            ui.Layout();

            Assert.Equal(2, roll.Steps.Count);
            Assert.Equal(10, roll.Steps[0].Outcomes.Count);                  // the entire parent action is retained
            Assert.True(IsInView(scroller, ui.Texts().Single(t => t.Text == "Scavenged Items" && t.Name == "StepTitleText")), "the new step's heading must be visible");
            Assert.Equal(rollPosition, rollButton.TranslatePoint(new Point(), ui.Window));
            Assert.Contains(ui.Texts(), t => t.Name == "CurrentTableHeading" && t.Text == "Scavenged Items");
            Assert.Contains(ui.Texts(), t => t.Name == "CurrentDiceInfo" && t.Text == roll.DiceInfo);
            Assert.Equal(10, ui.Dice.Calls);                                 // following did not roll
        });
    }

    [Fact]
    public void Reopening_the_same_table_from_the_sidebar_starts_a_fresh_session_at_the_top()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(12, (db, c) => { Fixtures.SeedScavenging(db, c.Id); });
            ui.SelectTable("Scavenged Items");
            var scroller = ui.One<ScrollViewer>(s => s.Name == "TrailScroller");
            var before = Assert.IsType<RollViewModel>(ui.Main.Current);
            before.RollCount = 10;
            ui.Layout();
            ui.Click("Roll 10 Times");
            scroller.ScrollToEnd();                 // reading the entries below the ten results
            ui.Layout();
            Assert.True(scroller.VerticalOffset > 0);

            ui.SelectTable("Scavenged Items");

            Assert.Equal(0, scroller.VerticalOffset);
            var reopened = Assert.IsType<RollViewModel>(ui.Main.Current);
            Assert.NotSame(before, reopened);
            Assert.Empty(reopened.Current.Outcomes);
            Assert.Equal(10, ui.Db.GetRollHistory().Count);
        });
    }
}
