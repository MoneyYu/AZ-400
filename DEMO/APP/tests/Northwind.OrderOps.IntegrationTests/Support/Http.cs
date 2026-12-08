using System.Net.Http.Json;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Northwind.OrderOps.IntegrationTests.Support;

internal static class Http
{
    public static async Task<IHtmlDocument> HtmlAsync(this HttpResponseMessage response) =>
        new HtmlParser().ParseDocument(await response.Content.ReadAsStringAsync());

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>Fetches a page that must render, and parses it.</summary>
    public static async Task<IHtmlDocument> PageAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.True(response.IsSuccessStatusCode, $"GET {url} returned {(int)response.StatusCode}.");
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        return await response.HtmlAsync();
    }

    public static IElement Find(this IParentNode node, string selector) =>
        node.QuerySelector(selector) ?? throw new Xunit.Sdk.XunitException($"No element matches '{selector}'.");

    public static string TextOf(this IParentNode node, string selector) => Squash(node.Find(selector).TextContent);

    public static string Squash(string? text) => string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// The page body for comparing two renderings: without the flag bars, which are the one place a feature flag may show on a
    /// dark-launched page, and with the antiforgery tokens blanked because every response carries a fresh one.
    /// </summary>
    public static string BodyWithoutFlagBars(this IHtmlDocument page)
    {
        var copy = (IHtmlDocument)page.Clone(deep: true);
        foreach (var bar in copy.QuerySelectorAll("[data-flag-bar]").ToList())
        {
            bar.Remove();
        }

        foreach (var token in copy.QuerySelectorAll("input[name=__RequestVerificationToken]"))
        {
            token.SetAttribute("value", string.Empty);
        }

        return copy.Body!.InnerHtml;
    }

    /// <summary>The flags of the header bar (<paramref name="index"/> 0) or the footer bar (1), by name, true when on.</summary>
    public static IReadOnlyDictionary<string, bool> FlagBar(this IHtmlDocument page, int index = 0) =>
        page.QuerySelectorAll("[data-flag-bar]")[index]
            .QuerySelectorAll("li.flag-chip")
            .ToDictionary(chip => chip.GetAttribute("data-flag")!, chip => chip.GetAttribute("data-state") == "on");

    /// <summary>What a browser would send for a form: every named control with its current value, the antiforgery token included.</summary>
    public static List<KeyValuePair<string, string>> FormFields(this IHtmlDocument page, string formSelector)
    {
        var form = (IHtmlFormElement)page.Find(formSelector);
        var fields = new List<KeyValuePair<string, string>>();

        foreach (var control in form.Elements)
        {
            switch (control)
            {
                case IHtmlInputElement { Type: "submit" or "button" or "image" or "reset" or "file" }:
                    break;
                case IHtmlInputElement { Type: "checkbox" or "radio", IsChecked: false }:
                    break;
                case IHtmlInputElement input when !string.IsNullOrEmpty(input.Name):
                    fields.Add(new(input.Name, input.Value ?? string.Empty));
                    break;
                case IHtmlTextAreaElement area when !string.IsNullOrEmpty(area.Name):
                    fields.Add(new(area.Name, area.Value ?? string.Empty));
                    break;
                case IHtmlSelectElement select when !string.IsNullOrEmpty(select.Name):
                    fields.Add(new(select.Name, select.Value ?? string.Empty));
                    break;
            }
        }

        return fields;
    }

    /// <summary>Submits a form of <paramref name="page"/> as the browser would; <paramref name="changes"/> replace (or, with a null value, remove) fields first.</summary>
    public static async Task<HttpResponseMessage> SubmitAsync(this HttpClient client, IHtmlDocument page, string formSelector, params (string Name, string? Value)[] changes)
    {
        var form = (IHtmlFormElement)page.Find(formSelector);
        var fields = page.FormFields(formSelector);

        foreach (var (name, value) in changes)
        {
            fields.RemoveAll(field => field.Key == name);
            if (value is not null)
            {
                fields.Add(new(name, value));
            }
        }

        var action = form.GetAttribute("action");
        Assert.False(string.IsNullOrEmpty(action), $"{formSelector} has no action.");
        return await client.PostAsync(action, new FormUrlEncodedContent(fields));
    }

    /// <summary>Uploads through the upload form of <paramref name="page"/> (token and cookie included).</summary>
    public static async Task<HttpResponseMessage> UploadAsync(this HttpClient client, IHtmlDocument page, string formSelector, string fileName, byte[] content, string contentType)
    {
        var form = (IHtmlFormElement)page.Find(formSelector);
        using var body = new MultipartFormDataContent();

        foreach (var (name, value) in page.FormFields(formSelector))
        {
            body.Add(new StringContent(value), name);
        }

        body.Add(Part(content, contentType), "file", fileName);
        return await client.PostAsync(form.GetAttribute("action"), body);
    }

    public static async Task<HttpResponseMessage> UploadToApiAsync(this HttpClient client, string fileName, byte[] content, string contentType)
    {
        using var form = new MultipartFormDataContent { { Part(content, contentType), "file", fileName } };
        return await client.PostAsync("/api/attachments", form);
    }

    private static ByteArrayContent Part(byte[] content, string contentType)
    {
        var part = new ByteArrayContent(content);
        part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return part;
    }

    public static StringContent JsonBody(string json) => new(json, System.Text.Encoding.UTF8, "application/json");
}
