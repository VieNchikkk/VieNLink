using System.Text;
using System.Text.Json;

namespace VieNLink.Mobile;

internal static partial class ProbeClient
{
    /// <summary>
    /// Проверяет накопившиеся/давно проверенные серверы небольшой партией.
    /// <paramref name="recheckWorking"/> — ручная проверка: перепроверяются и рабочие
    /// серверы, иначе после первого прохода кнопка «Проверить» ничего бы не делала.
    /// </summary>
    public static async Task<NodeTestSummary> RunBatchAsync(
        int max,
        CancellationToken cancellationToken,
        IProgress<ProbeProgress>? progress = null,
        bool recheckWorking = false,
        Func<ProxyNode, int>? sourceScore = null,
        bool workingOnly = false,
        bool manual = false,
        bool newOnly = false,
        bool fullDomains = true,
        string? onlyService = null)
    {
        if (ProbeScheduler.IsProbeProcess())
        {
            return new NodeTestSummary(0, 0, 0, null);
        }

        // Пока идёт ручной прогон, фоновые партии не запускаются: иначе они отбирают
        // :probe в промежутках между партиями и ручная проверка стоит на месте.
        if (_manualRun && !manual)
        {
            return new NodeTestSummary(0, 0, 0, BusyError);
        }

        await Task.Run(() => NodeStore.EnsureLoaded(), cancellationToken).ConfigureAwait(false);
        // Партия идёт по текущей сети: уточняем окно перепроверки перед отбором серверов.
        NetworkPresets.SyncProfile();
        // TUN-обход не блокирует проверку: приложение и :probe исключены из VpnService
        // (AddDisallowedApplication), пробное ядро ходит напрямую. Обход не трогаем.
        if (_paused)
        {
            return new NodeTestSummary(0, 0, 0, StoppedError);
        }

        // Рабочие серверы перепроверяем чаще окна свежести — по
        // NodeLimits.WorkingRecheckMinutes (5 мин), начиная за минуту до истечения.
        // Бесплатный сервер живёт минуты, и «рабочий» из кэша без перепроверки
        // обещает кнопке сервер, которого уже нет.
        var nowUtc = DateTime.UtcNow;
        var workingCutoff = NodeAvailability.RecheckCutoffUtc(nowUtc);
        // После провала рабочий сервер не проверяем снова в следующей же партии:
        // иначе фон набирает три провала за пару минут и отправляет живой сервер
        // в отсев. Ручная перепроверка (recheckWorking) паузу обходит — но не любое
        // нажатие «Проверить серверы»: иначе одна кнопка давала 5–6 провалов подряд.
        bool RetryAllowed(ProxyNode node) =>
            recheckWorking || NodeAvailability.RetryAllowed(node, nowUtc);
        // Снимок и сортировка тысяч серверов — в фоне: на UI-потоке это давало ANR
        // при нажатии кнопок сервисов и «Универсальный».
        var ordered = await Task.Run(() =>
        {
            var snapshot = NodeStore.Snapshot();
            // Источники, которые уже проверялись, но ни разу не дали рабочего сервера,
            // в фоновую партию не берём: иначе партия целиком уходит на мёртвые адреса.
            // Ручная проверка и «Перепроверить всё» ограничение обходят.
            var barren = manual || recheckWorking
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : NodeSourceStats.BarrenSources(snapshot);

            var list = NodeStore.OrderForConfig(snapshot)
                // Один сервер — одна проверка: одинаковые outbound'ы не попадают в партию дважды.
                .DistinctBy(node => node.Tag, StringComparer.OrdinalIgnoreCase)
                .Where(node => workingOnly
                    ? node.Status == NodeStatus.Working &&
                      // Не перепроверяем только что подтверждённые рабочие: иначе при
                      // очереди устаревших (следующая партия через минуту) один и тот же
                      // свежий сервер тестировался каждый такт и «исчезал» через минуту
                      // после появления (жалоба 31.12.2026). Свежие — только по сроку.
                      (node.CheckedAtUtc is null || node.CheckedAtUtc < workingCutoff) &&
                      RetryAllowed(node)
                    : newOnly
                        // Такт поиска новых серверов: рабочих не берём — они
                        // перепроверяются в остальные такты и раньше занимали всю партию.
                        ? node.Status == NodeStatus.Unknown
                        : node.Status == NodeStatus.Unknown ||
                          (node.Status == NodeStatus.Working &&
                           (recheckWorking || node.CheckedAtUtc is null ||
                            node.CheckedAtUtc < workingCutoff) &&
                           (recheckWorking || RetryAllowed(node))))
                .Where(node => !NodeSourceStats.FromBarrenOnly(node, barren))
                // Сначала непроверенные и самые свежие из источников: бесплатные серверы живут
                // недолго, и проверять вчерашний список полезнее, чем недельный. Затем — серверы
                // из источников, которые уже давали живые серверы (sourceScore).
                // Но первыми идут рабочие с устаревшей проверкой: именно они показаны
                // в счётчиках, и их смерть важнее поиска среди непроверенных.
                .OrderBy(node => node.Status == NodeStatus.Working ? 0 : 1)
                // Серверы из локальной сети (с телефона/ПК/ТВ) проверяем первыми,
                // пока они ещё не провалили проверку (иначе мёртвый LAN-сервер
                // навсегда занимал бы верх партии).
                .ThenByDescending(node => node.IsLanShared && node.FailCount == 0)
                // Сначала источники, которые уже давали живые серверы (как на ПК):
                // иначе непроверенные серверы из больших мёртвых списков занимали всю
                // партию, а серверы проверенных источников, уже пробованные один раз
                // (FailCount=1, Status=Unknown), ждали в конце очереди. После источника —
                // ещё не пробованные, затем более свежие.
                .ThenByDescending(node => sourceScore?.Invoke(node) ?? 0)
                .ThenBy(node => node.TriedAtUtc is null ? 0 : 1)
                .ThenByDescending(node => node.LastSeenUtc)
                .ToList();
            // При перепроверке рабочих первыми берём самых старых по проверке:
            // устаревшие (старше 30 минут) обязаны попасть в текущую партию, иначе
            // их вытеснят недавние рабочие и счётчики успеют показать «−N».
            return workingOnly
                ? list.OrderBy(node => node.CheckedAtUtc ?? DateTime.MinValue).ToList()
                : list;
        }, cancellationToken).ConfigureAwait(false);

        // Рабочие — первыми, новые перемешиваем по источникам: первый большой мёртвый
        // список не должен занимать всю партию.
        var batchLimit = Math.Clamp(max, 1, 200);
        var workingNodes = ordered.Where(node => node.Status == NodeStatus.Working).ToList();
        var freshNodes = ordered.Where(node => node.Status != NodeStatus.Working).ToList();

        // Проверка «на уровне источника»: источник без единого рабочего сервера получает
        // 2–3 слота на партию, источник с подтверждённым выходом — до 10. Иначе 4700
        // серверов из десятка мёртвых списков съедают все проверки, а живые ждут очереди.
        int SourceCap(ProxyNode node)
        {
            // Серверы, полученные от устройства в локальной сети, не режем лимитом
            // на источник: они должны провериться в приоритете.
            if (node.IsLanShared && node.FailCount == 0)
            {
                return Math.Max(batchLimit, 50);
            }

            var score = sourceScore?.Invoke(node) ?? 0;
            return score <= 0 ? 3 : score < 50 ? 6 : 10;
        }

        var candidates = workingNodes
            .Concat(NodeFailover.TakeWithSourceCap(
                freshNodes, Math.Max(0, batchLimit - workingNodes.Count), SourceCap))
            .Take(batchLimit)
            .ToList();

        // Отсев не проверяем автоматически: только по кнопке «Перепроверить всё»
        // на экране «Отсев — Перепроверка».
        if (candidates.Count == 0)
        {
            return new NodeTestSummary(0, 0, 0, NodeStore.Nodes.Count == 0
                ? "Список серверов пуст: сначала обновите источники"
                : NothingToCheckError);
        }

        return await RunAsync(candidates, cancellationToken, progress,
                // Перепроверка рабочих не считает 18 доменов; фоновый поиск при
                // выключенном экране тоже обходится базовыми адресами сервисов.
                // Набор служб (SelectProbes) от этого не зависит — проверяются все.
                fullDomains: fullDomains && !workingOnly,
                onlyService: onlyService)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Сколько партий проверяет одно нажатие «Проверить серверы»: 5 × 200 = 1000 серверов
    /// за один запуск. Так партии идут подряд в одном процессе :probe, а не по одной.
    /// </summary>
    public const int ManualBatches = 5;

    /// <summary>
    /// Идёт ручной прогон «Проверить серверы» (несколько партий подряд): фоновая
    /// проверка в это время не запускает свои партии, иначе они отбирают :probe
    /// друг у друга и ручной прогон застревает между партиями.
    /// </summary>
    public static bool IsManualRun => _manualRun;

    private static volatile bool _manualRun;

    /// <summary>
    /// Проверяет несколько партий подряд. Останавливается, когда партии кончились,
    /// проверять нечего или пользователь нажал «Остановить поиск». Возвращает суммарную
    /// сводку (Tested — всего за все партии) и число выполненных партий.
    /// </summary>
    /// <summary>
    /// Ручная проверка серверов из отсева через отдельный процесс :probe.
    /// DNS — явный UDP (как в пакетной проверке), текущий VPN не трогается.
    /// Проверяем партиями по 20 (быстрее одиночных запусков :probe и с TCP-предпроверкой):
    /// в статусе видно, какие серверы в текущей партии, затем итог партии — кто вернулся
    /// в рабочие, кто удалён. Открывшиеся возвращаются в рабочие, неработающие после
    /// ручной перепроверки удаляются из отсева (требование владельца 29.12.2026).
    /// Возвращает имена обеих групп.
    /// </summary>
    public static async Task<RejectedRecheckOutcome> RecheckRejectedAsync(
        IReadOnlyList<RejectedNode> items,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        // «Перепроверить всё» в отсеве — явное действие пользователя: снимаем прежнюю
        // остановку поиска. Иначе RunAsync сразу возвращает «Поиск серверов остановлен»
        // для каждого сервера, ни один не проверяется, а в статусе остаётся последнее
        // «Проверяю из отсева: …» из очереди сообщений.
        Resume();
        // Пока идёт ручная перепроверка отсева, фоновый планировщик не должен забирать
        // :probe своими партиями: иначе RunAsync получает «занято» и сервер молча
        // пропускается. Прежнее значение возвращаем, если параллельно шёл другой ручной прогон.
        var previousManualRun = _manualRun;
        _manualRun = true;
        var tested = 0;
        var restored = new List<string>();
        var removed = new List<string>();
        const int batchSize = 20;
        try
        {
            await TakeOverProbeAsync(cancellationToken).ConfigureAwait(false);
            for (var start = 0; start < items.Count; start += batchSize)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var chunk = items.Skip(start).Take(batchSize).ToList();
                var range = chunk.Count == 1
                    ? $"{start + 1} из {items.Count}"
                    : $"{start + 1}–{start + chunk.Count} из {items.Count}";
                progress?.Report(
                    $"Проверяю из отсева ({range}): " +
                    string.Join(", ", chunk.Take(4).Select(item => item.Node.Name)) +
                    (chunk.Count > 4 ? $" и ещё {chunk.Count - 4}" : string.Empty));

                // «Занято» может значить, что :probe ещё доигрывает чужую партию.
                // Ждём её до двух минут, а не пропускаем серверы молча.
                var busyWaits = 0;
                NodeTestSummary summary;
                while (true)
                {
                    // DNS — явный UDP (77.88.8.8), как в пакетной проверке, а не через
                    // сам сервер: иначе у сервера с доменным адресом резолв его имени
                    // уходит в тот же прокси (DNS query loopback) и проверка всегда
                    // проваливается (сервер навсегда застревает в отсеве).
                    summary = await RunAsync(
                        chunk.Select(item => item.Node).ToList(), cancellationToken, null,
                        fullDomains: false).ConfigureAwait(false);
                    // RunAsync при отмене возвращает обычную сводку «Поиск серверов остановлен»,
                    // не бросая исключение. Без этой проверки отмена выглядела как успешное
                    // завершение: «Перепроверено 82» после двух проверенных серверов.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    if (summary.Error != BusyError)
                    {
                        break;
                    }

                    if (++busyWaits >= 240)
                    {
                        // Не отчитываемся «Перепроверено N», если серверы так и не проверили.
                        throw new InvalidOperationException("Проверка уже идёт — повторите позже");
                    }

                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }

                if (summary.Error is not null)
                {
                    // Ошибка сети/ядра или остановка — партия не проверена, из отсева
                    // её не удаляем: прерываем прогон, уже проверенные учтены.
                    throw new InvalidOperationException(summary.Error);
                }

                tested += chunk.Count;
                // ApplyRejected уже вернул открывшихся в рабочие (их записи исчезли
                // из отсева). Кто остался — не открылся (или не ответил по TCP):
                // после ручной перепроверки удаляем его из отсева вообще.
                var stillRejected = RejectedNodeStore.Load()
                    .Select(item => item.Node.Id)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var batchRestored = new List<string>();
                var batchRemoved = new List<string>();
                foreach (var item in chunk)
                {
                    if (stillRejected.Contains(item.Node.Id))
                    {
                        RejectedNodeStore.Remove(new[] { item.Node.Id });
                        removed.Add(item.Node.Name);
                        batchRemoved.Add(item.Node.Name);
                        AppLog.Write("probe",
                            $"Отсев: «{item.Node.Name}» не открылся — удалён из отсева");
                    }
                    else
                    {
                        restored.Add(item.Node.Name);
                        batchRestored.Add(item.Node.Name);
                    }
                }

                progress?.Report(
                    $"Партия ({range}): в рабочие {batchRestored.Count}" +
                    (batchRestored.Count > 0
                        ? $" ({string.Join(", ", batchRestored.Take(4))}" +
                          (batchRestored.Count > 4 ? $" и ещё {batchRestored.Count - 4}" : string.Empty) + ")"
                        : string.Empty) +
                    $" · удалено из отсева {batchRemoved.Count}" +
                    (batchRemoved.Count > 0
                        ? $" ({string.Join(", ", batchRemoved.Take(4))}" +
                          (batchRemoved.Count > 4 ? $" и ещё {batchRemoved.Count - 4}" : string.Empty) + ")"
                        : string.Empty));
            }
        }
        finally
        {
            _manualRun = previousManualRun;
        }

        return new RejectedRecheckOutcome(tested, restored, removed);
    }

