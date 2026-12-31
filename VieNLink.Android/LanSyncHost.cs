using Android.Content;
using Android.Net;
using Android.Net.Wifi;
using Android.OS;

namespace VieNLink.Mobile;

/// <summary>
/// Android-обвязка LAN-обмена: имя устройства, multicast-lock для Wi-Fi и передача
/// полученных серверов в NodeStore. Обмен запускается событийно (загрузка устройства,
/// подключение Wi-Fi/Ethernet, запуск приложения) и идёт редкими сессиями с паузами,
/// чтобы не мешать основной работе приложения.
/// </summary>
internal static class LanSyncHost
{
    private static WifiManager.MulticastLock? _multicastLock;
    private static bool _started;
    private static readonly List<ConnectivityManager.NetworkCallback> NetworkCallbacks = new();

    private sealed class LocalNetworkCallback : ConnectivityManager.NetworkCallback
    {
        private readonly Action _onAvailable;

        public LocalNetworkCallback(Action onAvailable) => _onAvailable = onAvailable;

        public override void OnAvailable(Network network) => _onAvailable();
    }

    /// <summary>
    /// Подписка на появление Wi-Fi/Ethernet-сети: «телефон зарегистрировался в сети
    /// вайфая» — перезапускаем LAN-обмен, чтобы сокеты и multicast-lock привязались
    /// к новой сети. Регистрируется один раз на процесс (в Application.OnCreate).
    /// </summary>
    public static void EnsureNetworkCallback(Context context)
    {
        if (ProbeScheduler.IsProbeProcess() || NetworkCallbacks.Count > 0)
        {
            return;
        }

        try
        {
            var app = context.ApplicationContext ?? context;
            if (app.GetSystemService(Context.ConnectivityService) is not ConnectivityManager manager)
            {
                return;
            }

            var handler = new Handler(Looper.MainLooper!);
            void OnAvailable() => handler.Post(() => OnLocalNetworkAvailable(app));
            foreach (var transport in new[] { TransportType.Wifi, TransportType.Ethernet })
            {
                var builder = new NetworkRequest.Builder();
                var request = builder.AddTransportType(transport)?.Build();
                if (request is null)
                {
                    continue;
                }

                var callback = new LocalNetworkCallback(OnAvailable);
                manager.RegisterNetworkCallback(request, callback);
                NetworkCallbacks.Add(callback);
            }

            AppLog.Write("lan", "Подписка на подключение Wi-Fi/Ethernet активна");
        }
        catch (Exception exception)
        {
            AppLog.Write("lan", "Не удалось подписаться на сеть: " + exception.Message);
        }
    }

