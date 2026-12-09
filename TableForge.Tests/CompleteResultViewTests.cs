using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TableForge.Data;
using TableForge.Dice;
using TableForge.Domain;
using TableForge.ViewModels;
using TableForge.Views;

namespace TableForge.Tests;

/// <summary>
/// The unified Complete Result in the real Roll screen: one interactive display of the current sequence under a slim pinned
/// header (collapse, Copy Complete Result), the results laid out compactly, then the entries in the same scrolling area —
/// scrolling only as far as the current outcome needs, keyboard order and accessibility, and the small-window layouts.
/// </summary>
[Collection("UI")]
public class CompleteResultViewTests
{
    private static Border Header(UiHarness ui) => ui.One<Border>(b => b.Name == "CompleteResultPanel");
    private static ScrollViewer Trail(UiHarness ui) => ui.One<ScrollViewer>(s => s.Name == "TrailScroller");
    private static ItemsControl Results(UiHarness ui) => ui.One<ItemsControl>(i => i.Name == "StepsList");
    private static Expander Expander(UiHarness ui) => ui.One<Expander>(e => e.Name == "CompleteResultExpander");
    private static RollViewModel Session(UiHarness ui) => (RollViewModel)ui.Main.Current!;

    private static IExpandCollapseProvider Toggle(UiHarness ui) =>
        (IExpandCollapseProvider)new ExpanderAutomationPeer(Expander(ui)).GetPattern(PatternInterface.ExpandCollapse);

    private static string[] Shown(UiHarness ui, string name) =>
        ui.Texts().Where(t => t.Name == name).Select(t => t.Text).ToArray();

    private static TextBlock[] ShownBlocks(UiHarness ui, string name) => ui.Texts().Where(t => t.Name == name).ToArray();

    private static Rect BoundsIn(FrameworkElement element, Visual root) =>
        element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    /// <summary>Where an element sits inside the trail's visible area (0 is the top of what is shown).</summary>
    private static Rect InViewport(UiHarness ui, FrameworkElement element)
    {
        var trail = Trail(ui);
        var viewport = (ScrollContentPresenter)trail.Template.FindName("PART_ScrollContentPresenter", trail);
        return BoundsIn(element, viewport);
    }

    private static bool WhollyInView(UiHarness ui, FrameworkElement element)
    {
        var bounds = InViewport(ui, element);
        return bounds.Top >= -1 && bounds.Bottom <= Trail(ui).ViewportHeight + 1;
    }

    /// <summary>Saves a chain of <paramref name="count"/> d20 tables ("Step 1" → "Step 2" → …), each one long result linking on.</summary>
    private static void SeedChain(AppDatabase db, Collection c, int count, string text = "")
    {
        long? next = null;
        for (var i = count; i >= 1; i--)
        {
            var table = Fixtures.Table(DiceExpression.Parse("d20"), (1, 20, text.Length > 0 ? $"Step {i}: {text}" : $"Result of step {i}"));
            table.Name = $"Step {i}";
            table.CollectionId = c.Id;
            table.ResultSets[0].Entries[0].LinkedTableId = next;
            next = db.SaveTable(table).Id;
        }
    }

    private const string Long = "A long result written by the table's author, which goes on for a while so that it wraps over several lines " +
        "in the results, as real tables often do.";

    // ---- the header and the first roll ----------------------------------------------------------------------------------

    [Fact]
    public void The_header_is_shown_before_the_first_roll_and_Copy_waits_for_a_result()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(68, (db, c) => db.SaveTable(Fixtures.RoomFeatures(c.Id)));
            ui.SelectTable("Room Features");

            Assert.True(Header(ui).IsVisible);
            Assert.True(Expander(ui).IsExpanded);
            Assert.Equal(["Complete Result"], Shown(ui, "CompleteResultHeadingText"));
            Assert.False(ui.One<Button>(b => b.Name == "CopyCompleteResultButton").IsEnabled);
            Assert.Equal(["Not rolled yet."], Shown(ui, "NotRolledText"));
            Assert.Empty(Shown(ui, "StepTitleText"));        // one step: the pinned heading names it, never twice

