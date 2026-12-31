using System.Text;
using System.Text.Json;

namespace VieNLink.Mobile;

internal static partial class ProbeClient
{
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

        // TUN-обход проверке не мешает: приложение (и процесс :probe) исключено из
        // VpnService через AddDisallowedApplication, поэтому пробное ядро ходит
        // напрямую, как при выключенном VPN, и обход не останавливается.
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
                    if (alive.Count == 0)
                    {
                        if (!await NetworkHealth.HasDirectInternetAsync(token).ConfigureAwait(false))
                        {
                            return new NodeTestSummary(0, 0, 0,
                                "Нет сети: статусы серверов не изменены.");
                        }

                        // Интернет есть, но TCP-опрос не ответил ни на один сервер: это
                        // сбой опроса/сети, а не гибель всей партии. Статусы не меняем.
                        AppLog.Write("probe",
                            $"TCP-предпроверка: ни один из {nodes.Count} серверов не ответил — статусы не изменены");
                        return new NodeTestSummary(0, 0, 0,
                            "TCP-предпроверка: ни один сервер не ответил — статусы не изменены");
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

            // Массовый провал: ни один сервер из большой партии не открылся — это сбой
            // сети/проверки, а не смерть всех серверов. Откатываем live-результаты и
            // не применяем провалы (иначе удаляются непроверенные и обнуляются рабочие).
            if (result.Error is null && result.Nodes.Count >= 20 &&
                result.Nodes.Count(item => item.Status == NodeStatus.Working) == 0)
            {
                RestoreLiveBackups(liveBackups);
                MarkTried(nodes);
                const string massFailure =
                    "Проверка не применена: ни один сервер из партии не открылся — возможен сбой сети";
                AppLog.Write("probe", $"{massFailure} (серверов {result.Nodes.Count})");
                ReportActivity(massFailure, 15);
                return new NodeTestSummary(0, 0, 0, massFailure);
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
}
