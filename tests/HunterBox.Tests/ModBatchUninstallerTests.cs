using HunterBox.Application.Activation;
using HunterBox.Application.Install;
using HunterBox.Domain.Layout;
using HunterBox.Domain.Mods;
using HunterBox.Domain.Paks;
using HunterBox.Infrastructure.Archives;
using HunterBox.Infrastructure.IO;
using HunterBox.Infrastructure.Paks;
using HunterBox.Infrastructure.Storage;

namespace HunterBox.Tests;

/// <summary>批量卸载的进度、取消、逐项失败与批量作用域语义。</summary>
public class ModBatchUninstallerTests
{
    private const string LooseA = "natives/stm/art/model/character/ch03/a.mod3";
    private const string LooseB = "natives/stm/art/model/character/ch03/b.mod3";
    private const string LooseC = "natives/stm/art/model/character/ch03/c.mod3";

    private sealed record Box(
        BoxPaths Paths,
        string GameRoot,
        ModRepository Store,
        ModActivationService Activation,
        ModInstaller Installer,
        ModBatchUninstaller Batch);

    private static Box Create(TempDir temp)
    {
        TestBox<ModRepository> box = TestBox.Create(temp);
        ModActivationService activation = new(
            box.Paths,
            box.Store,
            box.GameRoot,
            box.Game,
            new FileContentFingerprint(),
            new ActivationOptions { FileSystem = SystemFileSystem.Instance });
        ModInstaller installer = new(
            box.Paths, box.Store, new ArchiveExtractor(), SystemFileSystem.Instance, box.Game.Id);
        return new Box(
            box.Paths, box.GameRoot, box.Store, activation, installer, new ModBatchUninstaller(activation, installer));
    }

    private static ModRecord AddMod(BoxPaths paths, IModStore store, int id, string? file = null)
    {
        string relative = file ?? $"natives/stm/art/model/character/ch03/{id}.mod3";
        ModRecord mod = new()
        {
            Id = id,
            Index = id,
            GameId = TestGames.Wilds.Id,
            Kind = ModKind.LooseFiles,
            RelativeFiles = [relative],
            InstalledAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };
        string source = paths.FilesDirectory(id) + Path.DirectorySeparatorChar
            + relative.Replace('/', Path.DirectorySeparatorChar);
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllText(source, $"content-{id}");
        store.Add(mod);
        store.Save();
        return mod;
    }

    private static ModRecord AddPakMod(BoxPaths paths, IModStore store, int id, string pakName, string content)
    {
        ModRecord mod = new()
        {
            Id = id,
            Index = id,
            GameId = TestGames.Wilds.Id,
            Kind = ModKind.PakFiles,
            RelativeFiles = [pakName],
            InstalledAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };
        string source = Path.Combine(paths.FilesDirectory(id), pakName);
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllText(source, content);
        store.Add(mod);
        store.Save();
        return mod;
    }

    private static ModRecord AddMod(Box box, int id, string? file = null) =>
        AddMod(box.Paths, box.Store, id, file);

