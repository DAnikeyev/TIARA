namespace Tiara.Tests;

public class SkeletonTest
{
    [Fact]
    public void Skeleton_Test()
    {
        Assert.Equal("Tiara", Tiara.Core.VersionInfo.Name);
    }
}
