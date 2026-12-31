namespace VieNLink.Mobile;

internal static partial class NodeStore
{
    /// <summary>
    /// Сервер, который прямо сейчас реально открывает сайт. Кэш мог устареть (сервер умер,
    /// пока телефон лежал), поэтому перед подключением проверяем всех кандидатов сервиса
    /// одной партией в :probe и берём первый живой. Так значок сервиса и результат кнопки
    /// сходятся за одно нажатие: не открывшиеся серверы сразу перестают считаться рабочими.
    /// Возвращает null, если живых нет.
    /// </summary>
    public static async Task<ProxyNode?> PickVerifiedAsync(
        QuickService? service,
        ProxyNode? preferred,
        IProgress<string>? progress,
        CancellationToken cancellationToken,
        string? avoidId = null)
    {
        await Task.Run(() => EnsureLoaded(), cancellationToken);
        var onlyMine = Settings.ConnectOnlyMine;
        var selectionMinutes = ProbeProfile.SelectionFreshMinutes;

        // Свежий сервер (проверен в пределах окна 15 минут при 10-минутном фоне)
        // подключаем сразу — без ожидания :probe: это и есть быстрое подключение
        // при открытии. Живость всё равно подтверждает health-check через туннель.
        // Старый кэш (старше окна, в том числе из стартового окна показа) вслепую
        // НЕ подключаем: раньше именно так приложение подключалось к давно
        // умершему «рабочему» серверу и он не работал.
        if (service is { } wantedFast)
        {
            var fresh = PickForService(wantedFast, avoidId);
            if (fresh is not null &&
                NodeAvailability.IsUsable(fresh, selectionMinutes, onlyMine, DateTime.UtcNow))
            {
                Select(fresh);
                progress?.Report($"Сервер выбран · {fresh.DisplayDelay}");
                return fresh;
            }
        }

        // Снимок и отбор кандидатов — в фоне: сортировка тысяч серверов на UI-потоке
        // давала ANR при нажатии кнопок сервисов.
        var unique = await Task.Run(() =>
        {
            var candidates = new List<ProxyNode>();
            if (preferred is not null &&
                !preferred.Id.Equals(avoidId ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                (!onlyMine || preferred.IsMine) &&
                (service is null || OpenedFor(preferred, service.Value)))
            {
                candidates.Add(preferred);
            }

            if (service is { } wanted)
            {
                var picked = PickForService(wanted, avoidId);
                if (picked is not null)
                {
                    candidates.Add(picked);
                }

                var any = PickAnyForService(wanted, avoidId);
                if (any is not null)
                {
                    candidates.Add(any);
                }

                // Для конкретного сервиса не подставляем серверы без его доступа:
                // иначе кнопка Telegram подключила бы сервер, где Telegram не открывается.
                var wantedKey = ServiceKey(wanted);
                var now = DateTime.UtcNow;
                candidates.AddRange(_snapshot
                    .Where(node => (avoidId is null ||
                                    !node.Id.Equals(avoidId, StringComparison.OrdinalIgnoreCase)) &&
                                   NodeAvailability.IsWorkingResult(node, onlyMine) &&
                                   OpenedFor(node, wanted))
                    .OrderByDescending(node => NodeAvailability.IsUsable(
                        node, selectionMinutes, onlyMine, now) ? 1 : 0)
                    .ThenByDescending(node => NodeRanking.ServiceQualityStars(node, wantedKey))
                    .ThenBy(node => node.DelayMs ?? int.MaxValue)
                    .ThenByDescending(node => node.OpenDomains)
                    .Take(8));
            }
            else
            {
                candidates.AddRange(RankedVerified()
                    .Where(node => avoidId is null ||
                                   !node.Id.Equals(avoidId, StringComparison.OrdinalIgnoreCase))
                    .Take(4));
            }

            return candidates
                .GroupBy(node => node.Id, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Take(8)
                .ToList();
        }, cancellationToken);

        if (unique.Count == 0)
        {
            // Счётчик сервиса мог показывать серверы, но среди «рабочих» кандидатов
            // никого не оказалось: берём любой рабочий с доступом к сервису.
            var any = service is { } wantedAny ? PickAnyForService(wantedAny, avoidId) : null;
            if (any is not null)
            {
                Select(any);
            }

            return any;
        }

        if (TunnelService.IsBypassMode)
        {
            // В TUN-обходе проверка серверов недоступна: берём как есть.
            Select(unique[0]);
            return unique[0];
        }

        ProxyNode? PickFallback()
        {
            var fallback = service is { } wantedFallback
                ? PickForService(wantedFallback, avoidId) ?? PickAnyForService(wantedFallback, avoidId)
                : Selected;
            if (fallback is not null)
            {
                Select(fallback);
            }

            return fallback;
        }

        progress?.Report("Проверяю сервер перед подключением…");
        var verifyStartedUtc = DateTime.UtcNow;
        // Быстрая проверка перед подключением — только выбранный сервис, без 18 доменов
        // и с небольшим числом кандидатов. Не ждём минутами: :probe мог быть занят
        // фоновой партией, поэтому через 9 секунд подключаемся к лучшему готовому,
        // а живость подтвердит health-check через туннель. Проверка доработает в фоне.
        var onlyService = service is { } wantedService ? ServiceKey(wantedService) : null;
        var runTask = ProbeClient.RunAsync(
            unique, cancellationToken, fullDomains: false, onlyService: onlyService);
        var finished = await Task.WhenAny(runTask, Task.Delay(TimeSpan.FromSeconds(9), cancellationToken))
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (finished != runTask)
        {
            _ = runTask.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
            progress?.Report("Подключаюсь к лучшему доступному серверу…");
            return PickFallback();
        }

        var summary = await runTask.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (summary.Error is not null && summary.Tested == 0)
        {
            if (string.Equals(summary.Error, ProbeClient.StoppedError, StringComparison.Ordinal))
            {
                // Поиск остановлен пользователем: не подставляем сервер в обход решения.
                return null;
            }

            // Проверка занята фоновой партией: она могла уже перепроверять эти же
            // серверы — подождём до 3 секунд, не появится ли свежий доступный сервер
            // сервиса, и только потом берём готовый по счётчику.
            if (string.Equals(summary.Error, ProbeClient.BusyError, StringComparison.Ordinal) &&
                service is { } wantedBusy)
            {
                for (var attempt = 0; attempt < 6 && ProbeClient.IsRunning; attempt++)
                {
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                    var ready = PickForService(wantedBusy, avoidId);
                    if (ready is not null &&
                        NodeAvailability.IsUsable(ready, selectionMinutes, onlyMine, DateTime.UtcNow))
                    {
                        Select(ready);
                        progress?.Report($"Сервер выбран · {ready.DisplayDelay}");
                        return ready;
                    }
                }
            }

            return PickFallback();
        }

        var now = DateTime.UtcNow;
        foreach (var node in unique)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!NodeAvailability.IsUsable(node, selectionMinutes, onlyMine, now))
            {
                continue;
            }

            // Берём только реально проверенный сейчас сервер: пропущенный :probe
            // (несовместимый outbound) не должен выбираться по старой отметке.
            if (node.CheckedAtUtc is not { } checkedAt || checkedAt < verifyStartedUtc)
            {
                continue;
            }

            if (service is { } wanted && !OpenedFor(node, wanted))
            {
                continue;
            }

            Select(node);
            return node;
        }

        // Проверенные кандидаты не открыли сервис: новый поиск запустит вызывающий
        // (FindNodeForServiceAsync), а не подставим заведомо мёртвый старый кэш.
        progress?.Report("Подбираю другой сервер…");
        return null;
    }

