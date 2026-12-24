using System.Text.Json;

namespace VieNLink.Mobile;

/// <summary>
/// MTProto-прокси Telegram на телефоне: сбор из включённых Telegram-каналов через
/// RSS-зеркала, проверка TCP, хранение и сроки жизни нерабочих записей.
/// Логика сбора и проверки — в общем ядре (<see cref="MtProtoService"/>), здесь кэш.
/// </summary>
internal static class MtProtoStore
{
    private static readonly object Gate = new();
    private static List<MtProtoProxy>? _items;
    private static bool _collecting;
    private static int _testing;

    public static bool IsCollecting => _collecting;

    public static bool IsTesting => Volatile.Read(ref _testing) == 1;

    public static List<MtProtoProxy> Snapshot()
    {
        lock (Gate)
        {
            EnsureLoaded();
            PruneCore();
            return _items!
                .OrderBy(proxy => proxy.Status == MtProtoStatus.Working ? 0 : 1)
                .ThenBy(proxy => proxy.DelayMs ?? int.MaxValue)
                .ThenBy(proxy => proxy.Server)
                .ToList();
        }
    }

    public static int WorkingCount
    {
        get
        {
            lock (Gate)
            {
                EnsureLoaded();
                return _items!.Count(proxy => proxy.Status == MtProtoStatus.Working);
            }
        }
    }

    public static MtProtoProxy? Best()
    {
        lock (Gate)
        {
            EnsureLoaded();
            return _items!
                .Where(proxy => proxy.Status == MtProtoStatus.Working && proxy.DelayMs is not null)
                .OrderBy(proxy => proxy.DelayMs)
                .FirstOrDefault();
        }
    }

    private static void EnsureLoaded()
    {
        if (_items is not null)
        {
            return;
        }

        try
        {
            _items = MtProtoService.LoadCache();
        }
        catch (Exception exception)
        {
            AppLog.Write("mtproto", "Не удалось прочитать кэш MTProto", exception);
            _items = new List<MtProtoProxy>();
        }
    }

    /// <summary>Собирает прокси из включённых Telegram-источников. Работает без VPN: RSS-зеркала.</summary>
    public static async Task<string> CollectAsync(
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        if (_collecting)
        {
            return "Сбор MTProto уже идёт";
        }

        _collecting = true;
        try
        {
            NodeStore.EnsureLoaded();
            var sources = NodeStore.SnapshotSources()
                .Where(source => source.Enabled)
                .Where(SourceKinds.IsProxy)
                // Сайты читаются первыми: они быстрые и не зависят от RSS-зеркал,
                // поэтому прокси появляются даже если Telegram-каналы тормозят.
                .OrderBy(source => source.Kind == SourceKind.Telegram ? 1 : 0)
                .ToList();

            if (sources.Count == 0)
            {
                return "Нет включённых каналов/сайтов MTProto: добавьте их в «Источники»";
            }

            var collected = new List<MtProtoProxy>();
            foreach (var source in sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report("Читаю канал: " + source.Name);
                try
                {
                    var proxies = await MtProtoService
                        .FetchAsync(source, cancellationToken, forceRss: true)
                        .ConfigureAwait(false);
                    collected.AddRange(proxies);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    AppLog.Write("mtproto", $"{source.Name}: не удалось собрать", exception);
                }
            }

            // Как и серверы, прокси не копятся: в списке только текущие рабочие и свежая
            // порция из этого сбора (не больше MtProtoRetention.MaxProxies), мёртвые
            // не хранятся — сутки не проверяются через негативный кэш.
            var (selectedCount, blocked, added) = ReplaceFromCollected(collected);
            AndroidSettingsStore.Current.LastMtProtoCollectUtc = DateTime.UtcNow;
            AndroidSettingsStore.Save();
            MtProtoNegativeCache.Flush();
            Save();

            var summary = collected.Count == 0
                ? "Прокси в каналах не найдены"
                : $"Найдено {collected.Count}, отобрано {selectedCount} (пропущено по кэшу {blocked}), " +
                  $"в списке {Snapshot().Count}";
            AppLog.Write("mtproto", "Сбор MTProto: " + summary);
            progress?.Report(summary);

            if (added > 0)
            {
                // Свежую порцию проверяем сразу: мёртвые удаляются, рабочие остаются.
                await TestAsync(progress, cancellationToken, includeDead: false).ConfigureAwait(false);
            }

            return summary;
        }
        finally
        {
            _collecting = false;
        }
    }

