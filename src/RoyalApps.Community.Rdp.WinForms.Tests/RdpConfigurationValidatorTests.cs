using System;
using RoyalApps.Community.Rdp.WinForms.Configuration;
using RoyalApps.Community.Rdp.WinForms.Configuration.Connection;
using RoyalApps.Community.Rdp.WinForms.Configuration.Internal;
using Xunit;

namespace RoyalApps.Community.Rdp.WinForms.Tests;

public class RdpConfigurationValidatorTests
{
    [Fact]
    public void Engine_PreservesLegacyMsRdcSelection()
    {
        var configuration = new RdpClientConfiguration();
        Assert.Equal(RdpEngine.Mstsc, configuration.Engine);
        Assert.False(configuration.UseMsRdc);

        configuration.UseMsRdc = true;
#pragma warning disable CS0618 // Verify compatibility with the deprecated enum value.
        Assert.Equal(RdpEngine.MsRdc, configuration.Engine);
        configuration.UseMsRdc = false;
        Assert.Equal(RdpEngine.Mstsc, configuration.Engine);

        configuration.Engine = RdpEngine.MsRdc;
#pragma warning restore CS0618
        Assert.True(configuration.UseMsRdc);
        configuration.Engine = RdpEngine.IronRdp;
        Assert.False(configuration.UseMsRdc);
        // A serializer may apply the legacy boolean after the engine.
        configuration.UseMsRdc = false;
        Assert.Equal(RdpEngine.IronRdp, configuration.Engine);
    }