    /// <summary>
    /// Готовый конфиг TUN для VPN-службы: все живые серверы в selector, выбранный — по умолчанию.
    /// <paramref name="preferWorking"/> — для автозапуска после загрузки: человек сервер не
    /// выбирает, поэтому вместо прежнего (возможно, уже мёртвого) берём проверенный рабочий.
    /// null и текст ошибки — если подключать нечего.
    /// </summary>
    public static string? BuildTunnelConfig(
        out string? error,
        bool preferWorking = false,
        QuickService? preferService = null,
        Func<ProxyNode, bool>? filter = null)
    {
        EnsureLoaded();

        var selected = Selected;

        // Автозапуск: прежний выбор мог умереть, пока телефон был выключен. Рабочим
        // считаем только сервер с задержкой и без провалов; иначе оставляем как есть.
        // filter нужен health-check: при пересборке после провала не выбирать снова
        // серверы, которые уже не ответили в этой попытке подключения.
        if (preferWorking)
        {
            var auto = PickAutoNode(selected, preferService, filter);
            if (auto is not null && (selected is null || auto.Id != selected.Id))
            {
                AppLog.Write("android", "Автоподключение: выбран рабочий сервер " + auto.Name);
                Select(auto);
                selected = auto;
            }
        }

        // В конфиг туннеля попадают только проверенные рабочие серверы: непроверенные
        // и провалившиеся в списке рабочих не участвуют (их проверяет :probe скрыто).
        // Раньше сюда шли все не-Dead, включая непроверенные, — один битый outbound
        // валил запуск всего ядра (decode key: illegal base64), а в селекторе
        // оказывались серверы, которые никто не проверял (25.12.2026).
        // Заодно отбрасываем серверы с заведомо невалидным outbound'ом (мусорный ключ
        // Shadowsocks 2022 / Reality из старого кэша): они не должны занимать места лимита.
        var ordered = OrderForConfig(_snapshot)
            .Where(node => node.Status == NodeStatus.Working && node.FailCount <= 0 &&
                           LinkParser.TryNormalizeOutbound(node.OutboundJson, out _))
            .ToList();
        if (Settings.ConnectOnlyMine)
        {
            ordered = ordered.Where(node => node.IsMine).ToList();
        }

        if (selected is not null && selected.Status == NodeStatus.Working &&
            LinkParser.TryNormalizeOutbound(selected.OutboundJson, out _) &&
            ordered.All(node => node.Id != selected.Id) &&
            (!Settings.ConnectOnlyMine || selected.IsMine))
        {
            ordered.Insert(0, selected);
        }

        if (ordered.Count == 0)
        {
            error = Settings.ConnectOnlyMine
                ? "Нет рабочих серверов в личных подписках: добавьте свою подписку или выключите «Только мои»"
                : "Нет проверенных рабочих серверов: обновите источники и нажмите «Проверить»";
            return null;
        }

        var cap = Math.Min(Math.Max(1, Settings.MaxNodesInConfig), MobileMaxNodesInConfig);
        // Защита от повторов: в конфиг не попадают два сервера с одинаковым outbound'ом (тегом).
        var candidates = ordered
            .DistinctBy(node => node.Tag, StringComparer.OrdinalIgnoreCase)
            .Take(cap)
            .ToList();

        // Выбранный сервер обязан попасть в конфиг, даже если рейтинг вытеснил его за лимит.
        if (selected is not null && candidates.All(node => node.Id != selected.Id) &&
            LinkParser.TryNormalizeOutbound(selected.OutboundJson, out _) &&
            (!Settings.ConnectOnlyVerified || NodeAvailability.HasSuccess(selected)) &&
            (!Settings.ConnectOnlyMine || selected.IsMine))
        {
            candidates.Insert(0, selected);
        }

        var settings = Settings.Clone();
        settings.TunnelMode = TunnelMode.Tun;
        // На Android приложения разделяет VpnService (split-tunnel), а не process_name
        // из Windows-настроек: чужие имена процессов иначе увели бы весь трафик напрямую.
        settings.OnlySelectedApps = false;
        settings.AppRouteMode = AppRouteMode.All;
        settings.AppList = string.Empty;

        string BuildConfig(List<ProxyNode> list)
        {
            var tag = selected is not null && list.Any(node => node.Id == selected.Id)
                ? selected.Tag
                : list[0].Tag;
            return SingBoxConfigBuilder.Build(
                list,
                tag,
                CoreRuntime.MixedPort,
                CoreRuntime.ApiPort,
                CoreRuntime.ApiSecret,
                settings,
                // DNS напрямую (77.88.8.8, 1.1.1.1; ipv4_only) на всех устройствах.
                // Через прокси DNS работает нестабильно: часть CDN-имён (i.ytimg.com,
                // yt3.ggpht.com) перестаёт открываться, и YouTube показывает ленту без картинок.
                // Прямой UDP-DNS проверен на ТВ (Zona, видео) и в пробном ядре.
                dnsThroughProxy: false,
                explicitDns: true);
        }

        try
        {
            error = null;
            var config = BuildConfig(candidates);
            if (CoreAcceptsConfig(config))
            {
                return config;
            }

            // На ПК при отказе sing-box конфиг делят пополам и выбрасывают несовместимые
            // серверы (ProxyManager.FilterBrokenNodesAsync). На Android такой страховки
            // не было: один сервер, который ядро не принимает (не только ключ — любой
            // неподдерживаемый outbound), ронял запуск VPN целиком.
            AppLog.Write("android", "Конфиг не прошёл проверку ядра — исключаю несовместимые серверы");
            candidates = FilterIncompatible(candidates, settings);
            if (candidates.Count == 0)
            {
                error = "Ядро не принимает ни один сервер из списка: обновите источники и проверьте серверы";
                return null;
            }

            // После фильтрации обязательно проверяем итоговый конфиг ещё раз: раньше он
            // возвращался без проверки, и ошибка, проявлявшаяся только при объединении
            // партий (например, дубль тега outbound), снова роняла запуск ядра в службе
            // («Не удалось запустить ядро»). Лучше честная ошибка здесь, чем запуск
            // заведомо отклонённого ядра.
            var filteredConfig = BuildConfig(candidates);
            if (CoreAcceptsConfig(filteredConfig, out var filteredError))
            {
                return filteredConfig;
            }

            error = "Ядро не принимает собранный конфиг: " + filteredError;
            AppLog.Write("android", "Итоговый конфиг после фильтрации не прошёл проверку: " + filteredError);
            return null;
        }
        catch (InvalidOperationException exception)
        {
            error = exception.Message;
            return null;
        }
    }

