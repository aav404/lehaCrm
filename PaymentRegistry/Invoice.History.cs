using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Serialization;

namespace PaymentRegistry;

public sealed partial class Invoice
{
    private Dictionary<string, HistoryValue>? _beforeHistory;
    public ObservableCollection<HistoryEntry> History { get; set; } = [];

    [JsonIgnore]
    public string HistoryLabel => History.Count == 0 ? "Открыть" : $"Открыть ({History.Count})";

    internal readonly record struct HistoryValue(string? Text, string? Identity = null);

    internal Dictionary<string, HistoryValue> Snapshot()
    {
        static HistoryValue Text(string? value) => new(string.IsNullOrEmpty(value) ? null : value);
        static HistoryValue Number(decimal? value) => Text(value?.ToString("0.##", CultureInfo.InvariantCulture));
        static HistoryValue Date(DateOnly? value) => Text(value?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
        static HistoryValue File(Attachment? value) => new(value?.Name, value?.Path);
        return new Dictionary<string, HistoryValue>
        {
            ["Статус"] = Text(CurrentStatus.Label),
            ["Дата счета"] = Date(InvoiceDate),
            ["Дата П.П."] = Date(PaymentDate),
            ["Фирма"] = Text(Counterparty),
            ["ИНН фирмы"] = Text(SupplierTaxId),
            ["Процент"] = Number(DiscountPercent),
            ["Итого"] = Number(NetAmount),
            ["Отдал"] = Number(GivenAmount),
            ["Дата отдал"] = Date(GivenDate),
            ["№ счета"] = Text(Reference),
            ["Сумма"] = Number(Amount),
            ["Комментарий"] = Text(Comment),
            ["Файл счёта"] = File(InvoiceFile),
            ["Файл ПП"] = File(PaymentFile),
            ["Прежние вложения"] = Text(Files.Count == 0 ? null : string.Join(", ", Files.Select(file => file.Name)))
        };
    }

    internal void RecordChanges(string source, string action, Dictionary<string, HistoryValue> before)
    {
        var changes = new List<HistoryChange>();
        foreach (var (field, after) in Snapshot())
        {
            var previous = before.GetValueOrDefault(field);
            if (previous != after)
                changes.Add(new HistoryChange(field, previous.Text,
                    previous.Text == after.Text ? $"{after.Text} (файл заменён)" : after.Text));
        }
        if (changes.Count == 0)
            return;

        AddHistory(source, action, changes);
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(string.Empty));
    }

    internal void AddHistory(string source, string action, IReadOnlyList<HistoryChange>? changes = null)
    {
        History.Add(new HistoryEntry(DateTimeOffset.Now, source, action, changes ?? []));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(HistoryLabel)));
    }
}

public sealed record HistoryEntry(DateTimeOffset At, string Source, string Action, IReadOnlyList<HistoryChange> Changes);
public sealed record HistoryChange(string Field, string? Before, string? After);
