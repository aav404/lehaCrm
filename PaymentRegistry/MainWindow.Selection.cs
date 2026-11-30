using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PaymentRegistry;

public partial class MainWindow
{
    private bool _selectingColumn;

    private void KeepEditedRow(object sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is Invoice invoice)
            _editedRows.Add(invoice);
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        for (; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is T ancestor)
                return ancestor;
        }
        return null;
    }

    private void SelectColumn(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (!CommitEdits() || !SavePending())
            return;

        var visible = RegisterGrid.Items.OfType<Invoice>().ToArray();
        if (visible.Length == 0)
            return;

        _selectingColumn = true;
        try
        {
            RegisterGrid.Focus();
            RegisterGrid.CurrentCell = new DataGridCellInfo(visible[0], e.Column);
            RegisterGrid.SelectedCells.Clear();
            foreach (var row in visible)
                RegisterGrid.SelectedCells.Add(new DataGridCellInfo(row, e.Column));
        }
        finally
        {
            _selectingColumn = false;
            UpdateSelectionButtons();
        }
    }

    private void SelectionChanged(object sender, SelectedCellsChangedEventArgs e)
    {
        if (!_selectingColumn)
            UpdateSelectionButtons();
    }

    private void UpdateSelectionButtons()
    {
        var cells = RegisterGrid.SelectedCells;
        DeleteButton.IsEnabled = cells.Count == 1;
        BulkButton.IsEnabled = cells.Count > 1 && cells[0].Column is { IsReadOnly: false } column &&
                               cells.All(cell => cell.Column == column);
    }

    private void EditSelectedCells(object sender, RoutedEventArgs e)
    {
        var cells = RegisterGrid.SelectedCells.ToArray();
        if (cells.Length < 2 || cells[0].Column is not { IsReadOnly: false } column ||
            cells.Any(cell => cell.Column != column) || !CommitEdits() || !SavePending())
            return;

        var rows = cells.Select(cell => cell.Item).OfType<Invoice>().Distinct().ToArray();
        var header = column.Header is TextBlock text ? text.Text : column.Header?.ToString();
        var editor = new BulkEditWindow(header ?? "", column.SortMemberPath == nameof(Invoice.StatusCode), rows.Length,
            value => ApplyBulkEdit(rows, column.SortMemberPath, [value], "Массовое редактирование")) { Owner = this };
        if (editor.ShowDialog() == true)
            MarkChanged();
    }

    private void PasteSelectedCells(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control || !BulkButton.IsEnabled ||
            e.OriginalSource is TextBoxBase || _view is System.ComponentModel.IEditableCollectionView { IsEditingItem: true })
            return;

        var cells = RegisterGrid.SelectedCells.ToArray();
        var selected = cells.Select(cell => cell.Item).OfType<Invoice>().ToHashSet();
        var rows = RegisterGrid.Items.OfType<Invoice>().Where(selected.Contains).ToArray();
        if (rows.Length < 2 || !CommitEdits() || !SavePending())
            return;

        e.Handled = true;
        try
        {
            if (!Clipboard.ContainsText())
                return;

            var text = Clipboard.GetText().ReplaceLineEndings("\n");
            if (text.EndsWith('\n'))
                text = text[..^1];
            var values = text.Split('\n');
            if ((values.Length != 1 && values.Length != rows.Length) || values.Any(value => value.Contains('\t')))
                throw new ArgumentException("Скопируйте одно значение или один столбец с таким же количеством строк.");

            ApplyBulkEdit(rows, cells[0].Column.SortMemberPath, values, "Вставка из буфера");
            MarkChanged();
        }
        catch (Exception error) when (error is ArgumentException or ExternalException)
        {
            ShowStatus($"Не удалось вставить значения. {error.Message}", true);
        }
    }

    private void ApplyBulkEdit(Invoice[] rows, string field, string[] values, string action)
    {
        foreach (var row in rows)
            row.BeginEdit();
        try
        {
            for (var index = 0; index < rows.Length; index++)
                SetValue(rows[index], field, values.Length == 1 ? values[0] : values[index]);
        }
        catch (ArgumentException)
        {
            foreach (var row in rows)
                row.CancelEdit();
            throw;
        }

        foreach (var row in rows)
        {
            _editedRows.Add(row);
            row.CompleteEdit(action);
        }
    }

    private static void SetValue(Invoice row, string field, string input)
    {
        switch (field)
        {
            case nameof(Invoice.InvoiceDate): row.InvoiceDateText = input; break;
            case nameof(Invoice.PaymentDate): row.PaymentDateText = input; break;
            case nameof(Invoice.GivenDate): row.GivenDateText = input; break;
            case nameof(Invoice.Counterparty): row.Counterparty = input; break;
            case nameof(Invoice.Reference): row.Reference = input; break;
            case nameof(Invoice.Comment): row.Comment = input; break;
            case nameof(Invoice.StatusCode):
                var status = input.Trim();
                row.StatusCode = Invoice.StatusChoices.FirstOrDefault(choice =>
                    string.Equals(choice.Code, status, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(choice.Label, status, StringComparison.CurrentCultureIgnoreCase) || choice.Icon == status)?.Code
                    ?? throw new ArgumentException("Укажите «Оплачено», «Не оплачено», «Отмена» или «Возврат».");
                break;
            case nameof(Invoice.Amount): row.EditableAmount = ReadNumber(input); break;
            case nameof(Invoice.GivenAmount): row.GivenAmount = ReadNumber(input); break;
            case nameof(Invoice.DiscountPercent):
                row.DiscountPercent = ReadNumber(input, '%') is >= 0m and <= 100m and var percent
                    ? percent
                    : throw new ArgumentException("Введите процент от 0 до 100.");
                break;
            default: throw new ArgumentException("Значение этого столбца нельзя изменить.");
        }
    }

    private static decimal? ReadNumber(string text, char suffix = '₽') =>
        AmountValidation.TryRead(text, out var amount, suffix)
            ? amount
            : throw new ArgumentException("Введите число с точностью до двух знаков после запятой.");
}
