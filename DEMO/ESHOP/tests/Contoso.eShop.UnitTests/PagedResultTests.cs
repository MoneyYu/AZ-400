using Contoso.eShop.Core;

namespace Contoso.eShop.UnitTests;

public sealed class PagedResultTests
{
    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(20, 10, 2)]
    [InlineData(21, 10, 3)]
    [InlineData(int.MaxValue, 2, 1_073_741_824)]
    public void TotalPagesRoundsUpWithoutIntegerOverflow(int totalCount, int pageSize, int expected)
    {
        var result = new PagedResult<string>([], totalCount, 1, pageSize);

        Assert.Equal(expected, result.TotalPages);
    }

    [Fact]
    public void ItemsAreASnapshotOfTheInputCollection()
    {
        var input = new List<string> { "first" };
        var result = new PagedResult<string>(input, 1, 1, 10);
        input.Add("later");

        Assert.Equal("first", Assert.Single(result.Items));
    }
}
