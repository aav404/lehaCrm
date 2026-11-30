using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace PaymentRegistry;

internal sealed partial class RegistryStore(string root)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.Cyrillic)
    };

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".xls", ".xlsx", ".xlsm", ".jpg", ".jpeg", ".png", ".webp"
    };

    public string Root { get; } = root;
    private string RegistryPath => Path.Combine(Root, "registry.json");
    private byte[]? _loadedBytes;
    private bool _loaded;

    public RegistryData Load()
    {
        var bytes = ReadExisting();
        var data = bytes is null ? new RegistryData() : ValidateData(JsonSerializer.Deserialize<RegistryData>(bytes, JsonOptions));
        _loadedBytes = bytes;
        _loaded = true;
        foreach (var invoice in data.Invoices)
        {
            if (!invoice.HasImportDate)
                invoice.ImportedAt = AttachmentsOf(invoice).Select(GetAttachmentDate).Min();
        }
        return data;
    }

    private static RegistryData ValidateData(RegistryData? data)
    {
        if (data is null || data.Version != 1 || data.Invoices is null ||
            data.Invoices.Any(invoice => invoice is null || invoice.Files is null || invoice.History is null ||
                invoice.History.Any(entry => entry is null || entry.Changes is null || entry.Changes.Any(change => change is null)) ||
                invoice.Files.Any(file => !ValidAttachment(file)) ||
                (invoice.InvoiceFile is not null && !ValidAttachment(invoice.InvoiceFile)) ||
                (invoice.PaymentFile is not null && !ValidAttachment(invoice.PaymentFile))))
        {
            throw new InvalidDataException("Не удалось прочитать записи или версия файла реестра не поддерживается.");
        }

        foreach (var invoice in data.Invoices)
        {
            if (invoice.StatusCode == Invoice.RefundedCode && invoice.Amount is null or >= 0m)
                throw new InvalidDataException("У строки со статусом «Возврат» должна быть отрицательная сумма.");
            invoice.MigrateLegacyDate();
        }
        return data;
    }

    private static IEnumerable<Attachment> AttachmentsOf(Invoice invoice) =>
        invoice.Files.Concat([invoice.InvoiceFile, invoice.PaymentFile]).OfType<Attachment>();

    public void Save(RegistryData data)
    {
        if (!_loaded)
            throw new InvalidOperationException("Сначала загрузите реестр кнопкой «Обновить».");

        Directory.CreateDirectory(Root);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions);
        var current = ReadExisting();
        if ((_loadedBytes is null) != (current is null) || !current.AsSpan().SequenceEqual(_loadedBytes))
            throw new IOException("Файл реестра изменился на диске. Нажмите «Обновить», чтобы загрузить его.");

        if (current.AsSpan().SequenceEqual(bytes))
            return;

        var temporary = Path.Combine(Root, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, RegistryPath, overwrite: current is not null);
            _loadedBytes = bytes;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public Attachment CopyFile(string source)
    {
        CheckExtension(source);
        var name = Path.GetFileName(source);
        var relativePath = Path.Combine("Вложения", Guid.NewGuid().ToString("N"), name);
        var target = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target);
        return new Attachment(name, relativePath.Replace('\\', '/'), DateTimeOffset.Now);
    }

    private DateTimeOffset? GetAttachmentDate(Attachment file)
    {
        if (file.ImportedAt is { } recorded)
            return recorded;
        try
        {
            var created = File.GetCreationTimeUtc(ResolveFile(file));
            return created.Year >= 1970 ? new DateTimeOffset(created) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }

    public string ResolveFile(Attachment attachment)
    {
        var path = GetAttachmentPath(attachment);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Файл «{attachment.Name}» отсутствует в папке данных.");
        return path;
    }

    private string GetAttachmentPath(Attachment attachment)
    {
        var folder = Path.GetFullPath(Path.Combine(Root, "Вложения")) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(attachment.Path, Root);
        if (Path.IsPathRooted(attachment.Path) || !path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Файл должен находиться в папке «Вложения».");

        CheckExtension(path);
        return path;
    }

    private byte[]? ReadExisting()
    {
        try
        {
            return File.ReadAllBytes(RegistryPath);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static void CheckExtension(string path)
    {
        if (!AllowedExtensions.Contains(Path.GetExtension(path)))
            throw new InvalidDataException("Поддерживаются PDF, XLS, XLSX, XLSM, JPG, JPEG, PNG и WEBP.");
    }

    private static bool ValidAttachment(Attachment? file) =>
        file is not null && !string.IsNullOrWhiteSpace(file.Name) && !string.IsNullOrWhiteSpace(file.Path);
}