            var view = ui.One<RollView>(_ => true);
            var controls = BoundsIn(ui.One<StackPanel>(s => s.Name == "RollControls"), view);
            var header = BoundsIn(Header(ui), view);
            Assert.True(controls.Bottom <= header.Top + 1 && header.Bottom <= BoundsIn(Trail(ui), view).Top + 1);
            Assert.True(header.Height <= 40, $"the header is {header.Height:0} px");
        });
    }

    [Fact]
    public void A_single_roll_shows_each_result_set_once_beside_its_name_and_can_be_copied()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(68, (db, c) => db.SaveTable(Fixtures.RoomFeatures(c.Id)));
            ui.SelectTable("Room Features");
            ui.Click("Roll");

            Assert.Equal(["Smell of burning flesh", "Hissing", "Grated floors reveal dozens of people below"], Shown(ui, "ResultText"));
            Assert.Equal(["Ambient:", "Noise:", "General Feature:"], Shown(ui, "ResultSetLabel")); // the colon is display only
            Assert.Equal(["Rolled 68"], Shown(ui, "RollDisplayText"));
            Assert.Empty(Shown(ui, "CurrentTagText"));      // nothing to tell apart with one step
            Assert.All(ShownBlocks(ui, "ResultText"), t => Assert.Equal(22, t.FontSize));
            Assert.All(ShownBlocks(ui, "ResultText"), t => Assert.Equal(FontWeights.Normal, t.FontWeight));

            // Each name sits to the left of its own result, on the same row, and the results line up in one column.
            var labels = ShownBlocks(ui, "ResultSetLabel");
            var results = ShownBlocks(ui, "ResultText");
            var lefts = results.Select(r => BoundsIn(r, ui.Window).Left).Distinct().ToList();
            Assert.Single(lefts);
            for (var i = 0; i < labels.Length; i++)
            {
                var label = BoundsIn(labels[i], ui.Window);
                var result = BoundsIn(results[i], ui.Window);
                Assert.True(label.Right <= result.Left, $"{labels[i].Text} must sit left of its result");
                Assert.InRange(label.Top, result.Top - 2, result.Top + 8);
                Assert.Equal(14, labels[i].FontSize);
            }

            ui.Click("Copy Complete Result");
            Assert.Equal("Ambient: Smell of burning flesh\r\nNoise: Hissing\r\nGeneral Feature: Grated floors reveal dozens of people below",
                ui.Copied.Last());
            Assert.Equal(["Complete result copied."], Shown(ui, "CompleteResultCopyMessageText"));
        });
    }

    [Fact]
    public void An_unnamed_result_set_spans_both_columns()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(13, (db, c) => db.SaveTable(Fixtures.ScavengedItems(c.Id)));
            ui.SelectTable("Scavenged Items");
            ui.Click("Roll");

            Assert.Empty(Shown(ui, "ResultSetLabel"));
            var result = BoundsIn(ShownBlocks(ui, "ResultText").Single(), ui.Window);
            var meta = BoundsIn(ShownBlocks(ui, "RollDisplayText").Single(), ui.Window);
            Assert.Equal(meta.Left, result.Left, 1);
        });
    }

    [Fact]
    public void Long_names_and_multiline_results_wrap_without_truncation_or_sideways_scrolling()
    {
        const string longName = "A result set with a long name that its author chose to describe exactly what it holds";
        Sta.Run(() =>
        {
            using var ui = new UiHarness(3, (db, c) => db.SaveTable(new RollableTable
            {
                CollectionId = c.Id,
                Name = "Long Labels",
                Dice = DiceExpression.Parse("d6"),
                ResultSets =
                [
                    new ResultSet { Name = longName, SortOrder = 0, Entries = [new TableEntry { Min = 1, Max = 6, Text = "First line\nSecond line", SortOrder = 0 }] },
                    new ResultSet { Name = "Short", SortOrder = 1, Entries = [new TableEntry { Min = 1, Max = 6, Text = Long, SortOrder = 0 }] },
                ],
            }));
            ui.Window.Width = 1000;
            ui.Layout();
            ui.SelectTable("Long Labels");
            ui.Click("Roll");

            var label = ShownBlocks(ui, "ResultSetLabel").Single(t => t.Text == longName + ":");
            Assert.True(label.ActualWidth <= 180 + 0.5, $"the label is {label.ActualWidth:0} px wide");
            Assert.True(label.ActualHeight > 2 * label.FontSize, "a long name wraps onto further lines");
            Assert.Equal(TextTrimming.None, label.TextTrimming);
            var results = ShownBlocks(ui, "ResultText");
            Assert.All(results, r => Assert.True(r.ActualHeight > 1.5 * r.FontSize, $"'{r.Text}' should take several lines"));
            Assert.All(results, r => Assert.Equal(TextTrimming.None, r.TextTrimming));
            Assert.True(Trail(ui).ExtentWidth <= Trail(ui).ViewportWidth + 1);
        });
    }

    // ---- multiple rolls, manual entry and the metadata line --------------------------------------------------------------

    [Fact]
    public void A_roll_and_its_metadata_share_one_line_and_an_entered_result_says_so()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(13, (db, c) => db.SaveTable(Fixtures.ScavengedItems(c.Id)));
            ui.SelectTable("Scavenged Items");
            Session(ui).RollCount = 2;
            ui.Layout();
            ui.Click("Roll 2 Times");

            Assert.Equal(["Roll 1", "Roll 2"], Shown(ui, "BatchLabelText"));
            Assert.Equal(["Rolled 13", "Rolled 13"], Shown(ui, "RollDisplayText"));
            Assert.Equal(["Waterskin", "Waterskin"], Shown(ui, "ResultText"));
            var batch = ShownBlocks(ui, "BatchLabelText");
            var rolled = ShownBlocks(ui, "RollDisplayText");
            for (var i = 0; i < 2; i++)
            {
                Assert.Equal(BoundsIn(batch[i], ui.Window).Top, BoundsIn(rolled[i], ui.Window).Top, 1); // "Roll 1 · Rolled 13"
                Assert.True(BoundsIn(batch[i], ui.Window).Right < BoundsIn(rolled[i], ui.Window).Left);
                Assert.Equal(13, rolled[i].FontSize);
            }
            Assert.Empty(Shown(ui, "EnteredText"));

            // Each roll's line is shaded light green; the results below it stay on the screen's white.
            var bands = ui.All<Border>().Where(b => b.Name == "OutcomeMetadataBand" && b.IsVisible).ToList();
            Assert.Equal(2, bands.Count);
            Assert.All(bands, b => Assert.Equal(Color.FromRgb(0xED, 0xF6, 0xEF), ((SolidColorBrush)b.Background).Color));
            Assert.All(bands, b => Assert.Equal(new Thickness(0), b.BorderThickness));
            for (var i = 0; i < 2; i++)
            {
                Assert.True(bands[i].IsAncestorOf(batch[i]) && bands[i].IsAncestorOf(rolled[i]));
                Assert.False(bands[i].IsAncestorOf(ShownBlocks(ui, "ResultText")[i]));
                Assert.True(BoundsIn(bands[i], ui.Window).Bottom <= BoundsIn(ShownBlocks(ui, "ResultText")[i], ui.Window).Top + 1);
                Assert.InRange(bands[i].ActualHeight, rolled[i].ActualHeight, rolled[i].ActualHeight + 4); // no extra padding
            }

            ui.One<TextBox>(t => t.Name == "ManualBox").Text = "5";
            ui.Click("Resolve");
            Assert.Empty(Shown(ui, "BatchLabelText"));   // the entered result replaced the whole group
            Assert.Equal(["Rolled 5"], Shown(ui, "RollDisplayText"));
            Assert.Equal(["entered"], Shown(ui, "EnteredText"));
            Assert.Equal(["Torn cloth"], Shown(ui, "ResultText"));
            var single = ui.All<Border>().Single(b => b.Name == "OutcomeMetadataBand" && b.IsVisible);
            Assert.Equal(Colors.Transparent, ((SolidColorBrush)single.Background).Color); // one roll: nothing to tell apart
        });
    }

    [Fact]
    public void Clamp_and_modifier_notes_join_the_metadata_line()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(18, (db, c) =>
            {
                var items = Fixtures.ScavengedItems(c.Id);
                items.ClampResultsToRange = true;
                db.SaveTable(items);
            });
            ui.SelectTable("Scavenged Items");
            Session(ui).ModifierText = "+5";
            ui.Click("Roll");

            Assert.Equal(["Rolled 23"], Shown(ui, "RollDisplayText"));
            Assert.Equal(["18 +5 situational"], Shown(ui, "BreakdownText"));
            Assert.Equal(["Resolved as 20 (clamped)"], Shown(ui, "ClampNoteText"));
            var top = BoundsIn(ShownBlocks(ui, "RollDisplayText").Single(), ui.Window).Top;
            Assert.Equal(top, BoundsIn(ShownBlocks(ui, "ClampNoteText").Single(), ui.Window).Top, 1);
            Assert.Equal(["Silver coin"], Shown(ui, "ResultText"));
        });
    }

    // ---- linked sequences ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_linked_sequence_names_each_step_once_and_marks_the_current_one_in_words()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.SelectTable("Scavenging");
            ui.Click("Roll");
            ui.Click("Open Scavenged Items");

            Assert.Equal(["Scavenging", "Scavenged Items"], Shown(ui, "StepTitleText"));
            Assert.All(ShownBlocks(ui, "StepTitleText"), t => Assert.Equal(18, t.FontSize));
            Assert.All(ShownBlocks(ui, "StepTitleText"), t => Assert.Equal(AutomationHeadingLevel.Level2, AutomationProperties.GetHeadingLevel(t)));
            Assert.Single(ShownBlocks(ui, "LinkedStepMark"));                   // "↳" only before the linked step
            Assert.Equal(["Current"], Shown(ui, "CurrentTagText"));
            Assert.Equal(["Press Roll above to continue."], Shown(ui, "NotRolledText"));
            var current = ui.Texts().Single(t => t.Name == "CurrentTagText");
            var steps = ui.All<Border>().Where(b => b.Name == "StepPanel" && b.IsVisible).ToList();
            Assert.Equal(2, steps.Count);
            Assert.True(steps[1].IsAncestorOf(current));
            Assert.Equal(Colors.Transparent, ((SolidColorBrush)steps[0].BorderBrush).Color);
            Assert.NotEqual(Colors.Transparent, ((SolidColorBrush)steps[1].BorderBrush).Color);
            Assert.Equal(["→ Scavenged Items"], Shown(ui, "LinkedNoteText"));    // followed: says where the sequence went
            Assert.Contains(ui.Texts(), t => t.Name == "CurrentTableHeading" && t.Text == "Scavenged Items");

            ui.Dice.Value = 13;
            ui.Click("Roll");
            Assert.Empty(Shown(ui, "NotRolledText"));
            var results = ShownBlocks(ui, "ResultText");
            Assert.Equal(["1x Scavenged Item", "Waterskin"], results.Select(r => r.Text));
            Assert.Equal([18.0, 22.0], results.Select(r => r.FontSize)); // the earlier step's result is smaller than the current one
            Assert.Equal(2, ui.Texts().Count(t => t.Name == "StepTitleText"));

            ui.Click("Copy Complete Result");
            Assert.Equal("1x Scavenged Item\r\nWaterskin", ui.Copied.Last());

            ui.Dice.Value = 9;
            ui.Click("Roll");                                                   // rolling the linked step again replaces only its outcome
            Assert.Equal(["1x Scavenged Item", "D4 rations"], Shown(ui, "ResultText"));
            Assert.Empty(Shown(ui, "CompleteResultCopyMessageText"));
        });
    }

    [Fact]
    public void A_link_the_sequence_left_is_marked_not_followed()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.SelectTable("Scavenging");
            Session(ui).RollCount = 2;
            ui.Layout();
            ui.Click("Roll 2 Times");
            Assert.Equal(2, ui.All<Button>().Count(b => b.IsVisible && b.Content as string == "Open Scavenged Items"));

            Session(ui).LatestRolls[0].Lines[0].FollowCommand!.Execute(null);
            ui.Layout();

            Assert.Equal(["→ Scavenged Items", "→ Scavenged Items (not followed)"], Shown(ui, "LinkedNoteText"));
            Assert.False(ui.HasVisibleButton("Open Scavenged Items"));
        });
    }

    [Fact]
    public void Back_keeps_the_previous_sequence_and_the_next_result_starts_a_new_one()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.SelectTable("Scavenging");
            ui.Click("Roll");
            ui.Click("Open Scavenged Items");
            ui.Click("Roll");
            ui.Click("← Back to Scavenging");

            Assert.Equal(["Complete Result · previous roll"], Shown(ui, "CompleteResultHeadingText"));
            Assert.Equal(["Scavenging", "Scavenged Items", "Scavenging"], Shown(ui, "StepTitleText"));
            Assert.Equal(["Back to the original table"], Shown(ui, "ReturnedText"));
            Assert.Equal(["Not rolled yet."], Shown(ui, "NotRolledText"));
            Assert.Equal(2, Shown(ui, "ResultText").Length);

            ui.Dice.Value = 3;
            ui.Click("Roll");
            Assert.Equal(["Complete Result"], Shown(ui, "CompleteResultHeadingText"));
            Assert.Empty(Shown(ui, "StepTitleText"));     // one step again: only the pinned heading
            Assert.Empty(Shown(ui, "ReturnedText"));
            Assert.Equal(["Nothing useful"], Shown(ui, "ResultText"));
            ui.Click("Copy Complete Result");
            Assert.Equal("Nothing useful", ui.Copied.Last());
        });
    }

    [Fact]
    public void Problems_and_unavailable_links_use_the_screens_own_colours()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) =>
            {
                var (items, _) = Fixtures.SeedScavenging(db, c.Id);
                items.ResultSets[0].Entries.RemoveAll(e => e.Min == 20); // no row covers 20
                db.SaveTable(items);
            });
            ui.SelectTable("Scavenging");
            ui.Click("Roll");
            ui.Click("Open Scavenged Items");
            ui.Dice.Value = 20;
            ui.Click("Roll");

            var problem = ui.Texts().Single(t => t.Name == "ResultText" && t.Text == "No entry covers 20.");
            Assert.Equal(Color.FromRgb(0xA0, 0, 0), ((SolidColorBrush)problem.Foreground).Color);
            Assert.Equal(16, problem.FontSize);
        });
    }

    // ---- rich text and inline dice ------------------------------------------------------------------------------------------

    [Fact]
    public void Bold_and_italic_results_keep_their_formatting_beside_the_label_and_copy_as_plain_text()
    {
        Sta.Run(() =>
        {
            var (text, styles) = TextStylesTests.Md("The shrine to **Vorn** is *cracked* and cold.");
            using var ui = new UiHarness(1, (db, c) => db.SaveTable(new RollableTable
            {
                CollectionId = c.Id,
                Name = "Shrines",
                Dice = DiceExpression.Parse("d4"),
                ResultSets = [new ResultSet { Name = "Shrine", Entries = [new TableEntry { Min = 1, Max = 4, Text = text, Styles = styles }] }],
            }));
            ui.SelectTable("Shrines");
            ui.Click("Roll");

            var result = ShownBlocks(ui, "ResultText").Single();
            Assert.Equal(text, result.Text);
            Assert.Equal(
                [("The shrine to ", false, false), ("Vorn", true, false), (" is ", false, false), ("cracked", false, true), (" and cold.", false, false)],
                result.Inlines.OfType<System.Windows.Documents.Run>()
                    .Select(r => (r.Text, r.FontWeight == FontWeights.Bold, r.FontStyle == FontStyles.Italic)).ToArray());
            Assert.Equal(["Shrine:"], Shown(ui, "ResultSetLabel"));

            ui.Click("Copy Complete Result");
            Assert.Equal("Shrine: The shrine to Vorn is cracked and cold.", ui.Copied.Last()); // stored name, no markup
        });
    }

    [Fact]
    public void Copy_Complete_Result_copies_inline_dice_as_rolled_including_after_a_link_is_followed()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(3, (db, c) =>
            {
                var loot = InlineFixtures.TableWithText("A pouch of 1d6 coins", c.Id);
                loot.Name = "Loot";
                db.SaveTable(InlineFixtures.TableWithText("You gain +1d4 Armor", c.Id, db.SaveTable(loot).Id));
            });
            ui.SelectTable("Test");
            ui.Click("Roll");
            ui.Click("Copy Complete Result");
            Assert.Equal("You gain +1d4 Armor", ui.Copied.Last());       // not rolled yet: as written

            ui.Dice.Value = 3;
            ui.Click("Roll d4");
            Assert.Equal(["Resolved: You gain +3 Armor"], Shown(ui, "ResolvedInlineText"));
            ui.Click("Copy Complete Result");
            Assert.Equal("You gain +3 Armor", ui.Copied.Last());

            ui.Click("Open Loot");
            Assert.Equal(["Resolved: You gain +3 Armor"], Shown(ui, "ResolvedInlineText")); // kept, without its button
            Assert.False(ui.HasVisibleButton("Roll Again"));
            ui.Dice.Value = 5;
            ui.Click("Roll");
            ui.Click("Roll d6");
            ui.Click("Copy Complete Result");
            Assert.Equal("You gain +3 Armor\r\nA pouch of 5 coins", ui.Copied.Last());
        });
    }

    // ---- collapse --------------------------------------------------------------------------------------------------------

    [Fact]
    public void Collapsed_only_the_entries_show_and_Roll_or_a_valid_entry_opens_the_results_again()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.SelectTable("Scavenging");
            ui.Click("Roll");
            ui.Click("Open Scavenged Items");
            var entries = ui.Texts().Single(t => t.Name == "EntriesHeading");
            var open = InViewport(ui, entries).Top;

            Toggle(ui).Collapse();
            ui.Layout();
            Assert.False(Session(ui).IsCompleteResultExpanded);
            Assert.False(Results(ui).IsVisible);
            Assert.True(InViewport(ui, entries).Top < open, "the entries move up into the room the results leave");
            Assert.True(Header(ui).IsVisible);
            Assert.True(ui.One<Button>(b => b.Name == "CopyCompleteResultButton").IsEnabled); // still copyable while collapsed

            Session(ui).ManualRollText = "99";                 // refused: stays collapsed
            Session(ui).ResolveManualCommand.Execute(null);
            ui.Layout();
            Assert.False(Results(ui).IsVisible);

            ui.One<TextBox>(t => t.Name == "ManualBox").Text = "13";
            ui.Click("Resolve");
            Assert.True(Results(ui).IsVisible);
            Assert.Contains("Waterskin", Shown(ui, "ResultText"));

            Toggle(ui).Collapse();
            ui.Layout();
            ui.Click("Roll");
            Assert.True(Expander(ui).IsExpanded);
            Assert.True(Results(ui).IsVisible);

            Toggle(ui).Collapse();
            ui.Layout();
            ui.SelectTable("Scavenging");                     // a newly opened table starts open
            Assert.True(Session(ui).IsCompleteResultExpanded);
            Assert.True(Results(ui).IsVisible);
        });
    }

    // ---- scrolling -------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_sequence_that_fits_is_shown_whole()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(7, (db, c) => SeedChain(db, c, 3));
            ui.Window.Width = 1920;
            ui.Window.Height = 1080;
            ui.Main.AutoFollow.IsOn = true;
            ui.Layout();
            ui.SelectTable("Step 1");
            ui.Click("Roll");
            ui.Layout();

            Assert.Equal(["Step 1", "Step 2", "Step 3"], Shown(ui, "StepTitleText"));
            Assert.Equal(0, Trail(ui).VerticalOffset);
            Assert.All(ShownBlocks(ui, "StepTitleText"), t => Assert.True(WhollyInView(ui, t)));
        });
    }

    [Theory]
    [InlineData(1000, 640, true)]
    [InlineData(1000, 640, false)]
    [InlineData(1366, 768, true)]
    public void A_long_sequence_scrolls_just_far_enough_to_show_the_current_outcome_with_its_heading(int width, int height, bool recentRolls)
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(7, (db, c) => SeedChain(db, c, 6, Long));
            ui.Window.Width = width;
            ui.Window.Height = height;
            ui.Main.AutoFollow.IsOn = true;
            ui.Main.IsRecentRollsExpanded = recentRolls;
            ui.Layout();
            ui.SelectTable("Step 1");
            ui.Click("Roll");
            ui.Layout();

            var trail = Trail(ui);
            Assert.Equal(6, Shown(ui, "ResultText").Length);
            Assert.True(trail.VerticalOffset > 0, "six long results do not fit");
            var heading = ShownBlocks(ui, "StepTitleText").Last();
            var result = ShownBlocks(ui, "ResultText").Last();
            Assert.Equal("Step 6", heading.Text);
            Assert.True(WhollyInView(ui, heading), $"the current heading {InViewport(ui, heading)} must not be clipped");
            Assert.True(WhollyInView(ui, result), $"the current outcome {InViewport(ui, result)} must be in view");

            // Only as far as needed: the current step ends at the foot of the view, so the step above stays partly in sight.
            var step = ui.All<Border>().Last(b => b.Name == "StepPanel" && b.IsVisible);
            Assert.True(InViewport(ui, step).Top > 0, "the current step is not pushed to the top of the view");

            var roll = BoundsIn(ui.One<Button>(b => b.Name == "RollButton"), ui.Window);
            Assert.True(roll.Bottom <= BoundsIn(trail, ui.Window).Top);
            Assert.True(trail.ExtentWidth <= trail.ViewportWidth + 1); // nothing scrolls sideways

            // Rolling again while the current outcome is already in view leaves the sequence where it is.
            var offset = trail.VerticalOffset;
            ui.Main.AutoFollow.IsOn = false;
            ui.Click("Roll");
            ui.Layout();
            Assert.Equal(offset, trail.VerticalOffset, 1);
        });
    }

    [Theory]
    [InlineData(1000, 640)]
    [InlineData(1180, 870)]
    public void A_batch_taller_than_the_view_starts_at_Roll_1_to_be_read_in_order(int width, int height)
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(68, (db, c) => db.SaveTable(Fixtures.RoomFeatures(c.Id)));
            ui.Window.Width = width;
            ui.Window.Height = height;
            ui.Layout();
            ui.SelectTable("Room Features");
            Trail(ui).ScrollToEnd();                     // reading the entries before rolling
            ui.Layout();
            Session(ui).RollCount = RollViewModel.MaxRollCount;
            ui.Layout();
            ui.Click($"Roll {RollViewModel.MaxRollCount} Times");
            ui.Layout();

            var labels = ShownBlocks(ui, "BatchLabelText");
            Assert.Equal(RollViewModel.MaxRollCount, labels.Length);
            Assert.False(WhollyInView(ui, labels[^1]), "the batch must be taller than the view for this check");
            Assert.Equal("Roll 1", labels[0].Text);
            Assert.True(WhollyInView(ui, labels[0]), $"Roll 1 {InViewport(ui, labels[0])} must be in view straight after the roll");
            Assert.True(WhollyInView(ui, ShownBlocks(ui, "ResultText")[0]), "and so must its result");
        });
    }

    [Fact]
    public void Page_keys_on_the_header_or_Copy_scroll_the_results_and_entries_below()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(7, (db, c) => SeedChain(db, c, 6, Long));
            ui.Window.Height = 640;
            ui.Main.AutoFollow.IsOn = true;
            ui.Layout();
            ui.SelectTable("Step 1");
            ui.Click("Roll");
            var trail = Trail(ui);
            var toggle = ui.All<System.Windows.Controls.Primitives.ToggleButton>().Single(t => Expander(ui).IsAncestorOf(t));
            var copy = ui.One<Button>(b => b.Name == "CopyCompleteResultButton");

            ui.Press(toggle, Key.Home, until: () => trail.VerticalOffset == 0);
            Assert.Equal(0, trail.VerticalOffset);
            ui.Press(toggle, Key.PageDown, until: () => trail.VerticalOffset > 0);
            var page = trail.VerticalOffset;
            Assert.True(page > 0);
            Assert.Equal(Math.Min(trail.ViewportHeight, trail.ScrollableHeight), page, 1); // one page
            ui.Press(copy, Key.PageDown, until: () => trail.VerticalOffset > page);
            var further = trail.VerticalOffset;
            Assert.True(further > page);
            ui.Press(copy, Key.PageUp, until: () => trail.VerticalOffset < further);
            Assert.Equal(Math.Max(0, further - trail.ViewportHeight), trail.VerticalOffset, 1);
            ui.Press(copy, Key.End, until: () => trail.VerticalOffset >= trail.ScrollableHeight - 1);
            Assert.Equal(trail.ScrollableHeight, trail.VerticalOffset, 1);

            // Scrolling never opens, closes or copies; collapsed, the same keys scroll the entries.
            Assert.True(Expander(ui).IsExpanded);
            Assert.Empty(ui.Copied);
            Toggle(ui).Collapse();
            ui.Layout();
            ui.Press(toggle, Key.Home, until: () => trail.VerticalOffset == 0);
            Assert.Equal(0, trail.VerticalOffset);
            if (trail.ScrollableHeight > 0)
            {
                ui.Press(toggle, Key.End, until: () => trail.VerticalOffset > 0);
                Assert.Equal(trail.ScrollableHeight, trail.VerticalOffset, 1);
            }
            Assert.False(Expander(ui).IsExpanded);

            // Other keys keep their usual meaning: Tab still moves on from the header to Copy.
            toggle.Focus();
            ui.Layout();
            Assert.True(toggle.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            ui.Layout();
            Assert.Same(copy, Keyboard.FocusedElement);
        });
    }

    [Fact]
    public void A_result_out_of_view_is_brought_back_into_view_heading_first()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(7, (db, c) => SeedChain(db, c, 6, Long));
            ui.Window.Height = 640;
            ui.Main.AutoFollow.IsOn = true;
            ui.Layout();
            ui.SelectTable("Step 1");
            ui.Click("Roll");
            ui.Main.AutoFollow.IsOn = false;
            Trail(ui).ScrollToTop();                            // reading the start of the sequence
            ui.Layout();
            Assert.False(WhollyInView(ui, ShownBlocks(ui, "ResultText").Last()));

            ui.Click("Roll");
            ui.Layout();
            Assert.True(WhollyInView(ui, ShownBlocks(ui, "StepTitleText").Last()));
            Assert.True(WhollyInView(ui, ShownBlocks(ui, "ResultText").Last()));
        });
    }

    [Theory]
    [InlineData(1000, 640)]
    [InlineData(1180, 870)]
    public void Current_outcome_keeps_priority_with_dddice_and_Recent_Rolls(int width, int height)
    {
        Sta.Run(() =>
        {
            var roller = new FakeDddiceRoller();
            var providers = new DiceProviderViewModel(new FixedDice(6), new DddiceDiceProvider(roller));
            using var ui = new UiHarness(6, (db, c) =>
            {
                var (items, _) = Fixtures.SeedScavenging(db, c.Id);
                items.ResultSets[0].Entries[0].IsUnique = true;
                items.ClampResultsToRange = true;
                db.SaveTable(items);
            }, diceProvider: providers);
            ui.Window.Width = width;
            ui.Window.Height = height;
            ui.Main.IsRecentRollsExpanded = true;
            providers.Select(DiceProviderKind.Dddice);
            ui.Layout();
            ui.SelectTable("Scavenging");

            var button = ui.One<Button>(b => b.Name == "RollButton");
            var position = BoundsIn(button, ui.Window).Location;
            ui.Click("Roll");
            Assert.True(roller.IsRollPending);
            Assert.True(ui.HasVisibleButton("Stop"));
            Assert.Equal(["Rolling…"], Shown(ui, "NotRolledText")); // the step itself says so, beside the pinned status
            Assert.Equal(position, BoundsIn(button, ui.Window).Location);
            roller.Settle(FakeDddiceRoller.Twod6(3, 3));
            Assert.True(SpinWait.SpinUntil(() => { ui.Layout(); return !Session(ui).IsRolling; }, TimeSpan.FromSeconds(5)));
            ui.Click("Open Scavenged Items");

            Assert.Equal(190, ui.One<Border>(b => b.Name == "DiceHost").ActualHeight);
            Assert.True(ui.One<WrapPanel>(p => p.Name == "UsedResultsBar").IsVisible);
            Assert.True(ui.One<ScrollViewer>(s => s.Name == "RecentRollsScroller").ViewportHeight > 0);
            Assert.True(WhollyInView(ui, ShownBlocks(ui, "StepTitleText").Last()));
            Assert.Equal(position, BoundsIn(button, ui.Window).Location);
            Toggle(ui).Collapse();
            ui.Layout();
            Assert.Equal(position, BoundsIn(button, ui.Window).Location);
            Toggle(ui).Expand();
            ui.Layout();
            Assert.Equal(position, BoundsIn(button, ui.Window).Location);

            // Fill Recent Rolls while replacing this step's displayed outcome.
            for (var i = 0; i < 50; i++)
            {
                Session(ui).ManualRollText = "12";
                Session(ui).ResolveManualCommand.Execute(null);
            }
            ui.Layout();

            Assert.Equal(50, ui.Main.RecentRolls.Count);
            Assert.Single(Session(ui).Current.Outcomes);
            var recent = ui.One<ScrollViewer>(s => s.Name == "RecentRollsScroller");
            Assert.True(recent.ExtentHeight > recent.ViewportHeight);
            Assert.True(recent.ViewportHeight > 0);
            var trail = Trail(ui);
            // At the smallest window the Recent Rolls list is already down to its minimum; with room, the results keep their share.
            if (height == 870) Assert.True(trail.ViewportHeight >= 144, $"the results have {trail.ViewportHeight:0} px");
            Assert.True(WhollyInView(ui, ShownBlocks(ui, "RollDisplayText").Last()), "the latest roll's line must be in view");
            Assert.True(WhollyInView(ui, ShownBlocks(ui, "ResultText").Last(t => t.Text == "D4 rations")), "the latest outcome must be in view");

            ui.Click("Roll");
            Assert.True(roller.IsRollPending);
            ui.Click("Stop");
            Assert.Equal(position, BoundsIn(button, ui.Window).Location);
            Assert.Equal(["D4 rations"], Shown(ui, "ResultText").Skip(1)); // a stopped roll keeps the previous outcome
        });
    }

    [Fact]
    public void Opening_another_table_starts_the_results_at_the_top_and_open()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(7, (db, c) => SeedChain(db, c, 6, Long));
            ui.Window.Height = 640;
            ui.Main.AutoFollow.IsOn = true;
            ui.Layout();
            ui.SelectTable("Step 1");
            ui.Click("Roll");
            Assert.True(Trail(ui).VerticalOffset > 0);
            Toggle(ui).Collapse();
            ui.Layout();

            ui.SelectTable("Step 2");
            Assert.Equal("Step 2", Session(ui).Title);
            Assert.True(Expander(ui).IsExpanded);
            Assert.Equal(0, Trail(ui).VerticalOffset);
            Assert.Equal(["Not rolled yet."], Shown(ui, "NotRolledText"));
        });
    }

    [Fact]
    public void Returning_from_Edit_restores_the_gameplay_layout_and_Recent_Rolls_expansion()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(7, (db, c) => SeedChain(db, c, 6, Long));
            ui.Window.Width = 1180;
            ui.Window.Height = 870;
            ui.Main.IsRecentRollsExpanded = true;
            ui.Main.AutoFollow.IsOn = true;
            ui.SelectTable("Step 1");
            ui.Click("Roll");
            var editedTable = Session(ui).Title;

            ui.Click("Edit table");
            Assert.IsType<ReviewViewModel>(ui.Main.Current);
            Assert.False(ui.One<Expander>(e => e.Name == "RecentRollsPanel").IsVisible);

            ui.Click("Cancel");
            Assert.Equal(editedTable, Session(ui).Title);
            Assert.True(Header(ui).IsVisible && Expander(ui).IsExpanded);
            Assert.Equal(0, Trail(ui).VerticalOffset);
            Assert.True(ui.One<Expander>(e => e.Name == "RecentRollsPanel").IsExpanded);
            var roll = ui.One<Button>(b => b.Name == "RollButton");
            Assert.True(roll.IsVisible);
            Assert.Same(roll, ui.Focused);
            ui.Click("Roll");
            Assert.Single(Session(ui).Current.Outcomes);
        });
    }

    // ---- keyboard and accessibility -------------------------------------------------------------------------------------

    [Fact]
    public void Focus_goes_to_Roll_after_a_link_and_Tab_reaches_the_header_toggle_Copy_then_the_results()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.SelectTable("Scavenging");
            ui.Click("Roll");
            Assert.True(ui.HasVisibleButton("Open Scavenged Items"));
            ui.Layout();

            var rollButton = ui.One<Button>(b => b.Name == "RollButton");
            foreach (var name in new[] { "RollCountBox", "ModifierBox", "ManualBox" })
            {
                Assert.True(((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                ui.Layout();
                Assert.Equal(name, Assert.IsAssignableFrom<FrameworkElement>(Keyboard.FocusedElement).Name);
            }

            var header = ui.All<System.Windows.Controls.Primitives.ToggleButton>().Single(t => Expander(ui).IsAncestorOf(t));
            Assert.True(header.Focusable);
            header.Focus();
            ui.Layout();
            Assert.True(((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            ui.Layout();
            Assert.Same(ui.One<Button>(b => b.Name == "CopyCompleteResultButton"), Keyboard.FocusedElement);
            Assert.True(((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            ui.Layout();
            Assert.Equal("Open Scavenged Items", Assert.IsType<Button>(Keyboard.FocusedElement).Content); // the results' own controls

            ui.Click("Open Scavenged Items");
            ui.Layout();
            Assert.Same(rollButton, ui.Focused);

            Assert.Equal("Complete Result", AutomationProperties.GetName(Expander(ui)));
            Assert.Equal("Complete result", AutomationProperties.GetName(Results(ui)));
            Assert.Equal(ExpandCollapseState.Expanded, Toggle(ui).ExpandCollapseState);
        });
    }

    [Fact]
    public void An_entered_result_at_a_Back_step_keeps_the_cursor_in_the_entry_box()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id));
            ui.Window.Activate();
            ui.SelectTable("Scavenging");
            ui.Click("Roll");
            ui.Click("Open Scavenged Items");
            ui.Click("← Back to Scavenging");

            var box = ui.One<TextBox>(t => t.Name == "ManualBox");
            box.Focus();
            box.Text = "3";
            ui.Press(box, Key.Return, until: () => Session(ui).Steps.Count == 1);

            Assert.Single(Session(ui).Steps);               // the new sequence started from the Back step
            Assert.Equal(["Nothing useful"], Shown(ui, "ResultText"));
            Assert.Same(box, ui.Focused);
        });
    }
}
