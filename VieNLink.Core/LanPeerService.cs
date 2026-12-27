using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VieNLink;

/// <summary>Сервер, которым устройство делится с соседями по локальной сети.</summary>
internal sealed class LanSharedNode
{
    public string RawLink { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Protocol { get; set; } = string.Empty;
    public int? DelayMs { get; set; }
    public double? SpeedMbps { get; set; }
    public bool? YoutubeOk { get; set; }
    public bool? TelegramOk { get; set; }
    public bool? UniversalOk { get; set; }
    public bool? DiscordOk { get; set; }
    public bool? GooglevideoOk { get; set; }
    public int? YoutubeDelayMs { get; set; }
    public int? TelegramDelayMs { get; set; }
    public int? DiscordDelayMs { get; set; }
    public int? GooglevideoDelayMs { get; set; }
    public int OpenDomains { get; set; }
    public DateTime? CheckedAtUtc { get; set; }
}

/// <summary>Пакет LAN-протокола: discovery-hello и ответ HTTP /api/lan/nodes.</summary>
internal sealed class LanPacket
{
    public string Magic { get; set; } = LanPeerService.Magic;
    public int Version { get; set; } = LanPeerService.ProtocolVersion;
    public string Kind { get; set; } = "hello";
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public int HttpPort { get; set; }
    public int NodeCount { get; set; }

    /// <summary>
    /// Короткий отпечаток состава списка серверов (SHA-256 по отсортированным RawLink).
    /// Позволяет не качать список, если состав не менялся; количество серверов само по
    /// себе не показатель — оно может уменьшиться, а новые серверы появиться.
    /// </summary>
    public string Fingerprint { get; set; } = string.Empty;

    /// <summary>
    /// Просьба ответить unicast-hello, даже если отправитель уже известен.
    /// Нужна после перезапуска LAN-обмена на устройстве: его список соседей пуст,
    /// а остальные уже знают его и без флага молчат (иначе был бы пинг-понг).
    /// В ответе всегда false.
    /// </summary>
    public bool RequestReply { get; set; }

    public DateTime GeneratedAtUtc { get; set; }
    public List<LanSharedNode> Nodes { get; set; } = new();
}

internal sealed class LanPeerImport
{
    public string PeerId { get; init; } = string.Empty;
    public string PeerName { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public IReadOnlyList<LanSharedNode> Nodes { get; init; } = Array.Empty<LanSharedNode>();
}

internal sealed class LanPeerInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public int HttpPort { get; init; }
    public int NodeCount { get; init; }
    public DateTime LastSeenUtc { get; init; }
}

internal sealed class LanPeerOptions
{
    public string DeviceName { get; set; } = "VieNLink";
    public string Platform { get; set; } = string.Empty;

    /// <summary>Как часто рассылать hello (по умолчанию 30 минут; на ТВ — раз в час).</summary>
    public TimeSpan HelloInterval { get; set; } = TimeSpan.FromSeconds(1800);

    /// <summary>Как часто забирать полный список у соседа (по умолчанию 30 минут; на ТВ — раз в час).</summary>
    public TimeSpan PeerPullInterval { get; set; } = TimeSpan.FromSeconds(1800);

    /// <summary>Сколько сосед считается живым после hello (по умолчанию 90 минут; на ТВ — 2 часа).</summary>
    public TimeSpan PeerFresh { get; set; } = TimeSpan.FromSeconds(5400);

    /// <summary>Какие рабочие серверы отдавать соседям (вызывается из сетевого потока).</summary>
    public Func<IReadOnlyList<LanSharedNode>>? GetSharedNodes { get; set; }

    /// <summary>Получены серверы соседа (вызывается из сетевого потока; платформа сама marshals в UI/хранилище).</summary>
    public Action<LanPeerImport>? OnNodesReceived { get; set; }
}

/// <summary>
/// Обмен рабочими серверами между устройствами VieNLink в одной локальной сети:
/// UDP-broadcast discovery (порт 45879) + небольшой HTTP-сервер (45880+) на каждом
/// устройстве. Устройства видят друг друга, периодически забирают рабочие серверы
/// соседей и отдают их платформе для приоритетной проверки.
/// </summary>
internal static class LanPeerService
{
    public const string Magic = "VIENLINK_LAN";
    public const int ProtocolVersion = 1;
    public const int DiscoveryPort = 45879;
    private const int HttpPortStart = 45880;
    private const int HttpPortAttempts = 16;
    private const int MaxSharedNodes = 150;
    private const int MaxResponseBytes = 2 * 1024 * 1024;

