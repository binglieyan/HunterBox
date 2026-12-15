using HunterBox.Application.Install;
using HunterBox.Domain.Layout;
using HunterBox.Domain.Mods;
using HunterBox.Infrastructure.Archives;
using HunterBox.Infrastructure.Storage;

namespace HunterBox.Tests;

/// <summary>多目录变体包（如 Shop Tweaks）应被识别成多个可选组件。</summary>
public class PackageVariantTests
{
    private static (BoxPaths Paths, ModInstaller Installer, TempDir Temp, string Zip) Setup()
    {
        TempDir temp = TempDir.Create();
        (BoxPaths paths, ModRepository store) = TestBox.OpenRepository(temp);
        ModInstaller installer = new(paths, store, new ArchiveExtractor(), HunterBox.Infrastructure.IO.SystemFileSystem.Instance, "mhws");

        string zip = ZipBuilder.Create(
            temp.Path,
            "variants.zip",
            ("Shop Tweaks/Everything/modinfo.ini", "name=全部商品"),
            ("Shop Tweaks/Everything/natives/stm/shop.tex", "every"),
            ("Shop Tweaks/Consumables Only/modinfo.ini", "name=仅消耗品"),
            ("Shop Tweaks/Consumables Only/natives/stm/shop.tex", "consumables"));

        return (paths, installer, temp, zip);
    }

    [Fact]
    public void Stage_DetectsVariants()
    {
        (_, ModInstaller installer, TempDir temp, string zip) = Setup();
        using (temp)
        {
            using InstallStaging staging = installer.Stage(zip);

            Assert.Equal(2, staging.Variants.Count);
            Assert.Contains(staging.Variants, v => v.Name == "全部商品");
            Assert.Contains(staging.Variants, v => v.Name == "仅消耗品");
        }
    }

    [Fact]
    public void CommitVariant_InstallsOnlyThatVariantAndStripsRoot()
    {
        (BoxPaths paths, ModInstaller installer, TempDir temp, string zip) = Setup();
        using (temp)
        {
            using InstallStaging staging = installer.Stage(zip);
            PackageVariant chosen = staging.Variants.Single(v => v.Name == "仅消耗品");

            InstallResult result = staging.CommitVariant(chosen);

            Assert.Equal(["natives/stm/shop.tex"], result.Record.RelativeFiles);
            string installed = Path.Combine(paths.FilesDirectory(1), "natives", "stm", "shop.tex");
            Assert.True(File.Exists(installed));
            Assert.Equal("consumables", File.ReadAllText(installed));
            Assert.Equal("仅消耗品", result.Record.Metadata.Name);
        }
    }

    [Fact]
    public void CommitVariant_UnknownVariant_Throws()
    {
        (_, ModInstaller installer, TempDir temp, string zip) = Setup();
        using (temp)
        {
            using InstallStaging staging = installer.Stage(zip);
            PackageVariant fake = new("假的", "no-such", new());

            Assert.Throws<InvalidOperationException>(() => staging.CommitVariant(fake));
        }
    }

    [Fact]
    public void SingleFolderWithModInfo_IsNotTreatedAsVariants()
    {
        using TempDir temp = TempDir.Create();
        BoxPaths paths = new(temp.Path);
        ModInstaller installer = new(paths, ModRepository.Load(paths), new ArchiveExtractor(), HunterBox.Infrastructure.IO.SystemFileSystem.Instance, "mhws");
        string zip = ZipBuilder.Create(
            temp.Path,
            "single.zip",
            ("CoolMod/modinfo.ini", "name=单个"),
            ("CoolMod/natives/a.tex", "a"));

        using InstallStaging staging = installer.Stage(zip);

        Assert.Empty(staging.Variants);
    }

    [Fact]
    public void VariantsWithoutModInfo_AreDetectedByStructure()
    {
        using TempDir temp = TempDir.Create();
        BoxPaths paths = new(temp.Path);
        ModInstaller installer = new(paths, ModRepository.Load(paths), new ArchiveExtractor(), HunterBox.Infrastructure.IO.SystemFileSystem.Instance, "mhws");
        string zip = ZipBuilder.Create(
            temp.Path,
            "structured.zip",
            ("Option A/natives/stm/a.tex", "a"),
            ("Option B/natives/stm/b.tex", "b"));

        using InstallStaging staging = installer.Stage(zip);

        Assert.Equal(2, staging.Variants.Count);
        Assert.Contains(staging.Variants, v => v.Root == "option a");
        Assert.Contains(staging.Variants, v => v.Root == "option b");

        PackageVariant chosen = staging.Variants.Single(v => v.Root == "option b");
        InstallResult result = staging.CommitVariant(chosen);
        Assert.Equal(["natives/stm/b.tex"], result.Record.RelativeFiles);
    }

