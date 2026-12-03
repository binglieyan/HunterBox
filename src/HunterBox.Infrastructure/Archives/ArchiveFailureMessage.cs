using System.Globalization;
using System.Text.RegularExpressions;

namespace HunterBox.Infrastructure.Archives;

/// <summary>
/// 识别 SharpCompress 的字典超限异常并生成中文说明。
/// </summary>
/// <remarks>
/// SharpCompress 对 RAR4/RAR5/LZMA/LZMA2/PPMd 设有进程级字典/模型上限，
/// 超限消息形如「RAR5 dictionary size … is invalid or exceeds the maximum of … bytes」，
/// 与真正的压缩包损坏混在一起；这里只识别这一类错误，其余异常保持原措辞。
/// </remarks>
internal static class ArchiveFailureMessage
{
    private static readonly Regex DictionarySizeLimitPattern = new(
        @"(?<format>Rar[45]|LZMA2?|PPMd|Zstandard) dictionary size (?<size>\d{1,18}) is invalid or exceeds the maximum of (?<max>\d{1,18}) bytes",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex Lzma2HistoryLimitPattern = new(
        @"LZMA2 dictionary history needs at least (?<size>\d{1,18}) bytes, exceeding the configured limit of (?<max>\d{1,18}) bytes",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>判断异常链中是否有字典超限，并给出带归档字典与内置上限的中文说明。</summary>
    /// <param name="exception">解压失败异常（会检查内部异常链）。</param>
    /// <param name="description">成功时为中文字典超限说明；未识别时为空字符串。</param>
    /// <returns>是否识别为字典超限。</returns>
    internal static bool TryDescribeDictionaryLimit(Exception exception, out string description)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            Match match = DictionarySizeLimitPattern.Match(current.Message);
            if (match.Success)
            {
                description = FormatDescription(
                    match.Groups["format"].Value.ToUpperInvariant(),
                    match.Groups["size"].Value,
                    match.Groups["max"].Value);
                return true;
            }

            match = Lzma2HistoryLimitPattern.Match(current.Message);
            if (match.Success)
            {
                description = FormatDescription(
                    "LZMA2",
                    match.Groups["size"].Value,
                    match.Groups["max"].Value);
                return true;
            }
        }

        description = string.Empty;
        return false;
    }

    /// <summary>日志用的一句话：字典超限返回中文说明，其余异常沿用原始消息。</summary>
    /// <param name="exception">解压失败异常。</param>
    /// <returns>可写入日志的原因文本。</returns>
    internal static string Describe(Exception exception) =>
        TryDescribeDictionaryLimit(exception, out string description)
            ? description
            : exception.Message;

    private static string FormatDescription(string format, string sizeBytes, string maximumBytes) =>
        $"{format} 字典 {FormatSize(sizeBytes)}，超过内置上限 {FormatSize(maximumBytes)}";

    private static string FormatSize(string rawBytes)
    {
        if (!long.TryParse(rawBytes, NumberStyles.None, CultureInfo.InvariantCulture, out long bytes))
        {
            return rawBytes + " 字节";
        }

        const double Mebibyte = 1048576d;
        return bytes >= 1024 * Mebibyte
            ? (bytes / (1024 * Mebibyte)).ToString("0.#", CultureInfo.InvariantCulture) + " GB"
            : (bytes / Mebibyte).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
    }
}
