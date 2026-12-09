using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TableForge.ViewModels;

namespace TableForge.Views;

public partial class ReviewView : UserControl
{
    public ReviewView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        // Focus moving into any control of a row shows where that row came from in the original text.
        GotKeyboardFocus += OnFocused;
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) => NameBox.Focus(); // the table name is the first thing worth checking
    }

    // ---- bold / italic --------------------------------------------------------------------------------------------

    /// <summary>
    /// Ctrl+B, Ctrl+I and Ctrl+Space in a row's result text. Handled here, on the way down, rather than as KeyBindings: they
    /// need the real selection of the text box being typed in, which is a TextBox concern the view model does not have
    /// (Ctrl+J on the Paste screen works the same way). Anywhere else on the screen these keys are left alone.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (Keyboard.FocusedElement is not TextBox { IsReadOnly: false } box || !IsResultTextBox(box)
            || FormattingKey(e.Key) is not { } action) return;
        e.Handled = true;
        ApplyFormatting(action);
    }

    /// <summary>What a Ctrl+key does to the selected result text; null for every other key.</summary>
    public static FormattingAction? FormattingKey(Key key) => key switch
    {
        Key.B => FormattingAction.Bold,
        Key.I => FormattingAction.Italic,
        Key.Space => FormattingAction.Clear,
        _ => null,
    };

    private void OnBoldClick(object sender, RoutedEventArgs e) => ApplyFormatting(FormattingAction.Bold);
    private void OnItalicClick(object sender, RoutedEventArgs e) => ApplyFormatting(FormattingAction.Italic);
    private void OnClearFormattingClick(object sender, RoutedEventArgs e) => ApplyFormatting(FormattingAction.Clear);

    private void OnEditorMenuClick(object sender, RoutedEventArgs e) => OpenEditorMenu((Button)sender);

    private void OnEditorMenuKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down) return;
        OpenEditorMenu((Button)sender);
        e.Handled = true;
    }

    private static void OpenEditorMenu(Button button)
    {
        var menu = button.ContextMenu;
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    private void OnResultSetMenuOpened(object sender, RoutedEventArgs e)
    {
        var delete = DeleteResultSetMenu;
        delete.Items.Clear();
        if (DataContext is not ReviewViewModel { IsReviewEditable: true } vm) return;
        foreach (var set in vm.ResultSets)
        {
            delete.Items.Add(new MenuItem
            {
                Header = set.QualifiedName,
                Command = vm.DeleteResultSetCommand,
                CommandParameter = set,
            });
        }
        delete.IsEnabled = vm.ResultSets.Count > 1;
    }

    private void OnEditorSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Leave room for the name, heading and at least one result row when the paste panel is open.
        PasteRowsScroller.MaxHeight = Math.Max(40, e.NewSize.Height - 90);
    }

    /// <summary>
    /// Formats the selection in the result text box that has keyboard focus. The buttons cannot take focus, so after a click
    /// that is still the box the person was selecting in, with its selection untouched.
    /// </summary>
    public void ApplyFormatting(FormattingAction action)
    {
        if (DataContext is not ReviewViewModel { IsReviewEditable: true } vm) return;
        var box = Keyboard.FocusedElement as TextBox;
        if (!IsResultTextBox(box)) box = null;
        vm.ApplyFormatting(box?.DataContext as EntryRowViewModel, box?.SelectionStart ?? 0, box?.SelectionLength ?? 0, action);
    }

    private static bool IsResultTextBox(object? element) => element is TextBox { Name: "ResultTextBox", DataContext: EntryRowViewModel };

    /// <summary>
    /// Tells the row exactly where the person's edit happened, so formatting next to it lands on the right side of a
    /// boundary (see <see cref="EntryRowViewModel.RefineLastEdit"/>). Only the focused box reports: the same row can also be
    /// shown, hidden, in the other layout, and that copy just receives the new text as a whole.
    /// </summary>
    private void OnResultTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox { IsKeyboardFocused: true, DataContext: EntryRowViewModel row } || e.Changes.Count != 1) return;
        var change = e.Changes.First();
        row.RefineLastEdit(change.Offset, change.RemovedLength, change.AddedLength);
    }

    /// <summary>
    /// The aligned table's headings move with its rows: the heading strip is kept exactly as wide as the rows' viewport (so its
    /// columns get the same width; the rows' vertical scrollbar takes some of theirs) and at the same sideways offset. Only the
    /// rows' own ScrollViewer counts: a result text box's inner one reports here too.
    /// </summary>
    private void OnAlignedRowsScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, AlignedRowsScroller)) return;
        if (e.ViewportWidth > 0) AlignedHeaderScroller.Width = e.ViewportWidth;
        AlignedHeaderScroller.ScrollToHorizontalOffset(e.HorizontalOffset);
    }

    /// <summary>The other way round: Tab into a heading that is scrolled out of view brings the rows along with it.</summary>
    private void OnAlignedHeaderScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, AlignedHeaderScroller) || e.HorizontalChange == 0) return;
        AlignedRowsScroller.ScrollToHorizontalOffset(e.HorizontalOffset);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // A resize sets a local width. Clear it if this view is reused for a draft without source text.
        if (e.NewValue is not ReviewViewModel { HasSourceText: true })
            SourceColumn.ClearValue(ColumnDefinition.WidthProperty);
        if (e.OldValue is INotifyPropertyChanged old) old.PropertyChanged -= OnViewModelChanged;
        if (e.NewValue is INotifyPropertyChanged now) now.PropertyChanged += OnViewModelChanged;
    }

    private void OnFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is ReviewViewModel vm && (e.OriginalSource as FrameworkElement)?.DataContext is EntryRowViewModel row)
            vm.SelectedRow = row;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ReviewViewModel vm) return;

        if (e.PropertyName == nameof(ReviewViewModel.SelectedRow) && vm.SelectedRow is { } row)
            HighlightSourceLines(row.SourceLineStart, row.SourceLineEnd);

        // Applying rows may switch the editor layout and disable the now-empty paste action.
        if (e.PropertyName == nameof(ReviewViewModel.IsAligned)
            && FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) is DependencyObject focused
            && PasteRowsScroller.IsAncestorOf(focused))
            PasteRowsBox.Focus();

        // Opening the paste area puts the cursor in it; closing it (button or Escape) puts focus back where it came from.
        if (e.PropertyName == nameof(ReviewViewModel.IsPasteRowsOpen))
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (!ReferenceEquals(DataContext, vm)) return;
                Control target = !vm.IsPasteRowsOpen ? PasteRowsToggle
                    : vm.NeedsPasteDestination ? PasteDestinationBox : PasteRowsBox;
                target.Focus();
            });
    }

    /// <summary>Selects whole lines (one-based, inclusive) in the read-only original text.</summary>
    private void HighlightSourceLines(int firstLine, int lastLine)
    {
        var first = firstLine - 1;
        var last = lastLine - 1;
        if (first < 0 || last >= SourceBox.LineCount) return;

        var start = SourceBox.GetCharacterIndexFromLineIndex(first);
        var end = SourceBox.GetCharacterIndexFromLineIndex(last) + SourceBox.GetLineLength(last);
        SourceBox.Select(start, Math.Max(0, end - start));
        SourceBox.ScrollToLine(first);
    }
}
