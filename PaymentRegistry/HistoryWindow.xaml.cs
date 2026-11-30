using System.Globalization;
using System.Text;
using System.Windows;

namespace PaymentRegistry;

public partial class HistoryWindow : Window
{
    public HistoryWindow(Invoice invoice)
    {
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(invoice.Reference))
            Title += $" — {invoice.Reference}";

        var russian = CultureInfo.GetCultureInfo("ru-RU");
        var text = new StringBuilder();
        if (invoice.ImportedAt is { } imported)
            text.AppendLine($"Первый импорт: {imported.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss", russian)}").AppendLine();
        if (invoice.History.Count == 0)
            text.AppendLine("Для этой строки история ещё не записана.");
        foreach (var entry in invoice.History.AsEnumerable().Reverse())
        {
            var time = entry.At.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss", russian);
            text.AppendLine($"{time} · {entry.Source} · {entry.Action}");
            foreach (var change in entry.Changes)
                text.AppendLine($"  {change.Field}: {change.Before ?? "(пусто)"} → {change.After ?? "(пусто)"}");
            text.AppendLine();
        }
        Timeline.Text = text.ToString();
    }
}
