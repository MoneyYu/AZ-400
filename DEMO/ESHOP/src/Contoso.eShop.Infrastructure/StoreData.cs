namespace Contoso.eShop.Infrastructure;

internal static class StoreData
{
    public static IReadOnlyList<T> Merge<T>(IReadOnlyList<T> seed, IReadOnlyList<T> saved, Func<T, string> keySelector)
    {
        var overrides = saved.ToDictionary(keySelector, StringComparer.OrdinalIgnoreCase);
        var result = new List<T>(seed.Count + saved.Count);
        foreach (var item in seed)
        {
            var key = keySelector(item);
            result.Add(overrides.Remove(key, out var replacement) ? replacement : item);
        }

        result.AddRange(overrides.Values);
        return result;
    }
}
