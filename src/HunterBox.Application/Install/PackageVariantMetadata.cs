using HunterBox.Domain.Mods;

namespace HunterBox.Application.Install;

/// <summary>多组件变体元数据的共享推导规则（服务层提交与安装向导默认回填共用一份）。</summary>
public static class PackageVariantMetadata
{
    /// <summary>
    /// 合并所选变体的元数据：名称按去重后的变体名用 <c> + </c> 连接，
    /// 其余字段按顺序取第一个非空值；只选一个变体时原样返回该变体元数据。
    /// </summary>
    /// <param name="variants">选中的变体（至少一个，按包内顺序）。</param>
    /// <returns>合并后的元数据。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="variants"/> 为 <see langword="null"/>。</exception>
    /// <exception cref="ArgumentException"><paramref name="variants"/> 为空集合。</exception>
    public static ModMetadata Merge(IReadOnlyList<PackageVariant> variants)
    {
        ArgumentNullException.ThrowIfNull(variants);
        if (variants.Count == 0)
        {
            throw new ArgumentException("至少需要一个变体", nameof(variants));
        }

        ModMetadata first = variants[0].Metadata;
        if (variants.Count == 1)
        {
            return first;
        }

        List<string> names = [];
        foreach (PackageVariant variant in variants)
        {
            string name = string.IsNullOrWhiteSpace(variant.Metadata.Name)
                ? variant.Root
                : variant.Metadata.Name.Trim();
            if (!names.Contains(name, StringComparer.Ordinal))
            {
                names.Add(name);
            }
        }

        return new ModMetadata
        {
            Name = names.Count > 0 ? string.Join(" + ", names) : first.Name,
            Category = FirstNonEmpty(variants, static metadata => metadata.Category),
            Version = FirstNonEmpty(variants, static metadata => metadata.Version),
            Author = FirstNonEmpty(variants, static metadata => metadata.Author),
            NexusId = variants.Select(v => v.Metadata.NexusId)
                .FirstOrDefault(id => id is not null) ?? first.NexusId,
            HomeUrl = FirstNonEmpty(variants, static metadata => metadata.HomeUrl),
            Description = FirstNonEmpty(variants, static metadata => metadata.Description),
        };
    }

    /// <summary>取所选变体元数据里第一个非空字段。</summary>
    private static string? FirstNonEmpty(
        IReadOnlyList<PackageVariant> variants,
        Func<ModMetadata, string?> select) =>
        variants.Select(variant => select(variant.Metadata))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
