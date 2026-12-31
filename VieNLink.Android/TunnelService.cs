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
public sealed partial class TunnelService : VpnService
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
#if !JAVA_PLATFORM
    private bool _tunDenied;
#endif
    private ConnectivityManager? _connectivity;
    private Libbox.IInterfaceUpdateListener? _interfaceListener;
    private DefaultNetworkCallback? _networkCallback;
    private bool _bypassMode;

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

        if (OperatingSystem.IsAndroidVersionAtLeast(34))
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
        var builder = new Notification.Builder(this, ChannelId);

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
            NotificationActions.Add(builder, this, 0, "Следующий", next);
        }

        var nodes = PendingIntent.GetActivity(
            this, 2, new Intent(this, typeof(NodesActivity)).AddFlags(ActivityFlags.NewTask),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (nodes is not null)
        {
            NotificationActions.Add(builder, this, 0, "Серверы", nodes);
        }

        var stop = PendingIntent.GetService(
            this, 3, new Intent(this, typeof(TunnelService)).SetAction(ActionStop),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (stop is not null)
        {
            NotificationActions.Add(builder, this, 0, "Отключить", stop);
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

