using System.IO;
using System.Text;

namespace GhostTextVsix.Completion;

/// <summary>
/// ソースファイルの文字コードを判別して読む。
/// </summary>
internal static class SourceFile
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);

    /// <summary>
    /// BOM か UTF-8 として読み、どちらでもなければ Windows の既定の文字コード（日本語版は Shift_JIS）で読む。
    /// </summary>
    public static string ReadAllText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try
        {
            using (var reader = new StreamReader(new MemoryStream(bytes), StrictUtf8, detectEncodingFromByteOrderMarks: true))
            {
                return reader.ReadToEnd();
            }
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Default.GetString(bytes);
        }
    }
}
