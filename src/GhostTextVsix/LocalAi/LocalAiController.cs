using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GhostTextVsix.Completion;
using GhostTextVsix.Diagnostics;
using GhostTextVsix.Settings;

namespace GhostTextVsix.LocalAi;

internal enum LocalAiState
{
    Stopped,
    Preparing,
    Running,
    Failed
}

/// <summary>
/// ローカル AI の起動と停止を受け持つ。状態の変更は任意のスレッドから通知する。
/// </summary>
[Export]
internal sealed class LocalAiController : IDisposable
{
    // 起動してからこの時間内に落ちたら、起動し直しても直らないとみなして止める。
    private static readonly TimeSpan MinHealthyTime = TimeSpan.FromMinutes(1);

    private static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "re-code");

    private readonly RecodeSettings _settings;
    private readonly RecodeLogger _logger;
    private readonly object _lock = new();

    private CancellationTokenSource _running;
    private LlamaServer _server;
    private DateTime _startedAt;

    [ImportingConstructor]
    public LocalAiController(RecodeSettings settings, RecodeLogger logger)
    {
        _settings = settings;
        _logger = logger;
    }

    /// <summary>状態かダウンロードの進み具合が変わったときに起きる。</summary>
    public event EventHandler Changed;

    /// <summary>動いていたローカル AI が止まったので、起動し直してほしいときに起きる。</summary>
    public event EventHandler RestartNeeded;

    public LocalAiState State { get; private set; }

    /// <summary>モデルをダウンロードした割合（0 から 1）。ダウンロード中でなければ null。</summary>
    public double? DownloadProgress { get; private set; }

    /// <summary>失敗した理由。失敗していなければ null。</summary>
    public string ErrorMessage { get; private set; }

    /// <summary>補完の依頼先。起動していなければ null。</summary>
    public InfillClient Client { get; private set; }

    /// <summary>
    /// GPU で動くか。CPU では文脈の読み込みに時間がかかるため、渡す量を減らす。
    /// </summary>
    public bool IsGpuAvailable { get; } = VideoMemory.GetDedicatedBytes() >= 2L * 1024 * 1024 * 1024;

    public void Start()
    {
        CancellationToken cancellationToken;
        lock (_lock)
        {
            if (State is LocalAiState.Preparing or LocalAiState.Running)
            {
                return;
            }

            _running = new CancellationTokenSource();
            cancellationToken = _running.Token;
            State = LocalAiState.Preparing;
            ErrorMessage = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        _ = Task.Run(() => StartServerAsync(cancellationToken));
    }

    public void Stop()
    {
        lock (_lock)
        {
            Reset(LocalAiState.Stopped, errorMessage: null);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 設定が変わったので、動いていれば起動し直す。
    /// </summary>
    public void Restart()
    {
        if (State is LocalAiState.Preparing or LocalAiState.Running)
        {
            Stop();
            Start();
        }
    }

    /// <summary>
    /// 補完の依頼に失敗したことを受け取る。サーバーが落ちていれば、起動し直すよう知らせる。
    /// </summary>
    public async Task ReportFailureAsync(InfillClient client, Exception exception)
    {
        _logger.Error("補完の生成に失敗しました。", exception);
        if (await client.IsReadyAsync(CancellationToken.None).ConfigureAwait(false))
        {
            return;
        }

        bool needsRestart;
        lock (_lock)
        {
            // 古いサーバーへの依頼の失敗は、今のサーバーとは関係がない。
            if (State != LocalAiState.Running || Client != client)
            {
                return;
            }

            needsRestart = DateTime.UtcNow - _startedAt >= MinHealthyTime;
            if (needsRestart)
            {
                Reset(LocalAiState.Stopped, errorMessage: null);
            }
            else
            {
                Reset(LocalAiState.Failed, "ローカル AI が停止しました。");
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        if (needsRestart)
        {
            RestartNeeded?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            Reset(LocalAiState.Stopped, errorMessage: null);
        }
    }

    private async Task StartServerAsync(CancellationToken cancellationToken)
    {
        LlamaServer server = null;
        try
        {
            InfillClient client;
            if (_settings.ExternalServerUrl != null)
            {
                client = new InfillClient(_settings.ExternalServerUrl);
                if (!await client.IsReadyAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new IOException($"{_settings.ExternalServerUrl} に接続できません。");
                }
            }
            else
            {
                var model = AiAssets.GetModel(_settings.Model);
                server = await LlamaServer
                    .StartAsync(DataDirectory, model, new DownloadReporter(this, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
                client = server.Client;
            }

            lock (_lock)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _server = server;
                _startedAt = DateTime.UtcNow;
                Client = client;
                State = LocalAiState.Running;
                DownloadProgress = null;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            server?.Dispose();
            lock (_lock)
            {
                // 利用者が止めた場合は、すでに Stop が状態を変えている。
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                Reset(LocalAiState.Failed, exception.Message);
            }

            _logger.Error("ローカル AI を起動できませんでした。", exception);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Reset(LocalAiState state, string errorMessage)
    {
        _running?.Cancel();
        _running?.Dispose();
        _running = null;
        _server?.Dispose();
        _server = null;
        Client = null;
        DownloadProgress = null;
        ErrorMessage = errorMessage;
        State = state;
    }

    /// <summary>
    /// ダウンロードの進み具合を、1% 進むごとに通知する。
    /// </summary>
    private sealed class DownloadReporter : IProgress<double>
    {
        private readonly LocalAiController _controller;
        private readonly CancellationToken _cancellationToken;
        private int _lastPercent = -1;

        public DownloadReporter(LocalAiController controller, CancellationToken cancellationToken)
        {
            _controller = controller;
            _cancellationToken = cancellationToken;
        }

        public void Report(double value)
        {
            var percent = (int)(value * 100);
            if (percent == _lastPercent)
            {
                return;
            }

            _lastPercent = percent;
            lock (_controller._lock)
            {
                // 止めた後に、次の起動の表示を古い値で上書きしない。
                if (_cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                _controller.DownloadProgress = value;
            }

            _controller.Changed?.Invoke(_controller, EventArgs.Empty);
        }
    }
}
