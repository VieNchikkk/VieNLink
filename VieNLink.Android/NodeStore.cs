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
internal static partial class NodeStore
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

            // Возвращаем серверы из скрытого списка в основной (как непроверенные):
            // после 1.4.94 скрытые не должны пропадать из списка, а перепроверяться.
            try
            {
                var hidden = HiddenNodeStore.TakeAll();
                if (hidden.Count > 0)
                {
                    var knownIds = new HashSet<string>(
                        Nodes.Select(node => node.Id), StringComparer.OrdinalIgnoreCase);
                    var restored = 0;
                    foreach (var node in hidden)
                    {
                        if (!knownIds.Add(node.Id))
                        {
                            continue;
                        }

                        node.Status = NodeStatus.Unknown;
                        node.FailCount = 0;
                        node.CheckedAtUtc = null;
                        node.DelayMs = null;
                        node.YoutubeOk = null;
                        node.TelegramOk = null;
                        node.UniversalOk = null;
                        node.DiscordOk = null;
                        node.OpenDomains = 0;
                        Nodes.Add(node);
                        restored++;
                    }

                    AppLog.Write("nodes", $"Возвращено из скрытых в список: {restored}");
                }
            }
            catch (Exception exception)
            {
                AppLog.Write("nodes", "Не удалось вернуть скрытые серверы в список", exception);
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
    /// Вшитые проверенные источники (assets/sources-seed.json): добавляются при первой
    /// установке к стандартным, чтобы приложение сразу имело проверенный набор подписок.
    /// </summary>
    private static List<SourceDefinition> LoadAndroidSeedSources()
    {
        try
        {
            var json = ReadAssetText("sources-seed.json");
            return json is null
                ? new List<SourceDefinition>()
                : NodeSourceService.ParseSeedSources(json);
        }
        catch (Exception exception) when (exception is System.IO.IOException or InvalidOperationException)
        {
            AppLog.Write("seed", "Не удалось прочитать встроенные источники", exception);
            return new List<SourceDefinition>();
        }
    }

    /// <summary>
    /// Встроенный стартовый набор серверов из assets/seed.txt. Его кладёт в сборку
    /// <c>publish-android.ps1</c> из файла, сгенерированного режимом SelfTest `exportseed`.
    /// В отладочной/тестовой сборке файла может не быть — это нормально.
    /// </summary>
    private static List<ProxyNode> LoadAndroidSeed()
    {
        try
        {
            var text = ReadAssetText("seed.txt");
            return text is null
                ? new List<ProxyNode>()
                : NodeSourceService.ParseSeedLinks(text);
        }
        catch (Exception exception) when (exception is System.IO.IOException or InvalidOperationException)
        {
            AppLog.Write("seed", "Не удалось прочитать встроенный набор серверов", exception);
            return new List<ProxyNode>();
        }
    }

    /// <summary>Читает текстовый файл из assets; null — файла нет в сборке.</summary>
    private static string? ReadAssetText(string name)
    {
        var assets = Android.App.Application.Context.Assets;
        if (assets is null)
        {
            return null;
        }

        var names = assets.List(string.Empty) ?? Array.Empty<string>();
        if (!names.Contains(name, StringComparer.Ordinal))
        {
            return null;
        }

        using var stream = assets.Open(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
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
}
