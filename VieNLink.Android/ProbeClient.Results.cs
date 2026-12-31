using System.Text;
using System.Text.Json;

namespace VieNLink.Mobile;

internal static partial class ProbeClient
{
    /// <summary>
    /// Guard для <see cref="ApplyPendingResults"/>: его запускают два места при старте
    /// (планировщик и Maintenance), и без флага одни и те же результаты применялись бы
    /// дважды — два SaveNodes и два выбора сервера на одних данных.
    /// </summary>
    private static int _applyingPending;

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
        // Защита для результатов, применяемых не из RunAsync (например, файл прошлого
        // запуска): партия из >=20 серверов с нулём успешных — сбой сети/ядра, такой
        // результат нельзя применять (иначе удаляются непроверенные и обнуляются рабочие).
        if (result.Error is null && result.Nodes.Count >= 20 &&
            result.Nodes.Count(item => item.Status == NodeStatus.Working) == 0)
        {
            AppLog.Write("probe",
                $"Партия не применена: 0 рабочих из {result.Nodes.Count} — возможен сбой сети");
            return new NodeTestSummary(result.Nodes.Count, 0, 0,
                "Проверка не применена: ни один сервер не открылся — возможен сбой сети");
        }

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
