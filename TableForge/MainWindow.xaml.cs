using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TableForge.Domain;
using TableForge.ViewModels;
using TableForge.Views;

namespace TableForge;

public partial class MainWindow : Window
{
    private TableSummary? _highlightBeforeClick;
    private ListBoxItem? _pressedTableItem;
    private RollView? _rollView;

    public MainWindow()
    {
        InitializeComponent();

        // Never open larger than the screen's usable area (the default suits a 1080p display, not a 768-pixel laptop).
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(MinWidth, area.Width - 20));
        Height = Math.Min(Height, Math.Max(MinHeight, area.Height - 20));

        Loaded += (_, _) => FocusStartingPoint();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old) old.CollectionCreated -= OnCollectionCreated;
            if (e.NewValue is MainViewModel now) now.CollectionCreated += OnCollectionCreated;
        };
    }

    /// <summary>Where dddice's WebView2 lives: a dedicated panel above the roll screen, shown only while dddice is chosen.</summary>
    public void AttachDiceView(FrameworkElement view) => DiceHost.Child = view;

    /// <summary>A brand-new user starts in the collection name box; otherwise the search box, ready to find a table.</summary>
    private void FocusStartingPoint()
    {
        if (DataContext is MainViewModel { Collections.Count: 0 }) NewCollectionBox.Focus();
        else TableFilterBox.Focus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && DataContext is MainViewModel vm) e.Cancel = !vm.ConfirmLeaveWorkspace();
    }

    private void ManageCollection_Click(object sender, RoutedEventArgs e) => OpenCollectionMenu();

    private void ManageCollection_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down) return;
        OpenCollectionMenu();
        e.Handled = true;
    }

    private void OpenCollectionMenu()
    {
        var menu = ManageCollectionButton.ContextMenu;
        menu.PlacementTarget = ManageCollectionButton;
        menu.IsOpen = true;
    }

    private void NewCollection_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (vm.Collections.Count > 0) vm.IsNewCollectionEditorOpen = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () => NewCollectionBox.Focus());
    }

    private void NewCollectionBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not MainViewModel vm) return;
        vm.NewCollectionName = "";
        vm.IsNewCollectionEditorOpen = false;
        if (vm.Collections.Count > 0) ManageCollectionButton.Focus();
        e.Handled = true;
    }

    private void TableItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressedTableItem = (ListBoxItem)sender;
        _highlightBeforeClick = (DataContext as MainViewModel)?.HighlightedTable;
    }

    /// <summary>Clicking opens the highlighted table. If the draft stays, put the highlight back where the click found it.</summary>
    private void TableItem_MouseUp(object sender, MouseButtonEventArgs e)
    {
        var pressed = _pressedTableItem;
        _pressedTableItem = null;
        if (DataContext is MainViewModel vm && sender is ListBoxItem item
            && ReferenceEquals(item.DataContext, vm.HighlightedTable) && !vm.TryOpenSelectedTable()
            && ReferenceEquals(pressed, item))
            vm.HighlightedTable = _highlightBeforeClick;
    }

    /// <summary>
    /// The table list fills the left pane down to its Edit/Delete buttons, but never shrinks below 160 px: on a short window the pane
    /// scrolls a little instead. Its place in the pane does not depend on its own height, so this settles at once.
    /// </summary>
    private void OnLeftPaneSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!TablesList.IsVisible) return;
        var top = TablesList.TranslatePoint(new Point(0, 0), LeftContent).Y;
        var room = LeftScroll.ViewportHeight - top - TableActions.ActualHeight - TableActions.Margin.Top;
        TablesList.MaxHeight = Math.Max(160, Math.Floor(room));
    }

    private void OnRollViewLoaded(object sender, RoutedEventArgs e)
    {
        _rollView = (RollView)sender;
        _rollView.PreferredGameplayHeightChanged += OnRecentRollsSpaceChanged;
        OnRecentRollsSpaceChanged(this, EventArgs.Empty);
    }

    private void OnRollViewUnloaded(object sender, RoutedEventArgs e)
    {
        var view = (RollView)sender;
        view.PreferredGameplayHeightChanged -= OnRecentRollsSpaceChanged;
        if (ReferenceEquals(_rollView, view)) _rollView = null;
        OnRecentRollsSpaceChanged(this, EventArgs.Empty);
    }

    private void OnRecentRollsSpaceChanged(object? sender, EventArgs e)
    {
        var height = MainArea.ActualHeight;
        var cap = Math.Min(240, height * 0.4);
        if (_rollView is { } rollView)
        {
            var chrome = Math.Max(0, RecentRollsPanel.ActualHeight - RecentRollsScroller.ActualHeight);
            cap = Math.Min(cap, height - rollView.PreferredGameplayHeight - chrome);
        }
        // Keep the history scrollable even when it only has room for part of a row.
        RecentRollsScroller.MaxHeight = Math.Max(32, Math.Floor(cap));
    }

    /// <summary>
    /// After naming a first collection the natural next step is pasting a table. Paste Table only becomes enabled once WPF
    /// re-evaluates its command (a moment after the collection exists), and a disabled button cannot take focus, so wait for that.
    /// </summary>
    private void OnCollectionCreated(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () => PasteTableButton.Focus());
}