    [Fact]
    public void Engine_ChangesOnlyImplicitSecurityDefaults()
    {
        var configuration = new RdpClientConfiguration();
        Assert.False(configuration.Credentials.NetworkLevelAuthentication);
        Assert.Equal(AuthenticationLevel.NoAuthenticationOfServer, configuration.Security.AuthenticationLevel);

        configuration.Engine = RdpEngine.IronRdp;
        Assert.True(configuration.Credentials.NetworkLevelAuthentication);
        Assert.Equal(AuthenticationLevel.ServerAuthenticationRequired, configuration.Security.AuthenticationLevel);

        configuration.UseMsRdc = true;
        Assert.False(configuration.Credentials.NetworkLevelAuthentication);
        Assert.Equal(AuthenticationLevel.NoAuthenticationOfServer, configuration.Security.AuthenticationLevel);

        // An explicit choice can equal the old default and still has to survive engine changes.
        configuration.Credentials.NetworkLevelAuthentication = false;
        configuration.Security.AuthenticationLevel = AuthenticationLevel.NoAuthenticationOfServer;
        configuration.Engine = RdpEngine.IronRdp;
        Assert.False(configuration.Credentials.NetworkLevelAuthentication);
        Assert.Equal(AuthenticationLevel.NoAuthenticationOfServer, configuration.Security.AuthenticationLevel);

        configuration.Credentials = new();
        configuration.Security = new();
        Assert.True(configuration.Credentials.NetworkLevelAuthentication);
        Assert.Equal(AuthenticationLevel.ServerAuthenticationRequired, configuration.Security.AuthenticationLevel);

        configuration.Credentials.NetworkLevelAuthentication = true;
        configuration.Security.AuthenticationLevel = AuthenticationLevel.PromptIfAuthenticationFails;
        configuration.Engine = RdpEngine.Mstsc;
        Assert.True(configuration.Credentials.NetworkLevelAuthentication);
        Assert.Equal(AuthenticationLevel.PromptIfAuthenticationFails, configuration.Security.AuthenticationLevel);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(6)]
    public void IronRdp_RejectsWrappersThatCannotApplyGatewaySettings(int version)
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.invalid",
            Engine = RdpEngine.IronRdp,
            ClientVersion = version,
            Gateway = { GatewayUsageMethod = GatewayUsageMethod.Always, GatewayHostname = "gateway.example.invalid" }
        };
        var error = Assert.Throws<NotSupportedException>(() => RdpConnectionContextFactory.Create(configuration));
        Assert.Contains("version 7 or later", error.Message);

        configuration.Engine = RdpEngine.Mstsc;
        configuration.ClientVersion = 2;
        Assert.Equal(2, RdpConnectionContextFactory.Create(configuration).Configuration.ClientVersion);
    }

    [Fact]
    public void IronRdp_RejectsUnsupportedOptionsBeforeActivation()
    {
        static void Reject(Action<RdpClientConfiguration> configure, string expectedMessage)
        {
            var configuration = new RdpClientConfiguration { Server = "rdp.example.test", Engine = RdpEngine.IronRdp };
            configure(configuration);
            var error = Assert.Throws<NotSupportedException>(() => RdpConnectionContextFactory.Create(configuration));
            Assert.Contains(expectedMessage, error.Message);
        }

        Reject(c => c.SessionMode = RdpSessionMode.External, "embedded");
        Reject(c => c.Connection.EnableRdsAadAuth = true, "EnableRdsAadAuth");
        Reject(c => c.Performance.EnableHardwareMode = true, "EnableHardwareMode");
        Reject(c => c.Redirection.RedirectPointOfServiceDevices = true, "point-of-service");
        Reject(c => c.HyperV.Instance = "test", "Hyper-V");
        Reject(c => c.Gateway.GatewayAccessToken = new SensitiveString("test"), "access-token");
        Reject(c => c.Gateway.GatewayUsageMethod = GatewayUsageMethod.OnDemand, "explicit RD Gateway");
        Reject(c =>
        {
            c.Gateway.GatewayUsageMethod = GatewayUsageMethod.Always;
            c.Gateway.GatewayHostname = "gateway.example.test";
            c.Gateway.GatewayCredsSource = GatewayCredentialSource.UseLoggedOnUserCredentials;
        }, "credential source");
    }

    [Fact]
    public void Create_Throws_WhenEmbeddedModeUsesSelectedMonitors()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            SessionMode = RdpSessionMode.Embedded
        };
        configuration.External.SelectedMonitors = "0,1";

        Assert.Throws<NotSupportedException>(() => RdpConnectionContextFactory.Create(configuration));
    }

    [Fact]
    public void Create_Throws_WhenEmbeddedModeUsesRemoteApp()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            SessionMode = RdpSessionMode.Embedded,
            RemoteApp =
            {
                Enabled = true,
                Program = "EXCEL"
            }
        };

        Assert.Throws<NotSupportedException>(() => RdpConnectionContextFactory.Create(configuration));
    }

    [Fact]
    public void Create_Throws_WhenProgramAndRemoteAppAreCombined()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            SessionMode = RdpSessionMode.External,
            RemoteApp =
            {
                Enabled = true,
                Program = "EXCEL"
            },
            Program =
            {
                StartProgram = "pwsh.exe"
            }
        };

        Assert.Throws<InvalidOperationException>(() => RdpConnectionContextFactory.Create(configuration));
    }

    [Fact]
    public void Create_Allows_ExternalModeWithSelectedMonitors()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            SessionMode = RdpSessionMode.External,
            Display =
            {
                UseMultimon = true
            }
        };
        configuration.External.SelectedMonitors = "0,1";

        var context = RdpConnectionContextFactory.Create(configuration);

        Assert.True(context.IsExternalMode);
        Assert.Equal("0,1", context.Configuration.External.SelectedMonitors);
    }

    [Fact]
    public void Create_Allows_ExternalModeWithRemoteApp()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            SessionMode = RdpSessionMode.External,
            RemoteApp =
            {
                Enabled = true,
                Program = "EXCEL"
            }
        };

        var context = RdpConnectionContextFactory.Create(configuration);

        Assert.True(context.IsExternalMode);
        Assert.True(context.EffectiveRemoteApp.Enabled);
        Assert.Equal("EXCEL", context.EffectiveRemoteApp.Program);
    }

    [Fact]
    public void Create_Allows_EmbeddedModeWithProgram()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            SessionMode = RdpSessionMode.Embedded,
            Program =
            {
                StartProgram = "pwsh.exe",
                WorkDir = "C:\\"
            }
        };

        var context = RdpConnectionContextFactory.Create(configuration);

        Assert.True(context.IsEmbeddedMode);
        Assert.Equal("pwsh.exe", context.Configuration.Program.StartProgram);
        Assert.Equal("C:\\", context.Configuration.Program.WorkDir);
    }

    [Fact]
    public void Create_Throws_WhenAccessTokenIsConfiguredWithoutGatewayUsage()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            Gateway =
            {
                GatewayHostname = "gateway.example.test",
                GatewayAccessToken = new SensitiveString("secureaccess")
            }
        };

        Assert.Throws<InvalidOperationException>(() => RdpConnectionContextFactory.Create(configuration));
    }

    [Fact]
    public void Create_Throws_WhenAccessTokenIsConfiguredWithoutGatewayHostname()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            Gateway =
            {
                GatewayUsageMethod = GatewayUsageMethod.Always,
                GatewayAccessToken = new SensitiveString("secureaccess")
            }
        };

        Assert.ThrowsAny<ArgumentException>(() => RdpConnectionContextFactory.Create(configuration));
    }

    [Fact]
    public void Create_AllowsEmptyAccessTokenWithoutGatewayConfiguration()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            Gateway =
            {
                GatewayAccessToken = new SensitiveString(string.Empty)
            }
        };

        var context = RdpConnectionContextFactory.Create(configuration);

        Assert.True(context.IsEmbeddedMode);
    }
}
