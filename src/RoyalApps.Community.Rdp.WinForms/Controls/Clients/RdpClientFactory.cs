using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AxMSTSCLib;
using RoyalApps.Community.Rdp.WinForms.Configuration;

namespace RoyalApps.Community.Rdp.WinForms.Controls.Clients;

/// <summary>
/// RdpClient factory class.
/// </summary>
public class RdpClientFactory
{
    internal const string IronRdpAxName = "ironrdp";

    /// <summary>
    /// Creates an RdpClient instance
    /// </summary>
    /// <param name="rdpClientVersion">The RDP client version. Default = 0 which creates the highest possible version.</param>
    /// <param name="dllPath">Path to the MsRdpEx.dll</param>
    /// <param name="useMsRdc">Should Microsoft Remote Desktop Client (rdclientax.dll) be used instead of MSTSC (mstscax.dll)</param>
    /// <returns>An RdpClient instance</returns>
    /// <exception cref="Exception">Throws an exception if no RDP client </exception>
#pragma warning disable CS0618 // The legacy factory overload and engine selection still support MSRDC.
    public static IRdpClient Create(int rdpClientVersion = 0, string? dllPath = null, bool useMsRdc = false) =>
        Create(rdpClientVersion, dllPath, useMsRdc && !string.IsNullOrEmpty(dllPath) ? RdpEngine.MsRdc : RdpEngine.Mstsc);

    internal static IRdpClient Create(int rdpClientVersion, string? dllPath, RdpEngine engine)
    {
        var axName = engine switch
        {
            RdpEngine.Mstsc => "mstsc",
            RdpEngine.MsRdc => "msrdc",
            RdpEngine.IronRdp => IronRdpAxName,
            _ => throw new ArgumentOutOfRangeException(nameof(engine))
        };
#pragma warning restore CS0618

        if (engine == RdpEngine.IronRdp)
        {
            if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
                throw new PlatformNotSupportedException("IronRDP requires a Windows x64 or ARM64 process.");

            var path = AxHostEx.RdpGetIronRdpAxDllPath();
            if (!File.Exists(path))
                throw new FileNotFoundException("IronRDP requires ironrdpax.dll. Set <MsRdpExIronRdpAx>true</MsRdpExIronRdpAx> in the application project.", path);
        }

        Exception? exception = null;
        if (rdpClientVersion is 0 or >= 12 && Create<RdpClient12>(dllPath, axName, out var rdpClient, out exception))
            return rdpClient!;

        if (rdpClientVersion is 0 or >= 11 && Create<RdpClient11>(dllPath, axName, out rdpClient, out exception))
            return rdpClient!;

        if (rdpClientVersion is 0 or >= 10 && Create<RdpClient10>(dllPath, axName, out rdpClient, out exception))
            return rdpClient!;

        if (rdpClientVersion is 0 or >= 9 && Create<RdpClient9>(dllPath, axName, out rdpClient, out exception))
            return rdpClient!;

        if (rdpClientVersion is 0 or >= 8 && Create<RdpClient8>(dllPath, axName, out rdpClient, out exception))
            return rdpClient!;

        if (rdpClientVersion is 0 or >= 7 && Create<RdpClient7>(dllPath, axName, out rdpClient, out exception))
            return rdpClient!;

        // Version 2 silently ignores gateway and authentication settings.
        if (engine != RdpEngine.IronRdp && Create<RdpClient2>(dllPath, axName, out rdpClient, out exception))
            return rdpClient!;

        throw new InvalidOperationException($"Failed to create the {axName} RDP client (version {rdpClientVersion}).", exception);
    }

    private static bool Create<T>(string? dllPath, string axName, out IRdpClient? rdpClient, out Exception? exception) where T : AxHostEx, IRdpClient
    {
        rdpClient = null;
        exception = null;

        try
        {
            // Only calling the constructor isn't enough, as the native RDP control will be created at a later point
            var client = Activator.CreateInstance<T>();

            if (!string.IsNullOrEmpty(dllPath))
                client.RdpExDll = dllPath;

            client.AxName = axName;

            // Read the clsid from the AxHost, and manually create an instance of the RDP control
            var clsid = (Guid)typeof(AxHost).GetField("_clsid", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!;
            var instance = client.RdpCreateInstance(clsid);
            Marshal.ReleaseComObject(instance);

            rdpClient = client;
            return true;
        }
        catch (Exception ex)
        {
            exception = ex;
            return false;
        }
    }
}
