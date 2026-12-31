namespace VieNLink.Mobile;

/// <summary>Выбранный сервер переживает перезапуск приложения.</summary>
internal sealed class SelectedNodeState
{
    public string? Id { get; set; }
}

/// <summary>
/// Серверы и источники Android-версии. Логика сбора, склейки повторов и лимитов живёт
/// в общем ядре (<c>NodeSourceService</c>, <c>NodeDedup</c>, <c>NodeLimits</c>),
/// здесь только хранение в памяти, сохранение кэша и выделение сервера для подключения.
/// </summary>
internal static class NodeStore
{
    /// <summary>Сколько серверов максимум кладём в конфиг телефона: больше — дольше старт и больше памяти.</summary>
    public const int MobileMaxNodesInConfig = 200;

    private static readonly object Gate = new();
    private static volatile bool _loaded;

    /// <summary>
    /// Опубликованный снимок списка: UI читает его без блокировки. Пока кэш разбирается
    /// или список меняется, шапка и счётчики не ждут <see cref="Gate"/> — иначе первый
    /// кадр и нажатия замирали на всё время разбора тысяч серверов.
    /// </summary>
    private static ProxyNode[] _snapshot = Array.Empty<ProxyNode>();

    private static volatile string? _selectedId;
    private static ProxyNode? _selected;

    /// <summary>Как часто можно переписывать кэш непроверенных: он большой, а статусы не меняются.</summary>
    private static readonly TimeSpan PoolSaveInterval = TimeSpan.FromMinutes(5);

    /// <summary>Минимальный шаг записи кучи после удаления мёртвых: не чаще раза в минуту.</summary>
    private static readonly TimeSpan PoolDirtyInterval = TimeSpan.FromSeconds(60);
    private static DateTime _lastPoolSaveUtc = DateTime.MinValue;
    private static volatile bool _poolDirty;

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

    public static List<SourceDefinition> Sources { get; } = new();
    public static List<ProxyNode> Nodes { get; } = new();

    public static string SelectedPath => Path.Combine(AppPaths.DataDirectory, "selected-node.json");

    public static AppSettings Settings => SettingsStore.Current;

    /// <summary>Кэш уже прочитан: тяжёлую загрузку не повторяем и не держим UI-поток.</summary>
    public static bool IsLoaded => _loaded;

    /// <summary>
    /// Опубликован ранний снимок ранее рабочих серверов (до чтения источников и общего
    /// кэша): шапка сразу показывает их счётчики, не дожидаясь такта таймера.
    /// </summary>
    public static event Action? EarlySnapshotPublished;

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

    /// <summary>Читает источники, кэш серверов и выбранный сервер. Тяжёлая операция — вызывать из фона.</summary>
    public static void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        // Настройки читаем до Gate: иначе UI-поток, ждущий Settings, и загрузка,
        // держащая Gate, могут встать навстречу друг другу.
        var settings = Settings;

