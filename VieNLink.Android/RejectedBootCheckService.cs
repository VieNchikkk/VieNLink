namespace VieNLink.Mobile;

/// <summary>
/// Один раз при запуске приложения:
/// подключается к нескольким серверам из отсева тем же путём, что и обычное
/// VPN-подключение (настоящий TUN/VpnService + явный UDP-DNS), и делает запрос
/// через туннель. Сервер возвращается в рабочие только если через него реально
/// прошёл трафик; одного факта «VPN поднялся» недостаточно — TUN может подняться
/// и на мёртвом сервере, через который ничего не открывается.
/// Если обычный VPN уже подключён, ничего не запускает: на Android одновременно
/// может быть только один VpnService, иначе проверка переключила бы пользователя.
/// </summary>
internal static class RejectedBootCheckService
{
    /// <summary>
    /// Сколько серверов проверяем за запуск. Раньше перебирался весь отсев: это
    /// десятки поднятий VPN подряд, минуты ожидания и заметный расход батареи.
    /// Два сервера за запуск: каждый — подъём TUN + sing-box, этого достаточно,
    /// чтобы возвращать живые серверы, и вдвое меньше нагрузки, чем 4.
    /// </summary>
    private const int MaxChecks = 2;

    private static readonly object CancelGate = new();
    private static int _done;
    private static int _running;
    private static int _userConnect;
    private static CancellationTokenSource? _runCts;
    private static bool _otherVpnDeferred;
    /// <summary>До этого времени не пытаемся поднять TUN: слот был занят чужим VPN.</summary>
    private static DateTime _otherVpnRetryUtc = DateTime.MinValue;

    public static bool IsRunning => Volatile.Read(ref _running) == 1;

    /// <summary>
    /// Пользователь запускает своё подключение (кнопка сервиса, «Сменить сервер»,
    /// экран отсева, Telegram): фоновая проверка отсева не должна ни начинаться,
    /// ни продолжать поднимать тестовый VPN — иначе она перехватит пользовательский
    /// туннель, а его остановка в конце проверки погасит уже подключённый VPN.
    /// </summary>
    private static bool IsUserConnectActive => Volatile.Read(ref _userConnect) > 0;

    public static void BeginUserConnect()
    {
        Interlocked.Increment(ref _userConnect);
        CancelIfRunning();
    }

    public static void EndUserConnect()
    {
        if (Interlocked.Decrement(ref _userConnect) < 0)
        {
            Interlocked.Exchange(ref _userConnect, 0);
        }
    }

    /// <summary>Прервать фоновую проверку отсева (например, пользователь запустил подбор TUN).</summary>
    public static void CancelIfRunning()
    {
        CancellationTokenSource? cts;
        lock (CancelGate)
        {
            cts = _runCts;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Проверка уже завершилась.
        }
    }

    /// <summary>Прервать проверку и дождаться, пока она погасит свой тестовый VPN.</summary>
    public static async Task CancelAndWaitAsync(TimeSpan timeout)
    {
        CancelIfRunning();
        var until = DateTime.UtcNow + timeout;
        while (IsRunning && DateTime.UtcNow < until)
        {
            await Task.Delay(100).ConfigureAwait(false);
        }
    }

    /// <summary>Фоновая проверка не должна поднимать VPN-сервер во время подбора TUN-обхода.</summary>
    private static bool BlockedByTunBypass =>
        BypassAutotune.IsRunning ||
        BypassAutotune.IsUserOnTunScreen ||
        StrategyAutotune.IsRunning ||
        ForwarderHost.IsRunning;

