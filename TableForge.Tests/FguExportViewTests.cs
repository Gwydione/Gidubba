using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using TableForge.Domain;
using TableForge.Export.Fgu;
using TableForge.ViewModels;
using System.IO;

namespace TableForge.Tests;

/// <summary>Export to Fantasy Grounds Unity through the collection menu and the review window.</summary>
[Collection("UI")]
public class FguExportViewTests
{
    private static bool? ShowAndPress(FguExportReviewViewModel review, string buttonName, Action<FguExportReviewWindow>? look = null)
    {
        var window = new FguExportReviewWindow
        {
            DataContext = review,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
        };
        window.ContentRendered += (_, _) =>
        {
            look?.Invoke(window);
            var button = ViewTests.FindAll<Button>(window).Single(b => b.Name == buttonName);
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        };
        return window.ShowDialog();
    }

    private static FguExportReviewViewModel Review(FguExportSettings settings, string? extraDice = null)
    {
        var tables = new List<FguSourceTable>
        {
            new(1, FguExportTests.Strangers()),
            new(2, new RollableTable { Name = "Gappy", Dice = DiceExpression.Parse("d10"), ResultSets = [new ResultSet { Entries = [FguExportTests.E(1, 4, "Low [x]"), FguExportTests.E(6, 10, "High")] }] }),
            new(3, new RollableTable { Name = "Broken", Dice = DiceExpression.Parse("d6"), ResultSets = [new ResultSet { Entries = [FguExportTests.E(1, 4, "A"), FguExportTests.E(3, 6, "B")] }] }),
        };
        if (extraDice is not null)
            tables.Add(new(4, new RollableTable { Name = "Omens", Dice = DiceExpression.Parse(extraDice),
                ResultSets = [new ResultSet { Entries = [FguExportTests.E(extraDice == "d66" ? 11 : 1, 66, "A sign")] }] }));
        return new FguExportReviewViewModel("Tales", s => FguExporter.Export(new FguExportRequest("Tales", tables, s)), settings, _ => { });
    }

    [Fact]
    public void The_collection_menu_opens_the_FGU_review_when_export_is_available()
    {
        Sta.Run(() =>
        {
            var reviews = new List<FguExportReviewViewModel>();
            using var ui = new UiHarness(1, (db, c) => Fixtures.SeedScavenging(db, c.Id),
                reviewFguExport: review => { reviews.Add(review); return false; },
                fguSettings: new FguExportSettingsStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
            ui.ChooseCollectionAction("Export to Fantasy Grounds Unity…");
            Assert.Single(reviews);
        });
    }

    [Fact]
    public void The_review_shows_settings_module_warnings_and_the_tables_each_change_affects_then_answers_Save_or_Cancel()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1);   // listens for binding errors
            var review = Review(FguExportTests.Settings);
            var saved = ShowAndPress(review, "SaveModuleButton", window =>
            {
                var texts = ViewTests.FindAll<TextBlock>(window).Where(t => t.IsVisible).ToList();
                Assert.False(ViewTests.FindAll<CheckBox>(window).Single(b => b.Name == "VisibleD66AcknowledgmentBox").IsVisible);
                Assert.Contains(texts, t => t.Name == "FguSummary" && t.Text == "2 tables will be exported (1 with Unique rows). 1 table will be refused.");
                Assert.Contains(texts, t => t.Text == "⚠ " + FguExporter.ExtensionWarning);
                Assert.Contains(texts, t => t.Text == "⚠ " + FguExporter.LibraryWarning);
                Assert.Contains(texts, t => t.Text.StartsWith("⚠ Refused: Broken:"));
                Assert.Equal("Test Module", ViewTests.FindAll<TextBox>(window).Single(b => b.Name == "ModuleNameBox").Text);

                var filter = ViewTests.FindAll<ComboBox>(window).Single(b => b.Name == "FguFilter");
                Assert.Contains(filter.Items.Cast<FguTopicFilter>(), f => f.Topic == FguTopic.Gap && f.Count == 1);
                filter.SelectedItem = filter.Items.Cast<FguTopicFilter>().Single(f => f.Topic == FguTopic.Brackets);
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () => { });
                var list = ViewTests.FindAll<ListBox>(window).Single(b => b.Name == "FguTables");
                Assert.Equal(["Gappy"], list.Items.Cast<FguTableReport>().Select(t => t.SourceName));
                Assert.Contains(review.SelectedTableDetails, d => d.Contains("[brackets]"));
                Assert.Equal("Cancel", ViewTests.FindAll<Button>(window).Single(b => b.Name == "FguCancelButton").Content);
            });
            Assert.True(saved);
            Assert.False(ShowAndPress(review, "FguCancelButton"));
        });
    }

    [Fact]
    public void A_remembered_visible_d66_export_requires_a_fresh_acknowledgment_in_each_review()
    {
        Sta.Run(() =>
        {
            var remembered = FguExportTests.Settings with { VisibleD66 = true };
            var review = Review(remembered, "d66");
            Assert.True(ShowAndPress(review, "SaveModuleButton", window =>
            {
                var save = ViewTests.FindAll<Button>(window).Single(b => b.Name == "SaveModuleButton");
                var acknowledgment = ViewTests.FindAll<CheckBox>(window).Single(b => b.Name == "VisibleD66AcknowledgmentBox");
                Assert.True(review.VisibleD66);
                Assert.True(acknowledgment.IsVisible);
                Assert.False(save.IsEnabled);
                Assert.True(save.IsDefault);
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(window.IsVisible); // Even a direct invocation of the shared mouse/Enter handler is blocked.
                acknowledgment.IsChecked = true;
                Assert.True(save.IsEnabled);
                review.ModuleName = "Revised Module";
                Assert.False(acknowledgment.IsChecked);
                Assert.False(save.IsEnabled);
                acknowledgment.IsChecked = true;
                Assert.True(save.IsEnabled);
            }));

            var next = Review(review.Settings, "d66");
            Assert.True(next.VisibleD66);
            Assert.False(next.CanConfirmSave);
            next.VisibleD66 = false;
            Assert.False(next.RequiresVisibleD66Acknowledgment);
            Assert.True(next.CanConfirmSave);
            Assert.Contains(next.Result.Tables, t => t.Dice == "d36");
            next.VisibleD66 = true;
            Assert.False(next.CanConfirmSave);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1d66")]
    public void A_remembered_visible_d66_preference_needs_no_acknowledgment_without_any_visible_d66_table(string? dice)
    {
        var review = Review(FguExportTests.Settings with { VisibleD66 = true }, dice);
        Assert.False(review.RequiresVisibleD66Acknowledgment);
        Assert.True(review.CanConfirmSave);
    }

    [Fact]
    public void With_an_unusable_module_name_the_review_offers_only_Close()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1);
            var review = Review(FguExportTests.Settings with { ModuleName = "A@B" });
            Assert.False(ShowAndPress(review, "FguCancelButton", window =>
            {
                Assert.False(ViewTests.FindAll<Button>(window).Single(b => b.Name == "SaveModuleButton").IsVisible);
                Assert.Equal("Close", ViewTests.FindAll<Button>(window).Single(b => b.Name == "FguCancelButton").Content);
                Assert.Contains(ViewTests.FindAll<TextBlock>(window).Where(t => t.IsVisible), t => t.Text.StartsWith("✖ The module name can't contain \"@\""));
            }));
        });
    }
}
