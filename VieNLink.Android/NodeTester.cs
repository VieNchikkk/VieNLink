namespace VieNLink.Mobile;

/// <summary>Итог проверки серверов для интерфейса.</summary>
internal sealed record NodeTestSummary(
    int Tested,
    int Working,
    int Removed,
    string? Error,
    int Universal = 0,
    int Youtube = 0,
    int Telegram = 0,
    int Discord = 0,
    int BestDomains = 0,
    int NewWorking = 0);

/// <summary>
/// Проверка задержки серверов через Clash API внутри libbox (127.0.0.1:20801).
/// Если туннель уже поднят — опрашиваются только серверы его конфига, ядро не перезапускается.
/// Если нет — поднимается временный конфиг без TUN, и после проверки ядро останавливается.
/// </summary>
internal static class NodeTester
{
    /// <summary>
    /// За один прогон проверяем не весь список: мобильный канал слабее, а каждый запрос
    /// идёт через сервер и тратит его трафик. 200 — крупнее партия, значит меньше
    /// холодных запусков процесса :probe и меньше нагрузки на телефон. На ТВ партия та же
    /// (200, ручная проверка 5 × 200 = 1000 — весь лимит списка), но одновременных
    /// проверок чуть меньше (12 вместо 16) из-за слабого CPU.
    /// </summary>
    public static int MaxBatch => 200;

    public static int Concurrency => DeviceProfile.IsTelevision ? 12 : 16;
    public const int TimeoutMs = 3000;

    /// <summary>
    /// Рабочему серверу даём больше времени: он уже доказал, что умеет открывать
    /// адреса, а мобильная сеть под нагрузкой отвечает медленнее. Слишком короткий
    /// таймаут на слабом канале — частая причина ложного провала.
    /// </summary>
    public const int WorkingTimeoutMs = 4500;

    /// <summary>
    /// Сколько ждём прямой выход через пробное ядро (outbound <c>direct</c>), когда
    /// надо отличить сбой проверки от настоящей смерти серверов.
    /// </summary>
    private const int ProbeCoreTimeoutMs = 6000;

    /// <summary>
    /// Проверочные адреса по сервисам. Универсальный (Cloudflare) — приоритетный:
    /// именно его задержка показывается и учитывается при выборе лучшего сервера.
    /// YouTube и Telegram отмечены отдельно, Discord нужен, чтобы не браковать сервер
    /// из-за блокировки одного домена. Несколько адресов на сервис — чтобы блокировка
    /// одного домена не прятала рабочий сервер.
    /// </summary>
    private static readonly (string Service, string Url)[] ProbeUrls = BuildProbeUrls();

    /// <summary>
    /// На телевизоре проверяем только универсальный доступ и YouTube: Telegram и Discord
    /// там не нужны, а каждый лишний адрес — это ещё один запрос через сервер.
    /// </summary>
    private static (string Service, string Url)[] BuildProbeUrls()
    {
        if (DeviceProfile.IsTelevision)
        {
            // Телевизор: только YouTube и Zona. У Zona нет одного «главного» адреса —
            // приложение ходит в mzona.net / zona.pub / zonasearch.com; проверяем два,
            // которые отвечают 200. Внутреннее имя службы «Cloudflare» означает
            // универсальный доступ: его задержка показывается и по ней выбирается лучший.
            return
            [
                ("Cloudflare", "https://az1.zona.pub/"),
                ("Cloudflare", "https://sync.zonasearch.com/"),
                ("YouTube", "https://www.youtube.com/"),
                ("YouTube", "https://redirector.googlevideo.com/generate_204"),
            ];
        }

        var urls = new List<(string Service, string Url)>
        {
            ("Cloudflare", "https://cp.cloudflare.com/generate_204"),
            ("YouTube", "https://www.youtube.com/"),
            ("YouTube", "https://redirector.googlevideo.com/generate_204"),
            ("Telegram", "https://t.me/"),
            ("Telegram", "https://web.telegram.org/"),
            // API-шлюз Discord: 200 и короткий JSON; страница discord.com/ тяжёлая
            // и у части серверов через URLTest ложно не проходит.
            ("Discord", "https://discord.com/api/v9/gateway"),
        };
        return urls.ToArray();
    }

    /// <summary>
    /// Полный список заблокированных доменов (тот же, что у zapret/десинка).
    /// Прогоняется только для серверов, которые прошли базовую проверку: у мёртвых серверов
    /// это была бы пустая трата времени и трафика.
    /// </summary>
    private static readonly (string Service, string Url)[] FullProbes = BuildFullProbes();

    private static (string Service, string Url)[] BuildFullProbes() =>
        TlsHello.VerificationDomains
            .Select(domain => (domain,
                domain == "googlevideo.com"
                    ? "https://redirector.googlevideo.com/generate_204"
                    : "https://" + domain + "/"))
            .ToArray();

    /// <summary>Результат одного раунда подтверждения: задержки всех проверенных адресов.
    /// Раньше возвращался только первый открывшийся сервис, и подтверждение другим
    /// сервисом оставляло прежний флажок неработающего сервиса (например, YouTube
    /// считался открытым после подтверждения через Telegram) — кнопка сервиса
    /// подключала сервер, где сервис не работает.</summary>
    private readonly record struct ConfirmResult(
        int? UniversalDelay, int? YoutubeDelay, int? TelegramDelay, int? DiscordDelay)
    {
        public bool Any => UniversalDelay is not null || YoutubeDelay is not null ||
                           TelegramDelay is not null || DiscordDelay is not null;

        public int? PrimaryDelay =>
            YoutubeDelay ?? UniversalDelay ?? TelegramDelay ?? DiscordDelay;

        public string ServiceName =>
            UniversalDelay is not null ? "Cloudflare" :
            YoutubeDelay is not null ? "YouTube" :
            TelegramDelay is not null ? "Telegram" :
            DiscordDelay is not null ? "Discord" : "—";
    }

    private static int _running;

    public static bool IsRunning => Volatile.Read(ref _running) == 1;

    public static Task<NodeTestSummary> TestAsync(
        IProgress<string>? progress,
        Action<ProxyNode>? onTested,
        CancellationToken cancellationToken) =>
        TestAsync(null, progress, onTested, cancellationToken);

    /// <summary>Проверка произвольного набора (например, серверов из отсева).</summary>
    public static Task<NodeTestSummary> TestNodesAsync(
        IReadOnlyList<ProxyNode> nodes,
        IProgress<string>? progress,
        CancellationToken cancellationToken) =>
        TestAsync(nodes, progress, null, cancellationToken);

    private static async Task<NodeTestSummary> TestAsync(
        IReadOnlyList<ProxyNode>? explicitNodes,
        IProgress<string>? progress,
        Action<ProxyNode>? onTested,
        CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return new NodeTestSummary(0, 0, 0, "Проверка уже идёт");
        }

