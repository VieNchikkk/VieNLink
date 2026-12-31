namespace VieNLink.Mobile;

internal static partial class NodeStore
{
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
}
