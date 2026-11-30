using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace PaymentRegistry;

public partial class MainWindow
{
    private const string ZipFilter = "ZIP-архив реестра (*.zip)|*.zip";

    private void ExportArchive(object sender, RoutedEventArgs e)
    {
        if (!CommitEdits() || !SavePending())
            return;

        var invoices = RegisterGrid.Items.OfType<Invoice>().ToArray();
        var dialog = new SaveFileDialog
        {
            Title = "Экспорт реестра",
            Filter = ZipFilter,
            DefaultExt = ".zip",
            FileName = $"Реестр счетов {DateTime.Today:yyyy-MM-dd}.zip"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            _store.ExportArchive(dialog.FileName, invoices);
            ShowStatus($"Экспортировано строк: {invoices.Length}.");
        }
        catch (Exception error) when (IsArchiveError(error))
        {
            ShowStatus($"Не удалось экспортировать реестр. {error.Message}", true);
        }
    }

    private void ImportArchive(object sender, RoutedEventArgs e)
    {
        if (!CommitEdits() || !SavePending())
            return;

        var dialog = new OpenFileDialog { Title = "Импорт реестра", Filter = ZipFilter };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var (added, skipped) = _store.ImportArchive(dialog.FileName, _data);
            if (added != 0)
                LoadRegistry();
            if (RegisterGrid.IsEnabled)
                ShowStatus($"Импортировано строк: {added}. Уже в реестре: {skipped}.");
        }
        catch (Exception error) when (IsArchiveError(error))
        {
            ShowStatus($"Не удалось импортировать реестр. {error.Message}", true);
        }
    }

    private static bool IsArchiveError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
            or InvalidOperationException or JsonException or NotSupportedException;
}
