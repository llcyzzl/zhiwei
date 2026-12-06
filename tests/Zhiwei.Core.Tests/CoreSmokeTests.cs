using Zhiwei.Core;

namespace Zhiwei.Core.Tests;

public class CoreSmokeTests
{
    [Fact]
    public void ErrorCodes_AreUniqueAndUppercase()
    {
        Assert.NotEmpty(ErrorCodes.All);
        Assert.Equal(ErrorCodes.All.Count, ErrorCodes.All.Distinct().Count());
        Assert.All(ErrorCodes.All, code => Assert.Matches("^[A-Z][A-Z0-9_]+$", code));
    }

    [Fact]
    public void AppInfo_HasProductIdentity()
    {
        Assert.Equal("zhiwei", AppInfo.ProductName);
        Assert.Equal("知微", AppInfo.DisplayName);
        Assert.Matches(@"^\d+\.\d+\.\d+$", AppInfo.Version);
    }

    [Fact]
    public void DataDirectory_EndsWithProductName()
    {
        Assert.EndsWith(Path.Combine("zhiwei"), AppInfo.DataDirectory);
    }
}
