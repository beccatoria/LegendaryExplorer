using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using LegendaryExplorer.Misc;
using LegendaryExplorer.SharedUI.Bases;
using LegendaryExplorerCore.Misc;

namespace LegendaryExplorer.Dialogs;

public class CheckedListItem
{
    public string DisplayName { get; set; }
    public bool IsSelected { get; set; }
    public object Tag { get; set; }
}

public record CheckedListFilter(string DisplayName, Predicate<CheckedListItem> Matches);

public class CheckedListOption : NotifyPropertyChangedBase
{
    public string DisplayName { get; init; }
    public bool HasBooleanValue { get; init; }
    public bool[] BooleanValues { get; } = [true, false];
    public Visibility BooleanValueVisibility => HasBooleanValue ? Visibility.Visible : Visibility.Collapsed;

    private bool booleanValue = true;
    public bool BooleanValue
    {
        get => booleanValue;
        set => SetProperty(ref booleanValue, value);
    }

    public bool HasIntegerValue { get; init; }
    public int MinimumIntegerValue { get; init; }
    public Visibility IntegerValueVisibility => HasIntegerValue ? Visibility.Visible : Visibility.Collapsed;
    public bool IsValid => !IsChecked || !HasIntegerValue || IntegerValue >= MinimumIntegerValue;

    private int? integerValue;
    public int? IntegerValue
    {
        get => integerValue;
        set => SetProperty(ref integerValue, value);
    }

    private bool isChecked = true;
    public bool IsChecked
    {
        get => isChecked;
        set => SetProperty(ref isChecked, value);
    }
}

public partial class CheckedListDialog : TrackingNotifyPropertyChangedWindowBase
{
    public ObservableCollectionExtended<CheckedListItem> Items { get; } = [];
    public ICollectionView ItemsView { get; }
    public List<CheckedListFilter> Filters { get; }
    public Visibility FilterVisibility => Filters.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public List<CheckedListOption> Options { get; }
    public Visibility OptionsVisibility => Options.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public bool CanAccept => (Options.Count == 0 || Options.Any(option => option.IsChecked)) && Options.All(option => option.IsValid);

    private CheckedListFilter selectedFilter;
    public CheckedListFilter SelectedFilter
    {
        get => selectedFilter;
        set
        {
            if (SetProperty(ref selectedFilter, value) && CheckList is not null)
            {
                CheckList.ItemsSource = null;
                foreach (var item in Items)
                {
                    item.IsSelected = MatchesFilter(item);
                }
                ItemsView.Refresh();
                CheckList.ItemsSource = ItemsView;
            }
        }
    }

    public Action<CheckedListItem> DoubleClickItemHandler { get; set; }
    public bool IsAccepted { get; private set; }

    private string topText;
    public string TopText
    {
        get => topText;
        set => SetProperty(ref topText, value);
    }

    private string primaryButtonText = "OK";
    public string PrimaryButtonText
    {
        get => primaryButtonText;
        set => SetProperty(ref primaryButtonText, value);
    }

    public CheckedListDialog(IEnumerable<CheckedListItem> items, string title, string message, Window owner, string primaryButtonText = "OK",
        IEnumerable<CheckedListFilter> filters = null, IEnumerable<CheckedListOption> options = null)
        : base("Checked List Dialog", false)
    {
        TopText = message;
        PrimaryButtonText = primaryButtonText;
        Items.AddRange(items);
        Filters = filters?.ToList() ?? [];
        Options = options?.ToList() ?? [];
        foreach (var option in Options)
        {
            option.PropertyChanged += Option_PropertyChanged;
        }
        Closed += (_, _) =>
        {
            foreach (var option in Options)
            {
                option.PropertyChanged -= Option_PropertyChanged;
            }
        };
        selectedFilter = Filters.FirstOrDefault();
        ItemsView = new ListCollectionView(Items) { Filter = item => MatchesFilter((CheckedListItem)item) };
        foreach (var item in Items.Where(item => !MatchesFilter(item)))
        {
            item.IsSelected = false;
        }
        DataContext = this;
        InitializeComponent();
        Title = title;
        Owner = owner;
    }

    private bool MatchesFilter(CheckedListItem item) => SelectedFilter?.Matches(item) ?? true;

    public List<CheckedListItem> GetSelectedItems() => ItemsView.Cast<CheckedListItem>().Where(i => i.IsSelected).ToList();

    private void OK_Click(object sender, RoutedEventArgs e)
    {
        if (CanAccept)
        {
            CloseWithResult(true);
        }
    }

    private void Option_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CheckedListOption.IsChecked) or nameof(CheckedListOption.IntegerValue))
        {
            OnPropertyChanged(nameof(CanAccept));
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CloseWithResult(false);
    }

    private void CloseWithResult(bool accepted)
    {
        IsAccepted = accepted;
        try
        {
            DialogResult = accepted;
        }
        catch (InvalidOperationException)
        {
            // Non-modal usage does not allow setting DialogResult.
        }
        Close();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        SetVisibleItemsSelected(true);
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        SetVisibleItemsSelected(false);
    }

    internal void SetVisibleItemsSelected(bool selected)
    {
        CheckList.ItemsSource = null;
        var visibleItems = ItemsView.Cast<CheckedListItem>().ToHashSet();
        foreach (var item in Items)
        {
            item.IsSelected = selected && visibleItems.Contains(item);
        }
        CheckList.ItemsSource = ItemsView;
    }

    private void CheckList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        InvokeListItemAction(e.OriginalSource);
    }

    private void CheckList_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        InvokeListItemAction(e.OriginalSource);
    }

    private void InvokeListItemAction(object originalSource)
    {
        if (DoubleClickItemHandler is null)
        {
            return;
        }

        var dataContext = (originalSource as FrameworkElement)?.DataContext;
        if (dataContext is CheckedListItem listItem)
        {
            DoubleClickItemHandler.Invoke(listItem);
        }
    }
}
