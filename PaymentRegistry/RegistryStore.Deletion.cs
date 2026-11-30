using System.IO;

namespace PaymentRegistry;

internal sealed partial class RegistryStore
{
    internal IReadOnlyList<string> DeleteInvoice(RegistryData data, Invoice invoice)
    {
        var remaining = new RegistryData
        {
            Version = data.Version,
            Invoices = new(data.Invoices.Where(row => row != invoice))
        };

        // Persist the deletion first so a failed save cannot break existing attachments.
        Save(remaining);
        data.Invoices.Remove(invoice);

        var attachments = AttachmentsOf(invoice).ToArray();
        if (attachments.Length == 0)
            return [];

        var protectedPaths = remaining.Invoices.SelectMany(AttachmentsOf)
            .Select(GetReferencedPath).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var attachmentRoot = Path.GetFullPath(Path.Combine(Root, "Вложения"));
        var errors = new List<string>();
        try
        {
            // Prevent replacement of the registry while checking references and removing files.
            using var registry = File.OpenRead(RegistryPath);
            if (!ReadExisting().AsSpan().SequenceEqual(_loadedBytes))
                return ["Реестр изменился во время удаления. Вложения остались в папке данных."];

            foreach (var attachment in attachments)
            {
                try
                {
                    var path = GetAttachmentPath(attachment);
                    if (!protectedPaths.Add(path))
                        continue;

                    if (Path.GetRelativePath(attachmentRoot, path).Split(Path.DirectorySeparatorChar).Any(part => !ValidFileName(part)))
                        throw new InvalidDataException("Некорректный путь вложения.");

                    for (var entry = path; ; entry = Path.GetDirectoryName(entry)!)
                    {
                        if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                            throw new IOException("Путь вложения содержит ссылку файловой системы.");
                        if (string.Equals(entry, attachmentRoot, StringComparison.OrdinalIgnoreCase))
                            break;
                    }

                    File.Delete(path);
                }
                catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                {
                    // The attachment has already been removed.
                }
                catch (Exception error) when (IsAttachmentError(error))
                {
                    errors.Add($"«{attachment.Name}» — {error.Message}");
                }
            }
        }
        catch (Exception error) when (IsAttachmentError(error))
        {
            errors.Add($"Вложения остались в папке данных. {error.Message}");
        }

        return errors;
    }

    private string? GetReferencedPath(Attachment attachment)
    {
        try
        {
            return GetAttachmentPath(attachment);
        }
        catch (Exception error) when (IsAttachmentError(error))
        {
            return null;
        }
    }

    private static bool IsAttachmentError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;
}
