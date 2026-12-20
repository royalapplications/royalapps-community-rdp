using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace RoyalApps.Community.Rdp.WinForms.External.Credentials;

internal sealed class RdpCredentialScope : IDisposable
{
    // All clients sharing a store see the same host key, regardless of transport port.
    // Coordinate both the first write and the last restore under the same lock.
    private static readonly ConditionalWeakTable<ICredentialStore, Dictionary<string, Entry>> Active = new();

    private sealed class Entry(CredentialType type, StoredCredentialSnapshot? original, bool temporary)
    {
        internal CredentialType Type { get; } = type;
        internal StoredCredentialSnapshot? Original { get; } = original;
        internal bool Temporary { get; } = temporary;
        internal int Users { get; set; } = 1;
    }

    private readonly ICredentialStore _store;
    private readonly Dictionary<string, Entry> _entries;
    private readonly string _targetName;
    private readonly ILogger _logger;
    private bool _disposed;

    private RdpCredentialScope(ICredentialStore store, Dictionary<string, Entry> entries, string targetName, ILogger logger)
    {
        _store = store;
        _entries = entries;
        _targetName = targetName;
        _logger = logger;
    }

    public static RdpCredentialScope Create(
        string targetName,
        CredentialType defaultCredentialType,
        string userName,
        string password,
        ILogger logger,
        ICredentialStore? credentialStore = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(logger);

        credentialStore ??= WindowsCredentialStore.Instance;
        var entries = Active.GetValue(credentialStore, static _ => new(StringComparer.OrdinalIgnoreCase));
        lock (entries)
        {
            credentialStore.TryRead(targetName, out var current);
            var matches = current is not null &&
                          string.Equals(current.UserName, userName, StringComparison.OrdinalIgnoreCase) &&
                          current.MatchesPassword(password);

            if (entries.TryGetValue(targetName, out var active))
            {
                if (!matches)
                    throw new InvalidOperationException("Another external RDP session is using different credentials for this host. Use a distinct host address for each tunnel.");

                active.Users++;
            }
            else
            {
                var type = current?.Type ?? defaultCredentialType;
                if (!matches)
                    credentialStore.Write(type, targetName, userName, password);

                entries.Add(targetName, new Entry(type, matches ? null : current, !matches));
            }

            return new RdpCredentialScope(credentialStore, entries, targetName, logger);
        }
    }

    public void Dispose()
    {
        lock (_entries)
        {
            if (_disposed)
                return;
            _disposed = true;

            var entry = _entries[_targetName];
            if (--entry.Users > 0)
                return;

            _entries.Remove(_targetName);
            if (!entry.Temporary)
                return;

            try
            {
                if (entry.Original is not null)
                    _store.Write(entry.Original);
                else
                    _store.Delete(_targetName, entry.Type);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to restore or remove the Windows credential for {TargetName}.", _targetName);
            }
        }
    }
}
