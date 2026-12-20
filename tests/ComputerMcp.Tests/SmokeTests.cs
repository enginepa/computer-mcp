using Xunit;

namespace ComputerMcp.Tests;

public sealed class SmokeTests
{
    [Fact]
    public void ProbeModeReturnsZero()
    {
        int code = Program.Main(["--probe"]);
        Assert.Equal(0, code);
    }
}
