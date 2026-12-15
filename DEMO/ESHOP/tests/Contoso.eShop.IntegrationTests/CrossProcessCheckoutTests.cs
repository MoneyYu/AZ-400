using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Contoso.eShop.IntegrationTests;

public sealed class CrossProcessCheckoutTests
{
    [Fact]
    public async Task IndependentWebWorkersReturnTheSameOrderForOneTicket()
    {
        using var scope = new EshopTestScope();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var cookies = new CookieContainer();
        await using var first = await WebWorker.StartAsync(scope, cookies, timeout.Token);
        await CheckoutTests.AddItemAsync(first.Client);
        await using var second = await WebWorker.StartAsync(scope, cookies, timeout.Token);
        var catalog = await HtmlForms.GetAsync(first.Client, "/Catalog?query=ESH-001");
        var heldLock = new FileStream(Path.Combine(scope.StateDirectory, ".eshop-state.lock"),
            FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Task<HttpResponseMessage>[] additions;
        try
        {
            additions =
            [
                HtmlForms.PostAsync(first.Client, catalog, "[data-product-sku='ESH-001'] form"),
                HtmlForms.PostAsync(second.Client, catalog, "[data-product-sku='ESH-001'] form"),
            ];
            await Task.Delay(500, timeout.Token);
            Assert.All(additions, task => Assert.False(task.IsCompleted));
        }
        finally
        {
            await heldLock.DisposeAsync();
        }

        var added = await Task.WhenAll(additions);
        try
        {
            Assert.All(added, response => Assert.Equal(HttpStatusCode.Redirect, response.StatusCode));
        }
        finally
        {
            foreach (var response in added)
            {
                response.Dispose();
            }
        }

        var basket = await HtmlForms.GetAsync(first.Client, "/Basket");
        Assert.Equal("3", basket.QuerySelector("[data-basket-sku='ESH-001']")?.GetAttribute("data-quantity"));
        var checkout = await HtmlForms.GetAsync(first.Client, "/Checkout");
        Assert.Equal("VariantB", CheckoutTests.Variant(checkout));
        var address = new Dictionary<string, string>
        {
            ["Name"] = "Morgan Example",
            ["Email"] = "morgan@fictional.example",
            ["Phone"] = "+1-202-555-0101",
            ["Line1"] = "42 Demo Street",
            ["City"] = "Copper Glen",
            ["State"] = "TX",
            ["PostalCode"] = "75001",
            ["Country"] = "US",
        };

        var responses = await Task.WhenAll(
            HtmlForms.PostAsync(first.Client, checkout, "#express-form", address),
            HtmlForms.PostAsync(second.Client, checkout, "#express-form", address));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Redirect, response.StatusCode));
            Assert.Single(responses.Select(response => response.Headers.Location).Distinct());
            using var orders = await second.Client.GetAsync("/api/orders", timeout.Token);
            Assert.Equal("251", orders.Headers.GetValues("X-Total-Count").Single());
            Assert.Empty((await HtmlForms.GetAsync(first.Client, "/Basket")).QuerySelectorAll("[data-basket-sku]"));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    private sealed class WebWorker(Process process, HttpClient client, Task<string> stdout, Task<string> stderr) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public static async Task<WebWorker> StartAsync(EshopTestScope scope, CookieContainer cookies, CancellationToken cancellationToken)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            int port;
            try
            {
                listener.Start();
                port = ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }

            var target = new DirectoryInfo(AppContext.BaseDirectory);
            var configuration = target.Parent?.Name ?? throw new InvalidOperationException("Build configuration is unavailable.");
            var project = Path.Combine(EshopTestScope.Root, "src", "Contoso.eShop.Web");
            var dll = Path.Combine(project, "bin", configuration, target.Name, "Contoso.eShop.Web.dll");
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = project,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add(dll);
            start.ArgumentList.Add("--urls");
            start.ArgumentList.Add($"http://127.0.0.1:{port}");
            start.Environment["EShop__DataPath"] = EshopTestScope.Root;
            start.Environment["EShop__StateDataPath"] = scope.StateDirectory;
            start.Environment["EShop__Storage__ConnectionString"] = "";
            start.Environment["EShop__FeatureFlagsFile"] = "";
            start.Environment["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "";
            start.Environment["Telemetry__ConsoleExporter"] = "false";
            start.Environment["CheckoutExperiment__Enabled"] = "false";
            start.Environment["FeatureFlags__CheckoutV2Experiment"] = "true";
            start.Environment["Logging__LogLevel__Default"] = "Warning";
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            start.Environment["DOTNET_ENVIRONMENT"] = "Production";
            var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the Web worker.");
            var client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                CookieContainer = cookies,
                UseProxy = false,
            })
            {
                BaseAddress = new Uri($"http://127.0.0.1:{port}"),
                Timeout = TimeSpan.FromSeconds(5),
            };
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            var worker = new WebWorker(process, client, outputTask, errorTask);
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (process.HasExited)
                    {
                        throw new InvalidOperationException($"Web worker exited: {await errorTask}");
                    }

                    try
                    {
                        using var response = await client.GetAsync("/health/ready", cancellationToken);
                        if (response.StatusCode == HttpStatusCode.OK)
                        {
                            return worker;
                        }
                    }
                    catch (HttpRequestException)
                    {
                    }

                    await Task.Delay(100, cancellationToken);
                }
            }
            catch
            {
                await worker.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }

            await Task.WhenAll(stdout, stderr);
            process.Dispose();
        }
    }
}
