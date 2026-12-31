using System.Text;
using System.Text.Json;

namespace VieNLink.Mobile;

internal static partial class ProbeClient
{
    /// <summary>
    /// Держит минимум рабочих серверов: проверяет партии, пока рабочих не станет
    /// не меньше <see cref="ProbeProfile.MinWorking"/> или партии не кончатся.
    /// Возвращает итоговое число рабочих серверов.
    /// </summary>
    public static async Task<int> EnsureWorkingQuotaAsync(
        int maxBatches,
        int batchSize,
        CancellationToken cancellationToken,
        bool fullDomains = true)
    {
        if (ProbeScheduler.IsProbeProcess())
        {
            return 0;
        }

        NodeStore.EnsureLoaded();
        var working = NodeStore.Summary().Working;
        for (var batch = 1; batch <= Math.Max(1, maxBatches); batch++)
        {
            if (cancellationToken.IsCancellationRequested ||
                TunnelService.IsBypassMode ||
                working >= ProbeProfile.MinWorking)
            {
                break;
            }

            var summary = await RunBatchAsync(
                batchSize, cancellationToken, fullDomains: fullDomains).ConfigureAwait(false);
            if (summary.Tested == 0)
            {
                break;
            }

            working = NodeStore.Summary().Working;
            AppLog.Write("probe",
                $"Партия {batch}: проверено {summary.Tested}, рабочих {working} " +
                $"(минимум {ProbeProfile.MinWorking})");
        }

        return working;
    }

    /// <summary>
    /// Заботится о сервисе: если рабочего сервера с доступом к нему нет, проверяет партии
    /// непроверенных серверов, пока такой не появится. Сначала берутся серверы из источников,
    /// которые уже давали рабочий доступ к этому сервису. Нужно для гарантии
    /// «у кнопки YouTube всегда есть живой сервер».
    /// </summary>
    public static async Task<ProxyNode?> EnsureServiceNodeAsync(
        NodeStore.QuickService service,
        int maxBatches,
        CancellationToken cancellationToken,
        bool fullDomains = true)
    {
        if (ProbeScheduler.IsProbeProcess())
        {
            return null;
        }

        NodeStore.EnsureLoaded();
        var existing = NodeStore.PickForService(service);
        // Раньше здесь был безусловный return existing: если у сервиса уже был хоть
        // один рабочий сервер (например, 12 YouTube при квоте 20), поиск новых под
        // этот сервис не запускался вовсе, и счётчик стоял на месте. Возвращаем
        // существующий только когда квота сервиса действительно набрана.
        var counts = NodeStore.Summary();
        var serviceCount = service switch
        {
            NodeStore.QuickService.YouTube => counts.Youtube,
            NodeStore.QuickService.Telegram => counts.Telegram,
            NodeStore.QuickService.Discord => counts.Discord,
            NodeStore.QuickService.Universal => counts.Universal,
            _ => counts.Working,
        };
        if (existing is not null && serviceCount >= ProbeProfile.MinWorkingPerService)
        {
            return existing;
        }

        for (var batch = 1; batch <= Math.Max(1, maxBatches); batch++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            // После каждой партии пересчитываем: источники, которые уже дали доступ
            // к сервису, проверяются первыми — так нужный сервер находится быстрее.
            var scores = BuildSourceScores(NodeStore.Snapshot(), node => Reached(node, service));
            var batchStarted = DateTime.UtcNow;
            // Партия умеренная: 200 серверов с полным набором доменов проверяются
            // минутами, а цель — быстрее обновлять счётчик и искать дальше.
            var summary = await RunBatchAsync(
                Math.Min(NodeTester.MaxBatch, 80),
                cancellationToken,
                progress: null,
                recheckWorking: false,
                sourceScore: node => SourceScoreOf(scores, node.SourceName),
                fullDomains: fullDomains).ConfigureAwait(false);

            if (summary.Tested == 0)
            {
                return null;
            }

            var found = PickFreshForService(service, batchStarted);
            if (found is not null)
            {
                AppLog.Write("probe", $"{service}: рабочий сервер найден автоматически, партий {batch}");
                return found;
            }

            AppLog.Write("probe", $"{service}: в партии {batch} подходящих серверов нет");
        }

        return null;
    }

    /// <summary>
    /// Скрытая перепроверка серверов, не прошедших первую проверку: в рабочий список
    /// они не входят, проверяются отдельной партией в :probe (не трогая текущий VPN).
    /// Открывшиеся возвращаются в рабочие, остальные остаются в скрытом списке до срока.
    /// Возвращает null, если скрытых серверов нет.
    /// </summary>
    public static async Task<NodeTestSummary?> RunHiddenBatchAsync(
        int max,
        CancellationToken cancellationToken)
    {
        if (ProbeScheduler.IsProbeProcess())
        {
            return null;
        }

        // Фоновая перепроверка скрытых не должна забирать :probe у ручной проверки
        // (и вклиниваться в неё между партиями): иначе ручная получает «Проверка уже идёт».
        if (_manualRun || IsRunning)
        {
            return null;
        }

        var nodes = HiddenNodeStore.TakeForCheck(max);
        if (nodes.Count == 0)
        {
            return null;
        }

        return await RunAsync(nodes, cancellationToken, progress: null, fullDomains: false)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Сервер с доступом к сервису, проверенный после указанного момента. Именно он годится
    /// для подключения: старый «рабочий» сервер мог уже умереть, а откат партии его не обновляет.
    /// </summary>
    public static ProxyNode? PickFreshForService(NodeStore.QuickService service, DateTime sinceUtc)
    {
        return NodeStore.Snapshot()
            .Where(node => node.Status == NodeStatus.Working &&
                           node.CheckedAtUtc is { } checkedAt && checkedAt >= sinceUtc &&
                           Reached(node, service))
            .OrderByDescending(node => NodeRanking.ServiceQualityStars(node, NodeStore.ServiceKey(service)))
            .ThenByDescending(node => node.OpenDomains)
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .FirstOrDefault();
    }

    /// <summary>Доля серверов источника, у которых есть доступ к сервису (0–1000).</summary>
    private static Dictionary<string, int> BuildSourceScores(
        IReadOnlyList<ProxyNode> snapshot,
        Func<ProxyNode, bool> reached)
    {
        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var opened = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in snapshot)
        {
            // Непроверенные серверы не портят оценку источника: иначе у большого свежего
            // списка выход всегда «почти ноль» и он навсегда уезжает в конец очереди.
            if (node.CheckedAtUtc is null && node.Status == NodeStatus.Unknown)
            {
                continue;
            }

            var hasAccess = reached(node);
            foreach (var source in NodeFailover.SplitSources(node.SourceName))
            {
                totals[source] = totals.GetValueOrDefault(source) + 1;
                if (hasAccess)
                {
                    opened[source] = opened.GetValueOrDefault(source) + 1;
                }
            }
        }

        var scores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in totals)
        {
            scores[pair.Key] = opened.GetValueOrDefault(pair.Key) * 1000 / pair.Value;
        }

        return scores;
    }

    private static int SourceScoreOf(Dictionary<string, int> scores, string? sourceName) =>
        NodeFailover.BestSourceScore(scores, sourceName);

    /// <summary>Есть ли у сервера подтверждённый доступ к сервису.</summary>
    private static bool Reached(ProxyNode node, NodeStore.QuickService service) =>
        NodeAvailability.OpenedFor(node, service switch
        {
            NodeStore.QuickService.YouTube => "youtube",
            NodeStore.QuickService.Telegram => "telegram",
            NodeStore.QuickService.Discord => "discord",
            _ => "universal",
        });
}
