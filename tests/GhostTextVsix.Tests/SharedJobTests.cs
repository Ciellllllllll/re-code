using System;
using System.Diagnostics;
using GhostTextVsix.LocalAi;

namespace GhostTextVsix.Tests;

[TestClass]
public class SharedJobTests
{
    [TestMethod]
    public void Dispose_KillsProcessOnlyWhenLastUserLeaves()
    {
        var name = @"Local\re-code-test-" + Guid.NewGuid().ToString("N");
        var startInfo = new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using (var process = Process.Start(startInfo))
        {
            var first = new SharedJob(name);
            first.Add(process);
            var second = new SharedJob(name);
            Assert.IsTrue(second.HasProcess);

            first.Dispose();
            Assert.IsFalse(process.WaitForExit(500));

            second.Dispose();
            Assert.IsTrue(process.WaitForExit(5000));
        }
    }
}
