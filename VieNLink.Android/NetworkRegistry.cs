using Android.Content;
using Android.Net;
using Android.OS;

namespace VieNLink.Mobile;

/// <summary>
/// Реестр сетей процесса на современном <c>ConnectivityManager.RegisterNetworkCallback</c>:
/// <c>GetAllNetworks()</c> помечен устаревшим в API 31 и синхронной замены не имеет.
/// Обратные вызовы идут в отдельном <see cref="HandlerThread"/>; <see cref="Snapshot"/>
/// возвращает потокобезопасную копию. Заполняется при старте приложения; первый вызов
/// до готовности ждёт короткого прогрева, чтобы не остаться с пустым списком на старте.
/// </summary>
internal static class NetworkRegistry
{
    internal sealed record NetworkState(
        Network Network,
        NetworkCapabilities? Capabilities,
        LinkProperties? LinkProperties);

    private sealed class Entry
    {
        public Entry(Network network, NetworkCapabilities? capabilities, LinkProperties? linkProperties)
        {
            Network = network;
            Capabilities = capabilities;
            LinkProperties = linkProperties;
        }

        public Network Network { get; }
        public NetworkCapabilities? Capabilities { get; }
        public LinkProperties? LinkProperties { get; }
    }

    private const int WarmupQuietMs = 40;
    private const int WarmupInitialMs = 300;
    private const int SnapshotWaitMs = 400;

    private static readonly object Gate = new();
    private static readonly Dictionary<long, Entry> Entries = new();
    private static ConnectivityManager? _manager;
    private static HandlerThread? _thread;
    private static Callback? _callback;
    private static Timer? _warmupTimer;
    private static bool _started;
    private static bool _warm;

