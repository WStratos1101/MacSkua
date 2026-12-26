using Skua.Core.Scripts;
using Xunit;

namespace Skua.Tests;

public class BoundaryChecksTests
{
    [Theory]
    [InlineData("town-Battleon-7Nov25.swf")]
    [InlineData("Yulgar_2.swf")]
    [InlineData("Map Name.SWF")]
    public void Ordinary_map_file_names_are_safe(string fileName)
    {
        Assert.True(ScriptMap.IsSafeMapFileName(fileName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("town.swf\" & calc & \".swf")]
    [InlineData("town&calc.swf")]
    [InlineData("%COMSPEC%.swf")]
    [InlineData("a|b.swf")]
    [InlineData("..swf")]
    [InlineData("town.exe")]
    [InlineData("sub/town.swf")]
    public void Map_file_names_that_could_reach_the_shell_are_refused(string? fileName)
    {
        Assert.False(ScriptMap.IsSafeMapFileName(fileName));
    }
}
