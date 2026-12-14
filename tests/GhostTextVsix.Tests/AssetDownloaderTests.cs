using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using GhostTextVsix.LocalAi;

namespace GhostTextVsix.Tests;

[TestClass]
public class AssetDownloaderTests
{
    private static readonly byte[] Content = Enumerable.Range(0, 100_000).Select(i => (byte)(i * 31)).ToArray();

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "re-code-tests-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "model.gguf");

    [TestInitialize]
    public void CreateDirectory()
    {
        Directory.CreateDirectory(_directory);
    }

    [TestCleanup]
    public void DeleteDirectory()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [TestMethod]
    public async Task EnsureAsync_ResumesFromPartialFile()
    {
        const int downloaded = 40_000;
        File.WriteAllBytes(FilePath + ".part", Content.Take(downloaded).ToArray());
        string range = null;
        using (var server = new TestServer(async context =>
        {
            range = context.Request.Headers["Range"];
            context.Response.StatusCode = 206;
            await context.Response.OutputStream.WriteAsync(Content, downloaded, Content.Length - downloaded);
        }))
        {
            await EnsureAsync(server, GetSha256(Content));
        }

        Assert.AreEqual($"bytes={downloaded}-", range);
        CollectionAssert.AreEqual(Content, File.ReadAllBytes(FilePath));
    }

    [TestMethod]
    public async Task EnsureAsync_RestartsWhenServerCannotResume()
    {
        File.WriteAllBytes(FilePath + ".part", new byte[10]);
        using (var server = new TestServer(
            context => context.Response.OutputStream.WriteAsync(Content, 0, Content.Length)))
        {
            await EnsureAsync(server, GetSha256(Content));
        }

        CollectionAssert.AreEqual(Content, File.ReadAllBytes(FilePath));
    }

    [TestMethod]
    public async Task EnsureAsync_RejectsTamperedFile()
    {
        using (var server = new TestServer(
            context => context.Response.OutputStream.WriteAsync(Content, 0, Content.Length)))
        {
            await Assert.ThrowsExactlyAsync<InvalidDataException>(
                () => EnsureAsync(server, GetSha256(new byte[1])));
        }

        Assert.AreEqual(0, Directory.GetFiles(_directory).Length);
    }

    private Task EnsureAsync(TestServer server, string sha256)
    {
        var asset = new AiAsset("model.gguf", server.Url.ToString(), Content.Length, sha256);
        return new AssetDownloader().EnsureAsync(asset, FilePath, new Progress<double>(), CancellationToken.None);
    }

    private static string GetSha256(byte[] bytes)
    {
        using (var algorithm = SHA256.Create())
        {
            return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-", string.Empty);
        }
    }
}
