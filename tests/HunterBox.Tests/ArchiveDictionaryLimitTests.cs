using HunterBox.Infrastructure.Archives;
using SharpCompress.Common;

namespace HunterBox.Tests;

/// <summary>
/// RAR5 字典上限回归：128 MB 字典应能直接解压，超过上限必须给出可操作的中文提示。
/// </summary>
public class ArchiveDictionaryLimitTests
{
    private const string Archive128Mb = "TestData/rar5-dictionary-128m.rar";
    private const string Archive512Mb = "TestData/rar5-dictionary-512m.rar";
    private const string Archive2048Mb = "TestData/rar5-dictionary-2048m.rar";

    [Fact]
    public void Extractor_CreatesInstance_SetsDictionaryLimitsTo1Gb()
    {
        _ = new ArchiveExtractor();

        Assert.Equal(1L << 30, DictionarySizeLimits.Rar5);
        Assert.Equal(1L << 30, DictionarySizeLimits.Lzma);
        Assert.Equal(1L << 30, DictionarySizeLimits.Lzma2);
        Assert.Equal(1L << 30, DictionarySizeLimits.Ppmd);
    }

    [Fact]
    public void Extract_Rar5ArchiveWith128MbDictionary_Succeeds()
    {
        using TempDir temp = TempDir.Create();
        string archive = CopyFixture(temp, Archive128Mb);
        string destination = temp.Dir("out");

        IReadOnlyList<string> files = new ArchiveExtractor().Extract(archive, destination);

        Assert.Contains("data-64m.bin", files);
        Assert.Equal(64L * 1024 * 1024, new FileInfo(Path.Combine(destination, "data-64m.bin")).Length);
    }

    [Fact]
    public void Extract_Rar5ArchiveWith512MbDictionary_Succeeds()
    {
        using TempDir temp = TempDir.Create();
        string archive = CopyFixture(temp, Archive512Mb);
        string destination = temp.Dir("out");

        IReadOnlyList<string> files = new ArchiveExtractor().Extract(archive, destination);

        Assert.Contains("data-256m.bin", files);
        Assert.Equal(256L * 1024 * 1024, new FileInfo(Path.Combine(destination, "data-256m.bin")).Length);
    }

    [Fact]
    public void Extract_Rar5ArchiveWith2GbDictionary_ThrowsFriendlyLimitError()
    {
        using TempDir temp = TempDir.Create();
        string archive = CopyFixture(temp, Archive2048Mb);

        InvalidDataException ex = Assert.Throws<InvalidDataException>(
            () => new ArchiveExtractor().Extract(archive, temp.Dir("out")));

        Assert.Contains("RAR5", ex.Message);
        Assert.Contains("2 GB", ex.Message);
        Assert.Contains("1 GB", ex.Message);
        Assert.Contains("手动解压", ex.Message);
        Assert.DoesNotContain("损坏", ex.Message);
    }

    [Fact]
    public void DictionaryLimitMessage_Lzma2Over1Gb_ReportsChineseLimit()
    {
        InvalidFormatException ex = new(
            "LZMA2 dictionary history needs at least 2147483648 bytes, exceeding the configured limit of 1073741824 bytes.");

        bool recognized = ArchiveFailureMessage.TryDescribeDictionaryLimit(ex, out string description);

        Assert.True(recognized);
        Assert.Contains("LZMA2", description);
        Assert.Contains("2 GB", description);
        Assert.Contains("1 GB", description);
    }

    [Fact]
    public void Extract_CorruptRar_ReportsCorruptionWithoutDictionaryHint()
    {
        using TempDir temp = TempDir.Create();
        string archive = CopyFixture(temp, Archive128Mb);
        byte[] bytes = File.ReadAllBytes(archive);
        bytes[16] ^= 0xFF;
        File.WriteAllBytes(archive, bytes);

        InvalidDataException ex = Assert.Throws<InvalidDataException>(
            () => new ArchiveExtractor().Extract(archive, temp.Dir("out")));

        Assert.Contains("损坏", ex.Message);
        Assert.DoesNotContain("字典", ex.Message);
    }

    /// <summary>把输出目录中的测试夹具复制到临时目录，避免解压流程写入测试数据目录。</summary>
    private static string CopyFixture(TempDir temp, string relativePath)
    {
        string source = Path.Combine(
            AppContext.BaseDirectory,
            relativePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(source), $"测试夹具缺失：{source}");

        string destination = Path.Combine(temp.Path, Path.GetFileName(source));
        File.Copy(source, destination);
        return destination;
    }
}
