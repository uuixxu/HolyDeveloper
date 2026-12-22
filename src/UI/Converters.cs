using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace HolyDeveloper.UI
{
    public class InverseBoolVis : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => v is bool b && b ? Visibility.Collapsed : Visibility.Visible;
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    public class EmptyVis : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => v == null || (v is string s && s.Length == 0) ? Visibility.Collapsed : Visibility.Visible;
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    public class InverseBool : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => !(v is bool b && b);
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => !(v is bool b && b);
    }
}
