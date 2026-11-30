using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PaymentRegistry;

public sealed class RegistryData
{
    [JsonRequired]
    public int Version { get; set; } = 1;

    [JsonRequired]
    public ObservableCollection<Invoice> Invoices { get; set; } = [];
}

public sealed partial class Invoice : IEditableObject, INotifyPropertyChanged
{
    internal const string RefundedCode = "refunded";

    private (string? Supplier, string? SupplierTaxId, string Reference, decimal? Amount, decimal? SourceAmount, decimal DiscountPercent,
        DateOnly? InvoiceDate, DateOnly? PaymentDate, decimal? GivenAmount, DateOnly? GivenDate,
        string? Comment, bool Paid, string? Status)? _beforeEdit;
    private DateTimeOffset? _importedAt;
    private decimal? _amount;
    private decimal _discountPercent = 19.5m;
    public static IReadOnlyList<StatusChoice> StatusChoices { get; } =
    [
        new("unpaid", "", "Не оплачено"),
        new("paid", "✓", "Оплачено"),
        new("cancelled", "✕", "Отмена"),
        new(RefundedCode, "⊗", "Возврат")
    ];

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Payer { get; set; } = "";
    public string? PayerTaxId { get; set; }
    public string? Supplier { get; set; }
    public string? SupplierTaxId { get; set; }
    public string Reference { get; set; } = "";
    public decimal? Amount
    {
        get => _amount;
        set
        {
            _amount = value is { } number ? decimal.Floor(number) : null;
            if (_amount != value)
                SourceAmount ??= value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EditableAmount)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NetAmount)));
        }
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? SourceAmount { get; set; }

    [JsonIgnore]
    public decimal? EditableAmount
    {
        get => Amount;
        set
        {
            var amount = StatusCode == RefundedCode ? RefundAmount(value) : value;
            if (amount != Amount)
                SourceAmount = null;
            Amount = amount;
        }
    }

    public decimal DiscountPercent
    {
        get => _discountPercent;
        set
        {
            _discountPercent = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NetAmount)));
        }
    }

    [JsonIgnore]
    public decimal? NetAmount
    {
        get
        {
            if (Amount is not { } amount)
                return null;

            var net = amount - amount * (DiscountPercent / 100m);
            var whole = decimal.Floor(net);
            return net - whole >= 0.5m ? whole + 1 : whole;
        }
    }

    public DateOnly? InvoiceDate { get; set; }
    public DateOnly? PaymentDate { get; set; }
    public decimal? GivenAmount { get; set; } = 0m;
    public DateOnly? GivenDate { get; set; }

    [JsonPropertyName("date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? LegacyDate { get; set; }

    [JsonIgnore]
    public string InvoiceDateText
    {
        get => DateValidation.Format(InvoiceDate);
        set => InvoiceDate = DateValidation.Parse(value, InvoiceDate);
    }

    [JsonIgnore]
    public string PaymentDateText
    {
        get => DateValidation.Format(PaymentDate);
        set => PaymentDate = DateValidation.Parse(value, PaymentDate);
    }

    [JsonIgnore]
    public string GivenDateText
    {
        get => DateValidation.Format(GivenDate);
        set => GivenDate = DateValidation.Parse(value, GivenDate);
    }
    public string? Comment { get; set; }
    public DateTimeOffset? ImportedAt
    {
        get => _importedAt;
        set
        {
            _importedAt = value;
            HasImportDate = true;
        }
    }

    internal bool HasImportDate { get; private set; }
    public bool Paid { get; set; }
    public string? Status { get; set; }

    [JsonIgnore]
    public DateTime? ImportDay => ImportedAt?.LocalDateTime.Date;

    [JsonIgnore]
    public int RegistryOrder { get; internal set; }

    [JsonIgnore]
    public string StatusCode
    {
        get => Status is "paid" or "unpaid" or "cancelled" or RefundedCode ? Status : Paid ? "paid" : "unpaid";
        set
        {
            if (value is not ("unpaid" or "paid" or "cancelled" or RefundedCode) || StatusCode == value)
                return;
            if (value == RefundedCode)
                EditableAmount = RefundAmount(SourceAmount ?? Amount);
            Status = value;
            Paid = value == "paid";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusCode)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentStatus)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Paid)));
        }
    }

    [JsonIgnore]
    public StatusChoice CurrentStatus => StatusChoices.Single(choice => choice.Code == StatusCode);

    private static decimal RefundAmount(decimal? amount) =>
        amount is { } value && value != 0m
            ? -Math.Abs(value)
            : throw new ArgumentException("Для возврата укажите ненулевую сумму.");

    public ObservableCollection<Attachment> Files { get; set; } = [];
    public Attachment? InvoiceFile { get; set; }
    public Attachment? PaymentFile { get; set; }

    [JsonIgnore]
    public string Counterparty
    {
        get => Supplier is { } supplier
            ? SupplierDecorations().Replace(supplier, "").Trim().Trim(' ', '\'', '‘', '’')
            : Payer;
        set
        {
            if (Counterparty == value)
                return;

            Supplier = value;
            SupplierTaxId = null;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Counterparty)));
        }
    }

    // Keep the source name in the registry for document matching.
    [GeneratedRegex("""^[\s"'«»„“”‟‹›‘’]*(?:ООО|Общество\s+с\s+ограниченной\s+ответственностью)(?=[\s"'«»„“”‟‹›‘’]|$)|["«»„“”‟‹›]""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SupplierDecorations();

    [JsonIgnore]
    public bool IsPaymentOnly => PaymentFile is not null && InvoiceFile is null;

    [JsonIgnore]
    public bool HasBothDocuments => PaymentFile is not null && InvoiceFile is not null;

    public event PropertyChangedEventHandler? PropertyChanged;

    internal Attachment? GetDocument(DocumentKind kind) =>
        kind == DocumentKind.Invoice ? InvoiceFile : PaymentFile;

    internal void SetDocument(DocumentKind kind, Attachment? file)
    {
        if (file is not null)
            ImportedAt ??= file.ImportedAt ?? DateTimeOffset.Now;
        if (kind == DocumentKind.Invoice)
            InvoiceFile = file;
        else
            PaymentFile = file;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(
            kind == DocumentKind.Invoice ? nameof(InvoiceFile) : nameof(PaymentFile)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPaymentOnly)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasBothDocuments)));
    }

    internal void MigrateLegacyDate()
    {
        if (LegacyDate is not { } date)
            return;
        if (IsPaymentOnly)
            PaymentDate ??= date;
        else
            InvoiceDate ??= date;
        LegacyDate = null;
    }

    public void BeginEdit()
    {
        if (_beforeEdit is not null)
            return;
        _beforeEdit = (Supplier, SupplierTaxId, Reference, Amount, SourceAmount, DiscountPercent, InvoiceDate, PaymentDate,
            GivenAmount, GivenDate, Comment, Paid, Status);
        _beforeHistory = Snapshot();
    }

    public void EndEdit() => CompleteEdit("Редактирование");

    internal void CompleteEdit(string action)
    {
        if (_beforeHistory is { } before)
            RecordChanges("Вручную", action, before);
        _beforeHistory = null;
        _beforeEdit = null;
    }

    public void CancelEdit()
    {
        if (_beforeEdit is not { } previous)
            return;

        (Supplier, SupplierTaxId, Reference, Amount, SourceAmount, DiscountPercent, InvoiceDate, PaymentDate,
            GivenAmount, GivenDate, Comment, Paid, Status) = previous;
        _beforeEdit = null;
        _beforeHistory = null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}

public sealed record Attachment(string Name, string Path, DateTimeOffset? ImportedAt = null);

public sealed record StatusChoice(string Code, string Icon, string Label)
{
    public override string ToString() => Label;
}

public enum DocumentKind { Invoice, Payment }
