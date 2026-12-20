using System;
using System.ComponentModel;
using RoyalApps.Community.Rdp.WinForms.Configuration;
using RoyalApps.Community.Rdp.WinForms.Configuration.Connection;
using Xunit;

namespace RoyalApps.Community.Rdp.WinForms.Tests;

public class SensitiveStringConverterTests
{
    [Theory]
    [InlineData(typeof(CredentialConfiguration), nameof(CredentialConfiguration.Password))]
    [InlineData(typeof(GatewayConfiguration), nameof(GatewayConfiguration.GatewayPassword))]
    [InlineData(typeof(GatewayConfiguration), nameof(GatewayConfiguration.GatewayAccessToken))]
    public void PropertyGrid_MasksDisplayTextAndAllowsReplacementAndClearing(Type configurationType, string propertyName)
    {
        var configuration = Activator.CreateInstance(configurationType)!;
        var property = TypeDescriptor.GetProperties(configuration)[propertyName]!;
        Assert.True(property.Attributes.Contains(PasswordPropertyTextAttribute.Yes));
        var converter = property.Converter;
        Assert.True(converter.CanConvertTo(typeof(string)));
        Assert.True(converter.CanConvertFrom(typeof(string)));

        foreach (var input in new[] { "first test value", "replacement" })
        {
            property.SetValue(configuration, converter.ConvertFromString(input));
            var stored = Assert.IsType<SensitiveString>(property.GetValue(configuration));
            Assert.Equal("****", converter.ConvertToString(stored));
            Assert.Equal(input, stored.GetValue());
        }

        property.SetValue(configuration, converter.ConvertFromString(string.Empty));
        Assert.Null(property.GetValue(configuration));
        Assert.Equal(string.Empty, converter.ConvertToString(property.GetValue(configuration)));
    }
}
