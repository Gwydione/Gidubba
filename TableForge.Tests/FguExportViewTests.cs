using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using TableForge.Domain;
using TableForge.Export.Fgu;
using TableForge.ViewModels;

namespace TableForge.Tests;

/// <summary>Export to Fantasy Grounds Unity through the real windows: the main window's button and the review window.</summary>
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

    private static FguExportReviewViewModel Review(FguExportSettings settings)
    {
        var tables = new List<FguSourceTable>
        {
            new(1, FguExportTests.Strangers()),
            new(2, new RollableTable { Name = "Gappy", Dice = DiceExpression.Parse("d10"), ResultSets = [new ResultSet { Entries = [FguExportTests.E(1, 4, "Low [x]"), FguExportTests.E(6, 10, "High")] }] }),
            new(3, new RollableTable { Name = "Broken", Dice = DiceExpression.Parse("d6"), ResultSets = [new ResultSet { Entries = [FguExportTests.E(1, 4, "A"), FguExportTests.E(3, 6, "B")] }] }),
        };
        return new FguExportReviewViewModel("Tales", s => FguExporter.Export(new FguExportRequest("Tales", tables, s)), settings, _ => { });
    }

    [Fact]
    public void The_main_window_has_the_button_under_the_PUM_button()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1);
            var button = ui.One<Button>(b => b.Name == "ExportFguButton");
            Assert.Equal("Export to Fantasy Grounds Unity…", button.Content);
            var pum = ui.One<Button>(b => b.Name == "ExportPumButton");
            Assert.True(pum.TranslatePoint(new Point(), ui.Window).Y < button.TranslatePoint(new Point(), ui.Window).Y);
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
