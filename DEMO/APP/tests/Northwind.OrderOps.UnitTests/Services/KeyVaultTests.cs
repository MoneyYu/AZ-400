using System.Text.Json;
using Azure;
using Microsoft.Extensions.Logging.Abstractions;
using Northwind.OrderOps.UnitTests.Support;

namespace Northwind.OrderOps.UnitTests.Services;

public class KeyVaultReferenceTests
{
    private const string Version = "0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("https://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret", null)]
    [InlineData("https://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret/", null)]
    [InlineData($"https://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret/{Version}", Version)]
    [InlineData($"  @Microsoft.KeyVault(SecretUri=https://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret/{Version})  ", Version)]
    [InlineData("@Microsoft.KeyVault(SecretUri=https://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret)", null)]
    [InlineData("@microsoft.keyvault(secreturi=https://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret)", null)]
    [InlineData("@Microsoft.KeyVault(VaultName=kv-demo;SecretName=OrderOps-DemoSecret)", null)]
    [InlineData("@Microsoft.KeyVault(VaultName=kv-demo; SecretName=OrderOps-DemoSecret; SecretVersion=abc123)", "abc123")]
    public void A_secret_uri_or_an_app_service_reference_names_the_vault_the_secret_and_maybe_a_version(string text, string? version)
    {
        var reference = KeyVaultReference.TryParse(text);

        Assert.NotNull(reference);
        Assert.Equal("https://kv-demo.vault.azure.net/", reference.VaultUri);
        Assert.Equal("kv-demo", reference.VaultName);
        Assert.Equal("OrderOps-DemoSecret", reference.SecretName);
        Assert.Equal(version, reference.Version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("s3cr3t-value")]
    [InlineData("http://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret")]
    [InlineData("https://kv-demo.vault.azure.net/secrets/")]
    [InlineData("https://kv-demo.vault.azure.net/keys/OrderOps-DemoSecret")]
    [InlineData("https://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret/not-a-version")]
    [InlineData("@Microsoft.KeyVault(VaultName=kv-demo)")]
    [InlineData("@Microsoft.KeyVault()")]
    public void Anything_else_is_not_a_reference(string? text) => Assert.Null(KeyVaultReference.TryParse(text));

    [Theory]
    [InlineData("@Microsoft.KeyVault(SecretUri=https://x/secrets/y)", true)]
    [InlineData("   @MICROSOFT.KEYVAULT(VaultName=a;SecretName=b)", true)]
    [InlineData("https://x.vault.azure.net/secrets/y", false)]
    [InlineData(null, false)]
    public void An_app_service_reference_is_recognised_by_its_prefix(string? text, bool expected) =>
        Assert.Equal(expected, KeyVaultReference.IsAppServiceReference(text));
}

public class KeyVaultProbeTests
{
    private const string SecretUri = "https://kv-demo.vault.azure.net/secrets/OrderOps-DemoSecret";

    private static (KeyVaultProbe Probe, FakeSecretLookup Lookup, ManualClock Clock, StaticOptionsMonitor<OrderOpsOptions> Options) Create(Action<OrderOpsOptions>? configure = null)
    {
        var options = new OrderOpsOptions();
        configure?.Invoke(options);

        var lookup = new FakeSecretLookup
        {
            Handler = reference => new SecretSnapshot("v1", new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero), "classroom-demo", true, "secret-one"),
        };
        var clock = new ManualClock(new DateTimeOffset(2026, 3, 2, 10, 0, 0, TimeSpan.Zero));
        var monitor = new StaticOptionsMonitor<OrderOpsOptions>(options);

        return (new KeyVaultProbe(monitor, lookup, clock, NullLogger<KeyVaultProbe>.Instance), lookup, clock, monitor);
    }

    [Fact]
    public async Task Without_a_vault_the_page_shows_the_local_placeholder_and_never_calls_out()
    {
        var (probe, lookup, _, _) = Create();

        var status = await probe.GetStatusAsync();

        Assert.Equal(("placeholder", "local-placeholder-v1", "not-set"), (status.Mode, status.Version, status.SettingState));
        Assert.Equal("OrderOps-DemoSecret", status.SecretName);
        Assert.Null(status.InSync);
        Assert.Empty(lookup.Calls);
    }