    private static string GameFile(string gameRoot, string relative) =>
        Path.Combine(gameRoot, relative.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void Uninstall_MultipleMods_RemovesAllRecordsDirectoriesAndMountedFiles()
    {
        using TempDir temp = TempDir.Create();
        Box box = Create(temp);
        ModRecord a = AddMod(box, 1, LooseA);
        ModRecord b = AddMod(box, 2, LooseB);
        ModRecord c = AddMod(box, 3, LooseC);
        box.Activation.Enable(a, PakNamingMode.PatchNumbered);
        box.Activation.Enable(c, PakNamingMode.PatchNumbered);

        BatchUninstallResult result = box.Batch.Uninstall([a, b, c], PakNamingMode.PatchNumbered);

        Assert.Equal(3, result.Succeeded);
        Assert.Equal(3, result.Total);
        Assert.False(result.Canceled);
        Assert.Empty(result.Failures);
        Assert.Empty(ModRepository.Load(box.Paths).Mods);
        Assert.False(Directory.Exists(box.Paths.ModDirectory(a.Id)));
        Assert.False(Directory.Exists(box.Paths.ModDirectory(b.Id)));
        Assert.False(Directory.Exists(box.Paths.ModDirectory(c.Id)));
        Assert.False(File.Exists(GameFile(box.GameRoot, LooseA)));
        Assert.False(File.Exists(GameFile(box.GameRoot, LooseC)));
    }

    [Fact]
    public void Uninstall_CanceledAfterFirst_FirstRemovedRestUntouched()
    {
        using TempDir temp = TempDir.Create();
        Box box = Create(temp);
        ModRecord a = AddMod(box, 1, LooseA);
        ModRecord b = AddMod(box, 2, LooseB);
        ModRecord c = AddMod(box, 3, LooseC);
        box.Activation.Enable(a, PakNamingMode.PatchNumbered);
        box.Activation.Enable(c, PakNamingMode.PatchNumbered);

        using CancellationTokenSource cts = new();
        List<(int Done, int Total)> reports = [];
        IProgress<(int Done, int Total)> progress = new SynchronousProgress<(int Done, int Total)>(value =>
        {
            reports.Add(value);
            if (value.Done == 1)
            {
                cts.Cancel();
            }
        });

        BatchUninstallResult result = box.Batch.Uninstall(
            [a, b, c], PakNamingMode.PatchNumbered, cts.Token, progress);

        Assert.True(result.Canceled);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal(3, result.Total);
        Assert.Empty(result.Failures);
        Assert.Equal([(1, 3)], reports);
        Assert.Equal([2, 3], ModRepository.Load(box.Paths).Mods.OrderBy(m => m.Index).Select(m => m.Id));
        Assert.False(Directory.Exists(box.Paths.ModDirectory(a.Id)));
        Assert.True(Directory.Exists(box.Paths.ModDirectory(b.Id)));
        Assert.True(Directory.Exists(box.Paths.ModDirectory(c.Id)));
        Assert.False(File.Exists(GameFile(box.GameRoot, LooseA)));
        Assert.True(File.Exists(GameFile(box.GameRoot, LooseC)));
    }

    [Fact]
    public void Uninstall_OneFailure_ContinuesRemainingAndReportsFailure()
    {
        using TempDir temp = TempDir.Create();
        Box box = Create(temp);
        ModRecord b = AddMod(box, 2, LooseB);
        ModRecord missing = new()
        {
            Id = 99,
            Index = 99,
            GameId = TestGames.Wilds.Id,
            Kind = ModKind.LooseFiles,
            RelativeFiles = [LooseA],
        };

        BatchUninstallResult result = box.Batch.Uninstall([missing, b], PakNamingMode.PatchNumbered);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(2, result.Total);
        Assert.False(result.Canceled);
        string failure = Assert.Single(result.Failures);
        Assert.Contains("记录或目录未能删除", failure);
        Assert.Empty(ModRepository.Load(box.Paths).Mods);
        Assert.False(Directory.Exists(box.Paths.ModDirectory(b.Id)));
    }

    [Fact]
    public void Uninstall_EnabledModDisableSucceedsButUninstallFails_LeavesDisabledAndReports()
    {
        using TempDir temp = TempDir.Create();
        TestBox<CountingStore> layout = TestBox.Create(temp, static paths => new CountingStore(ModRepository.Load(paths)));
        ModActivationService activation = new(
            layout.Paths,
            layout.Store,
            layout.GameRoot,
            layout.Game,
            new FileContentFingerprint(),
            new ActivationOptions { FileSystem = SystemFileSystem.Instance });
        ModInstaller installer = new(
            layout.Paths, layout.Store, new ArchiveExtractor(), SystemFileSystem.Instance, layout.Game.Id);
        ModBatchUninstaller batch = new(activation, installer);
        ModRecord mod = AddMod(layout.Paths, layout.Store, 1, LooseA);
        activation.Enable(mod, PakNamingMode.PatchNumbered);
        layout.Store.RefuseRemoveId = mod.Id;

        BatchUninstallResult result = batch.Uninstall([mod], PakNamingMode.PatchNumbered);

        Assert.Equal(0, result.Succeeded);
        Assert.Equal(1, result.Total);
        Assert.False(result.Canceled);
        string failure = Assert.Single(result.Failures);
        Assert.Contains("记录或目录未能删除", failure);
        Assert.False(mod.Enabled);
        Assert.True(Directory.Exists(layout.Paths.ModDirectory(mod.Id)));
        Assert.False(File.Exists(GameFile(layout.GameRoot, LooseA)));
        ModRecord persisted = Assert.Single(ModRepository.Load(layout.Paths).Mods);
        Assert.Equal(mod.Id, persisted.Id);
        Assert.False(persisted.Enabled);
    }

    [Fact]
    public void Uninstall_CanceledAfterPriorFailure_IncludesFailuresAndCanceled()
    {
        using TempDir temp = TempDir.Create();
        Box box = Create(temp);
        ModRecord b = AddMod(box, 2, LooseB);
        ModRecord c = AddMod(box, 3, LooseC);
        ModRecord missing = new()
        {
            Id = 99,
            Index = 99,
            GameId = TestGames.Wilds.Id,
            Kind = ModKind.LooseFiles,
            RelativeFiles = [LooseA],
        };

        using CancellationTokenSource cts = new();
        IProgress<(int Done, int Total)> progress = new SynchronousProgress<(int Done, int Total)>(value =>
        {
            if (value.Done == 1)
            {
                cts.Cancel();
            }
        });

        BatchUninstallResult result = box.Batch.Uninstall(
            [missing, b, c], PakNamingMode.PatchNumbered, cts.Token, progress);

        Assert.True(result.Canceled);
        Assert.Equal(0, result.Succeeded);
        Assert.Equal(3, result.Total);
        string failure = Assert.Single(result.Failures);
        Assert.Contains("记录或目录未能删除", failure);
        Assert.Equal([2, 3], ModRepository.Load(box.Paths).Mods.OrderBy(m => m.Index).Select(m => m.Id));
    }

    [Fact]
    public void Uninstall_EnabledMods_SavesStateOnceAtBatchEndPlusPerUninstallSave()
    {
        using TempDir temp = TempDir.Create();
        TestBox<CountingStore> layout = TestBox.Create(temp, static paths => new CountingStore(ModRepository.Load(paths)));
        ModActivationService activation = new(
            layout.Paths,
            layout.Store,
            layout.GameRoot,
            layout.Game,
            new FileContentFingerprint(),
            new ActivationOptions { FileSystem = SystemFileSystem.Instance });
        ModInstaller installer = new(
            layout.Paths, layout.Store, new ArchiveExtractor(), SystemFileSystem.Instance, layout.Game.Id);
        ModBatchUninstaller batch = new(activation, installer);
        ModRecord a = AddMod(layout.Paths, layout.Store, 1, LooseA);
        ModRecord b = AddMod(layout.Paths, layout.Store, 2, LooseB);
        activation.Enable(a, PakNamingMode.PatchNumbered);
        activation.Enable(b, PakNamingMode.PatchNumbered);
        int before = layout.Store.SaveCount;

        BatchUninstallResult result = batch.Uninstall([a, b], PakNamingMode.PatchNumbered);

        Assert.Equal(2, result.Succeeded);
        Assert.Empty(result.Failures);
        // 禁用阶段不再逐项落盘（由批末统一保存一次），仅剩下每项卸载自身的保存 + 批末 1 次。
        Assert.Equal(before + 3, layout.Store.SaveCount);
        Assert.Empty(ModRepository.Load(layout.Paths).Mods);
    }

    [Fact]
    public void Uninstall_DisableWarnings_ArePreservedWhenUninstallFails()
    {
        using TempDir temp = TempDir.Create();
        TestBox<CountingStore> layout = TestBox.Create(temp, static paths => new CountingStore(ModRepository.Load(paths)));
        ModActivationService activation = new(
            layout.Paths,
            layout.Store,
            layout.GameRoot,
            layout.Game,
            new FileContentFingerprint(),
            new ActivationOptions { FileSystem = SystemFileSystem.Instance });
        ModInstaller installer = new(
            layout.Paths, layout.Store, new ArchiveExtractor(), SystemFileSystem.Instance, layout.Game.Id);
        ModBatchUninstaller batch = new(activation, installer);
        ModRecord target = AddPakMod(layout.Paths, layout.Store, 1, "target.pak", "target-content");
        ModRecord other = AddPakMod(layout.Paths, layout.Store, 2, "other.pak", "other-content");
        activation.Enable(target, PakNamingMode.PatchNumbered);
        activation.Enable(other, PakNamingMode.PatchNumbered);
        // 模拟杀软隔离/用户删除：剩余启用 MOD 的源文件缺失，禁用目标时产生「保守保留」提示。
        Directory.Delete(layout.Paths.FilesDirectory(other.Id), recursive: true);
        layout.Store.RefuseRemoveId = target.Id;

        BatchUninstallResult result = batch.Uninstall([target], PakNamingMode.PatchNumbered);

        Assert.Equal(0, result.Succeeded);
        string failure = Assert.Single(result.Failures);
        Assert.Contains("记录或目录未能删除", failure);
        Assert.Contains("禁用提示：", failure);
        Assert.True(
            failure.Contains("保守保留", StringComparison.Ordinal) || failure.Contains("源文件缺失", StringComparison.Ordinal),
            $"失败消息应保留禁用阶段的告警：{failure}");
    }

    /// <summary>同步 IProgress：测试里需要在回调中直接取消令牌（<see cref="Progress{T}"/> 会异步投递）。</summary>
    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    /// <summary>统计保存次数、可注入 Remove 失败的存储包装。</summary>
    private sealed class CountingStore(ModRepository inner) : IModStore
    {
        public int SaveCount { get; private set; }

        public int? RefuseRemoveId { get; set; }

        public IReadOnlyList<ModRecord> Mods => inner.Mods;

        public int NextId() => inner.NextId();

        public ModRecord? Find(int id) => inner.Find(id);

        public void Add(ModRecord record) => inner.Add(record);

        public bool Remove(int id) =>
            RefuseRemoveId == id ? false : inner.Remove(id);

        public ModRecord AssignGame(int id, string gameId) => inner.AssignGame(id, gameId);

        public void ReorderForGame(string gameId, IEnumerable<int> idsInOrder) =>
            inner.ReorderForGame(gameId, idsInOrder);

        public void Save()
        {
            SaveCount++;
            inner.Save();
        }
    }
}