    /// <summary>Проверяет рабочие и часть нерабочих прокси настоящим рукопожатием с Telegram.</summary>
    public static async Task<string> TestAsync(
        IProgress<string>? progress,
        CancellationToken cancellationToken,
        bool includeDead = true,
        int batchScale = 1)
    {
        if (Interlocked.CompareExchange(ref _testing, 1, 0) != 0)
        {
            return "Проверка MTProto уже идёт";
        }

        try
        {
            string? summary = null;

            // Пока рабочих прокси меньше пяти, проверяем партии подряд; свежие
            // непроверенные проверяем все (порция ограничена MtProtoRetention.MaxProxies).
            for (var round = 1; round <= 8; round++)
            {
                var snapshot = Snapshot();
                var workingCount = snapshot.Count(proxy => proxy.Status == MtProtoStatus.Working);
                var pending = snapshot.Count(proxy => proxy.Status != MtProtoStatus.Dead &&
                                                     proxy.CheckedAtUtc is null);
                if (round > 1 && workingCount >= MtProtoSchedule.MinWorking && pending == 0)
                {
                    break;
                }

                var scale = workingCount < MtProtoSchedule.MinWorking
                    ? Math.Max(batchScale, 3)
                    : Math.Max(1, batchScale);

                var working = snapshot
                    .Where(proxy => proxy.Status != MtProtoStatus.Dead)
                    // Сначала давно не проверенные и новые: иначе свежие прокси ждали бы очереди.
                    .OrderBy(proxy => proxy.CheckedAtUtc ?? DateTime.MinValue)
                    .Take(MtProtoSchedule.WorkingBatch * scale)
                    .ToList();

                if (working.Count == 0)
                {
                    summary ??= "MTProto-прокси не собраны";
                    break;
                }

                await MtProtoService.TestAsync(working, progress, null, cancellationToken).ConfigureAwait(false);
                AndroidSettingsStore.Current.LastMtProtoTestUtc = DateTime.UtcNow;
                AndroidSettingsStore.Save();
                MtProtoNegativeCache.Flush();
                // Нерабочие не храним: удаляем из списка и кэша сразу после проверки.
                RemoveDeadAndSave();

                var alive = working.Count(proxy => proxy.Status == MtProtoStatus.Working);
                summary = $"Проверено {working.Count}: рабочих {alive}";
                progress?.Report(summary);

                var now = Snapshot();
                if (now.Count(proxy => proxy.Status == MtProtoStatus.Working) >=
                        MtProtoSchedule.MinWorking &&
                    now.All(proxy => proxy.CheckedAtUtc is not null))
                {
                    break;
                }
            }

            return summary ?? "MTProto-прокси не собраны";
        }
        finally
        {
            Volatile.Write(ref _testing, 0);
        }
    }

    /// <summary>Добавляет прокси, найденные автопоиском источников.</summary>
    public static int AddDiscovered(IEnumerable<MtProtoProxy> proxies)
    {
        var list = proxies.ToList();
        if (list.Count == 0)
        {
            return 0;
        }

        // Автопоиск тоже не копит: свежая порция заменяет прежние непроверенные,
        // рабочие и негативный кэш мёртвых сохраняются.
        var (_, _, added) = ReplaceFromCollected(list);
        MtProtoNegativeCache.Flush();
        if (added > 0)
        {
            Save();
        }

        return added;
    }

