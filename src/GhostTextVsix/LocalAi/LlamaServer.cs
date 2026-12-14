using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using GhostTextVsix.Completion;

namespace GhostTextVsix.LocalAi;

/// <summary>
/// 内蔵の llama-server を用意して起動する。ほかの Visual Studio が起動済みなら、それを共有する。
/// Dispose すると使うのをやめる。使っているのが自分だけなら、サーバーはそこで終了する。
/// </summary>
internal sealed class LlamaServer : IDisposable
{
    private const string JobName = @"Local\re-code-llama-server";

    // 大きなモデルを低速なディスクから読む場合でも、これより長くはかからない。
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

    // この時間だけ補完を頼まれなければ、モデルをメモリから降ろす。次に頼まれたときに自動で読み込み直す。
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(10);

    private readonly SharedJob _job;

    private LlamaServer(SharedJob job, InfillClient client)
    {
        _job = job;
        Client = client;
    }

    public InfillClient Client { get; }

    /// <summary>
    /// 必要なファイルを揃えてサーバーを起動し、補完を受け付けられるまで待つ。
    /// </summary>
    /// <param name="dataDirectory">ダウンロードしたファイルを置くフォルダー。</param>
    /// <param name="model">使うモデル。</param>
    /// <param name="progress">ダウンロードの進み具合（0 から 1）。</param>
    public static async Task<LlamaServer> StartAsync(
        string dataDirectory,
        AiAsset model,
        IProgress<double> progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(dataDirectory);

        // 複数の Visual Studio が同時にダウンロードや起動をしないよう、順番に行う。
        using (await AcquireLockAsync(Path.Combine(dataDirectory, "setup.lock"), cancellationToken).ConfigureAwait(false))
        {
            var modelPath = Path.Combine(dataDirectory, "models", model.FileName);
            var serverDirectory = Path.Combine(dataDirectory, "server-" + AiAssets.ServerVersion);
            await PrepareFilesAsync(serverDirectory, model, modelPath, progress, cancellationToken).ConfigureAwait(false);

            var job = new SharedJob(JobName);
            try
            {
                var endpointPath = Path.Combine(dataDirectory, "server.txt");
                var client = await FindRunningAsync(job, endpointPath, model, cancellationToken).ConfigureAwait(false)
                    ?? await LaunchAsync(job, serverDirectory, model, modelPath, endpointPath, cancellationToken).ConfigureAwait(false);
                return new LlamaServer(job, client);
            }
            catch
            {
                job.Dispose();
                throw;
            }
        }
    }

    public void Dispose()
    {
        _job.Dispose();
    }

    private static async Task PrepareFilesAsync(
        string serverDirectory,
        AiAsset model,
        string modelPath,
        IProgress<double> progress,
        CancellationToken cancellationToken)
    {
        var downloader = new AssetDownloader();
        if (!Directory.Exists(serverDirectory))
        {
            // 展開の途中で中断されたものを使わないよう、別の場所に展開してから名前を変える。
            var archivePath = serverDirectory + ".zip";
            var temporaryDirectory = serverDirectory + ".tmp";
            await downloader.EnsureAsync(AiAssets.Server, archivePath, new Progress<double>(), cancellationToken).ConfigureAwait(false);
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            ZipFile.ExtractToDirectory(archivePath, temporaryDirectory);
            Directory.Move(temporaryDirectory, serverDirectory);
            File.Delete(archivePath);
        }

        await downloader.EnsureAsync(model, modelPath, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// ほかの Visual Studio が起動したサーバーを探す。使えなければ終了させて null を返す。
    /// </summary>
    private static async Task<InfillClient> FindRunningAsync(
        SharedJob job,
        string endpointPath,
        AiAsset model,
        CancellationToken cancellationToken)
    {
        if (!job.HasProcess)
        {
            return null;
        }

        // server.txt には、1行目にポート番号、2行目にモデルのファイル名がある。
        var endpoint = File.Exists(endpointPath) ? File.ReadAllLines(endpointPath) : Array.Empty<string>();
        if (endpoint.Length == 2 && endpoint[1] == model.FileName)
        {
            var client = CreateClient(endpoint[0]);
            if (await client.IsReadyAsync(cancellationToken).ConfigureAwait(false))
            {
                return client;
            }
        }

        job.KillAll();
        return null;
    }

    private static async Task<InfillClient> LaunchAsync(
        SharedJob job,
        string serverDirectory,
        AiAsset model,
        string modelPath,
        string endpointPath,
        CancellationToken cancellationToken)
    {
        var port = FindFreePort().ToString(CultureInfo.InvariantCulture);
        var logPath = Path.Combine(Path.GetDirectoryName(endpointPath), "server.log");
        var startInfo = new ProcessStartInfo(Path.Combine(serverDirectory, "llama-server.exe"))
        {
            // 外部に公開せず、通信もさせない。ブラウザーで開いた Web サイトからの要求も拒否する。
            // ほかのソフトの邪魔をしないよう、精度と速さが落ちない範囲でメモリの使用量を抑える。
            // 値は tools/RecodeBench で測って決めた。
            Arguments = $"--model \"{modelPath}\" --host 127.0.0.1 --port {port} --offline --no-ui --no-slots"
                + " --cors-origins localhost"
                + " --parallel 1 --ctx-size 8192 --batch-size 2048 --ubatch-size 512"
                + " --cache-reuse 256 --cache-ram 0 --load-mode none"
                + $" --sleep-idle-seconds {IdleTimeout.TotalSeconds:0} --log-verbosity 2 --log-file \"{logPath}\""
                + $" {model.ServerArguments}",
            WorkingDirectory = serverDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // NVIDIA 専用の行列計算は、VRAM を 2～3 GB 余分に使う割に、補完の速さは変わらない。
        startInfo.EnvironmentVariables["GGML_VK_DISABLE_COOPMAT2"] = "1";

        using (var process = Process.Start(startInfo))
        {
            try
            {
                job.Add(process);

                // CPU で動く場合に、Visual Studio の操作が重くならないようにする。
                process.PriorityClass = ProcessPriorityClass.BelowNormal;

                var client = CreateClient(port);
                await WaitUntilReadyAsync(process, client, logPath, cancellationToken).ConfigureAwait(false);
                File.WriteAllLines(endpointPath, new[] { port, model.FileName });
                return client;
            }
            catch
            {
                // ほかの Visual Studio もジョブを開いていると、ジョブを閉じるだけでは終了しない。
                if (!process.HasExited)
                {
                    process.Kill();
                }

                throw;
            }
        }
    }

    private static async Task WaitUntilReadyAsync(
        Process process,
        InfillClient client,
        string logPath,
        CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        while (!await client.IsReadyAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
            {
                throw new InvalidOperationException($"ローカル AI を起動できませんでした。詳細: {logPath}");
            }

            if (watch.Elapsed > LoadTimeout)
            {
                throw new TimeoutException($"ローカル AI の起動が終わりません。詳細: {logPath}");
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// ファイルを排他で開くことでロックする。プロセスが落ちても OS が解放するので、ロックが残らない。
    /// </summary>
    private static async Task<IDisposable> AcquireLockAsync(string path, CancellationToken cancellationToken)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception) when (exception.HResult == sharingViolation)
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static int FindFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static InfillClient CreateClient(string port)
    {
        return new InfillClient(new Uri($"http://127.0.0.1:{port}/"));
    }
}
