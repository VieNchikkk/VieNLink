namespace VieNLink.Mobile;

internal static partial class NodeStore
{
    /// <summary>
    /// Страховочное окно стартового показа ранее рабочих серверов. Обычно снимается
    /// после фоновой перепроверки рабочих (<see cref="EndStartupGraceIfNoStale"/> / <see cref="EndStartupGrace"/>),
    /// ограничено десятью минутами (31.12.2026; было 5): партия 120 рабочих в :probe
    /// с подтверждением провалов может занимать дольше пяти минут, и окно не должно
    /// истечь посреди неё. Перед каждой партией и после неё окно продлевается
    /// (<see cref="ExtendStartupGrace"/>), пока остаются устаревшие рабочие, поэтому это
    /// максимальный разрыв между партиями, а не общая длительность перепроверки.
    /// Нужно, чтобы после включения телефона/простоя на входе в приложение сразу были
    /// видны результаты последней проверки из кэша, а не 0 до конца перепроверки.
    /// Подтверждённый провал и фильтр «только мои» действуют и в окне.
    /// </summary>
    private static readonly TimeSpan StartupGraceLimit = TimeSpan.FromMinutes(10);

    private static long _startupGraceUntilTicks;

    private static int _startupGraceActive;

    private static bool InStartupGrace =>
        Volatile.Read(ref _startupGraceActive) == 1 &&
        DateTime.UtcNow.Ticks < Volatile.Read(ref _startupGraceUntilTicks);

    /// <summary>Идёт ли стартовое окно показа кэша (см. <see cref="BeginStartupGrace"/>).</summary>
    public static bool StartupGraceActive => InStartupGrace;

    /// <summary>Снимает стартовое окно: дальше действует обычное правило свежести.</summary>
    public static void EndStartupGrace()
    {
        Volatile.Write(ref _startupGraceActive, 0);
        InvalidateCounts();
    }

    /// <summary>
    /// Снимает стартовое окно, только когда в снимке не осталось ранее рабочих серверов
    /// старше 30 минут (все перепроверены или получили провал). Иначе окно остаётся до
    /// следующей партии: если старых рабочих больше одной партии, счётчики не должны
    /// обрываться с полного числа до проверенной части, пока идёт перепроверка.
    /// </summary>
    public static void EndStartupGraceIfNoStale()
    {
        if (!InStartupGrace || HasStaleWorking())
        {
            return;
        }

        EndStartupGrace();
    }

    /// <summary>
    /// Есть ли в снимке ранее рабочие серверы, которые по строгому правилу 30 минут
    /// уже не считаются рабочими (статус «рабочий», без провала, с успехом, но
    /// проверка старше <see cref="NodeLimits.WorkingDeadAfterMinutes"/>). Пока такие
    /// есть, фон обязан перепроверять их в приоритете — даже при активном VPN и
    /// нехватке квоты, иначе они выпадут из счётчиков после истечения стартового окна.
    /// </summary>
    public static bool HasStaleWorking()
    {
        var snapshot = _snapshot;
        var now = DateTime.UtcNow;
        foreach (var node in snapshot)
        {
            if (NodeAvailability.IsWorkingResult(node, onlyMine: false) &&
                !NodeAvailability.IsCountable(node, onlyMine: false, now))
            {
                return true;
            }
        }

        return false;
    }

    private static void ArmStartupGrace()
    {
        Volatile.Write(ref _startupGraceUntilTicks, DateTime.UtcNow.Add(StartupGraceLimit).Ticks);
        Volatile.Write(ref _startupGraceActive, 1);
    }

    /// <summary>
    /// Включает стартовое окно показа кэша: после чтения рабочего кэша (<see cref="EnsureLoaded"/>)
    /// или возврата в приложение с включённым экраном (MainActivity.OnResume). Окно
    /// включается только если в снимке есть ранее рабочие серверы, которые по строгому
    /// правилу (30 минут) уже не показываются: их перепроверит фон, и до конца проверки
    /// счётчики не падают в ноль. Если таких нет, окно не трогаем.
    /// </summary>
    public static void BeginStartupGrace()
    {
        if (!HasStaleWorking())
        {
            return;
        }

        ArmStartupGrace();
        InvalidateCounts();
    }

