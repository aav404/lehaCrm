using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PaymentRegistry;

public partial class MainWindow : Window
{
    private readonly RegistryStore _store = new(GetDataDirectory());
    private RegistryData _data = new();
    private int _nextRegistryOrder;
    private bool _pendingSave;
    private DataGridColumnHeader? _amountHeader;
    private DataGridColumnHeader? _netAmountHeader;
    private bool _footerAlignmentQueued;

    public MainWindow()
    {
        InitializeComponent();
        Closing += FinishBeforeClosing;
        FilterColumn.ItemsSource = Columns;
        FilterColumn.SelectedIndex = 0;
        LoadRegistry();
    }

    private static string GetDataDirectory()
    {
        var applicationDirectory = AppContext.BaseDirectory;
        var locationFile = Path.Combine(applicationDirectory, "data-directory.txt");
        return File.Exists(locationFile)
            ? Path.GetFullPath(File.ReadAllText(locationFile).Trim(), applicationDirectory)
            : Path.Combine(applicationDirectory, "Данные");
    }

    private void LoadRegistry()
    {
        try
        {
            _data = _store.Load();
            _nextRegistryOrder = 0;
            foreach (var invoice in _data.Invoices)
                invoice.RegistryOrder = _nextRegistryOrder++;
            _editedRows.Clear();
            if (_view is not null)
                _view.CollectionChanged -= OnRowsChanged;
            _view = CollectionViewSource.GetDefaultView(_data.Invoices);
            _importGroups = new PropertyGroupDescription(nameof(Invoice.ImportDay));
            using (_view.DeferRefresh())
            {
                _view.Filter = item => item is Invoice invoice && (_editedRows.Contains(invoice) || Matches(invoice));
                ApplySortOrder();
            }
            RegisterGrid.ItemsSource = _view;
            UpdateSortIndicators();
            _view.CollectionChanged += OnRowsChanged;
            RegisterGrid.IsEnabled = true;
            AddButton.IsEnabled = true;
            ImportButton.IsEnabled = ExportButton.IsEnabled = ExportExcelButton.IsEnabled = true;
            _pendingSave = false;
            UpdateListingSummary();
            ShowStatus("Изменения сохраняются автоматически.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            UpdateSummary();
            RegisterGrid.IsEnabled = false;
            AddButton.IsEnabled = false;
            ImportButton.IsEnabled = ExportButton.IsEnabled = ExportExcelButton.IsEnabled = false;
            ShowStatus($"Не удалось загрузить реестр. {error.Message}", true);
        }
    }

    private void AddInvoice(object sender, RoutedEventArgs e)
    {
        if (!CommitEdits())
            return;

        var invoice = new Invoice { RegistryOrder = _nextRegistryOrder++, ImportedAt = DateTimeOffset.Now };
        invoice.AddHistory("Вручную", "Создана строка");
        if (!Matches(invoice))
            ClearFilters(this, e);
        _data.Invoices.Add(invoice);
        MarkChanged();
        RegisterGrid.ScrollIntoView(invoice);
        RegisterGrid.UpdateLayout();
        RegisterGrid.CurrentCell = new DataGridCellInfo(invoice, FirmColumn);
        RegisterGrid.SelectedCells.Clear();
        RegisterGrid.SelectedCells.Add(RegisterGrid.CurrentCell);
        RegisterGrid.Focus();
        RegisterGrid.BeginEdit();
    }

    private void DeleteInvoice(object sender, RoutedEventArgs e)
    {
        if (!RegisterGrid.IsEnabled || RegisterGrid.SelectedCells is not [{ Item: Invoice invoice }] || !CommitEdits())
            return;

        if (MessageBox.Show(this, "Удалить выбранную строку и файлы, которые прикреплены только к ней?", "Удалить строку",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        if (!SavePending())
            return;

        IReadOnlyList<string> errors;
        try
        {
            errors = _store.DeleteInvoice(_data, invoice);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowStatus($"Не удалось удалить строку. {error.Message}", true);
            return;
        }

        _editedRows.Remove(invoice);
        UpdateFilterValues();
        UpdateSummary();
        ShowStatus(errors.Count == 0 ? "Строка удалена." : "Строка удалена. Часть вложений осталась на диске.", errors.Count != 0);
        if (errors.Count != 0)
            MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Не удалось удалить вложения",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void ShowDocumentMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void DocumentMenuClosed(object sender, RoutedEventArgs e) =>
        ((ContextMenu)sender).ClearValue(ContextMenu.PlacementTargetProperty);

    private void OpenOrAttachDocument(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ContentControl cell } ||
            cell.DataContext is not Invoice invoice || cell.Tag is not DocumentKind kind)
            return;

        if (invoice.GetDocument(kind) is not { } file)
        {
            PickDocument(invoice, kind);
            return;
        }

        try
        {
            var path = _store.ResolveFile(file);
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path)!
            })?.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or
                                      ArgumentException or InvalidDataException or InvalidOperationException)
        {
            ShowStatus($"Не удалось открыть файл. {error.Message}", true);
        }
    }

    private void ChooseDocument(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: ContentControl { DataContext: Invoice invoice, Tag: DocumentKind kind } })
            PickDocument(invoice, kind);
    }

    private void PickDocument(Invoice invoice, DocumentKind kind)
    {
        if (!CommitEdits())
            return;

        var picker = new OpenFileDialog
        {
            Title = kind == DocumentKind.Invoice ? "Выберите файл счёта" : "Выберите платёжное поручение",
            Filter = "PDF, Excel и изображения|*.pdf;*.xls;*.xlsx;*.xlsm;*.jpg;*.jpeg;*.png;*.webp"
        };
        if (picker.ShowDialog(this) != true)
            return;

        try
        {
            UpdateDocument(invoice, kind, _store.CopyFile(picker.FileName));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus($"Не удалось прикрепить файл. {error.Message}", true);
        }
    }

    private void RemoveDocument(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: ContentControl { DataContext: Invoice invoice, Tag: DocumentKind kind } }
            && CommitEdits())
            UpdateDocument(invoice, kind, null);
    }

    private void AssignPreviousDocument(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: Attachment file } child &&
            ItemsControl.ItemsControlFromItemContainer(child) is MenuItem
                { DataContext: ContentControl { DataContext: Invoice invoice, Tag: DocumentKind kind } } &&
            CommitEdits())
        {
            UpdateDocument(invoice, kind, file, fromPrevious: true);
        }
    }

    private void UpdateDocument(Invoice invoice, DocumentKind kind, Attachment? file, bool fromPrevious = false)
    {
        _editedRows.Add(invoice);
        var before = invoice.Snapshot();
        var importDay = invoice.ImportDay;
        if (fromPrevious && file is not null)
            invoice.Files.Remove(file);
        invoice.SetDocument(kind, file);
        invoice.RecordChanges(file is null ? "Вручную" : "Файл",
            file is null ? "Вложение откреплено" : "Прикреплён файл", before);
        // Regroup only when an attachment gives the row a new import day.
        if (invoice.ImportDay != importDay)
            _view?.Refresh();
        MarkChanged();
    }

    private void ShowHistory(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Invoice invoice } && CommitEdits() && SavePending())
            new HistoryWindow(invoice) { Owner = this }.Show();
    }

    private void FinishRowEdit(object? sender, DataGridRowEditEndingEventArgs e)
    {
        DataGridCellInfo? selectedCell = null;
        if (e.EditAction == DataGridEditAction.Commit)
        {
            _pendingSave = true;
            if (RegisterGrid.SelectedCells is [var cell] && ReferenceEquals(cell.Item, e.Row.Item))
                selectedCell = cell;
        }

        // WPF raises RowEditEnding before committing the bindings.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (e.Row.IsEditing)
                return;

            // The grouping view removes and reinserts the row on commit, clearing its selection.
            if (selectedCell is { } cell && RegisterGrid.SelectedCells.Count == 0 &&
                ReferenceEquals(RegisterGrid.CurrentCell.Item, cell.Item) &&
                RegisterGrid.CurrentCell.Column == cell.Column && RegisterGrid.Items.Contains(cell.Item))
            {
                RegisterGrid.SelectedCells.Add(cell);
            }

            SavePending();
        }));
    }

    private void FinishEditOutsideRow(object sender, MouseButtonEventArgs e)
    {
        if (_view is IEditableCollectionView { IsEditingItem: true } &&
            e.OriginalSource is DependencyObject target &&
            target != DeleteButton && !DeleteButton.IsAncestorOf(target) &&
            ItemsControl.ContainerFromElement(RegisterGrid, target) is not DataGridRow &&
            !CommitEdits())
        {
            e.Handled = true;
        }
    }

    private bool CommitEdits()
    {
        if (RegisterGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
            RegisterGrid.CommitEdit(DataGridEditingUnit.Row, true))
            return true;

        ShowStatus("Проверьте значение в редактируемой ячейке.", true);
        return false;
    }

    private void MarkChanged()
    {
        _pendingSave = true;
        SavePending();
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (CommitEdits())
            SavePending();
    }

    private bool SavePending()
    {
        if (!_pendingSave)
            return true;

        UpdateFilterValues();
        UpdateSummary();
        try
        {
            _store.Save(_data);
            _pendingSave = false;
            ShowStatus($"Сохранено в {DateTime.Now:HH:mm:ss}");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowStatus($"Изменения не сохранены. {error.Message}", true);
            return false;
        }
    }

    private void Reload(object sender, RoutedEventArgs e)
    {
        var committed = CommitEdits();
        if ((!committed || _pendingSave) &&
            MessageBox.Show(this, "Загрузить реестр с диска без сохранения текущих изменений?", "Обновить реестр",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _pendingSave = false;
        RegisterGrid.CancelEdit(DataGridEditingUnit.Cell);
        RegisterGrid.CancelEdit(DataGridEditingUnit.Row);
        LoadRegistry();
    }

    private void FinishBeforeClosing(object? sender, CancelEventArgs e)
    {
        if (CommitEdits() && SavePending())
            return;

        e.Cancel = MessageBox.Show(this, "В реестре есть несохранённые изменения. Закрыть приложение?", "Закрыть реестр",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
    }

    private void UpdateSummary()
    {
        var shownCount = 0;
        var paidCount = 0;
        var amountTotal = 0m;
        var netTotal = 0m;
        foreach (var invoice in RegisterGrid.Items.OfType<Invoice>())
        {
            shownCount++;
            if (invoice.StatusCode == "paid")
                paidCount++;
            amountTotal += invoice.Amount ?? 0m;
            netTotal += invoice.ExactNetAmount ?? 0m;
        }

        Summary.Text = $"Показано: {shownCount} из {_data.Invoices.Count}   ·   Оплачено: {paidCount}";
        Total.Text = amountTotal.ToString("N0", Russian);
        NetAmountTotal.Text = decimal.Round(netTotal, 0, MidpointRounding.AwayFromZero).ToString("N0", Russian);
        EmptyMessage.Text = _data.Invoices.Count == 0 ? "Записей пока нет" : "По заданным условиям ничего не найдено";
    }

    private void ColumnHeaderLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGridColumnHeader header)
            return;

        if (header.Column == AmountColumn)
            _amountHeader = header;
        else if (header.Column == NetAmountColumn)
            _netAmountHeader = header;
        else
            return;

        QueueFooterAlignment(sender, e);
    }

    private void RegisterScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.HorizontalChange != 0 || e.ViewportWidthChange != 0)
            QueueFooterAlignment(sender, e);
    }

    private void FooterWidthChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
            QueueFooterAlignment(sender, e);
    }

    private void QueueFooterAlignment(object? sender, EventArgs e)
    {
        if (_footerAlignmentQueued)
            return;

        _footerAlignmentQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _footerAlignmentQueued = false;
            AlignTotals();
        }, DispatcherPriority.Loaded);
    }

    private void AlignTotals()
    {
        if (Footer is null)
            return;
        var amountLeft = AlignFooter(AmountFooter, _amountHeader, AmountColumn);
        var netLeft = AlignFooter(NetAmountFooter, _netAmountHeader, NetAmountColumn);
        var statusWidth = Math.Max(0, Math.Min(amountLeft, netLeft) - 12);
        Grid.SetRow(SaveStatus, statusWidth < 120 ? 1 : 0);
        SaveStatus.MaxWidth = statusWidth < 120 ? double.PositiveInfinity : statusWidth;
    }

    private double AlignFooter(FrameworkElement footer, DataGridColumnHeader? header, DataGridColumn column)
    {
        if (header is not { IsLoaded: true, IsVisible: true } || header.Column != column)
        {
            footer.Visibility = Visibility.Hidden;
            return double.PositiveInfinity;
        }

        var x = header.TranslatePoint(new Point(0, 0), Footer).X;
        var right = x + header.ActualWidth;
        footer.Visibility = right > 0 && x < Footer.ActualWidth ? Visibility.Visible : Visibility.Hidden;
        footer.Margin = new Thickness(x, 0, 0, 0);
        footer.Width = header.ActualWidth;
        return footer.IsVisible ? x : double.PositiveInfinity;
    }

    private void ShowStatus(string text, bool isError = false)
    {
        SaveStatus.Text = text;
        SaveStatus.Foreground = isError ? System.Windows.Media.Brushes.Firebrick : (System.Windows.Media.Brush)FindResource("Muted");
    }
}
