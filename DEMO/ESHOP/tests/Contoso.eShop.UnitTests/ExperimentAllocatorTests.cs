using Contoso.eShop.Core;

namespace Contoso.eShop.UnitTests;

public sealed class ExperimentAllocatorTests
{
    [Fact]
    public void AllocationIsStableAndApproximatelyBalanced()
    {
        var allocations = Enumerable.Range(0, 1000)
            .Select(i => ExperimentAllocator.Allocate("checkout-run", $"session-{i}"))
            .ToArray();

        Assert.All(allocations, variant => Assert.Contains(variant, new[] { "VariantA", "VariantB" }));
        Assert.InRange(allocations.Count(v => v == "VariantA"), 400, 600);
        Assert.InRange(allocations.Count(v => v == "VariantB"), 400, 600);
        Assert.Equal(ExperimentAllocator.Allocate("checkout-run", "session-42"), allocations[42]);
    }

    [Fact]
    public void ChangingRunOrSessionCanChangeTheAssignment()
    {
        var sessions = Enumerable.Range(0, 100).Select(i => $"session-{i}").ToArray();

        Assert.Contains(sessions, session =>
            ExperimentAllocator.Allocate("run-a", session) != ExperimentAllocator.Allocate("run-b", session));
        Assert.Contains(sessions, session =>
            ExperimentAllocator.Allocate("run-a", session) != ExperimentAllocator.Allocate("run-a", session + "-other"));
    }

    [Theory]
    [InlineData("", "session")]
    [InlineData(" ", "session")]
    [InlineData("run", "")]
    [InlineData("run", " ")]
    [InlineData(null, "session")]
    [InlineData("run", null)]
    public void EmptyInputsAreRejected(string? run, string? session)
    {
        Assert.Throws<ArgumentException>(() => ExperimentAllocator.Allocate(run, session));
    }
}
