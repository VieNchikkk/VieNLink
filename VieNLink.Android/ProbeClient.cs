using System.Text;
using System.Text.Json;

namespace VieNLink.Mobile;

/// <summary>
/// Основной процесс запускает проверку в :probe и применяет результаты.
/// Проверка не трогает основное ядро и VPN: у неё свой процесс, порты и папка кэша.
/// </summary>
internal static class ProbeClient
{
    /// <summary>Ответ на попытку проверки, когда :probe уже занят другой партией.</summary>
    public const string BusyError = "Проверка уже идёт";

    /// <summary>Ответ, когда поиск остановлен пользователем или отменён вызывающим.</summary>
    public const string StoppedError = "Поиск серверов остановлен";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static bool IsRunning => Gate.CurrentCount == 0;

    private static CancellationTokenSource? _current;
    private static volatile bool _paused;
    /// <summary>Фоновая остановка :probe; новый ручной запуск ждёт её, чтобы старый
    /// StopProbeProcess не убил только что запущенный процесс проверки.</summary>
    private static Task _stopTask = Task.CompletedTask;

    private static void RequestStopProbe()
    {
        _stopTask = Task.Run(StopProbeProcess);
    }

    /// <summary>
    /// Поиск остановлен пользователем: фоновые партии не запускаются, пока он сам
    /// не нажмёт «Проверить серверы» или кнопку сервиса.
    /// </summary>
    public static bool IsPaused => _paused;

    /// <summary>
    /// Останавливает текущую проверку и приостанавливает фоновый поиск до следующего
    /// явного действия пользователя. Процесс :probe получает команду завершиться,
    /// чтобы не продолжать тратить трафик после отмены.
    /// </summary>
    public static void Cancel()
    {
        _paused = true;
        try
        {
            _current?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Проверка уже завершилась.
        }

        // Не блокируем UI: если :probe завис в native-коде, ожидание системного
        // сервиса или остановки процесса может занять секунды. Журнал тоже пишем в фоне:
        // запись файла на UI-потоке — лишняя задержка нажатия.
        _stopTask = Task.Run(() =>
        {
            StopProbeProcess();
            AppLog.Write("probe", "Поиск серверов остановлен пользователем");
        });
        ReportActivity("Поиск серверов остановлен", 15);
    }

    /// <summary>
    /// Прерывает текущую проверку и гасит :probe, не приостанавливая фоновый поиск.
    /// Нужно кнопке «Отмена» на экране отсева: без остановки процесса он продолжал бы
    /// проверять сервер (до минуты при подтверждении провала) и мог дописать результат
    /// уже после отмены — тот применился бы при следующем запуске как оставшийся.
    /// </summary>
    public static void StopCurrent()
    {
        try
        {
            _current?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Проверка уже завершилась.
        }

        RequestStopProbe();
    }

    /// <summary>Снова разрешает поиск: пользователь нажал «Проверить» или кнопку сервиса.</summary>
    public static void Resume()
    {
        if (_paused)
        {
            _paused = false;
            AppLog.Write("probe", "Поиск серверов возобновлён");
        }
    }

    /// <summary>Гасит отдельный процесс проверки: после отмены ему нечего делать.</summary>
    private static void StopProbeProcess()
    {
        if (TryKillProbeProcess())
        {
            return;
        }

        try
        {
            var context = Android.App.Application.Context;
            var intent = new Android.Content.Intent(context, typeof(ProbeService))
                .SetAction(ProbeProtocol.StopAction);
            context.StartService(intent);
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Не удалось остановить процесс проверки", exception);
        }
    }

