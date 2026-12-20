using System;
using RoyalApps.Community.Rdp.WinForms.Configuration.Connection;

namespace RoyalApps.Community.Rdp.WinForms.Configuration.Internal;

internal static class RdpConfigurationValidator
{
    public static void ValidateForConnect(RdpConnectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ArgumentException.ThrowIfNullOrWhiteSpace(context.Configuration.Server, nameof(context.Configuration.Server));

        if (!Enum.IsDefined(context.Configuration.Engine))
            throw new ArgumentOutOfRangeException(nameof(context.Configuration.Engine));

        if (context.Configuration.Engine == RdpEngine.IronRdp)
            ValidateIronRdp(context);

        if (GatewayAuthenticationPolicy.UsesPluggableAuthentication(context.Configuration.Gateway))
        {
            if (context.Configuration.Gateway.GatewayUsageMethod == GatewayUsageMethod.Never)
                throw new InvalidOperationException("Gateway.GatewayUsageMethod must enable RD Gateway when Gateway.GatewayAccessToken is configured.");

            ArgumentException.ThrowIfNullOrWhiteSpace(
                context.Configuration.Gateway.GatewayHostname,
                "Gateway.GatewayHostname");
        }

        if (context.EffectiveRemoteApp.Enabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(context.EffectiveRemoteApp.Program, "RemoteApp.Program");

            if (!string.IsNullOrWhiteSpace(context.Configuration.Program.StartProgram) ||
                !string.IsNullOrWhiteSpace(context.Configuration.Program.WorkDir))
            {
                throw new InvalidOperationException("Program configuration cannot be combined with RemoteApp mode. Use RdpConfiguration.RemoteApp instead.");
            }
        }

        if (!context.IsEmbeddedMode)
            return;

        if (context.EffectiveRemoteApp.Enabled)
            throw new NotSupportedException("RemoteApp is only supported for external sessions. Embedded hosting cannot provide a production-ready embedded RemoteApp window.");

        if (!string.IsNullOrWhiteSpace(context.Configuration.External.SelectedMonitors))
            throw new NotSupportedException("Selected monitors are only supported for external sessions.");
    }

    private static void ValidateIronRdp(RdpConnectionContext context)
    {
        var configuration = context.Configuration;
        if (context.IsExternalMode)
            throw new NotSupportedException("IronRDP is available only for embedded sessions.");
        if (configuration.ClientVersion is not 0 and < 7)
            throw new NotSupportedException("IronRDP requires client version 7 or later. Select Auto or a supported version.");
        if (configuration.Connection.EnableRdsAadAuth)
            throw new NotSupportedException("IronRDP does not support Microsoft Entra ID authentication (EnableRdsAadAuth).");
        if (configuration.Performance.EnableHardwareMode)
            throw new NotSupportedException("IronRDP requires software presentation. Disable EnableHardwareMode.");
        if (configuration.Redirection.RedirectPointOfServiceDevices)
            throw new NotSupportedException("IronRDP does not support point-of-service device redirection.");
        if (!string.IsNullOrWhiteSpace(configuration.HyperV.Instance))
            throw new NotSupportedException("The Hyper-V connection profile requires the Microsoft RDP client.");

        var gateway = configuration.Gateway;
        if (GatewayAuthenticationPolicy.UsesPluggableAuthentication(gateway))
            throw new NotSupportedException("IronRDP does not support RD Gateway access-token authentication.");
        if (gateway.GatewayUsageMethod == GatewayUsageMethod.Never)
            return;

        // IronRDP's detect mode uses the gateway eagerly, unlike our direct-first OnDemand mode.
        if (gateway.GatewayUsageMethod != GatewayUsageMethod.Always)
            throw new NotSupportedException("IronRDP requires an explicit RD Gateway (Always) or a direct connection (Never).");
        ArgumentException.ThrowIfNullOrWhiteSpace(gateway.GatewayHostname, nameof(gateway.GatewayHostname));
        if (gateway.GatewayCredsSource is not (GatewayCredentialSource.UsernameAndPassword or
            GatewayCredentialSource.SmartCard or GatewayCredentialSource.ChooseLater))
            throw new NotSupportedException($"IronRDP does not support RD Gateway credential source {gateway.GatewayCredsSource}.");
        if (gateway.GatewayUserSelectedCredsSource != default)
            throw new NotSupportedException("IronRDP uses GatewayCredsSource and cannot apply GatewayUserSelectedCredsSource.");
    }
}
