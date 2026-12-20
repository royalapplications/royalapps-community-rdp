using System;
using System.ComponentModel;
using System.Globalization;

namespace RoyalApps.Community.Rdp.WinForms.Configuration;

// Keep TypeConverter's default string conversion so PropertyGrid displays and
// exposes only SensitiveString.ToString() through accessibility and copy operations.
internal class SensitiveStringConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object? value) =>
        value switch
        {
            null or "" => null,
            string text => new SensitiveString(text),
            _ => base.ConvertFrom(context, culture, value)
        };
}