    public static async Task RunAsync(Android.Content.Context context)
    {
        // На ТВ фоновой проверки отсева с тестовым VPN нет.
        if (DeviceProfile.IsTelevision)
        {
            return;
        }

        if (Volatile.Read(ref _done) == 1 || IsUserConnectActive)
        {
            return;
        }

        // Во время проверки серверов (ручной или фоновой) тестовый VPN отсева не поднимаем:
        // иначе он занимает основное ядро (20800/20801), меняет Selected и поднимает TUN
        // посреди :probe-проверки. Проверка отсева выполнится следующим тактом.
        if (ProbeClient.IsManualRun || ProbeClient.IsRunning)
        {
            return;
        }

        // При погашенном экране не поднимаем тестовый VPN: пользователь всё равно не
        // видит результат, а TUN+sing-box — самая дорогая операция (батарея, CPU).
        // Проверка выполнится при включении экрана (тот же запуск, _done не ставим).
        var power = (Android.OS.PowerManager?)context.GetSystemService(Android.Content.Context.PowerService);
        if (power is not null && !power.IsInteractive)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        lock (CancelGate)
        {
            _runCts = cts;
        }

        var token = cts.Token;
        var previous = NodeStore.Selected;
        var completed = false;
        // Выбор на пробном сервере меняем только в памяти: поднимать туннель для
        // проверки и записывать это в selected-node.json — значит подменять выбор
        // пользователя. Файл не трогаем вовсе.
        var suppressBefore = NodeStore.PersistenceSuppressed;
        NodeStore.PersistenceSuppressed = true;
        ProxyNode? testNode = null;
        // Id тестового сервера, который мы подставляли в Selected: по нему в finally
        // видно, не перезаписал ли выбор кто-то другой (например, ApplyPendingResults).
        string? testNodeId = null;
        try
        {
            // Подбор стратегии TUN и экран обхода важнее фоновой проверки отсева:
            // иначе посреди подбора неожиданно включался бы VPN-сервер.
            if (BlockedByTunBypass)
            {
                return;
            }

            var settings = SettingsStore.Current;
            var android = AndroidSettingsStore.Current;
            if (settings.AutomationPaused || !settings.IdleTestEnabled || !android.AutoProbe)
            {
                return;
            }

            // Обычный VPN уже поднят (или запускается) — не трогаем его. Проверка отсева
            // в этом случае доступна вручную через отдельный :probe на экране отсева.
            if (IsUserConnectActive ||
                TunnelService.IsBypassMode ||
                TunnelService.State != TunnelState.Stopped ||
                CoreRuntime.IsRunning)
            {
                return;
            }

            // Слот VPN занят другим приложением (Happ и т.п.): наш TUN сейчас не поднимется,
            // а серверы ложно считались бы «не поднявшимися». Откладываем проверку до
            // следующего такта — когда чужой VPN выключат, она пройдёт сама.
            // Пауза после отказа TUN нужна и для случая, когда ConnectivityManager не видит
            // чужую VPN-сеть (приложение исключено из VPN) — чтобы не дёргать службу каждую минуту.
            if (OtherVpnBlocked(context))
            {
                NoteOtherVpnDeferred();
                return;
            }

            // Туннель поднимается для проверки отсева, а не для пользователя:
            // health-check/подтверждение подключения не должны его перехватывать
            // и пересобирать конфиг под выбранный сервер.
            TunnelService.BeginTestTunnel();

            // Первыми берём те, что давно не пробовали: иначе каждый запуск проверял бы
            // одни и те же 4 верхние записи отсева, а остальные не проверялись бы никогда.
            var items = RejectedNodeStore.Load()
                .OrderBy(item => item.NodeData.TriedAtUtc ?? DateTime.MinValue)
                .ThenByDescending(item => item.RejectedAtUtc)
                .Take(MaxChecks)
                .ToList();
            var loopDone = true;
            foreach (var item in items)
            {
                if (token.IsCancellationRequested ||
                    IsUserConnectActive ||
                    BlockedByTunBypass ||
                    TunnelService.IsBypassMode ||
                    TunnelService.State != TunnelState.Stopped ||
                    CoreRuntime.IsRunning ||
                    OtherVpnBlocked(context))
                {
                    loopDone = false;
                    break;
                }

                var node = item.Node;
                var tunnel = settings.Clone();
                tunnel.TunnelMode = TunnelMode.Tun;
                tunnel.OnlySelectedApps = false;
                tunnel.AppRouteMode = AppRouteMode.All;
                tunnel.AppList = string.Empty;

                // DNS — явный UDP, как в обычном VPN-подключении (NodeStore.BuildConfig):
                // через прокси DNS даёт «DNS query loopback» у серверов с доменным адресом,
                // и автоподключение отсева всегда оставляло их «запрос не прошёл».
                // Конфиг проверяем до запуска: несовместимый сервер из отсева не должен
                // ронять автоподключение и оставлять на главном экране «Не удалось
                // запустить ядро» (26.12.2026).
                string config;
                try
                {
                    config = SingBoxConfigBuilder.Build(
                        new[] { node },
                        node.Tag,
                        CoreRuntime.MixedPort,
                        CoreRuntime.ApiPort,
                        CoreRuntime.ApiSecret,
                        tunnel,
                        dnsThroughProxy: false,
                        explicitDns: true);
                    Libbox.LibboxCore.CheckConfig(config);
                }
                catch (Exception invalid)
                {
                    node.TriedAtUtc = DateTime.UtcNow;
                    var storedInvalid = RejectedNodeStore.Load();
                    var invalidEntry = storedInvalid.FirstOrDefault(candidate =>
                        candidate.Node.Id.Equals(node.Id, StringComparison.OrdinalIgnoreCase));
                    if (invalidEntry is not null)
                    {
                        invalidEntry.Node = node;
                        invalidEntry.NodeData = RejectedNode.ToCached(node);
                        invalidEntry.Reason = "несовместим с ядром sing-box";
                        RejectedNodeStore.Save(storedInvalid);
                    }

                    AppLog.Write("nodes",
                        $"Автоподключение отсева: «{node.Name}» пропущен — ядро не принимает конфиг: " +
                        invalid.Message);
                    continue;
                }

                if (token.IsCancellationRequested || IsUserConnectActive)
                {
                    loopDone = false;
                    break;
                }

                NodeStore.Select(node, persist: false);
                testNode = node;
                testNodeId = node.Id;
                VpnStarter.Start(context, config);
                var started = await WaitForStateAsync(
                    TunnelState.Running, TimeSpan.FromSeconds(25), token).ConfigureAwait(false);
                // «Наш ли туннель» — по флагу тестового туннеля, а не по Selected:
                // параллельный ApplyPendingResults мог выбрать другой (лучший) сервер,
                // и тогда тестовый туннель оставался поднятым навсегда, потому что
                // Stop ниже не вызывался (а health-check при _testTunnel не работает).
                var stillOurs = TunnelService.IsTestTunnel;
                if (token.IsCancellationRequested || BlockedByTunBypass)
                {
                    // Нас прервали ради подбора TUN-обхода: тестовый туннель закроет finally.
                    loopDone = false;
                    break;
                }

                // TUN не создан (слот VPN занят чужим приложением или нет разрешения) —
                // это не провал сервера: попытку не записываем, вернёмся позже.
                if (!started && (VpnStarter.IsOtherVpnActive(context) || TunnelService.LastTunDenied))
                {
                    _otherVpnRetryUtc = DateTime.UtcNow.AddMinutes(5);
                    NoteOtherVpnDeferred();
                    loopDone = false;
                    break;
                }

                if (!started)
                {
                    // Туннель не поднялся и не из-за чужого VPN/отказа TUN: скорее всего,
                    // пользователь сам остановил тестовый туннель или запуск прервался.
                    // Не записываем это как провал сервера и не продолжаем цикл.
                    loopDone = false;
                    break;
                }

                // Слот свободен — в следующий раз снова пробуем без пауз.
                _otherVpnDeferred = false;
                _otherVpnRetryUtc = DateTime.MinValue;

                // Поднятый VPN — ещё не доказательство: запрос через туннель должен
                // вернуть ответ. Только тогда сервер действительно рабочий.
                var hasTraffic = started && stillOurs &&
                                 await HasRealTrafficAsync(node, token).ConfigureAwait(false);
                if (token.IsCancellationRequested || BlockedByTunBypass)
                {
                    loopDone = false;
                    break;
                }

                if (hasTraffic)
                {
                    node.Status = NodeStatus.Working;
                    node.FailCount = 0;
                    // Свежая отметка проверки — иначе IsCountable не засчитает сервер
                    // в «рабочих» (последний успех старше часа).
                    node.CheckedAtUtc = DateTime.UtcNow;
                    node.LastSeenUtc = DateTime.UtcNow;
                    NodeStore.RestoreRejected(new[] { node });
                    AppLog.Write("nodes",
                        $"Автоподключение отсева: «{node.Name}» ответил через туннель — возвращён в рабочие");
                }
                else
                {
                    var stored = RejectedNodeStore.Load();
                    var entry = stored.FirstOrDefault(candidate =>
                        candidate.Node.Id.Equals(node.Id, StringComparison.OrdinalIgnoreCase));
                    if (entry is not null)
                    {
                        // Время попытки — и в самом узле: RejectedNodeStore.Save пересобирает
                        // NodeData из item.Node, и без этого отметка о попытке не сохранялась,
                        // поэтому каждый запуск снова брал одни и те же 4 записи.
                        node.TriedAtUtc = DateTime.UtcNow;
                        item.Node = node;
                        entry.Node = node;
                        entry.NodeData = RejectedNode.ToCached(node);
                        entry.Reason = started
                            ? "трафик через туннель не прошёл"
                            : "не поднялся при автоподключении";
                        RejectedNodeStore.Save(stored);
                    }

                    AppLog.Write("nodes", started
                        ? $"Автоподключение отсева: «{node.Name}» поднялся, но запрос не прошёл — оставлен"
                        : $"Автоподключение отсева: «{node.Name}» не поднялся — оставлен");
                }

                // Останавливаем только свой VPN: если пользователь успел переключиться,
                // его подключение не трогаем.
                if (stillOurs)
                {
                    VpnStarter.StopTestTunnel(context);
                    await WaitForStateAsync(
                        TunnelState.Stopped, TimeSpan.FromSeconds(12), CancellationToken.None).ConfigureAwait(false);
                }

                testNode = null;
            }

            completed = loopDone;
        }
        catch (Exception exception)
        {
            AppLog.Write("nodes", "Автоподключение отсева не удалось", exception);
        }
        finally
        {
            // Гасим тестовый туннель, если он ещё наш (флаг IsTestTunnel): пользовательский
            // запуск перед стартом вызывает EndTestTunnel, поэтому его туннель не трогаем.
            // Проверяем именно флаг, а не Selected/testNode: выбор мог сменить
            // ApplyPendingResults, а tuntest остался поднятым и блокировал health-check.
            if (TunnelService.State != TunnelState.Stopped && TunnelService.IsTestTunnel)
            {
                VpnStarter.StopTestTunnel(context);
                await WaitForStateAsync(
                    TunnelState.Stopped, TimeSpan.FromSeconds(12), CancellationToken.None).ConfigureAwait(false);
            }

            TunnelService.EndTestTunnel();

            // Возвращаем прежний выбор, только если его никто не менял (Selected всё ещё
            // наш тестовый сервер). Иначе не затираем лучший сервер, выбранный фоновой
            // проверкой (ApplyPendingResults) во время тестового туннеля.
            // Если до проверки выбора не было — очищаем его, иначе отвергнутый
            // тестовый сервер остался бы Selected и мог попасть в конфиг автозапуска.
            if (testNodeId is not null &&
                string.Equals(NodeStore.Selected?.Id, testNodeId, StringComparison.OrdinalIgnoreCase))
            {
                if (previous is not null)
                {
                    NodeStore.Select(previous, persist: false);
                }
                else
                {
                    NodeStore.ClearSelection();
                }
            }

            NodeStore.PersistenceSuppressed = suppressBefore;
            lock (CancelGate)
            {
                if (ReferenceEquals(_runCts, cts))
                {
                    _runCts = null;
                }
            }

            cts.Dispose();
            Volatile.Write(ref _running, 0);
            // «Проверено» ставим после проверок, а не в начале: ранний выход
            // (чужой VPN, автоматика выключена) не должен навсегда отключать
            // проверку до перезапуска приложения.
            if (completed)
            {
                _otherVpnDeferred = false;
                Interlocked.Exchange(ref _done, 1);
            }
        }
    }

