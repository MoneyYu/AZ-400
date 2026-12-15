using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Contoso.eShop.IntegrationTests;

internal static class HtmlForms
{
    public static async Task<IDocument> GetAsync(HttpClient client, string path)
    {
        var html = await client.GetStringAsync(path);
        return await new HtmlParser().ParseDocumentAsync(html);
    }

    public static async Task<IDocument> ReadAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await new HtmlParser().ParseDocumentAsync(await response.Content.ReadAsStringAsync());
    }

    public static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, IDocument document, string selector, IReadOnlyDictionary<string, string>? values = null)
    {
        var form = document.QuerySelector(selector) ?? throw new InvalidOperationException($"Form not found: {selector}");
        var fields = form.QuerySelectorAll("input[name]")
            .Where(input => !string.Equals(input.GetAttribute("type"), "submit", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(input => input.GetAttribute("name")!, input => input.GetAttribute("value") ?? "", StringComparer.Ordinal);
        foreach (var (key, value) in values ?? new Dictionary<string, string>())
        {
            fields[key] = value;
        }

        var action = form.GetAttribute("action") ?? throw new InvalidOperationException("The form has no action.");
        return await client.PostAsync(action, new FormUrlEncodedContent(fields));
    }
}