    /// <summary>
    /// Продлевает стартовое окно на время перепроверки рабочих: вызывается перед каждой
    /// партией рабочих (включая ручную) и не даёт ранее рабочим серверам выпасть из
    /// счётчиков, пока их ещё не успели перепроверить. Если устаревших рабочих нет,
    /// окно не включается (см. <see cref="BeginStartupGrace"/>).
    /// </summary>
    public static void ExtendStartupGrace() => BeginStartupGrace();

    /// <summary>
    /// Рабочий ли сервер для счётчиков, квот и кнопок: строгое правило
    /// <see cref="NodeAvailability.IsCountable"/> (без подтверждённого провала и с
    /// проверкой не старше WorkingDeadAfterMinutes, 30 минут) плюс стартовое окно
    /// показа кэша (<see cref="NodeAvailability.IsCountableForDisplay"/>): пока после
    /// входа в приложение идёт первая перепроверка рабочих, ранее рабочие серверы из
    /// кэша показываются сразу, а не 0.
    /// </summary>
    private static bool IsCountableNow(ProxyNode node, bool onlyMine, DateTime nowUtc) =>
        NodeAvailability.IsCountableForDisplay(node, onlyMine, nowUtc, InStartupGrace);

    /// <summary>
    /// Сколько серверов лежит в рабочем кэше (<c>nodes-working.json</c>) со статусом
    /// «рабочий» — включая провалившиеся и устаревшие, которых ещё нужно перепроверить.
    /// Для показа в шапке и на экране «Серверы» используется <see cref="HeaderSummary"/>
    /// (только действительно рабочие по <see cref="NodeAvailability.IsCountable"/>).
    /// </summary>
    public static int WorkingCount
    {
        get
        {
            var snapshot = _snapshot;
            var count = 0;
            foreach (var node in snapshot)
            {
                if (node.Status == NodeStatus.Working)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Рабочие серверы по названиям источников — для карточек источников.
    /// Читаем опубликованный снимок без блокировки.
    /// </summary>
    public static Dictionary<string, int> WorkingBySource() => NodeSourceStats.WorkingBySource(_snapshot);

    /// <summary>Возвращает перепроверенные серверы из отсева в рабочий список.</summary>
    public static bool RestoreRejected(IEnumerable<ProxyNode> nodes)
    {
        var working = nodes.Where(node => node.Status == NodeStatus.Working).ToList();
        if (working.Count == 0)
        {
            return false;
        }

        Merge(working);

        var ids = working.Select(node => node.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var present = _snapshot
            .Where(node => ids.Contains(node.Id))
            .Select(node => node.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (present.Count > 0)
        {
            RejectedNodeStore.Remove(present);
        }

        SaveNodes(force: true);
        return present.Count == working.Count;
    }

    /// <summary>
    /// Возвращает сервер из скрытого списка в рабочие (успешная скрытая перепроверка).
    /// В рабочих он появляется только после подтверждённой проверки; негативный кэш
    /// с него снимается, чтобы следующий сбор источников его не отбрасывал.
    /// </summary>
    public static bool RestoreHidden(IEnumerable<ProxyNode> nodes)
    {
        var working = nodes.Where(node => node.Status == NodeStatus.Working).ToList();
        if (working.Count == 0)
        {
            return false;
        }

        foreach (var node in working)
        {
            NodeNegativeCache.Forget(node);
        }

        Merge(working);

        var ids = working.Select(node => node.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HiddenNodeStore.Remove(ids);
        var present = _snapshot
            .Where(node => ids.Contains(node.Id))
            .Select(node => node.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        SaveNodes(force: true);
        return present.Count == working.Count;
    }

    // Кэш сводок на 2,5 с: шапка обновляется каждые 3 с и раньше каждый раз
    // перебирала весь снимок (1000 серверов) и создавала два списка — лишний CPU и GC.
    // Сбрасывается при публикации нового снимка (InvalidateCounts).
    private static long _summaryStamp;

    private static (int Total, int Working, int Universal, int Youtube, int Telegram, int Discord) _summaryCache;

    private static long _headerStamp;

    private static HeaderCounts _headerCache;

    private static void InvalidateCounts()
    {
        _summaryStamp = 0;
        _headerStamp = 0;
    }

    /// <summary>Сбросить кэш сводок после изменения статусов в :probe (без слияния списка).</summary>
    public static void InvalidateCountsNow() => InvalidateCounts();

    /// <summary>
    /// Счётчики для шапки и экрана «Серверы» без копирования всего списка: шапка обновляется
    /// каждые несколько секунд, и полный Snapshot из 12 000 серверов на каждый тик давал бы
    /// лишние аллокации и давление на сборщик мусора.
    /// </summary>
    /// <remarks>
    /// <paramref name="requireFresh"/> = false — счётчики для шапки: свежесть проверки
    /// не учитывается, иначе значки «таяли» бы сами по себе, без проверки, и общее число
    /// не сходилось бы с сервисами. Для выбора сервера и квот остаётся строгий режим
    /// (проверка не старше 5 минут).
    /// </remarks>
    public static (int Total, int Working, int Universal, int Youtube, int Telegram, int Discord) Summary(
        bool requireFresh = false)
    {
        if (!requireFresh)
        {
            var stamp = Environment.TickCount64;
            if (_summaryStamp > 0 && stamp - _summaryStamp < 2500)
            {
                return _summaryCache;
            }
        }

        var snapshot = _snapshot;

        // Пока читается весь кэш, снимок уже может содержать ранее рабочие серверы
        // из nodes-working.json — шапка показывает их, не дожидаясь разбора тысяч записей.

        // По умолчанию считаем мягко (как шапка): строгое окно 5/10 минут при партии
        // проверки в 2–3 минуты давало «рабочих 0» и запускало лишние партии поиска,
        // которые сами порождали провалы. Свежесть по-прежнему проверяется перед
        // подключением (IsUsable), а не в квоте.

        var now = DateTime.UtcNow;
        // Для выбора/подключения окно шире фактического такта перепроверки:
        // фон проверяет рабочих каждые 10 минут, и к следующему такту часть
        // результатов ещё живёт (см. ProbeProfile.SelectionFreshMinutes).
        var recheckMinutes = ProbeProfile.SelectionFreshMinutes;
        var onlyMine = Settings.ConnectOnlyMine;
        var eligible = new List<ProxyNode>();
        foreach (var node in snapshot)
        {
            if (requireFresh
                    ? NodeAvailability.IsUsable(node, recheckMinutes, onlyMine, now)
                    : IsCountableNow(node, onlyMine, now))
            {
                eligible.Add(node);
            }
        }

        // Счётчики и квота считают быстрые серверы: задержка выше порога — это «рабочий»
        // сервер, с которым всё открывается за 3–5 с. Если быстрых меньше квоты, берём
        // все, чтобы значки не падали в ноль и приложение не искало серверы впустую.
        var fast = eligible.Where(NodeSpeedPolicy.IsFast).ToList();
        var shown = fast.Count >= ProbeProfile.MinWorking ? fast : eligible;
        var working = shown.Count;
        var universal = shown.Count(node => NodeAvailability.OpenedFor(node, "universal"));
        var youtube = shown.Count(node => NodeAvailability.OpenedFor(node, "youtube"));
        var telegram = shown.Count(node => NodeAvailability.OpenedFor(node, "telegram"));
        var discord = shown.Count(node => NodeAvailability.OpenedFor(node, "discord"));

        var result = (snapshot.Length, working, universal, youtube, telegram, discord);
        if (!requireFresh)
        {
            _summaryCache = result;
            _summaryStamp = Environment.TickCount64;
        }

        return result;
    }

    /// <summary>Счётчики для шапки и экрана «Серверы»: «Working» — действительно рабочие
    /// серверы (<see cref="NodeAvailability.IsCountable"/>: статус «рабочий», есть успешная
    /// проверка, не больше одного подтверждённого провала (<see cref="NodeHealth.GraceFailures"/>),
    /// проверка не старше WorkingDeadAfterMinutes — 30 минут). Сервер скрывается со второго
    /// провала; устаревшие в счётчиках и «Рабочих» не показываются; значки сервисов —
    /// сколько таких рабочих открывают сервис (каждый значок самостоятельный). «Confirmed» —
    /// справочно: из них перепроверенные за окно свежести
    /// (<see cref="NetworkProfile.WorkingRecheckMinutes"/>: 5 мин Wi-Fi / 10 мин мобильная).</summary>
    public readonly record struct HeaderCounts(
        int Total,
        int Working,
        int Confirmed,
        int Fast,
        int Slow,
        int Failed,
        int Stale,
        int Universal,
        int Youtube,
        int Telegram,
        int Discord);

    public static HeaderCounts HeaderSummary()
    {
        var stamp = Environment.TickCount64;
        if (_headerStamp > 0 && stamp - _headerStamp < 2500)
        {
            return _headerCache;
        }

        var snapshot = _snapshot;
        var now = DateTime.UtcNow;
        var recheckMinutes = NetworkProfile.WorkingRecheckMinutes;
        var working = 0;
        var confirmed = 0;
        var fast = 0;
        var slow = 0;
        var failed = 0;
        var stale = 0;
        var universal = 0;
        var youtube = 0;
        var telegram = 0;
        var discord = 0;
        foreach (var node in snapshot)
        {
            if (node.Status != NodeStatus.Working)
            {
                continue;
            }

            // Один подтверждённый провал (GraceFailures) сервер не скрывает: он остаётся
            // в счётчиках и «Рабочих»; скрывается со второго. Раньше здесь стояло
            // FailCount > 0, и после ручной проверки 10 живых серверов с первым провалом
            // выпадали из счётчика (38 → 29 при «работают 39»).
            if (node.FailCount > NodeHealth.GraceFailures)
            {
                failed++;
                continue;
            }

            if (!IsCountableNow(node, onlyMine: false, now))
            {
                stale++;
                continue;
            }

            working++;

            // Значки сервисов — по действительно рабочим серверам.
            if (NodeAvailability.OpenedFor(node, "universal"))
            {
                universal++;
            }

            if (NodeAvailability.OpenedFor(node, "youtube"))
            {
                youtube++;
            }

            if (NodeAvailability.OpenedFor(node, "telegram"))
            {
                telegram++;
            }

            if (NodeAvailability.OpenedFor(node, "discord"))
            {
                discord++;
            }

            if (!NodeAvailability.IsFresh(node, recheckMinutes, now))
            {
                continue;
            }

            confirmed++;
            if (NodeSpeedPolicy.IsFast(node))
            {
                fast++;
            }
            else
            {
                slow++;
            }
        }

        var result = new HeaderCounts(snapshot.Length, working, confirmed, fast, slow, failed, stale,
            universal, youtube, telegram, discord);
        _headerCache = result;
        _headerStamp = stamp;
        return result;
    }

    /// <summary>Подробная сводка для экрана «Серверы» — один проход без копии списка.</summary>
    public readonly record struct NodeSummary(
        int Total,
        int Working,
        int Confirmed,
        int Fast,
        int Slow,
        int Failed,
        int Stale,
        int Universal,
        int Youtube,
        int Telegram,
        int Discord,
        int Mine,
        int BestDomains,
        DateTime? LastChecked);

    public static NodeSummary DetailedSummary()
    {
        var counts = HeaderSummary();
        var snapshot = _snapshot;
        var mine = 0;
        DateTime? lastChecked = null;
        var bestDomains = 0;
        foreach (var node in snapshot)
        {
            if (node.IsMine)
            {
                mine++;
            }

            if (node.CheckedAtUtc is { } checkedAt &&
                (lastChecked is null || checkedAt > lastChecked))
            {
                lastChecked = checkedAt;
            }

            if (node.Status == NodeStatus.Working && node.OpenDomains > bestDomains)
            {
                bestDomains = node.OpenDomains;
            }
        }

        return new NodeSummary(
            counts.Total, counts.Working, counts.Confirmed, counts.Fast, counts.Slow,
            counts.Failed, counts.Stale,
            counts.Universal, counts.Youtube, counts.Telegram, counts.Discord,
            mine, bestDomains, lastChecked);
    }

    /// <summary>Серверы для счётчиков «Серверов»: то же правило, что у шапки, включая стартовое окно.</summary>
    private static List<ProxyNode> CountableForDisplay(ProxyNode[] snapshot, bool onlyMine, DateTime nowUtc)
    {
        var countable = new List<ProxyNode>();
        foreach (var node in snapshot)
        {
            if (IsCountableNow(node, onlyMine, nowUtc))
            {
                countable.Add(node);
            }
        }

        var fast = countable.Where(NodeSpeedPolicy.IsFast).ToList();
        return fast.Count >= ProbeProfile.MinWorking ? fast : countable;
    }

    public static List<SourceDefinition> SnapshotSources()
    {
        lock (Gate)
        {
            return Sources.ToList();
        }
    }
}
