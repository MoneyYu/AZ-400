using System.Net;
using System.Text;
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

    private static AzureTableGateway Gateway(string errorCode) => Gateway(new ConflictHandler(errorCode));

    private static AzureTableGateway Gateway(HttpMessageHandler handler)
    {
        var options = new TableClientOptions { Transport = new HttpClientTransport(new HttpClient(handler)) };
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
}
