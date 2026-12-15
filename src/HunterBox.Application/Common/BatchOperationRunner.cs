using HunterBox.Application.Activation;
using HunterBox.Domain.Mods;

namespace HunterBox.Application.Common;

/// <summary>批量逐项操作的统一执行结果（内部编排用）。</summary>
/// <param name="Succeeded">成功处理的项数。</param>
/// <param name="Total">本次请求处理的总项数。</param>
/// <param name="Canceled">是否因取消而提前停止。</param>
/// <param name="Failures">逐项失败说明（形如「MOD 名：原因」）。</param>
/// <param name="Warnings">逐项告警与批量作用域结束时回收的剩余告警。</param>
internal sealed record BatchRunOutcome(
    int Succeeded,
    int Total,
    bool Canceled,
    IReadOnlyList<string> Failures,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 批量逐项操作的共享骨架：复用 <see cref="ModActivationService.BeginSaveBatch"/> 批量作用域、
/// 每项之间检查取消令牌并上报进度、单项失败按策略继续或停止，结束后统一回收候选告警。
/// </summary>
/// <remarks>
/// 启用/禁用/重新复制与批量卸载共用本执行器，避免两处循环在保存作用域、取消、失败与进度语义上再次分叉。
/// </remarks>
internal static class BatchOperationRunner
{
    /// <summary>执行一批逐项操作。</summary>
    /// <typeparam name="TReport">单项操作返回的报告类型（用于收集逐项告警）。</typeparam>
    /// <param name="mods">待处理的 MOD（按顺序）。</param>
    /// <param name="activation">启用/禁用用例（提供批量保存与挂载索引作用域）。</param>
    /// <param name="action">单项操作。</param>
    /// <param name="collectWarnings">从单项报告提取告警（返回空集合表示无告警）。</param>
    /// <param name="continueOnFailure">单项失败后是否继续处理其它项。</param>
    /// <param name="cancellationToken">取消令牌（在项与项之间检查）。</param>
    /// <param name="progress">进度回调：<c>(已处理数, 总数)</c>；可能从后台线程调用。</param>
    /// <returns>统一执行结果。</returns>
    /// <exception cref="ArgumentNullException">任一必需参数为 <see langword="null"/>。</exception>
    public static BatchRunOutcome Run<TReport>(
        IReadOnlyList<ModRecord> mods,
        ModActivationService activation,
        Func<ModRecord, CancellationToken, TReport> action,
        Func<ModRecord, TReport, IEnumerable<string>> collectWarnings,
        bool continueOnFailure,
        CancellationToken cancellationToken,
        IProgress<(int Done, int Total)>? progress)
    {
        ArgumentNullException.ThrowIfNull(mods);
        ArgumentNullException.ThrowIfNull(activation);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(collectWarnings);

        List<string> failures = [];
        List<string> warnings = [];
        int succeeded = 0;
        bool canceled = false;

        // 批量作用域：状态落盘合并到作用域结束，MountService 复用并增量维护占用索引。
        using (activation.BeginSaveBatch())
        {
            for (int index = 0; index < mods.Count; index++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    canceled = true;
                    break;
                }

                ModRecord mod = mods[index];
                try
                {
                    TReport report = action(mod, cancellationToken);
                    foreach (string warning in collectWarnings(mod, report))
                    {
                        warnings.Add(warning);
                    }

                    succeeded++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    canceled = true;
                    break;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    failures.Add($"{mod.DisplayName}：{ex.Message}");
                    if (!continueOnFailure)
                    {
                        // 停止型批次：失败项不计入进度上报，与原有语义保持一致。
                        break;
                    }
                }

                progress?.Report((index + 1, mods.Count));
            }
        }

        // 作用域结束后回收未随逐项报告带出的候选告警（批量作用域约定）。
        warnings.AddRange(activation.TakeBatchWarnings());
        return new BatchRunOutcome(succeeded, mods.Count, canceled, failures, warnings);
    }
}
