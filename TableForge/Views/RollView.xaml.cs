using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TableForge.ViewModels;

namespace TableForge.Views;

public partial class RollView : UserControl
{
    public RollView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        RollControls.SizeChanged += (_, _) => UpdatePreferredGameplayHeight();
        CompleteResultPanel.SizeChanged += (_, _) => UpdatePreferredGameplayHeight();
    }

    // ---- Keyboard scrolling from the pinned Complete Result header ------------------------------------------------------

    /// <summary>
    /// With the header's toggle or Copy Complete Result focused, Page Up, Page Down, Home and End scroll the one scrolling area
    /// below (the results, then the entries), as they would if it had the focus. Other keys keep their usual meaning.
    /// </summary>
    private void OnCompleteResultKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.PageDown: TrailScroller.PageDown(); break;
            case Key.PageUp: TrailScroller.PageUp(); break;
            case Key.Home: TrailScroller.ScrollToTop(); break;
            case Key.End: TrailScroller.ScrollToEnd(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---- Room for the results: what Recent Rolls leaves to the Roll screen (see MainWindow) ------------------------------

    /// <summary>Room the results keep below the pinned controls and the Complete Result header before Recent Rolls may take more:
    /// a step heading and a few lines of its outcome.</summary>
    private const double PreferredResultsHeight = 144;

    internal double PreferredGameplayHeight { get; private set; }
    internal event EventHandler? PreferredGameplayHeightChanged;

    /// <summary>The height this screen would like before Recent Rolls is given more: the pinned controls, the Complete Result
    /// header and <see cref="PreferredResultsHeight"/>. It depends only on the pinned parts, never on the space available.</summary>
    private void UpdatePreferredGameplayHeight()
    {
        var preferred = RollControls.ActualHeight + RollControls.Margin.Top + RollControls.Margin.Bottom
            + CompleteResultPanel.ActualHeight + PreferredResultsHeight;
        if (PreferredGameplayHeight == preferred) return;
        PreferredGameplayHeight = preferred;
        PreferredGameplayHeightChanged?.Invoke(this, EventArgs.Empty);
    }

    private RollStepViewModel? _focusedStep;

    // ---- Modifier box: arriving at it selects its whole value, so typing replaces the "0" instead of joining it ("+20") ----

    /// <summary>Tab, Shift+Tab or any other way in selects the whole value.</summary>
    private void OnModifierGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ModifierBox.SelectAll();

    /// <summary>
    /// The aligned table's own scroll area only scrolls sideways, but a ScrollViewer takes every mouse-wheel turn over it: pass
    /// the turn on to the page, so the wheel scrolls the Roll screen wherever the pointer is.
    /// </summary>
    private void OnAlignedMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true;
        TrailScroller.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = sender });
    }

    /// <summary>
    /// The first click into the box only focuses it (selecting the whole value), instead of also placing the caret beside the
    /// "0". Once it has focus, clicks place the caret as usual so the value can be edited.
    /// </summary>
    private void OnModifierPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ModifierBox.IsKeyboardFocusWithin) return;
        ModifierBox.Focus();
        e.Handled = true;
    }

    /// <summary>The view model reset the value (a roll used it up) while the box still has focus: select it, ready to be typed over.</summary>
    private void OnModifierTargetUpdated(object? sender, DataTransferEventArgs e)
    {
        if (ModifierBox.IsKeyboardFocused) ModifierBox.SelectAll();
    }

    /// <summary>Export… opens its menu under the button, by mouse or keyboard alike.</summary>
    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        ExportMenu.PlacementTarget = ExportButton;
        ExportMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        ExportMenu.IsOpen = true;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged old) old.PropertyChanged -= OnViewModelChanged;
        if (e.NewValue is INotifyPropertyChanged now) now.PropertyChanged += OnViewModelChanged;

        // This view is reused when another table is opened, so start that table at its top, ready to roll.
        TrailScroller.ScrollToTop();
        _focusedStep = (e.NewValue as RollViewModel)?.Current;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => RollButton.Focus());
    }

    /// <summary>A new roll or a followed link changes <see cref="RollViewModel.Results"/>; bring the new content into view.</summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RollViewModel.Results))
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ScrollToLatest); // after the new outcome has been laid out
    }

    /// <summary>
    /// Brings the current outcome into view, scrolling only as much as it takes: the whole sequence when it fits, otherwise the
    /// current step (its heading and its latest action). Nothing moves when it is already in view, so a person reading or
    /// scrolling the entries is not pulled about; a step taller than the view shows from its start, heading first.
    /// </summary>
    private void ScrollToLatest()
    {
        if (DataContext is not RollViewModel vm || vm.Steps.Count == 0) return;
        UpdateLayout();

        // After following a link, focus goes to Roll for the new table. After an ordinary roll it stays where it was,
        // so someone typing several manual rolls in a row keeps their cursor in the box.
        var step = vm.Current;
        if (!ReferenceEquals(step, _focusedStep))
        {
            _focusedStep = step;
            RollButton.Focus();
        }

        if (!StepsList.IsVisible || FindContainer(StepsList, step) is not { } current
            || TrailScroller.Template.FindName("PART_ScrollContentPresenter", TrailScroller) is not ScrollContentPresenter viewport)
            return;

        var height = TrailScroller.ViewportHeight;
        var inset = TrailContent.Margin.Top;
        FrameworkElement target = StepsList.ActualHeight + inset <= height ? StepsList : current;
        var top = target.TranslatePoint(new Point(), viewport).Y;
        var bottom = top + target.ActualHeight;
        if (top >= 0 && bottom <= height) return;

        // Above the view, or too tall for it: show its start. Below: just enough to show its end, never past its start.
        var delta = top < 0 || bottom - top + inset > height ? top - inset : bottom - height;
        TrailScroller.ScrollToVerticalOffset(Math.Max(0, Math.Ceiling(TrailScroller.VerticalOffset + delta)));
    }

    /// <summary>Finds the generated container (the element wrapping one item) below <paramref name="root"/>.</summary>
    private static FrameworkElement? FindContainer(DependencyObject root, object item)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ContentPresenter presenter && ReferenceEquals(presenter.Content, item)) return presenter;
            if (FindContainer(child, item) is { } found) return found;
        }
        return null;
    }
}
