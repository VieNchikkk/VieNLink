using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;

namespace VieNLink.Mobile;

public enum TunnelState
{
    Stopped = 0,

    /// <summary>Служба запущена, ядро поднимается: TUN ещё не готов.</summary>
    Starting = 1,

    Running = 2,
}

/// <summary>
/// Служба VPN: поднимает TUN и отдаёт его файловый дескриптор ядру libbox.
/// Ядро само применяет конфиг sing-box (TUN-инбаунд, маршруты, outbound'ы),
/// служба отвечает только за разрешение, fd и защиту собственных сокетов.
/// </summary>
[Service(Exported = true, Permission = "android.permission.BIND_VPN_SERVICE",
    ForegroundServiceType = ForegroundService.TypeSpecialUse)]
[IntentFilter(new[] { "android.net.VpnService" })]
public sealed class TunnelService : VpnService
{
    private const int NotificationId = 1001;
    private const string ChannelId = "vienlink-tunnel";

    private static string? _nodeLabel;

    public const string ActionStart = "com.vienlink.app.START";
    public const string ActionStop = "com.vienlink.app.STOP";

    /// <summary>Автозапуск (загрузка, плитка, восстановление): конфиг собирается внутри службы.</summary>
    public const string ActionAuto = "com.vienlink.app.AUTO";

    /// <summary>TUN-обход без сервера: TUN → встроенный форвардер с фрагментацией TLS.</summary>
    public const string ActionBypass = "com.vienlink.app.BYPASS";

    /// <summary>Стратегия фрагментации TUN-обхода (имя <see cref="StreamFragmentMode"/>).</summary>
    public const string ExtraStrategy = "strategy";

    /// <summary>Готовый конфиг sing-box из <c>SingBoxConfigBuilder</c>; если нет — прямой выход.</summary>
    public const string ExtraConfig = "config";

    /// <summary>Остановка тестового туннеля из самой автопроверки отсева (не пользователем).</summary>
    public const string ExtraInternalStop = "com.vienlink.app.INTERNAL_STOP";

    private const string SessionName = "VieNLink";
    private const string DefaultTunAddress = "172.19.0.1";

    /// <summary>
    /// Временный конфиг для проверки связки: TUN + прямой выход без сервера.
    /// Если туннель поднялся и интернет работает — ядро, fd и маршруты связаны верно.
    /// Сюда же будет подставляться конфиг из <c>SingBoxConfigBuilder</c>.
    /// </summary>
    private const string DirectTunConfig = """
    {
      "log": { "level": "warn" },
      "dns": {
        "servers": [
          { "type": "udp", "tag": "remote", "server": "1.1.1.1" }
        ],
        "final": "remote"
      },
      "inbounds": [
        {
          "type": "tun",
          "tag": "tun-in",
          "address": [ "172.19.0.1/30" ],
          "mtu": 1500,
          "auto_route": true,
          "stack": "gvisor"
        }
      ],
      "outbounds": [ { "type": "direct", "tag": "direct" } ],
      "route": { "final": "direct", "auto_detect_interface": true }
    }
    """;

    private static TunnelState _state = TunnelState.Stopped;

    /// <summary>
    /// Состояние туннеля. Время подключения обновляется здесь же: экраны показывают,
    /// сколько держится соединение, не заводя собственный таймер.
    /// </summary>
    public static TunnelState State
    {
        get => _state;
        private set
        {
            if (_state == value)
            {
                return;
            }

            _state = value;
            StartedAtUtc = value switch
            {
                TunnelState.Running => DateTime.UtcNow,
                TunnelState.Stopped => null,
                _ => StartedAtUtc,
            };
        }
    }

    /// <summary>Когда туннель перешёл в «работает»; null — не подключён. Для времени сессии в интерфейсе.</summary>
    public static DateTime? StartedAtUtc { get; private set; }

    /// <summary>
    /// Последняя причина, по которой туннель не поднялся: экраны пишут её вместо
    /// молчаливого «VPN не подключён». Сбрасывается при новом запуске и ручном отключении.
    /// </summary>
    public static string? LastError { get; private set; }

    /// <summary>
    /// Последний запуск не создал TUN: слот VPN занят другим приложением (Happ и т.п.)
    /// или нет разрешения. В отличие от <see cref="LastError"/> переживает <see cref="StopTunnel"/>:
    /// фоновой проверке отсева нужно отличить это от провала сервера.
    /// </summary>
    public static bool LastTunDenied { get; private set; }

    /// <summary>Сбросить признак занятого слота перед новой попыткой подключения.</summary>
    public static void ClearTunDenied() => LastTunDenied = false;

    /// <summary>
    /// Текущая служба для платформы libbox: из неё берутся TUN и protect.
    /// null — ядро работает в режиме проверки серверов, TUN не нужен.
    /// </summary>
    public static TunnelService? Active { get; private set; }

    private static NodeStore.QuickService? _activeService;

    /// <summary>
    /// Сервис, выбранный кнопкой на главном экране. Хранится в службе, а не в Activity:
    /// переживает пересоздание экрана и задаёт приоритет при переключении серверов.
    /// null — подключались к конкретному серверу, приоритета сервиса нет.
    /// Выбор сервиса сохраняется в настройках для автоподключения при следующем открытии;
    /// сброс в null (отключение/конкретный сервер) сохранённый сервис не стирает.
    /// </summary>
    internal static NodeStore.QuickService? ActiveService
    {
        get => _activeService;
        set
        {
            _activeService = value;
            if (value is { } selected)
            {
                var key = NodeStore.ServiceKey(selected) ?? "universal";
                var settings = AndroidSettingsStore.Current;
                if (!string.Equals(settings.LastService, key, StringComparison.Ordinal))
                {
                    settings.LastService = key;
                    AndroidSettingsStore.Save();
                }
            }
        }
    }

    /// <summary>Сервис, к которому подключались последним (переживает перезапуск приложения).</summary>
    internal static NodeStore.QuickService SavedService =>
        NodeStore.ParseService(AndroidSettingsStore.Current.LastService);

    /// <summary>
    /// Приоритетный сервис для автоподключения и переключений: выбранный в текущей
    /// сессии или сохранённый с прошлого раза.
    /// </summary>
    internal static NodeStore.QuickService PreferredService => ActiveService ?? SavedService;

    private ParcelFileDescriptor? _tunDescriptor;
    private bool _tunDenied;
    private ConnectivityManager? _connectivity;
    private Libbox.IInterfaceUpdateListener? _interfaceListener;
    private DefaultNetworkCallback? _networkCallback;
    private bool _bypassMode;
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
    private CancellationTokenSource? _autoTuneCts;
    private static DateTime _lastAutoTuneUtc;

