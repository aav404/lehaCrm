using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace PaymentRegistry;

public partial class MainWindow
{
    private void ExportExcel(object sender, RoutedEventArgs e)
    {
        if (!CommitEdits() || !SavePending())
            return;

        var invoices = RegisterGrid.Items.OfType<Invoice>().Where(Matches).ToArray();
        var dialog = new SaveFileDialog
        {
            Title = "Выгрузка в Excel",
            Filter = "Книга Excel (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            FileName = $"Реестр счетов {DateTime.Now:yyyy-MM-dd HH-mm-ss}.xlsx"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            RegistryExcelExporter.Export(dialog.FileName, invoices);
        }
        catch (Exception error) when (IsArchiveError(error) || error is OverflowException)
        {
            ShowStatus($"Не удалось выгрузить данные в Excel. {error.Message}", true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(dialog.FileName)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(dialog.FileName)!
            })?.Dispose();
            ShowStatus($"Выгружено в Excel строк: {invoices.Length}.");
        }
        catch (Exception error) when (IsArchiveError(error) || error is Win32Exception)
        {
            ShowStatus($"Файл сохранён: {dialog.FileName}. Не удалось открыть в Excel. {error.Message}", true);
        }
    }
}