        var startedTestCore = false;
        ClashApiClient? api = null;
        try
        {
            NodeStore.EnsureLoaded();

            List<ProxyNode> candidates;
            if (explicitNodes is not null)
            {
                if (TunnelService.State == TunnelState.Running || CoreRuntime.IsRunning)
                {
                    return new NodeTestSummary(0, 0, 0,
                        "Остановите VPN перед перепроверкой отсева");
                }

                candidates = explicitNodes
                    .Where(node => !string.IsNullOrWhiteSpace(node.Tag))
                    .Take(MaxBatch)
                    .ToList();
                if (candidates.Count == 0)
                {
                    return new NodeTestSummary(0, 0, 0, "В отсеве нет серверов для проверки");
                }

                progress?.Report($"Перепроверяю отсев: {candidates.Count} серверов");
            }
            else
            {
                var ordered = NodeStore.OrderForConfig(NodeStore.Snapshot());
                if (ordered.Count == 0)
                {
                    return new NodeTestSummary(0, 0, 0, "Список серверов пуст: обновите источники");
                }

                if (TunnelService.State == TunnelState.Running && CoreRuntime.IsRunning)
                {
                    // Работающий туннель не трогаем: проверяем только то, что уже загружено в ядро.
                    var loaded = CoreRuntime.LoadedTags;
                    candidates = ordered.Where(node => loaded.Contains(node.Tag)).Take(MaxBatch).ToList();
                    if (candidates.Count == 0)
                    {
                        return new NodeTestSummary(0, 0, 0,
                            "Туннель запущен с другим конфигом — сначала выберите сервер в списке");
                    }

                    progress?.Report($"Проверяю серверы работающего туннеля: {candidates.Count}");
                }
                else
                {
                    if (CoreRuntime.IsRunning)
                    {
                        return new NodeTestSummary(0, 0, 0, "Туннель ещё запускается, подождите");
                    }

                    candidates = ordered.Take(MaxBatch).ToList();
                    progress?.Report($"Поднимаю ядро для проверки: {candidates.Count} серверов");
                }
            }

            var testSettings = new AppSettings
            {
                // Временный конфиг без TUN: нужен только mixed-порт и Clash API.
                TunnelMode = TunnelMode.SystemProxy,
                SiteRouteMode = SiteRouteMode.All,
                OnlySelectedApps = false,
                AppRouteMode = AppRouteMode.All,
                AppList = string.Empty,
            };

            CoreRuntime.EnsureSetup(Android.App.Application.Context);

            string BuildConfig(List<ProxyNode> list) => SingBoxConfigBuilder.Build(
                list,
                list[0].Tag,
                CoreRuntime.MixedPort,
                CoreRuntime.ApiPort,
                CoreRuntime.ApiSecret,
                testSettings,
                // Явный UDP-DNS (77.88.8.8), как в пакетной проверке :probe: через прокси
                // DNS даёт «DNS query loopback» у серверов с доменным адресом.
                dnsThroughProxy: false,
                explicitDns: true);

            string config;
            try
            {
                config = BuildConfig(candidates);
                Libbox.LibboxCore.CheckConfig(config);
            }
            catch (Exception checkError)
            {
                // Один несовместимый сервер не должен валить всю партию проверки.
                AppLog.Write("test",
                    "Конфиг проверки не прошёл ядро: " + checkError.Message +
                    " — исключаю несовместимые серверы");
                candidates = NodeStore.FilterIncompatible(candidates, testSettings);
                if (candidates.Count == 0)
                {
                    return new NodeTestSummary(0, 0, 0,
                        "Ядро не принимает ни один сервер из партии: " + checkError.Message);
                }

                try
                {
                    config = BuildConfig(candidates);
                    Libbox.LibboxCore.CheckConfig(config);
                }
                catch (Exception secondError)
                {
                    return new NodeTestSummary(0, 0, 0,
                        "Конфиг проверки не принят ядром: " + secondError.Message);
                }
            }

            // TUN в этом конфиге нет: OpenTun не вызывается, служба не нужна.
            if (!CoreRuntime.Start(config))
            {
                return new NodeTestSummary(0, 0, 0, "Ядро не создало сервер проверки");
            }

            startedTestCore = true;

            var loadedTags = CoreRuntime.LoadedTags;
            candidates = candidates.Where(node => loadedTags.Contains(node.Tag)).ToList();
            if (candidates.Count == 0)
            {
                return new NodeTestSummary(0, 0, 0, "Ядро не приняло ни одного сервера");
            }

            api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret);
            if (!await WaitForApiAsync(api, cancellationToken).ConfigureAwait(false))
            {
                return new NodeTestSummary(0, 0, 0, "Clash API не ответил: ядро не поднялось");
            }

            // Снимок: если не открылся ни один сервер из большой партии, это проблема сети,
            // а не серверов — статусы не меняем, иначе можно вычистить весь список.
            var snapshot = candidates.ToDictionary(
                node => node,
                node => (node.Status, node.DelayMs, node.CheckedAtUtc,
                         node.YoutubeOk, node.TelegramOk, node.UniversalOk, node.DiscordOk,
                         node.YoutubeDelayMs, node.TelegramDelayMs, node.DiscordDelayMs,
                         node.GooglevideoOk, node.GooglevideoDelayMs,
                         node.OpenDomains, node.FailCount));

            var working = 0;
            var universal = 0;
            var youtube = 0;
            var telegram = 0;
            var discord = 0;
            var done = 0;
            // Отдельно считаем именно ранее рабочие серверы: если в партии ни один
            // из них не открылся, это почти наверняка сбой проверки, а не смерть всех.
            var workingTested = 0;
            var workingSucceeded = 0;
            var failedWorking = new List<ProxyNode>();

