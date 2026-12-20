using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RoyalApps.Community.Rdp.WinForms.Configuration;
using RoyalApps.Community.Rdp.WinForms.Configuration.Internal;
using RoyalApps.Community.Rdp.WinForms.Controls.Events;
using RoyalApps.Community.Rdp.WinForms.External.Files;

namespace RoyalApps.Community.Rdp.WinForms.External.Runtime;

internal sealed class ExternalRdpSession : IDisposable
{
    private readonly IExternalRdpSessionDependencies _dependencies;
    private readonly ILogger _logger;
    private ITemporaryRdpFileLease? _rdpFileLease;
    private IDisposable? _credentialScopes;
    private RdpConnectionContext? _connectionContext;
    private readonly Lock _processLock = new();
    private IExternalProcess? _process;
    private IExternalProcess? _disconnectingProcess;
    private CancellationTokenSource? _windowMonitorCancellationSource;
    private int? _processId;
    private nint _currentWindowHandle;
    private bool _disconnectRequested;
    private bool _disposed;

    public ExternalRdpSession(ILogger logger)
        : this(logger, ExternalRdpSessionDependencies.Instance)
    {
    }

    internal ExternalRdpSession(ILogger logger, IExternalRdpSessionDependencies dependencies)
    {
        _logger = logger;
        _dependencies = dependencies;
    }

    public event EventHandler? Connected;

    public event EventHandler<DisconnectedEventArgs>? Disconnected;

    public event EventHandler<ExternalWindowChangedEventArgs>? WindowChanged;

    public Process? Process => _process?.UnderlyingProcess;

    public int? ProcessId => _processId;

    public nint CurrentWindowHandle => _currentWindowHandle;

    public bool TryActivateWindow(out nint windowHandle)
    {
        if (_processId.HasValue)
            return _dependencies.TryActivateWindow(_processId.Value, out windowHandle);

        windowHandle = IntPtr.Zero;
        return false;

    }

    public bool TryGetWindowHandle(out nint windowHandle)
    {
        if (_processId.HasValue)
            return _dependencies.TryGetWindowHandle(_processId.Value, out windowHandle);

        windowHandle = IntPtr.Zero;
        return false;

    }

    public void Connect(RdpConnectionContext connectionContext)
    {
        ArgumentNullException.ThrowIfNull(connectionContext);
        var configuration = connectionContext.Configuration;

        ThrowIfDisposed();

        if (_process is { HasExited: false })
            throw new InvalidOperationException("The external RDP session is already running.");

        _disconnectRequested = false;
        _connectionContext = connectionContext;
        try
        {
            _credentialScopes = _dependencies.CreateCredentialScopes(configuration, _logger);
            _rdpFileLease = _dependencies.CreateTemporaryRdpFileLease(connectionContext, _logger);
            var launcherPath = _dependencies.ResolveLauncherPath(configuration, _logger);
            var processStartInfo = new ProcessStartInfo
            {
                FileName = launcherPath,
                Arguments = BuildArguments(configuration, _rdpFileLease.FilePath),
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(launcherPath) ?? Environment.CurrentDirectory,
                Environment =
                {
                    ["MSRDPEX_LOG_ENABLED"] = configuration.LogEnabled ? "1" : "0",
                    ["MSRDPEX_LOG_LEVEL"] = configuration.LogLevel,
                    ["MSRDPEX_LOG_FILE_PATH"] = configuration.LogFilePath
                }
            };

            var process = _dependencies.StartProcess(processStartInfo);
            _process = process;
            _processId = process.Id;

            if (configuration.External.KillProcessOnHostExit)
                _dependencies.TrackProcessLifetime(process, _logger);

            StartWindowMonitor(_processId.Value);
            // A launcher can exit immediately. Subscribe before enabling notifications
            // so that even an early exit releases the temporary credentials.
            process.Exited += ProcessOnExited;
            process.EnableRaisingEvents = true;
            if (ReferenceEquals(_process, process))
                Connected?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            DisposeSessionResources();
            throw;
        }
    }

