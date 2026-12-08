using Northwind.OrderOps.UnitTests.Support;
using Northwind.OrderOps.Web.Models;

namespace Northwind.OrderOps.UnitTests.Services;

public class DiagnosticsSimulatorTests
{
    private static TestApp Create(bool enabled = true, int maxDelayMs = 1000) => TestApp.Create(settings: new Dictionary<string, string?>
    {
        ["Diagnostics:Enabled"] = enabled ? "true" : "false",
        ["Diagnostics:MaxDelayMs"] = maxDelayMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
    });

    private static DiagnosticsSimulator SimulatorOf(TestApp app) => app.Services.GetRequiredService<DiagnosticsSimulator>();

    [Fact]
    public void Nothing_asked_means_nothing_happens()
    {
        using var app = Create();

        var result = SimulatorOf(app).Plan(null, randomValue: 0);

        Assert.True(result.Succeeded);
        Assert.Equal(new SimulationPlan("none", 0, 500, Fail: false, Throw: false), result.Value);
    }

    [Theory]
    [InlineData("error", null, "error", 500, false)]
    [InlineData("ERROR", 503, "error", 503, false)]
    [InlineData("http500", 404, "error", 500, false)]
    [InlineData("exception", null, "exception", 500, true)]
    public void A_fault_fails_the_request(string fault, int? statusCode, string kind, int status, bool thrown)
    {
        using var app = Create();

        var plan = SimulatorOf(app).Plan(new SimulationRequest { Fault = fault, StatusCode = statusCode }, 0.99).Value!;

        Assert.Equal((kind, status, true, thrown), (plan.Kind, plan.StatusCode, plan.Fail, plan.Throw));
    }

    [Fact]
    public void A_delay_alone_is_slow_but_successful_and_the_limit_is_inclusive()
    {
        using var app = Create(maxDelayMs: 1000);
        var simulator = SimulatorOf(app);

        var plan = simulator.Plan(new SimulationRequest { DelayMs = 1000 }, 0).Value!;

        Assert.Equal(("delay", 1000, false), (plan.Kind, plan.DelayMs, plan.Fail));
        Assert.Equal(1000, simulator.MaxDelayMs);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void A_delay_outside_the_bounds_is_refused(int delayMs)
    {
        using var app = Create(maxDelayMs: 1000);

        var result = SimulatorOf(app).Plan(new SimulationRequest { DelayMs = delayMs }, 0);

        Assert.Equal(["delayMs"], result.Errors.Keys);
        Assert.Contains("between 0 and 1000", result.Errors["delayMs"][0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(418)]
    [InlineData(0)]
    public void Only_error_status_codes_from_the_allowed_list_can_be_simulated(int statusCode)
    {
        using var app = Create();

        var result = SimulatorOf(app).Plan(new SimulationRequest { Fault = "error", StatusCode = statusCode }, 0);

        Assert.Equal(["statusCode"], result.Errors.Keys);
    }

    [Theory]
    [InlineData(0.30, 0.29, true)]
    [InlineData(0.30, 0.30, false)]
    [InlineData(1.0, 0.999, true)]
    [InlineData(0.0, 0.0, false)]
    public void The_failure_rate_is_compared_with_the_random_value(double rate, double random, bool fails)
    {
        using var app = Create();

        var plan = SimulatorOf(app).Plan(new SimulationRequest { FailureRate = rate, StatusCode = 503 }, random).Value!;

        Assert.Equal(fails, plan.Fail);
        Assert.Equal(fails ? "error" : "none", plan.Kind);
        Assert.Equal(503, plan.StatusCode);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void A_failure_rate_outside_zero_to_one_is_refused(double rate)
    {
        using var app = Create();

        var result = SimulatorOf(app).Plan(new SimulationRequest { FailureRate = rate }, 0);

        Assert.Equal(["failureRate"], result.Errors.Keys);
    }

    [Fact]
    public void Asking_to_throw_only_matters_when_the_request_fails()
    {
        using var app = Create();
        var simulator = SimulatorOf(app);

        Assert.Equal("none", simulator.Plan(new SimulationRequest { ThrowException = true }, 0).Value!.Kind);
        Assert.Equal("exception", simulator.Plan(new SimulationRequest { Fault = "error", ThrowException = true }, 0).Value!.Kind);
    }

    [Fact]
    public void Every_bad_control_is_reported_at_once()
    {
        using var app = Create();

        var result = SimulatorOf(app).Plan(new SimulationRequest { Fault = "meltdown", DelayMs = 99_999, StatusCode = 1, FailureRate = 7 }, 0);

        Assert.Equivalent(new[] { "fault", "delayMs", "statusCode", "failureRate" }, result.Errors.Keys);
    }

    [Fact]
    public void Simulated_faults_are_counted_by_kind_and_status_and_a_plain_request_is_not()
    {
        using var app = Create();
        using var faults = app.Collect<long>("orderops.faults.simulated");
        var simulator = SimulatorOf(app);

        simulator.Record(simulator.Plan(null, 0).Value!);
        simulator.Record(simulator.Plan(new SimulationRequest { DelayMs = 200 }, 0).Value!);
        simulator.Record(simulator.Plan(new SimulationRequest { Fault = "error", StatusCode = 503 }, 0).Value!);

        var measurements = faults.GetMeasurementSnapshot();
        Assert.Equal(2, measurements.Count);
        Assert.Equal(("delay", 200), (measurements[0].Tags["kind"], measurements[0].Tags["status_code"]));
        Assert.Equal(("error", 503), (measurements[1].Tags["kind"], measurements[1].Tags["status_code"]));
    }

    [Theory]
    [InlineData("Diagnostics:Enabled", true)]
    [InlineData("Diagnostics:EnableSimulation", true)]
    [InlineData("Diagnostics:Enabled", false)]
    public void Either_switch_enables_the_simulation_and_it_is_off_by_default(string key, bool value)
    {
        using var app = TestApp.Create(settings: new Dictionary<string, string?> { [key] = value ? "true" : "false" });
        using var untouched = TestApp.Create();

        Assert.Equal(value, SimulatorOf(app).Enabled);
        Assert.False(SimulatorOf(untouched).Enabled);
        Assert.Equal(5000, SimulatorOf(untouched).MaxDelayMs);
    }
}
