using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Windows.Win32;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MsRdpEx;
using RoyalApps.Community.Rdp.WinForms.Configuration;
using RoyalApps.Community.Rdp.WinForms.Configuration.Connection;
using RoyalApps.Community.Rdp.WinForms.Controls.ActiveX;
using RoyalApps.Community.Rdp.WinForms.Controls.Clients;
using RoyalApps.Community.Rdp.WinForms.Controls.Internal;
using Xunit;

namespace RoyalApps.Community.Rdp.WinForms.Tests;

public class RdpControlInitializationTests
{
    [Theory]
    [InlineData(false, false, 0, 0, 1280, 800)]
    [InlineData(true, false, 1600, 900, 1600, 900)]
    [InlineData(false, true, 0, 0, 1024, 640)]
    public void IronRdp_ConfiguresNativeControlBeforeConnect(
        bool useGatewayAndCapture, bool localScaling, int width, int height, int expectedWidth, int expectedHeight)
    {
        RunOnSta(() =>
        {
            using var control = new RdpControl { Width = 1280, Height = 800, EnableSessionCapture = useGatewayAndCapture };
            var configuration = control.RdpConfiguration;
            configuration.Engine = RdpEngine.IronRdp;
            configuration.Server = "rdp.example.invalid";
            configuration.Display.DesktopWidth = width;
            configuration.Display.DesktopHeight = height;
            configuration.Display.UseLocalScaling = localScaling;
            if (localScaling)
            {
                configuration.Display.AutoScaling = false;
                configuration.Display.InitialZoomLevel = 125;
            }
            if (useGatewayAndCapture)
            {
                configuration.Gateway.GatewayUsageMethod = GatewayUsageMethod.Always;
                configuration.Gateway.GatewayHostname = "gateway.example.invalid";
                configuration.Input.RelativeMouseMode = false;
                configuration.Connection.DisableUdpTransport = true;
                configuration.Connection.KdcProxyUrl = "https://kdc.example.invalid/KdcProxy";
            }

            // Stop at the public pre-connect event so the test never needs a server.
            control.RdpClientConfigured += (_, _) => throw new OperationCanceledException();
            if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
            {
                Assert.Throws<PlatformNotSupportedException>(control.Connect);
                return;
            }

            Assert.Throws<OperationCanceledException>(control.Connect);
            var client = Assert.IsAssignableFrom<IRdpClient>(control.RdpClient);
            Assert.Equal("ironrdp", client.AxName);
            Assert.True(string.IsNullOrEmpty(client.RdpExDll));
            Assert.Equal(configuration.Server, client.Server);
            Assert.True(client.NetworkLevelAuthentication);
            Assert.Equal(AuthenticationLevel.ServerAuthenticationRequired, client.AuthenticationLevel);
            Assert.Equal(expectedWidth, client.DesktopWidth);
            Assert.Equal(expectedHeight, client.DesktopHeight);
            Assert.Equal(width, configuration.Display.DesktopWidth);
            Assert.Equal(height, configuration.Display.DesktopHeight);
            Assert.Equal(configuration.Input.RelativeMouseMode, client.GetProperty<bool>(RdpProperties.AllowRelativeMouseMode));
            Assert.Equal(configuration.Connection.DisableUdpTransport, client.DisableUdpTransport);
            if (useGatewayAndCapture)
            {
                Assert.Equal(configuration.Connection.KdcProxyUrl, client.KdcProxyUrl);
                Assert.Equal(GatewayUsageMethod.Always, client.GatewayUsageMethod);
                Assert.Equal(configuration.Gateway.GatewayHostname, client.GatewayHostname);
            }

            var instance = RdpInstance.FromOcx(client.GetOcx()!);
            Assert.NotEqual(Guid.Empty, instance.SessionId);
            Assert.Equal(useGatewayAndCapture, instance.OutputMirrorEnabled);
            AssertIronRdpClickRouting(client);
        });
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(7, true)]
    public void IronRdp_InitializesUnderHiddenParent(int version, bool overrideDefaults)
    {
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
            return;

        RunOnSta(() =>
        {
            using var form = new Form();
            using var control = new RdpControl { Width = 1280, Height = 800 };
            form.Controls.Add(control);
            var configuration = control.RdpConfiguration;
            configuration.Engine = RdpEngine.IronRdp;
            configuration.ClientVersion = version;
            configuration.Server = "rdp.example.invalid";
            configuration.Credentials.Username = "test";
            configuration.Gateway.GatewayUsageMethod = GatewayUsageMethod.Always;
            configuration.Gateway.GatewayHostname = "gateway.example.invalid";
            if (overrideDefaults)
            {
                configuration.Credentials.NetworkLevelAuthentication = false;
                configuration.Security.AuthenticationLevel = AuthenticationLevel.PromptIfAuthenticationFails;
            }
            else
            {
                // A Microsoft profile sharing settings must not change this connection's policy.
                _ = new RdpClientConfiguration { Security = configuration.Security, Credentials = configuration.Credentials };
            }

            control.RdpClientConfigured += (_, _) => throw new OperationCanceledException();
            Assert.Throws<OperationCanceledException>(control.Connect);
            var client = Assert.IsAssignableFrom<IRdpClient>(control.RdpClient);
            Assert.False(form.Visible);
            Assert.False(control.Visible);
            Assert.True(((Control)client).IsHandleCreated);
            Assert.Equal(!overrideDefaults, client.NetworkLevelAuthentication);
            Assert.Equal(overrideDefaults ? AuthenticationLevel.PromptIfAuthenticationFails
                : AuthenticationLevel.ServerAuthenticationRequired, client.AuthenticationLevel);
            Assert.Equal(GatewayUsageMethod.Always, client.GatewayUsageMethod);
            Assert.Equal(configuration.Gateway.GatewayHostname, client.GatewayHostname);
        });
    }

