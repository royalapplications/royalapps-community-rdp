using System.ComponentModel;

namespace RoyalApps.Community.Rdp.WinForms.Configuration.Connection;

/// <summary>
/// The credential configuration used to log on to the remote desktop session.
/// </summary>
[TypeConverter(typeof(ExpandableObjectConverter))]
public class CredentialConfiguration : ExpandableObjectConverter
{
    private bool? _networkLevelAuthentication;
    internal RdpEngine DefaultEngine { get; set; }

    internal bool GetNetworkLevelAuthentication(RdpEngine engine) =>
        _networkLevelAuthentication ?? (engine == RdpEngine.IronRdp);

    /// <summary>
    /// Specifies the user name logon credential.
    /// </summary>
    /// <seealso>
    ///     <cref>https://docs.microsoft.com/en-us/windows/win32/termserv/imstscax-username</cref>
    /// </seealso>
    public string? Username { get; set; }

    /// <summary>
    /// Specifies the domain to which the current user logs on.
    /// </summary>
    /// <seealso>
    ///     <cref>https://docs.microsoft.com/en-us/windows/win32/termserv/imstscax-domain</cref>
    /// </seealso>
    public string? Domain { get; set; }

    /// <summary>
    /// Sets the Remote Desktop ActiveX control password in plaintext format.
    /// The password is passed to the server in the safely encrypted RDP communications channel. After a plaintext password is set, it cannot be retrieved in plaintext format.
    /// </summary>
    /// <seealso>
    ///     <cref>https://docs.microsoft.com/en-us/windows/win32/termserv/imstscnonscriptable-cleartextpassword</cref>
    /// </seealso>
    [PasswordPropertyText(true)]
    [TypeConverter(typeof(SensitiveStringConverter))]
    public SensitiveString? Password { get; set; }

    /// <summary>
    /// Specifies whether the Credential Security Service Provider (CredSSP) is enabled for this connection.
    /// This maps to NLA/CredSSP support for both embedded and external sessions.
    /// Defaults to enabled for IronRDP and disabled for Microsoft clients.
    /// </summary>
    /// <seealso>
    ///     <cref>https://docs.microsoft.com/en-us/windows/win32/termserv/imsrdpclientadvancedsettings6-enablecredsspsupport</cref>
    /// </seealso>
    public bool NetworkLevelAuthentication
    {
        get => GetNetworkLevelAuthentication(DefaultEngine);
        set => _networkLevelAuthentication = value;
    }

    /// <summary>
    /// Indicates that the password contains a smart card personal identification number (PIN). Minimum required RDP Version 6 or higher.
    /// Experimental feature!
    /// </summary>
    public bool PasswordContainsSmartCardPin { get; set; }

    /// <summary>
    /// Returns an empty string so this configuration group appears as a blank expandable node in PropertyGrid-style editors.
    /// </summary>
    /// <returns>An empty string.</returns>
    public override string ToString()
    {
        return string.Empty;
    }
}
