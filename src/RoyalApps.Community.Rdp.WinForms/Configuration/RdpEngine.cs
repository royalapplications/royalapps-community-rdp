using System;

namespace RoyalApps.Community.Rdp.WinForms.Configuration;

/// <summary>
/// Selects the ActiveX implementation for an embedded RDP session.
/// </summary>
public enum RdpEngine
{
    /// <summary>Use the Windows inbox Remote Desktop control (mstscax.dll). This is the default.</summary>
    Mstsc,

    /// <summary>Deprecated. Use the legacy Microsoft Remote Desktop client when installed, otherwise use MSTSC.</summary>
    [Obsolete("MSRDC is deprecated. Use RdpEngine.Mstsc or RdpEngine.IronRdp instead.")]
    MsRdc,

    /// <summary>
    /// Use the experimental IronRDP control on x64 or ARM64. The host application must
    /// deploy ironrdpax.dll by setting <c>MsRdpExIronRdpAx</c> to <c>true</c>.
    /// </summary>
    IronRdp
}
