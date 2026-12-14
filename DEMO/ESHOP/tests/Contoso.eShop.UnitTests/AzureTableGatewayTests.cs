using System.Net;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Data.Tables;
using Contoso.eShop.Core;
using Contoso.eShop.Infrastructure;

namespace Contoso.eShop.UnitTests;

public sealed class AzureTableGatewayTests
{
    [Fact]
    public async Task ExistingEntityIsReportedAsAnIdCollision()
    {
        var gateway = Gateway("EntityAlreadyExists");

        var added = await gateway.TryAddAsync("orders", new TableEntity("orders", "ORD-ESH-2026-0251"), default);

        Assert.False(added);
    }

    [Theory]
    [InlineData("TableBeingDeleted")]
    [InlineData("UnexpectedConflict")]
    public async Task OtherConflictErrorsAreNotRetriedAsIdCollisions(string errorCode)
    {
        var gateway = Gateway(errorCode);

        var error = await Assert.ThrowsAsync<RequestFailedException>(() =>
            gateway.TryAddAsync("orders", new TableEntity("orders", "ORD-ESH-2026-0251"), default));

        Assert.Equal(409, error.Status);
        Assert.Equal(errorCode, error.ErrorCode);
    }

    [Fact]
    public async Task SdkGatewayRoundTripsChunkedJsonAndEscapesPartitionFilters()
    {
        var gateway = Gateway(new RoundTripHandler());
        var product = new CatalogItem(
            "id", "sku", "name", "brand", "type", new string('x', 75_000), 12.34567890123456789m, 4, 2, 1, "image.svg");
        var entity = TableJson.Serialize("O'BRIEN", "row'42", product);

        await gateway.UpsertAsync("products", entity, default);
        var single = await gateway.GetAsync("products", "O'BRIEN", "row'42", default);
        var query = await gateway.QueryAsync("products", "O'BRIEN", default);

        Assert.NotNull(single);
        Assert.Equal(product, TableJson.Deserialize<CatalogItem>(single));
        Assert.Equal(product, TableJson.Deserialize<CatalogItem>(Assert.Single(query)));
    }

    [Fact]
    public async Task LostCommittedAddResponseDoesNotCreateAnotherOrder()
    {
        var handler = new LostOrderResponseHandler();
        var store = new AzureStorageStore(EshopTestScope.SeedDirectory, Gateway(handler));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var seedOrder = Assert.Single(await store.GetOrdersAsync(cancellation.Token), order => order.Id == "ORD-ESH-2026-0001");

        var added = await store.AddOrderAsync(seedOrder, cancellation.Token);
        var orders = await store.GetOrdersAsync(cancellation.Token);

        Assert.Equal(1, handler.PersistedCount);
        Assert.Equal(2, handler.InsertAttempts);
        Assert.Equal("ORD-ESH-2026-0251", added.Id);
        Assert.Equal(251, orders.Count);
        Assert.Equal(added.Id, Assert.Single(orders, order => order.Id == added.Id).Id);
        Assert.False(string.IsNullOrWhiteSpace(handler.WriteTokens[0]));
        Assert.Equal(handler.WriteTokens[0], handler.WriteTokens[1]);
    }

    private static AzureTableGateway Gateway(string errorCode) => Gateway(new ConflictHandler(errorCode));

    private static AzureTableGateway Gateway(HttpMessageHandler handler)
    {
        var options = new TableClientOptions { Transport = new HttpClientTransport(new HttpClient(handler)) };
        options.Retry.Delay = TimeSpan.Zero;
        options.Retry.MaxDelay = TimeSpan.Zero;
        var service = new TableServiceClient(new Uri("https://unit-test.invalid"), new OfflineCredential(), options);
        return new AzureTableGateway(service);
    }

