package com.vienlink.platform;

import android.content.Context;
import android.net.ConnectivityManager;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.net.VpnService;
import android.os.ParcelFileDescriptor;
import android.util.Log;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

import libbox.CommandServer;
import libbox.InterfaceUpdateListener;
import libbox.Libbox;
import libbox.NetworkInterface;
import libbox.NetworkInterfaceIterator;
import libbox.OverrideOptions;
import libbox.TunOptions;

/**
 * Java-сторона ядра: один CommandServer на процесс, PlatformInterface и TUN.
 *
 * Вызывается из C# только при старте/остановке (через JNI-рефлексию);
 * всё, что ядро дёргает на каждом соединении (protect, DNS, owner), остаётся Java.
 */
public final class VieNLinkJavaBridge {
    private static final String TAG = "VieNLink";

    private static VpnService service;
    private static android.content.Context appContext;
    private static ParcelFileDescriptor tun;
    private static volatile boolean tunDenied;
    private static CommandServer server;
    private static final VieNLinkServerHandler handler = new VieNLinkServerHandler();
    private static final VieNLinkJavaPlatform platform = new VieNLinkJavaPlatform();
    private static volatile InterfaceUpdateListener interfaceListener;
    private static ConnectivityManager.NetworkCallback networkCallback;
    private static ConnectivityManager callbackManager;
    private static String lastInterfaceName;
    private static int lastInterfaceIndex = -1;
    private static boolean lastMetered;
    private static boolean hasLastInterface;
    // Снимок всех сетей с интернетом для выбора физического интерфейса. Заполняется
    // современным NetworkCallback (getAllNetworks помечен устаревшим в API 31).
    private static final Object networkCacheLock = new Object();
    private static final HashMap<Network, NetworkCapabilities> networkCache = new HashMap<>();

    // Маршрутизация по приложениям для TUN: 0 — все, 1 — только выбранные,
    // 2 — все, кроме выбранных (совпадает с AppRouteMode на стороне C#).
    private static volatile int appRouteMode = 0;
    private static volatile List<String> appRoutePackages = Collections.emptyList();

    private VieNLinkJavaBridge() {
    }

    public static void setService(VpnService value) {
        service = value;
        Log.i(TAG, "JavaBridge: VpnService " + (value == null ? "нет" : "готов"));
    }

    /**
     * Контекст приложения: нужен монитору сети в процессе :probe, где VpnService нет.
     * Вызывается из C# один раз при первом обращении к мосту.
     */
    public static void setContext(Context context) {
        appContext = context == null ? null : context.getApplicationContext();
    }

    /**
     * Настройки маршрутизации приложений. Вызывается из C# перед запуском ядра:
     * openTun() применяет их к VpnService.Builder при создании TUN.
     * mode: "All", "OnlyListed" или "AllExceptListed"; packages: пакеты через перевод строки.
     */
    public static void setAppRouting(String mode, String packages) {
        int parsedMode = 0;
        if ("OnlyListed".equals(mode)) {
            parsedMode = 1;
        } else if ("AllExceptListed".equals(mode)) {
            parsedMode = 2;
        }

        List<String> list = new ArrayList<>();
        if (packages != null) {
            for (String item : packages.split("\\n")) {
                String packageName = item.trim();
                if (!packageName.isEmpty()) {
                    list.add(packageName);
                }
            }
        }

        appRouteMode = parsedMode;
        appRoutePackages = Collections.unmodifiableList(list);
        Log.i(TAG, "JavaBridge: routing " + mode + ", apps " + list.size());
    }

    public static VpnService getService() {
        return service;
    }

    public static void start(String config) throws Exception {
        tunDenied = false;
        if (server == null) {
            server = Libbox.newCommandServer(handler, platform);
            Log.i(TAG, "JavaBridge: CommandServer " + (server == null ? "null" : "создан"));
        }
        if (server == null) {
            throw new IllegalStateException("newCommandServer вернул null");
        }

        server.startOrReloadService(config, new OverrideOptions());
        Log.i(TAG, "JavaBridge: StartOrReloadService выполнен");
    }

    public static void stop() {
        try {
            if (server != null) {
                server.closeService();
                server.close();
            }
        } catch (Throwable t) {
            Log.w(TAG, "JavaBridge: остановка ядра: " + t.getMessage());
        }
        server = null;
        closeTun();
        stopInterfaceMonitor();
        service = null;
        Log.i(TAG, "JavaBridge: остановлен");
    }

    public static void closeTun() {
        try {
            if (tun != null) {
                tun.close();
            }
        } catch (Throwable ignored) {
        }
        tun = null;
    }