    /// <summary>
    /// Заменяет список свежей порцией из источников (как серверы на ПК и телефоне):
    /// остаются текущие рабочие прокси и свежие из этого сбора (не больше
    /// <see cref="MtProtoRetention.MaxProxies"/>). Старые непроверенные и мёртвые
    /// не хранятся; проверенные мёртвые сутки не проверяются через негативный кэш.
    /// </summary>
    private static (int Selected, int Blocked, int Added) ReplaceFromCollected(
        IEnumerable<MtProtoProxy> incoming)
    {
        lock (Gate)
        {
            EnsureLoaded();
            // Рабочих держим не больше лимита: из старых накопленных остаются самые быстрые.
            var working = new Dictionary<string, MtProtoProxy>(StringComparer.OrdinalIgnoreCase);
            foreach (var proxy in MtProtoRetention.BestWorking(_items!, MtProtoRetention.MaxProxies))
            {
                working[proxy.Id] = proxy;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fresh = new List<MtProtoProxy>();
            var blocked = 0;
            foreach (var proxy in incoming)
            {
                if (string.IsNullOrWhiteSpace(proxy.Server) || string.IsNullOrWhiteSpace(proxy.Secret) ||
                    !seen.Add(proxy.Id))
                {
                    continue;
                }

                if (MtProtoNegativeCache.IsBlocked(proxy))
                {
                    blocked++;
                    continue;
                }

                fresh.Add(proxy);
            }

            var limit = Math.Max(0, MtProtoRetention.MaxProxies - working.Count);
            var selected = MtProtoRetention.SelectFresh(fresh, limit);
            var map = new Dictionary<string, MtProtoProxy>(working, StringComparer.OrdinalIgnoreCase);
            var added = 0;
            foreach (var proxy in selected)
            {
                if (working.TryGetValue(proxy.Id, out var existing))
                {
                    proxy.DelayMs = existing.DelayMs;
                    proxy.CheckedAtUtc = existing.CheckedAtUtc;
                    proxy.FailCount = existing.FailCount;
                    proxy.Status = existing.Status;
                    proxy.DeadAtUtc = null;
                    proxy.SourceName = MergeSource(proxy.SourceName, existing.SourceName);
                }
                else
                {
                    added++;
                }

                map[proxy.Id] = proxy;
            }

            _items = map.Values.ToList();
            return (selected.Count, blocked, added);
        }
    }

    private static int RemoveDeadAndSave()
    {
        lock (Gate)
        {
            EnsureLoaded();
            var removed = _items!.RemoveAll(proxy => proxy.Status == MtProtoStatus.Dead);
            if (removed > 0)
            {
                Save();
            }

            return removed;
        }
    }

    private static string MergeSource(string current, string incoming)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            return incoming;
        }

        if (string.IsNullOrWhiteSpace(incoming) ||
            current.Split(", ").Any(name => name.Equals(incoming, StringComparison.OrdinalIgnoreCase)))
        {
            return current;
        }

        return current + ", " + incoming;
    }

    /// <summary>Удаляет просроченные нерабочие и лишние записи. Возвращает число удалённых.</summary>
    public static int Prune()
    {
        lock (Gate)
        {
            EnsureLoaded();
            var removed = PruneCore();
            if (removed > 0)
            {
                Save();
            }

            MtProtoNegativeCache.Flush();
            return removed;
        }
    }

    private static int PruneCore()
    {
        // Нерабочие не хранятся: запоминаем в негативном кэше и убираем из списка.
        var removed = 0;
        for (var index = _items!.Count - 1; index >= 0; index--)
        {
            var proxy = _items[index];
            if (proxy.Status == MtProtoStatus.Dead)
            {
                MtProtoNegativeCache.RecordDead(proxy);
                _items.RemoveAt(index);
                removed++;
            }
        }

        return removed;
    }

    private static void Save()
    {
        try
        {
            MtProtoService.SaveCache(_items!);
        }
        catch (Exception exception)
        {
            AppLog.Write("mtproto", "Не удалось сохранить кэш MTProto", exception);
        }
    }

    /// <summary>Время последнего сбора: для автоматики.</summary>
    public static DateTime LastCollectUtc => AndroidSettingsStore.Current.LastMtProtoCollectUtc;

    public static bool IsDue(DateTime nowUtc) =>
        nowUtc - LastCollectUtc >= TimeSpan.FromMinutes(MtProtoSchedule.CollectMinutes);
}
