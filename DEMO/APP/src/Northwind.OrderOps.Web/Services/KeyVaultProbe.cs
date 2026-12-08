using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;

namespace Northwind.OrderOps.Web.Services;

/// <summary>Where a Key Vault secret lives: vault address, secret name and (optionally) a pinned version.</summary>
public sealed record SecretReference(string VaultUri, string SecretName, string? Version)
{
    public string VaultName => new Uri(VaultUri).Host.Split('.')[0];
}

/// <summary>Reads the three spellings of a Key Vault reference: a secret URI, or the App Service <c>@Microsoft.KeyVault(...)</c> syntax.</summary>
public static partial class KeyVaultReference
{
    public const string AppServicePrefix = "@Microsoft.KeyVault(";

    public static bool IsAppServiceReference(string? text) =>
        text is not null && text.TrimStart().StartsWith(AppServicePrefix, StringComparison.OrdinalIgnoreCase);

    public static SecretReference? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var value = text.Trim();
        if (IsAppServiceReference(value))
        {
            var inner = value[AppServicePrefix.Length..].TrimEnd(')');
            var parts = inner.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => part.Split('=', 2))
                .Where(pair => pair.Length == 2)
                .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase);

            if (parts.TryGetValue("SecretUri", out var uri))
            {
                return TryParse(uri);
            }

            if (parts.TryGetValue("VaultName", out var vault) && parts.TryGetValue("SecretName", out var name))
            {
                parts.TryGetValue("SecretVersion", out var version);
                return new SecretReference($"https://{vault}.vault.azure.net/", name, string.IsNullOrWhiteSpace(version) ? null : version);
            }

            return null;
        }

        var match = SecretUriPattern().Match(value);
        if (!match.Success)
        {
            return null;
        }

        var versionGroup = match.Groups["version"];
        return new SecretReference($"https://{match.Groups["host"].Value}/", match.Groups["name"].Value, versionGroup.Success ? versionGroup.Value : null);
    }

    [GeneratedRegex(@"^https://(?<host>[A-Za-z0-9.-]+)/secrets/(?<name>[A-Za-z0-9-]+)(?:/(?<version>[0-9A-Fa-f]{32}))?/?$", RegexOptions.CultureInvariant)]
    private static partial Regex SecretUriPattern();
}

/// <summary>What the page shows about the demo secret. Values are never exposed, only short fingerprints.</summary>
public sealed record KeyVaultStatus
{
    /// <summary><c>live</c> (vault lookup works), <c>reference</c> (only a reference/SecretUri is known) or <c>placeholder</c> (local).</summary>
    public required string Mode { get; init; }

    public required string SecretName { get; init; }

    public string? VaultName { get; init; }

    /// <summary>Latest version reported by Key Vault, the pinned version from a SecretUri, or the local placeholder label.</summary>
    public string? Version { get; init; }

    public string? VersionSource { get; init; }

    public DateTimeOffset? UpdatedOn { get; init; }

    public string? ContentType { get; init; }

    public bool? Enabled { get; init; }

    /// <summary>Fingerprint of the value read from the vault just now.</summary>
    public string? LiveFingerprint { get; init; }

    /// <summary>State of the app setting that holds the Key Vault reference: <c>resolved</c>, <c>unresolved</c> or <c>not-set</c>.</summary>
    public required string SettingState { get; init; }

    /// <summary>Fingerprint of the value App Service injected into the app setting (it is cached; see the page text).</summary>
    public string? SettingFingerprint { get; init; }

    public string? Error { get; init; }

    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.UtcNow;

    public bool? InSync => LiveFingerprint is not null && SettingFingerprint is not null ? LiveFingerprint == SettingFingerprint : null;
}

