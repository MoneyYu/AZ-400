namespace Northwind.OrderOps.IntegrationTests.Support;

/// <summary>The files of <c>sample-data</c>, read as the source of truth the tests compare the running app with.</summary>
internal static class SampleFiles
{
    public static JsonElement[] Seed(string file) =>
        JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(Path.Combine(RepoPaths.SampleData, file)))!;

    public static string Text(JsonElement item, string property) => item.GetProperty(property).GetString()!;

    public static decimal Number(JsonElement item, string property) => item.GetProperty(property).GetDecimal();

    public static JsonElement[] Lines(JsonElement order) => order.GetProperty("lineItems").EnumerateArray().ToArray();

    public static IEnumerable<JsonElement> NewestFirst(IEnumerable<JsonElement> orders) =>
        orders.OrderByDescending(order => Text(order, "orderDate"), StringComparer.Ordinal).ThenByDescending(order => Text(order, "id"), StringComparer.Ordinal);

    public static string[] AttachmentFiles() =>
        [.. Directory.EnumerateFiles(Path.Combine(RepoPaths.SampleData, "attachments")).Select(path => new FileInfo(path).Name).Order(StringComparer.Ordinal)];
}