    [Fact]
    public void Version2_DoesNotLogUnsupportedGatewayPassword()
    {
        RunOnSta(() =>
        {
            const string marker = "synthetic-gateway-test";
            var logger = new RecordingLogger();
            using var client = new RdpClient2 { Logger = logger };
            client.GatewayPassword = marker;
            var message = Assert.Single(logger.Messages);
            Assert.Contains(nameof(client.GatewayPassword), message);
            Assert.DoesNotContain(marker, message);
            Assert.DoesNotContain(marker, logger.PropertyValues);
        });
    }

    [Fact]
    public void Demo_UsesNativeCertificateWarningAndHonorsStrictOverride()
    {
        RunOnSta(() =>
        {
            using var control = Demo.RdpForm.CreateDemoControl();
            var configuration = control.RdpConfiguration;
            configuration.Server = "rdp.example.invalid";
            using var engines = new ComboBox();
            using var versions = new ComboBox();
            Demo.RdpForm.BindEngineSelection(engines, versions, configuration);
            engines.SelectedItem = RdpEngine.IronRdp;
            Assert.Equal(AuthenticationLevel.PromptIfAuthenticationFails, configuration.Security.AuthenticationLevel);

            if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
                return;

            // Stop before any network activity and check the actual ActiveX setting.
            control.RdpClientConfigured += (_, _) => throw new OperationCanceledException();
            Assert.Throws<OperationCanceledException>(control.Connect);
            Assert.Equal(AuthenticationLevel.PromptIfAuthenticationFails, control.RdpClient!.AuthenticationLevel);

            configuration.Security.AuthenticationLevel = AuthenticationLevel.ServerAuthenticationRequired;
            engines.SelectedItem = RdpEngine.Mstsc;
            engines.SelectedItem = RdpEngine.IronRdp;
            Assert.Equal(AuthenticationLevel.ServerAuthenticationRequired, configuration.Security.AuthenticationLevel);
            Assert.Throws<OperationCanceledException>(control.Connect);
            Assert.Equal(AuthenticationLevel.ServerAuthenticationRequired, control.RdpClient!.AuthenticationLevel);
        });
    }

