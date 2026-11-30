using System.Globalization;
using System.Windows.Data;
using System.Windows.Controls;

namespace PaymentRegistry;

public sealed class AmountConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is decimal amount
            ? parameter switch
            {
                "Percent" => amount.ToString("0.##", culture) + "\u00a0%",
                "Whole" => amount.ToString("N0", culture) + "\u00a0₽",
                _ => amount.ToString("N2", culture)
            }
            : "";

    public object? ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        AmountValidation.TryRead(value as string, out var amount, parameter is "Percent" ? '%' : '₽')
            ? amount : Binding.DoNothing;
}

public sealed class DiscountValidation : ValidationRule
{
    public override ValidationResult Validate(object value, CultureInfo cultureInfo) =>
        AmountValidation.TryRead(value as string, out var discount, '%') && discount is >= 0m and <= 100m
            ? ValidationResult.ValidResult
            : new ValidationResult(false, "Введите процент от 0 до 100, до двух знаков после запятой.");
}

public sealed class AmountValidation : ValidationRule
{
    public override ValidationResult Validate(object value, CultureInfo cultureInfo) =>
        TryRead(value as string, out _)
            ? ValidationResult.ValidResult
            : new ValidationResult(false, "Введите сумму с точностью до двух знаков после запятой.");

    internal static bool TryRead(string? text, out decimal? amount, char suffix = '₽')
    {
        amount = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var number = text.Trim();
        if (number.EndsWith(suffix))
            number = number[..^1];
        number = number.Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", "").Replace(',', '.');
        var decimalPoint = number.IndexOf('.');
        if (decimalPoint >= 0 && (decimalPoint == number.Length - 1 || number.Length - decimalPoint - 1 > 2))
            return false;

        if (!decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var result))
            return false;

        amount = result;
        return true;
    }
}
