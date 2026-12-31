namespace VieNLink.Mobile;

internal static partial class NodeStore
{
    /// <summary>Как часто можно переписывать кэш непроверенных: он большой, а статусы не меняются.</summary>
    private static readonly TimeSpan PoolSaveInterval = TimeSpan.FromMinutes(5);

    /// <summary>Минимальный шаг записи кучи после удаления мёртвых: не чаще раза в минуту.</summary>
    private static readonly TimeSpan PoolDirtyInterval = TimeSpan.FromSeconds(60);

    private static DateTime _lastPoolSaveUtc = DateTime.MinValue;

    private static volatile bool _poolDirty;

    /// <summary>Добавляет сервер, введённый вручную, и возвращает его Id.</summary>
    public static string? AddManual(ProxyNode node)
    {
        // Введённый вручную сервер — «мой»: иначе при включённом «Только мои»
        // он не попадал бы в конфиг, хотя пользователь добавил его сам.
        node.IsMine = true;
        Merge(new[] { node });
        return node.Id;
    }

    /// <summary>
    /// Добавляет сразу несколько серверов (например, перенос рабочих с ПК) одним
    /// сохранением кэша: по одному Merge переписывал бы весь пул на каждый сервер.
    /// Все серверы помечаются «моими» — так они не вытесняются лимитом и проверяются первыми.
    /// </summary>
    public static int AddManualBatch(IReadOnlyCollection<ProxyNode> nodes)
    {
        if (nodes.Count == 0)
        {
            return 0;
        }

        foreach (var node in nodes)
        {
            node.IsMine = true;
        }

        Merge(nodes);
        return nodes.Count;
    }

