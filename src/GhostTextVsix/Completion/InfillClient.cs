using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GhostTextVsix.Completion;

/// <summary>
/// llama-server の /infill を呼び、カーソル位置に入るコードを生成させる。
/// </summary>
internal sealed class InfillClient
{
    private const int MaxTokens = 128;
    private const int MaxInlineTokens = 48;
    private const int MaxPredictMilliseconds = 3000;

    private readonly Uri _baseUrl;

    public InfillClient(Uri baseUrl)
    {
        _baseUrl = baseUrl;
    }

    /// <summary>
    /// 補完を生成する。生成の途中経過は onProgress に渡す。表示する補完がなければ null を返す。
    /// </summary>
    public async Task<Suggestion> CompleteAsync(
        CompletionContext context,
        Action<Suggestion> onProgress,
        CancellationToken cancellationToken)
    {
        var request = CreateRequest("infill", "POST");

        // HttpClient は応答の受信中に中断しても、残りを読み切るまで接続を閉じない。
        // Abort なら即座に切断され、サーバーも生成をやめて次の要求に移れる。
        using (cancellationToken.Register(request.Abort))
        {
            try
            {
                var body = CreateBody(context, context.IsMidLine ? MaxInlineTokens : MaxTokens);
                using (var stream = await request.GetRequestStreamAsync().ConfigureAwait(false))
                {
                    await stream.WriteAsync(body, 0, body.Length, cancellationToken).ConfigureAwait(false);
                }

                using (var response = await request.GetResponseAsync().ConfigureAwait(false))
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    return await ReadSuggestionAsync(reader, request, context, onProgress).ConfigureAwait(false);
                }
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }
    }

    /// <summary>
    /// サーバーがモデルを読み終え、補完を受け付けられる状態かを返す。
    /// </summary>
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        var request = CreateRequest("health", "GET");
        using (cancellationToken.Register(request.Abort))
        {
            try
            {
                using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                {
                    return response.StatusCode == HttpStatusCode.OK;
                }
            }
            catch (WebException)
            {
                // 起動中は接続できないか、503 が返る。
                return false;
            }
        }
    }

    private static async Task<Suggestion> ReadSuggestionAsync(
        StreamReader reader,
        HttpWebRequest request,
        CompletionContext context,
        Action<Suggestion> onProgress)
    {
        const string dataPrefix = "data: ";
        var generated = new StringBuilder();
        var shownLineCount = 0;
        string line;
        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
        {
            if (!line.StartsWith(dataPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            using (var document = JsonDocument.Parse(line.Substring(dataPrefix.Length)))
            {
                var root = document.RootElement;
                if (root.TryGetProperty("content", out var content))
                {
                    generated.Append(content.GetString());
                }

                if (root.TryGetProperty("stop", out var stop) && stop.ValueKind == JsonValueKind.True)
                {
                    var isCutOff = root.TryGetProperty("stop_type", out var stopType)
                        && stopType.GetString() == "limit";
                    return SuggestionBuilder.Build(generated.ToString(), context, isCutOff);
                }
            }

            // 必要な分が揃ったら、残りの生成を待たずに打ち切る。
            var text = generated.ToString();
            if (SuggestionBuilder.IsComplete(text, context))
            {
                request.Abort();
                return SuggestionBuilder.Build(text, context, isCutOff: false);
            }

            // 最初の行が揃った時点で先に見せる。以降の行は、まとめて最後に足す。
            if (shownLineCount == 0 && text.TrimStart().IndexOf('\n') >= 0)
            {
                var partial = SuggestionBuilder.Build(text, context, isCutOff: true);
                if (partial != null)
                {
                    shownLineCount = 1;
                    onProgress?.Invoke(partial);
                }
            }
        }

        throw new IOException("llama-server の応答が途中で切れました。");
    }

    private static byte[] CreateBody(CompletionContext context, int maxTokens)
    {
        using (var buffer = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("input_prefix", context.Before);

                // 行頭の空白は渡さない。空白で終わる入力は、単語の区切りが学習時と変わり精度が落ちる。
                writer.WriteString("prompt", context.IsLineStart ? string.Empty : context.LinePrefix);
                writer.WriteString("input_suffix", context.LineSuffix + "\n" + context.After);
                WriteRelatedFiles(writer, context.RelatedFiles);

                writer.WriteNumber("n_predict", maxTokens);
                writer.WriteNumber("t_max_predict_ms", MaxPredictMilliseconds);
                writer.WriteBoolean("stream", true);
                writer.WriteBoolean("cache_prompt", true);

                // 同じ場所では同じ補完を返すよう、最も確率の高い候補だけを選ばせる。
                writer.WriteNumber("top_k", 1);
                writer.WriteStartArray("samplers");
                writer.WriteStringValue("top_k");
                writer.WriteEndArray();

                // CodeGemma は終わりの記号を普通の文字として出すので、補完に混ざらないようここで止める。
                writer.WriteStartArray("stop");
                writer.WriteStringValue("<|file_separator|>");
                if (context.IsMidLine)
                {
                    writer.WriteStringValue("\n");
                }

                writer.WriteEndArray();

                writer.WriteEndObject();
            }

            return buffer.ToArray();
        }
    }

    private static void WriteRelatedFiles(Utf8JsonWriter writer, IReadOnlyList<RelatedFile> files)
    {
        writer.WriteStartArray("input_extra");
        foreach (var file in files)
        {
            writer.WriteStartObject();
            writer.WriteString("filename", file.Name);
            writer.WriteString("text", file.Text);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private HttpWebRequest CreateRequest(string path, string method)
    {
        var request = WebRequest.CreateHttp(new Uri(_baseUrl, path));
        request.Method = method;
        request.ContentType = "application/json";

        // ローカル通信がプロキシや TCP の遅延送信で待たされないようにする。
        request.Proxy = null;
        request.ServicePoint.Expect100Continue = false;
        request.ServicePoint.UseNagleAlgorithm = false;
        return request;
    }
}