    /// <summary>Вызывается из BootReceiver после включения/загрузки устройства.</summary>
    public static void OnDeviceBoot(Context context)
    {
        if (ProbeScheduler.IsProbeProcess())
        {
            return;
        }

        EnsureNetworkCallback(context);
        try
        {
            var app = context.ApplicationContext ?? context;
            if (NodeStore.Settings.LanSyncEnabled && !NodeStore.Settings.AutomationPaused)
            {
                SyncState(app);
                AppLog.Write("lan", "Устройство включено — LAN-обмен запущен");
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("lan", "Не удалось запустить LAN-обмен после загрузки", exception);
        }
    }

    private static void OnLocalNetworkAvailable(Context app)
    {
        try
        {
            // Выключенный пользователем обмен не запускаем; при включении его запустит
            // переключатель в настройках / ближайший такт.
            if (!NodeStore.Settings.LanSyncEnabled || NodeStore.Settings.AutomationPaused)
            {
                return;
            }

            // Перезапуск с нуля: старые сокеты могли быть привязаны к прошлой сети.
            Stop();
            SyncState(app);
            if (LanPeerService.IsRunning)
            {
                AppLog.Write("lan", "Сеть Wi-Fi/Ethernet подключена — LAN-обмен запущен заново");
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("lan", "Не удалось перезапустить LAN-обмен после смены сети", exception);
        }
    }

    public static void SyncState(Context context)
    {
        if (ProbeScheduler.IsProbeProcess())
        {
            return;
        }

        var enabled = NodeStore.Settings.LanSyncEnabled && !NodeStore.Settings.AutomationPaused;
        if (!enabled)
        {
            Stop();
            return;
        }

        if (_started && LanPeerService.IsRunning)
        {
            return;
        }

        // MulticastLock не берём: LAN-обмен использует UDP-broadcast (255.255.255.255 и
        // адрес подсети), которому lock не нужен. Постоянный lock держался всё время
        // работы LAN-обмена и давал 41 минуту Wi-Fi Multicast Wakelock за цикл.
        var model = string.IsNullOrWhiteSpace(Android.OS.Build.Model) ? "Android" : Android.OS.Build.Model!;
        var name = DeviceProfile.IsTelevision ? "TV " + model : model;
        LanPeerService.Start(new LanPeerOptions
        {
            DeviceName = name,
            Platform = DeviceProfile.IsTelevision ? "Android TV" : "Android",
            // ТВ не ищет серверы сам: раз в час забирает рабочие с ПК и телефона.
            // Телефон/планшет — раз в 30 минут (по просьбе владельца 23.12.2026: UDP-hello
            // было раз в 2 минуты — слишком частые пробуждения Wi-Fi/процесса в фоне).
            // Сосед считается живым 90 минут (три интервала hello).
            HelloInterval = DeviceProfile.IsTelevision ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(30),
            PeerPullInterval = DeviceProfile.IsTelevision ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(30),
            PeerFresh = DeviceProfile.IsTelevision ? TimeSpan.FromHours(2) : TimeSpan.FromMinutes(90),
            GetSharedNodes = GetSharedNodes,
            OnNodesReceived = OnReceived,
        });
        _started = LanPeerService.IsRunning;
        if (!_started)
        {
            ReleaseMulticastLock();
        }
    }

    public static void Stop()
    {
        LanPeerService.Stop();
        ReleaseMulticastLock();
        _started = false;
    }

    /// <summary>Ручной сбор рабочих серверов с устройств в сети (кнопка на ТВ и в «Инструментах»).</summary>
    public static bool RequestManualRefresh()
    {
        if (!LanPeerService.IsRunning)
        {
            SyncState(Android.App.Application.Context);
        }

        if (!LanPeerService.IsRunning)
        {
            return false;
        }

        LanPeerService.RequestFullRefresh();
        return true;
    }

    private static IReadOnlyList<LanSharedNode> GetSharedNodes()
    {
        var now = DateTime.UtcNow;
        return NodeStore.Snapshot()
            .Where(node => NodeAvailability.IsCountable(node, onlyMine: false, now) &&
                           !string.IsNullOrWhiteSpace(node.RawLink))
            .OrderByDescending(node => node.OpenDomains)
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenByDescending(node => node.SpeedMbps ?? 0)
            .Take(150)
            .Select(LanPeerService.ToShared)
            .ToList();
    }

    private static void OnReceived(LanPeerImport import)
    {
        // На ТВ MergeLanNodes принимает серверы соседа как рабочие (фоновой проверки
        // там нет), на телефоне/ПК — как непроверенные для приоритетной проверки.
        var added = NodeStore.MergeLanNodes(import.Nodes, import.PeerName);
        if (added > 0)
        {
            if (DeviceProfile.IsTelevision)
            {
                AppLog.Write("lan",
                    $"От «{import.PeerName}» ({import.Address}) принято рабочих серверов: {added}");
            }
            else
            {
                // Ближайший такт поиска: LAN-серверы идут первыми (IsLanShared).
                ProbeScheduler.RequestSearchNow();
                AppLog.Write("lan",
                    $"От «{import.PeerName}» ({import.Address}) принято новых серверов: {added} — ставлю в приоритетную проверку");
            }
        }
    }

    private static void AcquireMulticastLock(Context context)
    {
        if (_multicastLock is not null)
        {
            return;
        }

        try
        {
            var app = context.ApplicationContext ?? context;
            if (app.GetSystemService(Context.WifiService) is WifiManager wifi &&
                wifi.CreateMulticastLock("vienlink-lan") is { } multicastLock)
            {
                _multicastLock = multicastLock;
                multicastLock.SetReferenceCounted(false);
                multicastLock.Acquire();
            }
        }
        catch (Exception exception)
        {
            // Без lock широковещательный UDP обычно тоже работает; не роняем обмен.
            AppLog.Write("lan", "MulticastLock недоступен: " + exception.Message);
        }
    }

    private static void ReleaseMulticastLock()
    {
        try
        {
            _multicastLock?.Release();
        }
        catch (Exception)
        {
        }

        _multicastLock = null;
    }
}