    /// <summary>
    /// Завершает живой :probe по PID (тот же UID). Так новый запуск гарантированно
    /// получает чистый процесс, даже если прошлая партия не ответила и осталась висеть.
    /// </summary>
    private static bool TryKillProbeProcess()
    {
        try
        {
            if (FindProbeProcess() is { } probe)
            {
                Android.OS.Process.KillProcess(probe.Pid);
                AppLog.Write("probe", "Процесс :probe завершён принудительно");
                return true;
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Не удалось принудительно завершить :probe", exception);
        }

        return false;
    }

    private static Android.App.ActivityManager.RunningAppProcessInfo? FindProbeProcess()
    {
        var context = Android.App.Application.Context;
        return context.GetSystemService(Android.Content.Context.ActivityService)
            is Android.App.ActivityManager manager
            ? manager.RunningAppProcesses?.FirstOrDefault(process =>
                string.Equals(process.ProcessName, context.PackageName + ":probe",
                    StringComparison.Ordinal))
            : null;
    }

    /// <summary>
    /// Гасит прошлый :probe и ждёт его выхода (до 3 с). Без ожидания старый процесс
    /// мог дописать файл результатов уже после того, как основной процесс его удалил.
    /// </summary>
    private static async Task StopPreviousProbeAsync(CancellationToken token)
    {
        if (!TryKillProbeProcess())
        {
            return;
        }

        for (var attempt = 0; attempt < 30; attempt++)
        {
            if (!IsProbeProcessAlive())
            {
                return;
            }

            await Task.Delay(100, token).ConfigureAwait(false);
        }

        AppLog.Write("probe", "Прошлый :probe не завершился за 3 с — запускаю новую партию");
    }

    private static bool IsProbeProcessAlive()
    {
        try
        {
            return FindProbeProcess() is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Чистит файлы прошлой партии. Вызывать только после остановки прошлого :probe:
    /// иначе устаревший результат вернулся бы как свежий.
    /// </summary>
    private static void DeleteProbeFiles()
    {
        foreach (var path in new[]
                 {
                     ProbeProtocol.ResultPath,
                     ProbeProtocol.ProgressPath,
                     ProbeProtocol.LivePath,
                 })
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Файл перезапишется новой партией.
            }
        }
    }

    private static string? _activity;
    private static DateTime _activityUntilUtc;

    /// <summary>
    /// Что сейчас делает проверка (включая фоновую): строка для шапки и экрана «Серверы».
    /// Погасает сама, чтобы не застрять на экране после завершения.
    /// </summary>
    public static string? ActivityText =>
        _activity is not null && DateTime.UtcNow < _activityUntilUtc ? _activity : null;

    private static void ReportActivity(string text, int holdSeconds = 10)
    {
        _activity = text;
        _activityUntilUtc = DateTime.UtcNow.AddSeconds(Math.Max(1, holdSeconds));
    }

    /// <summary>Партия ничего не проверяла: все серверы для неё уже свежие.</summary>
    public const string NothingToCheckError = "Проверять нечего: все серверы проверены недавно";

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
        if (TunnelService.IsBypassMode)
        {
            return new NodeTestSummary(0, 0, 0,
                "В TUN-обходе проверка серверов недоступна: он перехватывает весь трафик.");
        }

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
    /// Guard для <see cref="ApplyPendingResults"/>: его запускают два места при старте
    /// (планировщик и Maintenance), и без флага одни и те же результаты применялись бы
    /// дважды — два SaveNodes и два выбора сервера на одних данных.
    /// </summary>
    private static int _applyingPending;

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

    /// <summary>
    /// Применяет результаты, оставшиеся от прошлой проверки: если основной процесс
    /// убили в фоне до чтения файла, работа :probe не должна пропасть.
    /// Возвращает число применённых серверов.
    /// </summary>
    public static int ApplyPendingResults()
    {
        if (ProbeScheduler.IsProbeProcess() || IsRunning || _manualRun)
        {
            return 0;
        }

        if (Interlocked.CompareExchange(ref _applyingPending, 1, 0) != 0)
        {
            return 0;
        }

        try
        {
            if (!File.Exists(ProbeProtocol.ResultPath))
            {
                return 0;
            }

            var result = JsonSerializer.Deserialize<ProbeResultFile>(
                File.ReadAllText(ProbeProtocol.ResultPath), ProbeProtocol.Json);
            if (result is null || result.Nodes.Count == 0)
            {
                File.Delete(ProbeProtocol.ResultPath);
                return 0;
            }

            // Файл мог пролежать с прошлого запуска (телефон в фоне, процесс убили):
            // применять несвежие статусы нельзя — они вернули бы в счётчики серверы,
            // которых давно нет. Своя отметка записи, для старых файлов — время файла.
            var savedAtUtc = result.SavedAtUtc ?? File.GetLastWriteTimeUtc(ProbeProtocol.ResultPath);
            if (DateTime.UtcNow - savedAtUtc > ProbeProtocol.ResultsFreshFor)
            {
                File.Delete(ProbeProtocol.ResultPath);
                AppLog.Write("probe",
                    $"Оставшиеся результаты проверки устарели ({savedAtUtc.ToLocalTime():dd.MM HH:mm}) — не применяю");
                return 0;
            }

            NodeStore.EnsureLoaded();
            Apply(result);
            File.Delete(ProbeProtocol.ResultPath);
            AppLog.Write("probe",
                $"Применены результаты фоновой проверки, оставшиеся с прошлого запуска: {result.Nodes.Count}");
            return result.Nodes.Count;
        }
        catch (Exception exception) when (exception is IOException or JsonException
                                             or UnauthorizedAccessException)
        {
            AppLog.Write("probe", "Не удалось применить оставшиеся результаты проверки", exception);
            return 0;
        }
        finally
        {
            Interlocked.Exchange(ref _applyingPending, 0);
        }
    }

    /// <summary>Запускает :probe и ждёт файл результатов. null — занято или не удалось.</summary>
    public static async Task<NodeTestSummary> RunAsync(
        IReadOnlyList<ProxyNode> nodes,
        CancellationToken cancellationToken,
        IProgress<ProbeProgress>? progress = null,
        bool fullDomains = true,
        bool dnsThroughProxy = false,
        string? onlyService = null)
    {
        if (nodes.Count == 0)
        {
            return new NodeTestSummary(0, 0, 0, null);
        }

        if (_paused)
        {
            return new NodeTestSummary(0, 0, 0, StoppedError);
        }

        // В TUN-обходе проверка серверов запрещена (как в RunBatchAsync): иначе ручные
        // проверки в обход этого запрета запускали :probe, а трафик обхода режет
        // провайдер, и серверы получали ложные провалы.
        if (TunnelService.IsBypassMode)
        {
            return new NodeTestSummary(0, 0, 0,
                "В TUN-обходе проверка серверов недоступна: он перехватывает весь трафик.");
        }

        if (!await Gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new NodeTestSummary(0, 0, 0, BusyError);
        }

        // Внутренняя отмена (кнопка «Остановить») должна прерывать и ожидание файла:
        // иначе интерфейс висел бы до конца партии в :probe.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _current = linked;
        var token = linked.Token;
        // Исходные состояния узлов, изменённых live-результатами: нужны для отката
        // в catch/ранних return (поэтому словарь объявлен до try).
        var liveBackups = new Dictionary<string, NodeBackup>(StringComparer.OrdinalIgnoreCase);

        try
        {
            progress?.Report(new ProbeProgress("Готовлю проверку…", 0, nodes.Count, 0));
            ReportActivity("Проверяю серверы: готовлю проверку…", 30);

            // Мёртвые хост:порты отсеиваем быстрым TCP-опросом в этом процессе.
            // В :probe уходят только живые адреса — иначе партия тратит минуты
            // на ожидание таймаутов заведомо нерабочих серверов.
            var toTest = nodes;
            var dropped = 0;
            if (nodes.Count >= NodePrecheck.MinBatch)
            {
                ReportActivity("Проверяю доступность серверов…", 20);
                var alive = await NodePrecheck.FilterAliveAsync(
                        nodes,
                        64,
                        NodePrecheck.DefaultTimeoutMs,
                        null,
                        token)
                    .ConfigureAwait(false);
                if (alive.Count < nodes.Count)
                {
                    if (alive.Count == 0 &&
                        !await NetworkHealth.HasDirectInternetAsync(token).ConfigureAwait(false))
                    {
                        return new NodeTestSummary(0, 0, 0,
                            "Нет сети: статусы серверов не изменены.");
                    }

                    var aliveIds = alive
                        .Select(node => node.Id)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var precheckDead = new List<ProxyNode>();
                    var missedWorking = new List<ProxyNode>();
                    foreach (var node in nodes.Where(node => !aliveIds.Contains(node.Id)))
                    {
                        // TCP-опрос — грубая проверка: мобильная сеть может не дать
                        // соединения просто так. Рабочему серверу это не засчитываем
                        // как провал, но и не выбрасываем его из партии — его судьбу
                        // решает проверка через прокси. Иначе не ответивший по TCP
                        // рабочий не проверялся вовсе, через 30 минут выпадал из
                        // счётчика и не попадал в отсев (исчезал бесследно).
                        if (node.Status == NodeStatus.Working)
                        {
                            node.TriedAtUtc = DateTime.UtcNow;
                            missedWorking.Add(node);
                            continue;
                        }

                        NodeHealth.RegisterFailure(node);
                        NodeNegativeCache.RecordTcpDead(node);
                        precheckDead.Add(node);
                        dropped++;
                    }

                    // Непроверенные, не ответившие по TCP, удаляем сразу: иначе они
                    // висят в кэше мёртвыми и раздувают «В списке» до перезагрузки.
                    NodeStore.DropDeadNodes(precheckDead, negativeCache: false);
                    NodeStore.SaveNodes();
                    var missedIds = missedWorking
                        .Select(node => node.Id)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    toTest = nodes
                        .Where(node => aliveIds.Contains(node.Id) || missedIds.Contains(node.Id))
                        .ToList();
                    if (toTest.Count == 0)
                    {
                        ReportActivity($"TCP-отсев: {dropped} серверов не отвечают", 10);
                        return new NodeTestSummary(dropped, 0, 0, null);
                    }

                    ReportActivity($"TCP-отсев: осталось {toTest.Count} из {nodes.Count}", 10);
                }
            }

            var request = new ProbeRequest
            {
                // На ТВ полный список доменов не проверяем: 18 запросов на узел — это минуты.
                FullDomains = fullDomains && !DeviceProfile.IsTelevision,
                DnsThroughProxy = dnsThroughProxy,
                OnlyService = onlyService,
                Nodes = toTest
                    .Select(node => new ProbeRequestNode
                    {
                        Id = node.Id,
                        RawLink = node.RawLink,
                        // История провалов и результат последней удачной проверки едут вместе
                        // с сервером: :probe работает в другом процессе и должен применять те же
                        // правила, что и ПК. Без флагов мягкий провал рабочего стирал бы его
                        // «подтверждённый доступ», и сервер выпадал бы из счётчиков.
                        Status = node.Status,
                        FailCount = node.FailCount,
                        DelayMs = node.DelayMs,
                        CheckedAtUtc = node.CheckedAtUtc,
                        YoutubeOk = node.YoutubeOk,
                        TelegramOk = node.TelegramOk,
                        UniversalOk = node.UniversalOk,
                        DiscordOk = node.DiscordOk,
                        YoutubeDelayMs = node.YoutubeDelayMs,
                        TelegramDelayMs = node.TelegramDelayMs,
                        DiscordDelayMs = node.DiscordDelayMs,
                        GooglevideoOk = node.GooglevideoOk,
                        GooglevideoDelayMs = node.GooglevideoDelayMs,
                        OpenDomains = node.OpenDomains,
                    })
                    .ToList(),
            };
            Directory.CreateDirectory(AppPaths.DataDirectory);
            AppLog.Write("probe",
                $"Партия: серверов {toTest.Count}, из них рабочих " +
                $"{toTest.Count(node => node.Status == NodeStatus.Working)}");

            // Кто был рабочим ДО партии: промежуточные результаты применяются в основной
            // процесс по ходу :probe, поэтому к итогу статус «новый рабочий» уже не отличить
            // от прежнего. Без снимка «новых N» в итоге ручной проверки занижалось.
            var workingBefore = toTest
                .Where(node => node.Status == NodeStatus.Working)
                .Select(node => node.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Прошлый :probe мог остаться жить после таймаута: сначала гасим его
            // и ждём выхода, и только потом чистим файлы. Обратный порядок (было)
            // оставлял окно, в котором старый процесс успевал дописать свой результат
            // уже после удаления — и новая партия получала чужой итог вместо своего.
            await StopPreviousProbeAsync(token).ConfigureAwait(false);

            await File.WriteAllTextAsync(
                ProbeProtocol.RequestPath,
                JsonSerializer.Serialize(request, ProbeProtocol.Json),
                new UTF8Encoding(false),
                token).ConfigureAwait(false);
            DeleteProbeFiles();

            // Готовые результаты :probe пишет по ходу партии: применяем каждый сразу,
            // чтобы счётчики в шапке менялись, а не стояли до конца проверки.
            // Перед каждым живым изменением сохраняем исходное состояние узла:
            // при отмене/таймауте/ошибке без итогового результата живой Apply
            // откатывается, иначе партия оставляла бы полуприменённые статусы.
            var liveApplied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var liveWriteStamp = DateTime.MinValue;
            var lastLiveCheck = DateTime.MinValue;

            var context = (Android.Content.Context?)TunnelService.Active
                          ?? Android.App.Application.Context;
            var intent = new Android.Content.Intent(context, typeof(ProbeService))
                .PutExtra(ProbeProtocol.ExtraRequest, ProbeProtocol.RequestPath);
            try
            {
                if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
                {
                    context.StartForegroundService(intent);
                }
                else
                {
                    context.StartService(intent);
                }
            }
            catch (Exception exception)
            {
                AppLog.Write("probe", "Не удалось запустить отдельный процесс проверки", exception);
                return new NodeTestSummary(0, 0, 0, "Не удалось запустить фоновую проверку");
            }

            // Ждём результат до 30 минут: большая стартовая партия с подтверждением
            // провалов идёт волнами и может занять больше 10 минут. Зависание по-прежнему
            // ловит проверка «нет хода проверки 100 с» ниже; сервис не блокирует UI.
            // Параллельно читаем файл хода проверки: пользователь видит, что процесс идёт.
            ProbeResultFile? result = null;
            var started = DateTime.UtcNow;
            var lastProgressAt = DateTime.MinValue;
            var progressStamp = DateTime.MinValue;
            ProbeProgressFile? lastProgress = null;
            for (var attempt = 0; attempt < 3600; attempt++)
            {
                if (token.IsCancellationRequested)
                {
                    // Отмена вызывающим (не «Остановить поиск»): не оставляем :probe
                    // доигрывать партию в одиночку — иначе его результаты потеряются
                    // или будут убиты следующей партией, а статус соврёт «остановлен».
                    // При «Остановить поиск» (_paused) процесс уже гасит ProbeClient.Cancel.
                    if (!_paused)
                    {
                        RequestStopProbe();
                    }

                    RestoreLiveBackups(liveBackups);
                    return new NodeTestSummary(0, 0, 0, StoppedError);
                }

                if (File.Exists(ProbeProtocol.ResultPath))
                {
                    try
                    {
                        result = JsonSerializer.Deserialize<ProbeResultFile>(
                            await File.ReadAllTextAsync(ProbeProtocol.ResultPath, token)
                                .ConfigureAwait(false),
                            ProbeProtocol.Json);
                        break;
                    }
                    catch (JsonException)
                    {
                        // Файл ещё дописывается — пробуем снова.
                    }
                }

                var state = TryReadProgress(ref progressStamp);
                if (state is not null)
                {
                    if (lastProgress is null ||
                        lastProgress.Tested != state.Tested ||
                        lastProgress.Working != state.Working ||
                        lastProgress.NewWorking != state.NewWorking ||
                        !string.Equals(lastProgress.Stage, state.Stage, StringComparison.Ordinal))
                    {
                        // «Прогресс» — это изменение счётчиков, а не сам файл: зависший
                        // :probe оставляет его на диске, и раньше ожидание длилось все 10 минут.
                        lastProgressAt = DateTime.UtcNow;
                        lastProgress = state;
                        var line = state.Stage.StartsWith("Подтверждаю", StringComparison.Ordinal)
                            ? "Уточняю результаты проверки…"
                            : state.Total > 0
                                ? $"Проверяю серверы: {state.Tested} из {state.Total}" +
                                  (state.Working > 0 ? $" · ответили {state.Working}" : string.Empty)
                                : "Проверяю серверы…";
                        progress?.Report(new ProbeProgress(
                            state.Stage, state.Tested, state.Total, state.Working, state.NewWorking));
                        // Фоновая проверка идёт без подписчика прогресса — строку для шапки
                        // пишем здесь, иначе снаружи не видно, что серверы проверяются.
                        ReportActivity(line);
                    }
                }
                else if (progressStamp == DateTime.MinValue &&
                         DateTime.UtcNow - started > TimeSpan.FromSeconds(20))
                {
                    // Файл хода так и не появился: служба не запустилась. Проверяем именно
                    // «не было ни одного чтения», а не «файл не менялся»: с троттлингом
                    // неизменённый файл — норма, а не признак зависания.
                    return new NodeTestSummary(0, 0, 0,
                        "Отдельный процесс проверки не запустился — нажмите «Проверить» ещё раз");
                }

                // Промежуточные результаты :probe: применяем те, что ещё не применяли,
                // и счётчики в шапке обновляются по ходу проверки. Файл читаем только
                // когда он изменился, не чаще раза в секунду: лишний разбор JSON
                // и запись в снимок на каждой итерации только грузили GC.
                if (DateTime.UtcNow - lastLiveCheck >= TimeSpan.FromMilliseconds(900))
                {
                    lastLiveCheck = DateTime.UtcNow;
                    ApplyLiveResults(liveApplied, liveBackups, ref liveWriteStamp);
                }

                if (lastProgress is not null &&
                    DateTime.UtcNow - lastProgressAt > TimeSpan.FromSeconds(100))
                {
                    RestoreLiveBackups(liveBackups);
                    MarkTried(nodes);
                    ReportActivity("Проверка не отвечает: процесс проверки остановлен", 15);
                    return new NodeTestSummary(0, 0, 0,
                        "Проверка не отвечает: процесс проверки остановлен");
                }

                await Task.Delay(500, token).ConfigureAwait(false);
            }

            if (result is null)
            {
                RestoreLiveBackups(liveBackups);
                MarkTried(nodes);
                ReportActivity("Фоновая проверка не ответила", 15);
                return new NodeTestSummary(0, 0, 0, "Фоновая проверка не ответила");
            }

            if (result.Error is not null)
            {
                // При отмене/ошибке :probe мог не прислать итоговые состояния части
                // серверов: откатываем всё, что успели применить по live-файлу.
                RestoreLiveBackups(liveBackups);
            }

            if (result.Error is not null && result.Nodes.Count == 0)
            {
                MarkTried(nodes);
                ReportActivity(result.Error, 15);
                return new NodeTestSummary(0, 0, 0, result.Error);
            }

            var summary = Apply(result, workingBefore);
            var total = dropped > 0
                ? summary with { Tested = summary.Tested + dropped }
                : summary;
            ReportActivity(total.Error is null
                ? $"Проверено {total.Tested}: рабочих {total.Working}"
                : total.Error, 20);
            if (total.Error is not null)
            {
                // Ошибки вроде «Нет сети: статусы серверов не изменены.» должны оставаться
                // и в журнале, а не только в шапке на 20 секунд.
                AppLog.Write("probe", total.Error);
            }

            return total;
        }
        catch (OperationCanceledException)
        {
            if (!_paused)
            {
                RequestStopProbe();
            }

            RestoreLiveBackups(liveBackups);
            ReportActivity(StoppedError, 15);
            return new NodeTestSummary(0, 0, 0, StoppedError);
        }
        catch (Exception exception)
        {
            RestoreLiveBackups(liveBackups);
            MarkTried(nodes);
            AppLog.Write("probe", "Ошибка фоновой проверки", exception);
            ReportActivity("Ошибка проверки: " + exception.Message, 15);
            return new NodeTestSummary(0, 0, 0, "Ошибка проверки: " + exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_current, linked))
            {
                _current = null;
            }

            Gate.Release();
        }
    }

    /// <summary>
    /// Читает файл хода проверки, только когда он изменился. Неполный JSON — норма:
    /// процесс пишет его прямо сейчас. Разбор по времени изменения вместо чтения
    /// в каждом такте экономит постоянный разбор JSON на телефоне.
    /// </summary>
    private static ProbeProgressFile? TryReadProgress(ref DateTime lastWriteUtc)
    {
        try
        {
            var info = new FileInfo(ProbeProtocol.ProgressPath);
            if (!info.Exists || info.LastWriteTimeUtc <= lastWriteUtc)
            {
                return null;
            }

            lastWriteUtc = info.LastWriteTimeUtc;
            return JsonSerializer.Deserialize<ProbeProgressFile>(
                File.ReadAllText(info.FullName), ProbeProtocol.Json);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Применяет промежуточные результаты :probe к NodeStore сразу, как они появились.
    /// Так счётчики в шапке меняются по ходу партии, а не только после её конца.
    /// Файл читается только после изменения; счётчики источников и удаление мёртвых
    /// остаются итоговому <see cref="Apply"/>, чтобы не брать замок на каждом шаге
    /// и не грузить главный процесс лишним разбором JSON.
    /// </summary>
    private sealed class NodeBackup
    {
        public NodeStatus Status { get; init; }
        public int? DelayMs { get; init; }
        public DateTime? CheckedAtUtc { get; init; }
        public DateTime? TriedAtUtc { get; init; }
        public bool? YoutubeOk { get; init; }
        public bool? TelegramOk { get; init; }
        public bool? UniversalOk { get; init; }
        public bool? DiscordOk { get; init; }
        public int? YoutubeDelayMs { get; init; }
        public int? TelegramDelayMs { get; init; }
        public int? DiscordDelayMs { get; init; }
        public bool? GooglevideoOk { get; init; }
        public int? GooglevideoDelayMs { get; init; }
        public int OpenDomains { get; init; }
        public int FailCount { get; init; }
    }

    private static NodeBackup CaptureBackup(ProxyNode node) => new()
    {
        Status = node.Status,
        DelayMs = node.DelayMs,
        CheckedAtUtc = node.CheckedAtUtc,
        TriedAtUtc = node.TriedAtUtc,
        YoutubeOk = node.YoutubeOk,
        TelegramOk = node.TelegramOk,
        UniversalOk = node.UniversalOk,
        DiscordOk = node.DiscordOk,
        YoutubeDelayMs = node.YoutubeDelayMs,
        TelegramDelayMs = node.TelegramDelayMs,
        DiscordDelayMs = node.DiscordDelayMs,
        GooglevideoOk = node.GooglevideoOk,
        GooglevideoDelayMs = node.GooglevideoDelayMs,
        OpenDomains = node.OpenDomains,
        FailCount = node.FailCount,
    };

    private static void RestoreLiveBackups(Dictionary<string, NodeBackup> backups)
    {
        if (backups.Count == 0)
        {
            return;
        }

        var current = NodeStore.IndexById();
        foreach (var (id, backup) in backups)
        {
            if (!current.TryGetValue(id, out var node))
            {
                continue;
            }

            node.Status = backup.Status;
            node.DelayMs = backup.DelayMs;
            node.CheckedAtUtc = backup.CheckedAtUtc;
            node.TriedAtUtc = backup.TriedAtUtc;
            node.YoutubeOk = backup.YoutubeOk;
            node.TelegramOk = backup.TelegramOk;
            node.UniversalOk = backup.UniversalOk;
            node.DiscordOk = backup.DiscordOk;
            node.YoutubeDelayMs = backup.YoutubeDelayMs;
            node.TelegramDelayMs = backup.TelegramDelayMs;
            node.DiscordDelayMs = backup.DiscordDelayMs;
            node.GooglevideoOk = backup.GooglevideoOk;
            node.GooglevideoDelayMs = backup.GooglevideoDelayMs;
            node.OpenDomains = backup.OpenDomains;
            node.FailCount = backup.FailCount;
        }
    }

    private static void ApplyLiveResults(
        HashSet<string> applied,
        Dictionary<string, NodeBackup> backups,
        ref DateTime lastWriteUtc)
    {
        ProbeResultFile? live;
        try
        {
            var info = new FileInfo(ProbeProtocol.LivePath);
            if (!info.Exists || info.LastWriteTimeUtc <= lastWriteUtc)
            {
                return;
            }

            lastWriteUtc = info.LastWriteTimeUtc;
            live = JsonSerializer.Deserialize<ProbeResultFile>(
                File.ReadAllText(info.FullName), ProbeProtocol.Json);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return;
        }

        if (live is null)
        {
            return;
        }

        // Узел ищем в актуальном снимке по Id, а не в объектах, которые ушли
        // в :probe: за время партии NodeStore.Merge мог пересобрать список
        // (обновление источников), и запись в старый объект терялась бы.
        var current = NodeStore.IndexById();
        var changed = false;
        foreach (var item in live.Nodes)
        {
            if (!applied.Add(item.Id) || !current.TryGetValue(item.Id, out var node))
            {
                continue;
            }

            if (!backups.ContainsKey(item.Id))
            {
                backups[item.Id] = CaptureBackup(node);
            }

            // Через выбранный сервер прямо сейчас идёт трафик: не даём промежуточному
            // результату скрытого ядра стереть уже подтверждённые службы (см. Apply).
            var liveTunnel = IsLiveTunnelNode(node);
            var keepYoutube = liveTunnel && node.YoutubeOk == true;
            var keepYoutubeDelay = node.YoutubeDelayMs;
            var keepTelegram = liveTunnel && node.TelegramOk == true;
            var keepTelegramDelay = node.TelegramDelayMs;
            var keepUniversal = liveTunnel && node.UniversalOk == true;
            var keepDiscord = liveTunnel && node.DiscordOk == true;
            var keepDiscordDelay = node.DiscordDelayMs;
            if (node.DiscordOk == true && item.DiscordOk != true)
            {
                AppLog.Write("probe",
                    $"«{node.Name}»: :probe не подтвердил Discord (live={liveTunnel}, state={TunnelService.State}, " +
                    $"core={CoreRuntime.IsRunning}, selected={NodeStore.Selected?.Id}, node={node.Id}) — " +
                    (liveTunnel ? "оставляю подтверждённый" : "сбрасываю"));
            }

            node.Status = item.Status;
            node.DelayMs = item.DelayMs;
            node.CheckedAtUtc = item.CheckedAtUtc;
            node.TriedAtUtc = item.TriedAtUtc;
            node.YoutubeOk = item.YoutubeOk;
            node.TelegramOk = item.TelegramOk;
            node.UniversalOk = item.UniversalOk;
            node.DiscordOk = item.DiscordOk;
            node.YoutubeDelayMs = keepYoutube
                ? keepYoutubeDelay ?? item.YoutubeDelayMs
                : item.YoutubeDelayMs;
            node.TelegramDelayMs = keepTelegram
                ? keepTelegramDelay ?? item.TelegramDelayMs
                : item.TelegramDelayMs;
            node.DiscordDelayMs = keepDiscord
                ? keepDiscordDelay ?? item.DiscordDelayMs
                : item.DiscordDelayMs;
            if (keepYoutube)
            {
                node.YoutubeOk = true;
            }

            if (keepTelegram)
            {
                node.TelegramOk = true;
            }

            if (keepUniversal)
            {
                node.UniversalOk = true;
            }

            if (keepDiscord)
            {
                node.DiscordOk = true;
            }

            node.GooglevideoOk = item.GooglevideoOk;
            node.GooglevideoDelayMs = item.GooglevideoDelayMs;
            node.OpenDomains = item.OpenDomains;
            node.FailCount = item.FailCount;
            changed = true;
        }

        if (changed)
        {
            NodeStore.InvalidateCountsNow();
        }
    }

    /// <summary>
    /// Отмечает попытку, не меняя статус. Если :probe завис и не вернул результат,
    /// следующая партия не должна снова брать те же серверы.
    /// </summary>
    private static void MarkTried(IReadOnlyList<ProxyNode> nodes)
    {
        if (nodes.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var current = NodeStore.IndexById();
        foreach (var node in nodes)
        {
            node.TriedAtUtc = now;
            // Снимок мог быть пересобран обновлением источников: отметка нужна
            // актуальному объекту, иначе следующая партия возьмёт те же серверы.
            if (current.TryGetValue(node.Id, out var live) && !ReferenceEquals(live, node))
            {
                live.TriedAtUtc = now;
            }
        }

        NodeStore.SaveNodes();
    }

    /// <summary>
    /// Через этот сервер прямо сейчас идёт трафик туннеля. Скрытая проверка идёт
    /// отдельным ядром через Clash API и может не подтвердить службу, которая реально
    /// работает через выбранный исходящий (например, Discord открывается в приложении,
    /// а одиночный запрос Clash API не проходит). Её результату нельзя стирать уже
    /// подтверждённые флаги служб выбранного сервера: иначе карточка «СЕРВЕР ОТКРЫВАЕТ»
    /// теряет значок Discord у работающего сервера.
    /// </summary>
    private static bool IsLiveTunnelNode(ProxyNode node) =>
        !TunnelService.IsBypassMode &&
        !TunnelService.IsTestTunnel &&
        NodeStore.Selected?.Id is { } selectedId &&
        selectedId.Equals(node.Id, StringComparison.OrdinalIgnoreCase) &&
        (TunnelService.State == TunnelState.Running || CoreRuntime.IsRunning);

    /// <summary>Переносит результаты из :probe в NodeStore и сохраняет кэш.</summary>
    private static NodeTestSummary Apply(ProbeResultFile result, IReadOnlySet<string>? workingBefore = null)
    {
        // Актуальный снимок по Id: за время партии список мог быть пересобран
        // (Merge/Trim), и результаты обязаны попасть в текущие объекты.
        var byId = NodeStore.IndexById();
        var working = 0;
        var universal = 0;
        var youtube = 0;
        var telegram = 0;
        var discord = 0;
        var bestDomains = 0;
        var failedWorking = 0;
        var newWorking = 0;
        var rejectedResults = new List<ProbeResultNode>();
        List<RejectedNode>? rejectedItems = null;

        List<RejectedNode>? hiddenItems = null;
        var hiddenChanged = false;

        // Результат скрытого сервера (не прошедшего первую проверку, в основном списке
        // его нет): успех возвращает в рабочие, провал оставляет в скрытом списке.
        void ApplyHidden(ProbeResultNode item)
        {
            hiddenItems ??= HiddenNodeStore.Load();
            var hidden = hiddenItems.FirstOrDefault(candidate =>
                candidate.Node.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase));
            if (hidden is null)
            {
                return;
            }

            var node = hidden.Node;
            node.Status = item.Status;
            node.DelayMs = item.DelayMs;
            node.CheckedAtUtc = item.CheckedAtUtc;
            node.TriedAtUtc = item.TriedAtUtc ?? DateTime.UtcNow;
            node.YoutubeOk = item.YoutubeOk;
            node.TelegramOk = item.TelegramOk;
            node.UniversalOk = item.UniversalOk;
            node.DiscordOk = item.DiscordOk;
            node.YoutubeDelayMs = item.YoutubeDelayMs;
            node.TelegramDelayMs = item.TelegramDelayMs;
            node.DiscordDelayMs = item.DiscordDelayMs;
            node.GooglevideoOk = item.GooglevideoOk;
            node.GooglevideoDelayMs = item.GooglevideoDelayMs;
            node.OpenDomains = item.OpenDomains;
            node.FailCount = item.FailCount;
            hiddenChanged = true;

            if (item.Status == NodeStatus.Working)
            {
                node.FailCount = 0;
                node.LastSeenUtc = DateTime.UtcNow;
                hiddenItems.Remove(hidden);
                HiddenNodeStore.Save(hiddenItems);
                hiddenChanged = false;
                NodeStore.RestoreHidden(new[] { node });
                AppLog.Write("probe", $"Из скрытых возвращён в рабочие: {node.Name}");
            }
            else
            {
                hidden.Node = node;
                hidden.NodeData = RejectedNode.ToCached(node);
                hidden.Reason = "скрытая перепроверка: не открылся";
            }
        }

        // Результат сервера, которого нет в основном списке: одиночная проверка отсева
        // через :probe. Успех возвращает в рабочие, провал оставляет в отсеве.
        bool ApplyRejected(ProbeResultNode item)
        {
            rejectedItems ??= RejectedNodeStore.Load();
            var rejected = rejectedItems.FirstOrDefault(candidate =>
                candidate.Node.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase));
            if (rejected is null)
            {
                return false;
            }

            var node = rejected.Node;
            node.Status = item.Status;
            node.DelayMs = item.DelayMs;
            node.CheckedAtUtc = item.CheckedAtUtc;
            node.TriedAtUtc = item.TriedAtUtc ?? DateTime.UtcNow;
            node.YoutubeOk = item.YoutubeOk;
            node.TelegramOk = item.TelegramOk;
            node.UniversalOk = item.UniversalOk;
            node.DiscordOk = item.DiscordOk;
            node.YoutubeDelayMs = item.YoutubeDelayMs;
            node.TelegramDelayMs = item.TelegramDelayMs;
            node.DiscordDelayMs = item.DiscordDelayMs;
            node.GooglevideoOk = item.GooglevideoOk;
            node.GooglevideoDelayMs = item.GooglevideoDelayMs;
            node.OpenDomains = item.OpenDomains;
            node.FailCount = item.FailCount;

            if (item.Status == NodeStatus.Working)
            {
                node.FailCount = 0;
                node.LastSeenUtc = DateTime.UtcNow;
                NodeStore.RestoreRejected(new[] { node });
                rejectedItems.Remove(rejected);
                AppLog.Write("probe", $"Из отсева возвращён в рабочие: {node.Name}");
            }
            else
            {
                rejected.Node = node;
                rejected.NodeData = RejectedNode.ToCached(node);
                rejected.Reason = "не открылся при проверке отсева";
                RejectedNodeStore.Save(rejectedItems);
                // RecheckRejectedAsync сразу после RunAsync удалит запись из отсева
                // (ручная перепроверка неработающих не оставляет).
                AppLog.Write("probe", $"Отсев: «{node.Name}» не открылся");
            }

            return true;
        }

        foreach (var item in result.Nodes)
        {
            if (!byId.TryGetValue(item.Id, out var node))
            {
                rejectedResults.Add(item);
                continue;
            }

            // Статус «до партии» — из снимка, сделанного до запуска :probe: к этому моменту
            // промежуточные результаты уже могли переписать node.Status (например, новый
            // рабочий уже стал Working), и «новых N» исказилось бы.
            var wasWorking = workingBefore is not null
                ? workingBefore.Contains(node.Id)
                : node.Status == NodeStatus.Working;
            var failuresBefore = node.FailCount;
            // Подтверждённые службы выбранного сервера, через который идёт трафик,
            // скрытая проверка не стирает (см. IsLiveTunnelNode): ложный Discord
            // через Clash API не должен убирать DS с карточки работающего сервера.
            var liveTunnel = IsLiveTunnelNode(node);
            var keepYoutube = liveTunnel && node.YoutubeOk == true;
            var keepYoutubeDelay = node.YoutubeDelayMs;
            var keepTelegram = liveTunnel && node.TelegramOk == true;
            var keepTelegramDelay = node.TelegramDelayMs;
            var keepUniversal = liveTunnel && node.UniversalOk == true;
            var keepDiscord = liveTunnel && node.DiscordOk == true;
            var keepDiscordDelay = node.DiscordDelayMs;
            if (node.DiscordOk == true && item.DiscordOk != true)
            {
                AppLog.Write("probe",
                    $"«{node.Name}»: :probe не подтвердил Discord (live={liveTunnel}, state={TunnelService.State}, " +
                    $"core={CoreRuntime.IsRunning}, selected={NodeStore.Selected?.Id}, node={node.Id}) — " +
                    (liveTunnel ? "оставляю подтверждённый" : "сбрасываю"));
            }

            node.Status = item.Status;
            node.DelayMs = item.DelayMs;
            node.CheckedAtUtc = item.CheckedAtUtc;
            node.TriedAtUtc = item.TriedAtUtc;
            node.YoutubeOk = item.YoutubeOk;
            node.TelegramOk = item.TelegramOk;
            node.UniversalOk = item.UniversalOk;
            node.DiscordOk = item.DiscordOk;
            node.YoutubeDelayMs = keepYoutube
                ? keepYoutubeDelay ?? item.YoutubeDelayMs
                : item.YoutubeDelayMs;
            node.TelegramDelayMs = keepTelegram
                ? keepTelegramDelay ?? item.TelegramDelayMs
                : item.TelegramDelayMs;
            node.DiscordDelayMs = keepDiscord
                ? keepDiscordDelay ?? item.DiscordDelayMs
                : item.DiscordDelayMs;
            if (keepYoutube)
            {
                node.YoutubeOk = true;
            }

            if (keepTelegram)
            {
                node.TelegramOk = true;
            }

            if (keepUniversal)
            {
                node.UniversalOk = true;
            }

            if (keepDiscord)
            {
                node.DiscordOk = true;
            }

            node.GooglevideoOk = item.GooglevideoOk;
            node.GooglevideoDelayMs = item.GooglevideoDelayMs;
            node.OpenDomains = item.OpenDomains;
            node.FailCount = item.FailCount;

            // Через этот сервер прямо сейчас идёт трафик: провал скрытой проверки
            // (занятость, лимит соединений, разовый сбой) не повод убирать его.
            // Реальную смерть заметит health-check и переключит на запасной.
            if (node.Status == NodeStatus.Dead && liveTunnel)
            {
                node.Status = NodeStatus.Working;
                node.FailCount = 0;
                node.TriedAtUtc = DateTime.UtcNow;
                AppLog.Write("probe",
                    $"«{node.Name}»: проверка не открыла адрес, но трафик идёт через него — оставляю");
            }

            // Итоговые счётчики — как в NodeTester.TestBatchAsync: «рабочих» в сводке
            // партии — это открывшиеся и восстановившиеся после провала партии серверы
            // (FailCount сброшен в 0). Рабочий сервер с подтверждённым провалом остаётся
            // Working до 5-го провала, но в «рабочих» сводки не считается: иначе
            // «рабочих 8 из 10, удалено 2, с провалом 5» противоречило само себе.
            if (node.Status == NodeStatus.Working && node.FailCount <= NodeHealth.GraceFailures)
            {
                working++;
                if (!wasWorking)
                {
                    newWorking++;
                }

                if (node.UniversalOk == true)
                {
                    universal++;
                }

                if (node.YoutubeOk == true)
                {
                    youtube++;
                }

                if (node.TelegramOk == true)
                {
                    telegram++;
                }

                if (node.DiscordOk == true)
                {
                    discord++;
                }

                bestDomains = Math.Max(bestDomains, node.OpenDomains);
            }
            else if (wasWorking && node.Status == NodeStatus.Working && node.FailCount > failuresBefore)
            {
                // Провал подтверждён в этой партии, но сервер ещё не дошёл до отсева:
                // считаем по выросшему счётчику, а не по статусу. Удалённые (Dead)
                // в отсев сюда не попадают — они уже в «удалено».
                failedWorking++;
            }
        }

        foreach (var item in rejectedResults)
        {
            if (!ApplyRejected(item))
            {
                ApplyHidden(item);
            }
        }

        if (hiddenChanged && hiddenItems is not null)
        {
            HiddenNodeStore.Save(hiddenItems);
        }

        // Кэш сводок мог быть посчитан до применения результатов: сбрасываем,
        // чтобы счётчик в шапке и итоговые числа совпадали сразу.
        NodeStore.InvalidateCountsNow();
        var removed = NodeStore.DropDeadNodes(result.Nodes
            .Select(item => byId.TryGetValue(item.Id, out var node) ? node : null)
            .Where(node => node is not null)
            .Select(node => node!)
            .ToList());

        // Сервер мог вернуться из источника и снова стать рабочим: не держим его
        // одновременно в рабочем списке и в отсеве.
        RejectedNodeStore.Remove(result.Nodes
            .Where(item => item.Status == NodeStatus.Working)
            .Select(item => item.Id)
            .ToList());

        NodeStore.SaveNodes();
        // При работающем туннеле выбор сервера принадлежит службе: она переключает
        // selector и следит за живостью. Фоновая проверка не должна менять выбор,
        // а подключённый сервер остаётся, пока работает: никакого автовозврата
        // на «выбранный сервис»/«лучший» после проверок. Переключение — только при
        // сбое health-check (3 провала подряд) или вручную кнопкой «Дальше».
        var best = TunnelService.State == TunnelState.Running
            ? NodeStore.Selected
            : NodeStore.SelectBestWorking();
        AppLog.Write("probe",
            $"Результаты :probe: рабочих {working} из {result.Nodes.Count}, удалено {removed}, " +
            $"рабочих с провалом (остаются до {NodeLimits.RemoveAfterFailures}-го): {failedWorking}" +
            (best is null ? ", рабочих нет" : ", выбран " + best.Name));

        return new NodeTestSummary(result.Nodes.Count, working, removed, result.Error,
            universal, youtube, telegram, discord, bestDomains, newWorking);
    }
}
