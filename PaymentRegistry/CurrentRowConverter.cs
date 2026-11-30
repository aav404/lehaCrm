using System.Globalization;
using System.Windows.Data;

namespace PaymentRegistry;

public sealed class CurrentRowConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [Invoice row, Invoice current] && ReferenceEquals(row, current);

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