    /// <summary>
    /// Последний конфиг ядра: по нему пересоздаётся VPN-сеть, если Android
    /// пометил частный DNS сломанным и приложения остались без резолва.
    /// </summary>
    private string? _lastConfigJson;
    private static Timer? _privateDnsTimer;
    private static int _privateDnsRestarts;
    private static DateTime _lastPrivateDnsRestartUtc = DateTime.MinValue;
    private static DateTime _lastPrivateDnsHintUtc = DateTime.MinValue;
    /// <summary>Текущая остановка вызвана нашей же проверкой DNS, а не пользователем.</summary>
    private static bool _privateDnsSelfRestart;

    /// <summary>Служба поднимает TUN-обход: проверка серверов в отдельном процессе недоступна.</summary>
    public static bool IsBypassMode { get; private set; }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        Active = this;

        if (intent?.Action == ActionStop)
        {
            // Остановка тоже может прийти через startForegroundService (например, из
            // PendingIntent или оболочки): Android в этом случае всё равно требует
            // вызвать startForeground, иначе через ~5 секунд процесс падает с
            // ForegroundServiceDidNotStartInTimeException и приложение сворачивается.
            StartForegroundNotification();
            if (!_testTunnel)
            {
                LastError = null;
            }

            LastTunDenied = false;
            // Явная остановка пользователем во время автопроверки отсева: прерываем
            // проверку, чтобы она не записала ложный провал сервера и не подняла
            // следующий тестовый туннель. Внутренняя остановка тестового туннеля
            // самой автопроверкой помечена ExtraInternalStop и проверку не отменяет.
            if (intent?.GetBooleanExtra(ExtraInternalStop, false) != true)
            {
                RejectedBootCheckService.CancelIfRunning();
            }

            StopTunnel();
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        // Уведомление обязательно: без foreground-службы Android убивает туннель в фоне.
        StartForegroundNotification();

        // Система перезапустила службу после остановки процесса: intent пустой.
        // Раньше в этом случае поднимался прямой TUN без сервера (интернет «есть»,
        // а прокси нет), а health-check не мог ничего переключить. Восстанавливаем
        // последний режим: TUN-обход или прокси-сервер.
        if (intent is null)
        {
            return RestoreAfterSystemRestart()
                ? StartCommandResult.Sticky
                : StartCommandResult.NotSticky;
        }

        if (intent?.Action == ActionBypass)
        {
            // В ТВ-сборке TUN-обход вырезан: службу не запускаем.
            if (DeviceProfile.IsTelevision)
            {
                AppLog.Write("android", "TUN-обход отключён в ТВ-сборке");
                StopTunnel();
                StopSelf();
                return StartCommandResult.NotSticky;
            }

            if (State == TunnelState.Running && !_bypassMode)
            {
                // Режимы взаимоисключающие: обход не поднимаем поверх прокси-сервера.
                AppLog.Write("android", "Обход не включён: работает прокси-сервер");
                return StartCommandResult.Sticky;
            }

            // Передаём имя режима, а не индекс: порядок списка в интерфейсе и в Core
            // может отличаться (RecordSplit показывается первым).
            var requested = intent.GetStringExtra(ExtraStrategy);
            var mode = Enum.TryParse<StreamFragmentMode>(requested, out var parsed)
                ? parsed
                : StreamFragmentMode.RecordSplit;
            StartBypass(mode);
            return StartCommandResult.Sticky;
        }

        if (State == TunnelState.Running && _bypassMode)
        {
            // Сервер не поднимаем поверх TUN-обхода.
            AppLog.Write("android", "Сервер не включён: работает TUN-обход");
            return StartCommandResult.Sticky;
        }

        _bypassMode = false; IsBypassMode = false;
        if (AndroidSettingsStore.Current.LastRunWasBypass)
        {
            AndroidSettingsStore.Current.LastRunWasBypass = false;
            AndroidSettingsStore.Save();
        }

        if (intent?.Action == ActionAuto)
        {
            // После загрузки человека нет: нельзя поднимать туннель на сервере, который
            // умер, пока телефон был выключен. BuildTunnelConfig выберет рабочий.
            ClearTried();
            // Автоподключение (плитка/после перезагрузки/открытие): лучший сервер
            // для сохранённого сервиса (YouTube/Telegram/Discord/Универсальный).
            var autoConfig = NodeStore.BuildTunnelConfig(
                out var autoError, preferWorking: true, preferService: PreferredService);
            if (autoConfig is null)
            {
                AppLog.Write("android", "Автоподключение невозможно: " + autoError);
                StopTunnel();
                StopSelf();
                return StartCommandResult.NotSticky;
            }

            StartCore(autoConfig);
            return StartCommandResult.Sticky;
        }

        var config = intent?.GetStringExtra(ExtraConfig);
        ClearTried();
        StartCore(string.IsNullOrWhiteSpace(config) ? DirectTunConfig : config);
        return StartCommandResult.Sticky;
    }

    /// <summary>
    /// Восстанавливает режим после перезапуска службы системой: TUN-обход по сохранённой
    /// стратегии или прокси-сервер из кэша (с проверкой живости). Возвращает false, если
    /// поднимать нечего.
    /// </summary>
    private bool RestoreAfterSystemRestart()
    {
        try
        {
            NodeStore.EnsureLoaded();
            var settings = AndroidSettingsStore.Current;
            if (settings.LastRunWasBypass && DeviceProfile.IsTelevision)
            {
                // В ТВ-сборке TUN-обход вырезан — старый флаг сбрасываем.
                settings.LastRunWasBypass = false;
                AndroidSettingsStore.Save();
            }

            if (settings.LastRunWasBypass)
            {
                // Был включён TUN-обход — возвращаем его с сохранённой стратегией,
                // а не поднимаем прокси-сервер, которого в этом режиме не было.
                var mode = Enum.TryParse<StreamFragmentMode>(NetworkPresets.ResolvePage(this), out var parsed)
                    ? parsed
                    : StreamFragmentMode.Oob;
                AppLog.Write("android", "Служба перезапущена системой: восстанавливаю TUN-обход");
                StartBypass(mode);
                return true;
            }

            settings.LastRunWasBypass = false;
            AndroidSettingsStore.Save();

            var config = NodeStore.BuildTunnelConfig(
                out var error, preferWorking: true, preferService: PreferredService);
            if (config is null)
            {
                AppLog.Write("android", "Служба перезапущена системой, но подключать нечего: " + error);
                StopTunnel();
                StopSelf();
                return false;
            }

            AppLog.Write("android", "Служба перезапущена системой: восстанавливаю прокси-сервер");
            ClearTried();
            StartCore(config);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Не удалось восстановить туннель после перезапуска службы", exception);
            StopTunnel();
            StopSelf();
            return false;
        }
    }

