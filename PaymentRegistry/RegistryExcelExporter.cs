using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PaymentRegistry;

internal static class RegistryExcelExporter
{
    private const string SheetPath = "xl/worksheets/sheet1.xml";
    private const int ExcelRowLimit = 1_048_576;
    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly DateOnly Epoch = new(1899, 12, 31);
    private static readonly DateOnly LeapBugCutoff = new(1900, 3, 1);
    private static readonly Regex ExcelEscape = new("_(?=x[0-9a-fA-F]{4}_)", RegexOptions.CultureInvariant);

    internal static void Export(string destination, IReadOnlyList<Invoice> invoices)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var template = typeof(RegistryExcelExporter).Assembly
                       .GetManifestResourceStream("PaymentRegistry.Assets.ExcelTemplate.xlsx")
                       ?? throw new InvalidOperationException("Шаблон Excel недоступен."))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                template.CopyTo(output);

            using (var workbook = ZipFile.Open(temporary, ZipArchiveMode.Update))
            {
                var entry = workbook.GetEntry(SheetPath)!;
                XDocument worksheet;
                using (var content = entry.Open())
                    worksheet = XDocument.Load(content);

                PopulateSheet(worksheet.Root!, invoices);
                entry.Delete();
                using var updatedSheet = workbook.CreateEntry(SheetPath, CompressionLevel.Optimal).Open();
                worksheet.Save(updatedSheet);
            }

            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void PopulateSheet(XElement worksheet, IReadOnlyList<Invoice> invoices)
    {
        var data = worksheet.Element(Sheet + "sheetData")!;
        // The empty rows in the embedded workbook supply the cell styles for each row type.
        var templates = data.Elements(Sheet + "row").Skip(1).ToArray();
        var highlightedRefund = templates[^1];
        foreach (var template in templates)
            template.Remove();

        var merges = new XElement(Sheet + "mergeCells");
        var rowNumber = 1;
        var lastColumn = 'H';
        var previous = RowKind.Regular;
        foreach (var invoice in invoices)
        {
            var isRefunded = invoice.StatusCode == Invoice.RefundedCode;
            var kind = invoice.StatusCode == "cancelled" ? RowKind.Cancelled
                : isRefunded || invoice.Amount < 0 ? RowKind.Refund : RowKind.Regular;
            if (rowNumber > 1 && kind != previous)
                rowNumber += kind switch { RowKind.Refund => 2, RowKind.Cancelled => 1, _ => 0 };

            if (++rowNumber > ExcelRowLimit)
                throw new InvalidDataException("В книге Excel слишком много строк.");

            var row = new XElement(isRefunded ? highlightedRefund : templates[(int)kind]);
            row.SetAttributeValue("r", rowNumber);
            var cells = row.Elements(Sheet + "c").ToArray();
            for (var i = 0; i < cells.Length; i++)
                cells[i].SetAttributeValue("r", Reference((char)('A' + i), rowNumber));

            SetDate(cells[0], invoice.InvoiceDate);
            SetDate(cells[1], invoice.PaymentDate);
            SetText(cells[2], invoice.Counterparty);
            SetNumber(cells[3], invoice.Amount);
            var discount = invoice.DiscountPercent / 100m;
            SetNumber(cells[4], discount);
            if (invoice.Amount is not null)
            {
                var gross = Reference('D', rowNumber);
                var percent = Reference('E', rowNumber);
                cells[5].Add(new XElement(Sheet + "f", $"INT(ROUND({gross}-({gross}*{percent}),10)+0.5)"));
                SetNumber(cells[5], invoice.NetAmount);
            }
            SetNumber(cells[6], invoice.GivenAmount);
            SetDate(cells[7], invoice.GivenDate);

            if (!string.IsNullOrEmpty(invoice.Comment))
            {
                if (kind == RowKind.Regular)
                {
                    var commentCell = new XElement(Sheet + "c", new XAttribute("r", Reference('K', rowNumber)),
                        new XAttribute("s", (string)cells[2].Attribute("s")!));
                    SetText(commentCell, invoice.Comment);
                    row.Add(commentCell);
                    row.SetAttributeValue("spans", "1:11");
                    lastColumn = lastColumn == 'N' ? 'N' : 'K';
                }
                else
                {
                    SetText(cells[10], invoice.Comment);
                    if (kind == RowKind.Refund)
                        merges.Add(new XElement(Sheet + "mergeCell",
                            new XAttribute("ref", $"{Reference('K', rowNumber)}:{Reference('N', rowNumber)}")));
                }
            }
            if (kind != RowKind.Regular)
                lastColumn = 'N';

            data.Add(row);
            previous = kind;
        }

        worksheet.Element(Sheet + "dimension")!.SetAttributeValue("ref", $"A1:{Reference(lastColumn, rowNumber)}");
        if (merges.HasElements)
        {
            merges.SetAttributeValue("count", merges.Elements().Count());
            data.AddAfterSelf(merges);
        }
    }

    private static string Reference(char column, int row) => column + row.ToString(CultureInfo.InvariantCulture);

    private static void SetDate(XElement cell, DateOnly? date)
    {
        if (date is not { } value)
            return;

        // Excel's 1900 calendar reserves a serial number for the nonexistent 29 February 1900.
        if (value <= Epoch)
            SetText(cell, DateValidation.Format(value));
        else
            SetNumber(cell, value.DayNumber - Epoch.DayNumber + (value >= LeapBugCutoff ? 1 : 0));
    }

    private static void SetNumber(XElement cell, decimal? value)
    {
        if (value is { } number)
            cell.Add(new XElement(Sheet + "v", number.ToString(CultureInfo.InvariantCulture)));
    }

    private static void SetText(XElement cell, string? value)
    {
        if (string.IsNullOrEmpty(value))
            return;

        // Preserve literal Excel escape sequences and encode characters XML cannot carry directly.
        var escaped = new StringBuilder();
        foreach (var character in ExcelEscape.Replace(value, "_x005F_").EnumerateRunes())
        {
            if ((character.Value < 32 && character.Value is not (9 or 10)) || character.Value is 0xFFFE or 0xFFFF)
                escaped.Append(CultureInfo.InvariantCulture, $"_x{character.Value:X4}_");
            else
                escaped.Append(character.ToString());
        }

        cell.SetAttributeValue("t", "inlineStr");
        cell.Add(new XElement(Sheet + "is",
            new XElement(Sheet + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), escaped.ToString())));
    }

    private enum RowKind { Regular, Refund, Cancelled }
}