        lock (Gate)
        {
            if (_loaded)
            {
                return;
            }

            AppPaths.EnsureDirectories();
            AppLog.Initialize();

            var freshAfter = DateTime.UtcNow.AddDays(-Math.Max(1, settings.KeepUnseenNodeDays));
            // Рабочие лежат отдельно: их файл маленький и переписывается после каждой
            // проверки, а кэш непроверенных не трогается. Читаем их первыми — до
            // источников и общего кэша — и сразу публикуем в снимок с уведомлением
            // шапки: разбор общего кэша на тысячи записей занимает время, а ранее
            // рабочие серверы должны быть видны на входе в приложение.
            var working = NodeSourceService.LoadCache(out _, out _, freshAfter, AppPaths.WorkingNodesPath);
            if (working.Count > 0)
            {
                _snapshot = working.ToArray();
                BeginStartupGrace();
                EarlySnapshotPublished?.Invoke();
            }

            // Признак первой установки: файла источников ещё нет — LoadSources создаст
            // дефолтные, к ним добавим вшитые проверенные источники из assets.
            var firstSourcesRun = !File.Exists(AppPaths.SourcesProtectedPath) &&
                                  !File.Exists(AppPaths.SourcesPath);
            var sources = NodeSourceService.LoadSources();
            Sources.Clear();
            Sources.AddRange(sources);
            if (firstSourcesRun)
            {
                var seededSources = LoadAndroidSeedSources();
                var addedSeeded = 0;
                foreach (var seededSource in seededSources)
                {
                    if (Sources.All(existing =>
                            !existing.Url.Equals(seededSource.Url, StringComparison.OrdinalIgnoreCase)))
                    {
                        Sources.Add(seededSource);
                        addedSeeded++;
                    }
                }

                if (addedSeeded > 0)
                {
                    NodeSourceService.SaveSources(Sources);
                    AppLog.Write("seed", $"Встроенные проверенные источники: добавлено {addedSeeded}");
                }
            }

            var cached = NodeSourceService.LoadCache(out var dropped, out var duplicates, freshAfter);
            Nodes.Clear();
            if (working.Count > 0)
            {
                var known = new Dictionary<string, ProxyNode>(StringComparer.OrdinalIgnoreCase);
                foreach (var node in working)
                {
                    known[node.Id] = node;
                    Nodes.Add(node);
                }

                foreach (var node in cached)
                {
                    if (!known.ContainsKey(node.Id))
                    {
                        Nodes.Add(node);
                    }
                }
            }
            else
            {
                Nodes.AddRange(cached);
            }

            // Первый запуск без кэша: подгружаем встроенный стартовый набор серверов
            // из assets/seed.txt, чтобы не ждать первый сбор и проверку.
            if (Nodes.Count == 0)
            {
                Nodes.AddRange(LoadAndroidSeed());
            }

            // Кэш мог быть записан старой версией с большим лимитом: подрезаем сразу
            // при чтении, иначе телефон держит в памяти лишние тысячи серверов.
            var (trimmed, overLimit) = NodeLimits.Trim(Nodes, settings.MaxTotalNodes);
            if (overLimit > 0)
            {
                Nodes.Clear();
                Nodes.AddRange(trimmed);
            }

            _selectedId = JsonFileStore.Read<SelectedNodeState>(SelectedPath)?.Id;
            _selected = null;
            // Снимок публикуется до флага: тот, кто увидел _loaded, увидит и все серверы.
            _snapshot = Nodes.ToArray();
            InvalidateCounts();
            _loaded = true;

            // Фантомы старого отката проверки: рабочий сервер одновременно лежал
            // в отсеве, потому что статус возвращали уже после записи в отсев.
            try
            {
                var workingIds = _snapshot
                    .Where(node => node.Status == NodeStatus.Working)
                    .Select(node => node.Id)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (workingIds.Count > 0)
                {
                    var ghosts = RejectedNodeStore.Load()
                        .Where(item => item.Node is not null && workingIds.Contains(item.Node.Id))
                        .Select(item => item.Node.Id)
                        .ToList();
                    if (ghosts.Count > 0)
                    {
                        RejectedNodeStore.Remove(ghosts);
                        AppLog.Write("nodes",
                            $"Из отсева убрано {ghosts.Count}: сервер уже в рабочем списке");
                    }
                }
            }
            catch (Exception exception)
            {
                AppLog.Write("nodes", "Не удалось почистить отсев от рабочих серверов", exception);
            }

            Android.Util.Log.Info("VieNLink",
                $"серверы: {Nodes.Count} из кэша, источников: {Sources.Count}, отброшено: {dropped}, дублей: {duplicates}, по лимиту: {overLimit}");
        }
    }

    /// <summary>
    /// Встроенный стартовый набор серверов из assets/seed.txt. Его кладёт в сборку
    /// <c>publish-android.ps1</c> из файла, сгенерированного режимом SelfTest `exportseed`.
    /// В отладочной/тестовой сборке файла может не быть — это нормально.
    /// </summary>
    /// <summary>
    /// Вшитые проверенные источники (assets/sources-seed.json): добавляются при первой
    /// установке к стандартным, чтобы приложение сразу имело проверенный набор подписок.
    /// </summary>
    private static List<SourceDefinition> LoadAndroidSeedSources()
    {
        try
        {
            var assets = Android.App.Application.Context.Assets;
            var names = assets.List(string.Empty) ?? Array.Empty<string>();
            if (!names.Contains("sources-seed.json", StringComparer.Ordinal))
            {
                return new List<SourceDefinition>();
            }

            using var stream = assets.Open("sources-seed.json");
            using var reader = new System.IO.StreamReader(stream);
            return NodeSourceService.ParseSeedSources(reader.ReadToEnd());
        }
        catch (Exception exception) when (exception is System.IO.IOException or InvalidOperationException)
        {
            AppLog.Write("seed", "Не удалось прочитать встроенные источники", exception);
            return new List<SourceDefinition>();
        }
    }

    private static List<ProxyNode> LoadAndroidSeed()
    {
        try
        {
            var assets = Android.App.Application.Context.Assets;
            var names = assets.List(string.Empty) ?? Array.Empty<string>();
            if (!names.Contains("seed.txt", StringComparer.Ordinal))
            {
                return new List<ProxyNode>();
            }

            using var stream = assets.Open("seed.txt");
            using var reader = new System.IO.StreamReader(stream);
            return NodeSourceService.ParseSeedLinks(reader.ReadToEnd());
        }
        catch (Exception exception) when (exception is System.IO.IOException or InvalidOperationException)
        {
            AppLog.Write("seed", "Не удалось прочитать встроенный набор серверов", exception);
            return new List<ProxyNode>();
        }
    }

    /// <summary>Снимок списка без блокировки: UI не ждёт разбора кэша и обновления источников.</summary>
    public static List<ProxyNode> Snapshot() => _snapshot.ToList();

    private static ProxyNode[]? _indexFor;
    private static Dictionary<string, ProxyNode>? _indexById;

    /// <summary>
    /// Индекс «Id → актуальный объект сервера» для опубликованного снимка. :probe
    /// возвращает результаты по Id, а за время партии список мог быть пересобран
    /// обновлением источников: писать статус в старый объект бесполезно.
    /// Индекс строится один раз на снимок и переиспользуется до следующего Merge.
    /// </summary>
    public static Dictionary<string, ProxyNode> IndexById()
    {
        var snapshot = _snapshot;
        var index = _indexById;
        if (index is not null && ReferenceEquals(_indexFor, snapshot))
        {
            return index;
        }

        index = new Dictionary<string, ProxyNode>(snapshot.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var node in snapshot)
        {
            index[node.Id] = node;
        }

        _indexFor = snapshot;
        _indexById = index;
        return index;
    }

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

    public static ProxyNode? Selected
    {
        get
        {
            // Без блокировки: шапка спрашивает выбранный сервер на каждом такте,
            // а разбор кэша и обновление источников идут в фоне.
            if (!_loaded)
            {
                return null;
            }

            var id = _selectedId;
            if (id is null)
            {
                return null;
            }

            // Ссылка на объект кэшируется: линейный поиск по тысячам серверов
            // на каждом такте не нужен.
            if (_selected is not null &&
                _selected.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            {
                return _selected;
            }

            _selected = _snapshot.FirstOrDefault(
                node => node.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            return _selected;
        }
    }

    public static void Select(ProxyNode node, bool persist = true)
    {
        lock (Gate)
        {
            _selectedId = node.Id;
            _selected = node;
        }

        if (persist && !PersistenceSuppressed)
        {
            Volatile.Write(ref _persistRequestedId, node.Id);
            PersistSelectedInBackground();
        }
    }

    /// <summary>Сбросить выбор в памяти, не меняя selected-node.json.</summary>
    public static void ClearSelection()
    {
        lock (Gate)
        {
            _selectedId = null;
            _selected = null;
        }
    }

    /// <summary>
    /// Пока true, <see cref="Select"/> меняет выбор только в памяти и не пишет
    /// <c>selected-node.json</c>. Нужно автопроверке отсева: она поднимает туннель
    /// на пробном сервере и не должна подменять выбор пользователя на диске.
    /// </summary>
    public static bool PersistenceSuppressed { get; set; }

    private static int _persistRunning;
    private static int _persistPending;
    /// <summary>Какой именно сервер просили сохранить (фиксируется в момент Select).</summary>
    private static string? _persistRequestedId;

    /// <summary>
    /// Пишет выбранный сервер в фоне: нажатие кнопок не должно ждать диск, а обновление
    /// шапки — тем более. Пока запись идёт, повторная не планируется; если выбор успел
    /// смениться, в файл попадёт уже новое значение (флаг pending обрабатывается в цикле).
    /// </summary>
    private static void PersistSelectedInBackground()
    {
        Interlocked.Exchange(ref _persistPending, 1);
        if (Interlocked.CompareExchange(ref _persistRunning, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                while (Interlocked.Exchange(ref _persistPending, 0) == 1)
                {
                    // Пишем ID, зафиксированный при обычном Select, а не текущий
                    // _selectedId: иначе уже запущенный воркер мог бы сохранить
                    // пробный сервер автопроверки отсева (PersistenceSuppressed).
                    var id = Volatile.Read(ref _persistRequestedId);
                    if (id is null)
                    {
                        break;
                    }

                    JsonFileStore.Write(SelectedPath, new SelectedNodeState { Id = id });
                }
            }
            catch (Exception exception)
            {
                AppLog.Write("nodes", "Не удалось сохранить выбранный сервер", exception);
            }
            finally
            {
                Interlocked.Exchange(ref _persistRunning, 0);
                // Выбор мог смениться в момент между последним чтением и сбросом флага.
                if (Volatile.Read(ref _persistPending) == 1)
                {
                    PersistSelectedInBackground();
                }
            }
        });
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

    /// <summary>Серверы в порядке выбора: личные, маскированные, быстрые.</summary>
    public static List<ProxyNode> OrderForConfig(IEnumerable<ProxyNode> nodes) =>
        nodes
            .Where(node => node.Status != NodeStatus.Dead && !string.IsNullOrWhiteSpace(node.OutboundJson))
            .OrderByDescending(node => node.IsMine)
            // Рабочие — выше непроверенных: иначе при лимите конфига высокооценённые,
            // но непроверенные вытесняют рабочих, и переключиться при сбое некуда.
            .ThenByDescending(node => node.Status == NodeStatus.Working)
            .ThenByDescending(node => node.RankScore)
            .ThenByDescending(node => node.DelayMs is not null)
            .ThenByDescending(node => node.OpenDomains)
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenBy(node => node.Protocol)
            .ToList();

    /// <summary>
    /// Лучший проверенный сервер по тем же правилам, что в Windows: если включён
    /// Telegram-канал — сначала с доступом к Telegram, затем личные, больше доменов,
    /// маскировка, задержка; предпочитается сервер в пределах <see cref="AppSettings.MaxDelayMs"/>.
    /// </summary>
    private static List<ProxyNode> RankedVerified()
    {
        var settings = Settings;
        return _snapshot
            .Where(node => node.Status == NodeStatus.Working &&
                           NodeAvailability.HasSuccess(node) &&
                           !string.IsNullOrWhiteSpace(node.OutboundJson) &&
                           (!settings.ConnectOnlyMine || node.IsMine))
            .OrderByDescending(node => NodeRanking.QualityStars(node))
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenByDescending(node => node.IsMine)
            .ThenByDescending(node => node.OpenDomains)
            .ThenByDescending(node => node.RankScore)
            .ToList();
    }

    private static ProxyNode? BestVerified(ProxyNode? fallback = null, Func<ProxyNode, bool>? filter = null)
    {
        var settings = Settings;
        var now = DateTime.UtcNow;
        var ranked = RankedVerified();
        if (filter is not null)
        {
            ranked = ranked.Where(filter).ToList();
        }

        var usable = ranked
            .Where(node => NodeAvailability.IsUsable(
                node, ProbeProfile.SelectionFreshMinutes, settings.ConnectOnlyMine, now))
            .ToList();
        var quick = usable.FirstOrDefault(
            node => node.DelayMs is not null && node.DelayMs <= settings.MaxDelayMs);
        return quick ?? usable.FirstOrDefault()
            // Свежих нет, но счётчики показывают рабочих: не отвечаем «серверов нет».
            ?? ranked.FirstOrDefault(node => IsCountableNow(node, settings.ConnectOnlyMine, now))
            ?? (fallback is not null && (filter is null || filter(fallback)) ? fallback : null);
    }

    /// <summary>
    /// Сервер для автоподключения: проверенный рабочий, открывающий больше заблокированных
    /// доменов, затем самый быстрый. Задержка null означает недавний провал
    /// (см. <c>NodeHealth</c>), поэтому такие серверы не берём. null — здоровых нет.
    /// </summary>
    private static ProxyNode? PickAutoNode(ProxyNode? selected, QuickService? preferService = null,
        Func<ProxyNode, bool>? filter = null)
    {
        // Автоподключение и пересборка после сбоя остаются в выбранном сервисе:
        // сначала сервер, открывающий его, и только потом общий «лучший».
        if (preferService is { } wanted)
        {
            var now = DateTime.UtcNow;
            var serviceKey = ServiceKey(wanted);
            var preferred = NodeFailover.Rank(
                    _snapshot,
                    serviceKey,
                    now,
                    Settings.ConnectOnlyMine,
                    filter: filter,
                    recheckMinutes: ProbeProfile.SelectionFreshMinutes)
                .FirstOrDefault(node => OpenedFor(node, wanted));
            if (preferred is null)
            {
                // Свежих нет — берём лучший ранее рабочий для сервиса по правилу
                // счётчиков (в том числе из стартового окна показа кэша): живость
                // подтвердит health-check через сам туннель.
                preferred = _snapshot
                    .Where(node => OpenedFor(node, wanted) &&
                                   IsCountableNow(node, Settings.ConnectOnlyMine, now) &&
                                   (filter is null || filter(node)))
                    .OrderByDescending(node => NodeRanking.ServiceQualityStars(node, serviceKey))
                    .ThenBy(node => node.DelayMs ?? int.MaxValue)
                    .ThenByDescending(node => node.OpenDomains)
                    .ThenByDescending(node => node.IsMine)
                    .FirstOrDefault();
            }

            if (preferred is not null)
            {
                return preferred;
            }
        }

        return BestVerified(selected, filter);
    }

    /// <summary>
    /// Запоминает лучший проверенный сервер по правилам Windows (Telegram, личные,
    /// домены, маскировка, задержка). Вызывается после проверки, чтобы вручную
    /// не выбирать «Лучший». Возвращает выбранный сервер или null, если живых нет.
    /// </summary>
    public static ProxyNode? SelectBestWorking()
    {
        lock (Gate)
        {
            var best = BestVerified();
            if (best is null)
            {
                return null;
            }

            if (!string.Equals(_selectedId, best.Id, StringComparison.OrdinalIgnoreCase))
            {
                _selectedId = best.Id;
                _selected = best;
                // Запись — в фоне: автопроверка вызывает это после каждой партии,
                // и синхронный диск на UI-потоке был лишней задержкой.
                if (!PersistenceSuppressed)
                {
                    PersistSelectedInBackground();
                }

                AppLog.Write("nodes", "Автоматически выбран лучший сервер: " + best.Name);
            }

            return best;
        }
    }

    /// <summary>Сервис, для которого кнопка главного экрана ищет уже проверенный сервер.</summary>
    public enum QuickService
    {
        Universal,
        YouTube,
        Telegram,
        Discord,
    }

    /// <summary>
    /// Сервер для быстрого подключения к сервису: сначала свежие проверенные серверы,
    /// затем — те, кого продолжают показывать счётчики (последняя удачная проверка прошла,
    /// подтверждённого провала не было). Правило счётчиков и кнопки одно: число на значке
    /// не должно расходиться с результатом нажатия. Живость выбранного всё равно проверяет
    /// :probe перед подключением. null — подходящих серверов нет.
    /// </summary>
    public static ProxyNode? PickForService(QuickService service, string? avoidId = null)
    {
        var now = DateTime.UtcNow;
        var recheckMinutes = ProbeProfile.SelectionFreshMinutes;
        var onlyMine = Settings.ConnectOnlyMine;
        var candidates = _snapshot
            .Where(node => (avoidId is null || !node.Id.Equals(avoidId, StringComparison.OrdinalIgnoreCase)) &&
                           OpenedFor(node, service))
            .ToList();

        // Сначала — качество выбранного сервиса (YouTube/Telegram/Discord оцениваются
        // по своим задержкам), затем самая низкая задержка и личные подписки.
        var serviceKey = ServiceKey(service);
        return Best(candidates.Where(node =>
                   NodeAvailability.IsUsable(node, recheckMinutes, onlyMine, now)))
               ?? Best(candidates.Where(node =>
                   IsCountableNow(node, onlyMine, now)));

        ProxyNode? Best(IEnumerable<ProxyNode> nodes) => nodes
            .OrderByDescending(node => NodeRanking.ServiceQualityStars(node, serviceKey))
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenByDescending(node => node.OpenDomains)
            .ThenByDescending(node => node.IsMine)
            .FirstOrDefault();
    }

    /// <summary>Ключ сервиса для общего порядка переключения (см. <see cref="NodeFailover"/>).</summary>
    public static string? ServiceKey(QuickService? service) => service switch
    {
        QuickService.YouTube => "youtube",
        QuickService.Telegram => "telegram",
        QuickService.Discord => "discord",
        QuickService.Universal => "universal",
        _ => null,
    };

    /// <summary>Разбирает сохранённый ключ сервиса; неизвестное значение — «Универсальный».</summary>
    public static QuickService ParseService(string? key) => key?.Trim().ToLowerInvariant() switch
    {
        "youtube" => QuickService.YouTube,
        "telegram" => QuickService.Telegram,
        "discord" => QuickService.Discord,
        _ => QuickService.Universal,
    };

    /// <summary>Любой рабочий сервер с доступом к сервису по правилу счётчиков (включая
    /// стартовое окно показа кэша — <see cref="IsCountableNow"/>): нужен, когда счётчик
    /// сервиса показывает серверы, а проверка занята — кнопка должна подключаться, а не
    /// отвечать «не проверенные». Перед подключением такой сервер всё равно проверяется
    /// скрытым ядром (PickVerifiedAsync) или health-check через туннель.</summary>
    public static ProxyNode? PickAnyForService(QuickService service, string? avoidId = null)
    {
        var serviceKey = ServiceKey(service);
        var now = DateTime.UtcNow;
        return _snapshot
            .Where(node => IsCountableNow(node, Settings.ConnectOnlyMine, now) &&
                           OpenedFor(node, service) &&
                           (avoidId is null || !node.Id.Equals(avoidId, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(node => NodeRanking.ServiceQualityStars(node, serviceKey))
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenByDescending(node => node.OpenDomains)
            .ThenByDescending(node => node.IsMine)
            .FirstOrDefault();
    }

    /// <summary>Есть ли у сервера подтверждённый доступ к сервису.</summary>
    public static bool OpenedFor(ProxyNode node, QuickService service) =>
        NodeAvailability.OpenedFor(node, ServiceKey(service) ?? "universal");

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
            Libbox.Libbox.CheckConfig(configJson);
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
