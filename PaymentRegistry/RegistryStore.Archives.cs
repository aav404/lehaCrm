using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace PaymentRegistry;

internal sealed partial class RegistryStore
{
    private const string RegistryEntry = "registry.json";

    internal void ExportArchive(string destination, IReadOnlyCollection<Invoice> invoices)
    {
        if (!string.Equals(Path.GetExtension(destination), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Для экспорта выберите файл с расширением .zip.");

        var copy = new RegistryData { Invoices = new ObservableCollection<Invoice>(invoices) };
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var manifest = archive.CreateEntry(RegistryEntry).Open())
                    JsonSerializer.Serialize(manifest, copy, JsonOptions);

                var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in invoices.SelectMany(AttachmentsOf))
                {
                    var entry = ArchivePath(file);
                    if (written.Add(entry))
                        archive.CreateEntryFromFile(ResolveFile(file), entry);
                }
            }

            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    internal (int Added, int Skipped) ImportArchive(string source, RegistryData current)
    {
        using var archive = ZipFile.OpenRead(source);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries.Where(entry => entry.Name.Length > 0))
        {
            if (!entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException("В ZIP есть файлы с одинаковыми именами.");
        }

        if (!entries.TryGetValue(RegistryEntry, out var manifest))
            throw new InvalidDataException("В ZIP нет файла registry.json.");

        RegistryData imported;
        using (var stream = manifest.Open())
            imported = ValidateData(JsonSerializer.Deserialize<RegistryData>(stream, JsonOptions));

        var importedIds = new HashSet<Guid>();
        foreach (var invoice in imported.Invoices)
        {
            if (invoice.Id == Guid.Empty || !importedIds.Add(invoice.Id))
                throw new InvalidDataException("У записей в ZIP отсутствуют или повторяются идентификаторы.");

            foreach (var file in AttachmentsOf(invoice))
            {
                if (!entries.ContainsKey(ArchivePath(file)))
                    throw new InvalidDataException($"В ZIP отсутствует вложение «{file.Name}».");
            }
        }

        var existingIds = current.Invoices.Select(invoice => invoice.Id).ToHashSet();
        var added = imported.Invoices.Where(invoice => !existingIds.Contains(invoice.Id)).ToArray();
        if (added.Length == 0)
            return (0, imported.Invoices.Count);

        var relativeBatch = Path.Combine("Вложения", $"archive-{Guid.NewGuid():N}");
        var batch = Path.Combine(Root, relativeBatch);
        var restored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var invoice in added)
            {
                if (invoice.InvoiceFile is { } invoiceFile)
                    invoice.InvoiceFile = Restore(invoiceFile);
                if (invoice.PaymentFile is { } paymentFile)
                    invoice.PaymentFile = Restore(paymentFile);
                invoice.Files = new ObservableCollection<Attachment>(invoice.Files.Select(Restore));
                invoice.AddHistory("ZIP-файл", $"Импорт из {Path.GetFileName(source)}");
            }

            Save(new RegistryData { Invoices = new ObservableCollection<Invoice>(current.Invoices.Concat(added)) });
            return (added.Length, imported.Invoices.Count - added.Length);
        }
        catch
        {
            if (Directory.Exists(batch))
                Directory.Delete(batch, recursive: true);
            throw;
        }

        Attachment Restore(Attachment file)
        {
            var entry = ArchivePath(file);
            if (!restored.TryGetValue(entry, out var relative))
            {
                relative = Path.Combine(relativeBatch, (restored.Count + 1).ToString(), file.Name);
                var path = Path.Combine(Root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entries[entry].ExtractToFile(path);
                restored.Add(entry, relative);
            }

            return file with { Path = relative.Replace('\\', '/') };
        }
    }

    private static string ArchivePath(Attachment file)
    {
        var entry = file.Path.Replace('\\', '/');
        if (!entry.StartsWith("Вложения/", StringComparison.OrdinalIgnoreCase) ||
            entry.Split('/').Any(part => !ValidFileName(part)) || !ValidFileName(file.Name))
            throw new InvalidDataException($"Некорректный путь вложения «{file.Name}».");

        CheckExtension(entry);
        CheckExtension(file.Name);
        return entry;
    }

    private static bool ValidFileName(string name) =>
        name.Length > 0 && name[^1] is not (' ' or '.') && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}