    private sealed class OfflineCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("offline", DateTimeOffset.MaxValue);

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class ConflictHandler(string errorCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.RequestUri?.AbsolutePath.Equals("/Tables", StringComparison.OrdinalIgnoreCase) == true)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent("{\"TableName\":\"orders\"}", Encoding.UTF8, "application/json"),
                });
            }

            var response = new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent($"{{\"odata.error\":{{\"code\":\"{errorCode}\",\"message\":{{\"value\":\"offline conflict\"}}}}}}", Encoding.UTF8, "application/json"),
            };
            response.Headers.TryAddWithoutValidation("x-ms-error-code", errorCode);
            return Task.FromResult(response);
        }
    }

    private sealed class RoundTripHandler : HttpMessageHandler
    {
        private string? _entity;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI is missing.");
            if (uri.AbsolutePath.Equals("/Tables", StringComparison.OrdinalIgnoreCase))
            {
                return Json(HttpStatusCode.Created, "{\"TableName\":\"products\"}");
            }

            if (request.Method == HttpMethod.Put)
            {
                var content = request.Content ?? throw new InvalidOperationException("Entity body is missing.");
                _entity = await content.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (request.Method == HttpMethod.Get && uri.AbsolutePath.Contains("PartitionKey", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, _entity ?? throw new InvalidOperationException("No entity was written."));
            }

            if (request.Method == HttpMethod.Get)
            {
                var query = Uri.UnescapeDataString(uri.Query);
                if (!query.Contains("PartitionKey eq 'O''BRIEN'", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Unexpected filter: {query}");
                }

                return Json(HttpStatusCode.OK, $"{{\"value\":[{_entity}]}}");
            }

            throw new InvalidOperationException($"Unexpected method: {request.Method}");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class LostOrderResponseHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _rows = [];

        public int InsertAttempts { get; private set; }
        public int PersistedCount => _rows.Count;
        public List<string?> WriteTokens { get; } = [];
        private int _requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI is missing.");
            if (++_requests > 50)
            {
                throw new InvalidOperationException($"Unexpected request loop: {request.Method} {uri}; rows: {string.Join(", ", _rows.Keys)}; inserts: {InsertAttempts}");
            }

            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            if (path.Equals("/Tables", StringComparison.OrdinalIgnoreCase))
            {
                return Json(HttpStatusCode.Created, "{\"TableName\":\"orders\"}");
            }

            if (request.Method == HttpMethod.Post && path.Equals("/orders", StringComparison.OrdinalIgnoreCase))
            {
                InsertAttempts++;
                var content = request.Content ?? throw new InvalidOperationException("Entity body is missing.");
                var body = await content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(body);
                var rowKey = document.RootElement.GetProperty("RowKey").GetString()
                    ?? throw new InvalidOperationException("Row key is missing.");
                WriteTokens.Add(document.RootElement.TryGetProperty("WriteToken", out var token) ? token.GetString() : null);
                if (_rows.ContainsKey(rowKey))
                {
                    return Error(HttpStatusCode.Conflict, "EntityAlreadyExists");
                }

                _rows.Add(rowKey, body);
                if (_rows.Count == 1)
                {
                    throw new HttpRequestException("Simulated response loss after the insert committed.");
                }

                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (request.Method == HttpMethod.Get && path.Equals("/orders()", StringComparison.OrdinalIgnoreCase))
            {
                return Json(HttpStatusCode.OK, $"{{\"value\":[{string.Join(",", _rows.Values)}]}}");
            }

            if (request.Method == HttpMethod.Get && path.Contains("PartitionKey", StringComparison.Ordinal))
            {
                var match = _rows.FirstOrDefault(row => path.Contains($"RowKey='{row.Key}'", StringComparison.Ordinal));
                return match.Value is null ? Error(HttpStatusCode.NotFound, "EntityNotFound") : Json(HttpStatusCode.OK, match.Value);
            }

            throw new InvalidOperationException($"Unexpected request: {request.Method} {uri}");
        }

        private static HttpResponseMessage Error(HttpStatusCode status, string code)
        {
            var response = Json(status, $"{{\"odata.error\":{{\"code\":\"{code}\",\"message\":{{\"value\":\"offline error\"}}}}}}");
            response.Headers.TryAddWithoutValidation("x-ms-error-code", code);
            return response;
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
    }
}
