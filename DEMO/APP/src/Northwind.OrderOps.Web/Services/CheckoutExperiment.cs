using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Features;

namespace Northwind.OrderOps.Web.Services;

public sealed record CheckoutDecision(bool Express, bool Enabled, string? RunId, string? SessionId, string? PreviewVariant)
{
    public string Variant => Express ? "Express" : "Classic";

    public bool IsMeasured => Enabled && SessionId is not null && PreviewVariant is null;
}

/// <summary>Assigns a browser session independently of the feature-flag persona.</summary>
public sealed class CheckoutExperiment(
    IOptionsMonitor<CheckoutExperimentOptions> options,
    FeatureGate features,
    CheckoutExperimentSummary summary,
    IDataProtectionProvider dataProtection)
{
    public const string CookieName = "nw_checkout_session";

    internal const string SessionProtectionPurpose = "Northwind.OrderOps.CheckoutExperiment.Session.v1";
    private readonly IDataProtector _sessionProtector = dataProtection.CreateProtector(SessionProtectionPurpose);

    public async Task<CheckoutDecision> DecideAsync(HttpContext context, bool useFeature, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        var preview = PreviewVariant(context);
        if (preview is not null)
        {
            return new CheckoutDecision(preview == "B", settings.Enabled, settings.EffectiveRunId, null, preview);
        }

        if (!settings.Enabled)
        {
            var express = useFeature
                ? await features.UseAsync(FeatureNames.ExpressCheckoutUI, cancellationToken)
                : await features.IsEnabledAsync(FeatureNames.ExpressCheckoutUI, cancellationToken);
            return new CheckoutDecision(express, false, null, null, null);
        }

        var session = SessionId(context);
        var runId = settings.EffectiveRunId;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{runId}:{session}"));
        return new CheckoutDecision((hash[0] & 1) != 0, true, runId, session, null);
    }

    internal static string? PreviewVariant(HttpContext context)
    {
        var preview = context.Request.Query["variant"].ToString().Trim().ToUpperInvariant();
        return preview is "A" or "B" ? preview : null;
    }

    public void Impression(CheckoutDecision decision)
    {
        if (decision.IsMeasured)
        {
            summary.Impression(decision.RunId!, decision.SessionId!, decision.Variant);
        }
    }

    public void Conversion(CheckoutDecision decision, decimal orderValue)
    {
        if (decision.IsMeasured)
        {
            summary.Conversion(decision.RunId!, decision.SessionId!, decision.Variant, orderValue);
        }
    }

    public CheckoutExperimentReport Snapshot()
    {
        var settings = options.CurrentValue;
        return summary.Snapshot(settings.Enabled, settings.EffectiveRunId);
    }

    private string SessionId(HttpContext context)
    {
        var existing = context.Request.Cookies[CookieName];
        if (!string.IsNullOrEmpty(existing))
        {
            try
            {
                var unprotected = _sessionProtector.Unprotect(existing);
                if (unprotected is { Length: 32 } && unprotected.All(char.IsAsciiHexDigit))
                {
                    return unprotected.ToLowerInvariant();
                }
            }
            catch (Exception exception) when (exception is CryptographicException or FormatException or ArgumentException)
            {
                // Discard tampered or malformed tokens rather than sending their contents to telemetry.
            }
        }

        var session = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        context.Response.Cookies.Append(CookieName, _sessionProtector.Protect(session), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            IsEssential = true,
            Path = "/",
        });
        return session;
    }
}
