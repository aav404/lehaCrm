using System.Globalization;
using System.Windows.Controls;

namespace PaymentRegistry;

public sealed class DateValidation : ValidationRule
{
    private static readonly string[] Formats = ["d.M.yyyy", "yyyy-MM-dd"];

    public override ValidationResult Validate(object value, CultureInfo cultureInfo) =>
        TryRead(value as string, 2000, out _)
            ? ValidationResult.ValidResult
            : new ValidationResult(false, "Введите дату в формате ДД.ММ или ДД.ММ.ГГГГ.");

    internal static string Format(DateOnly? date) => date?.ToString("dd.MM", CultureInfo.InvariantCulture) ?? "";

    internal static DateOnly? Parse(string? text, DateOnly? previous)
    {
        var year = previous?.Year ?? DateTime.Today.Year;
        return TryRead(text, year, out var date)
            ? date
            : throw new ArgumentException($"Для {year} года такой даты нет. Укажите день, месяц и год.");
    }

    private static bool TryRead(string? text, int year, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var input = text.Trim().Replace(',', '.');
        var withYear = $"{input}.{year.ToString("D4", CultureInfo.InvariantCulture)}";
        if (!DateOnly.TryParseExact(input, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var result) &&
            !DateOnly.TryParseExact(withYear, "d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
            return false;

        date = result;
        return true;
    }
}