    /// <summary>
    /// Проверка по явному действию пользователя (добавленный вручную сервер, импорт
    /// списка из файла): отменяет фоновую партию, чтобы :probe не был занят, снимает
    /// прежнюю остановку поиска и не даёт планировщику перехватить проверку.
    /// Иначе импорт получал «Проверка уже идёт» и серверы оставались непроверенными.
    /// </summary>
    /// <summary>
    /// Ручное действие пользователя вытесняет фоновую проверку: отменяем её, ждём выхода
    /// старого RunAsync (освобождения <see cref="Gate"/>) и фонового StopProbeProcess,
    /// затем снимаем паузу, которую ставит <see cref="Cancel"/>.
    /// </summary>
    internal static Task TakeOverForManualAsync(CancellationToken cancellationToken) =>
        TakeOverProbeAsync(cancellationToken);

    private static async Task TakeOverProbeAsync(CancellationToken cancellationToken)
    {
        Resume();
        if (IsRunning)
        {
            Cancel();
            for (var wait = 0; wait < 40 && IsRunning; wait++)
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }

        // Старый StopProbeProcess из Cancel() ещё может работать: дожидаемся его,
        // иначе он способен убить только что запущенный новый :probe.
        try
        {
            await _stopTask.WaitAsync(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Завис на завершении — дальше RunAsync сам погасит прошлый :probe.
        }

        Resume();
    }

    public static async Task<NodeTestSummary> RunUserAsync(
        IReadOnlyList<ProxyNode> nodes,
        CancellationToken cancellationToken,
        IProgress<ProbeProgress>? progress = null,
        bool fullDomains = true,
        string? onlyService = null)
    {
        var previousManualRun = _manualRun;
        _manualRun = true;
        try
        {
            await TakeOverProbeAsync(cancellationToken).ConfigureAwait(false);
            for (var attempt = 0; ; attempt++)
            {
                var summary = await RunAsync(nodes, cancellationToken, progress, fullDomains,
                    onlyService: onlyService).ConfigureAwait(false);
                if (summary.Error != BusyError || attempt >= 8)
                {
                    return summary;
                }

                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _manualRun = previousManualRun;
        }
    }

    /// <summary>
    /// Начать ручную проверку на несколько партий: пока она идёт, фоновый планировщик
    /// не должен вклиниваться между партиями и отбирать :probe. Возвращает прежнее
    /// состояние для <see cref="EndManualRun"/>.
    /// </summary>
    public static bool BeginManualRun()
    {
        var previous = _manualRun;
        _manualRun = true;
        return previous;
    }

    public static void EndManualRun(bool previous) => _manualRun = previous;

    public static async Task<(NodeTestSummary Summary, int Batches)> RunBatchesAsync(
        int batches,
        int batchSize,
        CancellationToken cancellationToken,
        bool recheckWorking = false,
        Action<int, int>? batchStarted = null,
        Action<int, ProbeProgress>? progress = null,
        Action<int, int, NodeTestSummary>? batchFinished = null)
    {
        var limit = Math.Max(1, batches);
        // Итог — сумма по всем выполненным партиям. Раньше возвращалась последняя партия
        // с подменённым Tested: на экране «Серверы» выходило «Проверено 998: рабочих 2»
        // (рабочие/сервисы/удалено — только из пятой партии, а проверено — из всех пяти).
        var totalTested = 0;
        var totalWorking = 0;
        var totalRemoved = 0;
        var totalUniversal = 0;
        var totalYoutube = 0;
        var totalTelegram = 0;
        var totalDiscord = 0;
        var totalNew = 0;
        var bestDomains = 0;
        string? error = null;
        var done = 0;
        var previousManualRun = _manualRun;
        _manualRun = true;
        try
        {
            // Ручной прогон вытесняет фоновую партию, а не сдаётся через ~5 с
            // с «Проверка уже идёт»: фоновая партия 60–200 серверов может идти минуту.
            await TakeOverProbeAsync(cancellationToken).ConfigureAwait(false);
            for (var batch = 1; batch <= limit; batch++)
            {
                if (cancellationToken.IsCancellationRequested || _paused)
                {
                    break;
                }

                var index = batch;
                batchStarted?.Invoke(index, limit);
                var reporter = progress is null
                    ? null
                    : new Progress<ProbeProgress>(state => progress(index, state));

                NodeTestSummary summary;
                for (var attempt = 0; ; attempt++)
                {
                    // Рабочие серверы перепроверяем только в первой партии: они стоят первыми,
                    // а дальше они уже свежие. Иначе одна и та же десятка рабочих проверялась бы
                    // в каждой из пяти партий и съедала место у непроверенных.
                    summary = await RunBatchAsync(
                            batchSize,
                            cancellationToken,
                            reporter,
                            recheckWorking && batch == 1,
                            workingOnly: false,
                            manual: true)
                        .ConfigureAwait(false);
                    if (summary.Error != BusyError || attempt >= 8 ||
                        cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    // Прошлая партия ещё отпускает :probe — ждём её и пробуем снова,
                    // иначе нажатие выглядело бы как «ничего не произошло».
                    batchStarted?.Invoke(index, limit);
                    await Task.Delay(600, cancellationToken).ConfigureAwait(false);
                }

                if (summary.Error is not null)
                {
                    error = summary.Error;
                }

                if (cancellationToken.IsCancellationRequested || summary.Tested == 0)
                {
                    break;
                }

                totalTested += summary.Tested;
                totalWorking += summary.Working;
                totalRemoved += summary.Removed;
                totalUniversal += summary.Universal;
                totalYoutube += summary.Youtube;
                totalTelegram += summary.Telegram;
                totalDiscord += summary.Discord;
                totalNew += summary.NewWorking;
                bestDomains = Math.Max(bestDomains, summary.BestDomains);
                done = batch;

                // Партия применилась: рабочие уже в списке, следующая строка прогресса
                // покажет выросший общий счётчик.
                batchFinished?.Invoke(index, limit, summary);
            }

            if ((cancellationToken.IsCancellationRequested || _paused) && error is null)
            {
                error = StoppedError;
            }

            return (new NodeTestSummary(totalTested, totalWorking, totalRemoved, error,
                totalUniversal, totalYoutube, totalTelegram, totalDiscord, bestDomains, totalNew), done);
        }
        finally
        {
            _manualRun = previousManualRun;
        }
    }
}
