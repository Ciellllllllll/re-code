using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace GhostTextVsix.Tests;

/// <summary>
/// 決まった応答を返す、テスト用の HTTP サーバー。
/// </summary>
internal sealed class TestServer : IDisposable
{
    private readonly HttpListener _listener = new();

    public TestServer(Func<HttpListenerContext, Task> respondAsync)
    {
        Url = new Uri($"http://localhost:{FindFreePort()}/");
        _listener.Prefixes.Add(Url.ToString());
        _listener.Start();
        _ = Task.Run(() => RunAsync(respondAsync));
    }

    public Uri Url { get; }

    public void Dispose()
    {
        _listener.Close();
    }

    private async Task RunAsync(Func<HttpListenerContext, Task> respondAsync)
    {
        try
        {
            while (true)
            {
                var context = await _listener.GetContextAsync();
                await respondAsync(context);
                context.Response.Close();
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
        {
            // テストが終わって閉じられたか、相手が切断した。
        }
    }

    private static int FindFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