    public static void EnsureStarted(Context? context = null)
    {
        if (Volatile.Read(ref _started))
        {
            return;
        }

        lock (Gate)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            var baseContext = (context ?? Android.App.Application.Context)?.ApplicationContext
                              ?? context
                              ?? Android.App.Application.Context;
            _manager = (ConnectivityManager?)baseContext?.GetSystemService(Context.ConnectivityService);
            if (_manager is null)
            {
                CompleteWarmupLocked();
                return;
            }

            _thread = new HandlerThread("vienlink-net");
            _thread.Start();
            var handler = new Handler(_thread.Looper!);
            _callback = new Callback();
            _warmupTimer = new Timer(_ => CompleteWarmup(), null, WarmupInitialMs, Timeout.Infinite);
            try
            {
                // Подстановочный запрос: все сети, включая VPN и сети без интернета, — как GetAllNetworks.
                var request = new NetworkRequest.Builder().Build();
                if (request is null)
                {
                    _callback = null;
                    CompleteWarmupLocked();
                }
                else
                {
                    _manager.RegisterNetworkCallback(request, _callback, handler);
                }
            }
            catch (Exception exception)
            {
                AppLog.Write("android", "Не удалось зарегистрировать сетевой реестр", exception);
                _callback = null;
                CompleteWarmupLocked();
            }
        }
    }

    public static List<NetworkState> Snapshot()
    {
        EnsureStarted();
        lock (Gate)
        {
            if (!_warm)
            {
                var deadline = System.Environment.TickCount64 + SnapshotWaitMs;
                while (!_warm)
                {
                    var remaining = deadline - System.Environment.TickCount64;
                    if (remaining <= 0)
                    {
                        break;
                    }

                    Monitor.Wait(Gate, (int)remaining);
                }
            }

            var result = new List<NetworkState>(Entries.Count);
            foreach (var entry in Entries.Values)
            {
                result.Add(new NetworkState(entry.Network, entry.Capabilities, entry.LinkProperties));
            }

            return result;
        }
    }

    internal static string Describe()
    {
        var states = Snapshot();
        if (states.Count == 0)
        {
            return "нет сетей";
        }

        return string.Join(", ", states.Select(state =>
        {
            var caps = state.Capabilities;
            var parts = new List<string>();
            if (caps?.HasTransport(TransportType.Wifi) == true)
            {
                parts.Add("WIFI");
            }

            if (caps?.HasTransport(TransportType.Cellular) == true)
            {
                parts.Add("CELL");
            }

            if (caps?.HasTransport(TransportType.Ethernet) == true)
            {
                parts.Add("ETH");
            }

            if (caps?.HasTransport(TransportType.Vpn) == true)
            {
                parts.Add("VPN");
            }

            if (caps?.HasCapability(NetCapability.Validated) == true)
            {
                parts.Add("VALIDATED");
            }

            if (caps?.HasCapability(NetCapability.Internet) != true)
            {
                parts.Add("NO_INTERNET");
            }

            if (parts.Count == 0)
            {
                parts.Add("OTHER");
            }

            return string.Join("+", parts);
        }));
    }

    private static void CompleteWarmup()
    {
        lock (Gate)
        {
            if (_warm)
            {
                return;
            }

            CompleteWarmupLocked();
        }
    }

    private static void CompleteWarmupLocked()
    {
        _warm = true;
        Monitor.PulseAll(Gate);
    }

    private static void TouchWarmupLocked()
    {
        if (!_warm)
        {
            _warmupTimer?.Change(WarmupQuietMs, Timeout.Infinite);
        }
    }

    private static long Key(Network network) => network.NetworkHandle;

    private static void OnAvailable(Network network)
    {
        try
        {
            NetworkCapabilities? capabilities = null;
            LinkProperties? link = null;
            var manager = _manager;
            if (manager is not null)
            {
                try
                {
                    capabilities = manager.GetNetworkCapabilities(network);
                }
                catch (Exception)
                {
                    // Сеть могла исчезнуть между обратным вызовом и запросом свойств.
                }

                try
                {
                    link = manager.GetLinkProperties(network);
                }
                catch (Exception)
                {
                    // Сеть могла исчезнуть между обратным вызовом и запросом свойств.
                }
            }

            var key = Key(network);
            lock (Gate)
            {
                Entries[key] = new Entry(network, capabilities, link);
                TouchWarmupLocked();
            }
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "сеть не добавлена в реестр: " + exception.Message);
        }
    }

    private static void OnLost(Network network)
    {
        try
        {
            var key = Key(network);
            lock (Gate)
            {
                Entries.Remove(key);
                TouchWarmupLocked();
            }
        }
        catch (Exception)
        {
            // Сеть могла исчезнуть до чтения handle.
        }
    }

    private static void OnCapabilitiesChanged(Network network, NetworkCapabilities capabilities)
    {
        try
        {
            var key = Key(network);
            lock (Gate)
            {
                if (Entries.TryGetValue(key, out var existing))
                {
                    Entries[key] = new Entry(network, capabilities, existing.LinkProperties);
                    TouchWarmupLocked();
                    return;
                }
            }

            LinkProperties? link = null;
            try
            {
                link = _manager?.GetLinkProperties(network);
            }
            catch (Exception)
            {
                // Сеть могла исчезнуть.
            }

            lock (Gate)
            {
                Entries[key] = new Entry(network, capabilities, link);
                TouchWarmupLocked();
            }
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "свойства сети не обновлены: " + exception.Message);
        }
    }

    private static void OnLinkPropertiesChanged(Network network, LinkProperties link)
    {
        try
        {
            var key = Key(network);
            lock (Gate)
            {
                if (Entries.TryGetValue(key, out var existing))
                {
                    Entries[key] = new Entry(network, existing.Capabilities, link);
                    TouchWarmupLocked();
                    return;
                }
            }

            NetworkCapabilities? capabilities = null;
            try
            {
                capabilities = _manager?.GetNetworkCapabilities(network);
            }
            catch (Exception)
            {
                // Сеть могла исчезнуть.
            }

            lock (Gate)
            {
                Entries[key] = new Entry(network, capabilities, link);
                TouchWarmupLocked();
            }
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "маршруты сети не обновлены: " + exception.Message);
        }
    }

    private sealed class Callback : ConnectivityManager.NetworkCallback
    {
        public override void OnAvailable(Network network) => NetworkRegistry.OnAvailable(network);

        public override void OnLost(Network network) => NetworkRegistry.OnLost(network);

        public override void OnCapabilitiesChanged(Network network, NetworkCapabilities capabilities) =>
            NetworkRegistry.OnCapabilitiesChanged(network, capabilities);

        public override void OnLinkPropertiesChanged(Network network, LinkProperties linkProperties) =>
            NetworkRegistry.OnLinkPropertiesChanged(network, linkProperties);

        public override void OnUnavailable() => CompleteWarmup();
    }
}
