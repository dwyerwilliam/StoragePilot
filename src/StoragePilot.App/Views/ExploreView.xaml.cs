using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using StoragePilot.App.ViewModels;

namespace StoragePilot.App.Views;

/// <summary>Explore page. View glue only: keyboard shortcuts, header clicks and scrolling. Logic is in ExploreViewModel.</summary>
public partial class ExploreView : UserControl
{
    private ExploreViewModel? _vm;

    public ExploreView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += OnLoaded;
    }

    /// <summary>The page is created each time it is shown, after the selection may already have changed
    /// (for example by "Show in Explore"). Scroll the selected row into view once the list exists.</summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (TreeList.SelectedItem is { } row)
        {
            TreeList.ScrollIntoView(row);
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.Tree.RowRevealed -= OnRowRevealed;
        }

        _vm = e.NewValue as ExploreViewModel;
        if (_vm is not null)
        {
            _vm.Tree.RowRevealed += OnRowRevealed;
        }
    }

    private void OnRowRevealed(object? sender, TreeRowViewModel row)
    {
        TreeList.ScrollIntoView(row);
    }

    private void OnTreeHeaderClick(object sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not GridViewColumnHeader { Tag: string tag })
        {
            return;
        }

        if (Enum.TryParse(tag, out TreeSortColumn column))
        {
            _vm.Tree.SortBy(column);
        }
    }

    /// <summary>Right expands, Left collapses or moves to the parent, Enter zooms into a folder (§18.6).</summary>
    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is null || TreeList.SelectedItem is not TreeRowViewModel row)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Right:
                _vm.Tree.Expand(row);
                e.Handled = true;
                break;

            case Key.Left:
                if (row.IsExpanded)
                {
                    _vm.Tree.Collapse(row);
                }
                else if (_vm.Tree.ParentOf(row) is { } parent)
                {
                    _vm.SelectedRow = parent;
                }

                e.Handled = true;
                break;

            case Key.Enter:
                if (row.Node.IsDirectory && row.Icon != TreeRowIcon.Aggregate)
                {
                    _vm.ZoomCommand.Execute(row.Node.Directory);
                }

                e.Handled = true;
                break;
        }
    }

    /// <summary>F6 cycles the tree, the file types and the treemap. Ctrl+F focuses the search box (§18.8).</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F6)
        {
            FocusNextPane();
            e.Handled = true;
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && LegendButton.IsChecked == true)
        {
            // Esc closes the legend popup first (§18.8 Phase 10 pass).
            LegendButton.IsChecked = false;
            e.Handled = true;
        }
    }

    private void FocusNextPane()
    {
        UIElement[] panes = { TreeList, ExtensionList, Treemap };
        int current = Array.FindIndex(panes, pane => pane.IsKeyboardFocusWithin);
        panes[(current + 1) % panes.Length].Focus();
    }

    /// <summary>Clicking the file type that is already selected clears the treemap highlight.</summary>
    private void OnExtensionPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        if (ItemsControl.ContainerFromElement(ExtensionList, source) is ListViewItem { DataContext: ExtensionListViewModel.ExtensionRow row }
            && ReferenceEquals(row, _vm.Extensions.SelectedRow))
        {
            _vm.ToggleExtensionHighlight(row);
            e.Handled = true;
        }
    }
}
