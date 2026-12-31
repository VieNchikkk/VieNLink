using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;

namespace VieNLink.Mobile;

public sealed partial class TunnelService : VpnService
{
    private static Timer? _healthTimer;

    private static int _healthFailures;

    /// <summary>Сервер, к которому относятся накопленные провалы health-check.</summary>
    private static string? _healthNodeId;

    /// <summary>
    /// Туннель подтверждён: через выбранный сервер реально прошёл проверочный запрос
    /// после запуска/переключения. Пока false, шапка, уведомление и виджет пишут
    /// «Проверяю сервер…», а не «Подключено»: TUN уже поднят, но трафик через сервер
    /// ещё не доказан (так было, когда сервер не отвечал, а статус врал минутами).
    /// </summary>
    private static volatile bool _confirmed;

    // Уточнение служб выбранного сервера по реальному трафику через туннель:
    // карточка «СЕРВЕР ОТКРЫВАЕТ» не должна показывать неполный набор (например,
    // только YT и TG, хотя Discord тоже работает).
    private static readonly SemaphoreSlim _serviceBadgeGate = new(1, 1);

    private static string? _serviceBadgesNodeId;

    private static DateTime _serviceBadgesCheckedAtUtc = DateTime.MinValue;

    /// <summary>Подключение подтверждено проверкой через активный туннель.</summary>
    public static bool IsConfirmed => _confirmed;

    /// <summary>
    /// Туннель поднят фоновой проверкой отсева, а не пользователем: UI не должен
    /// показывать такой туннель как «Подключено» и выбранный пользователем сервер.
    /// </summary>
    public static bool IsTestTunnel => _testTunnel;

    /// <summary>
    /// Туннель поднят фоновой автопроверкой отсева (RejectedBootCheckService), а не
    /// пользователем: health-check/подтверждение подключения его не трогают и не
    /// пересобирают конфиг под выбранный сервер.
    /// </summary>
    private static volatile bool _testTunnel;

    public static void BeginTestTunnel() => _testTunnel = true;

    public static void EndTestTunnel() => _testTunnel = false;

    /// <summary>
    /// Теги серверов, которые уже не ответили при проверке через туннель в этой попытке
    /// подключения. Нужен, чтобы быстрый перебор не возвращался по кругу к тому же
    /// мёртвому серверу (health-проверка не меняет статус/FailCount сервера).
    /// Очищается при новом ручном подключении, переключении и после подтверждения.
    /// </summary>
    private static readonly HashSet<string> _triedTags = new(StringComparer.Ordinal);

    private static bool IsTried(string tag)
    {
        lock (_triedTags)
        {
            return _triedTags.Contains(tag);
        }
    }

    private static void MarkTried(string tag)
    {
        lock (_triedTags)
        {
            _triedTags.Add(tag);
        }
    }

    private static void ClearTried()
    {
        lock (_triedTags)
        {
            _triedTags.Clear();
        }
    }