    /// <summary>Добавляет источник или одиночную ссылку. Возвращает сообщение для интерфейса.</summary>
    public static string AddSource(string input, string? name, bool mine)
    {
        var url = (input ?? string.Empty).Trim();
        if (url.Length == 0)
        {
            return "Укажите ссылку на подписку или на сервер";
        }

        // Happ умеет импортировать подписку ссылкой happ://add/… — поддержим тот же формат.
        if (url.StartsWith("happ://add/", StringComparison.OrdinalIgnoreCase))
        {
            var payload = Uri.UnescapeDataString(url["happ://add/".Length..]);
            if (!payload.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                Base64Util.TryDecode(payload, out var decoded) &&
                decoded.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                payload = decoded.Trim();
            }

            url = payload;
        }

        lock (Gate)
        {
            EnsureLoaded();

            var scheme = url.Contains("://", StringComparison.Ordinal)
                ? url[..url.IndexOf("://", StringComparison.Ordinal)].ToLowerInvariant()
                : string.Empty;

            if (scheme is "vless" or "vmess" or "trojan" or "ss" or "hysteria2" or "hy2")
            {
                var nodeName = string.IsNullOrWhiteSpace(name) ? "Мой сервер" : name.Trim();
                var single = new SourceDefinition
                {
                    Name = nodeName,
                    Url = url,
                    Kind = SourceKind.SingleLink,
                    IsMine = mine,
                };
                Sources.Add(single);
                NodeSourceService.SaveSources(Sources);
                return "Добавлен сервер: " + nodeName;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "http" && uri.Scheme != "https"))
            {
                return "Нужна ссылка http(s) на подписку, список или канал t.me/s/…";
            }

            if (SourceBlacklist.IsBlockedUrl(url, out var blockedSource) && !mine)
            {
                return "Источник в чёрном списке (" + (blockedSource?.Reason ?? "blocked") +
                       "). Если это ошибка, добавьте его как «мою» подписку.";
            }

            if (mine)
            {
                // Пользователь явно добавляет источник как свой: снимаем мягкую блокировку,
                // иначе он не сможет вернуть нужный список.
                SourceBlacklist.Unblock(new SourceDefinition { Url = url });
            }

            if (Sources.Any(source => source.Url.Equals(url, StringComparison.OrdinalIgnoreCase)))
            {
                return "Такой источник уже добавлен";
            }

            var sourceName = name?.Trim() ?? string.Empty;
            if (sourceName.Length == 0)
            {
                sourceName = uri.Host.Equals("t.me", StringComparison.OrdinalIgnoreCase)
                    ? "Telegram " + uri.AbsolutePath.Trim('/')
                    : uri.Host;
            }

            Sources.Add(new SourceDefinition
            {
                Name = sourceName,
                Url = url,
                Kind = SourceKinds.Classify(url),
                IsMine = mine,
            });

            NodeSourceService.SaveSources(Sources);
            return "Источник добавлен: " + sourceName;
        }
    }

    public static void RemoveSource(SourceDefinition source)
    {
        lock (Gate)
        {
            Sources.Remove(source);
            NodeSourceService.SaveSources(Sources);
        }
    }

    public static void SetSourceEnabled(SourceDefinition source, bool enabled)
    {
        lock (Gate)
        {
            source.Enabled = enabled;
            NodeSourceService.SaveSources(Sources);
        }
    }

    /// <summary>Загружает только один источник (например, сразу после добавления).</summary>
    public static async Task<string> ImportSourceAsync(
        SourceDefinition source,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        EnsureLoaded();

        FetchOutcome outcome;
        try
        {
            outcome = await NodeSourceService.FetchAsync(source, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Ошибка одного источника не должна ронять импорт: записываем её в источник.
            outcome = new FetchOutcome { Source = source, Error = exception.Message };
            AppLog.Write("sources", $"Источник «{source.Name}»: ошибка загрузки", exception);
        }

        source.LastCheckedUtc = DateTime.UtcNow;
        source.LastError = outcome.Error;
        source.LastNodeCount = outcome.Nodes.Count;

        var selectedCount = 0;
        if (outcome.Nodes.Count > 0)
        {
            // Не копим десятки тысяч из одного большого списка: берём порцию под
            // свободные места лимита, её и проверяет планировщик.
            var before = Snapshot();
            var workingBefore = before.Count(node => node.Status == NodeStatus.Working);
            var importLimit = Math.Max(1, Settings.MaxTotalNodes - workingBefore);
            var selected = outcome.Nodes.Count > importLimit
                ? NodeFailover.LimitCollected(outcome.Nodes, importLimit,
                    NodeSourceStats.WorkingBySource(before))
                : outcome.Nodes;
            selectedCount = selected.Count;
            Merge(selected);
        }

        lock (Gate)
        {
            NodeSourceService.SaveSources(Sources);
        }

        var message = outcome.Error is null
            ? (selectedCount > 0 && selectedCount < outcome.Nodes.Count
                ? $"{source.Name}: отобрано {selectedCount} из {outcome.Nodes.Count} серверов (лимит списка)"
                : $"{source.Name}: {outcome.Nodes.Count} серверов")
            : $"{source.Name}: ошибка — {outcome.Error}";
        progress?.Report(message);
        return message;
    }

    /// <summary>Полное обновление всех включённых источников.</summary>
    public static async Task<string> RefreshAsync(
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        EnsureLoaded();

        // Не копим десятки тысяч: из всего собранного отбираем порцию под свободные
        // места лимита (занятые рабочими и личными/LAN не трогаем), и её же сразу
        // проверяем. Старые непроверенные из прошлого списка заменяются этой порцией,
        // как на ПК, а не смешиваются с ней.
        var before = Snapshot();
        var workingBefore = before.Count(node => node.Status == NodeStatus.Working);
        var privateBefore = before.Count(node => node.Status != NodeStatus.Working && IsPinned(node));
        var collectLimit = Math.Max(1, Settings.MaxTotalNodes - workingBefore - privateBefore);
        var collected = await NodeSourceService
            .CollectAsync(Sources, progress, cancellationToken, null, Settings.SourceFreshnessHours,
                collectLimit, before)
            .ConfigureAwait(false);

        // Источники без даты публикации больше не нужны — убираем из списка.
        if (collected.SourcesToRemove.Count > 0)
        {
            lock (Gate)
            {
                foreach (var source in collected.SourcesToRemove)
                {
                    Sources.Remove(source);
                }
            }
        }

        // «Бесплодные» источники (давние, ноль рабочих) отключаем — карантин, не удаление.
        if (collected.SourcesToDisable.Count > 0)
        {
            foreach (var source in collected.SourcesToDisable)
            {
                source.Enabled = false;
            }
        }

        var kept = ReplaceFromCollected(collected.Nodes);

        lock (Gate)
        {
            NodeSourceService.SaveSources(Sources);
        }

        var working = kept.Count(node => node.Status == NodeStatus.Working);
        var summary = $"Источники: загружено {kept.Length} серверов (из {collected.CollectedCount} " +
                      $"собранных отобрано {kept.Length}, лимит {Settings.MaxTotalNodes}), рабочих {working}";
        AppLog.Write("sources", summary);
        progress?.Report(summary);
        return summary;
    }

    /// <summary>
    /// Подрезает список до текущего <see cref="AppSettings.MaxTotalNodes"/> сразу после
    /// изменения лимита, не дожидаясь обновления источников. Возвращает число удалённых.
    /// </summary>
    public static int TrimToLimit()
    {
        int removed;
        lock (Gate)
        {
            EnsureLoaded();
            var (trimmed, dropped) = NodeLimits.Trim(Nodes, Settings.MaxTotalNodes);
            removed = dropped;
            if (removed <= 0)
            {
                return 0;
            }

            Nodes.Clear();
            Nodes.AddRange(trimmed);
            _selected = null;
            _snapshot = Nodes.ToArray();
            InvalidateCounts();
            MarkPoolDirty();
        }

        var left = _snapshot.Length;
        SaveNodes(force: true);
        AppLog.Write("nodes", $"Лимит списка: удалено {removed}, осталось {left}");
        return removed;
    }

    /// <summary>Убирает весь кэш серверов (источники остаются).</summary>
    public static int ClearCache()
    {
        int removed;
        lock (Gate)
        {
            EnsureLoaded();
            removed = Nodes.Count;
            Nodes.Clear();
            _snapshot = Array.Empty<ProxyNode>();
            InvalidateCounts();
            _selectedId = null;
            _selected = null;
            MarkPoolDirty();
            // Удаляем и сам кэш, и резервную копию: иначе следующее чтение
            // восстановило бы только что очищенные серверы из nodes.json.bak.
            foreach (var path in new[]
                     {
                         SelectedPath,
                         AppPaths.NodesPath, AppPaths.NodesPath + ".bak",
                         AppPaths.WorkingNodesPath, AppPaths.WorkingNodesPath + ".bak",
                     })
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch (IOException)
                {
                    // Файл освободится при следующем запуске.
                }
            }
        }

        return removed;
    }

    /// <summary>
    /// Сохраняет серверы: рабочие — в отдельный маленький файл после каждой проверки,
    /// кучу непроверенных — в общий кэш, но не чаще раза в несколько минут.
    /// Так проверка не переписывает каждый раз тысячи записей.
    /// </summary>
    public static void SaveNodes(bool force = false)
    {
        // Блокировка на весь проход чтение+запись: автозапись списка рабочих (после проверки)
        // и ручное добавление сервера (Merge → SaveNodes) иначе могли перезаписать друг друга —
        // одна ветка читает снимок, пока другая уже обновила список, и пишет поверх более свежих
        // данных. Тот же замок Gate, что защищает обновления _snapshot, даёт согласованный снимок.
        lock (Gate)
        {
            var snapshot = _snapshot;
            var working = new List<ProxyNode>();
            var pool = new List<ProxyNode>();
            foreach (var node in snapshot)
            {
                if (node.Status == NodeStatus.Working)
                {
                    working.Add(node);
                }
                else
                {
                    pool.Add(node);
                }
            }

            NodeSourceService.SaveCache(working, allowEmpty: true, AppPaths.WorkingNodesPath);

            var now = DateTime.UtcNow;
            var poolDue = now - _lastPoolSaveUtc >= PoolSaveInterval;
            var dirtyDue = _poolDirty && now - _lastPoolSaveUtc >= PoolDirtyInterval;
            if (force || poolDue || dirtyDue)
            {
                NodeSourceService.SaveCache(pool, allowEmpty: true);
                _lastPoolSaveUtc = now;
                _poolDirty = false;
            }
        }
    }

    /// <summary>Куча непроверенных изменилась (пришли новые, удалили мёртвые) — надо записать.</summary>
    private static void MarkPoolDirty() => _poolDirty = true;

    /// <summary>
    /// Добавляет источники и серверы, найденные автопоиском. Возвращает число новых источников.
    /// Уже известные адреса не дублируются, проверенные статусы сохраняются.
    /// </summary>
    public static int AddDiscovered(DiscoveryResult result, bool includeNodes = true)
    {
        lock (Gate)
        {
            EnsureLoaded();
            var known = Sources
                .Select(source => source.Url)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = 0;
            foreach (var source in result.Sources)
            {
                if (string.IsNullOrWhiteSpace(source.Url) || !known.Add(source.Url))
                {
                    continue;
                }

                if (SourceBlacklist.IsBlocked(source, out var blocked))
                {
                    AppLog.Write("sources",
                        $"Автопоиск: {source.Name} в чёрном списке ({blocked?.Reason}) — не добавляю");
                    continue;
                }

                source.IsAutoDiscovered = true;
                source.AddedAtUtc = DateTime.UtcNow;
                Sources.Add(source);
                added++;
            }

            if (includeNodes && result.Nodes.Count > 0)
            {
                Merge(result.Nodes);
            }

            if (added > 0)
            {
                NodeSourceService.SaveSources(Sources);
            }

            return added;
        }
    }

    /// <summary>
    /// Убирает мёртвые серверы: непроверенный сервер удаляется с первого провала,
    /// рабочий — после <see cref="NodeLimits.RemoveAfterFailures"/> провалов подряд.
    /// Возвращает число удалённых. Кэш не пишет: вызывающий делает это один раз
    /// через <see cref="SaveNodes"/> (иначе на партию приходилось две записи).
    /// </summary>
    public static int DropDeadNodes(IEnumerable<ProxyNode> tested, bool negativeCache = true)
    {
        var dead = tested
            .Where(node => node.Status == NodeStatus.Dead)
            .Select(node => node.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (dead.Count == 0)
        {
            return 0;
        }

        int removed;
        lock (Gate)
        {
            // Запоминаем провал на 24/48 часов: те же ссылки придут в следующем сборе
            // источников, и их не надо снова гонять через ядро.
            if (negativeCache)
            {
                foreach (var node in tested.Where(node => node.Status == NodeStatus.Dead))
                {
                    NodeNegativeCache.RecordDead(node);
                }
            }

            // Рабочие серверы, которые перестали работать, не теряем: кладём в отсев
            // для ручной перепроверки. Непроверенные, провалившиеся при первой проверке
            // ядром, в рабочий список не вносим, а кладём в отдельный скрытый список:
            // их перепроверяет :probe в фоне, и только успех возвращает сервер в рабочие
            // (требование владельца 25.12.2026). TCP-отсев (negativeCache=false) — явно
            // мёртвый адрес, его в скрытые не берём.
            foreach (var node in tested.Where(node => node.Status == NodeStatus.Dead))
            {
                // FailCount >= RemoveAfterFailures бывает только у сервера, который
                // раньше был рабочим (непроверенный отсеивается уже на втором провале).
                // Это нужно, даже если быстрая проверка одного сервиса стёрла флаги
                // успеха: такой сервер обязан попасть в отсев, а не в скрытый список,
                // иначе он исчезает и из «Рабочих», и из «Отсева».
                if (NodeAvailability.HasSuccess(node) ||
                    node.FailCount >= NodeLimits.RemoveAfterFailures)
                {
                    RejectedNodeStore.Add(node, RejectedNode.Describe(node));
                }
                else if (negativeCache)
                {
                    HiddenNodeStore.Add(node, "не прошёл первую проверку");
                }
            }

            removed = Nodes.RemoveAll(node => dead.Contains(node.Id));
            if (removed > 0)
            {
                _selected = null;
                _snapshot = Nodes.ToArray();
            InvalidateCounts();
                MarkPoolDirty();
            }
        }

        if (removed > 0)
        {
            AppLog.Write("nodes", $"Убрано нерабочих серверов: {removed}");
        }

        NodeNegativeCache.Flush();
        return removed;
    }
}
