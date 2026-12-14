using GhostTextVsix.Completion;

namespace GhostTextVsix.Tests;

[TestClass]
public class PathFilterTests
{
    [TestMethod]
    [DataRow(@"C:\Game\src\Player.cpp", true)]
    [DataRow(@"C:\Game\src\environment.h", true)]
    [DataRow(@"C:\Game\.env", false)]
    [DataRow(@"C:\Game\.env.local", false)]
    [DataRow(@"C:\Game\Secrets.h", false)]
    [DataRow(@"C:\Game\server.PEM", false)]
    [DataRow(@"C:\Game\x64\Debug\generated.h", false)]
    public void IsAllowed_ExcludesSecretsAndBuildOutputs(string path, bool expected)
    {
        Assert.AreEqual(expected, PathFilter.IsAllowed(path));
    }
}
