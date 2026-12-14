using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GhostTextVsix.Completion;

namespace GhostTextVsix.Tests;

[TestClass]
public class InfillClientTests
{
    [TestMethod]
    [Timeout(10_000)]
    public async Task CompleteAsync_StopsReadingWhenBlockIsComplete()
    {
        string body = null;
        using (var server = new TestServer(async context =>
        {
            body = await new StreamReader(context.Request.InputStream, Encoding.UTF8).ReadToEndAsync();
            var output = context.Response.OutputStream;
            foreach (var content in new[] { " {\n", "    return 0;\n", "}\n", "int next" })
            {
                var data = Encoding.UTF8.GetBytes($"data: {JsonSerializer.Serialize(new { content, stop = false })}\n\n");
                await output.WriteAsync(data, 0, data.Length);
                await output.FlushAsync();
            }

            // 終わりを送らずに待つ。受信側が自分で打ち切らなければ、テストは時間切れになる。
            await Task.Delay(Timeout.Infinite);
        }))
        {
            Suggestion partial = null;
            var suggestion = await new InfillClient(server.Url).CompleteAsync(
                TestContexts.Create("// 開始\nint f()|\nint g();\n"), value => partial = value, CancellationToken.None);

            Assert.AreEqual(" {\n    return 0;\n}", suggestion.Text);
            Assert.AreEqual(" {", partial.Text);
        }

        using (var request = JsonDocument.Parse(body))
        {
            Assert.AreEqual("// 開始\n", request.RootElement.GetProperty("input_prefix").GetString());
            Assert.AreEqual("int f()", request.RootElement.GetProperty("prompt").GetString());
            Assert.AreEqual("\nint g();\n", request.RootElement.GetProperty("input_suffix").GetString());
        }
    }

    [TestMethod]
    [Timeout(10_000)]
    public async Task CompleteAsync_CanBeCanceledWhileWaiting()
    {
        using (var server = new TestServer(_ => Task.Delay(Timeout.Infinite)))
        using (var cancellation = new CancellationTokenSource(100))
        {
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => new InfillClient(server.Url)
                .CompleteAsync(TestContexts.Create("int |"), null, cancellation.Token));
        }
    }
}