    [Fact]
    public void CommitVariants_ModelAndTexture_InstallsUnionAndStripsRoots()
    {
        using TempDir temp = TempDir.Create();
        (BoxPaths paths, ModRepository store) = TestBox.OpenRepository(temp);
        ModInstaller installer = new(paths, store, new ArchiveExtractor(), HunterBox.Infrastructure.IO.SystemFileSystem.Instance, "mhws");
        string zip = ZipBuilder.Create(
            temp.Path,
            "split.zip",
            ("Model/modinfo.ini", "name=模型"),
            ("Model/natives/stm/model.tex", "model"),
            ("Texture/modinfo.ini", "name=贴图"),
            ("Texture/natives/stm/tex.tex", "texture"),
            ("Readme/modinfo.ini", "name=说明"),
            ("Readme/natives/stm/readme.txt", "readme"));
        using InstallStaging staging = installer.Stage(zip);
        PackageVariant model = staging.Variants.Single(v => v.Name == "模型");
        PackageVariant texture = staging.Variants.Single(v => v.Name == "贴图");

        InstallResult result = staging.CommitVariants([model, texture]);

        Assert.Equal(2, result.Record.RelativeFiles.Count);
        Assert.Contains("natives/stm/model.tex", result.Record.RelativeFiles);
        Assert.Contains("natives/stm/tex.tex", result.Record.RelativeFiles);
        Assert.DoesNotContain(result.Record.RelativeFiles, file => file.Contains("readme", StringComparison.OrdinalIgnoreCase));
        string installedModel = Path.Combine(paths.FilesDirectory(result.Record.Id), "natives", "stm", "model.tex");
        string installedTexture = Path.Combine(paths.FilesDirectory(result.Record.Id), "natives", "stm", "tex.tex");
        Assert.Equal("model", File.ReadAllText(installedModel));
        Assert.Equal("texture", File.ReadAllText(installedTexture));
        Assert.Equal("模型 + 贴图", result.Record.Metadata.Name);
    }

    [Fact]
    public void CommitVariants_EmptyOrUnknown_Throws()
    {
        (_, ModInstaller installer, TempDir temp, string zip) = Setup();
        using (temp)
        {
            using InstallStaging staging = installer.Stage(zip);
            PackageVariant fake = new("假的", "no-such", new());

            Assert.Throws<InvalidOperationException>(() => staging.CommitVariants([]));
            Assert.Throws<InvalidOperationException>(() => staging.CommitVariants([fake]));
        }
    }

    [Fact]
    public void CommitVariants_DuplicateTargetAcrossVariants_ThrowsBeforeCommit()
    {
        using TempDir temp = TempDir.Create();
        (BoxPaths paths, ModRepository store) = TestBox.OpenRepository(temp);
        ModInstaller installer = new(paths, store, new ArchiveExtractor(), HunterBox.Infrastructure.IO.SystemFileSystem.Instance, "mhws");
        string zip = ZipBuilder.Create(
            temp.Path,
            "duplicate.zip",
            ("A/modinfo.ini", "name=A"),
            ("A/natives/stm/shared.tex", "a"),
            ("B/modinfo.ini", "name=B"),
            ("B/natives/stm/shared.tex", "b"));
        using InstallStaging staging = installer.Stage(zip);
        PackageVariant a = staging.Variants.Single(v => v.Root == "a");
        PackageVariant b = staging.Variants.Single(v => v.Root == "b");

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => staging.CommitVariants([a, b]));