    /// <summary>Принимает ли ядро конфиг целиком (тот же Libbox.CheckConfig, что в TunnelService).</summary>
    private static bool CoreAcceptsConfig(string configJson, out string? error)
    {
        try
        {
            Libbox.LibboxCore.CheckConfig(configJson);
            error = null;
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            AppLog.Write("android", "Проверка конфига ядром: " + exception.Message);
            return false;
        }
    }

    private static bool CoreAcceptsConfig(string configJson) => CoreAcceptsConfig(configJson, out _);

    /// <summary>
    /// Ищет серверы, из-за которых sing-box не принимает конфиг, делением списка пополам —
    /// копия <c>ProxyManager.FilterBrokenNodesAsync</c> для Android (телефон и ТВ).
    /// Вызывается только когда обычный конфиг уже не прошёл проверку. Общая также для
    /// пакетной проверки серверов (:probe/NodeTester): один несовместимый сервер не
    /// должен валить всю партию.
    /// </summary>
    internal static List<ProxyNode> FilterIncompatible(List<ProxyNode> candidates, AppSettings settings)
    {
        var result = new List<ProxyNode>(candidates.Count);
        var queue = new Queue<List<ProxyNode>>();
        queue.Enqueue(candidates);
        var checks = 0;
        while (queue.Count > 0 && checks < 80)
        {
            var batch = queue.Dequeue();
            if (batch.Count == 0)
            {
                continue;
            }

            string json;
            try
            {
                json = SingBoxConfigBuilder.Build(
                    batch,
                    batch[0].Tag,
                    CoreRuntime.MixedPort,
                    CoreRuntime.ApiPort,
                    CoreRuntime.ApiSecret,
                    settings,
                    dnsThroughProxy: false,
                    explicitDns: true);
            }
            catch (InvalidOperationException)
            {
                // В партии не осталось ни одного валидного outbound'а.
                continue;
            }

            checks++;
            if (CoreAcceptsConfig(json))
            {
                result.AddRange(batch);
                continue;
            }

            if (batch.Count == 1)
            {
                AppLog.Write("android", "Сервер исключён из конфига: " + batch[0].Name);
                continue;
            }

            var half = batch.Count / 2;
            queue.Enqueue(batch.Take(half).ToList());
            queue.Enqueue(batch.Skip(half).ToList());
        }

        AppLog.Write("android",
            $"Проверок конфига: {checks}, осталось серверов {result.Count} из {candidates.Count}");
        return result;
    }
}
