namespace VieNLink.Mobile;

internal static partial class NodeStore
{
    /// <summary>Сервер не из публичных списков: личный или пришедший по LAN — его не вытесняем.</summary>
    private static bool IsPinned(ProxyNode node) =>
        node.IsMine || node.IsLanShared ||
        (node.SourceName.Length > 0 && node.SourceName.StartsWith("LAN · ", StringComparison.Ordinal));

    /// <summary>
    /// Заменяет список свежей порцией из источников (как ReplaceNodes на ПК): старые
    /// непроверенные больше не хранятся, остаются только отобранные сейчас, прежние
    /// рабочие и личные/LAN-серверы. Проверки и флаги переносятся по Id.
    /// </summary>
    private static ProxyNode[] ReplaceFromCollected(IReadOnlyCollection<ProxyNode> incoming)
    {
        ProxyNode[] result;
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            var old = new Dictionary<string, ProxyNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in Nodes)
            {
                old[node.Id] = node;
            }

            var map = new Dictionary<string, ProxyNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in incoming)
            {
                node.LastSeenUtc ??= now;

                if (old.TryGetValue(node.Id, out var existing))
                {
                    node.DelayMs ??= existing.DelayMs;
                    node.CheckedAtUtc ??= existing.CheckedAtUtc;
                    node.TriedAtUtc ??= existing.TriedAtUtc;
                    node.IsMine |= existing.IsMine;
                    node.IsLanShared |= existing.IsLanShared;

                    if (node.Status == NodeStatus.Unknown)
                    {
                        node.YoutubeOk = existing.YoutubeOk;
                        node.TelegramOk = existing.TelegramOk;
                        node.UniversalOk = existing.UniversalOk;
                        node.DiscordOk = existing.DiscordOk;
                        node.YoutubeDelayMs = existing.YoutubeDelayMs;
                        node.TelegramDelayMs = existing.TelegramDelayMs;
                        node.DiscordDelayMs = existing.DiscordDelayMs;
                        node.GooglevideoOk = existing.GooglevideoOk;
                        node.GooglevideoDelayMs = existing.GooglevideoDelayMs;
                        node.OpenDomains = existing.OpenDomains;
                        node.FailCount = existing.FailCount;
                        node.SpeedMbps = existing.SpeedMbps;
                        node.Status = existing.Status;
                    }

                    if (existing.LastSeenUtc is { } seen &&
                        (node.LastSeenUtc is null || seen > node.LastSeenUtc))
                    {
                        node.LastSeenUtc = seen;
                    }
                }

                map[node.Id] = node;
            }

            // Прежние рабочие, личные и LAN-серверы, не попавшие в текущий сбор,
            // остаются: это не старые непроверенные из публичных списков.
            foreach (var node in Nodes)
            {
                if (!map.ContainsKey(node.Id) &&
                    (node.Status == NodeStatus.Working || IsPinned(node)))
                {
                    map[node.Id] = node;
                }
            }

            var merged = NodeDedup.Collapse(map.Values);
            var (trimmed, _) = NodeLimits.Trim(merged, Settings.MaxTotalNodes);

            Nodes.Clear();
            Nodes.AddRange(trimmed);
            _selected = null;
            _snapshot = Nodes.ToArray();
            result = _snapshot;
            InvalidateCounts();
            MarkPoolDirty();
        }

        SaveNodes(force: true);
        return result;
    }

    /// <summary>
    /// Добавляет серверы к уже собранным, сохраняя задержки и статусы проверок
    /// (как в Windows-версии: иначе после каждого обновления статусы терялись бы).
    /// </summary>
    private static void Merge(IReadOnlyCollection<ProxyNode> incoming)
    {
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            var map = new Dictionary<string, ProxyNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in Nodes)
            {
                map[node.Id] = node;
            }

            foreach (var node in incoming)
            {
                node.LastSeenUtc ??= now;

                if (map.TryGetValue(node.Id, out var existing))
                {
                    node.DelayMs ??= existing.DelayMs;
                    node.CheckedAtUtc ??= existing.CheckedAtUtc;
                    node.TriedAtUtc ??= existing.TriedAtUtc;
                    // Пользовательские и LAN-приоритетные признаки не теряем, если тот же
                    // сервер пришёл из публичного источника.
                    node.IsMine |= existing.IsMine;
                    node.IsLanShared |= existing.IsLanShared;

                    if (node.Status == NodeStatus.Unknown)
                    {
                        node.YoutubeOk = existing.YoutubeOk;
                        node.TelegramOk = existing.TelegramOk;
                        node.UniversalOk = existing.UniversalOk;
                        node.DiscordOk = existing.DiscordOk;
                        node.YoutubeDelayMs = existing.YoutubeDelayMs;
                        node.TelegramDelayMs = existing.TelegramDelayMs;
                        node.DiscordDelayMs = existing.DiscordDelayMs;
                        node.GooglevideoOk = existing.GooglevideoOk;
                        node.GooglevideoDelayMs = existing.GooglevideoDelayMs;
                        node.OpenDomains = existing.OpenDomains;
                        node.FailCount = existing.FailCount;
                        node.SpeedMbps = existing.SpeedMbps;
                        node.Status = existing.Status;
                    }

                    if (existing.LastSeenUtc is { } seen &&
                        (node.LastSeenUtc is null || seen > node.LastSeenUtc))
                    {
                        node.LastSeenUtc = seen;
                    }
                }

                map[node.Id] = node;
            }

            var merged = NodeDedup.Collapse(map.Values);
            var (trimmed, _) = NodeLimits.Trim(merged, Settings.MaxTotalNodes);

            Nodes.Clear();
            Nodes.AddRange(trimmed);
            _selected = null;
            _snapshot = Nodes.ToArray();
            InvalidateCounts();
            MarkPoolDirty();
        }

        // Сериализация и запись кэша — вне блокировки: UI не должен ждать диск,
        // когда открывает шапку или экран «Серверы» сразу после фоновой работы.
        SaveNodes(force: true);
    }

    /// <summary>
    /// Добавляет серверы, полученные от устройства в локальной сети. Результаты соседа
    /// не считаются доверенными: новые серверы добавляются как непроверенные с флагом
    /// <see cref="ProxyNode.IsLanShared"/> и проверяются в приоритете. Возвращает число
    /// новых серверов.
    /// </summary>
    public static int MergeLanNodes(IReadOnlyList<LanSharedNode> shared, string peerName)
    {
        if (shared.Count == 0)
        {
            return 0;
        }

        EnsureLoaded();
        // На ТВ фоновой проверки нет: серверы от ПК/телефона (они уже отдают только
        // рабочие) принимаем как рабочие, с их задержками и сервисами. На телефоне/ПК
        // по-прежнему не доверяем результатам соседа — добавляем непроверенными.
        var television = DeviceProfile.IsTelevision;
        var source = "LAN · " + (string.IsNullOrWhiteSpace(peerName) ? "устройство" : peerName.Trim());
        var now = DateTime.UtcNow;
        var incoming = new List<ProxyNode>();
        var suppressed = 0;
        foreach (var item in shared)
        {
            var raw = item.RawLink?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            ProxyNode? node;
            try
            {
                node = LinkParser.Parse(raw, source)
                       ?? SubscriptionParser.Parse(raw, source).FirstOrDefault();
            }
            catch (Exception)
            {
                node = null;
            }

            if (node is null)
            {
                continue;
            }

            if (!television && NodeNegativeCache.IsBlocked(node))
            {
                suppressed++;
                continue;
            }

            node.SourceName = source;
            node.IsLanShared = true;
            node.IsMine = false;
            node.LastSeenUtc = now;
            if (television)
            {
                node.Status = NodeStatus.Working;
                node.DelayMs = item.DelayMs;
                node.SpeedMbps = item.SpeedMbps;
                node.CheckedAtUtc = item.CheckedAtUtc ?? now;
                node.TriedAtUtc = null;
                node.FailCount = 0;
                node.YoutubeOk = item.YoutubeOk;
                node.TelegramOk = item.TelegramOk;
                node.UniversalOk = item.UniversalOk;
                node.DiscordOk = item.DiscordOk;
                node.GooglevideoOk = item.GooglevideoOk;
                node.YoutubeDelayMs = item.YoutubeDelayMs;
                node.TelegramDelayMs = item.TelegramDelayMs;
                node.DiscordDelayMs = item.DiscordDelayMs;
                node.GooglevideoDelayMs = item.GooglevideoDelayMs;
                node.OpenDomains = item.OpenDomains;
            }
            else
            {
                node.Status = NodeStatus.Unknown;
                node.DelayMs = null;
                node.SpeedMbps = null;
                node.CheckedAtUtc = null;
                node.TriedAtUtc = null;
                node.FailCount = 0;
                node.YoutubeOk = null;
                node.TelegramOk = null;
                node.UniversalOk = null;
                node.DiscordOk = null;
                node.GooglevideoOk = null;
                node.YoutubeDelayMs = null;
                node.TelegramDelayMs = null;
                node.DiscordDelayMs = null;
                node.GooglevideoDelayMs = null;
                node.OpenDomains = 0;
            }

            incoming.Add(node);
        }

        if (incoming.Count == 0)
        {
            if (suppressed > 0)
            {
                AppLog.Write("lan",
                    $"LAN: от «{peerName}» пропущено недавно провалившихся серверов: {suppressed}");
            }

            return 0;
        }

        var added = 0;
        var updated = 0;
        var alreadyKnown = 0;
        lock (Gate)
        {
            var map = new Dictionary<string, ProxyNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in Nodes)
            {
                map[node.Id] = node;
            }

            foreach (var node in incoming)
            {
                if (map.TryGetValue(node.Id, out var existing))
                {
                    if (television)
                    {
                        // ТВ: обновляем свежесть/задержки/сервисы от соседа, иначе
                        // повторный сбор раз в час не обновлял бы статусы.
                        existing.Status = NodeStatus.Working;
                        existing.DelayMs = node.DelayMs;
                        existing.SpeedMbps = node.SpeedMbps;
                        existing.CheckedAtUtc = node.CheckedAtUtc;
                        existing.TriedAtUtc = null;
                        existing.FailCount = 0;
                        existing.YoutubeOk = node.YoutubeOk;
                        existing.TelegramOk = node.TelegramOk;
                        existing.UniversalOk = node.UniversalOk;
                        existing.DiscordOk = node.DiscordOk;
                        existing.GooglevideoOk = node.GooglevideoOk;
                        existing.YoutubeDelayMs = node.YoutubeDelayMs;
                        existing.TelegramDelayMs = node.TelegramDelayMs;
                        existing.DiscordDelayMs = node.DiscordDelayMs;
                        existing.GooglevideoDelayMs = node.GooglevideoDelayMs;
                        existing.OpenDomains = node.OpenDomains;
                        existing.IsLanShared = true;
                        existing.LastSeenUtc = now;
                        updated++;
                    }
                    else
                    {
                        alreadyKnown++;
                    }

                    continue;
                }

                if (television && NodeNegativeCache.IsBlocked(node))
                {
                    suppressed++;
                    continue;
                }

                Nodes.Add(node);
                map[node.Id] = node;
                added++;
            }

            if (added > 0 || updated > 0)
            {
                // ВАЖНО: при списке меньше лимита NodeLimits.Trim возвращает тот же
                // экземпляр списка (Nodes). Нельзя делать Clear() до AddRange от него:
                // это очищало бы и результат обрезки, и весь пул. Чистим только если
                // лимит действительно превышен и Trim вернул новый список.
                var (trimmed, overLimit) = NodeLimits.Trim(Nodes, Settings.MaxTotalNodes);
                if (overLimit > 0)
                {
                    Nodes.Clear();
                    Nodes.AddRange(trimmed);
                }

                if (added > 0)
                {
                    _selected = null;
                }

                _snapshot = Nodes.ToArray();
                InvalidateCounts();
                MarkPoolDirty();
            }
        }

        if (added > 0 || updated > 0)
        {
            SaveNodes(force: true);
            if (television)
            {
                AppLog.Write("lan",
                    $"LAN: от «{peerName}» принято рабочих серверов: новых {added}, обновлено {updated}, " +
                    $"всего в списке {_snapshot.Length} (лимит {Settings.MaxTotalNodes})" +
                    (suppressed > 0 ? $", пропущено по кэшу провалов: {suppressed}" : string.Empty));
            }
            else if (added > 0)
            {
                AppLog.Write("lan",
                    $"LAN: добавлено новых непроверенных серверов от «{peerName}»: {added} (ставлю в приоритетную проверку), " +
                    $"уже были локально: {alreadyKnown}, всего в списке {_snapshot.Length}" +
                    (suppressed > 0 ? $", пропущено по кэшу провалов: {suppressed}" : string.Empty));
            }
        }

        return added + updated;
    }
}
