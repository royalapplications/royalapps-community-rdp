# Getting Started

`RoyalApps.Community.Rdp.WinForms` can now run in two modes:

- `Embedded`: the existing ActiveX-hosted experience inside `RdpControl`.
- `External`: a generated `.rdp` file plus an external `mstsc.exe` or `mstscex.exe` process.

Requires Windows and .NET 10 or .NET 11. Building the repository requires the .NET 11 SDK.

## Install the Package

Install the package from NuGet first:

```powershell
Install-Package RoyalApps.Community.Rdp.WinForms
```

Or with the .NET CLI:

```bash
dotnet add package RoyalApps.Community.Rdp.WinForms
```

The package requires Devolutions.MsRdpEx's legacy COM interop because its public API and controls use the legacy MSTSC ActiveX types. Projects that configure MsRdpEx interop explicitly must use:

```xml
<PropertyGroup>
  <MsRdpExComInterop>Legacy</MsRdpExComInterop>
  <MsRdpExGeneratedWinForms>false</MsRdpExGeneratedWinForms>
</PropertyGroup>
```

The build fails with an actionable error if generated or disabled MsRdpEx interop is selected.

## Choose an embedded engine

Set `control.RdpConfiguration.Engine` before connecting. The choice applies to that control's next embedded connection.

| Engine | Behavior |
| --- | --- |
| `RdpEngine.Mstsc` | Default. Uses the Windows `mstscax.dll` control. |
| `RdpEngine.MsRdc` | Legacy compatibility. Uses `rdclientax.dll` if installed, otherwise falls back to MSTSC. Existing `UseMsRdc` callers keep this behavior. |
| `RdpEngine.IronRdp` | Experimental. Loads `ironrdpax.dll` directly and reports an error if unavailable. Requires an x64 or ARM64 process. |

For IronRDP, add the following property to the **host application's** project file. This opts into deploying the native DLL from the existing MsRdpEx package.

```xml
<PropertyGroup>
  <MsRdpExIronRdpAx>true</MsRdpExIronRdpAx>
</PropertyGroup>
```

Select the engine separately at runtime.

```csharp
using RoyalApps.Community.Rdp.WinForms.Configuration;

control.RdpConfiguration.Engine = RdpEngine.IronRdp;
```