    public static boolean hasTun() {
        return tun != null;
    }

    /**
     * Последняя попытка открыть TUN не удалась из-за занятого слота VPN
     * (другое приложение держит VpnService) или отсутствия разрешения.
     * В этом случае сервер ни при чём: попытку нельзя записывать как провал.
     */
    public static boolean wasTunDenied() {
        return tunDenied;
    }

    static int openTun(TunOptions options) {
        if (options == null || service == null) {
            return -1;
        }

        tunDenied = false;
        try {
            VpnService.Builder builder = service.new Builder()
                    .setSession("VieNLink")
                    .setMtu(options.getMTU() > 0 ? options.getMTU() : 1500);

            applyAppRouting(builder);

            addPrefixes(builder, options.getInet4Address(), false);
            addPrefixes(builder, options.getInet6Address(), false);

            // Маршруты, которыми захватывается трафик приложений. Адреса (172.19.0.1/30)
            // сюда считать нельзя: иначе fallback ниже никогда не сработает и в VPN
            // попадёт только собственный подсет — DNS доходит (на 172.19.0.1), а
            // TCP приложений ходит напрямую мимо TUN.
            int routes = 0;
            routes += addPrefixes(builder, options.getInet4RouteAddress(), true);
            routes += addPrefixes(builder, options.getInet6RouteAddress(), true);
            if (routes == 0) {
                builder.addRoute("0.0.0.0", 0);
            }

            if (!addDns(builder, options.getDNSServerAddress())) {
                builder.addDnsServer("1.1.1.1");
            }

            closeTun();
            tun = builder.establish();
            if (tun == null) {
                tunDenied = true;
                Log.w(TAG, "JavaBridge: TUN не создан (слот VPN занят другим приложением или нет разрешения)");
                return -1;
            }

            Log.i(TAG, "JavaBridge: TUN поднят, fd=" + tun.getFd());
            return tun.getFd();
        } catch (Throwable t) {
            tunDenied = false;
            Log.e(TAG, "JavaBridge: ошибка TUN", t);
            return -1;
        }
    }

    /**
     * Применяет выбранный в UI режим маршрутизации приложений. VpnService.Builder
     * принимает либо список разрешённых (addAllowedApplication), либо список
     * исключённых (addDisallowedApplication); вызывать оба способа нельзя.
     * Свой процесс всегда остаётся вне туннеля, иначе сокеты ядра уйдут в него же.
     */
    private static void applyAppRouting(VpnService.Builder builder) {
        String self = service.getPackageName();
        int mode = appRouteMode;
        List<String> packages = appRoutePackages;

        if (mode == 1 && !packages.isEmpty()) {
            int applied = 0;
            for (String packageName : packages) {
                if (packageName == null || packageName.isEmpty() || packageName.equals(self)) {
                    continue;
                }
                try {
                    builder.addAllowedApplication(packageName);
                    applied++;
                } catch (Throwable t) {
                    // Приложение удалили после настройки — просто пропускаем.
                    Log.w(TAG, "apps: " + packageName + ": " + t.getMessage());
                }
            }

            if (applied > 0) {
                // Свой процесс не в списке разрешённых, поэтому в туннель не попадает.
                Log.i(TAG, "apps: режим OnlyListed, приложений " + applied);
                return;
            }

            Log.w(TAG, "apps: список OnlyListed пуст после проверки — туннелируем все, кроме себя");
            mode = 0;
        }

        if (mode == 2 && !packages.isEmpty()) {
            int applied = 0;
            for (String packageName : packages) {
                if (packageName == null || packageName.isEmpty() || packageName.equals(self)) {
                    continue;
                }
                try {
                    builder.addDisallowedApplication(packageName);
                    applied++;
                } catch (Throwable t) {
                    // Приложение удалили после настройки — просто пропускаем.
                    Log.w(TAG, "apps: " + packageName + ": " + t.getMessage());
                }
            }

            if (applied > 0) {
                // Свой процесс вне туннеля: иначе запросы ядра уйдут в него же.
                try {
                    builder.addDisallowedApplication(self);
                } catch (Throwable t) {
                    Log.w(TAG, "apps: " + self + ": " + t.getMessage());
                }
                Log.i(TAG, "apps: режим AllExceptListed, приложений " + applied);
                return;
            }
        }

        // «Все приложения» (или список пуст) — туннелируем всех, кроме себя.
        try {
            builder.addDisallowedApplication(self);
        } catch (Throwable t) {
            Log.w(TAG, "apps: " + self + ": " + t.getMessage());
        }
    }