    public void Disconnect()
    {
        IExternalProcess process;
        RdpClientConfiguration configuration;
        lock (_processLock)
        {
            if (_process is null || _connectionContext is null || _disconnectingProcess is not null)
                return;

            process = _process;
            configuration = _connectionContext.Configuration;
            _disconnectingProcess = process;
        }

        try
        {
            if (process.HasExited)
            {
                // The system can queue Exited before its handler runs.
                ProcessOnExited(process, EventArgs.Empty);
                return;
            }

            _disconnectRequested = true;
            try
            {
                if (process.CloseMainWindow() && process.WaitForExit(configuration.External.CloseTimeout))
                    return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to close the external RDP process gracefully.");
            }

            if (configuration.External.KillProcessOnDisconnect && !process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        finally
        {
            lock (_processLock)
            {
                _disconnectingProcess = null;
                if (!ReferenceEquals(process, _process))
                    process.Dispose();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        DisposeSessionResources();
    }

    private void ProcessOnExited(object? sender, EventArgs eventArgs)
    {
        // ExternalProcessAdapter forwards Process.Exited with the native Process as sender.
        var process = _process;
        if (process is null || sender is null ||
            (!ReferenceEquals(process, sender) && !ReferenceEquals(process.UnderlyingProcess, sender)))
            return;

        var disconnectRequested = _disconnectRequested;
        var exitCode = 0;
        var processId = _processId;
        try
        {
            exitCode = process.ExitCode;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Reading the external RDP process state failed.");
        }

        if (!DisposeSessionResources(process))
            return;

        Disconnected?.Invoke(
            this,
            new DisconnectedEventArgs
            {
                DisconnectCode = exitCode,
                Description = exitCode == 0
                    ? "The external Remote Desktop client exited."
                    : $"The external Remote Desktop client exited with code {exitCode}.",
                ShowError = exitCode != 0 && !disconnectRequested,
                UserInitiated = disconnectRequested || exitCode == 0,
                SessionMode = RdpSessionMode.External,
                ExternalProcessId = processId
            });
    }

    private void StartWindowMonitor(int processId)
    {
        StopWindowMonitor();

        _windowMonitorCancellationSource = new CancellationTokenSource();
        var token = _windowMonitorCancellationSource.Token;
        Task.Run(() => MonitorWindowAsync(processId, token));
    }

    private async Task MonitorWindowAsync(int processId, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var windowHandle = _dependencies.TryGetWindowHandle(processId, out var trackedWindowHandle)
                    ? trackedWindowHandle
                    : IntPtr.Zero;

                cancellationToken.ThrowIfCancellationRequested();
                UpdateTrackedWindow(windowHandle, processId);
                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to poll the external RDP session window for process {ProcessId}.", processId);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private void StopWindowMonitor()
    {
        using var source = Interlocked.Exchange(ref _windowMonitorCancellationSource, null);
        source?.Cancel();
    }

    private void UpdateTrackedWindow(nint windowHandle, int? processId, bool force = false)
    {
        if (!force && _currentWindowHandle == windowHandle)
            return;

        _currentWindowHandle = windowHandle;
        WindowChanged?.Invoke(
            this,
            new ExternalWindowChangedEventArgs
            {
                ExternalProcessId = processId,
                WindowHandle = windowHandle
            });
    }

    private string BuildArguments(RdpClientConfiguration configuration, string rdpFilePath)
    {
        var fileArgument = $"\"{rdpFilePath}\"";
        return string.IsNullOrWhiteSpace(configuration.External.AdditionalArguments)
            ? fileArgument
            : $"{fileArgument} {configuration.External.AdditionalArguments}";
    }

    private bool DisposeSessionResources(IExternalProcess? expectedProcess = null)
    {
        int? processId;
        lock (_processLock)
        {
            if (expectedProcess is not null && !ReferenceEquals(expectedProcess, _process))
                return false;

            StopWindowMonitor();
            if (_process is not null)
            {
                _process.Exited -= ProcessOnExited;
                // The launcher can raise Exited while Kill(true) is still finding its MSTSC
                // children. Disconnect owns the process until the entire operation returns.
                if (!ReferenceEquals(_process, _disconnectingProcess))
                    _process.Dispose();
            }
            processId = _processId;
            _processId = null;
            _process = null;
            _connectionContext = null;
            _rdpFileLease?.Dispose();
            _rdpFileLease = null;
            _credentialScopes?.Dispose();
            _credentialScopes = null;
        }

        // Notify subscribers only after releasing the session's resources, outside the lock.
        if (processId.HasValue || _currentWindowHandle != IntPtr.Zero)
        {
            try
            {
                UpdateTrackedWindow(IntPtr.Zero, processId, force: true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to notify the host that the external RDP window closed.");
            }
        }
        return true;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