    // Обмен намеренно нечастый и с паузами: hello раз в 30 минут (было 2 минуты —
    // слишком частые пробуждения Wi-Fi/процесса), крошечный UDP-пакет без списка
    // серверов; полный список (до 150 серверов) — по HTTP раз в 30 минут или сразу,
    // если состав у соседа изменился (см. Fingerprint). При запуске приложения,
    // загрузке устройства и подключении Wi-Fi/Ethernet обмен запускается сразу
    // (событийно), новый сосед опрашивается сразу, не дожидаясь таймера.
    private static TimeSpan _helloInterval = TimeSpan.FromSeconds(1800);
    private static TimeSpan _peerPullInterval = TimeSpan.FromSeconds(1800);
    private static TimeSpan _peerFresh = TimeSpan.FromSeconds(5400);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class PeerState
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Platform = string.Empty;
        public string Address = string.Empty;
        public int HttpPort;
        public int NodeCount;
        public DateTime LastSeenUtc;
        public DateTime LastPullUtc;
        public bool NeedsPull = true;

        /// <summary>Отпечаток состава, который сосед объявил в последнем hello.</summary>
        public string AdvertisedFingerprint = string.Empty;

        /// <summary>Отпечаток состава, реально полученного в прошлый раз (LastHash).</summary>
        public string LastHash = string.Empty;
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, PeerState> Peers = new(StringComparer.OrdinalIgnoreCase);
    private static LanPeerOptions? _options;
    private static string _deviceId = string.Empty;
    private static string _deviceName = "VieNLink";
    private static string _platform = string.Empty;
    private static CancellationTokenSource? _cts;
    private static UdpClient? _udp;
    private static TcpListener? _http;
    private static int _running;
    private static int _httpPort;
    private static int _discoveredEvents;

    public static bool IsRunning => Volatile.Read(ref _running) == 1;
    public static int HttpPort => Volatile.Read(ref _httpPort);

    public static IReadOnlyList<LanPeerInfo> GetPeers()
    {
        lock (Gate)
        {
            var cutoff = DateTime.UtcNow - _peerFresh;
            return Peers.Values
                .Where(peer => peer.LastSeenUtc >= cutoff)
                .OrderByDescending(peer => peer.LastSeenUtc)
                .Select(peer => new LanPeerInfo
                {
                    Id = peer.Id,
                    Name = peer.Name,
                    Platform = peer.Platform,
                    Address = peer.Address,
                    HttpPort = peer.HttpPort,
                    NodeCount = peer.NodeCount,
                    LastSeenUtc = peer.LastSeenUtc,
                })
                .ToList();
        }
    }

    public static void Start(LanPeerOptions options)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return;
        }

        _options = options;
        _helloInterval = options.HelloInterval > TimeSpan.Zero ? options.HelloInterval : TimeSpan.FromSeconds(1800);
        _peerPullInterval = options.PeerPullInterval > TimeSpan.Zero ? options.PeerPullInterval : TimeSpan.FromSeconds(1800);
        _peerFresh = options.PeerFresh > TimeSpan.Zero ? options.PeerFresh : TimeSpan.FromSeconds(5400);
        _deviceId = LoadOrCreateDeviceId();
        _deviceName = string.IsNullOrWhiteSpace(options.DeviceName) ? "VieNLink" : options.DeviceName.Trim();
        if (_deviceName.Length > 64)
        {
            _deviceName = _deviceName[..64];
        }

        _platform = options.Platform ?? string.Empty;
        lock (Gate)
        {
            Peers.Clear();
        }

