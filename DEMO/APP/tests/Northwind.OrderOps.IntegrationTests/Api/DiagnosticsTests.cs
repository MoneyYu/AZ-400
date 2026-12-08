using System.Diagnostics;

namespace Northwind.OrderOps.IntegrationTests.Api;

public class DiagnosticsTests
{
    private static Task<HttpResponseMessage> SimulateAsync(HttpClient client, string json) =>
        client.PostAsync("/api/diagnostics/simulate", Http.JsonBody(json));

    private static async Task AssertHealthyAsync(HttpClient client)
    {
        foreach (var path in new[] { "/health/live", "/health/ready" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Healthy", (await response.JsonAsync()).GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task Locally_the_simulation_is_on_and_answers_ok_when_nothing_is_requested()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await SimulateAsync(client, "{}");
        var body = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("none", 0, "ok"), (body.GetProperty("simulated").GetString(), body.GetProperty("delayMs").GetInt32(), body.GetProperty("result").GetString()));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Outside_development_the_simulation_is_off_unless_it_is_switched_on(string environment)
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Environment = environment });
        using var client = factory.CreateAppClient();
        using var counted = factory.Collect<long>("orderops.faults.simulated");

        using var post = await SimulateAsync(client, """{ "fault": "error", "delayMs": 50 }""");
        using var get = await client.GetAsync("/api/diagnostics/simulate?fault=error");
        var problem = await post.JsonAsync();
        using var status = await client.GetAsync("/api/diagnostics/status");
        var describe = await status.JsonAsync();

        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal("Diagnostics are disabled", problem.GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.False(describe.GetProperty("enabled").GetBoolean());
        Assert.Empty(counted.GetMeasurementSnapshot());
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/info")).GetProperty("diagnostics").GetProperty("enabled").GetBoolean());
    }