/// <summary>
/// Shows the version of the demo secret in three ways: a live lookup (a few seconds old at most), the value App Service
/// injected through a Key Vault reference, and a placeholder when no vault is configured.
/// </summary>
public sealed class KeyVaultProbe(IOptionsMonitor<OrderOpsOptions> options, ISecretLookup lookup, TimeProvider clock, ILogger<KeyVaultProbe> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateTimeOffset At, KeyVaultStatus Status)? _cached;

    public static string Fingerprint(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..8].ToLowerInvariant();
    }

    public async Task<KeyVaultStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var current = options.CurrentValue;
        var ttl = TimeSpan.FromSeconds(Math.Clamp(current.KeyVault.LookupCacheSeconds, 0, 300));

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cached is { } cached && clock.GetUtcNow() - cached.At < ttl)
            {
                return cached.Status;
            }

            var status = await QueryAsync(current, cancellationToken);
            _cached = (clock.GetUtcNow(), status);
            return status;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<KeyVaultStatus> QueryAsync(OrderOpsOptions current, CancellationToken cancellationToken)
    {
        var keyVault = current.KeyVault;
        var settingValue = FirstNonEmpty(keyVault.DemoSecret, current.DemoSecret);
        var reference = KeyVaultReference.TryParse(keyVault.SecretUri)
            ?? KeyVaultReference.TryParse(settingValue)
            ?? (Uri.TryCreate(keyVault.VaultUri, UriKind.Absolute, out var vaultUri)
                ? new SecretReference(vaultUri.GetLeftPart(UriPartial.Authority) + "/", keyVault.SecretName, null)
                : null);

        var settingState = settingValue is null ? "not-set" : KeyVaultReference.IsAppServiceReference(settingValue) ? "unresolved" : "resolved";
        var settingFingerprint = settingState == "resolved" ? Fingerprint(settingValue) : null;
        var secretName = reference?.SecretName ?? keyVault.SecretName;

        if (reference is null)
        {
            return new KeyVaultStatus
            {
                Mode = "placeholder",
                SecretName = secretName,
                Version = keyVault.PlaceholderVersion,
                VersionSource = "local placeholder (OrderOps:KeyVault:PlaceholderVersion)",
                SettingState = settingState,
                SettingFingerprint = settingFingerprint,
            };
        }

        try
        {
            var secret = await lookup.GetAsync(reference, cancellationToken);
            return new KeyVaultStatus
            {
                Mode = "live",
                SecretName = secretName,
                VaultName = reference.VaultName,
                Version = secret.Version,
                VersionSource = reference.Version is null ? "Key Vault lookup (latest version)" : "Key Vault lookup (pinned version)",
                UpdatedOn = secret.UpdatedOn,
                ContentType = secret.ContentType,
                Enabled = secret.Enabled,
                LiveFingerprint = Fingerprint(secret.Value),
                SettingState = settingState,
                SettingFingerprint = settingFingerprint,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Key Vault lookup for {SecretName} failed ({ExceptionType}).", secretName, ex.GetType().Name);
            return new KeyVaultStatus
            {
                Mode = "reference",
                SecretName = secretName,
                VaultName = reference.VaultName,
                Version = reference.Version,
                VersionSource = reference.Version is null ? "no version pinned" : "pinned in SecretUri",
                SettingState = settingState,
                SettingFingerprint = settingFingerprint,
                Error = ex is RequestFailedException failed ? $"Key Vault answered HTTP {failed.Status} {failed.ErrorCode}." : $"Key Vault is not reachable ({ex.GetType().Name}).",
            };
        }
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}

/// <summary>A secret as read from Key Vault. <see cref="Value"/> is only ever turned into a fingerprint.</summary>
public sealed record SecretSnapshot(string Version, DateTimeOffset? UpdatedOn, string? ContentType, bool? Enabled, string Value);

public interface ISecretLookup
{
    Task<SecretSnapshot> GetAsync(SecretReference reference, CancellationToken cancellationToken = default);
}

/// <summary>Reads a secret with <c>DefaultAzureCredential</c>: managed identity in App Service, the developer sign-in locally.</summary>
public sealed class KeyVaultSecretLookup : ISecretLookup
{
    private readonly Lazy<TokenCredential> _credential = new(() => new DefaultAzureCredential());
    private readonly ConcurrentDictionary<string, SecretClient> _clients = new(StringComparer.OrdinalIgnoreCase);

    public async Task<SecretSnapshot> GetAsync(SecretReference reference, CancellationToken cancellationToken = default)
    {
        var client = _clients.GetOrAdd(reference.VaultUri, uri => new SecretClient(new Uri(uri), _credential.Value, new SecretClientOptions
        {
            Retry = { MaxRetries = 1, NetworkTimeout = TimeSpan.FromSeconds(5) },
        }));

        KeyVaultSecret secret = await client.GetSecretAsync(reference.SecretName, reference.Version, cancellationToken);
        return new SecretSnapshot(secret.Properties.Version, secret.Properties.UpdatedOn, secret.Properties.ContentType, secret.Properties.Enabled, secret.Value);
    }
}