    private static HashSet<string> TriedSnapshot()
    {
        lock (_triedTags)
        {
            return new HashSet<string>(_triedTags, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Сервер переключён без перезапуска ядра (тёплое переключение через Clash API):
    /// подтверждение начинается заново, проверка — почти сразу, а не через 90 секунд.
    /// </summary>
    public static void NotifyNodeSwitched()
    {
        _testTunnel = false;
        _confirmed = false;
        _healthFailures = 0;
        ClearTried();
        _healthNodeId = NodeStore.Selected?.Id;
        Active?.RefreshNotification();
        TunnelWidget.Update(Android.App.Application.Context);
        ScheduleHealthTick(TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// Внешняя проверка заметила, что через туннель не идут данные (например, замер
    /// скорости не получил ни байта). Запускаем health-check сразу, не дожидаясь
    /// 90-секундного такта: он проверит реальные байты и при провале переключит сервер.
    /// </summary>
    internal static void RequestHealthCheck()
    {
        if (State == TunnelState.Running && !IsBypassMode && !_testTunnel && CoreRuntime.IsRunning)
        {
            Interlocked.Exchange(ref _healthRequested, 1);
            ScheduleHealthTick(TimeSpan.Zero);
        }
    }

    /// <summary>
    /// Проверка живости выбранного сервера раз в 90 секунд. После двух провалов подряд
    /// при включённом автопереключении выбирается другой сервер, уже загруженный в ядро.
    /// </summary>
    private void StartHealthMonitor()
    {
        if (_bypassMode || _healthTimer is not null || _testTunnel)
        {
            return;
        }

        _healthFailures = 0;
        // Первая проверка — почти сразу: «Подключено» должно означать, что трафик через
        // сервер уже идёт. Дальше — раз в 90 секунд, как и раньше.
        _healthTimer = new System.Threading.Timer(_ => _ = HealthTickAsync(), null,
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(90));
    }

    /// <summary>Быстрый повтор проверки, пока подключение ещё не подтверждено или только
    /// что переключились на другой сервер (обычный такт — 90 секунд).</summary>
    private static void ScheduleHealthTick(TimeSpan delay)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            var active = Active;
            if (active is not null && State == TunnelState.Running && !IsBypassMode &&
                !_testTunnel && CoreRuntime.IsRunning)
            {
                await active.HealthTickAsync().ConfigureAwait(false);
            }
        });
    }

    private void StopHealthMonitor()
    {
        _healthTimer?.Dispose();
        _healthTimer = null;
        _healthFailures = 0;
    }

    private static int _healthBusy;

    /// <summary>Запрошена немедленная проверка; если такт уже шёл, повторим его после завершения.</summary>
    private static int _healthRequested;

    /// <summary>
    /// Проверяет через выбранный сервер те службы, которые ещё не отмечены, и
    /// дописывает подтверждённые (только true — ранее проверенные не стираем).
    /// Проверка идёт через Clash API именно этим исходящим (тот же путь, что у
    /// health-check и зонда), поэтому не зависит от маршрутизации сайтов и
    /// смешанного порта; карточка «СЕРВЕР ОТКРЫВАЕТ» показывает Discord, если
    /// он через сервер реально открывается. Работает в фоне после подтверждения
    /// подключения, не чаще раза в 10 минут на сервер.
    /// </summary>
    private static async Task RefreshSelectedServiceBadgesAsync(ProxyNode selected)
    {
        if (!await _serviceBadgeGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var now = DateTime.UtcNow;
            // Повторная проверка недостающих служб — не чаще раза в минуту: если
            // отметка пропала (например, скрытая проверка не подтвердила Discord через
            // Clash API), карточка восстановит значок на ближайшем health-check, а не
            // через 10 минут.
            if (string.Equals(_serviceBadgesNodeId, selected.Id, StringComparison.OrdinalIgnoreCase) &&
                now - _serviceBadgesCheckedAtUtc < TimeSpan.FromMinutes(1))
            {
                return;
            }

            if (State != TunnelState.Running || IsBypassMode || _testTunnel || !CoreRuntime.IsRunning)
            {
                return;
            }

            // Узел перечитываем из магазина: за время работы :probe/слияния мог
            // появиться новый экземпляр с тем же Id, и правка старого объекта
            // осталась бы на экране невидимой (жалоба: Discord работает, а значка нет).
            var node = NodeStore.Selected;
            if (node is null || !node.Id.Equals(selected.Id, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Android.Util.Log.Info("VieNLinkSvc",
                $"refresh start node={node.Name} yt={node.YoutubeOk} tg={node.TelegramOk} ds={node.DiscordOk} univ={node.UniversalOk}");

            var missing = new List<NodeStore.QuickService>();
            if (node.YoutubeOk != true)
            {
                missing.Add(NodeStore.QuickService.YouTube);
            }

            if (node.TelegramOk != true && !DeviceProfile.IsTelevision)
            {
                missing.Add(NodeStore.QuickService.Telegram);
            }

            if (node.DiscordOk != true && !DeviceProfile.IsTelevision)
            {
                missing.Add(NodeStore.QuickService.Discord);
            }

            if (node.UniversalOk != true)
            {
                missing.Add(NodeStore.QuickService.Universal);
            }

            if (missing.Count == 0)
            {
                // Все службы уже подтверждены — не ставим десятиминутную паузу:
                // если флаг позже сбросится (например, скрытой проверкой), следующий
                // же health-check перепроверит службу смешанным трафиком, а не через
                // 10 минут.
                _serviceBadgesNodeId = node.Id;
                _serviceBadgesCheckedAtUtc = DateTime.MinValue;
                return;
            }

            var urlsByService = new Dictionary<NodeStore.QuickService, string[]>
            {
                [NodeStore.QuickService.YouTube] = new[]
                {
                    "https://www.youtube.com/",
                    "https://redirector.googlevideo.com/generate_204",
                },
                [NodeStore.QuickService.Telegram] = new[]
                {
                    "https://t.me/",
                    "https://web.telegram.org/",
                },
                [NodeStore.QuickService.Discord] = new[]
                {
                    "https://discord.com/api/v9/gateway",
                    "https://discord.com/",
                },
                // На ТВ «универсальный» — это Zona: проверяем её адреса, а не
                // Cloudflare, иначе значок Zona ставился бы серверу без Zona.
                [NodeStore.QuickService.Universal] = DeviceProfile.IsTelevision
                    ? new[]
                    {
                        "https://az1.zona.pub/",
                        "https://sync.zonasearch.com/",
                    }
                    : new[]
                    {
                        "https://cp.cloudflare.com/generate_204",
                    },
            };

            var changed = false;
            using (var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret))
            {
                foreach (var service in missing)
                {
                    var current = NodeStore.Selected;
                    if (current is null ||
                        !current.Id.Equals(selected.Id, StringComparison.OrdinalIgnoreCase) ||
                        State != TunnelState.Running || _testTunnel || !CoreRuntime.IsRunning)
                    {
                        return;
                    }

                    if (!urlsByService.TryGetValue(service, out var urls))
                    {
                        continue;
                    }

                    // Сначала пробуем реальный трафик через смешанный порт (тем же
                    // путём, которым ходит браузер/приложение Discord и которым
                    // проверено, что discord.com через этот сервер отвечает 200).
                    // Затем — Clash API выбранного исходящего. Достаточно любого успеха:
                    // Clash-тест может не пройти из-за особенностей ядра/URL, хотя
                    // служба через сервер реально работает (жалоба: Discord работает,
                    // а значка нет).
                    int? delay = null;
                    // На ТВ «универсальный» — Zona (маленькие страницы az1/sync),
                    // смешанный трафик для него не показателен: проверяем Clash API.
                    var trafficOk = !(DeviceProfile.IsTelevision &&
                                      service == NodeStore.QuickService.Universal) &&
                                   await NetworkProbe.HasServiceTrafficAsync(service, CancellationToken.None)
                                       .ConfigureAwait(false);
                    Android.Util.Log.Info("VieNLinkSvc",
                        $"service={NodeStore.ServiceKey(service)} node={current.Name} mixedTraffic={trafficOk}");
                    if (trafficOk)
                    {
                        delay = 1;
                    }
                    else
                    {
                        foreach (var url in urls)
                        {
                            delay = await api.TestDelayAsync(current.Tag, 5000, CancellationToken.None, url)
                                .ConfigureAwait(false);
                            if (delay is not null)
                            {
                                break;
                            }
                        }

                        Android.Util.Log.Info("VieNLinkSvc",
                            $"service={NodeStore.ServiceKey(service)} node={current.Name} clashDelay={delay}");
                    }

                    if (delay is null)
                    {
                        continue;
                    }

                    switch (service)
                    {
                        case NodeStore.QuickService.YouTube:
                            current.YoutubeOk = true;
                            current.YoutubeDelayMs ??= delay;
                            break;
                        case NodeStore.QuickService.Telegram:
                            current.TelegramOk = true;
                            current.TelegramDelayMs ??= delay;
                            break;
                        case NodeStore.QuickService.Discord:
                            current.DiscordOk = true;
                            current.DiscordDelayMs ??= delay;
                            break;
                        case NodeStore.QuickService.Universal:
                            current.UniversalOk = true;
                            current.DelayMs ??= delay;
                            break;
                    }

                    changed = true;
                    AppLog.Write("health",
                        $"«{NodeDisplay.Name(current)}»: подтверждена служба " +
                        $"{NodeStore.ServiceKey(service)} через выбранный исходящий ({delay} мс)");
                }
            }

            _serviceBadgesNodeId = selected.Id;
            // Повтор — не раньше чем через минуту (сервер мог быть занят/не ответил
            // в этот момент, а служба уже работает).
            _serviceBadgesCheckedAtUtc = DateTime.UtcNow;
            if (changed)
            {
                NodeStore.InvalidateCountsNow();
                NodeStore.SaveNodes();
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("health", "Не удалось уточнить службы выбранного сервера", exception);
        }
        finally
        {
            _serviceBadgeGate.Release();
        }
    }

    private async Task HealthTickAsync()
    {
        if (Interlocked.CompareExchange(ref _healthBusy, 1, 0) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _healthRequested, 0);
        try
        {
            if (State != TunnelState.Running || IsBypassMode || _testTunnel || !CoreRuntime.IsRunning)
            {
                return;
            }

            NodeStore.EnsureLoaded();
            var settings = NodeStore.Settings;
            var canFailover = settings.AutoFailover && !settings.AutomationPaused;

            // Нет ни Wi-Fi, ни мобильной сети — это не смерть сервера. Без проверки
            // устройство в фоне (Doze, экран выключен) переключалось бы зря.
            if (!HasUnderlyingNetwork())
            {
                return;
            }

            var selected = NodeStore.Selected;
            if (selected is null)
            {
                AppLog.Write("health", "Автопереключение: выбранный сервер неизвестен, беру загруженный");
                if (await SwitchToLoadedNodeAsync(null).ConfigureAwait(false) is null)
                {
                    AppLog.Write("health", "Автопереключение: загруженных рабочих серверов нет");
                    if (canFailover)
                    {
                        ScheduleHealthTick(TimeSpan.FromSeconds(5));
                    }
                    else
                    {
                        _confirmed = true;
                    }
                }
                else
                {
                    ScheduleHealthTick(TimeSpan.FromSeconds(1));
                }

                return;
            }

            var loaded = CoreRuntime.LoadedTags;
            if (!loaded.Contains(selected.Tag))
            {
                // Фоновая проверка могла выбрать сервер, которого нет в текущем конфиге.
                // Проверять его тег бессмысленно — сразу переключаемся на загруженный.
                var switched = await SwitchToLoadedNodeAsync(selected).ConfigureAwait(false);
                if (switched is not null)
                {
                    AppLog.Write("health", "Автопереключение: выбранный сервер вне конфига, выбран загруженный");
                    _healthFailures = 0;
                    _confirmed = false;
                    ScheduleHealthTick(TimeSpan.FromSeconds(1));
                    return;
                }

                if (!canFailover)
                {
                    _confirmed = true;
                    return;
                }

                // Запасного в текущем конфиге нет — пересобираем конфиг под выбранный
                // сервер и перезапускаем ядро. Раньше здесь был только журнал, и после
                // фоновой проверки (или долгого Wi-Fi) туннель навсегда оставался
                // на старом сервере, которого уже нет в выбранных.
                var rebuilt = NodeStore.BuildTunnelConfig(
                    out var error, preferWorking: false, preferService: PreferredService);
                if (rebuilt is null)
                {
                    AppLog.Write("health",
                        "Автопереключение: выбранного сервера нет в конфиге, пересобрать не удалось: " + error);
                    ScheduleHealthTick(TimeSpan.FromSeconds(10));
                    return;
                }

                StartCore(rebuilt);
                UpdateNodeLabel(NodeStore.Selected?.DisplayDelay);
                AppLog.Write("health",
                    "Автопереключение: выбранного сервера нет в конфиге — конфиг пересобран под выбранный");
                _healthFailures = 0;
                ScheduleHealthTick(TimeSpan.FromSeconds(1));
                return;
            }

            int? delay = null;
            // Пока подключение не подтверждено, проверяем быстрее и переключаемся после
            // первого же провала: «Подключено» не должно гореть на мёртвом сервере минутами.
            var timeoutMs = _confirmed ? 5000 : 3000;
            var preferredService = PreferredService;
            var route = SettingsStore.Current;
            string? probeUrl = null;
            if (route.SiteRouteMode == SiteRouteMode.OnlyListed)
            {
                probeUrl = "https://cp.cloudflare.com/generate_204";
                var site = route.SiteList
                    .Split(new[] { '\r', '\n', ';', ',' }, StringSplitOptions.RemoveEmptyEntries |
                                                              StringSplitOptions.TrimEntries)
                    .FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(site))
                {
                    probeUrl = site.Contains("://", StringComparison.Ordinal)
                        ? site
                        : "https://" + site.Trim('/') + "/";
                }
            }

            // Задержка и реальный трафик проверяются для выбранного сервиса (YouTube,
            // Telegram, Discord) или универсального доступа. Раньше Telegram/Discord
            // проверялись по Cloudflare: сервер без нужного сервиса выглядел «Подключено».
            var delayUrls = probeUrl is not null
                ? new[] { probeUrl }
                : preferredService switch
                {
                    NodeStore.QuickService.YouTube => new[]
                    {
                        "https://www.youtube.com/",
                        "https://redirector.googlevideo.com/generate_204",
                    },
                    NodeStore.QuickService.Telegram => new[]
                    {
                        "https://t.me/",
                        "https://web.telegram.org/",
                    },
                    NodeStore.QuickService.Discord => new[]
                    {
                        // Тот же зонд API-шлюза, что у проверки/подтверждения:
                        // корень discord.com тяжёлый и у части серверов ложно
                        // не проходит, а Discord при этом работает.
                        "https://discord.com/api/v9/gateway",
                        "https://discord.com/",
                    },
                    _ => new[]
                    {
                        "https://cp.cloudflare.com/generate_204",
                        "https://www.youtube.com/generate_204",
                    },
                };

            using (var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret))
            {
                foreach (var delayUrl in delayUrls)
                {
                    delay = await api.TestDelayAsync(selected.Tag, timeoutMs, CancellationToken.None,
                        delayUrl).ConfigureAwait(false);
                    if (delay is not null)
                    {
                        break;
                    }
                }
            }

            // Лёгкий /generate_204 проходит даже у перегруженного узла, который отдаёт
            // заголовки и зависает на теле ответа (YouTube тогда показывает ленту без
            // картинок и вечное буферизуется, хотя горит «Подключено»). Требуем реальные
            // байты через mixed-порт именно для выбранного сервиса. До подтверждения
            // одного провала достаточно.
            if (delay is not null && State == TunnelState.Running && !_testTunnel && CoreRuntime.IsRunning)
            {
                if (!await NetworkProbe.HasServiceTrafficAsync(
                        preferredService, CancellationToken.None, probeUrl).ConfigureAwait(false))
                {
                    if (NodeStore.Selected?.Id != selected.Id)
                    {
                        return;
                    }

                    delay = null;
                    AppLog.Write("health",
                        $"«{NodeDisplay.Name(selected)}»: заголовки приходят, но данные " +
                        $"для «{ServiceLabel(preferredService)}» не идут");
                }
            }

            // Пока шёл запрос, пользователь мог нажать «Дальше» — сбой старого сервера
            // не должен уменьшать счётчики или переключать только что выбранный.
            if (NodeStore.Selected?.Id != selected.Id)
            {
                return;
            }

            // Счётчик провалов принадлежит конкретному серверу: после переключения
            // на свежий он не должен сразу получить «2/2» от провалов старого.
            if (!string.Equals(_healthNodeId, NodeStore.Selected?.Id, StringComparison.OrdinalIgnoreCase))
            {
                _healthNodeId = NodeStore.Selected?.Id;
                _healthFailures = 0;
            }

            if (delay is not null)
            {
                _healthFailures = 0;
                if (!_confirmed)
                {
                    _confirmed = true;
                    ClearTried();
                    AppLog.Write("health", $"Подключение подтверждено: {NodeDisplay.Name(selected)}");
                    Active?.RefreshNotification();
                    TunnelWidget.Update(Android.App.Application.Context);
                }

                // Дополняем отметки служб выбранного сервера по факту: раньше при
                // подключении к серверу, найденному под YouTube/Telegram, карточка
                // показывала только YT/TG, хотя Discord через него тоже работал.
                _ = RefreshSelectedServiceBadgesAsync(selected);
                return;
            }

            // До подтверждения достаточно одного провала: сервер должен был открыть
            // проверочный адрес сразу после запуска. После подтверждения — три провала
            // подряд (90 с), чтобы не дёргать работающий сервер из-за случайного сбоя.
            var threshold = _confirmed ? 3 : 1;
            _healthFailures++;
            AppLog.Write("health", $"Сервер не ответил ({_healthFailures}/{threshold})");
            if (_healthFailures < threshold)
            {
                // После подтверждения не ждём 90-секундного такта: три быстрых провала
                // подряд (с паузой 8 с) меняют залипший сервер за десятки секунд.
                ScheduleHealthTick(TimeSpan.FromSeconds(8));
                return;
            }

            if (!canFailover)
            {
                // Автопереключение выключено или автоматика на паузе: переключать не на что,
                // но и вечное «Проверяю сервер…» показывать не нужно.
                _confirmed = true;
                _healthFailures = 0;
                return;
            }

            _healthFailures = 0;
            _confirmed = false;
            // Запоминаем провалившийся сервер: health-проверка не меняет его статус,
            // и без этого пересборка конфига выбирала бы тот же мёртвый сервер по кругу.
            MarkTried(selected.Tag);
            var tried = TriedSnapshot();

            // Сервер не открывает проверочный адрес — переключаемся.
            // Статус и FailCount не меняем: проверка через активный туннель зависит
            // от маршрута (например, «только сайты из списка») и не доказывает смерть.

            var family = NodeRanking.Family(selected);
            var serviceKey = NodeStore.ServiceKey(preferredService);
            var nowFailover = DateTime.UtcNow;
            var failoverPool = NodeStore.Snapshot()
                .Where(node => node.Id != selected.Id && loaded.Contains(node.Tag))
                .ToList();
            var notTried = (ProxyNode node) => !tried.Contains(node.Tag);
            // Выбранный сервис важнее скорости: сначала живой сервер, открывающий его,
            // затем следующий лучший из других. Сначала свежие (окно выбора шире
            // 10-минутного такта фона), затем — ранее рабочие по счётчикам: это всё
            // равно быстрее, чем перезапуск ядра с новым конфигом.
            // Уже провалившиеся в этой попытке не берём.
            var replacement = NodeFailover.Rank(
                    failoverPool,
                    serviceKey,
                    nowFailover,
                    NodeStore.Settings.ConnectOnlyMine,
                    family,
                    filter: notTried,
                    recheckMinutes: ProbeProfile.SelectionFreshMinutes)
                .FirstOrDefault()
                ?? NodeFailover.RankCountable(
                    failoverPool,
                    serviceKey,
                    nowFailover,
                    NodeStore.Settings.ConnectOnlyMine,
                    family,
                    filter: notTried)
                .FirstOrDefault();
            if (replacement is null)
            {
                // Запасного сервера в текущем конфиге нет: пересобираем конфиг по тем же
                // правилам, что и при обычном подключении, сохраняя выбранный сервис.
                var rebuilt = NodeStore.BuildTunnelConfig(
                    out var error, preferWorking: true, preferService: PreferredService,
                    filter: node => !tried.Contains(node.Tag));
                if (rebuilt is null)
                {
                    AppLog.Write("health", "Автопереключение: " + error);
                    ScheduleHealthTick(TimeSpan.FromSeconds(10));
                    return;
                }

                var candidate = NodeStore.Selected;
                if (candidate is null || candidate.Id == selected.Id || tried.Contains(candidate.Tag) ||
                    string.Equals(rebuilt, _lastConfigJson, StringComparison.Ordinal))
                {
                    // Нового сервера нет (или конфиг тот же) — ядро не перезапускаем,
                    // иначе получился бы бесконечный цикл «перезапуск → проверка».
                    AppLog.Write("health", "Автопереключение: новых рабочих серверов нет — повторю позже");
                    ScheduleHealthTick(TimeSpan.FromSeconds(10));
                    return;
                }

                StartCore(rebuilt);
                UpdateNodeLabel(NodeStore.Selected?.DisplayDelay);
                AppLog.Write("health", "Автопереключение: конфиг пересобран");
                ScheduleHealthTick(TimeSpan.FromSeconds(1));
                return;
            }

            using var switchApi = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret);
            await switchApi.SelectAsync(SingBoxConfigBuilder.SelectorTag, replacement.Tag, CancellationToken.None)
                .ConfigureAwait(false);
            NodeStore.Select(replacement);
            _healthNodeId = replacement.Id;
            UpdateNodeLabel(replacement.DisplayDelay);
            AppLog.Write("health",
                $"Автопереключение: {NodeRanking.Family(selected)} → {NodeRanking.Family(replacement)}");
            ScheduleHealthTick(TimeSpan.FromSeconds(1));
        }
        catch (Exception exception)
        {
            AppLog.Write("health", "Проверка живости сервера не удалась", exception);
        }
        finally
        {
            Volatile.Write(ref _healthBusy, 0);
            // Пока шёл такт, мог поступить запрос немедленной проверки (например,
            // замер скорости не получил данных). Он не должен теряться из-за того,
            // что HealthTickAsync в тот момент уже выполнялся.
            if (Interlocked.Exchange(ref _healthRequested, 0) == 1 &&
                State == TunnelState.Running && !IsBypassMode && !_testTunnel && CoreRuntime.IsRunning)
            {
                ScheduleHealthTick(TimeSpan.Zero);
            }
        }
    }

    /// <summary>
    /// Переключает selector на рабочий сервер, который уже загружен в текущий конфиг.
    /// null — подходящего нет. Нужен, когда выбранный сервер выпал из конфига
    /// (например, его выбрала фоновая проверка) — иначе health-check тестирует
    /// несуществующий тег и «не переключается».
    /// </summary>
    private static async Task<ProxyNode?> SwitchToLoadedNodeAsync(ProxyNode? avoid)
    {
        var loaded = CoreRuntime.LoadedTags;
        var nowSwitch = DateTime.UtcNow;
        var switchPool = NodeStore.Snapshot().Where(node => loaded.Contains(node.Tag)).ToList();
        var serviceKey = NodeStore.ServiceKey(PreferredService);
        var notTried = (ProxyNode node) =>
            (avoid is null || node.Id != avoid.Id) && !IsTried(node.Tag);
        var candidate = NodeFailover.Rank(
                switchPool,
                serviceKey,
                nowSwitch,
                NodeStore.Settings.ConnectOnlyMine,
                filter: notTried,
                recheckMinutes: ProbeProfile.SelectionFreshMinutes)
            .FirstOrDefault()
            ?? NodeFailover.RankCountable(
                switchPool,
                serviceKey,
                nowSwitch,
                NodeStore.Settings.ConnectOnlyMine,
                filter: notTried)
            .FirstOrDefault();
        if (candidate is null)
        {
            return null;
        }

        try
        {
            using var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret);
            await api.SelectAsync(SingBoxConfigBuilder.SelectorTag, candidate.Tag, CancellationToken.None)
                .ConfigureAwait(false);
            NodeStore.Select(candidate);
            UpdateNodeLabel(candidate.DisplayDelay);
            return candidate;
        }
        catch (Exception exception)
        {
            AppLog.Write("health", "Не удалось переключиться на загруженный сервер", exception);
            return null;
        }
    }

    /// <summary>Есть ли у устройства настоящая сеть (Wi-Fi/мобильная), а не только наш VPN.</summary>
    private bool HasUnderlyingNetwork()
    {
        try
        {
            foreach (var state in NetworkRegistry.Snapshot())
            {
                var capabilities = state.Capabilities;
                if (capabilities is null)
                {
                    continue;
                }

                if (capabilities.HasTransport(TransportType.Wifi) ||
                    capabilities.HasTransport(TransportType.Cellular) ||
                    capabilities.HasTransport(TransportType.Ethernet))
                {
                    return true;
                }
            }
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "проверка сети: " + exception.Message);
        }

        return true;
    }
}
