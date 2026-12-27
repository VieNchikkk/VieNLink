namespace VieNLink.Mobile;

/// <summary>
/// Держит <see cref="TlsFragmentForwarder"/> внутри процесса приложения.
/// Сокеты форвардера не попадают в собственный TUN: процесс исключён из VPN
/// через <c>addDisallowedApplication</c>, поэтому прямой канал не замыкается.
/// </summary>
internal static class ForwarderHost
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static TlsFragmentForwarder? _forwarder;

    public static bool IsRunning => _forwarder?.IsRunning == true;

    public static int Port => _forwarder?.Port ?? 0;

    public static StreamFragmentMode Mode { get; private set; }

    public static StreamFragmentMode PreviewMode { get; private set; }

    public static StreamFragmentMode VideoMode { get; private set; }

    public static long AcceptedConnections => _forwarder?.AcceptedConnections ?? 0;

    public static long FragmentedConnections => _forwarder?.FragmentedConnections ?? 0;

    /// <summary>Сколько UDP-ассоциаций (QUIC) обслужил релей.</summary>
    public static long UdpAssociations => _forwarder?.UdpAssociations ?? 0;

    /// <summary>Сколько фейковых QUIC Initial отправлено.</summary>
    public static long FakeQuicPackets => _forwarder?.FakeQuicPackets ?? 0;

    /// <summary>Сколько ответов пришло на поддельный QUIC Initial (отброшены).</summary>
    public static long FakeQuicReplies => _forwarder?.FakeQuicReplies ?? 0;

    /// <summary>QUIC-датаграммы вверх и ответы (downlink) через релей.</summary>
    public static long QuicUplinkPackets => _forwarder?.QuicUplinkPackets ?? 0;

    public static long QuicDownlinkPackets => _forwarder?.QuicDownlinkPackets ?? 0;

    public static long QuicUplinkBytes => _forwarder?.QuicUplinkBytes ?? 0;

    public static long QuicDownlinkBytes => _forwarder?.QuicDownlinkBytes ?? 0;

    /// <summary>Сколько байт реально пришло от видео-хостов.</summary>
    public static long VideoBytes => _forwarder?.VideoBytes ?? 0;

    /// <summary>Сколько видео-соединений отдали данные.</summary>
    public static long VideoConnections => _forwarder?.VideoConnections ?? 0;

    /// <summary>
    /// Ключ сети, на которой запущен обход: подтверждения в базе операторов пишем ей,
    /// даже если Wi-Fi/LTE переключили уже после запуска.
    /// </summary>
    public static string NetworkKey { get; private set; } = string.Empty;

    /// <summary>Запускает форвардер на свободном порту и возвращает его.</summary>
    public static async Task<int> StartAsync(
        StreamFragmentMode mode,
        bool fragmentAllHosts = false,
        StreamFragmentMode videoMode = StreamFragmentMode.None,
        StreamFragmentMode previewMode = StreamFragmentMode.None)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
            NetworkKey = NetworkPresets.Key(Android.App.Application.Context);

            var forwarder = new TlsFragmentForwarder();
            TlsFragmentForwarder.Trace = line => AppLog.Write("tun-bypass", line);
            TlsFragmentForwarder.VideoObserved = OnVideoObserved;
            TlsFragmentForwarder.QuicTrafficObserved = OnQuicTrafficObserved;
            TlsFragmentForwarder.QuicDownlinkSeen = OnQuicDownlinkSeen;
            await forwarder.StartAsync(mode, 0, fragmentAllHosts, videoMode, previewMode).ConfigureAwait(false);
            _forwarder = forwarder;
            Mode = mode;
            PreviewMode = previewMode;
            VideoMode = videoMode;
            return forwarder.Port;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task StopAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task StopCoreAsync()
    {
        var forwarder = _forwarder;
        _forwarder = null;
        NetworkKey = string.Empty;
        PreviewMode = StreamFragmentMode.None;
        VideoMode = StreamFragmentMode.None;
        TlsFragmentForwarder.Trace = null;
        TlsFragmentForwarder.VideoObserved = null;
        TlsFragmentForwarder.QuicTrafficObserved = null;
        TlsFragmentForwarder.QuicDownlinkSeen = null;

        if (forwarder is null)
        {
            return;
        }

        try
        {
            await forwarder.StopAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            AppLog.Write("tun-bypass", "Не удалось остановить форвардер", exception);
        }
    }

    private static readonly object PresetGate = new();
    private static DateTime _lastVideoPresetUtc;
    private static DateTime _lastQuicPresetUtc;
    private static DateTime _lastQuicVideoUtc;

    /// <summary>Не чаще раза в 5 минут: события приходят из разных потоков релея.</summary>
    private static bool TryTakePresetSlot(ref DateTime last)
    {
        var now = DateTime.UtcNow;
        lock (PresetGate)
        {
            if (now - last < TimeSpan.FromMinutes(5))
            {
                return false;
            }

            last = now;
            return true;
        }
    }

    /// <summary>
    /// Реальный видео-поток — лучшее доказательство, что стратегия работает: подтверждаем
    /// её в базе операторов (не чаще раза в 5 минут, чтобы не переписывать файл на каждом
    /// соединении). Так «звук прошёл, а видео пошло» тоже попадёт в статистику.
    /// </summary>
    private static void OnVideoObserved(string host, long bytes)
    {
        if (!TryTakePresetSlot(ref _lastVideoPresetUtc))
        {
            return;
        }

        try
        {
            var context = Android.App.Application.Context;
            AppLog.Write("presets",
                $"Видео реально пошло ({host}: {bytes} байт) через «{Mode}» — подтверждаю для " +
                $"«{NetworkPresets.Label(context)}»");
            NetworkPresets.RememberSuccess(
                context,
                Mode.ToString(),
                PreviewMode == StreamFragmentMode.None ? string.Empty : PreviewMode.ToString(),
                NetworkPresets.GetVideo(context),
                NetworkPresets.GetBlockQuic(context),
                transport: "tcp");
        }
        catch (Exception exception)
        {
            AppLog.Write("presets", "Не удалось подтвердить видео-стратегию", exception);
        }
    }

    /// <summary>
    /// QUIC-ответы идут прямо сейчас: отмечаем в базе, что видео играет через релей.
    /// Закрытия UDP-ассоциации не ждём — длинная сессия может не закрыться вовсе.
    /// </summary>
    private static void OnQuicDownlinkSeen()
    {
        if (!TryTakePresetSlot(ref _lastQuicVideoUtc))
        {
            return;
        }

        try
        {
            var context = Android.App.Application.Context;
            NetworkPresets.RememberVideo(
                context,
                Mode.ToString(),
                PreviewMode == StreamFragmentMode.None ? string.Empty : PreviewMode.ToString(),
                NetworkPresets.GetVideo(context),
                NetworkPresets.GetBlockQuic(context),
                "quic");
        }
        catch (Exception exception)
        {
            AppLog.Write("presets", "Не удалось отметить видео по QUIC", exception);
        }
    }

    /// <summary>
    /// Реальный QUIC-трафик: если пакеты уходят, а ответов нет — QUIC режут, блокируем его
    /// (видео пойдёт по TCP). Если ответы есть — QUIC работает, разрешаем. Синтетическая
    /// проба ненадёжна (Google может не ответить на чужой Initial), поэтому решает факт.
    /// </summary>
    private static void OnQuicTrafficObserved(int uplink, int downlink)
    {
        try
        {
            var context = Android.App.Application.Context;
            var blocked = NetworkPresets.GetBlockQuic(context);
            if (downlink > 0)
            {
                if (!blocked || !TryTakePresetSlot(ref _lastQuicPresetUtc))
                {
                    return;
                }

                NetworkPresets.SetBlockQuic(context, false);
                AppLog.Write("presets",
                    $"QUIC реально работает ({uplink} вверх / {downlink} вниз) — разрешаю для " +
                    $"«{NetworkPresets.Label(context)}»");
                return;
            }

            // Сюда попадает только ассоциация, реально дошедшая до релея, то есть
            // при снятой блокировке QUIC (blocked == false). Именно её молчание
            // (пакеты вверх есть, ответов нет) и должно включать блокировку.
            if (uplink < 50 || blocked || VideoBytes > 0 ||
                !TryTakePresetSlot(ref _lastQuicPresetUtc))
            {
                return;
            }

            NetworkPresets.SetBlockQuic(context, true);
            AppLog.Write("presets",
                $"QUIC молчит ({uplink} пакетов вверх, 0 вниз, видео не шло) — " +
                "блокирую при следующем включении обхода (работающую сессию не трогаю)");
        }
        catch (Exception exception)
        {
            AppLog.Write("presets", "Не удалось применить решение по QUIC", exception);
        }
    }
}