The demo enables deployment for you. Choose **Embedded** and then **IronRDP (experimental)**.
The client version selects the ActiveX wrapper. Leave it on **Auto** or choose version 7–12 for IronRDP.
See the [engine limitations](./support-matrix.md#ironrdp-preview) before switching an existing profile.

### Certificate warnings

The library enables `Credentials.NetworkLevelAuthentication` and sets `Security.AuthenticationLevel` to `ServerAuthenticationRequired` by default for IronRDP.
The interactive demo asks the client to show its native warning if verification fails. To enable the same behavior in your application, set this before connecting.

```csharp
using RoyalApps.Community.Rdp.WinForms.Configuration.Connection;

control.RdpConfiguration.Security.AuthenticationLevel = AuthenticationLevel.PromptIfAuthenticationFails;
```

IronRDP checks the server name and certificate chain. A valid certificate needs no prompt.
If a warning appears, compare the SHA-256 fingerprint with one obtained from a trusted source before choosing **Continue**. Choose **Cancel** if you cannot verify it.
Leave **Don't ask me again** unchecked to accept only for this connection. For eligible errors, checking it saves a certificate exception for that host in the Windows Remote Desktop client store.

The [IronRDP dialog](https://github.com/Devolutions/IronRDP/blob/ironrdp-activex-v0.1.0/crates/ironrdp-activex/README.md#L577-L596) needs `TaskDialogIndirect` from Windows Common Controls v6.
Declare the [Common Controls v6 dependency](https://learn.microsoft.com/en-us/windows/win32/controls/cookbook-overview) in your application's manifest and reference it with `<ApplicationManifest>app.manifest</ApplicationManifest>` in the application project.
Launch the compiled `.exe` so Windows loads that manifest. Enabling WinForms visual styles alone may leave the native dialog unavailable, in which case IronRDP rejects the certificate.

To require successful verification in the demo, choose **Advanced Settings → Security → AuthenticationLevel → ServerAuthenticationRequired**.

Switching engines only changes defaults. If your application explicitly sets either option, that value still applies.
Review existing profiles before switching, especially if they set `NoAuthenticationOfServer`, which disables certificate verification in IronRDP.

## Basic Setup

Create the control and configure a basic embedded session:

```csharp
using RoyalApps.Community.Rdp.WinForms;
using RoyalApps.Community.Rdp.WinForms.Configuration;
using RoyalApps.Community.Rdp.WinForms.Configuration.Connection;

var control = new RdpControl
{
    Dock = DockStyle.Fill
};

control.RdpConfiguration.Server = "rdp.example.test";
control.RdpConfiguration.Credentials.Username = "alice";
control.RdpConfiguration.Credentials.Password = new SensitiveString("secret");
control.RdpConfiguration.SessionMode = RdpSessionMode.Embedded;

control.Connect();
```

Use external session mode:

```csharp
control.RdpConfiguration.SessionMode = RdpSessionMode.External;
control.RdpConfiguration.External.UseCredentialManager = true;
control.RdpConfiguration.External.KillProcessOnHostExit = true;

control.Connect();
```

RemoteApp example:

```csharp
control.RdpConfiguration.SessionMode = RdpSessionMode.External;
control.RdpConfiguration.RemoteApp.Enabled = true;
control.RdpConfiguration.RemoteApp.Program = "EXCEL";
control.RdpConfiguration.RemoteApp.Name = "Microsoft Excel";
control.RdpConfiguration.RemoteApp.CommandLine = "\"C:\\Docs\\Budget.xlsx\"";

control.Connect();
```

`RemoteApp` is supported for external sessions. `Program` remains the alternate-shell model for full desktop sessions.

RD Gateway PAA access-token example:

```csharp
control.RdpConfiguration.Gateway.GatewayUsageMethod = GatewayUsageMethod.Always;
control.RdpConfiguration.Gateway.GatewayHostname = "gateway.example.test";
control.RdpConfiguration.Gateway.GatewayUsername = "secureaccess";
control.RdpConfiguration.Gateway.GatewayAccessToken = new SensitiveString("secureaccess");
```

A non-empty token automatically uses explicit gateway settings and cookie-based authentication. Embedded mode requires ActiveX client version 9 or later. External mode writes the raw token into the temporary `.rdp` file.

For a quick overview of which settings are valid in each hosting mode, see [Support Matrix](./support-matrix.md).

Validation notes:

- `RemoteApp` and `Program` cannot be combined in one connection attempt.
- `External.SelectedMonitors` is rejected in embedded mode instead of being ignored.
- `RemoteApp` is rejected in embedded mode because the RemoteApp window is not truly hosted inside the control.
- A gateway access token requires an enabled gateway and a gateway hostname.

Security configuration notes:

- `RemoteCredentialGuard` is the higher-level option for redirecting authentication back to the local device.
- `RestrictedAdminMode` is the higher-level option for “connect without sending reusable credentials”.
- `DisableCredentialsDelegation`, `RedirectedAuthentication`, and `RestrictedLogon` are the low-level building blocks behind those modes.
- `AuthenticationServiceClass` is mainly for embedded ActiveX sessions that need a non-default SPN service class.

## Embedded RD Gateway Isolation

Starting with version 2.0.4, embedded Microsoft clients automatically load MsRdpEx hooks whenever `Gateway.GatewayUsageMethod` is not `Never`. This includes `Always`, `OnDemand`, `UseDefaultSettings`, and `BypassLocalAddresses`. Default gateway settings do not require an explicit hostname to activate hooks.

MsRdpEx 2026.9.21.0 enables gateway RPC binding isolation by default to address failures when opening a second simultaneous embedded gateway connection in the same process. Logging and session capture can remain disabled; gateway-only hook activation does not enable the new output presenter.

Isolation is process-wide. To disable it, set `MSRDPEX_GATEWAY_UNIQUE_BINDING=0` in the host process environment before MsRdpEx loads. The library honors this startup override without assigning `GatewayIsolationEnabled`. Existing bindings retain their behavior when the setting changes.

External sessions continue to select hook-based launching through `External.UseMsRdpExHooks`. See [External Mode](./external-mode.md) for launcher selection and deployment details.

## MsRdpEx Logging

For embedded Microsoft clients, set `LogEnabled`, `LogLevel`, and `LogFilePath` before connecting.

```csharp
control.RdpConfiguration.LogEnabled = true;
control.RdpConfiguration.LogLevel = "DEBUG";
control.RdpConfiguration.LogFilePath = @"C:\Logs\rdp.log";
control.Connect();
```

Logging is process-wide, so all controls should use the same configuration. A gateway-only connection with logging disabled leaves logging unconfigured, allowing a later connection attempt to enable it. MSRDC or capture initialization can establish the process-wide logging configuration even when logging is disabled.

Use `RdpControl.ConfigureProcessWideMsRdpExLogging` to change logging after initialization:

```csharp
RdpControl.ConfigureProcessWideMsRdpExLogging(
    enabled: true,
    level: "DEBUG",
    filePath: @"C:\Logs\rdp.log",
    logger: control.Logger);
```

To disable logging, call the same method with `enabled: false`; `level` and `filePath` may be `null`. An explicit process-wide configuration takes precedence over subsequent connection settings. After explicitly disabling logging, use this method to enable it again.