    /// <summary>
    /// TUN-обход без прокси-сервера: TUN → встроенный SOCKS5-форвардер, который режет
    /// TLS ClientHello. Сокеты форвардера идут мимо VPN, потому что процесс исключён
    /// из туннеля на уровне <c>VpnService</c>.
    /// </summary>
    private void StartBypass(StreamFragmentMode mode)
    {
        if (DeviceProfile.IsTelevision)
        {
            AppLog.Write("tun-bypass", "TUN-обход отключён в ТВ-сборке");
            StopTunnel();
            StopSelf();
            return;
        }

        _bypassMode = true; IsBypassMode = true;
        AndroidSettingsStore.Current.LastRunWasBypass = true;
        NetworkPresets.SetPage(this, mode.ToString());
        AndroidSettingsStore.Save();
        var strategy = TlsFragmentForwarder.Strategies.FirstOrDefault(item => item.Mode == mode)
                       ?? TlsFragmentForwarder.Strategies[0];
        AppLog.Write("tun-bypass", $"Сеть: {NetworkPresets.Describe(this)}");

        _ = Task.Run(async () =>
        {
            try
            {
                var previewMode = Enum.TryParse<StreamFragmentMode>(
                    NetworkPresets.GetPreview(this), out var parsedPreview)
                    ? parsedPreview
                    : StreamFragmentMode.None;
                var videoMode = Enum.TryParse<StreamFragmentMode>(
                    NetworkPresets.GetVideo(this), out var parsedVideo)
                    ? parsedVideo
                    : StreamFragmentMode.None;
                var port = await ForwarderHost.StartAsync(
                    mode, SettingsStore.Current.TunBypassAllHosts, videoMode, previewMode).ConfigureAwait(false);

                var settings = SettingsStore.Current;
                var config = SingBoxConfigBuilder.BuildTunBypass(
                    port,
                    CoreRuntime.ApiPort,
                    CoreRuntime.ApiSecret,
                    NetworkPresets.GetBlockQuic(this),
                    processName: null,
                    onlyProcess: null,
                    // На Android системный резолвер ядру недоступен. 1.1.1.1 у российских
                    // операторов часто заблокирован, поэтому по умолчанию Яндекс-DNS.
                    dnsServer: "77.88.8.8");

                _nodeLabel = "TUN-обход (бета): " + strategy.Name;
                StartCore(config);

                if (State == TunnelState.Running)
                {
                    RefreshNotification();
                }

                AppLog.Write("tun-bypass",
                    $"TUN-обход запущен: страница {strategy.Name}, превью {previewMode}, " +
                    $"видео {videoMode}, форвардер {port}");
                ScheduleAutoTune();
            }
            catch (Exception exception)
            {
                AppLog.Write("tun-bypass", "Не удалось запустить TUN-обход", exception);
                try
                {
                    StopTunnel();
                }
                catch (Exception)
                {
                    // Служба могла уже остановиться.
                }

                StopSelf();
            }
        });
    }

    public override void OnRevoke()
    {
        // Система отобрала VPN (другое приложение или пользователь) — не пытаемся вернуть.
        StopTunnel();
        StopSelf();
        base.OnRevoke();
    }

    public override void OnDestroy()
    {
        StopTunnel();
        Active = null;
        base.OnDestroy();
    }