    [Fact]
    public void Demo_GridRefreshPreservesEngineAndExcludesVersion2ForIronRdp()
    {
        RunOnSta(() =>
        {
            var configuration = new RdpClientConfiguration { ClientVersion = 2 };
            using var engines = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            using var versions = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            Demo.RdpForm.BindEngineSelection(engines, versions, configuration);
            engines.SelectedItem = RdpEngine.Mstsc;
            versions.SelectedItem = "2";
            engines.SelectedItem = RdpEngine.IronRdp;

            // An unrelated property edit causes the grid to refresh the selectors from the model.
            configuration.Port = 3390;
            engines.SelectedItem = configuration.Engine;
            Assert.Equal(RdpEngine.IronRdp, engines.SelectedItem);
            Assert.Equal(0, configuration.ClientVersion);
            Assert.Equal("Auto", versions.SelectedItem);
            Assert.False(versions.Items.Contains("2"));

            versions.SelectedItem = "7";
            engines.SelectedItem = RdpEngine.Mstsc;
            Assert.True(versions.Items.Contains("2"));
            engines.SelectedItem = RdpEngine.IronRdp;
            Assert.Equal("7", versions.SelectedItem);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Demo_ClosingSettingsAllowsReuseAndDoesNotBlockOwnerClose(bool reopen)
    {
        RunOnSta(() =>
        {
            using var owner = new Form();
            using var settings = Demo.RdpForm.CreateSettingsForm(owner);
            settings.ShowInTaskbar = false;
            settings.Opacity = 0;
            _ = owner.Handle; // Exercise the WinForms close sequence without displaying the owner.

            settings.Show();
            settings.Close();
            Assert.False(settings.Visible);
            Assert.False(settings.IsDisposed);
            if (reopen)
            {
                settings.Show();
                Assert.True(settings.Visible);
            }

            owner.Close();
            Assert.True(owner.IsDisposed);
            Assert.True(settings.IsDisposed);
        });
    }

    private static void RunOnSta(Action test)
    {
        Exception? testException = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception ex)
            {
                testException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "WinForms regression test timed out.");
        if (testException is not null)
            ExceptionDispatchInfo.Capture(testException).Throw();
    }

    private static void AssertIronRdpClickRouting(IRdpClient client)
    {
        int clicks = 0;
        client.OnClientAreaClicked += (_, _) => clicks++;
        var activation = Message.Create(client.Handle, (int)PInvoke.WM_MOUSEACTIVATE, IntPtr.Zero, IntPtr.Zero);
        var press = Message.Create(client.Handle, (int)PInvoke.WM_LBUTTONDOWN, IntPtr.Zero, IntPtr.Zero);

        // The host can coalesce its own notifications, but both messages must reach the renderer.
        Assert.False(MessageFilter.Filter(client, ref activation));
        Assert.False(MessageFilter.Filter(client, ref press));
        Assert.Equal(0, clicks);
        Application.DoEvents();
        Assert.Equal(1, clicks);

        Assert.False(MessageFilter.Filter(client, ref press));
        Application.DoEvents();
        Assert.Equal(2, clicks);

        client.DisableClickDetection = true;
        Assert.False(MessageFilter.Filter(client, ref press));
        Application.DoEvents();
        Assert.Equal(2, clicks);
    }

    [Fact]
    public void GatewayOnlyInitialization_AllowsLoggingOnReconnect_AndHonorsExplicitDisable()
    {
        Exception? testException = null;
        var thread = new Thread(() =>
        {
            try
            {
                var logger = new RecordingLogger();
                using var rdpControl = new RdpControl { Logger = logger };
                rdpControl.RdpConfiguration.Server = "rdp.example.test";
                rdpControl.RdpConfiguration.ClientVersion = 8;
                rdpControl.RdpConfiguration.Gateway.GatewayUsageMethod = GatewayUsageMethod.Always;
                rdpControl.RdpConfiguration.Gateway.GatewayHostname = "gateway.example.test";
                // Unsupported PAA stops initialization after hook/log setup, before any network connection.
                rdpControl.RdpConfiguration.Gateway.GatewayAccessToken = new SensitiveString("secureaccess");
                // Use the Windows null device: assert configuration without retaining native log files.
                rdpControl.RdpConfiguration.LogFilePath = Path.Combine(Path.GetTempPath(), "NUL");

                Assert.Contains("version 9 or later", Assert.Throws<NotSupportedException>(rdpControl.Connect).Message);
                Assert.Empty(logger.LoggingConfigurations);
                rdpControl.Disconnect();

                rdpControl.RdpConfiguration.LogEnabled = true;
                Assert.Contains("version 9 or later", Assert.Throws<NotSupportedException>(rdpControl.Connect).Message);
                rdpControl.Disconnect();
                Assert.Single(logger.LoggingConfigurations);

                // Explicit process-wide disable must remain authoritative on reconnect.
                RdpControl.ConfigureProcessWideMsRdpExLogging(false, null, null, NullLogger.Instance);

                Assert.Contains("version 9 or later", Assert.Throws<NotSupportedException>(rdpControl.Connect).Message);
                Assert.Single(logger.LoggingConfigurations);
            }
            catch (Exception ex)
            {
                testException = ex;
            }
            finally
            {
                try
                {
                    RdpControl.ConfigureProcessWideMsRdpExLogging(false, null, null, NullLogger.Instance);
                }
                catch (Exception ex)
                {
                    testException ??= ex;
                }
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA logging regression test did not complete within 30 seconds.");
        if (testException is not null)
            ExceptionDispatchInfo.Capture(testException).Throw();
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> LoggingConfigurations { get; } = [];
        public List<string> Messages { get; } = [];
        public List<object?> PropertyValues { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            Messages.Add(message);
            if (state is IEnumerable<KeyValuePair<string, object?>> properties)
                PropertyValues.AddRange(properties.Select(p => p.Value));
            if (message.StartsWith("Configured process-wide MsRdpEx logging:", StringComparison.Ordinal))
                LoggingConfigurations.Add(message);
        }
    }

    [Fact]
    public void Connect_CleansUpActiveXClient_WhenPaaIsUnsupported()
    {
        Exception? testException = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var rdpControl = new RdpControl();
                rdpControl.RdpConfiguration.Server = "rdp.example.test";
                rdpControl.RdpConfiguration.ClientVersion = 8;
                rdpControl.RdpConfiguration.Gateway.GatewayUsageMethod = GatewayUsageMethod.Always;
                rdpControl.RdpConfiguration.Gateway.GatewayHostname = "gateway.example.test";
                rdpControl.RdpConfiguration.Gateway.GatewayAccessToken = new SensitiveString("secureaccess");

                var exception = Assert.Throws<NotSupportedException>(rdpControl.Connect);

                Assert.Contains("version 9 or later", exception.Message, StringComparison.Ordinal);
                Assert.Null(rdpControl.RdpClient);
                Assert.DoesNotContain(
                    rdpControl.Controls.Cast<Control>(),
                    control => control is IRdpClient);
            }
            catch (Exception ex)
            {
                testException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA regression test did not complete within 30 seconds.");
        if (testException is not null)
            ExceptionDispatchInfo.Capture(testException).Throw();
    }
}