        lock (Gate)
        {
            _cts = new CancellationTokenSource();
        }

        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            udp.EnableBroadcast = true;
            _udp = udp;
        }
        catch (Exception exception)
        {
            AppLog.Write("lan", "UDP-discovery не запущен: " + exception.Message);
        }

        try
        {
            for (var attempt = 0; attempt < HttpPortAttempts; attempt++)
            {
                var listener = new TcpListener(IPAddress.Any, HttpPortStart + attempt);
                try
                {
                    listener.Start();
                    _http = listener;
                    Volatile.Write(ref _httpPort, HttpPortStart + attempt);
                    break;
                }
                catch (SocketException)
                {
                    // Порт занят — пробуем следующий.
                }
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("lan", "HTTP-сервер LAN не запущен: " + exception.Message);
        }

        if (_udp is null && _http is null)
        {
            Interlocked.Exchange(ref _running, 0);
            return;
        }

        AppLog.Write("lan",
            $"LAN-обмен запущен: «{_deviceName}» ({_platform}), HTTP {HttpPort}, UDP {DiscoveryPort}");
        var token = _cts!.Token;
        _ = Task.Run(() => DiscoveryLoopAsync(token));
        _ = Task.Run(() => HttpServerLoopAsync(token));
        _ = Task.Run(() => BroadcastLoopAsync(token));
    }

    public static void Stop()
    {
        if (Interlocked.Exchange(ref _running, 0) == 0)
        {
            return;
        }

        lock (Gate)
        {
            try
            {
                _cts?.Cancel();
            }
            catch (Exception)
            {
            }

            _cts?.Dispose();
            _cts = null;
        }

        try
        {
            _udp?.Close();
        }
        catch (Exception)
        {
        }

        try
        {
            _http?.Stop();
        }
        catch (Exception)
        {
        }

        _udp = null;
        _http = null;
        Volatile.Write(ref _httpPort, 0);
        _options = null;
        AppLog.Write("lan", "LAN-обмен остановлен");
    }

    /// <summary>
    /// Отправить hello немедленно (например, после смены настроек). Списки у соседей
    /// при этом не запрашиваются вне расписания — только по обычному таймеру.
    /// </summary>
    public static void RequestDiscovery()
    {
        if (!IsRunning)
        {
            return;
        }

        _ = Task.Run(() => BroadcastHelloAsync(CancellationToken.None));
    }

    /// <summary>
    /// Ручной сбор (кнопка на ТВ): разослать hello и сразу забрать списки у всех
    /// найденных соседей, даже если отпечаток состава не менялся (обновит свежесть
    /// и задержки). После рассылки даём соседям секунду ответить и опрашиваем.
    /// </summary>
    public static void RequestFullRefresh()
    {
        if (!IsRunning)
        {
            return;
        }

        lock (Gate)
        {
            foreach (var peer in Peers.Values)
            {
                peer.NeedsPull = true;
                peer.LastPullUtc = DateTime.MinValue;
                peer.LastHash = string.Empty;
            }
        }

        _ = Task.Run(async () =>
        {
            try
            {
                // RequestReply: соседи, которые уже знают это устройство, тоже ответят,
                // и после перезапуска LAN-обмена мы снова получим их адреса.
                await BroadcastHelloAsync(CancellationToken.None, requestReply: true).ConfigureAwait(false);
                await Task.Delay(1500).ConfigureAwait(false);
                await PullPeersAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                AppLog.Write("lan", "Ручной сбор серверов у соседей не удался", exception);
            }
        });
    }

    public static LanSharedNode ToShared(ProxyNode node) => new()
    {
        RawLink = node.RawLink,
        Name = node.Name,
        Protocol = node.Protocol,
        DelayMs = node.DelayMs,
        SpeedMbps = node.SpeedMbps,
        YoutubeOk = node.YoutubeOk,
        TelegramOk = node.TelegramOk,
        UniversalOk = node.UniversalOk,
        DiscordOk = node.DiscordOk,
        GooglevideoOk = node.GooglevideoOk,
        YoutubeDelayMs = node.YoutubeDelayMs,
        TelegramDelayMs = node.TelegramDelayMs,
        DiscordDelayMs = node.DiscordDelayMs,
        GooglevideoDelayMs = node.GooglevideoDelayMs,
        OpenDomains = node.OpenDomains,
        CheckedAtUtc = node.CheckedAtUtc,
    };

    private static string DataPath => Path.Combine(AppPaths.DataDirectory, "lan-device-id.txt");

    private static string LoadOrCreateDeviceId()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            if (File.Exists(DataPath))
            {
                var saved = File.ReadAllText(DataPath).Trim();
                if (saved.Length is >= 8 and <= 64)
                {
                    return saved;
                }
            }

            var created = Guid.NewGuid().ToString("N");
            File.WriteAllText(DataPath, created, new UTF8Encoding(false));
            return created;
        }
        catch (Exception exception)
        {
            AppLog.Write("lan", "Не удалось сохранить LAN-id устройства", exception);
            return Guid.NewGuid().ToString("N");
        }
    }

    private static bool IsLanAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = address.GetAddressBytes();
        return b[0] == 10 ||
               (b[0] == 172 && b[1] is >= 16 and <= 31) ||
               (b[0] == 192 && b[1] == 168) ||
               (b[0] == 169 && b[1] == 254) ||
               b[0] == 127;
    }

    private static LanPacket BuildHello(IReadOnlyList<LanSharedNode> shared, bool requestReply = false) => new()
    {
        Kind = "hello",
        Id = _deviceId,
        Name = _deviceName,
        Platform = _platform,
        HttpPort = HttpPort,
        NodeCount = shared.Count,
        Fingerprint = ComputeFingerprint(shared),
        RequestReply = requestReply,
        GeneratedAtUtc = DateTime.UtcNow,
    };

    /// <summary>
    /// Отпечаток именно состава списка (отсортированные RawLink), без задержек и
    /// времени: новые/удалённые серверы меняют отпечаток, даже если общее количество
    /// осталось прежним или уменьшилось.
    /// </summary>
    private static string ComputeFingerprint(IEnumerable<LanSharedNode> nodes)
    {
        var links = nodes
            .Where(node => node is not null && !string.IsNullOrWhiteSpace(node.RawLink))
            .Select(node => node.RawLink.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(link => link, StringComparer.Ordinal)
            .ToList();
        if (links.Count == 0)
        {
            return string.Empty;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', links)));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private static List<IPEndPoint> BroadcastTargets()
    {
        var targets = new List<IPEndPoint> { new(IPAddress.Broadcast, DiscoveryPort) };
        var seen = new HashSet<string>(StringComparer.Ordinal) { IPAddress.Broadcast.ToString() };
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (var info in ni.GetIPProperties().UnicastAddresses)
                {
                    if (info.Address.AddressFamily != AddressFamily.InterNetwork ||
                        info.IPv4Mask is null)
                    {
                        continue;
                    }

                    var ip = info.Address.GetAddressBytes();
                    var mask = info.IPv4Mask.GetAddressBytes();
                    if (mask.Length != 4)
                    {
                        continue;
                    }

                    var broadcast = new byte[4];
                    for (var i = 0; i < 4; i++)
                    {
                        broadcast[i] = (byte)(ip[i] | ~mask[i]);
                    }

                    var address = new IPAddress(broadcast);
                    if (seen.Add(address.ToString()))
                    {
                        targets.Add(new IPEndPoint(address, DiscoveryPort));
                    }
                }
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("lan", "Не удалось перечислить broadcast-адреса: " + exception.Message);
        }

        return targets;
    }

    private static List<LanSharedNode> GetSharedSnapshot()
    {
        try
        {
            var shared = _options?.GetSharedNodes?.Invoke();
            if (shared is null)
            {
                return new List<LanSharedNode>();
            }

            return shared
                .Where(node => node is not null && !string.IsNullOrWhiteSpace(node.RawLink))
                .Take(MaxSharedNodes)
                .ToList();
        }
        catch (Exception exception)
        {
            AppLog.Write("lan", "Ошибка получения списка серверов для LAN", exception);
            return new List<LanSharedNode>();
        }
    }

    private static async Task BroadcastHelloAsync(CancellationToken token, bool requestReply = false)
    {
        var udp = _udp;
        if (udp is null)
        {
            return;
        }

        try
        {
            var shared = GetSharedSnapshot();
            var bytes = JsonSerializer.SerializeToUtf8Bytes(BuildHello(shared, requestReply), Json);
            if (bytes.Length > 1400)
            {
                // Hello должен влезать в один UDP-пакет; список серверов тут не передаём
                // (только счётчик и отпечаток состава).
                bytes = JsonSerializer.SerializeToUtf8Bytes(
                    BuildHello(Array.Empty<LanSharedNode>(), requestReply), Json);
            }

            foreach (var target in BroadcastTargets())
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    await udp.SendAsync(bytes, bytes.Length, target).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
                {
                    // Один интерфейс мог отвалиться — шлём в остальные.
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AppLog.Write("lan", "Не удалось отправить LAN-hello", exception);
        }
    }

    private static async Task BroadcastLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await BroadcastHelloAsync(token).ConfigureAwait(false);
            await PullPeersAsync(token).ConfigureAwait(false);
            try
            {
                await Task.Delay(_helloInterval, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static async Task DiscoveryLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var udp = _udp;
            if (udp is null)
            {
                return;
            }

            try
            {
                var received = await udp.ReceiveAsync(token).ConfigureAwait(false);
                if (received.Buffer.Length == 0 || received.Buffer.Length > 4096 ||
                    !IsLanAddress(received.RemoteEndPoint.Address))
                {
                    continue;
                }

                LanPacket? packet;
                try
                {
                    packet = JsonSerializer.Deserialize<LanPacket>(received.Buffer, Json);
                }
                catch (JsonException)
                {
                    continue;
                }

                if (packet is null ||
                    !string.Equals(packet.Magic, Magic, StringComparison.Ordinal) ||
                    packet.Version != ProtocolVersion ||
                    !string.Equals(packet.Kind, "hello", StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(packet.Id) ||
                    string.Equals(packet.Id, _deviceId, StringComparison.OrdinalIgnoreCase) ||
                    packet.HttpPort is <= 0 or > 65535)
                {
                    continue;
                }

                var address = received.RemoteEndPoint.Address.IsIPv4MappedToIPv6
                    ? received.RemoteEndPoint.Address.MapToIPv4()
                    : received.RemoteEndPoint.Address;
                var isNew = false;
                var endpointChanged = false;
                var pullNow = false;
                lock (Gate)
                {
                    if (!Peers.TryGetValue(packet.Id, out var peer))
                    {
                        peer = new PeerState { Id = packet.Id };
                        Peers[packet.Id] = peer;
                        isNew = true;
                    }

                    var addressText = address.ToString();
                    endpointChanged =
                        !string.Equals(peer.Address, addressText, StringComparison.Ordinal) ||
                        peer.HttpPort != packet.HttpPort;
                    peer.Name = string.IsNullOrWhiteSpace(packet.Name) ? "VieNLink" : packet.Name.Trim();
                    peer.Platform = packet.Platform ?? string.Empty;
                    peer.Address = addressText;
                    peer.HttpPort = packet.HttpPort;
                    peer.NodeCount = packet.NodeCount;
                    peer.AdvertisedFingerprint = packet.Fingerprint ?? string.Empty;
                    peer.LastSeenUtc = DateTime.UtcNow;
                    // Состав у соседа изменился (в т.ч. при прежнем количестве) —
                    // забираем серверы сразу при этой проверке, не дожидаясь таймера.
                    var fingerprintChanged = peer.AdvertisedFingerprint.Length > 0 &&
                        !string.Equals(peer.AdvertisedFingerprint, peer.LastHash,
                            StringComparison.OrdinalIgnoreCase);
                    if (isNew || endpointChanged || fingerprintChanged)
                    {
                        // Сразу забираем список у нового соседа, при смене адреса/порта
                        // или при изменившемся отпечатке состава.
                        peer.NeedsPull = true;
                        peer.LastPullUtc = DateTime.MinValue;
                        pullNow = true;
                    }
                }

                if (pullNow)
                {
                    // Событие редкое (новый сосед/смена адреса) — можно опросить сразу,
                    // не дожидаясь двухминутного такта. Параллельный плановый опрос
                    // исключён защёлкой в PullPeersAsync.
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await PullPeersAsync(CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            AppLog.Write("lan", "Не удалось сразу опросить нового соседа", exception);
                        }
                    });
                }

                if (isNew)
                {
                    var n = Interlocked.Increment(ref _discoveredEvents);
                    if (n <= 20 || n % 10 == 0)
                    {
                        AppLog.Write("lan",
                            $"Найдено устройство «{packet.Name}» ({packet.Platform}) {address}:{packet.HttpPort}, серверов {packet.NodeCount}");
                    }
                }

                // Отвечаем unicast-hello только новому соседу, при смене его адреса или
                // по явной просьбе (RequestReply — ручной сбор/перезапуск LAN): ответ
                // на каждый обычный hello порождал бесконечный пинг-понг hello между
                // устройствами (постоянный CPU и трафик, на ТВ — до 90% ядра).
                // В ответе RequestReply не выставляем, поэтому цепочка обрывается.
                if (isNew || endpointChanged || packet.RequestReply)
                {
                    try
                    {
                        var reply = JsonSerializer.SerializeToUtf8Bytes(BuildHello(GetSharedSnapshot()), Json);
                        await udp.SendAsync(reply, reply.Length, received.RemoteEndPoint).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
                    {
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException exception)
            {
                AppLog.Write("lan", "UDP-discovery: " + exception.Message);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private sealed record PullTarget(string Id, string Name, string Platform, string Address, int Port);

    private static int _pulling;

    private static async Task PullPeersAsync(CancellationToken token)
    {
        // Один опрос за раз: плановый цикл и внеочередной опрос нового соседа не должны
        // выполняться одновременно и дублировать обработку списков.
        if (Interlocked.CompareExchange(ref _pulling, 1, 0) != 0)
        {
            return;
        }

        try
        {
            await PullPeersCoreAsync(token).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _pulling, 0);
        }
    }

    private static async Task PullPeersCoreAsync(CancellationToken token)
    {
        var now = DateTime.UtcNow;
        var targets = new List<PullTarget>();
        lock (Gate)
        {
            foreach (var peer in Peers.Values)
            {
                if (peer.LastSeenUtc < now - _peerFresh ||
                    peer.HttpPort <= 0 || peer.Address.Length == 0)
                {
                    continue;
                }

                // Списки соседей забираем не чаще интервала (телефон/ПК — 30 минут,
                // ТВ — час); сразу — только первый опрос (LastPullUtc ещё не ставился),
                // чтобы новый сосед подхватился при старте/подключении сети.
                var due = peer.LastPullUtc == DateTime.MinValue ||
                          now - peer.LastPullUtc >= _peerPullInterval;
                if (!due)
                {
                    continue;
                }

                // Сосед объявил в hello тот же отпечаток состава, что мы уже получили:
                // HTTP-запрос не нужен, только сдвигаем время следующей проверки.
                var unchanged = !peer.NeedsPull &&
                                peer.AdvertisedFingerprint.Length > 0 &&
                                string.Equals(peer.AdvertisedFingerprint, peer.LastHash,
                                    StringComparison.OrdinalIgnoreCase);
                peer.NeedsPull = false;
                peer.LastPullUtc = now;
                if (unchanged)
                {
                    continue;
                }

                targets.Add(new PullTarget(peer.Id, peer.Name, peer.Platform, peer.Address, peer.HttpPort));
            }
        }

        if (targets.Count == 0)
        {
            return;
        }

        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(2),
            PooledConnectionLifetime = TimeSpan.FromSeconds(20),
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6) };
        foreach (var target in targets)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            try
            {
                var url = $"http://{target.Address}:{target.Port}/api/lan/nodes";
                var bytes = await client.GetByteArrayAsync(url, token).ConfigureAwait(false);
                if (bytes.Length > MaxResponseBytes)
                {
                    continue;
                }

                var packet = JsonSerializer.Deserialize<LanPacket>(bytes, Json);
                if (packet is null ||
                    !string.Equals(packet.Magic, Magic, StringComparison.Ordinal) ||
                    packet.Version != ProtocolVersion ||
                    !string.Equals(packet.Id, target.Id, StringComparison.OrdinalIgnoreCase) ||
                    packet.Nodes is null)
                {
                    continue;
                }

                var nodes = packet.Nodes
                    .Where(node => node is not null && !string.IsNullOrWhiteSpace(node.RawLink))
                    .Take(MaxSharedNodes)
                    .ToList();
                // Сравниваем именно состав (RawLink), а не сырые байты ответа: в ответе
                // есть GeneratedAtUtc, из-за которого SHA-256 менялся при каждом запросе,
                // и одни и те же серверы применялись повторно.
                var fingerprint = ComputeFingerprint(nodes);
                var changed = false;
                lock (Gate)
                {
                    if (Peers.TryGetValue(target.Id, out var peer))
                    {
                        if (!string.Equals(peer.LastHash, fingerprint, StringComparison.OrdinalIgnoreCase))
                        {
                            peer.LastHash = fingerprint;
                            changed = true;
                        }

                        peer.NodeCount = nodes.Count;
                        peer.LastSeenUtc = DateTime.UtcNow;
                    }
                }

                if (changed && nodes.Count > 0)
                {
                    try
                    {
                        _options?.OnNodesReceived?.Invoke(new LanPeerImport
                        {
                            PeerId = target.Id,
                            PeerName = target.Name,
                            Platform = target.Platform,
                            Address = target.Address,
                            Nodes = nodes,
                        });
                        AppLog.Write("lan",
                            $"Получено серверов от «{target.Name}» ({target.Address}): {nodes.Count}");
                    }
                    catch (Exception exception)
                    {
                        AppLog.Write("lan", "Ошибка обработки серверов от соседа", exception);
                    }
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
                                                  or OperationCanceledException or JsonException
                                                  or IOException or SocketException or ObjectDisposedException)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                AppLog.Write("lan", $"Не удалось получить серверы у «{target.Name}» ({target.Address}): {exception.Message}");
            }
        }
    }

    private static async Task HttpServerLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var listener = _http;
            if (listener is null)
            {
                return;
            }

            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                continue;
            }

            _ = Task.Run(() => HandleHttpClientAsync(client, token));
        }
    }

    private static async Task HandleHttpClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            try
            {
                if (client.Client.RemoteEndPoint is not IPEndPoint remote || !IsLanAddress(remote.Address))
                {
                    return;
                }

                client.ReceiveTimeout = 3000;
                client.SendTimeout = 5000;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var ct = timeout.Token;
                await using var stream = client.GetStream();
                var buffer = new byte[4096];
                var length = 0;
                while (length < buffer.Length)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(length, buffer.Length - length), ct)
                        .ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    length += read;
                    if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) >= 0)
                    {
                        break;
                    }
                }

                if (length == 0)
                {
                    return;
                }

                var header = Encoding.ASCII.GetString(buffer, 0, length);
                var firstLine = header.Split('\n', 2)[0].Trim();
                var parts = firstLine.Split(' ');
                if (parts.Length < 2 || !string.Equals(parts[0], "GET", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteHttpAsync(stream, 405, "Method Not Allowed", "{}", ct).ConfigureAwait(false);
                    return;
                }

                var path = parts[1].Split('?', 2)[0].TrimEnd('/').ToLowerInvariant();
                if (path is "/api/lan/hello" or "/api/lan/info")
                {
                    var hello = JsonSerializer.SerializeToUtf8Bytes(BuildHello(GetSharedSnapshot()), Json);
                    await WriteHttpAsync(stream, 200, "OK", Encoding.UTF8.GetString(hello), ct).ConfigureAwait(false);
                    return;
                }

                if (path != "/api/lan/nodes")
                {
                    await WriteHttpAsync(stream, 404, "Not Found", "{}", ct).ConfigureAwait(false);
                    return;
                }

                var nodes = GetSharedSnapshot();
                var packet = new LanPacket
                {
                    Kind = "nodes",
                    Id = _deviceId,
                    Name = _deviceName,
                    Platform = _platform,
                    HttpPort = HttpPort,
                    NodeCount = nodes.Count,
                    Fingerprint = ComputeFingerprint(nodes),
                    GeneratedAtUtc = DateTime.UtcNow,
                    Nodes = nodes,
                };
                var json = JsonSerializer.Serialize(packet, Json);
                await WriteHttpAsync(stream, 200, "OK", json, ct).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or SocketException
                                                  or OperationCanceledException or ObjectDisposedException)
            {
            }
        }
    }

    private static async Task WriteHttpAsync(Stream stream, int status, string reason, string body,
        CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {status} {reason}\r\n" +
                   "Content-Type: application/json; charset=utf-8\r\n" +
                   $"Content-Length: {bytes.Length}\r\n" +
                   "Connection: close\r\n" +
                   "Cache-Control: no-store\r\n\r\n";
        var headBytes = Encoding.ASCII.GetBytes(head);
        await stream.WriteAsync(headBytes, token).ConfigureAwait(false);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }
}