    /// <summary>
    /// Слот VPN занят чужим приложением: либо видна его VPN-сеть, либо недавно наш
    /// TUN не создался (после чего выдерживаем паузу, чтобы не дёргать службу каждый такт).
    /// </summary>
    private static bool OtherVpnBlocked(Android.Content.Context context) =>
        VpnStarter.IsOtherVpnActive(context) || DateTime.UtcNow < _otherVpnRetryUtc;

    private static void NoteOtherVpnDeferred()
    {
        if (_otherVpnDeferred)
        {
            return;
        }

        _otherVpnDeferred = true;
        AppLog.Write("nodes",
            "Автоподключение отсева отложено: подключение VPN занято другим приложением");
    }

    /// <summary>
    /// Настоящий запрос через поднятый туннель. Clash API просит ядро соединиться
    /// с тестовым адресом через конкретный outbound — это и есть подтверждение,
    /// что сервер не только «поднял TUN», но и пропускает трафик.
    /// </summary>
    private static async Task<bool> HasRealTrafficAsync(ProxyNode node, CancellationToken cancellationToken)
    {
        try
        {
            using var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (cancellationToken.IsCancellationRequested ||
                    IsUserConnectActive ||
                    BlockedByTunBypass)
                {
                    return false;
                }

                if (await api.TestDelayAsync(node.Tag, 5000, cancellationToken)
                        .ConfigureAwait(false) is not null)
                {
                    return true;
                }

                await Task.Delay(700, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Подбор TUN-обхода прервал фоновую проверку.
        }
        catch (Exception exception)
        {
            AppLog.Write("nodes", "Проверка трафика отсева не удалась", exception);
        }

        return false;
    }

    private static async Task<bool> WaitForStateAsync(
        TunnelState state, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + timeout;
        var seenActive = false;
        while (DateTime.UtcNow < until)
        {
            var nowState = TunnelService.State;
            if (nowState == state)
            {
                return true;
            }

            if (nowState is TunnelState.Starting or TunnelState.Running)
            {
                seenActive = true;
            }

            // Служба уже упала: TUN не создан (чужой VPN/нет разрешения) или
            // поднятый тестовый туннель был остановлен пользователем — не ждём таймаут.
            if (state == TunnelState.Running &&
                nowState == TunnelState.Stopped &&
                (TunnelService.LastTunDenied || seenActive))
            {
                return false;
            }

            if (cancellationToken.IsCancellationRequested || IsUserConnectActive)
            {
                return false;
            }

            await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
        }

        return TunnelService.State == state;
    }
}
