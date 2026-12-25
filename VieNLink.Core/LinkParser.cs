using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VieNLink;

/// <summary>
/// Разбор ссылок vless://, vmess://, trojan://, ss:// и hysteria2:// в outbound-объекты sing-box.
/// Ошибки разбора не бросаются наружу: битая ссылка просто пропускается.
/// </summary>
internal static class LinkParser
{
    /// <summary>Методы Shadowsocks, которые поддерживает sing-box; остальное — мусор из битых ссылок.</summary>
    private static readonly HashSet<string> SupportedShadowsocksMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "none", "plain",
        "aes-128-gcm", "aes-256-gcm",
        "chacha20-ietf-poly1305", "xchacha20-ietf-poly1305",
        "2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm", "2022-blake3-chacha20-poly1305",
    };

    private static readonly HashSet<string> SupportedVmessSecurities = new(StringComparer.OrdinalIgnoreCase)
    {
        "auto", "none", "zero", "aes-128-gcm", "chacha20-poly1305",
    };

    public static ProxyNode? Parse(string rawLink, string sourceName)
    {
        var raw = rawLink.Trim();
        var separator = raw.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0 || raw.Length < 10)
        {
            return null;
        }

        try
        {
            return raw[..separator].ToLowerInvariant() switch
            {
                "vless" => ParseVless(raw, sourceName),
                "vmess" => ParseVmess(raw, sourceName),
                "trojan" => ParseTrojan(raw, sourceName),
                "ss" => ParseShadowsocks(raw, sourceName),
                "hysteria2" or "hy2" => ParseHysteria2(raw, sourceName),
                "tuic" => ParseTuic(raw, sourceName),
                _ => null,
            };
        }
        catch (Exception exception) when (exception is FormatException or UriFormatException or JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static ProxyNode? ParseVless(string raw, string sourceName)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return null;
        }

        var uuid = SafeUnescape(uri.UserInfo);
        if (string.IsNullOrWhiteSpace(uuid))
        {
            return null;
        }

        var query = ParseQuery(uri.Query);
        var port = uri.Port > 0 ? uri.Port : 443;
        var outbound = new JsonObject
        {
            ["type"] = "vless",
            ["tag"] = string.Empty,
            ["server"] = uri.Host,
            ["server_port"] = port,
            ["uuid"] = uuid,
        };

        var flow = Get(query, "flow");
        if (!string.IsNullOrWhiteSpace(flow))
        {
            // Xray-флаг udp443 в sing-box не поддерживается; сам flow оставляем, суффикс — нет.
            var normalizedFlow = flow.Trim().Replace("-udp443", string.Empty, StringComparison.OrdinalIgnoreCase);
            if (normalizedFlow.Equals("xtls-rprx-vision", StringComparison.OrdinalIgnoreCase))
            {
                outbound["flow"] = "xtls-rprx-vision";
            }
        }

        var security = (Get(query, "security") ?? "none").ToLowerInvariant();
        if (security is "tls" or "reality" or "xtls")
        {
            if (!ApplyTls(outbound, query, uri.Host, security))
            {
                return null;
            }
        }

        ApplyTransport(outbound, query);
        return Finish(outbound, "vless", uri.Host, port, NameFromFragment(uri, uri.Host, port), raw, sourceName);
    }

    private static ProxyNode? ParseTrojan(string raw, string sourceName)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return null;
        }

        var password = SafeUnescape(uri.UserInfo);
        if (string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        var query = ParseQuery(uri.Query);
        var port = uri.Port > 0 ? uri.Port : 443;
        var outbound = new JsonObject
        {
            ["type"] = "trojan",
            ["tag"] = string.Empty,
            ["server"] = uri.Host,
            ["server_port"] = port,
            ["password"] = password,
        };

        var security = (Get(query, "security") ?? "tls").ToLowerInvariant();
        if (security is not "none" && !ApplyTls(outbound, query, uri.Host, "tls"))
        {
            return null;
        }

        ApplyTransport(outbound, query);
        return Finish(outbound, "trojan", uri.Host, port, NameFromFragment(uri, uri.Host, port), raw, sourceName);
    }

    private static ProxyNode? ParseVmess(string raw, string sourceName)
    {
        var payload = raw[(raw.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var hashIndex = payload.IndexOf('#');
        if (hashIndex >= 0)
        {
            payload = payload[..hashIndex];
        }

        if (!Base64Util.TryDecode(payload, out var json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var server = Str(root, "add") ?? Str(root, "address");
        var uuid = Str(root, "id");
        var port = Int(root, "port");
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(uuid) || port <= 0)
        {
            return null;
        }

        var vmessSecurity = (Str(root, "scy") ?? "auto").ToLowerInvariant();
        if (!SupportedVmessSecurities.Contains(vmessSecurity))
        {
            // Битый base64 часто даёт нечитаемый scy — такой сервер всё равно не запустится.
            return null;
        }

        var network = (Str(root, "net") ?? "tcp").ToLowerInvariant();
        var host = Str(root, "host");
        var path = Str(root, "path");
        var outbound = new JsonObject
        {
            ["type"] = "vmess",
            ["tag"] = string.Empty,
            ["server"] = server,
            ["server_port"] = port,
            ["uuid"] = uuid,
            ["security"] = vmessSecurity,
            ["alter_id"] = Int(root, "aid"),
        };

        if (!string.IsNullOrWhiteSpace(Str(root, "tls")) && Str(root, "tls") != "none")
        {
            var tls = new JsonObject { ["enabled"] = true };
            var sni = Str(root, "sni");
            var serverName = !string.IsNullOrWhiteSpace(sni)
                ? sni
                : !string.IsNullOrWhiteSpace(host)
                    ? host
                    : server;
            var normalizedName = NormalizeHost(serverName);
            tls["server_name"] = IPAddress.TryParse(normalizedName, out _) ? string.Empty : normalizedName;
            var alpn = Str(root, "alpn");
            if (!string.IsNullOrWhiteSpace(alpn))
            {
                tls["alpn"] = ToArray(alpn);
            }

            var fingerprint = Str(root, "fp");
            if (!string.IsNullOrWhiteSpace(fingerprint))
            {
                tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = NormalizeFingerprint(fingerprint) };
            }

            outbound["tls"] = tls;
        }

        ApplyTransport(outbound, network, path, host, null);
        var name = Str(root, "ps");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = server + ":" + port.ToString(CultureInfo.InvariantCulture);
        }

        return Finish(outbound, "vmess", server, port, name.Trim(), raw, sourceName);
    }

    private static ProxyNode? ParseShadowsocks(string raw, string sourceName)
    {
        var payload = raw[(raw.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var name = string.Empty;
        var hashIndex = payload.IndexOf('#');
        if (hashIndex >= 0)
        {
            name = SafeUnescape(payload[(hashIndex + 1)..]);
            payload = payload[..hashIndex];
        }

        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var queryIndex = payload.IndexOf('?');
        if (queryIndex >= 0)
        {
            query = ParseQuery(payload[queryIndex..]);
            payload = payload[..queryIndex];
        }

        string? method = null;
        string? password = null;
        string? host = null;
        var port = 0;

        var atIndex = payload.LastIndexOf('@');
        if (atIndex > 0)
        {
            var userInfo = payload[..atIndex];
            if (!userInfo.Contains(':'))
            {
                if (!Base64Util.TryDecode(userInfo, out var decoded))
                {
                    return null;
                }

                userInfo = decoded;
            }

            SplitHostPort(payload[(atIndex + 1)..], out host, out port);
            var colon = userInfo.IndexOf(':');
            if (colon <= 0)
            {
                return null;
            }

            method = userInfo[..colon].Trim();
            password = userInfo[(colon + 1)..];
        }
        else
        {
            if (!Base64Util.TryDecode(payload, out var decoded))
            {
                return null;
            }

            var at = decoded.LastIndexOf('@');
            if (at <= 0)
            {
                return null;
            }

            var userInfo = decoded[..at];
            SplitHostPort(decoded[(at + 1)..], out host, out port);
            var colon = userInfo.IndexOf(':');
            if (colon <= 0)
            {
                return null;
            }

            method = userInfo[..colon].Trim();
            password = userInfo[(colon + 1)..];
        }

        if (string.IsNullOrWhiteSpace(method) || string.IsNullOrWhiteSpace(host) || port <= 0)
        {
            return null;
        }

        if (!SupportedShadowsocksMethods.Contains(method))
        {
            // Неизвестный метод sing-box не запустит: лучше отбросить сервер при разборе,
            // чем гонять его через 80 проверок конфига.
            return null;
        }

        password = SafeUnescape(password ?? string.Empty);
        if (!TryNormalizeShadowsocks2022Password(method, password, out var normalizedPassword))
        {
            // Shadowsocks 2022 требует ключ ровно в base64 нужной длины. Ссылка с мусорным
            // ключом валила запуск всего ядра: «decode key: illegal base64 data at input
            // byte 22» — и вся партия / туннель не поднимались (подтверждено 25.12.2026).
            return null;
        }

        var outbound = new JsonObject
        {
            ["type"] = "shadowsocks",
            ["tag"] = string.Empty,
            ["server"] = host,
            ["server_port"] = port,
            ["method"] = method,
            ["password"] = normalizedPassword,
        };

        var plugin = Get(query, "plugin");
        if (!string.IsNullOrWhiteSpace(plugin))
        {
            // Поддерживаем только встроенные в sing-box плагины, иначе конфиг станет невалидным.
            var pluginName = plugin.Split(';')[0].Trim();
            if (pluginName is "obfs-local" or "v2ray-plugin" or "shadow-tls")
            {
                outbound["plugin"] = pluginName;
                var options = plugin[(pluginName.Length)..].TrimStart(';');
                if (!string.IsNullOrWhiteSpace(options))
                {
                    outbound["plugin_opts"] = options;
                }
            }
            else
            {
                return null;
            }
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            name = host + ":" + port.ToString(CultureInfo.InvariantCulture);
        }

        return Finish(outbound, "shadowsocks", host, port, name.Trim(), raw, sourceName);
    }

    /// <summary>
    /// Shadowsocks 2022: пароль — base64-ключ (16 байт для aes-128, 32 для aes-256/chacha20),
    /// у multi-user — «ключ сервера:ключ пользователя». Принимаем base64 обычный и URL-safe,
    /// с padding и без, но в outbound пишем канонический base64 (его ждёт sing-box).
    /// Обычные методы (aes-256-gcm и т.п.) не трогаем: там пароль произвольный.
    /// </summary>
    private static bool TryNormalizeShadowsocks2022Password(string method, string password, out string normalized)
    {
        normalized = password;
        if (!method.StartsWith("2022-blake3-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var keyLength = method.Contains("aes-128", StringComparison.OrdinalIgnoreCase) ? 16 : 32;
        var parts = password.Split(':');
        if (parts.Length == 0)
        {
            return false;
        }

        var result = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (!TryDecodeBase64Key(part.Trim(), out var bytes) || bytes.Length != keyLength)
            {
                return false;
            }

            result.Add(Convert.ToBase64String(bytes));
        }

        normalized = string.Join(':', result);
        return true;
    }

    private static bool TryDecodeBase64Key(string value, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim().Replace('-', '+').Replace('_', '/');
        var remainder = text.Length % 4;
        if (remainder == 1)
        {
            return false;
        }

        if (remainder > 0)
        {
            text += new string('=', 4 - remainder);
        }

        try
        {
            bytes = Convert.FromBase64String(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Проверяет и при необходимости нормализует готовый outbound (из кэша, JSON-подписки,
    /// отсева) к виду, который примет sing-box: ключ Shadowsocks 2022 — канонический base64,
    /// Reality public_key — base64url без '=', short_id — hex, отпечаток uTLS — известный.
    /// Если менять ничего не нужно, возвращает исходную строку (Id сервера не меняется).
    /// <paramref name="tag"/> (если задан) выравнивает внутренний тег outbound'а по тегу
    /// сервера: старые записи отсева/скрытого списка могли сохранить тег внутри JSON,
    /// разошедшийся с Tag узла, из-за чего два сервера получали одинаковый внутренний тег
    /// и sing-box отклонял весь конфиг («duplicate outbound/endpoint tag»).
    /// false — outbound заведомо невалиден (например, мусорный ключ SS 2022), такой сервер
    /// в конфиг не пускаем: иначе один битый ключ валит запуск всего ядра
    /// («decode key: illegal base64 data»).
    /// </summary>
    internal static bool TryNormalizeOutbound(string? outboundJson, out string normalized, string? tag = null)
    {
        normalized = outboundJson ?? string.Empty;
        if (string.IsNullOrWhiteSpace(outboundJson))
        {
            return false;
        }

        JsonObject? outbound;
        try
        {
            outbound = JsonNode.Parse(outboundJson) as JsonObject;
        }
        catch (JsonException)
        {
            return false;
        }

        if (outbound is null || !NormalizeOutboundObject(outbound, out var changed))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            var existingTag = ReadJsonString(outbound["tag"]);
            if (!string.Equals(existingTag, tag, StringComparison.Ordinal))
            {
                outbound["tag"] = tag;
                changed = true;
            }
        }

        if (changed)
        {
            normalized = outbound.ToJsonString();
        }

        return true;
    }

    /// <summary>То же для уже разобранного объекта (JSON-подписки): правит поля на месте.</summary>
    internal static bool TryNormalizeOutboundObject(JsonObject outbound) =>
        NormalizeOutboundObject(outbound, out _);

    private static bool NormalizeOutboundObject(JsonObject outbound, out bool changed)
    {
        changed = false;
        var type = ReadJsonString(outbound["type"])?.ToLowerInvariant() ?? string.Empty;
        if (type == "shadowsocks")
        {
            var method = ReadJsonString(outbound["method"]);
            if (string.IsNullOrWhiteSpace(method) || !SupportedShadowsocksMethods.Contains(method))
            {
                return false;
            }

            var password = ReadJsonString(outbound["password"]) ?? string.Empty;
            if (!TryNormalizeShadowsocks2022Password(method, password, out var normalizedPassword))
            {
                return false;
            }

            if (!string.Equals(password, normalizedPassword, StringComparison.Ordinal))
            {
                outbound["password"] = normalizedPassword;
                changed = true;
            }
        }

        if (outbound["tls"] is not JsonObject tls)
        {
            return true;
        }

        if (tls["reality"] is JsonObject reality &&
            reality["enabled"] is JsonValue realityEnabled &&
            realityEnabled.TryGetValue<bool>(out var realityOn) && realityOn)
        {
            var publicKey = ReadJsonString(reality["public_key"]);
            var normalizedKey = string.IsNullOrWhiteSpace(publicKey) ? null : NormalizeRealityPublicKey(publicKey);
            if (normalizedKey is null)
            {
                return false;
            }

            if (!string.Equals(publicKey, normalizedKey, StringComparison.Ordinal))
            {
                reality["public_key"] = normalizedKey;
                changed = true;
            }

            var shortId = ReadJsonString(reality["short_id"]);
            if (!string.IsNullOrWhiteSpace(shortId) && !IsValidShortId(shortId))
            {
                return false;
            }
        }

        if (tls["utls"] is JsonObject utls &&
            utls["enabled"] is JsonValue utlsEnabled &&
            utlsEnabled.TryGetValue<bool>(out var utlsOn) && utlsOn)
        {
            var fingerprint = ReadJsonString(utls["fingerprint"]);
            if (!string.IsNullOrWhiteSpace(fingerprint))
            {
                var normalizedFingerprint = NormalizeFingerprint(fingerprint);
                if (!string.Equals(fingerprint, normalizedFingerprint, StringComparison.Ordinal))
                {
                    utls["fingerprint"] = normalizedFingerprint;
                    changed = true;
                }
            }
        }

        return true;
    }

    private static string? ReadJsonString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static ProxyNode? ParseHysteria2(string raw, string sourceName)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return null;
        }

        var password = SafeUnescape(uri.UserInfo);
        var query = ParseQuery(uri.Query);
        var port = uri.Port > 0 ? uri.Port : 443;
        var outbound = new JsonObject
        {
            ["type"] = "hysteria2",
            ["tag"] = string.Empty,
            ["server"] = uri.Host,
            ["server_port"] = port,
        };

        if (!string.IsNullOrEmpty(password))
        {
            outbound["password"] = password;
        }

        if (!ApplyTls(outbound, query, uri.Host, "tls"))
        {
            return null;
        }

        var obfs = Get(query, "obfs");
        if (!string.IsNullOrWhiteSpace(obfs) && !obfs.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            var obfsPassword = Get(query, "obfs-password") ?? Get(query, "obfs_password") ?? string.Empty;
            outbound["obfs"] = new JsonObject { ["type"] = obfs, ["password"] = obfsPassword };
        }

        return Finish(outbound, "hysteria2", uri.Host, port, NameFromFragment(uri, uri.Host, port), raw, sourceName);
    }

    /// <summary>
    /// Разбор tuic://uuid:password@host:port?… — TUIC v5, который поддерживает sing-box.
    /// TLS обязателен; sni/alpn берём из параметров, иначе подставляем сам хост.
    /// </summary>
    private static ProxyNode? ParseTuic(string raw, string sourceName)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return null;
        }

        var userInfo = SafeUnescape(uri.UserInfo);
        var colon = userInfo.IndexOf(':');
        if (colon <= 0)
        {
            return null;
        }

        var uuid = userInfo[..colon];
        var password = userInfo[(colon + 1)..];
        if (string.IsNullOrWhiteSpace(uuid) || string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        var query = ParseQuery(uri.Query);
        var port = uri.Port > 0 ? uri.Port : 443;
        var outbound = new JsonObject
        {
            ["type"] = "tuic",
            ["tag"] = string.Empty,
            ["server"] = uri.Host,
            ["server_port"] = port,
            ["uuid"] = uuid,
            ["password"] = password,
        };

        var tls = new JsonObject { ["enabled"] = true };
        var sni = Get(query, "sni");
        var normalizedHost = NormalizeHost(uri.Host);
        var isIp = IPAddress.TryParse(normalizedHost, out _);
        var disableSni = Get(query, "disable_sni") is "1" or "true";
        tls["server_name"] = !string.IsNullOrWhiteSpace(sni)
            ? sni
            : disableSni || isIp
                ? string.Empty
                : normalizedHost;

        var insecure = Get(query, "allow_insecure") ?? Get(query, "insecure");
        if (insecure is "1" or "true")
        {
            tls["insecure"] = true;
        }

        var alpn = Get(query, "alpn");
        if (!string.IsNullOrWhiteSpace(alpn))
        {
            tls["alpn"] = ToArray(alpn);
        }

        outbound["tls"] = tls;

        var congestion = Get(query, "congestion_control") ?? Get(query, "congestion");
        if (!string.IsNullOrWhiteSpace(congestion))
        {
            outbound["congestion_control"] = congestion.ToLowerInvariant();
        }

        var udpRelayMode = Get(query, "udp_relay_mode");
        if (!string.IsNullOrWhiteSpace(udpRelayMode))
        {
            outbound["udp_relay_mode"] = udpRelayMode.ToLowerInvariant();
        }

        if (Get(query, "zero_rtt_handshake") is "1" or "true")
        {
            outbound["zero_rtt_handshake"] = true;
        }

        return Finish(outbound, "tuic", uri.Host, port, NameFromFragment(uri, uri.Host, port), raw, sourceName);
    }

    /// <summary>
    /// Reality public_key — 32 байта в base64url (43 символа без '='). sing-box декодирует
    /// ключ строго как RawURLEncoding: '=', '+' и '/' в исходной ссылке валят ядро
    /// («illegal base64 data»), поэтому ключ нормализуется к base64url без padding.
    /// </summary>
    private static string? NormalizeRealityPublicKey(string value)
    {
        var normalized = value.Trim().TrimEnd('=').Replace('+', '-').Replace('/', '_');
        if (normalized.Length != 43)
        {
            return null;
        }

        foreach (var ch in normalized)
        {
            if (!(ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_'))
            {
                return null;
            }
        }

        return normalized;
    }

    /// <summary>Reality short_id — hex четной длины до 16 символов; иначе sing-box падает на «odd length hex».</summary>
    private static bool IsValidShortId(string value) =>
        value.Length is > 0 and <= 16 &&
        value.Length % 2 == 0 &&
        value.All(Uri.IsHexDigit);

    private static bool ApplyTls(JsonObject outbound, Dictionary<string, string> query, string host, string security)
    {
        var tls = new JsonObject { ["enabled"] = true };
        var sni = Get(query, "sni") ?? Get(query, "peer");
        var isReality = security.Equals("reality", StringComparison.OrdinalIgnoreCase);
        var normalizedHost = NormalizeHost(host);
        var isIp = IPAddress.TryParse(normalizedHost, out _);

        // Для Reality server_name — это камуфляж (SNI в белый список); без него оставляем пустым,
        // его подставит настройка «SNI-маскировка». Для обычного TLS имя сервера — сам хост,
        // но IP-адрес в SNI не отправляем: браузеры и TLS так не делают, сервер может отказать.
        tls["server_name"] = !string.IsNullOrWhiteSpace(sni)
            ? sni
            : isReality || isIp
                ? string.Empty
                : normalizedHost;

        var insecure = Get(query, "allowInsecure") ?? Get(query, "insecure");
        if (insecure is "1" or "true")
        {
            tls["insecure"] = true;
        }

        var alpn = Get(query, "alpn");
        if (!string.IsNullOrWhiteSpace(alpn))
        {
            tls["alpn"] = ToArray(alpn);
        }

        var fingerprint = Get(query, "fp");
        if (security.Equals("reality", StringComparison.OrdinalIgnoreCase))
        {
            var publicKey = Get(query, "pbk");
            var normalizedPublicKey = string.IsNullOrWhiteSpace(publicKey)
                ? null
                : NormalizeRealityPublicKey(publicKey);
            if (normalizedPublicKey is null)
            {
                return false;
            }

            var reality = new JsonObject
            {
                ["enabled"] = true,
                ["public_key"] = normalizedPublicKey,
            };
            var shortId = Get(query, "sid");
            if (!string.IsNullOrWhiteSpace(shortId))
            {
                if (!IsValidShortId(shortId))
                {
                    return false;
                }

                reality["short_id"] = shortId;
            }

            tls["reality"] = reality;
            fingerprint ??= "chrome";
        }

        if (!string.IsNullOrWhiteSpace(fingerprint))
        {
            tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = NormalizeFingerprint(fingerprint) };
        }

        outbound["tls"] = tls;
        return true;
    }

    /// <summary>
    /// Отпечатки uTLS, которые понимает sing-box. В бесплатных подписках встречаются
    /// чужие значения («unsafe», «randomized» и т.п.): sing-box падает на всём конфиге,
    /// поэтому неизвестный отпечаток подменяем на chrome.
    /// </summary>
    private static readonly HashSet<string> KnownFingerprints = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "firefox", "edge", "safari", "360", "qq", "ios", "android", "random", "randomized",
    };

    private static string NormalizeFingerprint(string? value)
    {
        var fingerprint = value?.Trim();
        return !string.IsNullOrEmpty(fingerprint) && KnownFingerprints.Contains(fingerprint)
            ? fingerprint.ToLowerInvariant()
            : "chrome";
    }

    private static void ApplyTransport(JsonObject outbound, Dictionary<string, string> query)
    {
        ApplyTransport(
            outbound,
            (Get(query, "type") ?? "tcp").ToLowerInvariant(),
            Get(query, "path"),
            Get(query, "host") ?? Get(query, "peer"),
            Get(query, "serviceName"));
    }

    private static void ApplyTransport(JsonObject outbound, string type, string? path, string? host, string? serviceName)
    {
        path = SanitizePath(path);
        switch (type)
        {
            case "ws":
            {
                var ws = new JsonObject { ["type"] = "ws" };
                if (!string.IsNullOrWhiteSpace(path))
                {
                    ws["path"] = path;
                }

                if (!string.IsNullOrWhiteSpace(host))
                {
                    ws["headers"] = new JsonObject { ["Host"] = host };
                }

                outbound["transport"] = ws;
                break;
            }

            case "grpc":
            {
                var grpc = new JsonObject
                {
                    ["type"] = "grpc",
                    ["service_name"] = !string.IsNullOrWhiteSpace(serviceName) ? serviceName : path ?? string.Empty,
                };
                outbound["transport"] = grpc;
                break;
            }

            case "http":
            case "h2":
            {
                var http = new JsonObject { ["type"] = "http" };
                if (!string.IsNullOrWhiteSpace(host))
                {
                    http["host"] = ToArray(host);
                }

                if (!string.IsNullOrWhiteSpace(path))
                {
                    http["path"] = path;
                }

                outbound["transport"] = http;
                break;
            }

            case "httpupgrade":
            {
                var upgrade = new JsonObject { ["type"] = "httpupgrade" };
                if (!string.IsNullOrWhiteSpace(host))
                {
                    upgrade["host"] = host;
                }

                if (!string.IsNullOrWhiteSpace(path))
                {
                    upgrade["path"] = path;
                }

                outbound["transport"] = upgrade;
                break;
            }

            case "quic":
                outbound["transport"] = new JsonObject { ["type"] = "quic" };
                break;
        }
    }

    /// <summary>
    /// Путь транспорта (ws/http/httpupgrade) должен быть корректно закодирован: sing-box
    /// разбирает его как URL и падает на «invalid URL escape», если в ссылке из источника
    /// остался одиночный «%» (типично для ссылок с кириллицей). Такой сервер ломал запуск
    /// сразу всей партии проверки. Экранируем только неполные/неверные «%»-последовательности,
    /// корректные %XX не трогаем.
    /// </summary>
    private static string? SanitizePath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.IndexOf('%') < 0)
        {
            return path;
        }

        var builder = new StringBuilder(path.Length + 8);
        for (var index = 0; index < path.Length; index++)
        {
            var symbol = path[index];
            if (symbol == '%' &&
                (index + 2 >= path.Length ||
                 !Uri.IsHexDigit(path[index + 1]) ||
                 !Uri.IsHexDigit(path[index + 2])))
            {
                builder.Append("%25");
                continue;
            }

            builder.Append(symbol);
        }

        return builder.ToString();
    }

    private static ProxyNode? Finish(JsonObject outbound, string protocol, string server, int port, string name, string raw, string sourceName)
    {
        // Один формат адреса для sing-box и TCP-опроса: IPv6 без квадратных скобок,
        // IP в каноническом виде, домен без завершающей точки и в punycode.
        var normalized = NormalizeHost(server);
        if (!string.Equals(normalized, server, StringComparison.Ordinal))
        {
            outbound["server"] = normalized;
            if (outbound["tls"] is JsonObject tls &&
                tls["server_name"] is JsonValue serverName &&
                serverName.TryGetValue<string>(out var nameValue) &&
                nameValue.Equals(server, StringComparison.OrdinalIgnoreCase))
            {
                tls["server_name"] = normalized;
            }

            server = normalized;
        }

        // В списках попадается мусор вида "https://github.com/..." вместо адреса — такие серверы бесполезны.
        if (!IsUsableHost(server) || port is <= 0 or > 65535)
        {
            return null;
        }

        var identitySource = protocol + "|" + server.ToLowerInvariant() + "|" + port.ToString(CultureInfo.InvariantCulture) + "|" + outbound.ToJsonString();
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identitySource)))[..20];
        var tag = "n" + identity[..10];
        outbound["tag"] = tag;

        var displayName = NormalizeName(name);
        return new ProxyNode
        {
            RawLink = raw,
            Protocol = protocol,
            Name = string.IsNullOrWhiteSpace(displayName) ? server : displayName,
            Server = server,
            Port = port,
            Tag = tag,
            Identity = identity,
            SourceName = sourceName,
            OutboundJson = outbound.ToJsonString(),
            AllowInsecure = HasInsecureTls(outbound),
        };
    }

    /// <summary>Сервер отключил проверку сертификата — помечаем, чтобы не выбирать его автоматически первым.</summary>
    private static bool HasInsecureTls(JsonObject outbound) =>
        outbound["tls"] is JsonObject tls &&
        tls["insecure"] is JsonValue value &&
        value.TryGetValue<bool>(out var insecure) &&
        insecure;

    private static bool IsUsableHost(string host) =>
        !string.IsNullOrWhiteSpace(host)
        && host.Length <= 253
        && !host.Contains('/')
        && !host.Contains('\\')
        && !host.Contains(' ')
        && !host.Contains('"');

    /// <summary>
    /// Приводит адрес сервера к виду, который понимают sing-box и TcpClient: убирает
    /// квадратные скобки у IPv6, канонизирует IP, отбрасывает завершающую точку домена
    /// и переводит национальные домены в punycode. Без этого IPv6-серверы не проходили
    /// TCP-отсев и не подключались.
    /// </summary>
    internal static string NormalizeHost(string? host)
    {
        var value = (host ?? string.Empty).Trim();
        if (value.StartsWith('[') && value.EndsWith(']') && value.Length > 2)
        {
            value = value[1..^1];
        }

        value = value.TrimEnd('.');
        if (IPAddress.TryParse(value, out var address))
        {
            return address.ToString();
        }

        if (value.Any(symbol => symbol > 127))
        {
            try
            {
                value = new IdnMapping().GetAscii(value);
            }
            catch (ArgumentException)
            {
                // Битая национальная доменная зона — оставляем как есть, DNS её отклонит.
            }
        }

        return value;
    }

    private static string NameFromFragment(Uri uri, string server, int port)
    {
        var fragment = uri.Fragment.TrimStart('#');
        if (!string.IsNullOrWhiteSpace(fragment))
        {
            var decoded = SafeUnescape(fragment).Trim();
            if (decoded.Length > 0)
            {
                return decoded;
            }
        }

        return server + ":" + port.ToString(CultureInfo.InvariantCulture);
    }

    private static Dictionary<string, string> ParseQuery(string? query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
        {
            return result;
        }

        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = part.IndexOf('=');
            if (index < 0)
            {
                result[SafeUnescape(part)] = string.Empty;
            }
            else
            {
                result[SafeUnescape(part[..index])] = SafeUnescape(part[(index + 1)..]);
            }
        }

        return result;
    }

    private static void SplitHostPort(string text, out string? host, out int port)
    {
        host = null;
        port = 0;
        text = text.Trim().TrimEnd('/');
        if (text.Length == 0)
        {
            return;
        }

        if (text[0] == '[')
        {
            var close = text.IndexOf(']');
            if (close < 0)
            {
                return;
            }

            host = text[1..close];
            if (text.Length > close + 2 && text[close + 1] == ':')
            {
                _ = int.TryParse(text[(close + 2)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out port);
            }

            return;
        }

        var colon = text.LastIndexOf(':');
        if (colon <= 0)
        {
            return;
        }

        host = text[..colon];
        _ = int.TryParse(text[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out port);
    }

    private static JsonArray ToArray(string value)
    {
        var array = new JsonArray();
        foreach (var item in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            array.Add(item.Trim());
        }

        return array;
    }

    private static string? Get(Dictionary<string, string> query, string key) =>
        query.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string SafeUnescape(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var result = value;
        if (result.Contains('%'))
        {
            try
            {
                result = Uri.UnescapeDataString(result);
            }
            catch (UriFormatException)
            {
                // Оставляем исходную строку.
            }
        }

        return DecodeUnicodeEscapes(result);
    }

    /// <summary>
    /// Имя сервера из источника может содержать литеральные \uXXXX / \UXXXXXXXX
    /// (например, флаги стран). Для отображения превращаем их в настоящие символы.
    /// </summary>
    internal static string NormalizeName(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : SafeUnescape(value).Trim();

    private static string DecodeUnicodeEscapes(string value)
    {
        if (!value.Contains("\\u", StringComparison.Ordinal) &&
            !value.Contains("\\U", StringComparison.Ordinal))
        {
            return value;
        }

        var result = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '\\' && index + 1 < value.Length &&
                (value[index + 1] == 'u' || value[index + 1] == 'U'))
            {
                var digits = value[index + 1] == 'u' ? 4 : 8;
                if (index + 2 + digits <= value.Length &&
                    int.TryParse(value.AsSpan(index + 2, digits), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out var code) &&
                    code is > 0 and <= 0x10FFFF &&
                    (code < 0xD800 || code > 0xDFFF))
                {
                    result.Append(char.ConvertFromUtf32(code));
                    index += 1 + digits;
                    continue;
                }
            }

            result.Append(value[index]);
        }

        return result.ToString();
    }

    private static string? Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element)
            ? element.ValueKind switch
            {
                JsonValueKind.String => element.GetString(),
                JsonValueKind.Number => element.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null,
            }
            : null;

    private static int Int(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element))
        {
            return 0;
        }

        return element.ValueKind switch
        {
            JsonValueKind.Number when element.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0,
        };
    }
}