        Assert.Contains("重复的安装目标", ex.Message);
        Assert.Empty(store.Mods);
        Assert.False(Directory.Exists(paths.ModDirectory(1)));
    }

    [Fact]
    public void CommitVariants_NestedRoots_Throws()
    {
        using TempDir temp = TempDir.Create();
        (_, ModRepository store) = TestBox.OpenRepository(temp);
        ModInstaller installer = new(new BoxPaths(temp.Path), store, new ArchiveExtractor(), HunterBox.Infrastructure.IO.SystemFileSystem.Instance, "mhws");
        string zip = ZipBuilder.Create(
            temp.Path,
            "nested.zip",
            ("Outer/modinfo.ini", "name=外"),
            ("Outer/natives/a.tex", "a"),
            ("Outer/Inner/modinfo.ini", "name=内"),
            ("Outer/Inner/natives/b.tex", "b"),
            ("Extra/modinfo.ini", "name=额外"),
            ("Extra/natives/c.tex", "c"));
        using InstallStaging staging = installer.Stage(zip);
        PackageVariant outer = staging.Variants.Single(v => v.Root == "outer");
        PackageVariant inner = staging.Variants.Single(v => v.Root == "outer/inner");

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => staging.CommitVariants([outer, inner]));

        Assert.Contains("互相包含", ex.Message);
        Assert.Empty(store.Mods);
    }

    [Fact]
    public void CommitVariants_RootPreviewImage_IsExcluded()
    {
        using TempDir temp = TempDir.Create();
        (BoxPaths paths, ModRepository store) = TestBox.OpenRepository(temp);
        ModInstaller installer = new(paths, store, new ArchiveExtractor(), HunterBox.Infrastructure.IO.SystemFileSystem.Instance, "mhws");
        string zip = ZipBuilder.Create(
            temp.Path,
            "preview.zip",
            ("Model/modinfo.ini", "name=模型"),
            ("Model/preview.png", "png-bytes"),
            ("Model/natives/stm/model.tex", "model"),
            ("Extra/modinfo.ini", "name=额外"),
            ("Extra/natives/stm/extra.tex", "extra"));
        using InstallStaging staging = installer.Stage(zip);
        PackageVariant model = staging.Variants.Single(v => v.Root == "model");

        InstallResult result = staging.CommitVariants([model]);

        Assert.Equal(["natives/stm/model.tex"], result.Record.RelativeFiles);
        Assert.False(File.Exists(Path.Combine(paths.FilesDirectory(result.Record.Id), "preview.png")));
    }

    [Fact]
    public void CommitVariants_SameVariantTwice_IgnoresDuplicateRoot()
    {
        (BoxPaths paths, ModInstaller installer, TempDir temp, string zip) = Setup();
        using (temp)
        {
            using InstallStaging staging = installer.Stage(zip);
            PackageVariant chosen = staging.Variants.Single(v => v.Name == "仅消耗品");

            InstallResult result = staging.CommitVariants([chosen, chosen]);

            Assert.Equal(["natives/stm/shop.tex"], result.Record.RelativeFiles);
            Assert.True(File.Exists(Path.Combine(paths.FilesDirectory(result.Record.Id), "natives", "stm", "shop.tex")));
        }
    }

    [Fact]
    public void PackageVariantMetadata_Merge_JoinsNamesAndPicksFirstNonEmptyFields()
    {
        PackageVariant first = new("名字甲", "a", new ModMetadata
        {
            Name = "名字甲",
            Category = "模型",
            Version = "1.0",
            Author = "作者1",
        });
        PackageVariant second = new("名字乙", "b", new ModMetadata
        {
            Name = "名字乙",
            Version = "2.0",
            Author = "作者2",
            NexusId = 42,
        });

        ModMetadata merged = PackageVariantMetadata.Merge([first, second]);

        Assert.Equal("名字甲 + 名字乙", merged.Name);
        Assert.Equal("模型", merged.Category);
        Assert.Equal("1.0", merged.Version);
        Assert.Equal("作者1", merged.Author);
        Assert.Equal(42, merged.NexusId);
        Assert.Same(first.Metadata, PackageVariantMetadata.Merge([first]));
        Assert.Throws<ArgumentException>(() => PackageVariantMetadata.Merge([]));
    }

    [Fact]
    public void KnownContentRoots_AreNotTreatedAsVariants()
    {
        using TempDir temp = TempDir.Create();
        BoxPaths paths = new(temp.Path);
        ModInstaller installer = new(paths, ModRepository.Load(paths), new ArchiveExtractor(), HunterBox.Infrastructure.IO.SystemFileSystem.Instance, "mhws");
        string zip = ZipBuilder.Create(
            temp.Path,
            "normal.zip",
            ("natives/stm/a.tex", "a"),
            ("reframework/autorun/x.lua", "print(1)"));

        using InstallStaging staging = installer.Stage(zip);

        Assert.Empty(staging.Variants);
    }
}