    [Theory]
    [InlineData("Diagnostics:Enabled")]
    [InlineData("Diagnostics:EnableSimulation")]
    public async Task Either_setting_switches_the_simulation_on_in_production(string key)
    {
        var settings = new Dictionary<string, string?> { [key] = "true" };
        await using var factory = new OrderOpsFactory(new FactoryOptions { Environment = "Production", Settings = settings });
        using var client = factory.CreateAppClient();

        using var response = await SimulateAsync(client, """{ "delayMs": 10 }""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("delay", (await response.JsonAsync()).GetProperty("simulated").GetString());
        Assert.True((await client.GetFromJsonAsync<JsonElement>("/api/info")).GetProperty("diagnostics").GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task A_delay_is_applied_and_reported()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        var clock = Stopwatch.StartNew();
        using var response = await SimulateAsync(client, """{ "delayMs": 400 }""");
        clock.Stop();
        var body = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("delay", 400), (body.GetProperty("simulated").GetString(), body.GetProperty("delayMs").GetInt32()));
        Assert.True(clock.ElapsedMilliseconds >= 350, $"The request returned after {clock.ElapsedMilliseconds} ms.");
    }

    [Theory]
    [InlineData("""{ "fault": "error" }""", 500)]
    [InlineData("""{ "fault": "error", "statusCode": 503 }""", 503)]
    [InlineData("""{ "fault": "ERROR", "statusCode": 429 }""", 429)]
    [InlineData("""{ "fault": "http500", "statusCode": 404 }""", 500)]
    [InlineData("""{ "failureRate": 1, "statusCode": 502 }""", 502)]
    [InlineData("""{ "fault": "exception" }""", 500)]
    [InlineData("""{ "fault": "error", "throwException": true }""", 500)]
    public async Task A_requested_fault_answers_with_the_status_code_as_problem_json(string request, int expected)
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await SimulateAsync(client, request);
        var problem = await response.JsonAsync();

        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(expected, problem.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task A_failure_rate_of_zero_never_fails_and_a_rate_of_one_always_fails()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        var never = new List<HttpStatusCode>();
        var always = new List<HttpStatusCode>();
        for (var i = 0; i < 20; i++)
        {
            using var ok = await SimulateAsync(client, """{ "failureRate": 0 }""");
            using var failed = await SimulateAsync(client, """{ "failureRate": 1, "statusCode": 503 }""");
            never.Add(ok.StatusCode);
            always.Add(failed.StatusCode);
        }

        Assert.All(never, status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.All(always, status => Assert.Equal(HttpStatusCode.ServiceUnavailable, status));
    }

    [Fact]
    public async Task The_simulation_can_be_driven_with_a_query_string()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var failed = await client.GetAsync("/api/diagnostics/simulate?fault=error&statusCode=504");
        using var slow = await client.GetAsync("/api/diagnostics/simulate?delayMs=20");

        Assert.Equal(HttpStatusCode.GatewayTimeout, failed.StatusCode);
        Assert.Equal("delay", (await slow.JsonAsync()).GetProperty("simulated").GetString());
    }

    [Theory]
    [InlineData("""{ "delayMs": -1 }""", "delayMs")]
    [InlineData("""{ "delayMs": 5001 }""", "delayMs")]
    [InlineData("""{ "fault": "meltdown" }""", "fault")]
    [InlineData("""{ "fault": "error", "statusCode": 418 }""", "statusCode")]
    [InlineData("""{ "statusCode": 200 }""", "statusCode")]
    [InlineData("""{ "failureRate": 1.5 }""", "failureRate")]
    [InlineData("""{ "failureRate": -0.1 }""", "failureRate")]
    public async Task A_control_outside_its_bounds_is_a_400_that_names_the_control(string request, string key)
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();
        using var counted = factory.Collect<long>("orderops.faults.simulated");

        var clock = Stopwatch.StartNew();
        using var response = await SimulateAsync(client, request);
        clock.Stop();
        var problem = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(problem.GetProperty("errors").TryGetProperty(key, out _), problem.ToString());
        Assert.Empty(counted.GetMeasurementSnapshot());
        Assert.True(clock.ElapsedMilliseconds < 2000, "A refused request must not wait.");
    }

    [Fact]
    public async Task The_longest_delay_comes_from_the_settings()
    {
        var settings = new Dictionary<string, string?> { ["Diagnostics:MaxDelayMs"] = "100" };
        await using var factory = new OrderOpsFactory(new FactoryOptions { Settings = settings });
        using var client = factory.CreateAppClient();

        using var refused = await SimulateAsync(client, """{ "delayMs": 101 }""");
        using var accepted = await SimulateAsync(client, """{ "delayMs": 100 }""");
        var status = await client.GetFromJsonAsync<JsonElement>("/api/diagnostics/status");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("between 0 and 100", (await refused.JsonAsync()).GetProperty("errors").GetProperty("delayMs")[0].GetString());
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(100, status.GetProperty("maxDelayMs").GetInt32());
    }

    [Fact]
    public async Task Every_injected_fault_is_counted_by_kind_and_status_code()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();
        using var counted = factory.Collect<long>("orderops.faults.simulated");

        (await SimulateAsync(client, """{ "delayMs": 10 }""")).Dispose();
        (await SimulateAsync(client, """{ "fault": "error", "statusCode": 503 }""")).Dispose();
        (await SimulateAsync(client, """{ "fault": "exception" }""")).Dispose();
        (await SimulateAsync(client, """{ "fault": "none" }""")).Dispose();

        var measurements = counted.GetMeasurementSnapshot().Select(m => ((string)m.Tags["kind"]!, (int)m.Tags["status_code"]!, m.Value)).ToArray();
        Assert.Equal([("delay", 200, 1L), ("error", 503, 1L), ("exception", 500, 1L)], measurements);
    }

    [Fact]
    public async Task The_health_endpoints_answer_while_a_fault_is_running_and_after_it()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        await AssertHealthyAsync(client);
        var slowFailure = SimulateAsync(client, """{ "fault": "error", "statusCode": 503, "delayMs": 1200 }""");
        var clock = Stopwatch.StartNew();
        await AssertHealthyAsync(client);
        var healthMs = clock.ElapsedMilliseconds;
        using var failed = await slowFailure;
        using var thrown = await SimulateAsync(client, """{ "fault": "exception" }""");
        await AssertHealthyAsync(client);

        Assert.True(healthMs < 1000, $"The health checks took {healthMs} ms while a delayed fault was running.");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, thrown.StatusCode);
    }

    [Fact]
    public async Task The_pages_still_work_after_a_simulated_exception_and_the_site_keeps_serving_orders()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        (await SimulateAsync(client, """{ "fault": "exception" }""")).Dispose();
        var dashboard = await client.PageAsync("/");
        using var orders = await client.GetAsync("/api/orders");

        Assert.Equal("4", dashboard.TextOf("[data-kpi=orders]"));
        Assert.Equal(HttpStatusCode.OK, orders.StatusCode);
    }

    [Fact]
    public async Task The_diagnostics_page_shows_the_form_when_enabled_and_a_notice_when_not()
    {
        await using var on = new OrderOpsFactory();
        await using var off = new OrderOpsFactory(new FactoryOptions { Environment = "Production" });
        using var onClient = on.CreateAppClient();
        using var offClient = off.CreateAppClient();

        var enabled = await onClient.PageAsync("/diagnostics");
        var disabled = await offClient.PageAsync("/diagnostics");

        Assert.NotNull(enabled.QuerySelector("[data-diagnostics-form][data-endpoint='/api/diagnostics/simulate'][data-max-delay='5000']"));
        Assert.Null(enabled.QuerySelector("[data-diagnostics-disabled]"));
        Assert.NotNull(disabled.QuerySelector("[data-diagnostics-disabled]"));
        Assert.Null(disabled.QuerySelector("[data-diagnostics-form]"));
    }
}
