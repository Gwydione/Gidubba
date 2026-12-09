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
        SizeChanged += (_, _) => UpdateCompleteResultHeight();
        RollControls.SizeChanged += (_, _) => UpdateCompleteResultHeight();
        CompleteResultPanel.SizeChanged += (_, _) => UpdateCompleteResultHeight();
    }

    // ---- Complete Result panel: bounded, so the trail and the Roll controls always keep their room ----------------------

    /// <summary>The panel's body takes at most this share of the Roll screen's height…</summary>
    public const double CompleteResultShare = 0.30;

    /// <summary>…and never more than this, however tall the window.</summary>
    public const double CompleteResultMaxBody = 240;

    /// <summary>About one caption and one result line when space is tight.</summary>
    public const double CompleteResultMinBody = 44;

    /// <summary>Room for the head of the latest outcome or linked step.</summary>
    public const double TrailReserve = 48;

    private const double TrailHeadingReserve = 32;
    // Leave room for the roll heading and several lines of its outcome before giving space to other lists.
    private const double PreferredTrailHeight = 144;

    internal double PreferredGameplayHeight { get; private set; }
    internal event EventHandler? PreferredGameplayHeightChanged;

    /// <summary>
    /// Keyboard scrolling for the Complete Result, without making its body another Tab stop: while its toggle or Copy Complete
    /// Result has focus, Page Up / Page Down scroll the body a page, Home / End go to its start / end. Neither control uses
    /// these keys itself. Nothing happens while the panel is collapsed.
    /// </summary>
    private void OnCompleteResultKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || !CompleteResultScroller.IsVisible) return;
        switch (e.Key)
        {
            case Key.PageDown: CompleteResultScroller.PageDown(); break;
            case Key.PageUp: CompleteResultScroller.PageUp(); break;
            case Key.Home: CompleteResultScroller.ScrollToTop(); break;
            case Key.End: CompleteResultScroller.ScrollToEnd(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// Bounds the body after the pinned controls and Complete Result heading. In tight space, give the body
    /// a readable viewport before giving the trail more than the room it needs for the latest heading.
    /// </summary>
    private void UpdateCompleteResultHeight()
    {
        var available = ActualHeight;
        if (available <= 0) return;
        var header = CompleteResultPanel.Padding.Top + CompleteResultPanel.Padding.Bottom + CompleteResultPanel.BorderThickness.Bottom
            + Math.Max(CompleteResultExpander.ActualHeight - CompleteResultScroller.ActualHeight - CompleteResultScroller.Margin.Top, 30)
            + CompleteResultScroller.Margin.Top;
        var pinned = RollControls.ActualHeight + RollControls.Margin.Top + RollControls.Margin.Bottom;
        var preferredHeight = pinned + PreferredTrailHeight + (CompleteResultPanel.IsVisible
            ? header + (CompleteResultExpander.IsExpanded ? CompleteResultMinBody : 0)
            : 0);
        if (PreferredGameplayHeight != preferredHeight)
        {
            PreferredGameplayHeight = preferredHeight;
            PreferredGameplayHeightChanged?.Invoke(this, EventArgs.Empty);
        }

        var remaining = available - pinned - header;
        var preferred = Math.Min(Math.Min(available * CompleteResultShare, CompleteResultMaxBody), remaining - PreferredTrailHeight);
        var trailMinimum = Math.Clamp(remaining - CompleteResultMinBody, TrailHeadingReserve, TrailReserve);
        var body = Math.Min(Math.Max(CompleteResultMinBody, preferred), remaining - trailMinimum);
        CompleteResultScroller.MaxHeight = Math.Max(0, Math.Floor(body));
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
        CompleteResultScroller.ScrollToTop();
        _focusedStep = (e.NewValue as RollViewModel)?.Current;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => RollButton.Focus());
    }

    /// <summary>A new roll or a followed link changes <see cref="RollViewModel.Results"/>; bring the new content into view.</summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The Complete Result changes before Results, so its newest part is brought into view first, then the trail scrolls.
        if (e.PropertyName == nameof(RollViewModel.CompleteResult))
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => CompleteResultScroller.ScrollToEnd());
        if (e.PropertyName == nameof(RollViewModel.Results))
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ScrollToLatest); // after the new outcome has been laid out
    }

    /// <summary>
    /// Scrolls the newest roll or linked step to the top of the trail. The pinned controls stay in place.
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

        FrameworkElement? stepElement = FindContainer(StepsList, step);
        var anchor = step.Outcomes.Count > 0 && stepElement is not null
            ? FindContainer(stepElement, step.Outcomes[^1]) ?? stepElement
            : stepElement;
        if (anchor is null || TrailScroller.Template.FindName("PART_ScrollContentPresenter", TrailScroller) is not ScrollContentPresenter viewport)
            return;

        // Work in viewport coordinates, then leave the same inset as at the start of the trail.
        var offset = TrailScroller.VerticalOffset + anchor.TranslatePoint(new Point(), viewport).Y - TrailContent.Margin.Top;
        TrailScroller.ScrollToVerticalOffset(Math.Max(0, Math.Floor(offset)));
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
