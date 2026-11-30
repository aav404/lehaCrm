using System.Windows;

namespace PaymentRegistry;

public partial class BulkEditWindow : Window
{
    private readonly Action<string> _apply;
    private readonly bool _status;

    public BulkEditWindow(string column, bool status, int count, Action<string> apply)
    {
        _apply = apply;
        _status = status;
        InitializeComponent();
        Title = $"Изменить «{column}»";
        Scope.Text = $"Выбрано строк: {count}";
        if (status)
        {
            Input.Visibility = Visibility.Collapsed;
            Statuses.Visibility = Visibility.Visible;
        }
        Loaded += (_, _) => { if (status) Statuses.Focus(); else Input.Focus(); };
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        try
        {
            var value = _status ? Statuses.SelectedValue as string ?? throw new ArgumentException("Выберите статус.") : Input.Text;
            _apply(value);
            DialogResult = true;
        }
        catch (ArgumentException error)
        {
            ErrorMessage.Text = error.Message;
        }
    }
}
