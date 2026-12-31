using Android.Net;

namespace VieNLink.Mobile;

/// <summary>
/// Выбор физического интерфейса для ядра (C#-платформа; в обычных сборках тот же
/// алгоритм реализован в <c>VieNLinkJavaBridge</c>).
/// Берётся сеть по умолчанию системы, а при поднятом VPN — физическая сеть под нашим VPN
/// (по типу транспорта), с предпочтением подтверждённой (VALIDATED). Перебор
/// всех сетей без этого отдавал ядру первую попавшуюся сеть: Wi-Fi без интернета
/// (wlan0) при работающей мобильной — и соединения падали с
/// «no available network interface».
/// </summary>
internal static class DefaultNetworkPicker
{
    public static (string Name, int Index, bool Metered)? Pick(ConnectivityManager? manager)
    {
        if (manager is null)
        {
            return null;
        }

        Network? active = null;
        NetworkCapabilities? activeCaps = null;
        try
        {
            active = manager.ActiveNetwork;
            activeCaps = active is null ? null : manager.GetNetworkCapabilities(active);
        }
        catch (Exception)
        {
            // Сеть исчезла между вызовами — идём перебором.
        }

        if (active is not null && activeCaps is not null &&
            !activeCaps.HasTransport(TransportType.Vpn) &&
            activeCaps.HasCapability(NetCapability.Internet))
        {
            LinkProperties? activeLink = null;
            try
            {
                activeLink = manager.GetLinkProperties(active);
            }
            catch (Exception)
            {
                // Сеть исчезла — ниже попробуем перебором.
            }

            var activeDescription = Describe(activeCaps, activeLink);
            if (activeDescription is not null)
            {
                return activeDescription;
            }
        }

        var activeIsVpn = activeCaps is not null && activeCaps.HasTransport(TransportType.Vpn);
        (string Name, int Index, bool Metered)? best = null;
        var bestScore = int.MinValue;
        try
        {
            foreach (var state in NetworkRegistry.Snapshot())
            {
                var caps = state.Capabilities;
                if (caps is null || !caps.HasCapability(NetCapability.Internet) ||
                    caps.HasTransport(TransportType.Vpn))
                {
                    continue;
                }

                var score = 0;
                if (caps.HasCapability(NetCapability.Validated))
                {
                    score += 100;
                }

                if (activeIsVpn && activeCaps is not null && SameTransport(activeCaps, caps))
                {
                    score += 50;
                }

                if (best is not null && score <= bestScore)
                {
                    continue;
                }

                var description = Describe(caps, state.LinkProperties);
                if (description is null)
                {
                    continue;
                }

                best = description;
                bestScore = score;
            }
        }
        catch (Exception)
        {
            // Нет разрешения/сеть исчезла — ядро останется на прежнем интерфейсе.
        }

        return best;
    }

    private static bool SameTransport(NetworkCapabilities left, NetworkCapabilities right) =>
        (left.HasTransport(TransportType.Wifi) && right.HasTransport(TransportType.Wifi)) ||
        (left.HasTransport(TransportType.Cellular) && right.HasTransport(TransportType.Cellular)) ||
        (left.HasTransport(TransportType.Ethernet) && right.HasTransport(TransportType.Ethernet));

    private static (string Name, int Index, bool Metered)? Describe(
        NetworkCapabilities? caps, LinkProperties? link)
    {
        if (caps is null || link is null)
        {
            return null;
        }

        var name = link.InterfaceName;
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var index = 0;
        try
        {
            index = Java.Net.NetworkInterface.GetByName(name)?.Index ?? 0;
        }
        catch (Exception)
        {
            // Индекс не критичен: ядро умеет работать и без него.
        }

        var metered = !caps.HasCapability(NetCapability.NotMetered);
        return (name!, index, metered);
    }
}
