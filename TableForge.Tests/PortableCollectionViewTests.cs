using System.IO;
using System.Windows;
using System.Windows.Controls;
using TableForge.Domain;
using static TableForge.Tests.PortableFixtures;

namespace TableForge.Tests;

/// <summary>Export, Import and Delete Collection through the real window.</summary>
[Collection("UI")]
public class PortableCollectionViewTests
{
    [Fact]
    public void Export_import_and_delete_a_collection_through_the_real_window()
    {
        Sta.Run(() =>
        {
            using var file = new TempFile();
            var allowDelete = false;
            var confirmations = new List<(string Message, string Title)>();
            using var ui = new UiHarness(6, (db, c) => Fixtures.SeedScavenging(db, c.Id), confirm: (message, title) =>
            {
                confirmations.Add((message, title));
                return allowDelete;
            });

            ui.SavePath = file.Path;
            ui.ChooseCollectionAction("Export collection…");
            Assert.Equal("Dungeon.tfcollection", ui.SuggestedFileNames[^1]);
            Assert.Equal("Export Collection", ui.SaveTitles[^1]);
            Assert.True(File.Exists(file.Path));

            ui.ImportPath = file.Path;
            ui.ChooseCollectionAction("Import collection…");
            Assert.Equal("Dungeon (2)", ui.Main.SelectedCollection!.Name);
            Assert.Equal("Dungeon (2)", ((Collection)ui.One<ComboBox>(b => b.Name == "CollectionBox").SelectedItem).Name);
            Assert.Equal(["Scavenged Items", "Scavenging"], ui.Main.Tables.Select(t => t.Name).ToArray());

            // The imported link works: it follows to the imported copy of its destination, not the original.
            ui.SelectTable("Scavenging");
            ui.Click("Roll");
            Assert.Contains(ui.Texts(), t => t.Text == "1x Scavenged Item" && t.Name == "ResultText");
            ui.Click("Open Scavenged Items");
            var followed = ((ViewModels.RollViewModel)ui.Main.Current!).Steps[^1].Table;
            Assert.Equal("Scavenged Items", followed.Name);
            Assert.Equal(ui.Main.SelectedCollection!.Id, followed.CollectionId);

            ui.ChooseCollectionAction("Delete collection…");
            var confirmation = Assert.Single(confirmations);
            Assert.Equal("Delete Collection", confirmation.Title);
            Assert.Contains("Dungeon (2)", confirmation.Message);
            Assert.Contains("cannot be undone", confirmation.Message);
            Assert.Equal("Dungeon (2)", ui.Main.SelectedCollection!.Name);
            Assert.Equal(2, ui.Main.Tables.Count);
            allowDelete = true;
            ui.ChooseCollectionAction("Delete collection…");
            Assert.Equal(["Dungeon"], ui.Main.Collections.Select(c => c.Name).ToArray());
            Assert.Equal("Dungeon", ui.Main.SelectedCollection!.Name);
            Assert.Null(ui.Main.Current);
        });
    }

    [Fact]
    public void A_new_installation_can_import_but_has_nothing_to_export_or_delete()
    {
        Sta.Run(() =>
        {
            using var ui = new UiHarness(1);
            var menu = ui.OpenCollectionMenu();
            Assert.Equal(["New collection…", "Import collection…", "|", "Export collection…", "Export to PUM Companion…",
                "Export to Fantasy Grounds Unity…", "|", "Delete collection…"],
                menu.Items.Cast<object>().Select(i => i is MenuItem item ? (string)item.Header : "|"));
            var actions = menu.Items.OfType<MenuItem>().ToArray();
            Assert.All(actions.Take(2), action => Assert.True(action.IsEnabled));
            Assert.All(actions.Skip(2), action => Assert.False(action.IsEnabled));
            Assert.All(actions, action =>
            {
                Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(action.ToolTip)));
                Assert.True(ToolTipService.GetShowOnDisabled(action));
            });
            var fguTooltip = Assert.IsType<string>(actions[4].ToolTip);
            Assert.Contains("read-only tables", fguTooltip);
            Assert.DoesNotContain("beta", fguTooltip);
        });
    }

    [Fact]
    public void First_import_hides_the_new_collection_editor_and_deleting_the_last_collection_restores_it()
    {
        Sta.Run(() =>
        {
            using var file = new TempFile();
            using var source = new TempDatabase();
            using var db = source.Open();
            var collection = db.CreateCollection("Imported");
            Fixtures.SeedScavenging(db, collection.Id);
            File.WriteAllBytes(file.Path, ExportBytes(db, collection));

            using var ui = new UiHarness(1);
            var name = ui.One<TextBox>(t => t.Name == "NewCollectionBox");
            var hint = ui.One<TextBlock>(t => t.Name == "NewCollectionHint");
            Assert.True(name.IsVisible);
            Assert.True(hint.IsVisible);
            ui.ChooseCollectionAction("Import collection…");
            Assert.True(name.IsVisible); // canceling the picker leaves first-run creation available

            ui.ImportPath = file.Path;
            ui.ChooseCollectionAction("Import collection…");
            Assert.Equal("Imported", ui.Main.SelectedCollection!.Name);
            Assert.False(name.IsVisible);

            ui.ChooseCollectionAction("New collection…");
            Assert.True(name.IsVisible);
            ui.ChooseCollectionAction("Delete collection…");
            Assert.Empty(ui.Main.Collections);
            Assert.True(name.IsVisible);
            Assert.True(hint.IsVisible);

            ui.ChooseCollectionAction("Import collection…");
            Assert.False(name.IsVisible); // also clears the explicit open state from before deletion
        });
    }
}
