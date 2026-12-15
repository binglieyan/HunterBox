using HunterBox.Application.Activation;
using HunterBox.Application.Common;
using HunterBox.Domain.Mods;
using HunterBox.Domain.Paks;

namespace HunterBox.Application.Install;

/// <summary>批量卸载的逐项结果。</summary>
/// <param name="Succeeded">已成功卸载的 MOD 数量（卸载目录与记录均成功）。</param>
/// <param name="Total">本次请求卸载的 MOD 总数。</param>
/// <param name="Canceled">是否因取消而提前停止（停止时未处理项保持原状）。</param>
/// <param name="Failures">逐项失败说明（形如「MOD 名：原因」）。</param>
public sealed record BatchUninstallResult(
    int Succeeded,
    int Total,
    bool Canceled,
    IReadOnlyList<string> Failures)
{
    /// <summary>逐项警告（如禁用阶段保留残留的提示）；警告不影响成功判定。</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// 批量卸载：按给定顺序逐项执行「已启用先安全禁用 → 删除目录与记录」，
/// 每项之间检查取消令牌并上报进度；单项失败不中断其它项。
/// </summary>
/// <remarks>
/// 顺序与界面列表顺序一致：先禁用的 MOD 会先还原被覆盖的游戏原文件，
/// 后续禁用/卸载仍能基于最新存储状态正确处理重叠文件，因此逐项复合操作与单独逐个卸载等价。
/// 整批复用 <see cref="ModActivationService.BeginSaveBatch"/> 作用域：禁用阶段的索引落盘合并到批末，
/// 散装文件挂载索引只构建一次并增量维护。取消只在项与项之间生效，已卸载项保持完成状态，未处理项保持原状。
/// </remarks>
public sealed class ModBatchUninstaller
{
    private readonly ModActivationService _activation;
    private readonly ModInstaller _installer;

    /// <summary>装配批量卸载。</summary>
    /// <param name="activation">单项启用/禁用用例（已启用 MOD 卸载前先安全禁用）。</param>
    /// <param name="installer">安装器（负责删除 MOD 目录与记录）。</param>
    /// <exception cref="ArgumentNullException">任一参数为 <see langword="null"/>。</exception>
    public ModBatchUninstaller(ModActivationService activation, ModInstaller installer)
    {
        ArgumentNullException.ThrowIfNull(activation);
        ArgumentNullException.ThrowIfNull(installer);
        _activation = activation;
        _installer = installer;
    }

    /// <summary>按给定顺序批量卸载。</summary>
    /// <param name="mods">待卸载的 MOD（按列表顺序）。</param>
    /// <param name="pakMode">pak 命名策略。</param>
    /// <param name="cancellationToken">取消令牌（在项与项之间检查）。</param>
    /// <param name="progress">进度回调：<c>(已处理数, 总数)</c>；可能从后台线程调用。</param>
    /// <returns>逐项结果；取消时已卸载项保持卸载，未处理项保持原状。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="mods"/> 为 <see langword="null"/>。</exception>
    public BatchUninstallResult Uninstall(
        IReadOnlyList<ModRecord> mods,
        PakNamingMode pakMode,
        CancellationToken cancellationToken = default,
        IProgress<(int Done, int Total)>? progress = null)
    {
        BatchRunOutcome outcome = BatchOperationRunner.Run(
            mods,
            _activation,
            (mod, token) => UninstallOne(mod, pakMode, token),
            static (mod, warnings) => warnings.Select(warning => $"{mod.DisplayName}：{warning}"),
            continueOnFailure: true,
            cancellationToken,
            progress);
        return new BatchUninstallResult(
            outcome.Succeeded,
            outcome.Total,
            outcome.Canceled,
            outcome.Failures)
        {
            Warnings = outcome.Warnings,
        };
    }

    /// <summary>卸载单个 MOD：已启用先安全禁用，再删除目录与记录；返回禁用阶段告警。</summary>
    private IReadOnlyList<string> UninstallOne(ModRecord mod, PakNamingMode pakMode, CancellationToken token)
    {
        IReadOnlyList<string> warnings = mod.Enabled
            ? _activation.Disable(mod, pakMode, token).Warnings
            : [];
        if (!_installer.Uninstall(mod.Id))
        {
            // 禁用已成功并产生告警时，失败异常也要把告警带出，避免失败项的关键提示被吞掉。
            string hint = warnings.Count == 0
                ? string.Empty
                : "；禁用提示：" + string.Join("；", warnings);
            throw new IOException("记录或目录未能删除" + hint);
        }

        return warnings;
    }
}
