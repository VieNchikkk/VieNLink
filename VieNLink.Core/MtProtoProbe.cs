using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace VieNLink;

/// <summary>Тип секрета MTProto-прокси: он же определяет протокол на проводе.</summary>
internal enum MtProtoSecretKind
{
    /// <summary><c>ee</c> + ключ + домен: поддельный TLS (FakeTLS) и padded intermediate.</summary>
    FakeTls,

    /// <summary><c>dd</c> + ключ: старый «защищённый» режим без TLS.</summary>
    PaddedIntermediate,

    /// <summary>16 байт без префикса: старый abridged.</summary>
    Abridged,
}

/// <summary>
/// Разобранный секрет: ключ, домен для FakeTLS и режим. Секреты приходят в hex,
/// base64 и base64url, с префиксом <c>ee</c>/<c>dd</c> и без него.
/// </summary>
internal sealed class MtProtoSecret
{
    private const int KeyLength = 16;

    public required byte[] Key { get; init; }
    public required MtProtoSecretKind Kind { get; init; }
    public string Host { get; init; } = string.Empty;
    public string Raw { get; init; } = string.Empty;

    public static MtProtoSecret? TryParse(string? text)
    {
        var raw = (text ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            return null;
        }

        var bytes = TryHex(raw) ?? TryBase64(raw);
        if (bytes is null || bytes.Length < KeyLength)
        {
            return null;
        }

        // Префикс — это первый байт секрета, а не буквы: «ee»/«dd» в hex-записи
        // разбираются в тот же байт 0xee/0xdd, что и base64url-вариант.
        if (bytes[0] == 0xee && bytes.Length >= KeyLength + 1)
        {
            var host = Encoding.ASCII.GetString(bytes, KeyLength + 1, bytes.Length - KeyLength - 1)
                .TrimEnd('\0')
                .Trim();
            if (!IsValidHost(host))
            {
                return null;
            }

            return new MtProtoSecret
            {
                Key = bytes[1..(1 + KeyLength)],
                Kind = MtProtoSecretKind.FakeTls,
                Host = host,
                Raw = raw,
            };
        }

        if (bytes[0] == 0xdd && bytes.Length >= KeyLength + 1)
        {
            return new MtProtoSecret
            {
                Key = bytes[1..(1 + KeyLength)],
                Kind = MtProtoSecretKind.PaddedIntermediate,
                Raw = raw,
            };
        }

        return new MtProtoSecret
        {
            Key = bytes[..KeyLength],
            Kind = MtProtoSecretKind.Abridged,
            Raw = raw,
        };
    }

    /// <summary>Домен фронтинга обязан быть настоящим: иначе Telegram такой прокси не примет.</summary>
    public static bool IsValidHost(string host)
    {
        if (host.Length is 0 or > 253 || host.Contains(':'))
        {
            return false;
        }

        var labels = host.Split('.');
        if (labels.Length < 2)
        {
            return false;
        }

        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63)
            {
                return false;
            }

            if (label[0] == '-' || label[^1] == '-')
            {
                return false;
            }

            foreach (var ch in label)
            {
                if (!char.IsAsciiLetterOrDigit(ch) && ch != '-')
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static byte[]? TryHex(string text)
    {
        if (text.Length < 2 || text.Length % 2 != 0)
        {
            return null;
        }

        foreach (var ch in text)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return null;
            }
        }

