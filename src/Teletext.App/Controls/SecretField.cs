using System.Windows;
using System.Windows.Controls;

namespace Teletext.App.Controls;

/// <summary>
/// Two-way binding for a PasswordBox, which WPF leaves out on purpose. The secret lives in the
/// view model only while the service panel is open, then goes to settings sealed with DPAPI.
/// </summary>
public static class SecretField
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(string), typeof(SecretField),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    private static readonly DependencyProperty IsHookedProperty = DependencyProperty.RegisterAttached(
        "IsHooked", typeof(bool), typeof(SecretField));

    public static string GetValue(DependencyObject element) => (string)element.GetValue(ValueProperty);

    public static void SetValue(DependencyObject element, string value) => element.SetValue(ValueProperty, value);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox box)
        {
            return;
        }

        if (!(bool)box.GetValue(IsHookedProperty))
        {
            box.SetValue(IsHookedProperty, true);
            box.PasswordChanged += (_, _) => SetValue(box, box.Password);
        }

        var text = e.NewValue as string ?? "";
        if (box.Password != text)
        {
            box.Password = text;
        }
    }
}
