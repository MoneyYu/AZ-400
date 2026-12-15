namespace Contoso.eShop.Web.Services;

public sealed class VisitorOperationLocks
{
    private readonly SemaphoreSlim[] _stripes = Enumerable.Range(0, 128).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public async Task<T> RunAsync<T>(string visitorId, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var index = (StringComparer.Ordinal.GetHashCode(visitorId) & int.MaxValue) % _stripes.Length;
        var gate = _stripes[index];
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await action();
        }
        finally
        {
            gate.Release();
        }
    }
}
