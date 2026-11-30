using System.ComponentModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;

namespace PaymentRegistry;

public partial class MainWindow
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly FilterColumnOption StatusColumn = new("Статус", invoice => invoice.CurrentStatus.Label);
    private static readonly FilterColumnOption[] Columns =
    [
        StatusColumn,
        new("Дата счета", invoice => invoice.InvoiceDateText),
        new("Дата П.П.", invoice => invoice.PaymentDateText),
        new("Фирма", invoice => invoice.Counterparty),
        new("Сумма", invoice => invoice.Amount?.ToString("0", Russian), IsNumeric: true),
        new("Процент", invoice => invoice.DiscountPercent.ToString("0.##", Russian), IsNumeric: true),
        new("Итого", invoice => invoice.NetAmount?.ToString("0", Russian), IsNumeric: true),
        new("Отдал", invoice => invoice.GivenAmount?.ToString("0.00", Russian), IsNumeric: true),
        new("Дата отдал", invoice => invoice.GivenDateText),
        new("№ счета", invoice => invoice.Reference),
        new("Комментарий", invoice => invoice.Comment),
        new("Файл счёта", invoice => invoice.InvoiceFile?.Name, IsFile: true),
        new("Файл ПП", invoice => invoice.PaymentFile?.Name, IsFile: true)
    ];

    private static readonly ValueOption AllValues = new("Все значения", null);
    private static readonly ValueOption EmptyValue = new("(пусто)", "");
    private static readonly ValueOption FilePresent = new("Есть файл", null, Present: true);
    private readonly Dictionary<FilterColumnOption, string> _searches = [];
    private readonly Dictionary<FilterColumnOption, ValueOption> _values = [];
    private readonly HashSet<Invoice> _editedRows = [];
    private ICollectionView? _view;
    private PropertyGroupDescription? _importGroups;
    private SortDescription? _columnSort;
    private bool _updatingFilters;
    private bool _summaryQueued;
    private string _globalQuery = "";

    private sealed record FilterColumnOption(string Label, Func<Invoice, string?> Read, bool IsFile = false, bool IsNumeric = false)
    {
        public override string ToString() => Label;
    }

    private sealed record ValueOption(string Label, string? Value, bool Present = false)
    {
        public override string ToString() => Label;
    }

    private void FilterColumnChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FilterColumn.SelectedItem is not FilterColumnOption column || _updatingFilters)
            return;

        _updatingFilters = true;
        ColumnSearch.Text = _searches.GetValueOrDefault(column) ?? "";
        UpdateValueOptions(column);
        _updatingFilters = false;
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingFilters || _view is null)
            return;

        if (ReferenceEquals(sender, GlobalSearch))
            _globalQuery = GlobalSearch.Text.Trim();
        else if (FilterColumn.SelectedItem is FilterColumnOption column)
        {
            var query = ColumnSearch.Text.Trim();
            if (query.Length == 0)
                _searches.Remove(column);
            else
                _searches[column] = query;
        }

        RefreshListing();
    }

    private void ExactValueChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingFilters || FilterColumn.SelectedItem is not FilterColumnOption column ||
            ExactValue.SelectedItem is not ValueOption option)
            return;

        if (option == AllValues)
            _values.Remove(column);
        else
            _values[column] = option;

        RefreshListing();
    }

    private void ClearFilters(object sender, RoutedEventArgs e)
    {
        _updatingFilters = true;
        _globalQuery = GlobalSearch.Text = ColumnSearch.Text = "";
        _searches.Clear();
        _values.Clear();
        ImportFrom.SelectedDate = null;
        ImportTo.SelectedDate = null;
        SingleDay.IsChecked = false;
        ImportTo.IsEnabled = true;
        _updatingFilters = false;
        RefreshListing();
    }

    private void RefreshListing()
    {
        if (_view is IEditableCollectionView { IsEditingItem: true })
            return;

        _editedRows.Clear();
        _view?.Refresh();
        UpdateListingSummary();
    }

    private void UpdateListingSummary()
    {
        UpdateFilterValues();

        var active = Columns.SelectMany(column =>
        {
            var labels = new List<string>();
            if (_searches.TryGetValue(column, out var query))
                labels.Add($"{column.Label} содержит «{query}»");
            if (_values.TryGetValue(column, out var value))
                labels.Add($"{column.Label} = {value.Label}");
            return labels;
        });
        ActiveFilters.Text = string.Join("   ·   ", active);
        ActiveFilters.Visibility = ActiveFilters.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateSummary();
    }

    private void UpdateFilterValues()
    {
        _updatingFilters = true;
        if (FilterColumn.SelectedItem is FilterColumnOption column)
            UpdateValueOptions(column);
        _updatingFilters = false;
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_summaryQueued)
            return;

        _summaryQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _summaryQueued = false;
            UpdateSummary();
        }, DispatcherPriority.Background);
    }

    private void UpdateValueOptions(FilterColumnOption column)
    {
        var isFile = column.IsFile;
        var options = new List<ValueOption> { AllValues, isFile ? new("Нет файла", "") : EmptyValue };
        if (isFile)
            options.Add(FilePresent);

        var values = column == StatusColumn ? Invoice.StatusChoices.Select(choice => choice.Label).ToArray() :
            _data.Invoices.Select(column.Read).OfType<string>()
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase).ToArray();
        options.AddRange(values.Select(value => new ValueOption(value, value)));

        var selected = _values.GetValueOrDefault(column) ?? AllValues;
        if (!options.Contains(selected))
            options.Add(selected);

        ExactValue.ItemsSource = options;
        ExactValue.SelectedItem = selected;
    }

    private bool Matches(Invoice invoice) =>
        MatchesImportDate(invoice) &&
        (_globalQuery.Length == 0 || Columns.Any(column => !column.IsFile && Contains(invoice, column, _globalQuery))) &&
        _searches.All(pair => Contains(invoice, pair.Key, pair.Value)) &&
        _values.All(pair =>
        {
            var actual = pair.Key.Read(invoice);
            return pair.Value.Present ? !string.IsNullOrWhiteSpace(actual) :
                string.Equals(string.IsNullOrWhiteSpace(actual) ? "" : actual, pair.Value.Value,
                    StringComparison.CurrentCultureIgnoreCase);
        });

    private static bool Contains(Invoice invoice, FilterColumnOption column, string query)
    {
        var value = column.Read(invoice) ?? "";
        if (column.IsNumeric)
            return value.Contains(query.Replace(".", ",").Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", ""),
                StringComparison.Ordinal);

        if (column == StatusColumn && query.Equals("оплачено", StringComparison.OrdinalIgnoreCase))
            return invoice.StatusCode == "paid";

        return value.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool MatchesImportDate(Invoice invoice)
    {
        var start = ImportFrom.SelectedDate;
        var end = SingleDay.IsChecked == true ? start : ImportTo.SelectedDate;
        return (start is null && end is null) ||
               (invoice.ImportDay is { } day && (start is null || day >= start) && (end is null || day <= end));
    }

    private void ImportFilterChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingFilters || _view is null)
            return;

        ImportTo.IsEnabled = SingleDay.IsChecked != true;
        RefreshListing();
    }

    private void ImportOrderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_view is not null && CommitEdits())
            ApplySortOrder();
    }

    private void SortColumnButton(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not DependencyObject target ||
            FindAncestor<DataGridColumnHeader>(target)?.Column is not { } sortColumn ||
            string.IsNullOrEmpty(sortColumn.SortMemberPath) || !CommitEdits() || !SavePending())
            return;

        _columnSort = sortColumn.SortDirection switch
        {
            ListSortDirection.Ascending => new SortDescription(sortColumn.SortMemberPath, ListSortDirection.Descending),
            ListSortDirection.Descending => null,
            _ => new SortDescription(sortColumn.SortMemberPath, ListSortDirection.Ascending)
        };
        UpdateSortIndicators();
        ApplySortOrder();
    }

    private void UpdateSortIndicators()
    {
        foreach (var column in RegisterGrid.Columns)
            column.SortDirection = _columnSort is { } sort && column.SortMemberPath == sort.PropertyName
                ? sort.Direction : null;
    }

    private void ApplySortOrder()
    {
        if (_view is null || _importGroups is null)
            return;

        var newestFirst = ImportOrder.SelectedIndex == 1;
        using (_view.DeferRefresh())
        {
            var groups = _view.GroupDescriptions!;
            _view.SortDescriptions.Clear();
            if (_columnSort is { } sort)
            {
                groups.Remove(_importGroups);
                _view.SortDescriptions.Add(sort);
            }
            else
            {
                _importGroups.CustomSort = new ImportGroupComparer(newestFirst);
                if (!groups.Contains(_importGroups))
                    groups.Add(_importGroups);
            }
            _view.SortDescriptions.Add(new SortDescription(nameof(Invoice.ImportedAt),
                newestFirst ? ListSortDirection.Descending : ListSortDirection.Ascending));
            _view.SortDescriptions.Add(new SortDescription(nameof(Invoice.RegistryOrder), ListSortDirection.Ascending));
        }
    }

    private sealed class ImportGroupComparer(bool newestFirst) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y)
        {
            var left = (x as CollectionViewGroup)?.Name as DateTime?;
            var right = (y as CollectionViewGroup)?.Name as DateTime?;
            if (!left.HasValue || !right.HasValue)
                return left.HasValue == right.HasValue ? 0 : left.HasValue ? -1 : 1;

            return newestFirst ? right.Value.CompareTo(left.Value) : left.Value.CompareTo(right.Value);
        }
    }
}