        try
        {
            return Convert.FromHexString(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static byte[]? TryBase64(string text)
    {
        var normalized = text.Replace('-', '+').Replace('_', '/').TrimEnd('=');
        normalized += (normalized.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            _ => string.Empty,
        };

        try
        {
            return Convert.FromBase64String(normalized);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>
/// Результат проверки MTProto-прокси. «Пинг» — время подключения к самому прокси
/// (как в Telegram), а рукопожатие отдельно подтверждает, что прокси действительно работает.
/// </summary>
internal sealed class MtProtoProbeResult
{
    /// <summary>Время TCP-подключения к прокси, мс; null — прокси не работает.</summary>
    public int? DelayMs { get; init; }

    /// <summary>Сколько заняло полное рукопожатие с Telegram (для журнала и диагностики).</summary>
    public int HandshakeMs { get; init; }

    /// <summary>TCP-соединение установилось: прокси мог просто не успеть ответить.</summary>
    public bool TcpConnected { get; init; }

    public string? Error { get; init; }

    public bool Alive => DelayMs is not null;
}

/// <summary>
/// Настоящая проверка MTProto-прокси: FakeTLS-рукопожатие, obfuscated2 и запрос
/// <c>req_pq_multi</c> к Telegram. Прокси считается рабочим только если Telegram ответил
/// <c>resPQ</c>. Простой TCP-коннект ничего не доказывает: открытый порт с давно мёртвым
/// или чужим прокси тоже «отвечает», из-за чего Telegram потом отказывается его добавлять.
/// </summary>
internal static class MtProtoProbe
{
    public const int DefaultTimeoutMs = 12000;

    /// <summary>Проверяет прокси и возвращает пинг подключения (как в Telegram) и итог рукопожатия.</summary>
    public static async Task<MtProtoProbeResult> CheckAsync(
        string server,
        int port,
        string secretText,
        int timeoutMs,
        CancellationToken cancellationToken,
        Action<string>? trace = null)
    {
        var secret = MtProtoSecret.TryParse(secretText);
        if (secret is null || port is <= 0 or > 65535 || string.IsNullOrWhiteSpace(server))
        {
            trace?.Invoke("секрет не разбирается или адрес некорректен");
            return new MtProtoProbeResult { Error = "секрет не разбирается" };
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Math.Max(1000, timeoutMs));
        var token = timeout.Token;
        var connectWatch = new Stopwatch();
        var tcpConnected = false;
        try
        {
            // DNS — отдельно: Telegram показывает пинг уже подключённого прокси,
            // и медленное разрешение имени не должно раздувать задержку.
            var host = server.Trim();
            var dnsWatch = Stopwatch.StartNew();
            var address = await ResolveAsync(host, token).ConfigureAwait(false);
            if (address is null)
            {
                trace?.Invoke($"DNS: адрес {host} не найден за {dnsWatch.ElapsedMilliseconds} мс");
                return new MtProtoProbeResult { Error = "DNS: адрес не найден" };
            }

            if (!IPAddress.TryParse(host, out _))
            {
                trace?.Invoke($"DNS: {host} → {address} за {dnsWatch.ElapsedMilliseconds} мс");
            }

            connectWatch.Start();
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(address, port, token).ConfigureAwait(false);
            tcpConnected = true;
            var connectMs = (int)connectWatch.ElapsedMilliseconds;
            trace?.Invoke($"TCP подключён за {connectMs} мс (это и есть пинг, как в Telegram)");

            var handshakeWatch = Stopwatch.StartNew();
            await using var stream = client.GetStream();
            var wire = new MtProtoWire(stream, secret, token, trace);
            var alive = await wire.CheckAsync().ConfigureAwait(false);
            var handshakeMs = (int)handshakeWatch.ElapsedMilliseconds;
            if (!alive)
            {
                return new MtProtoProbeResult
                {
                    TcpConnected = true,
                    HandshakeMs = handshakeMs,
                    Error = "Telegram не ответил resPQ",
                };
            }

            return new MtProtoProbeResult
            {
                DelayMs = connectMs,
                TcpConnected = true,
                HandshakeMs = handshakeMs,
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Отмена проверки вызывающим (кнопка «Остановить», уход с экрана) — не провал
            // прокси: пробрасываем её, чтобы вызывающий не пометил прокси мёртвым.
            throw;
        }
        catch (Exception exception) when (
            exception is SocketException or IOException or EndOfStreamException or
                OperationCanceledException or CryptographicException or ObjectDisposedException)
        {
            trace?.Invoke("ошибка: " + exception.GetType().Name + ": " + exception.Message);
            return new MtProtoProbeResult
            {
                TcpConnected = tcpConnected,
                HandshakeMs = (int)connectWatch.ElapsedMilliseconds,
                Error = exception.GetType().Name + ": " + exception.Message,
            };
        }
    }

    /// <summary>
    /// Пинг «как в Telegram»: только TCP-подключение к прокси, без DNS и без рукопожатия.
    /// Три попытки и минимум: одна медленная попытка не должна показывать ложные 1000+ мс.
    /// </summary>
    public static async Task<int?> MeasurePingAsync(
        string server,
        int port,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        int? best = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var ping = await MeasurePingOnceAsync(
                    server, port, Math.Min(timeoutMs, 2000), cancellationToken)
                .ConfigureAwait(false);
            if (ping is null)
            {
                continue;
            }

            if (best is null || ping.Value < best.Value)
            {
                best = ping;
            }
        }

        return best;
    }

    private static async Task<int?> MeasurePingOnceAsync(
        string server,
        int port,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Math.Max(500, timeoutMs));
        var token = timeout.Token;
        try
        {
            var address = await ResolveAsync(server.Trim(), token).ConfigureAwait(false);
            if (address is null)
            {
                return null;
            }

            var watch = Stopwatch.StartNew();
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(address, port, token).ConfigureAwait(false);
            return (int)watch.ElapsedMilliseconds;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Отмена вызывающим — не «нет пинга»: пробрасываем, чтобы тест не засчитал провал.
            throw;
        }
        catch (Exception exception) when (
            exception is SocketException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>Разрешает имя один раз; для IP-адресов DNS не нужен.</summary>
    private static async Task<IPAddress?> ResolveAsync(string host, CancellationToken token)
    {
        if (IPAddress.TryParse(host, out var parsed))
        {
            return parsed;
        }

        var addresses = await Dns.GetHostAddressesAsync(host, token).ConfigureAwait(false);
        return addresses.FirstOrDefault(item => item.AddressFamily == AddressFamily.InterNetwork)
               ?? addresses.FirstOrDefault();
    }

    /// <summary>Поток MTProto-прокси: TLS-обёртка FakeTLS, obfuscated2 и проверка ответа.</summary>
    private sealed class MtProtoWire
    {
        private const int ObfuscatedHeaderLength = 64;
        private const int ObfuscatedKeyOffset = 8;
        private const int ObfuscatedKeyLength = 32;
        private const int ObfuscatedIvOffset = ObfuscatedKeyOffset + ObfuscatedKeyLength;
        private const int ObfuscatedIvLength = 16;
        private const int ObfuscatedTagOffset = ObfuscatedIvOffset + ObfuscatedIvLength;

        /// <summary>Проверяем как Telegram: полный DH-хендшейк и зашифрованный ping в DC 2.</summary>
        private const int CheckDatacenterId = 2;

        private static readonly byte[] CcsRecord = { 0x14, 0x03, 0x03, 0x00, 0x01, 0x01 };

        // Публичные ключи серверов Telegram (из tgnet Handshake.cpp): production и test.
        private static readonly (ulong Fingerprint, byte[] Modulus)[] RsaKeys =
        {
            (0xd09d1d85de64fd85UL, Convert.FromHexString(
                "e8bb3305c0b52c6cf2afdf7637313489e63e05268e5badb601af417786472e5f" +
                "93b85438968e20e6729a301c0afc121bf7151f834436f7fda680847a66bf64ac" +
                "cec78ee21c0b316f0edafe2f41908da7bd1f4a5107638eeb67040ace472a14f9" +
                "0d9f7c2b7def99688ba3073adb5750bb02964902a359fe745d8170e36876d4fd" +
                "8a5d41b2a76cbff9a13267eb9580b2d06d10357448d20d9da2191cb5d8c93982" +
                "961cdfdeda629e37f1fb09a0722027696032fe61ed663db7a37f6f263d370f69" +
                "db53a0dc0a1748bdaaff6209d5645485e6e001d1953255757e4b8e42813347b1" +
                "1da6ab500fd0ace7e6dfa3736199ccaf9397ed0745a427dcfa6cd67bcb1acff3")),
            (0xb25898df208d2603UL, Convert.FromHexString(
                "c8c11d635691fac091dd9489aedced2932aa8a0bcefef05fa800892d9b52ed03" +
                "200865c9e97211cb2ee6c7ae96d3fb0e15aeffd66019b44a08a240cfdd2868a8" +
                "5e1f54d6fa5deaa041f6941ddf302690d61dc476385c2fa655142353cb4e4b59" +
                "f6e5b6584db76fe8b1370263246c010c93d011014113ebdf987d093f9d37c2be" +
                "48352d69a1683f8f6e6c2167983c761e3ab169fde5daaa12123fa1beab621e4d" +
                "a5935e9c198f82f35eae583a99386d8110ea6bd1abb0f568759f62694419ea5f" +
                "69847c43462abef858b4cb5edc84e7b9226cd7bd7e183aa974a712c079dde85b" +
                "9dc063b8a5c08e8f859c0ee5dcd824c7807f20153361a7f63cfd2a433a1be7f5")),
        };

        private readonly Stream _stream;
        private readonly MtProtoSecret _secret;
        private readonly CancellationToken _token;
        private readonly Action<string>? _trace;
        private AesCtr? _encrypt;
        private AesCtr? _decrypt;
        private bool _firstRecord = true;
        private readonly bool _tls;
        private readonly List<byte> _readBuffer = new(512);

        public MtProtoWire(Stream stream, MtProtoSecret secret, CancellationToken token, Action<string>? trace)
        {
            _stream = stream;
            _secret = secret;
            _token = token;
            _trace = trace;
            _tls = secret.Kind == MtProtoSecretKind.FakeTls;
        }

        /// <summary>
        /// Проверка «как в Telegram»: сначала FakeTLS/obfuscated2, затем полный DH-хендшейк
        /// до постоянного auth key и зашифрованный ping. Одного resPQ недостаточно: прокси,
        /// который отвечает только на req_pq_multi, в Telegram всё равно не работает.
        /// </summary>
        public async Task<bool> CheckAsync()
        {
            if (_tls)
            {
                await FakeTlsHandshakeAsync().ConfigureAwait(false);
            }

            await SendObfuscatedHeaderAsync().ConfigureAwait(false);

            var nonce = new byte[16];
            RandomNumberGenerator.Fill(nonce);
            await SendUnencryptedAsync(MtProtoTl.BuildReqPqMulti(nonce)).ConfigureAwait(false);
            var resPq = await ReadExpectedUnencryptedAsync(MtProtoTl.ResPq).ConfigureAwait(false);
            if (resPq is null)
            {
                _trace?.Invoke("нет ответа resPQ");
                return false;
            }

            byte[] serverNonce;
            byte[] pq;
            ulong fingerprint = 0;
            byte[]? rsaModulus = null;
            try
            {
                var reader = new MtProtoTl.Cursor(resPq);
                reader.U32();
                if (!CryptographicOperations.FixedTimeEquals(reader.Bytes(16), nonce))
                {
                    _trace?.Invoke("resPQ: чужой nonce");
                    return false;
                }

                serverNonce = reader.Bytes(16);
                pq = reader.ByteArray();
                if (pq.Length != 8 || reader.U32() != 0x1cb5c415)
                {
                    _trace?.Invoke("resPQ: некорректный pq");
                    return false;
                }

                var count = reader.U32();
                for (var index = 0; index < count; index++)
                {
                    var fp = unchecked((ulong)reader.I64());
                    foreach (var key in RsaKeys)
                    {
                        if (key.Fingerprint == fp)
                        {
                            fingerprint = fp;
                            rsaModulus = key.Modulus;
                        }
                    }
                }
            }
            catch (InvalidDataException)
            {
                _trace?.Invoke("resPQ не разобрался");
                return false;
            }

            if (rsaModulus is null)
            {
                _trace?.Invoke("resPQ: нет подходящего ключа Telegram");
                return false;
            }

            var factors = MtProtoTl.Factorize(BinaryPrimitives.ReadUInt64BigEndian(pq));
            if (factors is null)
            {
                _trace?.Invoke("resPQ: pq не разложился");
                return false;
            }

            var (pValue, qValue) = factors.Value;
            var pBytes = new[]
            {
                (byte)(pValue >> 24), (byte)(pValue >> 16), (byte)(pValue >> 8), (byte)pValue,
            };
            var qBytes = new[]
            {
                (byte)(qValue >> 24), (byte)(qValue >> 16), (byte)(qValue >> 8), (byte)qValue,
            };
            var newNonce = new byte[32];
            RandomNumberGenerator.Fill(newNonce);
            var innerData = MtProtoTl.BuildPQInnerData(
                pq, pBytes, qBytes, nonce, serverNonce, newNonce, CheckDatacenterId);
            var encryptedData = MtProtoTl.RsaEncrypt(innerData, rsaModulus);
            await SendUnencryptedAsync(MtProtoTl.BuildReqDhParams(
                    nonce, serverNonce, pBytes, qBytes, fingerprint, encryptedData))
                .ConfigureAwait(false);

            var dhOk = await ReadExpectedUnencryptedAsync(MtProtoTl.ServerDhParamsOk).ConfigureAwait(false);
            if (dhOk is null)
            {
                _trace?.Invoke("нет server_DH_params_ok");
                return false;
            }

            byte[] encryptedAnswer;
            byte[] dhNonce;
            byte[] dhServerNonce;
            try
            {
                var reader = new MtProtoTl.Cursor(dhOk);
                reader.U32();
                dhNonce = reader.Bytes(16);
                dhServerNonce = reader.Bytes(16);
                encryptedAnswer = reader.ByteArray();
            }
            catch (InvalidDataException)
            {
                _trace?.Invoke("server_DH_params_ok не разобрался");
                return false;
            }

            if (!CryptographicOperations.FixedTimeEquals(dhNonce, nonce) ||
                !CryptographicOperations.FixedTimeEquals(dhServerNonce, serverNonce) ||
                encryptedAnswer.Length < 20 || encryptedAnswer.Length % 16 != 0)
            {
                _trace?.Invoke("server_DH_params_ok: неверные nonce/длина");
                return false;
            }

            var aesKeyIv = MtProtoTl.DeriveDhAesKeyIv(newNonce, serverNonce);
            var decryptedAnswer = (byte[])encryptedAnswer.Clone();
            MtProtoTl.AesIgeTransform(decryptedAnswer, 0, decryptedAnswer.Length,
                aesKeyIv.Key, aesKeyIv.Iv, encrypt: false);

            byte[]? dhInner = null;
            for (var padding = 0; padding < 16 && decryptedAnswer.Length - 20 - padding > 0; padding++)
            {
                var plainLen = decryptedAnswer.Length - padding;
                var hash = SHA1.HashData(decryptedAnswer.AsSpan(20, plainLen - 20));
                if (CryptographicOperations.FixedTimeEquals(hash, decryptedAnswer.AsSpan(0, 20)))
                {
                    dhInner = decryptedAnswer.AsSpan(20, plainLen - 20).ToArray();
                    break;
                }
            }

            if (dhInner is null)
            {
                _trace?.Invoke("server_DH_inner_data: SHA1 не сошёлся");
                return false;
            }

            uint dhG;
            byte[] dhPrime;
            byte[] gA;
            uint serverTime;
            try
            {
                var reader = new MtProtoTl.Cursor(dhInner);
                if (reader.U32() != MtProtoTl.ServerDhInnerData)
                {
                    _trace?.Invoke("server_DH_inner_data: неизвестный конструктор");
                    return false;
                }

                if (!CryptographicOperations.FixedTimeEquals(reader.Bytes(16), nonce) ||
                    !CryptographicOperations.FixedTimeEquals(reader.Bytes(16), serverNonce))
                {
                    _trace?.Invoke("server_DH_inner_data: чужие nonce");
                    return false;
                }

                dhG = reader.U32();
                dhPrime = reader.ByteArray();
                gA = reader.ByteArray();
                serverTime = reader.U32();
            }
            catch (InvalidDataException)
            {
                _trace?.Invoke("server_DH_inner_data не разобрался");
                return false;
            }

            _ = serverTime;
            if (dhG is < 2 or > 7 || dhPrime.Length != 256 || gA.Length is 0 or > 256)
            {
                _trace?.Invoke("server_DH_inner_data: плохие параметры DH");
                return false;
            }

            var prime = new BigInteger(dhPrime, isUnsigned: true, isBigEndian: true);
            var gABig = new BigInteger(gA, isUnsigned: true, isBigEndian: true);
            if (prime.GetBitLength() != 2048 || gABig <= 1 || gABig >= prime - 1)
            {
                _trace?.Invoke("DH: плохой простой или g_a");
                return false;
            }

            var bBytes = new byte[256];
            BigInteger exponent;
            do
            {
                RandomNumberGenerator.Fill(bBytes);
                exponent = new BigInteger(bBytes, isUnsigned: true, isBigEndian: true);
            }
            while (exponent <= 1 || exponent >= prime - 1);

            var gBBig = BigInteger.ModPow(dhG, exponent, prime);
            var authKeyBig = BigInteger.ModPow(gABig, exponent, prime);
            var gBBytes = MtProtoTl.ToBigEndian(gBBig, 256);
            var authKey = MtProtoTl.ToBigEndian(authKeyBig, 256);
            var authKeyHash = SHA1.HashData(authKey);
            var authKeyId = authKeyHash.AsSpan(12, 8).ToArray();

            var clientInner = MtProtoTl.BuildClientDhInner(nonce, serverNonce, gBBytes);
            var clientHash = SHA1.HashData(clientInner);
            var clientPadding = (clientInner.Length + 20) % 16;
            if (clientPadding != 0)
            {
                clientPadding = 16 - clientPadding;
            }

            var encryptedClient = new byte[20 + clientInner.Length + clientPadding];
            clientHash.CopyTo(encryptedClient, 0);
            clientInner.CopyTo(encryptedClient, 20);
            if (clientPadding > 0)
            {
                RandomNumberGenerator.Fill(encryptedClient.AsSpan(20 + clientInner.Length, clientPadding));
            }

            MtProtoTl.AesIgeTransform(encryptedClient, 0, encryptedClient.Length,
                aesKeyIv.Key, aesKeyIv.Iv, encrypt: true);
            await SendUnencryptedAsync(MtProtoTl.BuildSetClientDhParams(
                    nonce, serverNonce, encryptedClient))
                .ConfigureAwait(false);

            var dhAnswer = await ReadExpectedUnencryptedAsync(MtProtoTl.DhGenOk).ConfigureAwait(false);
            if (dhAnswer is null)
            {
                _trace?.Invoke("нет dh_gen_ok");
                return false;
            }

            try
            {
                var reader = new MtProtoTl.Cursor(dhAnswer);
                reader.U32();
                if (!CryptographicOperations.FixedTimeEquals(reader.Bytes(16), nonce) ||
                    !CryptographicOperations.FixedTimeEquals(reader.Bytes(16), serverNonce))
                {
                    _trace?.Invoke("dh_gen_ok: чужие nonce");
                    return false;
                }

                var hash1 = reader.Bytes(16);
                var aux = new byte[41];
                newNonce.CopyTo(aux, 0);
                aux[32] = 1;
                authKeyHash.AsSpan(0, 8).CopyTo(aux.AsSpan(33));
                var expectedDigest = SHA1.HashData(aux);
                if (!CryptographicOperations.FixedTimeEquals(hash1, expectedDigest.AsSpan(4, 16)))
                {
                    _trace?.Invoke("dh_gen_ok: new_nonce_hash1 не сошёлся");
                    return false;
                }
            }
            catch (InvalidDataException)
            {
                _trace?.Invoke("dh_gen_ok не разобрался");
                return false;
            }

            // Хендшейк завершён: отправляем зашифрованный ping, как это делает Telegram
            // при проверке прокси (ConnectionTypeProxy, seqno 0).
            var serverSalt = new byte[8];
            for (var index = 0; index < 8; index++)
            {
                serverSalt[index] = (byte)(newNonce[index] ^ serverNonce[index]);
            }

            var sessionId = new byte[8];
            RandomNumberGenerator.Fill(sessionId);
            var pingId = (long)RandomNumberGenerator.GetInt32(2_000_000, int.MaxValue);
            var pingPayload = MtProtoTl.BuildEncryptedPayload(
                authKey, authKeyId, serverSalt, sessionId, MtProtoTl.BuildPing(pingId));
            await SendFrameAsync(pingPayload).ConfigureAwait(false);
            _trace?.Invoke("зашифрованный ping отправлен");

            for (var attempt = 0; attempt < 6; attempt++)
            {
                var body = await ReadMessageBodyAsync(authKey, authKeyId).ConfigureAwait(false);
                if (body is null)
                {
                    _trace?.Invoke("ответ на ping не расшифровался");
                    return false;
                }

                if (MtProtoTl.ContainsPong(body, pingId))
                {
                    _trace?.Invoke("ответ Telegram: pong получен");
                    return true;
                }

                var ctor = body.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(body) : 0;
                _trace?.Invoke($"ожидание pong: конструктор 0x{ctor:x8}");
            }

            _trace?.Invoke("pong не получен");
            return false;
        }

        /// <summary>FakeTLS: Chrome-подобный ClientHello с меткой времени и проверка ответа сервера.</summary>
        private async Task FakeTlsHandshakeAsync()
        {
            var hello = BuildClientHello(_secret, out var clientRandom);
            _trace?.Invoke($"ClientHello: {hello.Length} байт, домен {_secret.Host}");
            await _stream.WriteAsync(hello, _token).ConfigureAwait(false);

            var response = new List<byte>(4096);
            var header = new byte[5];
            await ReadExactAsync(header).ConfigureAwait(false);
            if (header[0] != 0x16)
            {
                _trace?.Invoke("ответ сервера: " + Convert.ToHexString(header));
                throw new IOException("FakeTLS: сервер не прислал ServerHello");
            }

            response.AddRange(header);
            response.AddRange(await ReadRecordPayloadAsync(header).ConfigureAwait(false));

            var ccs = new byte[CcsRecord.Length];
            await ReadExactAsync(ccs).ConfigureAwait(false);
            if (!ccs.AsSpan().SequenceEqual(CcsRecord))
            {
                throw new IOException("FakeTLS: сервер нарушил порядок рукопожатия");
            }

            response.AddRange(ccs);

            var applicationHeader = new byte[5];
            await ReadExactAsync(applicationHeader).ConfigureAwait(false);
            if (applicationHeader[0] != 0x17)
            {
                throw new IOException("FakeTLS: нет подтверждения рукопожатия");
            }

            response.AddRange(applicationHeader);
            response.AddRange(await ReadRecordPayloadAsync(applicationHeader).ConfigureAwait(false));

            // Сервер кладёт в random HMAC нашего ClientHello: так секрет проверяется
            // до единого байта MTProto. Неверный ключ — сразу отказ.
            var packet = response.ToArray();
            var serverRandom = packet.AsSpan(11, 32).ToArray();
            packet.AsSpan(11, 32).Clear();

            var signed = new byte[clientRandom.Length + packet.Length];
            clientRandom.CopyTo(signed, 0);
            packet.CopyTo(signed, clientRandom.Length);
            var computed = HMACSHA256.HashData(_secret.Key, signed);
            if (!CryptographicOperations.FixedTimeEquals(computed, serverRandom))
            {
                throw new CryptographicException("FakeTLS: сервер не подтвердил секрет");
            }

            _trace?.Invoke($"FakeTLS: сервер подтвердил секрет (домен {_secret.Host})");
        }

        /// <summary>Obfuscated2: 64-байтный заголовок, ключ которого смешан с секретом прокси.</summary>
        private async Task SendObfuscatedHeaderAsync()
        {
            var header = new byte[ObfuscatedHeaderLength];
            while (true)
            {
                RandomNumberGenerator.Fill(header);
                if (header[0] == 0xef)
                {
                    continue;
                }

                var first = BinaryPrimitives.ReadUInt32LittleEndian(header);
                if (first is 0x44414548 or 0x54534f50 or 0x20544547 or 0x4954504f or
                    0xdddddddd or 0xeeeeeeee or 0x02010316)
                {
                    continue;
                }

                if ((header[4] | header[5] | header[6] | header[7]) == 0)
                {
                    continue;
                }

                break;
            }

            if (_secret.Kind == MtProtoSecretKind.Abridged)
            {
                header[ObfuscatedTagOffset] = 0xef;
                header[ObfuscatedTagOffset + 1] = 0xef;
                header[ObfuscatedTagOffset + 2] = 0xef;
                header[ObfuscatedTagOffset + 3] = 0xef;
            }
            else
            {
                header[ObfuscatedTagOffset] = 0xdd;
                header[ObfuscatedTagOffset + 1] = 0xdd;
                header[ObfuscatedTagOffset + 2] = 0xdd;
                header[ObfuscatedTagOffset + 3] = 0xdd;
            }

            BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(ObfuscatedTagOffset + 4), (short)CheckDatacenterId);

            var plainHeader = (byte[])header.Clone();
            var reversed = new byte[48];
            for (var i = 0; i < reversed.Length; i++)
            {
                reversed[i] = plainHeader[55 - i];
            }

            _encrypt = new AesCtr(
                MixKey(plainHeader, ObfuscatedKeyOffset, ObfuscatedKeyLength),
                plainHeader.AsSpan(ObfuscatedIvOffset, ObfuscatedIvLength));
            _decrypt = new AesCtr(MixKey(reversed, 0, 32), reversed.AsSpan(32, 16));

            // Весь заголовок проходит через шифр, но наружу уходят только последние 8 байт:
            // так поток шифра продолжается с позиции 64, как у клиента Telegram.
            var processed = (byte[])header.Clone();
            _encrypt.Transform(processed);
            Array.Copy(processed, ObfuscatedTagOffset, header, ObfuscatedTagOffset, 8);

            await WriteRecordAsync(header).ConfigureAwait(false);
            _trace?.Invoke("obfuscated2: заголовок отправлен");
        }

        private byte[] MixKey(byte[] source, int offset, int length)
        {
            var buffer = new byte[length + _secret.Key.Length];
            Array.Copy(source, offset, buffer, 0, length);
            _secret.Key.CopyTo(buffer, length);
            return SHA256.HashData(buffer);
        }

        private Task SendUnencryptedAsync(byte[] body) =>
            SendFrameAsync(MtProtoTl.BuildUnencryptedPayload(body));

        /// <summary>Рамка транспорта: длина (LE) + сообщение + случайное заполнение, всё зашифровано.</summary>
        private async Task SendFrameAsync(byte[] payload)
        {
            var encrypt = _encrypt ?? throw new InvalidOperationException("нет потока шифрования");
            var padding = _secret.Kind == MtProtoSecretKind.Abridged
                ? 0
                : RandomNumberGenerator.GetInt32(0, 16);
            var frame = new byte[4 + payload.Length + padding];
            BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)(payload.Length + padding));
            payload.CopyTo(frame.AsSpan(4));
            if (padding > 0)
            {
                RandomNumberGenerator.Fill(frame.AsSpan(4 + payload.Length));
            }

            encrypt.Transform(frame);
            await WriteRecordAsync(frame).ConfigureAwait(false);
        }

        /// <summary>Читает следующее транспортное сообщение (без obfuscated2-расшифровки).</summary>
        private async Task<byte[]?> ReadFrameAsync()
        {
            while (true)
            {
                _token.ThrowIfCancellationRequested();
                var frame = TryTakeFrame(_readBuffer, out var consumed);
                if (frame is not null)
                {
                    if (consumed > 0)
                    {
                        _readBuffer.RemoveRange(0, consumed);
                    }

                    if (frame.Length == 0)
                    {
                        continue;
                    }

                    return frame;
                }

                byte[] chunk;
                if (_tls)
                {
                    var header = new byte[5];
                    await ReadExactAsync(header).ConfigureAwait(false);
                    if (header[0] != 0x17)
                    {
                        await ReadRecordPayloadAsync(header).ConfigureAwait(false);
                        continue;
                    }

                    chunk = await ReadRecordPayloadAsync(header).ConfigureAwait(false);
                }
                else
                {
                    chunk = new byte[8192];
                    var read = await _stream.ReadAsync(chunk, _token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        return null;
                    }

                    if (read < chunk.Length)
                    {
                        Array.Resize(ref chunk, read);
                    }
                }

                if (_decrypt is null)
                {
                    return null;
                }

                _decrypt.Transform(chunk.AsSpan());
                _readBuffer.AddRange(chunk);
                if (_readBuffer.Count > 512 * 1024)
                {
                    return null;
                }
            }
        }

        /// <summary>Читает нешифрованное сообщение MTProto и возвращает его TL-тело.</summary>
        private async Task<byte[]?> ReadMessageBodyAsync(byte[]? authKey = null, byte[]? authKeyId = null)
        {
            while (true)
            {
                var payload = await ReadFrameAsync().ConfigureAwait(false);
                if (payload is null)
                {
                    _trace?.Invoke("кадр не получен/соединение закрыто");
                    return null;
                }

                _trace?.Invoke($"кадр {payload.Length} байт: {Convert.ToHexString(payload.AsSpan(0, Math.Min(16, payload.Length)))}");
                if (payload.Length < 20)
                {
                    continue;
                }

                var unencrypted = true;
                for (var index = 0; index < 8; index++)
                {
                    if (payload[index] != 0)
                    {
                        unencrypted = false;
                        break;
                    }
                }

                if (unencrypted)
                {
                    var length = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(16));
                    if (length > payload.Length - 20)
                    {
                        return null;
                    }

                    return payload.AsSpan(20, (int)length).ToArray();
                }

                if (authKey is null || authKeyId is null || payload.Length < 24 + 32)
                {
                    _trace?.Invoke("зашифрованный кадр без ключа/слишком короткий");
                    return null;
                }

                for (var index = 0; index < 8; index++)
                {
                    if (payload[index] != authKeyId[index])
                    {
                        _trace?.Invoke("auth_key_id не совпал");
                        return null;
                    }
                }

                var messageKey = payload.AsSpan(8, 16).ToArray();
                // В конце транспортной рамки может быть 0–15 байт случайного
                // заполнения obfuscated2: отрезаем его, шифртекст кратен 16.
                var cipherLength = (payload.Length - 24) / 16 * 16;
                if (cipherLength < 32)
                {
                    return null;
                }

                var cipher = payload.AsSpan(24, cipherLength).ToArray();
                var keys = MtProtoTl.DeriveMessageKeys(authKey, messageKey, incoming: true);
                MtProtoTl.AesIgeTransform(cipher, 0, cipher.Length, keys.Key, keys.Iv, encrypt: false);

                var authKeyHash = SHA256.HashData(MtProtoTl.Join(authKey.AsSpan(96, 32).ToArray(), cipher));
                if (!authKeyHash.AsSpan(8, 16).SequenceEqual(messageKey))
                {
                    _trace?.Invoke("зашифрованный ответ: msg_key не сошёлся");
                    return null;
                }

                if (cipher.Length < 32)
                {
                    return null;
                }

                var bodyLength = BinaryPrimitives.ReadUInt32LittleEndian(cipher.AsSpan(28));
                if (bodyLength > cipher.Length - 32)
                {
                    _trace?.Invoke($"длина тела {bodyLength} больше расшифрованного {cipher.Length}");
                    return null;
                }

                return cipher.AsSpan(32, (int)bodyLength).ToArray();
            }
        }

        private async Task<byte[]?> ReadExpectedUnencryptedAsync(uint expectedConstructor)
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var body = await ReadMessageBodyAsync().ConfigureAwait(false);
                if (body is null)
                {
                    return null;
                }

                if (body.Length >= 4 &&
                    BinaryPrimitives.ReadUInt32LittleEndian(body) == expectedConstructor)
                {
                    return body;
                }

                if (body.Length >= 4)
                {
                    var ctor = BinaryPrimitives.ReadUInt32LittleEndian(body);
                    _trace?.Invoke($"пропуск сообщения 0x{ctor:x8}");
                    if (ctor == 0x79cb045d || ctor == 0x46dc1fb9 || ctor == 0xa69dae02)
                    {
                        return null;
                    }
                }
            }

            return null;
        }

        /// <summary>Достаёт одну рамку из накопленного буфера и сообщает, сколько байт она заняла.</summary>
        private byte[]? TryTakeFrame(List<byte> buffer, out int consumed)
        {
            consumed = 0;
            if (_secret.Kind == MtProtoSecretKind.Abridged)
            {
                if (buffer.Count < 1)
                {
                    return null;
                }

                var first = buffer[0];
                int words;
                if (first < 0x7f)
                {
                    words = first;
                    consumed = 1;
                }
                else
                {
                    if (buffer.Count < 4)
                    {
                        return null;
                    }

                    words = buffer[1] | (buffer[2] << 8) | (buffer[3] << 16);
                    consumed = 4;
                }

                var length = words * 4;
                if (buffer.Count < consumed + length)
                {
                    consumed = 0;
                    return null;
                }

                var frame = buffer.GetRange(consumed, length).ToArray();
                consumed += length;
                return frame;
            }

            if (buffer.Count < 4)
            {
                return null;
            }

            var packed = BinaryPrimitives.ReadUInt32LittleEndian(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(buffer));
            if ((packed & 0x80000000u) != 0)
            {
                // Быстрое подтверждение без тела: просто пропускаем.
                consumed = 4;
                return Array.Empty<byte>();
            }

            var total = (int)packed;
            if (total < 0 || total > 1024 * 1024)
            {
                return null;
            }

            if (buffer.Count < 4 + total)
            {
                return null;
            }

            var payload = buffer.GetRange(4, total).ToArray();
            consumed = 4 + total;
            return payload;
        }

        private async Task WriteRecordAsync(ReadOnlyMemory<byte> payload)
        {
            if (!_tls)
            {
                await _stream.WriteAsync(payload, _token).ConfigureAwait(false);
                return;
            }

            if (_firstRecord)
            {
                _firstRecord = false;
                await _stream.WriteAsync(CcsRecord, _token).ConfigureAwait(false);
            }

            var header = new byte[5];
            header[0] = 0x17;
            header[1] = 0x03;
            header[2] = 0x03;
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(3), (ushort)payload.Length);
            await _stream.WriteAsync(header, _token).ConfigureAwait(false);
            await _stream.WriteAsync(payload, _token).ConfigureAwait(false);
        }