    /// <summary>Foreground-уведомление: без него Android убивает службу в фоне.</summary>
    private void StartForegroundNotification()
    {
        EnsureChannel();
        var notification = BuildNotification();

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            StartForeground(NotificationId, notification, ForegroundService.TypeSpecialUse);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }
    }

    private void EnsureChannel()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O ||
            GetSystemService(NotificationService) is not NotificationManager manager)
        {
            return;
        }

        var channel = new NotificationChannel(ChannelId, "Туннель", NotificationImportance.Low)
        {
            Description = "Состояние VPN-туннеля VieNLink",
        };
        manager.CreateNotificationChannel(channel);
    }

    /// <summary>
    /// Уведомление: текущий сервер, переход к списку серверов и отключение в один тап.
    /// Обновляется при смене сервера (<see cref="UpdateNodeLabel"/>).
    /// </summary>
    private Notification BuildNotification()
    {
        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        var selected = NodeStore.Selected;
        var exit = NetworkProbe.CachedExit;
        var server = selected is null
            ? _nodeLabel
            : ShortServerName(selected) + " · " + selected.DisplayDelay +
              (exit is null ? string.Empty : " · " + exit.Flag + " " + exit.Country);
        // В TUN-обходе прокси-сервер не используется: не показываем в уведомлении
        // выбранный сервер, иначе кажется, что включился VPN-сервер.
        var text = State == TunnelState.Running
            ? _bypassMode
                ? _nodeLabel ?? "TUN-обход (бета)"
                : !_confirmed || _testTunnel
                    ? "Проверяю сервер… " + (server ?? string.Empty)
                    : server ?? "Туннель работает"
            : _bypassMode
                ? "Запускаю TUN-обход…"
                : "Подключаюсь…";

        builder
            .SetContentTitle("VieNLink")
            .SetContentText(text)
            .SetSmallIcon(Resource.Drawable.ic_notification)
            .SetOngoing(true)
            .SetShowWhen(false);

        var open = PendingIntent.GetActivity(
            this, 1, new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (open is not null)
        {
            builder.SetContentIntent(open);
        }

        var next = PendingIntent.GetActivity(
            this, 4,
            new Intent(this, typeof(MainActivity))
                .PutExtra("nextNode", true)
                .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (next is not null)
        {
            builder.AddAction(0, "Следующий", next);
        }

        var nodes = PendingIntent.GetActivity(
            this, 2, new Intent(this, typeof(NodesActivity)).AddFlags(ActivityFlags.NewTask),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (nodes is not null)
        {
            builder.AddAction(0, "Серверы", nodes);
        }

        var stop = PendingIntent.GetService(
            this, 3, new Intent(this, typeof(TunnelService)).SetAction(ActionStop),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (stop is not null)
        {
            builder.AddAction(0, "Отключить", stop);
        }

        return builder.Build();
    }

    private void RefreshNotification()
    {
        try
        {
            var manager = (NotificationManager?)GetSystemService(NotificationService);
            manager?.Notify(NotificationId, BuildNotification());
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "уведомление: " + exception.Message);
        }
    }

    /// <summary>Показывает в уведомлении выбранный сервер (вызывается при подключении и переключении).</summary>
    public static void UpdateNodeLabel(string? label)
    {
        _nodeLabel = label;
        NetworkProbe.Invalidate();
        Active?.RefreshNotification();
        TunnelWidget.Update(Android.App.Application.Context);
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
    /// Обновляет уведомление и виджет, когда стал известен выходной IP/страна.
    /// Не сбрасывает NetworkProbe, в отличие от <see cref="UpdateNodeLabel"/>.
    /// </summary>
    internal static void RefreshServerInfo()
    {
        Active?.RefreshNotification();
        TunnelWidget.Update(Android.App.Application.Context);
    }

    internal static string ShortServerName(ProxyNode node)
    {
        var name = NodeDisplay.Name(node);
        return name.Length > 42 ? name[..41] + "…" : name;
    }

    private static string ServiceLabel(NodeStore.QuickService service) => service switch
    {
        NodeStore.QuickService.YouTube => "YouTube",
        NodeStore.QuickService.Telegram => "Telegram",
        NodeStore.QuickService.Discord => "Discord",
        _ => DeviceProfile.IsTelevision ? "Zona" : "универсальный",
    };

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

    /// <summary>
    /// Наблюдение за частным DNS (Private DNS, DoT). Android проверяет его один раз
    /// при создании VPN-сети; если проверка не прошла при холодном старте или на мёртвом
    /// сервере, в строгом режиме (например, <c>dns.google</c>) все имена перестают
    /// резолвиться до смены сети или настройки. Проверки VieNLink идут в процессе
    /// <c>:probe</c> вне VPN и этого не видят: сервер «рабочий», а приложения не работают.
    /// </summary>
    private void StartPrivateDnsMonitor()
    {
        StopPrivateDnsMonitor();
        _privateDnsTimer = new System.Threading.Timer(
            _ => _ = CheckPrivateDnsAsync(), null,
            TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(90));
    }

    private void StopPrivateDnsMonitor()
    {
        _privateDnsTimer?.Dispose();
        _privateDnsTimer = null;
    }

    private async Task CheckPrivateDnsAsync()
    {
        try
        {
            if (_bypassMode || State != TunnelState.Running || !CoreRuntime.IsRunning)
            {
                return;
            }

            // Отметка о подтверждённых адресах DoT есть только с Android 14.
            if (Build.VERSION.SdkInt < BuildVersionCodes.UpsideDownCake)
            {
                return;
            }

            var privateDns = FindStrictPrivateDns();
            if (privateDns is null)
            {
                // Частный DNS выключен или в мягком режиме — ему VPN не мешает.
                return;
            }

            if (privateDns.Value.Validated)
            {
                if (_privateDnsRestarts > 0)
                {
                    AppLog.Write("health",
                        $"Частный DNS {privateDns.Value.Name}: после переподключения проверка прошла");
                    _privateDnsRestarts = 0;
                }

                return;
            }

            if (DateTime.UtcNow - _lastPrivateDnsHintUtc > TimeSpan.FromMinutes(10))
            {
                _lastPrivateDnsHintUtc = DateTime.UtcNow;
                AppLog.Write("health",
                    $"Частный DNS {privateDns.Value.Name}: Android не подтвердил DoT через VPN — " +
                    "приложения остаются без имён");
            }

            // Пересоздаём VPN-сеть только на заведомо рабочем сервере: иначе повторная
            // проверка DoT снова упадёт, и мы лишь оборвём соединение.
            var selected = NodeStore.Selected;
            if (selected is null || !CoreRuntime.LoadedTags.Contains(selected.Tag))
            {
                return;
            }

            int? delay;
            using (var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret))
            {
                delay = await api.TestDelayAsync(
                        selected.Tag, 5000, CancellationToken.None,
                        "https://cp.cloudflare.com/generate_204")
                    .ConfigureAwait(false);
            }

            if (delay is null)
            {
                // Сервер не отвечает: health-check переключит его, после этого проверим снова.
                return;
            }

            var now = DateTime.UtcNow;
            if (_privateDnsRestarts >= 2 || now - _lastPrivateDnsRestartUtc < TimeSpan.FromMinutes(10))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(_lastConfigJson))
            {
                return;
            }

            _privateDnsRestarts++;
            _lastPrivateDnsRestartUtc = now;
            Android.Util.Log.Info("VieNLink", $"private dns {privateDns.Value.Name}: пересоздаю VPN-сеть");
            AppLog.Write("health",
                "Пересоздаю VPN-сеть, чтобы Android заново проверил частный DNS");

            // Новую VPN-сеть создаёт только новый экземпляр VpnService: простого
            // перечитывания конфига недостаточно, сеть остаётся прежней.
            var context = Application.Context;
            var config = _lastConfigJson;
            _privateDnsSelfRestart = true;
            try
            {
                VpnStarter.Stop(context);
            }
            catch (Exception exception)
            {
                _privateDnsSelfRestart = false;
                AppLog.Write("health", "Не удалось остановить VPN для проверки частного DNS", exception);
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            try
            {
                VpnStarter.Start(context, config);
                AppLog.Write("health", "VPN перезапущен для повторной проверки частного DNS");
            }
            catch (Exception exception)
            {
                AppLog.Write("health",
                    "Не удалось перезапустить VPN в фоне — переподключите VPN вручную", exception);
            }
            finally
            {
                // Снимаем защиту только после фактического запуска нового экземпляра:
                // OnDestroy старого StopTunnel не должен сбрасывать счётчик попыток.
                _privateDnsSelfRestart = false;
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("health", "Проверка частного DNS не удалась", exception);
        }
    }

    /// <summary>
    /// Строгий частный DNS включён, но подтверждённых адресов DoT нет. Возвращает null,
    /// если частный DNS выключен или в мягком режиме. Строка LinkProperties содержит
    /// <c>ValidatedPrivateDnsAddresses</c> начиная с Android 14; capability VALIDATED —
    /// вторая страховка, по ней сеть считается проверенной и при нестандартном формате.
    /// </summary>
    private static (bool Validated, string Name)? FindStrictPrivateDns()
    {
        try
        {
            if (Android.App.Application.Context.GetSystemService(Context.ConnectivityService)
                is not ConnectivityManager manager)
            {
                return null;
            }

            foreach (var network in manager.GetAllNetworks())
            {
                NetworkCapabilities? capabilities;
                try
                {
                    capabilities = manager.GetNetworkCapabilities(network);
                }
                catch (Exception)
                {
                    continue;
                }

                if (capabilities is null || !capabilities.HasTransport(TransportType.Vpn))
                {
                    continue;
                }

                LinkProperties? link;
                try
                {
                    link = manager.GetLinkProperties(network);
                }
                catch (Exception)
                {
                    continue;
                }

                if (link is null || !link.IsPrivateDnsActive)
                {
                    continue;
                }

                var name = link.PrivateDnsServerName;
                if (string.IsNullOrEmpty(name))
                {
                    // Мягкий режим: DoT не обязателен, резолв идёт обычным DNS.
                    continue;
                }

                var text = link.ToString() ?? string.Empty;
                const string marker = "ValidatedPrivateDnsAddresses: [";
                var index = text.IndexOf(marker, StringComparison.Ordinal);
                var validatedByAddresses = index >= 0 &&
                                           text.IndexOf(']', index) > index + marker.Length;
                var validated = validatedByAddresses ||
                                capabilities.HasCapability(NetCapability.Validated);
                return (validated, name);
            }
        }
        catch (Exception)
        {
            // Нет разрешения/сеть исчезла — просто не трогаем туннель.
        }

        return null;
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
                [NodeStore.QuickService.Universal] = new[]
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
                    var trafficOk = await NetworkProbe.HasServiceTrafficAsync(service, CancellationToken.None)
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
            var manager = _connectivity ??= (ConnectivityManager?)GetSystemService(ConnectivityService);
            if (manager is null)
            {
                return true;
            }

            foreach (var network in manager.GetAllNetworks())
            {
                var capabilities = manager.GetNetworkCapabilities(network);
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

    /// <summary>Запуск ядра с конфигом sing-box. TUN ядро попросит само через <see cref="OpenTun"/>.</summary>
    private void StartCore(string configJson)
    {
        try
        {
            // Секрет Clash API случаен на процесс; если служба перезапущена системой
            // с прежним конфигом из Intent — синхронизируем секрет с ядром.
            CoreRuntime.AdoptSecretFromConfig(configJson);
            _lastConfigJson = configJson;

            // TUN-обход и прокси-сервер взаимоисключающие: при обычном подключении форвардер
            // должен остановиться, иначе его сокет остаётся занятым до следующего отключения.
            if (!_bypassMode)
            {
                _ = ForwarderHost.StopAsync();
            }

            // Пока ядро поднимает TUN, состояние «Подключаюсь…», а не «VPN не подключён».
            // Тестовый туннель фоновой проверки отсева не должен ни затирать, ни
            // подменять пользовательскую ошибку запуска на главном экране.
            if (!_testTunnel)
            {
                LastError = null;
            }

            LastTunDenied = false;
            _tunDenied = false;
            // Тестовый туннель отсева не «подключается» для пользователя: проверять
            // и подтверждать его через health-check нельзя (его проверяет сам сервис отсева).
            _confirmed = _testTunnel;
            State = TunnelState.Starting;
            RefreshNotification();
            TunnelWidget.Update(this);

            CoreRuntime.EnsureSetup(this);

#if JAVA_PLATFORM
            // Java-платформа берёт TUN и protect у текущей службы. Режим и список
            // приложений передаём до старта ядра: openTun в Java применит их к Builder.
            JavaBridge.SetService(this);
            var routing = _bypassMode ? null : AndroidSettingsStore.Current;
            JavaBridge.SetAppRouting(
                routing?.AppRouteMode.ToString() ?? nameof(AppRouteMode.All),
                routing?.AllowedPackages?.ToList() ?? new List<string>());
#endif

            // Конфиг сохраняем рядом с данными: по нему видно, что реально ушло в ядро.
            try
            {
                File.WriteAllText(Path.Combine(FilesDir!.AbsolutePath, "last-config.json"), configJson);
            }
            catch (Exception dumpError)
            {
                Android.Util.Log.Warn("VieNLink", "не удалось сохранить конфиг: " + dumpError.Message);
            }

            Android.Util.Log.Info("VieNLink", "шаг 1: version=" + Libbox.Libbox.Version());

            Libbox.Libbox.CheckConfig(configJson);
            Android.Util.Log.Info("VieNLink", "шаг 2: конфиг проверен");

            if (!CoreRuntime.Start(configJson))
            {
#if JAVA_PLATFORM
                LastTunDenied = JavaBridge.WasTunDenied();
#endif
                if (!_testTunnel)
                {
                    LastError = LastTunDenied
                        ? "Отключите другой VPN и повторите"
                        : "Ядро sing-box не запустилось — проверьте журнал";
                }

                if (LastTunDenied)
                {
                    VieNLink.AppLog.Write("android",
                        "VPN не поднят: другой VPN занимает подключение (TUN не создан)");
                }

                State = TunnelState.Stopped;
                TunnelWidget.Update(this);
                RefreshNotification();
                try
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                    {
                        StopForeground(StopForegroundFlags.Remove);
                    }
                }
                catch (Exception)
                {
                    // Уведомление могло быть уже снято.
                }

                StopSelf();
                return;
            }

            Android.Util.Log.Info("VieNLink", "шаг 4: служба запущена");

#if JAVA_PLATFORM
            State = JavaBridge.HasTun() ? TunnelState.Running : TunnelState.Stopped;
            if (!JavaBridge.HasTun() && JavaBridge.WasTunDenied())
            {
                LastTunDenied = true;
                if (!_testTunnel)
                {
                    LastError = "Отключите другой VPN и повторите";
                }
            }
#else
            State = _tunDescriptor is null ? TunnelState.Stopped : TunnelState.Running;
            if (_tunDescriptor is null && _tunDenied)
            {
                LastTunDenied = true;
                if (!_testTunnel)
                {
                    LastError = "Отключите другой VPN и повторите";
                }
            }
#endif

            // В уведомлении показываем сервер, чтобы его не выбирать вслепую.
            if (State == TunnelState.Running)
            {
                if (!_bypassMode)
                {
                    var selected = NodeStore.Selected;
                    _nodeLabel = selected is null ? null : selected.DisplayDelay;
                }

                RefreshNotification();
                StartHealthMonitor();
                if (!_testTunnel)
                {
                    // Тестовый туннель автопроверки отсева не должен перезапускаться
                    // монитором Private DNS — иначе проверка увидит обрыв туннеля
                    // и запишет ложный провал сервера.
                    StartPrivateDnsMonitor();
                }

                TunnelWidget.Update(this);
            }

            Android.Util.Log.Info("VieNLink", "Ядро запущено, состояние: " + State);
            MemoryDiagnostics.Log("TUN запущен (" + State + ")");
        }
        catch (Exception exception)
        {
            if (!_testTunnel)
            {
                LastError = string.IsNullOrWhiteSpace(exception.Message)
                    ? "Не удалось запустить ядро"
                    : "Не удалось запустить ядро: " + exception.Message;
            }

            State = TunnelState.Stopped;
            VieNLink.AppLog.Write("android", "Не удалось запустить ядро", exception);
            Android.Util.Log.Error("VieNLink", "Ошибка запуска ядра: " + exception);

            // Ядро могло успеть создать TUN до ошибки: закрываем fd, иначе система
            // считает VPN поднятым, а трафик никуда не идёт.
#if JAVA_PLATFORM
            // Флаг читаем ДО CloseTun: он относится к последней попытке openTun.
            var tunDenied = JavaBridge.WasTunDenied();
            JavaBridge.CloseTun();
#else
            var tunDenied = _tunDenied;
            try
            {
                _tunDescriptor?.Close();
            }
            catch (Exception)
            {
                // fd мог быть уже закрыт ядром.
            }

            _tunDescriptor = null;
#endif
            CoreRuntime.Stop();

            // Частая причина сбоя TUN — слот VPN занят другим приложением (Happ и т.п.).
            // Пишем это прямо, а не «bad file descriptor»: пользователю понятно, что делать.
            if (tunDenied || VpnStarter.IsOtherVpnActive(this))
            {
                LastTunDenied = true;
                if (!_testTunnel)
                {
                    LastError = "Отключите другой VPN и повторите";
                }

                VieNLink.AppLog.Write("android",
                    "VPN не поднят: другой VPN занимает подключение (TUN не создан)");
            }

            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                {
                    StopForeground(StopForegroundFlags.Remove);
                }
            }
            catch (Exception)
            {
                // Уведомление могло быть уже снято.
            }

            StopSelf();
        }
    }

    /// <summary>Вызывается ядром: собрать TUN по его параметрам и вернуть fd.</summary>
    public int OpenTun(Libbox.ITunOptions? options)
    {
        Android.Util.Log.Info("VieNLink", "ядро просит TUN: " + (options is null ? "null" : "mtu=" + options.MTU));

        if (options is null)
        {
            return -1;
        }

        try
        {
            var builder = new Builder(this)
                .SetSession(SessionName)
                .SetMtu(options.MTU > 0 ? options.MTU : 1500);

            // Маршрутизация приложений: VpnService умеет либо «только список»
            // (AddAllowedApplication), либо «все, кроме списка» (AddDisallowedApplication).
            // Оба способа одновременно вызывать нельзя.
            // В TUN-обходе маршрутизация по приложениям не используется: там весь трафик
            // идёт через форвардер, а свой процесс и так исключён ниже.
            var routing = _bypassMode ? null : AndroidSettingsStore.Current;
            var mode = routing?.AppRouteMode ?? AppRouteMode.All;
            // Копия списка: настройки могут поменять в UI, пока ядро собирает TUN.
            var selected = routing?.AllowedPackages?.ToList() ?? new List<string>();
            var applied = 0;

            if (mode == AppRouteMode.OnlyListed && selected.Count > 0)
            {
                foreach (var package in selected)
                {
                    // Свой процесс в туннель не пускаем: ядро ушло бы в собственный VPN.
                    if (package.Equals(PackageName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    try
                    {
                        builder.AddAllowedApplication(package);
                        applied++;
                    }
                    catch (Java.Lang.Exception exception)
                    {
                        // Приложение удалили после настройки — просто пропускаем.
                        Android.Util.Log.Warn("VieNLink", "apps: " + package + ": " + exception.Message);
                    }
                }
            }
            else if (mode == AppRouteMode.AllExceptListed && selected.Count > 0)
            {
                foreach (var package in selected)
                {
                    if (package.Equals(PackageName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    try
                    {
                        builder.AddDisallowedApplication(package);
                        applied++;
                    }
                    catch (Java.Lang.Exception exception)
                    {
                        Android.Util.Log.Warn("VieNLink", "apps: " + package + ": " + exception.Message);
                    }
                }
            }

            if (applied > 0)
            {
                Android.Util.Log.Info("VieNLink", $"apps: режим {mode}, приложений {applied}");
                if (mode == AppRouteMode.AllExceptListed)
                {
                    // Свой процесс вне туннеля: иначе запросы ядра уйдут в него же.
                    builder.AddDisallowedApplication(PackageName!);
                }
            }
            else
            {
                // «Все приложения» (или список пуст) — туннелируем всех, кроме себя.
                builder.AddDisallowedApplication(PackageName!);
            }

            AddPrefixes(builder, options.Inet4Address, asRoute: false);
            AddPrefixes(builder, options.Inet6Address, asRoute: false);

            var routes = AddPrefixes(builder, options.Inet4RouteAddress, asRoute: true);

            // Ядро может не передать маршруты вовсе (пустой список) — тогда в туннель
            // не попадал бы ни один пакет, и приложения ходили бы напрямую.
            if (routes == 0)
            {
                builder.AddRoute("0.0.0.0", 0);
            }

            AddDnsServers(builder, options.DNSServerAddress);

            // Не ставим SetBlocking(false): gvisor-стек ядра ожидает обычный блокирующий fd.
            // При перезагрузке конфига ядро просит TUN заново — старый fd закрываем.
            try
            {
                _tunDescriptor?.Close();
            }
            catch (Exception)
            {
                // Старый fd мог быть уже закрыт ядром.
            }

            _tunDenied = false;
            _tunDescriptor = builder.Establish();
            if (_tunDescriptor is null)
            {
                _tunDenied = true;
                Android.Util.Log.Warn("VieNLink",
                    "TUN не создан: слот VPN занят другим приложением или нет разрешения");
                return -1;
            }

            State = TunnelState.Running;
            Android.Util.Log.Info("VieNLink", "TUN поднят, fd=" + _tunDescriptor.Fd);
            return _tunDescriptor.Fd;
        }
        catch (Exception exception)
        {
            _tunDenied = false;
            LastError = "Не удалось поднять TUN: " + exception.Message;
            State = TunnelState.Stopped;
            VieNLink.AppLog.Write("android", "Не удалось поднять TUN", exception);
            Android.Util.Log.Error("VieNLink", "Ошибка TUN: " + exception);
            return -1;
        }
    }

    /// <summary>Прячет сокет от собственного туннеля (аналог protect() для нативных сокетов ядра).</summary>
    public void ProtectSocket(int fd)
    {
        Android.Util.Log.Debug("VieNLink", "protect(" + fd + ")");
        try
        {
            Protect(fd);
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "protect(" + fd + ") не сработал: " + exception.Message);
        }
    }

    /// <summary>DNS-серверы текущей сети (не нашего VPN): их и используем как источник ответов.</summary>
    public List<string> GetUpstreamDnsServers()
    {
        var result = new List<string>();

        try
        {
            if (_connectivity is not null)
            {
                foreach (var network in _connectivity.GetAllNetworks())
                {
                    var capabilities = _connectivity.GetNetworkCapabilities(network);
                    if (capabilities is null ||
                        !capabilities.HasCapability(NetCapability.Internet) ||
                        capabilities.HasTransport(TransportType.Vpn))
                    {
                        continue;
                    }

                    var link = _connectivity.GetLinkProperties(network);
                    if (link?.DnsServers is null)
                    {
                        continue;
                    }

                    foreach (var address in link.DnsServers)
                    {
                        var host = address.HostAddress;
                        if (!string.IsNullOrWhiteSpace(host) && host.Contains('.'))
                        {
                            result.Add(host);
                        }
                    }

                    if (result.Count > 0)
                    {
                        break;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "не удалось получить DNS сети: " + exception.Message);
        }

        if (result.Count == 0)
        {
            result.Add("1.1.1.1");
        }

        return result;
    }

    /// <summary>Ядро просит сообщать о сетевом интерфейсе по умолчанию.</summary>
    public void StartDefaultInterfaceMonitor(Libbox.IInterfaceUpdateListener? listener)
    {
        if (listener is null)
        {
            return;
        }

        _interfaceListener = listener;
        _connectivity ??= (ConnectivityManager?)GetSystemService(ConnectivityService);

        if (_networkCallback is null && _connectivity is not null)
        {
            _networkCallback = new DefaultNetworkCallback(() => RefreshDefaultInterface());
            _connectivity.RegisterDefaultNetworkCallback(_networkCallback);
        }

        RefreshDefaultInterface();
    }

    public void CloseDefaultInterfaceMonitor(Libbox.IInterfaceUpdateListener? listener)
    {
        if (_networkCallback is not null && _connectivity is not null)
        {
            try
            {
                _connectivity.UnregisterNetworkCallback(_networkCallback);
            }
            catch (Exception)
            {
                // Колбэк мог быть уже снят системой.
            }
        }

        _networkCallback = null;
        _interfaceListener = null;
    }

    /// <summary>Находит физический интерфейс по умолчанию (не наш VPN) и отдаёт его ядру.</summary>
    public void RefreshDefaultInterface()
    {
        if (_interfaceListener is null || _connectivity is null)
        {
            return;
        }

        try
        {
            var picked = DefaultNetworkPicker.Pick(_connectivity);
            if (picked is null)
            {
                return;
            }

            var (name, index, metered) = picked.Value;
            _interfaceListener.UpdateDefaultInterface(name, index, metered, false);
            Android.Util.Log.Info("VieNLink", $"интерфейс по умолчанию: {name} ({index}), metered={metered}");
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "не удалось определить интерфейс: " + exception.Message);
        }
    }

    private static int AddPrefixes(Builder builder, Libbox.IRoutePrefixIterator? iterator, bool asRoute)
    {
        if (iterator is null)
        {
            return 0;
        }

        var added = 0;
        while (iterator.HasNext)
        {
            var prefix = iterator.Next();
            var address = prefix?.Address();
            if (string.IsNullOrWhiteSpace(address) || prefix is null)
            {
                continue;
            }

            var length = prefix.Prefix();
            if (asRoute)
            {
                builder.AddRoute(address, length);
            }
            else
            {
                builder.AddAddress(address, length);
            }

            added++;
        }

        return added;
    }

    private static void AddDnsServers(Builder builder, Libbox.IStringIterator? iterator)
    {
        var added = false;
        if (iterator is not null)
        {
            while (iterator.HasNext)
            {
                var server = iterator.Next();
                if (!string.IsNullOrWhiteSpace(server))
                {
                    builder.AddDnsServer(server);
                    added = true;
                }
            }
        }

        // Ядро может не передать DNS (в конфиге sing-box нет секции dns) — тогда
        // Android-приложения остаются без резолвера. Подставляем публичный.
        if (!added)
        {
            builder.AddDnsServer("1.1.1.1");
        }
    }

    /// <summary>
    /// После включения обхода проверяет, открывается ли страница YouTube через текущую
    /// стратегию. Если нет — сам перебирает стратегии (страница, затем видео), сохраняет
    /// результат в пресет текущей сети и перезапускает обход.
    /// </summary>
    private void ScheduleAutoTune()
    {
        if (DeviceProfile.IsTelevision)
        {
            return;
        }

        _autoTuneCts?.Cancel();
        _autoTuneCts?.Dispose();
        _autoTuneCts = new CancellationTokenSource();
        _ = AutoTuneIfNeededAsync(_autoTuneCts.Token);
    }

    private async Task AutoTuneIfNeededAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            if (State != TunnelState.Running || !_bypassMode)
            {
                return;
            }

            if (DateTime.UtcNow - _lastAutoTuneUtc < TimeSpan.FromMinutes(15))
            {
                return;
            }

            if (BypassAutotune.IsRunning)
            {
                // Ручной подбор мог быть только что отменён запуском обхода:
                // не запускаем второй подбор параллельно и не перезаписываем пресеты.
                AppLog.Write("tun-bypass", "Автоподбор отложен: идёт ручной подбор стратегии");
                return;
            }

            var port = ForwarderHost.Port;
            if (port <= 0)
            {
                return;
            }

            var probe = await StrategyAutotune.CheckPageAsync(port, cancellationToken)
                .ConfigureAwait(false);
            // Если через текущий обход открылась хотя бы страница YouTube — обход рабочий.
            // Раньше требовался ещё и ответ API (Strong); на сетях, где API режется DPI,
            // из-за этого при каждом включении запускался полный перебор 35 стратегий.
            if (probe.Score > 0)
            {
                var runningPreview = ForwarderHost.PreviewMode == StreamFragmentMode.None
                    ? string.Empty
                    : ForwarderHost.PreviewMode.ToString();
                AppLog.Write("tun-bypass",
                    $"Автоподбор: через обход открылась страница ({probe.Score}/3, {probe.Describe}) — " +
                    $"оставляю текущие стратегии: страница {ForwarderHost.Mode}, " +
                    $"превью {ForwarderHost.PreviewMode}, видео {ForwarderHost.VideoMode}");
                AndroidSettingsStore.RecordAutotune(
                    $"Фоновая проверка: страница открылась ({probe.Score}/3, {probe.Describe}), " +
                    $"страница {ForwarderHost.Mode}, превью {ForwarderHost.PreviewMode}, " +
                    $"видео {ForwarderHost.VideoMode}", null);
                // Подтверждаем параметры этой сети: они попадут в базу по операторам.
                NetworkPresets.RememberSuccess(
                    this,
                    ForwarderHost.Mode.ToString(),
                    runningPreview,
                    NetworkPresets.GetVideo(this),
                    NetworkPresets.GetBlockQuic(this));
                return;
            }

            _lastAutoTuneUtc = DateTime.UtcNow;
            AppLog.Write("tun-bypass",
                $"Автоподбор: через обход пришло {probe.Score}/3 ({probe.Describe}), " +
                $"ищу первую рабочую; " + NetworkPresets.Describe(this));
            _nodeLabel = "Автоподбор стратегии…";
            RefreshNotification();

            IProgress<AutotuneStep> progress = new Progress<AutotuneStep>(
                step => AppLog.Write("tun-bypass", "автоподбор: " + step.Text));

            var preferredPage = Enum.TryParse<StreamFragmentMode>(
                NetworkPresets.GetPage(this), out var pageMode)
                ? pageMode
                : (StreamFragmentMode?)null;
            var preferredPreview = Enum.TryParse<StreamFragmentMode>(
                NetworkPresets.GetPreview(this), out var previewMode)
                ? previewMode
                : preferredPage;
            var preferredVideo = Enum.TryParse<StreamFragmentMode>(
                NetworkPresets.GetVideo(this), out var videoMode)
                ? videoMode
                : preferredPage;
            var page = await StrategyAutotune.RunAsync(
                AutotuneScope.Page, progress, cancellationToken, preferredPage).ConfigureAwait(false);
            if (page.Aborted)
            {
                AppLog.Write("tun-bypass", "Автоподбор прерван: сеть перестала отвечать");
                return;
            }

            var preview = await StrategyAutotune.RunAsync(
                AutotuneScope.Preview, progress, cancellationToken, preferredPreview).ConfigureAwait(false);
            var video = await StrategyAutotune.RunAsync(
                AutotuneScope.Video, progress, cancellationToken, preferredVideo).ConfigureAwait(false);

            // QUIC проверяем один раз на подбор: от TCP-стратегии он не зависит.
            var quicOk = await StrategyAutotune.ProbeQuicAsync(port, cancellationToken).ConfigureAwait(false);
            var quicChanged = false;
            if (quicOk)
            {
                if (NetworkPresets.GetBlockQuic(this))
                {
                    NetworkPresets.SetBlockQuic(this, false);
                    quicChanged = true;
                }

                AppLog.Write("tun-bypass", "Автоподбор: QUIC-проба прошла — оставляю через релей");
            }
            else
            {
                // По синтетической пробе не блокируем: решение примет реальный QUIC-трафик.
                AppLog.Write("tun-bypass",
                    "Автоподбор: QUIC-проба не прошла — настройку не меняю (решит реальный трафик)");
            }

            var pageStrategy = page.Strategy;
            var quicProbeText = quicOk
                ? "проходит (через релей)"
                : "проба не прошла — решит реальный трафик";
            if (pageStrategy is null)
            {
                AppLog.Write("tun-bypass", "Автоподбор: рабочая стратегия не найдена");
                AndroidSettingsStore.RecordAutotune(
                    "Фоновый подбор: рабочая стратегия не найдена", quicProbeText);
                _nodeLabel = "TUN-обход (бета): нет рабочей стратегии";
                RefreshNotification();
                return;
            }

            // Пресеты меняем только по реально подтверждённым слотам. Не найденная
            // стратегия не должна молча подменяться чужой.
            if (preview.Strategy is not null)
            {
                NetworkPresets.SetPreview(this, preview.Strategy.Mode.ToString());
            }

            // Видео-пресет — только если поток видео реально скачался: SNI-only и
            // «только звук» не должны затирать рабочую видео-стратегию.
            var realVideo = video.Strategy is not null && !video.SniOnly && !video.AudioOnly;
            if (realVideo)
            {
                NetworkPresets.SetVideo(this, video.Strategy!.Mode.ToString());
            }

            NetworkPresets.SetPage(this, pageStrategy.Mode.ToString());

            // Итог фонового подбора запоминаем: экран TUN покажет его и после перезапуска.
            AndroidSettingsStore.RecordAutotune(
                $"Фоновый подбор: страница {pageStrategy} — {page.Score} из {page.Total}" +
                (page.Strong ? " (страница и API)" : " (страница без API)") +
                (preview.Strategy is null
                    ? ", превью не найдено"
                    : $", превью {preview.Strategy} — {preview.Score} из {preview.Total}") +
                (video.Strategy is null
                    ? ", видео не проверено"
                    : video.AudioOnly
                        ? $", только звук {video.Strategy}"
                        : $", видео {video.Strategy}"),
                quicProbeText);

            var previewOk = preview.Strategy is not null && preview.Strong;
            if (page.Strong && previewOk)
            {
                NetworkPresets.RememberSuccess(
                    this,
                    pageStrategy.Mode.ToString(),
                    preview.Strategy!.Mode.ToString(),
                    realVideo ? video.Strategy!.Mode.ToString() : NetworkPresets.GetVideo(this),
                    NetworkPresets.GetBlockQuic(this),
                    transport: realVideo ? "tcp" : string.Empty,
                    videoKbps: realVideo ? video.SpeedKbps : 0);
            }

            AppLog.Write("tun-bypass",
                $"Автоподбор: страница {pageStrategy.Name} ({page.Score}/{page.Total}, " +
                $"{(page.Strong ? "страница и API" : "без API")}" +
                $"{(page.SpeedKbps > 0 ? $", {page.SpeedKbps} КБ/с" : string.Empty)}), " +
                $"превью {(preview.Strategy is null ? "не найдено" : $"{preview.Strategy.Name} ({preview.Score}/{preview.Total})")}, " +
                $"видео {(video.Strategy is null ? "не найдено" : video.AudioOnly
                    ? $"не идёт, звук {video.Strategy.Name} ({video.SpeedKbps} КБ/с)"
                    : video.SniOnly
                        ? $"медиасервер отвечает ({video.Strategy.Name}), поток не проверялся"
                        : $"{video.Strategy.Name} ({video.Score}/{video.Total}" +
                          (video.SpeedKbps > 0 ? $", {video.SpeedKbps} КБ/с" : string.Empty) + ")")}");
            _nodeLabel = "Автоподбор: " + pageStrategy.Name;
            RefreshNotification();

            var previewChanged = preview.Strategy is not null && preview.Strategy.Mode != ForwarderHost.PreviewMode;
            var videoChanged = realVideo && video.Strategy!.Mode != ForwarderHost.VideoMode;
            var strategyChanged = pageStrategy.Mode != ForwarderHost.Mode || previewChanged || videoChanged;

            // Не применяем заведомо слабый результат: если что-то не улучшилось и ни один
            // слот не изменился, перезапуск только собьёт туннель.
            if (!page.Strong && !previewOk && page.Score <= probe.Score && !quicChanged &&
                !previewChanged && !videoChanged)
            {
                AppLog.Write("tun-bypass", "Автоподбор: лучше текущей нет, перезапуск не нужен");
                return;
            }

            if (!strategyChanged && !quicChanged)
            {
                AppLog.Write("tun-bypass", "Автоподбор: стратегии не изменились, перезапуск не нужен");
                return;
            }

            // Применяем подобранное: перезапускаем обход с новой стратегией.
            StopTunnel();
            await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);
            StartBypass(pageStrategy.Mode);
        }
        catch (System.OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            AppLog.Write("tun-bypass", "Автоподбор не удался", exception);
        }
    }

    private void StopTunnel()
    {
        _autoTuneCts?.Cancel();
        _autoTuneCts?.Dispose();
        _autoTuneCts = null;
        _bypassMode = false; IsBypassMode = false;
        ActiveService = null;
        StopHealthMonitor();
        StopPrivateDnsMonitor();

        // Перезапуск по нашей инициативе не должен сбрасывать счётчик попыток:
        // иначе сломанный частный DNS вызывал бы бесконечные переподключения.
        // Флаг снимает сам CheckPrivateDnsAsync после запуска нового экземпляра:
        // OnDestroy старого экземпляра вызывает StopTunnel повторно и не должен
        // обнулять счётчик.
        if (!_privateDnsSelfRestart)
        {
            _privateDnsRestarts = 0;
            _lastPrivateDnsRestartUtc = DateTime.MinValue;
            _lastPrivateDnsHintUtc = DateTime.MinValue;
        }

        // Ядро закрываем через CoreRuntime: у процесса один CommandServer.
        CoreRuntime.Stop();

        // Форвардер TUN-обхода останавливаем в фоне: OnDestroy не должен ждать сокеты.
        _ = ForwarderHost.StopAsync();

        try
        {
            _tunDescriptor?.Close();
        }
        catch (Exception)
        {
            // fd мог быть уже закрыт ядром.
        }

        _tunDescriptor = null;
        _confirmed = false;
        ClearTried();
        State = TunnelState.Stopped;
        MemoryDiagnostics.Log("TUN остановлен");
        // LastError не сбрасываем: StopTunnel вызывается и из OnDestroy после неудачного
        // старта (StopSelf), и экраны должны увидеть причину. Сбрасывается при новом
        // запуске (StartCore) и ручном отключении (ActionStop).
        _nodeLabel = null;
        TunnelWidget.Update(this);

        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                StopForeground(StopForegroundFlags.Remove);
            }
        }
        catch (Exception)
        {
            // Уведомление могло быть уже снято системой.
        }

        Android.Util.Log.Info("VieNLink", "Туннель остановлен");
    }
}