    private static int addPrefixes(VpnService.Builder builder, libbox.RoutePrefixIterator iterator, boolean asRoute) {
        if (iterator == null) {
            return 0;
        }

        int added = 0;
        while (iterator.hasNext()) {
            libbox.RoutePrefix prefix = iterator.next();
            if (prefix == null) {
                continue;
            }

            String address = prefix.address();
            if (address == null || address.isEmpty()) {
                continue;
            }

            if (asRoute) {
                builder.addRoute(address, prefix.prefix());
            } else {
                builder.addAddress(address, prefix.prefix());
            }
            added++;
        }
        return added;
    }

    private static boolean addDns(VpnService.Builder builder, libbox.StringIterator iterator) {
        boolean added = false;
        if (iterator != null) {
            while (iterator.hasNext()) {
                String server = iterator.next();
                if (server != null && !server.isEmpty()) {
                    builder.addDnsServer(server);
                    added = true;
                }
            }
        }
        return added;
    }

    static void protect(int fd) {
        if (service != null) {
            try {
                service.protect(fd);
            } catch (Throwable t) {
                Log.w(TAG, "protect(" + fd + "): " + t.getMessage());
            }
        }
    }

    static boolean protectDatagram(java.net.DatagramSocket socket) {
        return service != null && service.protect(socket);
    }

    static NetworkInterfaceIterator getInterfaces() {
        List<NetworkInterface> list = new ArrayList<>();
        try {
            for (java.net.NetworkInterface source : Collections.list(java.net.NetworkInterface.getNetworkInterfaces())) {
                NetworkInterface item = new NetworkInterface();
                item.setName(source.getName());
                item.setIndex(source.getIndex());
                item.setMTU(1500);
                item.setFlags(source.isUp() ? 1 : 0);
                item.setType(1);
                item.setMetered(false);
                list.add(item);
            }
        } catch (Throwable t) {
            Log.w(TAG, "getInterfaces: " + t.getMessage());
        }
        return new VieNLinkIterators.NetworkInterfaces(list);
    }

    private static ConnectivityManager getConnectivityManager() {
        Context context = service != null ? service : appContext;
        if (context == null) {
            return null;
        }
        return (ConnectivityManager) context.getSystemService(Context.CONNECTIVITY_SERVICE);
    }

    static synchronized void startDefaultInterfaceMonitor(InterfaceUpdateListener listener) {
        interfaceListener = listener;
        ConnectivityManager cm = getConnectivityManager();
        if (cm == null) {
            // В :probe VpnService нет: без контекста приложения сеть не определить.
            Log.w(TAG, "startDefaultInterfaceMonitor: ConnectivityManager недоступен");
            return;
        }

        // При (пере)запуске ядра сообщаем текущий интерфейс заново, даже если имя то же.
        hasLastInterface = false;
        if (networkCallback == null) {
            networkCallback = new ConnectivityManager.NetworkCallback() {
                @Override
                public void onAvailable(Network network) {
                    rememberNetwork(network, null);
                    refreshDefaultInterface(getConnectivityManager());
                }

                @Override
                public void onLost(Network network) {
                    forgetNetwork(network);
                    refreshDefaultInterface(getConnectivityManager());
                }

                @Override
                public void onCapabilitiesChanged(Network network, NetworkCapabilities caps) {
                    rememberNetwork(network, caps);
                    refreshDefaultInterface(getConnectivityManager());
                }

                @Override
                public void onUnavailable() {
                    refreshDefaultInterface(getConnectivityManager());
                }
            };
            try {
                // Слушаем все сети с интернетом (а не только default): при поднятом VPN
                // default — это наш tun0, а смена Wi-Fi ↔ мобильная приходит изменением
                // свойств/появлением/потерей физической сети.
                NetworkRequest request = new NetworkRequest.Builder()
                        .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                        .build();
                cm.registerNetworkCallback(request, networkCallback);
                callbackManager = cm;
            } catch (Throwable t) {
                networkCallback = null;
                callbackManager = null;
                Log.w(TAG, "registerNetworkCallback: " + t.getMessage());
            }
        }

        refreshDefaultInterface(cm);
    }

    static synchronized void stopInterfaceMonitor() {
        interfaceListener = null;
        hasLastInterface = false;
        if (networkCallback != null && callbackManager != null) {
            try {
                callbackManager.unregisterNetworkCallback(networkCallback);
            } catch (Throwable t) {
                Log.w(TAG, "unregisterNetworkCallback: " + t.getMessage());
            }
        }
        networkCallback = null;
        callbackManager = null;
        synchronized (networkCacheLock) {
            networkCache.clear();
        }
    }

