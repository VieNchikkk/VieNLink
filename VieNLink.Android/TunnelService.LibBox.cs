using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;

namespace VieNLink.Mobile;

public sealed partial class TunnelService : VpnService
{
    /// <summary>
    /// Последний конфиг ядра: по нему пересоздаётся VPN-сеть, если Android
    /// пометил частный DNS сломанным и приложения остались без резолва.
    /// </summary>
    private string? _lastConfigJson;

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
#if !JAVA_PLATFORM
            _tunDenied = false;
#endif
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

            Android.Util.Log.Info("VieNLink", "шаг 1: version=" + Libbox.LibboxCore.Version());

            Libbox.LibboxCore.CheckConfig(configJson);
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

#if !JAVA_PLATFORM
            _tunDenied = false;
#endif
            _tunDescriptor = builder.Establish();
            if (_tunDescriptor is null)
            {
#if !JAVA_PLATFORM
                _tunDenied = true;
#endif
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
#if !JAVA_PLATFORM
            _tunDenied = false;
#endif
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
                foreach (var network in NetworkCompat.AllNetworks(_connectivity))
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
}
