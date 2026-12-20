using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RoyalApps.Community.Rdp.WinForms.Configuration;
using RoyalApps.Community.Rdp.WinForms.Configuration.Internal;
using RoyalApps.Community.Rdp.WinForms.External.Credentials;
using RoyalApps.Community.Rdp.WinForms.External.Files;
using Xunit;

namespace RoyalApps.Community.Rdp.WinForms.Tests;

public class ExternalCredentialScopesTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConcurrentSshTunnels_KeepIndependentCredentialsInEitherCloseOrder(bool closeFirst)
    {
        var first = CreateBaseConfiguration();
        first.Server = "127.1.200.1";
        first.Port = 51201;
        var second = CreateBaseConfiguration();
        second.Server = "127.1.200.2";
        second.Port = 51202;
        second.Credentials.Username = "bob";
        second.Credentials.Password = new SensitiveString("second-secret");
        var store = new FakeCredentialStore();
        const string firstKey = "TERMSRV/127.1.200.1";
        const string secondKey = "TERMSRV/127.1.200.2";
        store.StoredCredentials[firstKey] = CreateStoredCredential(CredentialType.Generic, firstKey, "saved", "prior");

        using var a = ExternalCredentialScopes.Create(first, NullLogger.Instance, store);
        using var b = ExternalCredentialScopes.Create(second, NullLogger.Instance, store);
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(2, store.StoredCredentials.Count);
        Assert.True(store.StoredCredentials[firstKey].MatchesPassword("secret"));
        Assert.True(store.StoredCredentials[secondKey].MatchesPassword("second-secret"));
        foreach (var config in new[] { first, second })
        {
            var file = RdpFileBuilder.Build(RdpConnectionContextFactory.Create(config));
            Assert.Contains($"full address:s:{config.Server}:{config.Port}\r\n", file);
            Assert.Contains("prompt for credentials:i:0", file);
            Assert.DoesNotContain("secret", file);
        }

        (closeFirst ? a : b).Dispose();
        var remaining = store.StoredCredentials[closeFirst ? secondKey : firstKey];
        Assert.Equal(closeFirst ? @"LAB\bob" : @"LAB\alice", remaining.UserName);
        Assert.True(remaining.MatchesPassword(closeFirst ? "second-secret" : "secret"));
        (closeFirst ? b : a).Dispose();
        Assert.Single(store.StoredCredentials);
        Assert.True(store.StoredCredentials[firstKey].MatchesPassword("prior"));
    }

    [Fact]
    public void SameHostDifferentPorts_CannotOverwriteAnActiveAccount()
    {
        var configuration = CreateBaseConfiguration();
        configuration.Server = "127.0.0.1";
        configuration.Port = 50001;
        var store = new FakeCredentialStore();
        using var first = ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store);
        configuration.Port++;
        configuration.Credentials.Password = new SensitiveString("other-secret");

        Assert.Throws<InvalidOperationException>(() => ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store));
        Assert.Single(store.Operations);
        Assert.True(store.StoredCredentials["TERMSRV/127.0.0.1"].MatchesPassword("secret"));
    }

    [Fact]
    public void SameAccount_IsCleanedUpOnlyAfterTheLastSessionExits()
    {
        var configuration = CreateBaseConfiguration();
        var store = new FakeCredentialStore();
        using var first = ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store);
        configuration.Server = "RDP.EXAMPLE.TEST";
        configuration.Port = 3390;
        using var second = ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store);
        Assert.NotNull(first);
        Assert.NotNull(second);

        first.Dispose();
        Assert.Single(store.Operations);
        Assert.True(store.StoredCredentials["TERMSRV/rdp.example.test"].MatchesPassword("secret"));
        second.Dispose();
        Assert.Empty(store.StoredCredentials);
        Assert.Equal(2, store.Operations.Count);
    }

    [Fact]
    public void Create_ReleasesServerCredentialWhenGatewayStagingFails()
    {
        var configuration = CreateBaseConfiguration();
        configuration.Gateway.GatewayHostname = "gateway.example.test";
        configuration.Gateway.GatewayUsername = "alice";
        configuration.Gateway.GatewayPassword = new SensitiveString("gateway-secret");
        var store = new FakeCredentialStore();
        using var first = ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store);
        configuration.Server = "second.example.test";
        configuration.Gateway.GatewayUsername = "bob";

        Assert.Throws<InvalidOperationException>(() => ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store));
        Assert.DoesNotContain("TERMSRV/second.example.test", store.StoredCredentials.Keys);
        Assert.Equal("alice", store.StoredCredentials["gateway.example.test"].UserName);
    }

    [Fact]
    public void Create_StagesServerCredentialOnly_WhenGatewayIsNotConfigured()
    {
        var configuration = CreateBaseConfiguration();
        var store = new FakeCredentialStore();

        using var scopes = ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store);

        Assert.NotNull(scopes);
        Assert.Collection(
            store.Operations,
            operation =>
            {
                Assert.Equal("WritePassword", operation.Kind);
                Assert.Equal("TERMSRV/rdp.example.test", operation.TargetName);
                Assert.Equal(CredentialType.Generic, operation.CredentialType);
                Assert.Equal(@"LAB\alice", operation.UserName);
            });

        Assert.Equal("TERMSRV/rdp.example.test", store.StoredCredentials.Keys.Single());
    }

    [Fact]
    public void Create_StagesGatewayCredentialOnly_WhenServerCredentialIsMissing()
    {
        var configuration = new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            SessionMode = RdpSessionMode.External
        };
        configuration.Gateway.GatewayHostname = "48.209.10.183";
        configuration.Gateway.GatewayUsername = "radmin";
        configuration.Gateway.GatewayPassword = new SensitiveString("gateway-secret");

        var store = new FakeCredentialStore();

        using var scopes = ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store);

        Assert.NotNull(scopes);
        Assert.Collection(
            store.Operations,
            operation =>
            {
                Assert.Equal("WritePassword", operation.Kind);
                Assert.Equal("48.209.10.183", operation.TargetName);
                Assert.Equal(CredentialType.DomainPassword, operation.CredentialType);
                Assert.Equal("radmin", operation.UserName);
            });
    }

    [Fact]
    public void Create_StagesServerAndGatewayCredentials_AndDeletesBothOnDispose()
    {
        var configuration = CreateBaseConfiguration();
        configuration.Gateway.GatewayHostname = "48.209.10.183";
        configuration.Gateway.GatewayDomain = "LAB";
        configuration.Gateway.GatewayUsername = "gateway-user";
        configuration.Gateway.GatewayPassword = new SensitiveString("gateway-secret");

        var store = new FakeCredentialStore();

        using (ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store))
        {
            Assert.Equal(2, store.StoredCredentials.Count);
        }

        Assert.Equal(
            new[]
            {
                "WritePassword:TERMSRV/rdp.example.test",
                "WritePassword:48.209.10.183",
                "Delete:48.209.10.183",
                "Delete:TERMSRV/rdp.example.test"
            },
            store.Operations.Select(operation => $"{operation.Kind}:{operation.TargetName}"));
    }

    [Fact]
    public void Create_DoesNotStageGatewayPassword_WhenAccessTokenIsConfigured()
    {
        var configuration = CreateBaseConfiguration();
        configuration.Gateway.GatewayHostname = "gateway.example.test";
        configuration.Gateway.GatewayUsername = "secureaccess";
        configuration.Gateway.GatewayPassword = new SensitiveString("unused-password");
        configuration.Gateway.GatewayAccessToken = new SensitiveString("secureaccess");
        var store = new FakeCredentialStore();

        using var scopes = ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store);

        Assert.NotNull(scopes);
        Assert.Collection(
            store.Operations,
            operation => Assert.Equal("TERMSRV/rdp.example.test", operation.TargetName));
    }

    [Fact]
    public void Create_DoesNotRewriteMatchingExistingCredential()
    {
        var configuration = CreateBaseConfiguration();
        var store = new FakeCredentialStore();
        store.StoredCredentials["TERMSRV/rdp.example.test"] = CreateStoredCredential(
            CredentialType.Generic,
            "TERMSRV/rdp.example.test",
            @"LAB\alice",
            "secret");

        using var scopes = ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store);

        Assert.NotNull(scopes);
        Assert.Empty(store.Operations);
    }

    [Fact]
    public void Dispose_RestoresOriginalCredentials_WhenTemporaryCredentialsOverwriteExistingValues()
    {
        var configuration = CreateBaseConfiguration();
        configuration.Gateway.GatewayHostname = "48.209.10.183";
        configuration.Gateway.GatewayDomain = "LAB";
        configuration.Gateway.GatewayUsername = "gateway-user";
        configuration.Gateway.GatewayPassword = new SensitiveString("gateway-secret");

        var store = new FakeCredentialStore();
        store.StoredCredentials["TERMSRV/rdp.example.test"] = CreateStoredCredential(
            CredentialType.DomainPassword,
            "TERMSRV/rdp.example.test",
            @"LAB\alice",
            "old-secret");
        store.StoredCredentials["48.209.10.183"] = CreateStoredCredential(
            CredentialType.DomainPassword,
            "48.209.10.183",
            @"LAB\gateway-user",
            "old-gateway-secret");

        using (ExternalCredentialScopes.Create(configuration, NullLogger.Instance, store))
        {
            Assert.Equal(@"LAB\alice", store.StoredCredentials["TERMSRV/rdp.example.test"].UserName);
            Assert.Equal(@"LAB\gateway-user", store.StoredCredentials["48.209.10.183"].UserName);
        }

        Assert.Equal(
            new[]
            {
                "WritePassword:TERMSRV/rdp.example.test",
                "WritePassword:48.209.10.183",
                "WriteSnapshot:48.209.10.183",
                "WriteSnapshot:TERMSRV/rdp.example.test"
            },
            store.Operations.Select(operation => $"{operation.Kind}:{operation.TargetName}"));

        Assert.True(store.StoredCredentials["TERMSRV/rdp.example.test"].MatchesPassword("old-secret"));
        Assert.True(store.StoredCredentials["48.209.10.183"].MatchesPassword("old-gateway-secret"));
    }

    private static RdpClientConfiguration CreateBaseConfiguration()
    {
        return new RdpClientConfiguration
        {
            Server = "rdp.example.test",
            SessionMode = RdpSessionMode.External,
            Credentials =
            {
                Domain = "LAB",
                Username = "alice",
                Password = new SensitiveString("secret")
            }
        };
    }

    private static StoredCredentialSnapshot CreateStoredCredential(CredentialType credentialType, string targetName, string userName, string password)
    {
        return new StoredCredentialSnapshot
        {
            Type = credentialType,
            TargetName = targetName,
            Persistence = CredentialPersistence.Session,
            CredentialBlob = Encoding.Unicode.GetBytes(password),
            UserName = userName
        };
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        public Dictionary<string, StoredCredentialSnapshot> StoredCredentials { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<CredentialOperation> Operations { get; } = [];

        public bool TryRead(string targetName, out StoredCredentialSnapshot? credential)
        {
            if (StoredCredentials.TryGetValue(targetName, out var storedCredential))
            {
                credential = Clone(storedCredential);
                return true;
            }

            credential = null;
            return false;
        }

        public void Write(StoredCredentialSnapshot credential)
        {
            Operations.Add(new CredentialOperation("WriteSnapshot", credential.TargetName, credential.Type, credential.UserName));
            StoredCredentials[credential.TargetName] = Clone(credential);
        }

        public void Write(CredentialType type, string targetName, string userName, string password)
        {
            Operations.Add(new CredentialOperation("WritePassword", targetName, type, userName));
            StoredCredentials[targetName] = new StoredCredentialSnapshot
            {
                Type = type,
                TargetName = targetName,
                Persistence = CredentialPersistence.Session,
                CredentialBlob = Encoding.Unicode.GetBytes(password),
                UserName = userName
            };
        }

        public void Delete(string targetName, CredentialType type)
        {
            Operations.Add(new CredentialOperation("Delete", targetName, type, null));
            StoredCredentials.Remove(targetName);
        }

        private static StoredCredentialSnapshot Clone(StoredCredentialSnapshot credential)
        {
            return new StoredCredentialSnapshot
            {
                Type = credential.Type,
                TargetName = credential.TargetName,
                Comment = credential.Comment,
                TargetAlias = credential.TargetAlias,
                Persistence = credential.Persistence,
                CredentialBlob = credential.CredentialBlob.ToArray(),
                UserName = credential.UserName
            };
        }
    }

    private sealed record CredentialOperation(string Kind, string TargetName, CredentialType CredentialType, string? UserName);
}