    [Fact]
    public async Task A_secret_uri_turns_on_the_live_lookup_and_reports_the_version_from_the_vault()
    {
        var (probe, lookup, _, _) = Create(options => options.KeyVault.SecretUri = SecretUri);

        var status = await probe.GetStatusAsync();

        var call = Assert.Single(lookup.Calls);
        Assert.Equal(new SecretReference("https://kv-demo.vault.azure.net/", "OrderOps-DemoSecret", null), call);
        Assert.Equal(("live", "v1", "classroom-demo", true, "kv-demo"), (status.Mode, status.Version, status.ContentType, status.Enabled, status.VaultName));
        Assert.Equal(KeyVaultProbe.Fingerprint("secret-one"), status.LiveFingerprint);
        Assert.Contains("latest", status.VersionSource, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pinned_version_in_the_secret_uri_is_passed_to_the_lookup()
    {
        var (probe, lookup, _, _) = Create(options => options.KeyVault.SecretUri = SecretUri + "/0123456789abcdef0123456789abcdef");

        var status = await probe.GetStatusAsync();

        Assert.Equal("0123456789abcdef0123456789abcdef", lookup.Calls.Single().Version);
        Assert.Contains("pinned", status.VersionSource, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_vault_address_and_the_default_secret_name_are_enough()
    {
        var (probe, lookup, _, _) = Create(options => options.KeyVault.VaultUri = "https://kv-demo.vault.azure.net");

        await probe.GetStatusAsync();

        Assert.Equal(new SecretReference("https://kv-demo.vault.azure.net/", "OrderOps-DemoSecret", null), lookup.Calls.Single());
    }

    [Fact]
    public async Task The_app_setting_reference_is_used_when_no_uri_is_configured_and_shows_as_unresolved_until_app_service_injects_the_value()
    {
        var (probe, lookup, _, _) = Create(options => options.DemoSecret = $"@Microsoft.KeyVault(SecretUri={SecretUri})");

        var status = await probe.GetStatusAsync();

        Assert.Equal("live", status.Mode);
        Assert.Equal("unresolved", status.SettingState);
        Assert.Null(status.SettingFingerprint);
        Assert.Null(status.InSync);
        Assert.Equal("kv-demo", lookup.Calls.Single().VaultName);
    }

    [Fact]
    public async Task A_rotated_secret_makes_the_cached_app_setting_out_of_sync_with_the_vault()
    {
        var (probe, lookup, clock, _) = Create(options =>
        {
            options.KeyVault.SecretUri = SecretUri;
            options.KeyVault.DemoSecret = "secret-one";
        });

        var before = await probe.GetStatusAsync();
        lookup.Handler = _ => new SecretSnapshot("v2", null, null, true, "secret-two");
        clock.Advance(TimeSpan.FromSeconds(6));
        var after = await probe.GetStatusAsync();

        Assert.Equal(("resolved", true), (before.SettingState, before.InSync));
        Assert.Equal(("v2", "resolved", false), (after.Version, after.SettingState, after.InSync));
        Assert.Equal(before.SettingFingerprint, after.SettingFingerprint);
        Assert.NotEqual(after.LiveFingerprint, after.SettingFingerprint);
    }

    [Fact]
    public async Task Lookups_are_cached_for_the_configured_time()
    {
        var (probe, lookup, clock, _) = Create(options =>
        {
            options.KeyVault.SecretUri = SecretUri;
            options.KeyVault.LookupCacheSeconds = 30;
        });

        await probe.GetStatusAsync();
        clock.Advance(TimeSpan.FromSeconds(29));
        await probe.GetStatusAsync();
        Assert.Single(lookup.Calls);

        clock.Advance(TimeSpan.FromSeconds(2));
        await probe.GetStatusAsync();
        Assert.Equal(2, lookup.Calls.Count);
    }

    [Fact]
    public async Task A_cache_time_of_zero_looks_up_every_time_and_a_huge_one_is_capped_at_five_minutes()
    {
        var (always, alwaysLookup, _, _) = Create(options =>
        {
            options.KeyVault.SecretUri = SecretUri;
            options.KeyVault.LookupCacheSeconds = 0;
        });
        await always.GetStatusAsync();
        await always.GetStatusAsync();
        Assert.Equal(2, alwaysLookup.Calls.Count);

        var (capped, cappedLookup, clock, _) = Create(options =>
        {
            options.KeyVault.SecretUri = SecretUri;
            options.KeyVault.LookupCacheSeconds = 100_000;
        });
        await capped.GetStatusAsync();
        clock.Advance(TimeSpan.FromSeconds(301));
        await capped.GetStatusAsync();
        Assert.Equal(2, cappedLookup.Calls.Count);
    }

    [Fact]
    public async Task A_vault_that_cannot_be_reached_still_shows_the_reference_and_explains_why()
    {
        var (probe, lookup, clock, _) = Create(options => options.KeyVault.SecretUri = SecretUri + "/0123456789abcdef0123456789abcdef");

        lookup.Handler = _ => throw new HttpRequestException("DNS failure for kv-demo.vault.azure.net");
        var unreachable = await probe.GetStatusAsync();

        lookup.Handler = _ => throw new RequestFailedException(403, "Caller is not authorized", "Forbidden", null);
        clock.Advance(TimeSpan.FromMinutes(1));
        var forbidden = await probe.GetStatusAsync();

        Assert.Equal(("reference", "0123456789abcdef0123456789abcdef"), (unreachable.Mode, unreachable.Version));
        Assert.Equal("Key Vault is not reachable (HttpRequestException).", unreachable.Error);
        Assert.Equal("Key Vault answered HTTP 403 Forbidden.", forbidden.Error);
        Assert.Null(forbidden.LiveFingerprint);
    }

    [Fact]
    public async Task The_secret_value_never_leaves_the_probe()
    {
        var (probe, _, _, _) = Create(options =>
        {
            options.KeyVault.SecretUri = SecretUri;
            options.KeyVault.DemoSecret = "secret-one";
        });

        var json = JsonSerializer.Serialize(await probe.GetStatusAsync());

        Assert.DoesNotContain("secret-one", json, StringComparison.Ordinal);
        Assert.Contains(KeyVaultProbe.Fingerprint("secret-one"), json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fingerprint_is_eight_stable_hex_characters_and_empty_for_nothing()
    {
        Assert.Matches("^[0-9a-f]{8}$", KeyVaultProbe.Fingerprint("secret-one"));
        Assert.Equal(KeyVaultProbe.Fingerprint("secret-one"), KeyVaultProbe.Fingerprint("secret-one"));
        Assert.NotEqual(KeyVaultProbe.Fingerprint("secret-one"), KeyVaultProbe.Fingerprint("secret-two"));
        Assert.Equal(string.Empty, KeyVaultProbe.Fingerprint(null));
        Assert.Equal(string.Empty, KeyVaultProbe.Fingerprint(string.Empty));
    }
}