    private static void rememberNetwork(Network network, NetworkCapabilities caps) {
        if (caps == null) {
            ConnectivityManager cm = getConnectivityManager();
            if (cm != null) {
                try {
                    caps = cm.getNetworkCapabilities(network);
                } catch (Throwable ignored) {
                }
            }
        }
        synchronized (networkCacheLock) {
            networkCache.put(network, caps);
        }
    }

    private static void forgetNetwork(Network network) {
        synchronized (networkCacheLock) {
            networkCache.remove(network);
        }
    }

    /**
     * Выбирает физическую сеть: сеть по умолчанию системы, а при поднятом VPN —
     * физическую под нашим VPN (по типу транспорта), предпочитая подтверждённую (VALIDATED).
     * Список сетей — снимок кэша NetworkCallback; перебор первой попавшейся сети давал
     * мёртвый wlan0 при Wi-Fi без интернета и соединения падали с «no available network interface».
     */
    private static Network pickPhysicalNetwork(ConnectivityManager cm) {
        Network active = null;
        NetworkCapabilities activeCaps = null;
        try {
            active = cm.getActiveNetwork();
            activeCaps = active == null ? null : cm.getNetworkCapabilities(active);
        } catch (Throwable t) {
            Log.w(TAG, "getActiveNetwork: " + t.getMessage());
        }

        if (active != null && activeCaps != null
                && !activeCaps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
                && activeCaps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) {
            return active;
        }

        boolean activeIsVpn = activeCaps != null
                && activeCaps.hasTransport(NetworkCapabilities.TRANSPORT_VPN);
        Network best = null;
        int bestScore = Integer.MIN_VALUE;
        try {
            HashMap<Network, NetworkCapabilities> snapshot;
            synchronized (networkCacheLock) {
                snapshot = new HashMap<>(networkCache);
            }
            for (Map.Entry<Network, NetworkCapabilities> entry : snapshot.entrySet()) {
                NetworkCapabilities caps = entry.getValue();
                if (caps == null
                        || !caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                        || caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) {
                    continue;
                }

                int score = 0;
                if (caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED)) {
                    score += 100;
                }
                if (activeIsVpn && sameTransport(activeCaps, caps)) {
                    score += 50;
                }
                if (best == null || score > bestScore) {
                    best = entry.getKey();
                    bestScore = score;
                }
            }
        } catch (Throwable t) {
            Log.w(TAG, "pickPhysicalNetwork: " + t.getMessage());
        }
        return best;
    }

    private static boolean sameTransport(NetworkCapabilities vpnCaps, NetworkCapabilities other) {
        if (vpnCaps == null || other == null) {
            return false;
        }
        return (vpnCaps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) && other.hasTransport(NetworkCapabilities.TRANSPORT_WIFI))
                || (vpnCaps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) && other.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR))
                || (vpnCaps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) && other.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET));
    }

    private static synchronized void refreshDefaultInterface(ConnectivityManager cm) {
        InterfaceUpdateListener listener = interfaceListener;
        if (listener == null || cm == null) {
            return;
        }

        try {
            Network network = pickPhysicalNetwork(cm);
            if (network == null) {
                // Новой сети ещё нет (Wi-Fi пропал, мобильная поднимается) — ждём колбэк.
                Log.i(TAG, "интерфейс по умолчанию: подходящей сети нет");
                return;
            }

            NetworkCapabilities caps = cm.getNetworkCapabilities(network);
            LinkProperties link = cm.getLinkProperties(network);
            String name = link != null ? link.getInterfaceName() : null;
            if (caps == null || name == null || name.isEmpty()) {
                return;
            }

            int index = 0;
            try {
                java.net.NetworkInterface ni = java.net.NetworkInterface.getByName(name);
                if (ni != null) {
                    index = ni.getIndex();
                }
            } catch (Throwable ignored) {
            }

            boolean metered = !caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_METERED);
            if (hasLastInterface && name.equals(lastInterfaceName)
                    && index == lastInterfaceIndex && metered == lastMetered) {
                return;
            }

            lastInterfaceName = name;
            lastInterfaceIndex = index;
            lastMetered = metered;
            hasLastInterface = true;
            listener.updateDefaultInterface(name, index, metered, false);
            Log.i(TAG, "интерфейс по умолчанию: " + name + " (" + index + "), metered=" + metered);
        } catch (Throwable t) {
            Log.w(TAG, "refreshDefaultInterface: " + t.getMessage());
        }
    }
}
