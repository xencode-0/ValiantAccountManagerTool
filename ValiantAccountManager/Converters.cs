using System.Globalization;
using System.Windows.Data;

namespace ValiantAccountManager;

/// <summary>Lets a group of radio buttons bind to one integer (the radio's ConverterParameter is its number).</summary>
public sealed class IndexMatchConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int i && parameter is string s && i.ToString() == s;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true && parameter is string s && int.TryParse(s, out var n) ? n : Binding.DoNothing;
}