            using var limiter = new SemaphoreSlim(Concurrency);
            var tasks = candidates.Select(async node =>
            {
                await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    // Жёсткий предел на один сервер: зависший запрос не должен держать
                    // слот партии. Рабочему серверу времени больше: две попытки и подсчёт
                    // доменов не должны обрезать результат.
                    var wasWorking = node.Status == NodeStatus.Working;
                    if (wasWorking)
                    {
                        Interlocked.Increment(ref workingTested);
                    }

                    using var nodeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    nodeLimit.CancelAfter(TimeSpan.FromSeconds(wasWorking ? 50 : 25));
                    var nodeToken = nodeLimit.Token;
                    var probeTimeout = wasWorking ? Math.Max(TimeoutMs, WorkingTimeoutMs) : TimeoutMs;

                    // Рабочему серверу незачем заново перебирать службы, которых у него
                    // и не было: подтверждаем универсальный доступ и уже отмеченные
                    // службы. Это в разы ускоряет стартовую перепроверку.
                    var probes = SelectProbes(wasWorking, node, onlyService: null);

                    async Task<(string Service, int? delay)[]> ProbeOnceAsync(int timeout) =>
                        await Task.WhenAll(probes.Select(async probe =>
                        {
                            var delay = await api.TestDelayAsync(node.Tag, timeout, nodeToken, probe.Url)
                                .ConfigureAwait(false);
                            return (probe.Service, delay);
                        })).ConfigureAwait(false);

                    (string Service, int? delay)[] results;
                    try
                    {
                        results = await ProbeOnceAsync(probeTimeout).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        // Индивидуальный предел на сервер истёк, но партию не отменяли.
                        results = Array.Empty<(string Service, int? delay)>();
                    }

                    var anyOpened = results.Any(result => result.delay is not null);
                    var universalDelay = BestDelay(results, "Cloudflare");

                    // Повторная попытка при полном провале — для любого сервера, а не только
                    // ранее рабочего: один таймаут на загруженном канале не должен делать
                    // рабочий сервер мёртвым или отправлять его в отсев.
                    if (!anyOpened && !nodeToken.IsCancellationRequested)
                    {
                        try
                        {
                            await Task.Delay(600, nodeToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            // Партию отменили или предел сервера истёк во время паузы.
                        }

                        if (!nodeToken.IsCancellationRequested)
                        {
                            try
                            {
                                results = await ProbeOnceAsync(Math.Max(probeTimeout, 5000)).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                            {
                                results = Array.Empty<(string Service, int? delay)>();
                            }

                            anyOpened = results.Any(result => result.delay is not null);
                            universalDelay = BestDelay(results, "Cloudflare");
                        }
                    }

                    node.TriedAtUtc = DateTime.UtcNow;

                    if (anyOpened)
                    {
                        node.CheckedAtUtc = DateTime.UtcNow;
                        // Задержка — по YouTube: «Универсальный» и YouTube сортируются
                        // по скорости YouTube. Если YouTube не открылся, берём Cloudflare,
                        // затем Telegram/Discord (как на ПК): иначе сервер, открывший
                        // только Telegram, оставался с DelayMs=null.
                        node.DelayMs = BestDelay(results, "YouTube") ?? universalDelay ??
                                       BestDelay(results, "Telegram") ?? BestDelay(results, "Discord");
                        // Обновляем только проверенные службы: непроверенную не сбрасываем.
                        var hasUniversalProbe = probes.Any(probe => probe.Service == "Cloudflare");
                        if (hasUniversalProbe)
                        {
                            node.UniversalOk = universalDelay is not null;
                        }

                        var hasYoutubeProbe = probes.Any(probe => probe.Service == "YouTube");
                        var hasTelegramProbe = probes.Any(probe => probe.Service == "Telegram");
                        var hasDiscordProbe = probes.Any(probe => probe.Service == "Discord");
                        node.YoutubeOk = hasYoutubeProbe
                            ? Opened(results, "YouTube")
                            : node.YoutubeOk;
                        if (hasYoutubeProbe)
                        {
                            node.YoutubeDelayMs = BestDelay(results, "YouTube");
                        }

                        node.TelegramOk = hasTelegramProbe
                            ? Opened(results, "Telegram")
                            : node.TelegramOk;
                        if (hasTelegramProbe)
                        {
                            node.TelegramDelayMs = BestDelay(results, "Telegram");
                        }

                        node.DiscordOk = hasDiscordProbe
                            ? Opened(results, "Discord")
                            : node.DiscordOk;
                        if (hasDiscordProbe)
                        {
                            node.DiscordDelayMs = BestDelay(results, "Discord");
                        }

                        // Сколько всего заблокированных доменов открывается: главный показатель
                        // качества сервера. Считаем только у живых, иначе это 18 таймаутов впустую.
                        // На ТВ полный список доменов не гоняем — это минуты на партию
                        // (проверяются только Zona и YouTube, см. BuildProbeUrls).
                        // Рабочему серверу с уже посчитанными меньше 30 минут назад доменами
                        // пересчёт не нужен — это главный источник долгой стартовой перепроверки.
                        if (!DeviceProfile.IsTelevision)
                        {
                            var previousChecked = snapshot[node].CheckedAtUtc;
                            var recount = !wasWorking || node.OpenDomains <= 0 ||
                                          previousChecked is null ||
                                          DateTime.UtcNow - previousChecked.Value > TimeSpan.FromMinutes(30);
                            if (recount)
                            {
                                try
                                {
                                    node.OpenDomains = await CountOpenDomainsAsync(
                                            api, node.Tag, nodeToken, probeTimeout)
                                        .ConfigureAwait(false);
                                }
                                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                                {
                                    // Индивидуальный предел сервера истёк уже после успешного
                                    // открытия: сохраняем прежний подсчёт доменов рабочего.
                                    node.OpenDomains = wasWorking ? snapshot[node].OpenDomains : 0;
                                }
                            }
                        }
                        else
                        {
                            node.OpenDomains = 0;
                        }

                        NodeHealth.RegisterSuccess(node);
                        if (wasWorking)
                        {
                            Interlocked.Increment(ref workingSucceeded);
                        }

                        Interlocked.Increment(ref working);
                        if (universalDelay is not null)
                        {
                            Interlocked.Increment(ref universal);
                        }

                        if (node.YoutubeOk == true)
                        {
                            Interlocked.Increment(ref youtube);
                        }

                        if (node.TelegramOk == true)
                        {
                            Interlocked.Increment(ref telegram);
                        }

                        if (Opened(results, "Discord"))
                        {
                            Interlocked.Increment(ref discord);
                        }
                    }
                    else if (wasWorking)
                    {
                        // Рабочий сервер провалил партию: провал пока не засчитываем.
                        // После партии проверим его отдельно, без нагрузки: на мобильном
                        // канале общая партия даёт ложные провалы, и живой сервер уходил
                        // в отсев после нескольких таких партий.
                        lock (failedWorking)
                        {
                            failedWorking.Add(node);
                        }
                    }
                    else
                    {
                        node.CheckedAtUtc = DateTime.UtcNow;
                        node.DelayMs = null;
                        node.UniversalOk = false;
                        node.YoutubeOk = false;
                        node.TelegramOk = false;
                        node.DiscordOk = false;
                        node.YoutubeDelayMs = null;
                        node.TelegramDelayMs = null;
                        node.DiscordDelayMs = null;
                        node.GooglevideoOk = null;
                        node.GooglevideoDelayMs = null;
                        node.OpenDomains = 0;
                        NodeHealth.RegisterFailure(node);
                    }

                    onTested?.Invoke(node);
                }
                finally
                {
                    limiter.Release();
                    var finished = Interlocked.Increment(ref done);
                    if (finished % 10 == 0 || finished == candidates.Count)
                    {
                        progress?.Report(
                            $"Проверено {finished} из {candidates.Count}: рабочих {Volatile.Read(ref working)}");
                    }
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);

            // Рабочие серверы, не открывшие адреса в общей партии, проверяем ещё раз
            // поодиночке, без нагрузки: провал засчитывается только после этой проверки.
            List<ProxyNode> failed;
            lock (failedWorking)
            {
                failed = failedWorking.Distinct().ToList();
            }

            if (failed.Count > 0)
            {
                var (recovered, stillFailed) = await ConfirmFailedWorkingAsync(
                    api, failed, cancellationToken, progress).ConfigureAwait(false);

                foreach (var node in recovered)
                {
                    Interlocked.Increment(ref working);
                    Interlocked.Increment(ref workingSucceeded);
                    if (node.UniversalOk == true)
                    {
                        Interlocked.Increment(ref universal);
                    }

                    if (node.YoutubeOk == true)
                    {
                        Interlocked.Increment(ref youtube);
                    }

                    if (node.TelegramOk == true)
                    {
                        Interlocked.Increment(ref telegram);
                    }

                    if (node.DiscordOk == true)
                    {
                        Interlocked.Increment(ref discord);
                    }
                }

                // Если проверка шла через работающий туннель, его активный сервер
                // не считаем мёртвым из-за скрытой проверки (как и раньше).
                foreach (var node in stillFailed)
                {
                    ProtectActiveNode(node);
                }

                lock (failedWorking)
                {
                    failedWorking.Clear();
                    failedWorking.AddRange(stillFailed);
                }
            }

            // После подтверждения в failedWorking остались только подтверждённые провалы.
            // Откатываем их лишь тогда, когда не работает сама проверка (нет сети или
            // пробное ядро не выходит в сеть), а не просто потому, что разом не открылись
            // выбранные серверы.
            List<ProxyNode> confirmedFailed;
            lock (failedWorking)
            {
                confirmedFailed = failedWorking.ToList();
            }

            var allFailed = working == 0 && candidates.Count > 0;
            var internet = await HasDirectInternetAsync(cancellationToken).ConfigureAwait(false);
            if (!internet)
            {
                lock (failedWorking)
                {
                    RestoreWorkingFromSnapshot(snapshot, confirmedFailed);
                }

                if (allFailed)
                {
                    RestoreWorkingFromSnapshot(snapshot, includeNonWorking: true);
                    MarkTried(candidates);
                    NodeStore.SaveNodes();
                    AppLog.Write("test", "Нет сети: статусы серверов не изменены");
                    var aliveAfterRollback = snapshot.Values.Count(state => state.Status == NodeStatus.Working);
                    return new NodeTestSummary(candidates.Count, aliveAfterRollback, 0,
                        "Нет сети: статусы серверов не изменены.");
                }
            }
            else if (allFailed)
            {
                if (!await ProbeCoreWorksAsync(api, cancellationToken).ConfigureAwait(false))
                {
                    RestoreWorkingFromSnapshot(snapshot, includeNonWorking: true);
                    MarkTried(candidates);
                    NodeStore.SaveNodes();
                    AppLog.Write("test",
                        "Пробное ядро не вышло в сеть напрямую — статусы серверов не изменены");
                    var aliveAfterCoreRollback = snapshot.Values.Count(state => state.Status == NodeStatus.Working);
                    return new NodeTestSummary(candidates.Count, aliveAfterCoreRollback, 0,
                        "Пробное ядро не отвечает — статусы не изменены.");
                }
            }

            var removed = NodeStore.DropDeadNodes(candidates);
            NodeStore.SaveNodes();

            // Лучший сервер выбираем сами и запоминаем: кнопка «Лучший» больше не нужна,
            // а прежний выбор мог умереть, пока шла проверка.
            var best = NodeStore.SelectBestWorking();

            var services = $"универсальных {universal}, YouTube {youtube}, " +
                           $"Telegram {telegram}, Discord {discord}";
            var bestDomains = candidates.Count == 0 ? 0 : candidates.Max(node => node.OpenDomains);
            AppLog.Write("test",
                $"Проверка серверов: рабочих {working} из {candidates.Count} ({services}), " +
                $"лучший открывает доменов {bestDomains}, удалено {removed}" +
                (best is null ? ", рабочих серверов нет" : ", выбран " + best.Name));
            progress?.Report($"Готово: рабочих {working} из {candidates.Count} ({services}), " +
                             $"лучший открывает доменов {bestDomains}, удалено {removed}" +
                             (best is null ? "" : "; выбран " + best.Name + " · " + best.DisplayDelay));

            return new NodeTestSummary(candidates.Count, working, removed, null,
                universal, youtube, telegram, discord, bestDomains);
        }
        catch (OperationCanceledException)
        {
            return new NodeTestSummary(0, 0, 0, "Проверка отменена");
        }
        catch (Exception exception)
        {
            AppLog.Write("test", "Не удалось проверить серверы", exception);
            Android.Util.Log.Error("VieNLink", "Проверка серверов: " + exception);
            return new NodeTestSummary(0, 0, 0, "Ошибка проверки: " + exception.Message);
        }
        finally
        {
            api?.Dispose();
            if (startedTestCore)
            {
                CoreRuntime.Stop();
            }

            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>
    /// Сервер, через который идёт трафик, не помечаем мёртвым из-за скрытой проверки:
    /// занятость или лимит соединений не доказывают, что он не работает. Смерть
    /// определит health-check через активный туннель и переключит на запасной.
    /// </summary>
    private static void ProtectActiveNode(ProxyNode node)
    {
        if (node.Status != NodeStatus.Dead || TunnelService.State != TunnelState.Running)
        {
            return;
        }

        if (NodeStore.Selected?.Id is not { } selectedId ||
            !selectedId.Equals(node.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        node.Status = NodeStatus.Working;
        node.FailCount = 0;
        node.TriedAtUtc = DateTime.UtcNow;
        AppLog.Write("test",
            $"«{node.Name}»: проверка не открыла адрес, но трафик идёт через него — оставляю");
    }

    /// <summary>
    /// Проверка готового списка через переданный Clash API. Используется отдельным
    /// процессом :probe: основное ядро и VPN не трогаются. Сохранение результатов —
    /// на стороне вызывающего.
    /// </summary>
    internal static async Task<NodeTestSummary> TestBatchAsync(
        ClashApiClient api,
        IReadOnlyList<ProxyNode> candidates,
        IProgress<string>? progress,
        Action<ProxyNode, bool, bool>? onTested,
        CancellationToken cancellationToken,
        int concurrency = 12,
        int timeoutMs = TimeoutMs,
        bool fullDomains = true,
        string? onlyService = null)
    {
        if (candidates.Count == 0)
        {
            return new NodeTestSummary(0, 0, 0, null);
        }

        var snapshot = candidates.ToDictionary(
            node => node,
            node => (node.Status, node.DelayMs, node.CheckedAtUtc,
                     node.YoutubeOk, node.TelegramOk, node.UniversalOk, node.DiscordOk,
                     node.YoutubeDelayMs, node.TelegramDelayMs, node.DiscordDelayMs,
                     node.GooglevideoOk, node.GooglevideoDelayMs,
                     node.OpenDomains, node.FailCount));

        var working = 0;
        var newWorking = 0;
        var universal = 0;
        var youtube = 0;
        var telegram = 0;
        var discord = 0;
        var done = 0;
        // Отдельно считаем именно ранее рабочие серверы: если в партии ни один
        // из них не открылся, это почти наверняка сбой проверки, а не смерть всех.
        var workingTested = 0;
        var workingSucceeded = 0;
        var failedWorking = new List<ProxyNode>();

        using var limiter = new SemaphoreSlim(Math.Max(1, concurrency));
        var tasks = candidates.Select(async node =>
        {
            await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // Жёсткий предел на один сервер: зависший запрос не должен держать
                // слот партии и останавливать счётчик прогресса. Рабочему серверу
                // нужно больше времени: две попытки по 6 с и подсчёт доменов
                // (18 адресов по 4 параллельно) не должны обрезать результат.
                var wasWorking = node.Status == NodeStatus.Working;
                using var nodeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                nodeLimit.CancelAfter(TimeSpan.FromSeconds(wasWorking ? 50 : 25));
                var nodeToken = nodeLimit.Token;

                // Статус до проверки: рабочему серверу даём вторую попытку, чтобы
                // разовая ошибка сети или занятость сервера не убирали его из счётчиков.
                if (wasWorking)
                {
                    Interlocked.Increment(ref workingTested);
                }

                // Рабочему серверу — больше времени на ответ; остальным хватает базового.
                var probeTimeout = wasWorking ? Math.Max(timeoutMs, WorkingTimeoutMs) : timeoutMs;

                // Рабочему серверу незачем заново перебирать службы, которых у него и не было:
                // подтверждаем универсальный доступ и те службы, что у него уже отмечены.
                // Это в разы ускоряет стартовую перепроверку и не выдумывает новых флагов.
                // Для быстрой проверки перед подключением (onlyService) проверяем
                // только нужный сервис — это в разы быстрее и точнее для кнопки.
                var probes = SelectProbes(wasWorking, node, onlyService, fullDomains);

                async Task<(string Service, int? delay)[]> ProbeOnceAsync(int timeout) =>
                    await Task.WhenAll(probes.Select(async probe =>
                    {
                        var delay = await api.TestDelayAsync(node.Tag, timeout, nodeToken, probe.Url)
                            .ConfigureAwait(false);
                        return (probe.Service, delay);
                    })).ConfigureAwait(false);

                var results = await ProbeOnceAsync(probeTimeout).ConfigureAwait(false);

                var anyOpened = results.Any(result => result.delay is not null);
                var universalDelay = BestDelay(results, "Cloudflare");

                // Повтор при полном провале — для любого сервера (а не только ранее
                // рабочего): один таймаут не должен браковать живой сервер.
                if (!anyOpened && !nodeToken.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(600, nodeToken).ConfigureAwait(false);
                    }
                    catch (System.OperationCanceledException)
                    {
                        // Предел партии: вторую попытку не делаем.
                    }

                    if (!nodeToken.IsCancellationRequested)
                    {
                        results = await ProbeOnceAsync(Math.Max(probeTimeout, 5000)).ConfigureAwait(false);
                        anyOpened = results.Any(result => result.delay is not null);
                        universalDelay = BestDelay(results, "Cloudflare");
                    }
                }

                node.TriedAtUtc = DateTime.UtcNow;
                if (anyOpened)
                {
                    node.CheckedAtUtc = DateTime.UtcNow;
                    // Задержка — по YouTube: «Универсальный» и YouTube сортируются
                    // по скорости YouTube. Если YouTube не открылся, берём Cloudflare,
                    // затем Telegram/Discord (как на ПК).
                    node.DelayMs = BestDelay(results, "YouTube") ?? universalDelay ??
                                   BestDelay(results, "Telegram") ?? BestDelay(results, "Discord");
                    // Обновляем только проверенные службы: непроверенную не сбрасываем.
                    // Для быстрой проверки одного сервиса остальные флаги остаются как есть.
                    var hasUniversalProbe = probes.Any(probe => probe.Service == "Cloudflare");
                    if (hasUniversalProbe)
                    {
                        node.UniversalOk = universalDelay is not null;
                    }

                    var hasYoutubeProbe = probes.Any(probe => probe.Service == "YouTube");
                    var hasTelegramProbe = probes.Any(probe => probe.Service == "Telegram");
                    var hasDiscordProbe = probes.Any(probe => probe.Service == "Discord");
                    node.YoutubeOk = hasYoutubeProbe
                        ? Opened(results, "YouTube")
                        : node.YoutubeOk;
                    if (hasYoutubeProbe)
                    {
                        node.YoutubeDelayMs = BestDelay(results, "YouTube");
                    }

                    node.TelegramOk = hasTelegramProbe
                        ? Opened(results, "Telegram")
                        : node.TelegramOk;
                    if (hasTelegramProbe)
                    {
                        node.TelegramDelayMs = BestDelay(results, "Telegram");
                    }

                    node.DiscordOk = hasDiscordProbe
                        ? Opened(results, "Discord")
                        : node.DiscordOk;
                    if (hasDiscordProbe)
                    {
                        node.DiscordDelayMs = BestDelay(results, "Discord");
                    }

                    if (fullDomains)
                    {
                        // Полный перебор 18 доменов — 18 запросов через сервер (до 20 с на узел).
                        // Для рабочего сервера повторяем его редко: если проверка была меньше
                        // 30 минут назад и домены уже посчитаны, оставляем прежнее число.
                        var previousChecked = snapshot[node].CheckedAtUtc;
                        var recount = !wasWorking || node.OpenDomains <= 0 ||
                                      previousChecked is null ||
                                      DateTime.UtcNow - previousChecked.Value > TimeSpan.FromMinutes(30);
                        if (recount)
                        {
                            try
                            {
                                node.OpenDomains = await CountOpenDomainsAsync(api, node.Tag, nodeToken, probeTimeout)
                                    .ConfigureAwait(false);
                            }
                            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                            {
                                // Индивидуальный лимит времени на сервер (50 с) истёк уже
                                // после успешного открытия. Это не отмена партии: сервер
                                // рабочий, сохраняем прежний подсчёт доменов вместо того,
                                // чтобы уронить исключением весь :probe и потерять партию.
                                node.OpenDomains = wasWorking ? snapshot[node].OpenDomains : 0;
                            }
                        }
                    }

                    NodeHealth.RegisterSuccess(node);
                    if (wasWorking)
                    {
                        Interlocked.Increment(ref workingSucceeded);
                    }

                    Interlocked.Increment(ref working);
                    if (!wasWorking)
                    {
                        Interlocked.Increment(ref newWorking);
                    }
                    if (universalDelay is not null)
                    {
                        Interlocked.Increment(ref universal);
                    }

                    if (node.YoutubeOk == true)
                    {
                        Interlocked.Increment(ref youtube);
                    }

                    if (node.TelegramOk == true)
                    {
                        Interlocked.Increment(ref telegram);
                    }

                    if (Opened(results, "Discord"))
                    {
                        Interlocked.Increment(ref discord);
                    }
                }
                else if (wasWorking)
                {
                    // Рабочий сервер провалил партию: провал пока не засчитываем.
                    // После партии проверим его отдельно, без нагрузки: на мобильном
                    // канале 8 узлов × 6 адресов дают ложные провалы, и живой сервер
                    // уходил в отсев после нескольких таких партий.
                    lock (failedWorking)
                    {
                        failedWorking.Add(node);
                    }
                }
                else
                {
                    // Непроверенный: данных нет, отметку проверки и провал фиксируем.
                    node.CheckedAtUtc = DateTime.UtcNow;
                    node.DelayMs = null;
                    node.UniversalOk = false;
                    node.YoutubeOk = false;
                    node.TelegramOk = false;
                    node.DiscordOk = false;
                    node.YoutubeDelayMs = null;
                    node.TelegramDelayMs = null;
                    node.DiscordDelayMs = null;
                    node.GooglevideoOk = null;
                    node.GooglevideoDelayMs = null;
                    if (fullDomains || anyOpened)
                    {
                        node.OpenDomains = 0;
                    }

                    NodeHealth.RegisterFailure(node);
                }

                // opened — сервер реально открыл адрес в этой партии (для прогресса
                // «рабочих N»); isNew — из них впервые ставший рабочим (для «нашёл N»).
                onTested?.Invoke(node, anyOpened, !wasWorking && anyOpened);
            }
            finally
            {
                limiter.Release();
                var finished = Interlocked.Increment(ref done);
                if (finished % 10 == 0 || finished == candidates.Count)
                {
                    progress?.Report(
                        $"Проверено {finished} из {candidates.Count}: рабочих {Volatile.Read(ref working)}");
                }
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        // Рабочие серверы, не открывшие адреса в общей партии, проверяем ещё раз
        // поодиночке, без нагрузки: на мобильном канале партия из 8 узлов × 6 адресов
        // сама даёт ложные провалы. Провал засчитывается только после этой проверки.
        List<ProxyNode> failed;
        lock (failedWorking)
        {
            failed = failedWorking.Distinct().ToList();
        }

        if (failed.Count > 0)
        {
            var (recovered, stillFailed) = await ConfirmFailedWorkingAsync(
                api, failed, cancellationToken, progress, onlyService).ConfigureAwait(false);

            foreach (var node in recovered)
            {
                Interlocked.Increment(ref working);
                Interlocked.Increment(ref workingSucceeded);
                if (node.UniversalOk == true)
                {
                    Interlocked.Increment(ref universal);
                }

                if (node.YoutubeOk == true)
                {
                    Interlocked.Increment(ref youtube);
                }

                if (node.TelegramOk == true)
                {
                    Interlocked.Increment(ref telegram);
                }

                if (node.DiscordOk == true)
                {
                    Interlocked.Increment(ref discord);
                }
            }

            lock (failedWorking)
            {
                failedWorking.Clear();
                failedWorking.AddRange(stillFailed);
            }
        }

        var restoredWorking = 0;

        // После подтверждения в failedWorking остались только подтверждённые провалы:
        // RegisterFailure уже увеличил им FailCount. Откатывать их можно лишь тогда,
        // когда не работает сама проверка (нет сети или пробное ядро не выходит в сеть),
        // а не просто потому, что разом не открылись выбранные серверы. Иначе счётчик
        // провалов вечно сбрасывался и мёртвые рабочие серверы никогда не доходили
        // до RemoveAfterFailures и не попадали в отсев.
        List<ProxyNode> confirmedFailed;
        lock (failedWorking)
        {
            confirmedFailed = failedWorking.ToList();
        }

        var allFailed = working == 0 && candidates.Count > 0;
        var internet = await HasDirectInternetAsync(cancellationToken).ConfigureAwait(false);
        if (!internet)
        {
            // Обрыв сети (метро, нет покрытия): провалы не засчитываем.
            lock (failedWorking)
            {
                restoredWorking = RestoreWorkingFromSnapshot(snapshot, confirmedFailed);
            }

            if (allFailed)
            {
                // Полный провал партии без интернета — это не мёртвые серверы:
                // возвращаем прежние отметки всем, включая непроверенные.
                RestoreWorkingFromSnapshot(snapshot, includeNonWorking: true);
                MarkTried(candidates);
                // Возвращаем число рабочих ПОСЛЕ отката: иначе журнал :probe пишет
                // «рабочих 0 из 10», хотя все прежние рабочие восстановлены.
                var aliveAfterRollback = snapshot.Values.Count(state => state.Status == NodeStatus.Working);
                return new NodeTestSummary(candidates.Count, aliveAfterRollback, 0,
                    "Нет сети: статусы серверов не изменены.");
            }
        }
        else if (allFailed)
        {
            // Ни один сервер партии не открылся (в том числе в маленькой партии):
            // проверяем прямой выход через само пробное ядро. Если он не работает —
            // виновата проверка/сеть, а не серверы: откатываем ВСЕ отметки, включая
            // непроверенные, иначе сломанное ядро «убивало» бы живые новые серверы.
            if (!await ProbeCoreWorksAsync(api, cancellationToken).ConfigureAwait(false))
            {
                RestoreWorkingFromSnapshot(snapshot, includeNonWorking: true);
                MarkTried(candidates);
                AppLog.Write("test",
                    "Пробное ядро не вышло в сеть напрямую — статусы серверов не изменены");
                var aliveAfterCoreRollback = snapshot.Values.Count(state => state.Status == NodeStatus.Working);
                return new NodeTestSummary(candidates.Count, aliveAfterCoreRollback, 0,
                    "Пробное ядро не отвечает — статусы не изменены.");
            }
        }

        var services = $"универсальных {universal}, YouTube {youtube}, " +
                       $"Telegram {telegram}, Discord {discord}";
        var bestDomains = candidates.Max(node => node.OpenDomains);
        var alive = working + restoredWorking;

        progress?.Report($"Готово: рабочих {alive} из {candidates.Count} ({services}), " +
                         $"лучший открывает доменов {bestDomains}");
        return new NodeTestSummary(candidates.Count, alive, 0, null,
            universal, youtube, telegram, discord, bestDomains, newWorking);
    }

    /// <summary>Открылся ли хотя бы один адрес указанного сервиса.</summary>
    private static bool Opened(IEnumerable<(string Service, int? delay)> results, string service) =>
        results.Any(result => result.Service == service && result.delay is not null);

    /// <summary>Минимальная задержка среди открывшихся адресов сервиса; null — сервис не открылся.</summary>
    private static int? BestDelay(IEnumerable<(string Service, int? delay)> results, string service)
    {
        int? best = null;
        foreach (var result in results)
        {
            if (result.Service == service && result.delay is { } value && (best is null || value < best))
            {
                best = value;
            }
        }

        return best;
    }

    /// <summary>Есть ли прямой интернет (без сервера): отличает обрыв сети от мёртвых серверов.</summary>
    private static Task<bool> HasDirectInternetAsync(CancellationToken cancellationToken) =>
        NetworkHealth.HasDirectInternetAsync(cancellationToken);

    /// <summary>
    /// Работает ли сетевая часть пробного ядра: гоняем проверочный адрес через его
    /// прямой выход (<c>direct</c>), минуя серверы. Если прямой выход через ядро не
    /// открывается, а интернет в основном процессе есть — провалы партии вызваны
    /// проверкой (DNS/ядро/маршрут), а не смертью серверов.
    /// </summary>
    private static async Task<bool> ProbeCoreWorksAsync(
        ClashApiClient api,
        CancellationToken cancellationToken)
    {
        try
        {
            var delay = await api.TestDelayAsync(
                    SingBoxConfigBuilder.DirectTag,
                    ProbeCoreTimeoutMs,
                    cancellationToken,
                    "https://cp.cloudflare.com/generate_204")
                .ConfigureAwait(false);
            return delay is not null;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Откат партии к прежним отметкам: когда не работает сама проверка (нет сети или
    /// пробное ядро не выходит в сеть), провалы засчитывать нельзя.
    /// <paramref name="only"/> — восстановить только эти серверы (остальные в партии
    /// могли открыться, их успех откатывать нельзя).
    /// <paramref name="includeNonWorking"/> — вернуть и непроверенные серверы (полный
    /// провал партии без сети/через нерабочее ядро). Возвращает число восстановленных.
    /// </summary>
    private static int RestoreWorkingFromSnapshot(
        Dictionary<ProxyNode, (NodeStatus Status, int? DelayMs, DateTime? CheckedAtUtc,
            bool? YoutubeOk, bool? TelegramOk, bool? UniversalOk, bool? DiscordOk,
            int? YoutubeDelayMs, int? TelegramDelayMs, int? DiscordDelayMs,
            bool? GooglevideoOk, int? GooglevideoDelayMs,
            int OpenDomains, int FailCount)> snapshot,
        IEnumerable<ProxyNode>? only = null,
        bool includeNonWorking = false)
    {
        var restored = 0;
        var candidates = only ?? snapshot.Keys;
        foreach (var node in candidates)
        {
            if (!snapshot.TryGetValue(node, out var state))
            {
                continue;
            }

            if (!includeNonWorking && state.Status != NodeStatus.Working)
            {
                continue;
            }

            node.Status = state.Status;
            node.DelayMs = state.DelayMs;
            node.CheckedAtUtc = state.CheckedAtUtc;
            node.YoutubeOk = state.YoutubeOk;
            node.TelegramOk = state.TelegramOk;
            node.UniversalOk = state.UniversalOk;
            node.DiscordOk = state.DiscordOk;
            node.YoutubeDelayMs = state.YoutubeDelayMs;
            node.TelegramDelayMs = state.TelegramDelayMs;
            node.DiscordDelayMs = state.DiscordDelayMs;
            node.GooglevideoOk = state.GooglevideoOk;
            node.GooglevideoDelayMs = state.GooglevideoDelayMs;
            node.OpenDomains = state.OpenDomains;
            node.FailCount = state.FailCount;
            restored++;
        }

        return restored;
    }

    /// <summary>
    /// Отмечает попытку проверки, не меняя статус и счётчик провалов. Без этого партия,
    /// где не открылся ни один сервер, откатывалась бы и следующая проверка снова брала
    /// бы ровно те же серверы — список не двигался бы с места никогда.
    /// </summary>
    private static void MarkTried(IEnumerable<ProxyNode> nodes)
    {
        var now = DateTime.UtcNow;
        foreach (var node in nodes)
        {
            node.TriedAtUtc = now;
        }
    }

    /// <summary>
    /// Подтверждает провал рабочего сервера отдельной проверкой после партии.
    /// Адреса проверяются по одному, без общей нагрузки: если сервер открыл хотя бы
    /// один, провал не засчитывается. Только после этой проверки растёт FailCount.
    /// </summary>
    private static async Task<(List<ProxyNode> Recovered, List<ProxyNode> Failed)> ConfirmFailedWorkingAsync(
        ClashApiClient api,
        IReadOnlyList<ProxyNode> nodes,
        CancellationToken cancellationToken,
        IProgress<string>? progress,
        string? onlyService = null)
    {
        var recovered = new List<ProxyNode>();
        var failed = new List<ProxyNode>();
        var timeoutMs = Math.Max(TimeoutMs, 4000);
        var completed = 0;
        var startedAt = DateTime.UtcNow;

        progress?.Report($"Подтверждаю провал {nodes.Count} рабочих серверов…");
        AppLog.Write("test", $"Подтверждаю провал {nodes.Count} рабочих серверов");

        // Адреса одной попытки проверяются параллельно, но две попытки с паузой
        // всё равно могут занять время: раз в 15 с отмечаем ход, иначе watchdog
        // :probe (75 с) и основной процесс (100 с) решат, что проверка зависла,
        // и результаты подтверждения пропадут вместе с процессом.
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var heartbeat = Task.Run(async () =>
        {
            while (!heartbeatCts.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), heartbeatCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                var elapsed = (int)(DateTime.UtcNow - startedAt).TotalSeconds;
                progress?.Report(
                    $"Подтверждаю провал: {Volatile.Read(ref completed)} из {nodes.Count} " +
                    $"({elapsed} с)…");
            }
        });

        using var limiter = new SemaphoreSlim(16);
        var tasks = nodes.Select(async node =>
        {
            await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // Подтверждение — последняя защита: у рабочего сервера разовая заминка
                // сети или занятость не должны засчитываться как провал. Поэтому даём
                // две попытки, а адреса внутри попытки проверяем параллельно: иначе
                // последовательный перебор пяти адресов занимал до ~30 с на сервер.
                var confirmed = await ConfirmOnceAsync(
                        api, node.Tag, timeoutMs, cancellationToken, onlyService)
                    .ConfigureAwait(false);
                if (!confirmed.Any && !cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(800, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Партию остановили во время паузы: провал не засчитываем.
                    }

                    if (!cancellationToken.IsCancellationRequested)
                    {
                        confirmed = await ConfirmOnceAsync(
                                api, node.Tag, timeoutMs, cancellationToken, onlyService)
                            .ConfigureAwait(false);
                    }
                }

                if (confirmed.Any)
                {
                    node.CheckedAtUtc = DateTime.UtcNow;
                    node.TriedAtUtc = DateTime.UtcNow;
                    if (string.IsNullOrWhiteSpace(onlyService))
                    {
                        // Полное подтверждение: службы, не открывшиеся в этом раунде,
                        // больше не считаются доступными у этого сервера — иначе флажок
                        // неработающего сервиса оставался с прошлой проверки.
                        node.UniversalOk = confirmed.UniversalDelay is not null;
                        node.YoutubeOk = confirmed.YoutubeDelay is not null;
                        node.TelegramOk = confirmed.TelegramDelay is not null;
                        node.DiscordOk = confirmed.DiscordDelay is not null;
                        node.YoutubeDelayMs = confirmed.YoutubeDelay;
                        node.TelegramDelayMs = confirmed.TelegramDelay;
                        node.DiscordDelayMs = confirmed.DiscordDelay;
                        node.DelayMs = confirmed.PrimaryDelay;
                    }
                    else
                    {
                        // Быстрая проверка одного сервиса: остальные флаги не трогаем,
                        // подтверждённый сервис помечаем открытым с его задержкой.
                        ApplyServiceResult(node, onlyService, ok: true, confirmed.PrimaryDelay);
                        node.DelayMs = confirmed.PrimaryDelay ?? node.DelayMs;
                    }

                    NodeHealth.RegisterSuccess(node);
                    lock (recovered)
                    {
                        recovered.Add(node);
                    }

                    AppLog.Write("test",
                        $"«{node.Name}»: подтверждён после провала партии ({confirmed.ServiceName}, {confirmed.PrimaryDelay} мс)");
                }
                else if (cancellationToken.IsCancellationRequested)
                {
                    // Партию остановили, пока шло подтверждение: провал не засчитываем.
                    // TestDelayAsync глотает отмену и возвращает null, поэтому без этой
                    // проверки отменённое подтверждение могло записать FailCount+1.
                }
                else if (!string.IsNullOrWhiteSpace(onlyService))
                {
                    // Быстрая проверка перед подключением: сервис у сервера не открылся.
                    // Не засчитываем это как смерть всего сервера (другие сервисы могли
                    // работать) — только снимаем отметку этого сервиса и свежесть, чтобы
                    // его не выбрали для него и не показывали в счётчике сервиса.
                    node.CheckedAtUtc = DateTime.UtcNow;
                    node.TriedAtUtc = DateTime.UtcNow;
                    ApplyServiceResult(node, onlyService, ok: false, delay: null);
                    // Если у сервера не осталось ни одной подтверждённой службы,
                    // не держим старую задержку как «успех»: в счётчиках он не рабочий,
                    // но фоновая перепроверка (Status == Working) его всё равно проверит.
                    if (node.UniversalOk != true && node.YoutubeOk != true &&
                        node.TelegramOk != true && node.DiscordOk != true)
                    {
                        node.DelayMs = null;
                    }

                    lock (failed)
                    {
                        failed.Add(node);
                    }

                    AppLog.Write("test",
                        $"«{node.Name}»: сервис {onlyService} не открылся при быстрой проверке");
                }
                else
                {
                    node.TriedAtUtc = DateTime.UtcNow;
                    var failuresBefore = node.FailCount;
                    NodeHealth.RegisterFailure(node);
                    lock (failed)
                    {
                        failed.Add(node);
                    }

                    AppLog.Write("test",
                        $"«{node.Name}»: провал подтверждён — FailCount {node.FailCount} " +
                        $"(было {failuresBefore}), {RejectedNode.Describe(node)}");
                }
            }
            catch (OperationCanceledException)
            {
                // Партию остановили: провал не засчитываем.
            }
            finally
            {
                limiter.Release();
                var doneConfirm = Interlocked.Increment(ref completed);
                progress?.Report($"Подтверждаю провал: {doneConfirm} из {nodes.Count}…");
            }
        });

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        finally
        {
            heartbeatCts.Cancel();
            try
            {
                await heartbeat.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Отметка хода остановлена вместе с подтверждением.
            }
        }

        return (recovered, failed);
    }

    /// <summary>
    /// Один раунд подтверждения: открылся ли у сервера Cloudflare, YouTube, Telegram
    /// или Discord. Адреса проверяются параллельно, как и в основной партии: один
    /// таймаут на попытку, а не пять подряд. Список тот же, что и в партии (и как на ПК):
    /// рабочий сервер, который после партии открыл только Telegram/Discord, не должен
    /// считаться мёртвым из-за того, что Cloudflare/YouTube в этот момент не ответили.
    /// </summary>
    private static async Task<ConfirmResult> ConfirmOnceAsync(
        ClashApiClient api,
        string tag,
        int timeoutMs,
        CancellationToken cancellationToken,
        string? onlyService = null)
    {
        var tasks = new List<Task<int?>>();
        Task<int?>? cloudflareTask = null;
        Task<int?>? youtubeTask = null;
        var telegramTasks = new List<Task<int?>>();
        Task<int?>? discordTask = null;

        if (WantsService("Cloudflare", onlyService))
        {
            cloudflareTask = api.TestDelayAsync(tag, timeoutMs, cancellationToken,
                "https://cp.cloudflare.com/generate_204");
            tasks.Add(cloudflareTask);
        }

        if (WantsService("YouTube", onlyService))
        {
            youtubeTask = api.TestDelayAsync(tag, timeoutMs, cancellationToken,
                "https://www.youtube.com/");
            tasks.Add(youtubeTask);
        }

        if (WantsService("Telegram", onlyService))
        {
            telegramTasks.Add(api.TestDelayAsync(tag, timeoutMs, cancellationToken,
                "https://t.me/"));
            telegramTasks.Add(api.TestDelayAsync(tag, timeoutMs, cancellationToken,
                "https://web.telegram.org/"));
            tasks.AddRange(telegramTasks);
        }

        if (WantsService("Discord", onlyService))
        {
            // Тот же зонд, что и в основной партии (BuildProbeUrls): страница discord.com/
            // тяжёлая и у части серверов ложно не проходит, из-за чего подтверждение
            // засчитывало провал Discord у живого сервера.
            discordTask = api.TestDelayAsync(tag, timeoutMs, cancellationToken,
                "https://discord.com/api/v9/gateway");
            tasks.Add(discordTask);
        }

        if (tasks.Count == 0)
        {
            return default;
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        int? telegramDelay = null;
        if (telegramTasks.Count > 0)
        {
            var delays = telegramTasks.Select(task => task.Result)
                .Where(delay => delay is not null)
                .Select(delay => delay!.Value)
                .ToList();
            if (delays.Count > 0)
            {
                telegramDelay = delays.Min();
            }
        }

        return new ConfirmResult(
            cloudflareTask?.Result,
            youtubeTask?.Result,
            telegramDelay,
            discordTask?.Result);
    }

    /// <summary>Проверять ли этот вид адресов при быстрой проверке одного сервиса.</summary>
    private static bool WantsService(string probeService, string? onlyService)
    {
        if (string.IsNullOrWhiteSpace(onlyService))
        {
            return true;
        }

        return MatchesService(probeService, onlyService);
    }

    private static bool MatchesService(string probeService, string onlyService) =>
        onlyService.Trim().ToLowerInvariant() switch
        {
            "universal" or "cloudflare" => probeService == "Cloudflare",
            "youtube" => probeService == "YouTube",
            "telegram" => probeService == "Telegram",
            "discord" => probeService == "Discord",
            _ => true,
        };

    /// <summary>
    /// Набор проверочных адресов: все доступные службы (у телевизора — Zona/YouTube);
    /// для быстрой проверки одного сервиса — только его адреса.
    /// </summary>
    private static (string Service, string Url)[] SelectProbes(
        bool wasWorking, ProxyNode node, string? onlyService, bool fullDomains = false)
    {
        if (!string.IsNullOrWhiteSpace(onlyService))
        {
            var focused = ProbeUrls
                .Where(probe => MatchesService(probe.Service, onlyService))
                .ToArray();
            if (focused.Length > 0)
            {
                return focused;
            }
        }

        // Новый сервер и полная проверка — все службы. Фоновая перепроверка
        // рабочего — только Cloudflare и уже отмеченные службы: шесть параллельных
        // запросов на каждый бесплатный сервер перегружали его, и рабочий падал
        // в провал сразу после появления. Ложный Discord у выбранного сервера
        // исправляет TunnelService по реальному трафику.
        if (!wasWorking || fullDomains)
        {
            return ProbeUrls;
        }

        var probes = ProbeUrls.Where(probe =>
            probe.Service == "Cloudflare" ||
            (probe.Service == "YouTube" && node.YoutubeOk != false) ||
            (probe.Service == "Telegram" && node.TelegramOk != false) ||
            (probe.Service == "Discord" && node.DiscordOk != false)).ToArray();
        return probes.Length == 0 ? ProbeUrls : probes;
    }

    /// <summary>Записывает результат проверки одного сервиса, не трогая остальные.</summary>
    private static void ApplyServiceResult(ProxyNode node, string serviceKey, bool ok, int? delay)
    {
        switch (serviceKey.Trim().ToLowerInvariant())
        {
            case "universal":
            case "cloudflare":
                node.UniversalOk = ok;
                break;
            case "youtube":
                node.YoutubeOk = ok;
                node.YoutubeDelayMs = ok ? delay : null;
                break;
            case "telegram":
                node.TelegramOk = ok;
                node.TelegramDelayMs = ok ? delay : null;
                break;
            case "discord":
                node.DiscordOk = ok;
                node.DiscordDelayMs = ok ? delay : null;
                break;
        }
    }

    /// <summary>Сколько доменов из списка заблокированных открывает сервер.</summary>
    private static async Task<int> CountOpenDomainsAsync(
        ClashApiClient api,
        string tag,
        CancellationToken cancellationToken,
        int timeoutMs = TimeoutMs)
    {
        // Не больше четырёх запросов одновременно на сервер: 18 параллельных соединений
        // перегружают слабый бесплатный сервер, и он ложно показывает ноль доменов.
        // Таймаут не меньше 5 с: при задержке сервера 300–500 мс трёх секунд не хватает.
        using var limiter = new SemaphoreSlim(4);
        var effectiveTimeout = Math.Max(timeoutMs, 5000);
        var tasks = FullProbes.Select(async probe =>
        {
            await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await api.TestDelayAsync(tag, effectiveTimeout, cancellationToken, probe.Url)
                    .ConfigureAwait(false);
            }
            finally
            {
                limiter.Release();
            }
        });

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.Count(delay => delay is not null);
    }

    /// <summary>Clash API поднимается через мгновение после старта службы — ждём до ~4,5 с.</summary>
    private static async Task<bool> WaitForApiAsync(ClashApiClient api, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            if (await api.PingAsync(cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(150, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }
}
