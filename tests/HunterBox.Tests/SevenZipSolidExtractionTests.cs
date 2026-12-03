using System.Diagnostics;
using HunterBox.Infrastructure.Archives;

namespace HunterBox.Tests;

/// <summary>
/// 固实 7z 回归：必须顺序解压；逐条目随机打开会从固实块开头重复解码，文件越多越慢。
/// </summary>
public class SevenZipSolidExtractionTests
{
    private const string SolidArchive = "TestData/sevenzip-solid-2000.7z";

    [Fact]
    public void Extract_SolidSevenZipWith2000Entries_CompletesWithinRegressionBound()
    {
        using TempDir temp = TempDir.Create();
        string archive = CopyFixture(temp, SolidArchive);
        string destination = temp.Dir("out");

        Stopwatch stopwatch = Stopwatch.StartNew();
        IReadOnlyList<string> files = new ArchiveExtractor().Extract(archive, destination);
        stopwatch.Stop();

        Assert.Equal(2000, files.Count);
        Assert.Equal(32768L, new FileInfo(Path.Combine(destination, "part00", "file0000.bin")).Length);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(8),
            $"固实 7z 解压耗时 {stopwatch.Elapsed.TotalSeconds:0.00}s，超过 8s 回归上界");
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