        private async Task<byte[]> ReadRecordPayloadAsync(byte[] header)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3));
            var payload = new byte[length];
            await ReadExactAsync(payload).ConfigureAwait(false);
            return payload;
        }

        private async Task ReadExactAsync(Memory<byte> buffer)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await _stream.ReadAsync(buffer[offset..], _token).ConfigureAwait(false);
                if (read <= 0)
                {
                    throw new EndOfStreamException("соединение закрыто");
                }

                offset += read;
            }
        }
    }


    /// <summary>Стандартный AES-CTR: у .NET нет потокового режима, но он нужен обоим направлениям.</summary>
    private sealed class AesCtr : IDisposable
    {
        private readonly Aes _aes;
        private readonly ICryptoTransform _encryptor;
        private readonly byte[] _counter = new byte[16];
        private readonly byte[] _keystream = new byte[16];
        private int _keystreamOffset = 16;

        public AesCtr(ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv)
        {
            _aes = Aes.Create();
            _aes.Mode = CipherMode.ECB;
            _aes.Padding = PaddingMode.None;
            _aes.Key = key.ToArray();
            _encryptor = _aes.CreateEncryptor();
            iv.CopyTo(_counter);
        }

        public void Transform(Span<byte> data)
        {
            var processed = 0;
            while (processed < data.Length)
            {
                if (_keystreamOffset >= 16)
                {
                    _encryptor.TransformBlock(_counter, 0, 16, _keystream, 0);
                    IncrementCounter();
                    _keystreamOffset = 0;
                }

                var take = Math.Min(16 - _keystreamOffset, data.Length - processed);
                for (var i = 0; i < take; i++)
                {
                    data[processed + i] ^= _keystream[_keystreamOffset + i];
                }

                _keystreamOffset += take;
                processed += take;
            }
        }

        private void IncrementCounter()
        {
            for (var i = _counter.Length - 1; i >= 0; i--)
            {
                if (++_counter[i] != 0)
                {
                    break;
                }
            }
        }

        public void Dispose()
        {
            _encryptor.Dispose();
            _aes.Dispose();
        }
    }

    /// <summary>Минимальный TL/MTProto-хелпер для полной проверки прокси: хендшейк и ping.</summary>
    private static class MtProtoTl
    {
        public const uint ResPq = 0x05162463;
        public const uint ServerDhParamsOk = 0xd0e8075c;
        public const uint ServerDhInnerData = 0xb5890dba;
        public const uint DhGenOk = 0x3bcbf734;

        private static long _lastMessageId;

        public sealed class Cursor
        {
            private readonly byte[] _data;
            private int _position;

            public Cursor(byte[] data) => _data = data;

            public uint U32()
            {
                if (_position + 4 > _data.Length)
                {
                    throw new InvalidDataException("TL: конец данных (u32)");
                }

                var value = BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(_position));
                _position += 4;
                return value;
            }

            public long I64()
            {
                if (_position + 8 > _data.Length)
                {
                    throw new InvalidDataException("TL: конец данных (i64)");
                }

                var value = BinaryPrimitives.ReadInt64LittleEndian(_data.AsSpan(_position));
                _position += 8;
                return value;
            }

            public byte Byte()
            {
                if (_position >= _data.Length)
                {
                    throw new InvalidDataException("TL: конец данных (byte)");
                }

                return _data[_position++];
            }

            public byte[] Bytes(int count)
            {
                if (count < 0 || _position + count > _data.Length)
                {
                    throw new InvalidDataException("TL: конец данных (bytes)");
                }

                var result = _data.AsSpan(_position, count).ToArray();
                _position += count;
                return result;
            }

            public byte[] ByteArray()
            {
                var first = Byte();
                int length;
                int prefix;
                if (first < 254)
                {
                    length = first;
                    prefix = 1;
                }
                else if (first == 254)
                {
                    length = Byte() | (Byte() << 8) | (Byte() << 16);
                    prefix = 4;
                }
                else
                {
                    throw new InvalidDataException("TL: плохая длина byteArray");
                }

                var result = Bytes(length);
                var addition = (length + prefix) % 4;
                if (addition != 0)
                {
                    addition = 4 - addition;
                }

                if (_position + addition > _data.Length)
                {
                    throw new InvalidDataException("TL: нет выравнивания byteArray");
                }

                _position += addition;
                return result;
            }
        }

        public static byte[] Join(params byte[][] parts)
        {
            var total = 0;
            foreach (var part in parts)
            {
                total += part.Length;
            }

            var result = new byte[total];
            var offset = 0;
            foreach (var part in parts)
            {
                Buffer.BlockCopy(part, 0, result, offset, part.Length);
                offset += part.Length;
            }

            return result;
        }

        private static void AddU32(List<byte> target, uint value)
        {
            target.Add((byte)value);
            target.Add((byte)(value >> 8));
            target.Add((byte)(value >> 16));
            target.Add((byte)(value >> 24));
        }

        private static void AddI64(List<byte> target, long value)
        {
            for (var index = 0; index < 8; index++)
            {
                target.Add((byte)(value >> (index * 8)));
            }
        }

        private static void AddByteArray(List<byte> target, ReadOnlySpan<byte> data)
        {
            if (data.Length <= 253)
            {
                target.Add((byte)data.Length);
                target.AddRange(data.ToArray());
                var addition = (data.Length + 1) % 4;
                if (addition != 0)
                {
                    for (var index = 0; index < 4 - addition; index++)
                    {
                        target.Add(0);
                    }
                }
            }
            else
            {
                target.Add(254);
                target.Add((byte)data.Length);
                target.Add((byte)(data.Length >> 8));
                target.Add((byte)(data.Length >> 16));
                target.AddRange(data.ToArray());
                var addition = (data.Length + 4) % 4;
                if (addition != 0)
                {
                    for (var index = 0; index < 4 - addition; index++)
                    {
                        target.Add(0);
                    }
                }
            }
        }

        public static byte[] BuildReqPqMulti(byte[] nonce)
        {
            var result = new List<byte>(20);
            AddU32(result, 0xbe7e8ef1);
            result.AddRange(nonce);
            return result.ToArray();
        }

        public static byte[] BuildPQInnerData(
            byte[] pq, byte[] p, byte[] q, byte[] nonce, byte[] serverNonce, byte[] newNonce, int dc)
        {
            var result = new List<byte>(128);
            AddU32(result, 0xa9f55f95);
            AddByteArray(result, pq);
            AddByteArray(result, p);
            AddByteArray(result, q);
            result.AddRange(nonce);
            result.AddRange(serverNonce);
            result.AddRange(newNonce);
            AddU32(result, (uint)dc);
            return result.ToArray();
        }

        public static byte[] BuildReqDhParams(
            byte[] nonce, byte[] serverNonce, byte[] p, byte[] q, ulong fingerprint, byte[] encryptedData)
        {
            var result = new List<byte>(128 + encryptedData.Length);
            AddU32(result, 0xd712e4be);
            result.AddRange(nonce);
            result.AddRange(serverNonce);
            AddByteArray(result, p);
            AddByteArray(result, q);
            AddI64(result, unchecked((long)fingerprint));
            AddByteArray(result, encryptedData);
            return result.ToArray();
        }

        public static byte[] BuildClientDhInner(byte[] nonce, byte[] serverNonce, byte[] gB)
        {
            var result = new List<byte>(320);
            AddU32(result, 0x6643b654);
            result.AddRange(nonce);
            result.AddRange(serverNonce);
            AddI64(result, 0);
            AddByteArray(result, gB);
            return result.ToArray();
        }

        public static byte[] BuildSetClientDhParams(byte[] nonce, byte[] serverNonce, byte[] encryptedData)
        {
            var result = new List<byte>(64 + encryptedData.Length);
            AddU32(result, 0xf5045f1f);
            result.AddRange(nonce);
            result.AddRange(serverNonce);
            AddByteArray(result, encryptedData);
            return result.ToArray();
        }

        public static byte[] BuildPing(long pingId)
        {
            var result = new List<byte>(12);
            AddU32(result, 0x7abe77ec);
            AddI64(result, pingId);
            return result.ToArray();
        }

        private static long NextMessageId()
        {
            var seconds = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var low = (ulong)RandomNumberGenerator.GetInt32(int.MaxValue) << 2;
            var candidate = (long)((seconds << 32) | (low & 0xFFFFFFFCUL));
            while (true)
            {
                var last = Interlocked.Read(ref _lastMessageId);
                var id = candidate <= last ? last + 4 : candidate;
                if (Interlocked.CompareExchange(ref _lastMessageId, id, last) == last)
                {
                    return id;
                }
            }
        }

        public static byte[] BuildUnencryptedPayload(byte[] body)
        {
            var payload = new byte[20 + body.Length];
            BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(8), NextMessageId());
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16), (uint)body.Length);
            body.CopyTo(payload, 20);
            return payload;
        }

        public static byte[] BuildEncryptedPayload(
            byte[] authKey, byte[] authKeyId, byte[] serverSalt, byte[] sessionId, byte[] body)
        {
            var padding = (32 + body.Length) % 16;
            if (padding != 0)
            {
                padding = 16 - padding;
            }

            padding += (2 + RandomNumberGenerator.GetInt32(14)) * 16;
            var plain = new byte[32 + body.Length + padding];
            serverSalt.CopyTo(plain, 0);
            sessionId.CopyTo(plain, 8);
            BinaryPrimitives.WriteInt64LittleEndian(plain.AsSpan(16), NextMessageId());
            // Через прокси Telegram отправляет служебное сообщение с seqno 0.
            BinaryPrimitives.WriteUInt32LittleEndian(plain.AsSpan(24), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(plain.AsSpan(28), (uint)body.Length);
            body.CopyTo(plain, 32);
            RandomNumberGenerator.Fill(plain.AsSpan(32 + body.Length));

            var messageKeyFull = SHA256.HashData(
                Join(authKey.AsSpan(88, 32).ToArray(), plain));
            var messageKey = messageKeyFull.AsSpan(8, 16).ToArray();
            var keys = DeriveMessageKeys(authKey, messageKey, incoming: false);
            var encrypted = (byte[])plain.Clone();
            AesIgeTransform(encrypted, 0, encrypted.Length, keys.Key, keys.Iv, encrypt: true);

            var payload = new byte[8 + 16 + encrypted.Length];
            authKeyId.CopyTo(payload, 0);
            messageKey.CopyTo(payload, 8);
            encrypted.CopyTo(payload, 24);
            return payload;
        }

        public static (byte[] Key, byte[] Iv) DeriveMessageKeys(
            byte[] authKey, byte[] messageKey, bool incoming)
        {
            var x = incoming ? 8 : 0;
            var first = SHA256.HashData(Join(messageKey, authKey.AsSpan(x, 36).ToArray()));
            var second = SHA256.HashData(Join(authKey.AsSpan(40 + x, 36).ToArray(), messageKey));
            var result = new byte[64];
            Buffer.BlockCopy(first, 0, result, 0, 8);
            Buffer.BlockCopy(second, 8, result, 8, 16);
            Buffer.BlockCopy(first, 24, result, 24, 8);
            Buffer.BlockCopy(second, 0, result, 32, 8);
            Buffer.BlockCopy(first, 8, result, 40, 16);
            Buffer.BlockCopy(second, 24, result, 56, 8);
            return (result.AsSpan(0, 32).ToArray(), result.AsSpan(32, 32).ToArray());
        }

        public static (byte[] Key, byte[] Iv) DeriveDhAesKeyIv(byte[] newNonce, byte[] serverNonce)
        {
            var tmp = new byte[64];
            SHA1.HashData(Join(newNonce, serverNonce)).CopyTo(tmp, 0);
            SHA1.HashData(Join(serverNonce, newNonce)).CopyTo(tmp, 20);
            SHA1.HashData(Join(newNonce, newNonce)).CopyTo(tmp, 40);
            Buffer.BlockCopy(newNonce, 0, tmp, 60, 4);
            return (tmp.AsSpan(0, 32).ToArray(), tmp.AsSpan(32, 32).ToArray());
        }

        public static void AesIgeTransform(
            byte[] data, int offset, int length, byte[] key, byte[] iv, bool encrypt)
        {
            if (length % 16 != 0)
            {
                throw new InvalidDataException("IGE: длина не кратна 16");
            }

            using var aes = Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            aes.Key = key;
            using var cipher = encrypt ? aes.CreateEncryptor() : aes.CreateDecryptor();

            var xPrev = iv.AsSpan(0, 16).ToArray();
            var yPrev = iv.AsSpan(16, 16).ToArray();
            var inputBlock = new byte[16];
            var outputBlock = new byte[16];
            var saved = new byte[16];

            for (var position = 0; position < length; position += 16)
            {
                Buffer.BlockCopy(data, offset + position, saved, 0, 16);
                if (encrypt)
                {
                    for (var index = 0; index < 16; index++)
                    {
                        inputBlock[index] = (byte)(saved[index] ^ xPrev[index]);
                    }

                    cipher.TransformBlock(inputBlock, 0, 16, outputBlock, 0);
                    for (var index = 0; index < 16; index++)
                    {
                        outputBlock[index] ^= yPrev[index];
                    }

                    Buffer.BlockCopy(outputBlock, 0, data, offset + position, 16);
                    Buffer.BlockCopy(outputBlock, 0, xPrev, 0, 16);
                    Buffer.BlockCopy(saved, 0, yPrev, 0, 16);
                }
                else
                {
                    for (var index = 0; index < 16; index++)
                    {
                        inputBlock[index] = (byte)(saved[index] ^ yPrev[index]);
                    }

                    cipher.TransformBlock(inputBlock, 0, 16, outputBlock, 0);
                    for (var index = 0; index < 16; index++)
                    {
                        outputBlock[index] ^= xPrev[index];
                    }

                    Buffer.BlockCopy(outputBlock, 0, data, offset + position, 16);
                    Buffer.BlockCopy(saved, 0, xPrev, 0, 16);
                    Buffer.BlockCopy(outputBlock, 0, yPrev, 0, 16);
                }
            }
        }

        public static byte[] ToBigEndian(BigInteger value, int size)
        {
            var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
            if (bytes.Length == size)
            {
                return bytes;
            }

            if (bytes.Length > size)
            {
                throw new InvalidDataException("число не помещается в буфер");
            }

            var result = new byte[size];
            Buffer.BlockCopy(bytes, 0, result, size - bytes.Length, bytes.Length);
            return result;
        }

        public static byte[] RsaEncrypt(byte[] innerData, byte[] modulus)
        {
            const int keySize = 32;
            const int paddedSize = 192;
            const int hashSize = 32;
            const int totalSize = keySize + paddedSize + hashSize;
            if (innerData.Length > paddedSize)
            {
                throw new InvalidDataException("p_q_inner_data слишком большой");
            }

            var modulusBig = new BigInteger(modulus, isUnsigned: true, isBigEndian: true);
            var padded = new byte[paddedSize];
            innerData.CopyTo(padded, 0);
            var block = new byte[totalSize];
            var zeroIv = new byte[32];
            while (true)
            {
                RandomNumberGenerator.Fill(padded.AsSpan(innerData.Length));
                RandomNumberGenerator.Fill(block.AsSpan(0, keySize));
                for (var index = 0; index < paddedSize; index++)
                {
                    block[keySize + index] = padded[paddedSize - 1 - index];
                }

                var keyAndPadding = Join(block.AsSpan(0, keySize).ToArray(), padded);
                SHA256.HashData(keyAndPadding).CopyTo(block, keySize + paddedSize);
                AesIgeTransform(
                    block, keySize, paddedSize + hashSize,
                    block.AsSpan(0, keySize).ToArray(), zeroIv, encrypt: true);
                var check = SHA256.HashData(block.AsSpan(keySize, paddedSize + hashSize));
                for (var index = 0; index < keySize; index++)
                {
                    block[index] ^= check[index];
                }

                var value = new BigInteger(block, isUnsigned: true, isBigEndian: true);
                if (value >= modulusBig)
                {
                    continue;
                }

                var encrypted = BigInteger.ModPow(value, 65537, modulusBig);
                return ToBigEndian(encrypted, 256);
            }
        }

        public static (uint P, uint Q)? Factorize(ulong value)
        {
            if (value <= 1)
            {
                return null;
            }

            if ((value & 1) == 0)
            {
                var p0 = (uint)2;
                var q0 = (uint)(value / 2);
                return p0 > q0 ? (q0, p0) : (p0, q0);
            }

            for (var round = 0; round < 32; round++)
            {
                var c = (ulong)Random.Shared.NextInt64(1, long.MaxValue) % (value - 1) + 1;
                var x = (ulong)Random.Shared.NextInt64(2, long.MaxValue) % (value - 2) + 2;
                var y = x;
                var divisor = 1UL;
                for (var iteration = 0; iteration < 200_000 && divisor == 1; iteration++)
                {
                    x = PollardStep(x, c, value);
                    y = PollardStep(PollardStep(y, c, value), c, value);
                    var diff = x > y ? x - y : y - x;
                    divisor = Gcd(diff, value);
                }

                if (divisor > 1 && divisor < value)
                {
                    var other = value / divisor;
                    if (divisor <= uint.MaxValue && other <= uint.MaxValue)
                    {
                        var p = (uint)divisor;
                        var q = (uint)other;
                        return p > q ? (q, p) : (p, q);
                    }
                }
            }

            return null;
        }

        private static ulong PollardStep(ulong x, ulong c, ulong mod) =>
            (ulong)(((UInt128)((ulong)(((UInt128)x * x) % mod)) + c) % mod);

        private static ulong Gcd(ulong a, ulong b)
        {
            while (b != 0)
            {
                var t = a % b;
                a = b;
                b = t;
            }

            return a;
        }

        public static bool ContainsPong(byte[] body, long pingId)
        {
            if (body.Length < 4)
            {
                return false;
            }

            var constructor = BinaryPrimitives.ReadUInt32LittleEndian(body);
            if (constructor == 0x347773c5) // pong#347773c5 msg_id:long ping_id:long
            {
                return body.Length >= 20 &&
                       BinaryPrimitives.ReadInt64LittleEndian(body.AsSpan(12)) == pingId;
            }

            if (constructor == 0x73f1f8dc) // msg_container#73f1f8dc
            {
                if (body.Length < 8)
                {
                    return false;
                }

                var count = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(4));
                var position = 8;
                for (var index = 0; index < count; index++)
                {
                    if (position + 16 > body.Length)
                    {
                        return false;
                    }

                    var size = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(position + 12));
                    position += 16;
                    if (size > body.Length - position)
                    {
                        return false;
                    }

                    if (ContainsPong(body.AsSpan(position, (int)size).ToArray(), pingId))
                    {
                        return true;
                    }

                    position += (int)size;
                }

                return false;
            }

            if (constructor == 0xf35c6d01) // rpc_result#f35c6d01 req_msg_id:long result
            {
                return body.Length >= 12 && ContainsPong(body.AsSpan(12).ToArray(), pingId);
            }

            return false;
        }
    }


    private static byte[] BuildClientHello(MtProtoSecret secret, out byte[] clientRandom)
    {
        var host = Encoding.ASCII.GetBytes(secret.Host);
        var sessionId = new byte[32];
        RandomNumberGenerator.Fill(sessionId);

        var extensions = new List<byte>();
        var sni = new byte[5 + host.Length];
        BinaryPrimitives.WriteUInt16BigEndian(sni, (ushort)(3 + host.Length));
        sni[2] = 0; // DNS hostname
        BinaryPrimitives.WriteUInt16BigEndian(sni.AsSpan(3), (ushort)host.Length);
        host.CopyTo(sni, 5);
        AddExtension(extensions, 0x0000, sni);

        AddExtension(extensions, 0x000a, new byte[] { 0x00, 0x04, 0x00, 0x1d, 0x00, 0x17 });
        AddExtension(extensions, 0x000b, new byte[] { 0x01, 0x00 });
        AddExtension(extensions, 0x000d, new byte[]
        {
            0x00, 0x14,
            0x04, 0x03, 0x08, 0x04, 0x04, 0x01, 0x05, 0x03, 0x08, 0x05,
            0x08, 0x06, 0x06, 0x01, 0x02, 0x01, 0x04, 0x01, 0x05, 0x01,
        });
        AddExtension(extensions, 0x0010, new byte[]
        {
            0x00, 0x0c, 0x02, (byte)'h', (byte)'2',
            0x08, (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)'/', (byte)'1', (byte)'.', (byte)'1',
        });
        AddExtension(extensions, 0x0012, Array.Empty<byte>());
        AddExtension(extensions, 0x0017, Array.Empty<byte>());
        AddExtension(extensions, 0x001b, new byte[] { 0x02, 0x00, 0x02 });
        AddExtension(extensions, 0x002b, new byte[] { 0x06, 0x03, 0x04, 0x03, 0x03 });
        AddExtension(extensions, 0x002d, new byte[] { 0x01, 0x01 });
        AddExtension(extensions, 0x0033, BuildKeyShare());

        var suites = new byte[]
        {
            0x13, 0x01, 0x13, 0x02, 0x13, 0x03,
            0xc0, 0x2b, 0xc0, 0x2f, 0xc0, 0x2c, 0xc0, 0x30,
            0xcc, 0xa9, 0xcc, 0xa8, 0xc0, 0x13, 0xc0, 0x14,
            0x00, 0x9c, 0x00, 0x9d, 0x00, 0x2f, 0x00, 0x35,
        };

        var body = new List<byte>(256);
        body.AddRange(new byte[] { 0x03, 0x03 });
        body.AddRange(new byte[32]); // random — заполняется после HMAC
        body.Add((byte)sessionId.Length);
        body.AddRange(sessionId);
        AddUInt16(body, (ushort)suites.Length);
        body.AddRange(suites);
        body.AddRange(new byte[] { 0x01, 0x00 });
        AddUInt16(body, (ushort)extensions.Count);
        body.AddRange(extensions);

        var handshake = new List<byte>(body.Count + 4) { 0x01 };
        handshake.Add((byte)((body.Count >> 16) & 0xFF));
        handshake.Add((byte)((body.Count >> 8) & 0xFF));
        handshake.Add((byte)(body.Count & 0xFF));
        handshake.AddRange(body);

        var record = new byte[5 + handshake.Count];
        record[0] = 0x16;
        record[1] = 0x03;
        record[2] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(3), (ushort)handshake.Count);
        handshake.CopyTo(record, 5);

        // Random = HMAC(секрет, hello с нулевым random), младшие 4 байта — метка времени.
        var digest = HMACSHA256.HashData(secret.Key, record.AsSpan());
        var timestamp = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(timestamp, (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        for (var i = 0; i < 32; i++)
        {
            record[11 + i] = i >= 28 ? (byte)(digest[i] ^ timestamp[i - 28]) : digest[i];
        }

        clientRandom = record.AsSpan(11, 32).ToArray();
        return record;
    }

    private static byte[] BuildKeyShare()
    {
        // client_shares: длина списка (2), группа x25519 (2), длина ключа (2), ключ (32).
        var data = new byte[38];
        BinaryPrimitives.WriteUInt16BigEndian(data, 36);
        data[3] = 0x1d; // x25519
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 32);
        RandomNumberGenerator.Fill(data.AsSpan(6));
        return data;
    }

    private static void AddExtension(List<byte> extensions, ushort type, byte[] data)
    {
        AddUInt16(extensions, type);
        AddUInt16(extensions, (ushort)data.Length);
        extensions.AddRange(data);
    }

    private static void AddUInt16(List<byte> target, ushort value)
    {
        target.Add((byte)(value >> 8));
        target.Add((byte)(value & 0xFF));
    }
}
