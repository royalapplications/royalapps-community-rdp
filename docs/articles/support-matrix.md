# Support Matrix

`RoyalApps.Community.Rdp.WinForms` uses one shared `RdpClientConfiguration` model, but not every option is supported by both hosting modes.

The matrix describes Microsoft clients. The experimental IronRDP engine has the following additional constraints.

## IronRDP preview

- Choose [IronRDP](./getting-started.md#choose-an-embedded-engine) for embedded desktop sessions on Windows x64 or ARM64. External mode and RemoteApp continue to use Microsoft clients.
- Use `ClientVersion = 0` (Auto) or versions 7–12. IronRDP excludes the version 2 wrapper because it cannot apply RD Gateway and server authentication settings.
- Use a direct connection or specify `GatewayUsageMethod.Always` with a gateway hostname. Use `GatewayCredsSource` to select username and password, smart card, or `ChooseLater`. Leave `GatewayUserSelectedCredsSource` at its default. This integration does not support gateway access tokens or direct-first gateway fallback.
- Microsoft Entra authentication (`EnableRdsAadAuth`), hardware presentation, point-of-service device redirection and the library's Hyper-V profile require a Microsoft client.
- `Input.RelativeMouseMode` enables the IronRDP relative pointer toggle when negotiated by the server. IronRDP handles output mirroring directly. Microsoft presenter hooks, gateway isolation and MsRdpEx native logging settings do not apply.

See the [IronRDP ActiveX documentation](https://github.com/Devolutions/IronRDP/blob/ironrdp-activex-v0.1.0/crates/ironrdp-activex/README.md) for additional protocol and ActiveX limitations.

## Feature Matrix

| Feature / setting | Embedded | External | Notes |
| --- | --- | --- | --- |
| Full desktop session | Yes | Yes | The baseline session model in both modes. |
| `Program` alternate shell | Yes | Yes | Desktop-session only. Cannot be combined with `RemoteApp`. |
| `RemoteApp` | No | Yes | Embedded mode rejects it during validation. |
| `Display.UseMultimon` | Yes | Yes | Embedded uses the ActiveX client property; external writes `use multimon`. |
| `Input.IgnoreServerGeneratedMouseMoves` | Yes | No | Set before connecting to ignore server pointer position updates for the entire session. Applies to Microsoft and IronRDP ActiveX controls that support this setting. |
| `External.SelectedMonitors` | No | Yes | External-only monitor targeting via `selectedmonitors`. |
| `Connection.EnableRdsAadAuth` | Yes | Yes | Embedded requires the host executable's Windows 10/11 `supportedOS` manifest; external writes `enablerdsaadauth` and uses the `mstsc.exe` manifest. |
| `Gateway.GatewayAccessToken` | Yes | Yes | Uses RD Gateway PAA. Embedded requires ActiveX client version 9 or later and a DPAPI-protected cookie; external writes `gatewayaccesstoken` to the temporary `.rdp` file. |
| RD Gateway RPC binding isolation | Automatic with gateway usage | Requires MsRdpEx | Embedded hooks activate whenever gateway usage is not `Never`, independently of logging or capture. External mode requires `External.UseMsRdpExHooks` and a launcher using MsRdpEx 2026.9.21.0 or later. Isolation is process-wide and enabled by default unless overridden at startup. |
| `Security.AuthenticationServiceClass` | Yes | No | Embedded-only ActiveX setting. It is not written to generated external `.rdp` files. |
| `Security.DisableCredentialsDelegation` | Yes | Limited | External support requires `External.UseMsRdpExHooks`. |
| `Security.RedirectedAuthentication` | Yes | Limited | External support requires `External.UseMsRdpExHooks`. |
| `Security.RestrictedLogon` | Yes | Limited | External support requires `External.UseMsRdpExHooks`. |
| `Security.RemoteCredentialGuard` | Yes | Limited | External support is only effective when the low-level flags are written through MsRdpEx hooks. |
| `Security.RestrictedAdminMode` | Yes | Limited | External support is only effective when the low-level flags are written through MsRdpEx hooks. |
| Zoom / smart sizing / direct `IRdpClient` access | Yes | No | External mode treats these as no-ops because the session runs in another process. |
| Temp `.rdp` file, launcher path, credential staging, process lifetime | No | Yes | These live under `RdpConfiguration.External`. |

## Validation Rules

The library validates unsupported combinations before connect instead of silently ignoring them.

- `RemoteApp` is external-only.
- `Program` and `RemoteApp` cannot be combined in one connection.
- `External.SelectedMonitors` is external-only.
- A non-empty gateway access token requires an enabled gateway and a gateway hostname.
