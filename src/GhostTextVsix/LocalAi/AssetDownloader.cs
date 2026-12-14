using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace GhostTextVsix.LocalAi;

/// <summary>
/// ファイルをダウンロードし、ハッシュ値を確かめてから使える状態にする。
/// 中断しても、次回は続きから再開する。
/// </summary>
internal sealed class AssetDownloader
{
    private const int BufferSize = 1024 * 1024;

    // 受信がこの時間止まったら、接続が切れたとみなす。
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    private static readonly HttpClient Client = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// ファイルがなければダウンロードする。進み具合は 0 から 1 で progress に渡す。
    /// </summary>
    public async Task EnsureAsync(
        AiAsset asset,
        string path,
        IProgress<double> progress,
        CancellationToken cancellationToken)
    {
        // 完成したファイルは、検証に成功したものだけがこの名前になる。
        if (File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var partialPath = path + ".part";
        EnsureFreeSpace(partialPath, asset.Size);
        await DownloadAsync(asset, partialPath, progress, cancellationToken).ConfigureAwait(false);

        var hash = await Task.Run(() => ComputeSha256(partialPath, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!string.Equals(hash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            // 壊れたファイルから再開しても直らないので、最初からやり直せるように消す。
            File.Delete(partialPath);
            throw new InvalidDataException("ダウンロードしたファイルが壊れています。もう一度起動してください。");
        }

        File.Move(partialPath, path);
    }

    private static async Task DownloadAsync(
        AiAsset asset,
        string partialPath,
        IProgress<double> progress,
        CancellationToken cancellationToken)
    {
        using (var file = new FileStream(
            partialPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, BufferSize, useAsync: true))
        {
            if (file.Length > asset.Size)
            {
                file.SetLength(0);
            }

            if (file.Length == asset.Size)
            {
                return;
            }

            using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                stall.CancelAfter(StallTimeout);
                try
                {
                    await ReceiveAsync(asset, file, progress, stall).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new IOException("ダウンロードが途中で止まりました。ネットワークを確認してください。");
                }
            }
        }
    }

    private static async Task ReceiveAsync(
        AiAsset asset,
        FileStream file,
        IProgress<double> progress,
        CancellationTokenSource stall)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, asset.Url);
        if (file.Length > 0)
        {
            request.Headers.Range = new RangeHeaderValue(file.Length, null);
        }

        using (request)
        using (var response = await Client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();

            // 配布元が途中からの取得に対応していなければ、最初から書き直す。
            if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                file.SetLength(0);
            }

            file.Seek(0, SeekOrigin.End);
            var buffer = new byte[BufferSize];
            using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (stall.Token.Register(source.Dispose))
            {
                while (true)
                {
                    var read = await ReadAsync(source, buffer, stall.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await file.WriteAsync(buffer, 0, read, stall.Token).ConfigureAwait(false);
                    stall.CancelAfter(StallTimeout);
                    progress.Report((double)file.Position / asset.Size);
                }
            }
        }

        if (file.Length != asset.Size)
        {
            throw new IOException("ダウンロードが途中で切れました。もう一度起動すると続きから再開します。");
        }
    }

    /// <summary>
    /// .NET Framework の受信ストリームは、受信待ちの間キャンセルに反応しない。
    /// キャンセル時にストリームを閉じ、そのときに起きる例外をキャンセルとして扱う。
    /// </summary>
    private static async Task<int> ReadAsync(Stream source, byte[] buffer, CancellationToken cancellationToken)
    {
        try
        {
            return await source.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static void EnsureFreeSpace(string partialPath, long size)
    {
        var downloaded = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
        var drive = new DriveInfo(Path.GetPathRoot(partialPath));
        if (drive.AvailableFreeSpace < size - downloaded)
        {
            var gigabytes = Math.Ceiling((size - downloaded) / 1e9);
            throw new IOException($"{drive.Name} の空き容量が足りません。あと {gigabytes:0} GB 必要です。");
        }
    }

    private static string ComputeSha256(string path, CancellationToken cancellationToken)
    {
        using (var algorithm = SHA256.Create())
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
        {
            var buffer = new byte[BufferSize];
            int read;
            while ((read = file.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                algorithm.TransformBlock(buffer, 0, read, null, 0);
            }

            algorithm.TransformFinalBlock(buffer, 0, 0);
            return BitConverter.ToString(algorithm.Hash).Replace("-", string.Empty);
        }
    }
}
