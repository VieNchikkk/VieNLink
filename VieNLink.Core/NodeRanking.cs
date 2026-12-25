namespace VieNLink;

/// <summary>
/// Оценка того, насколько трафик сервера похож на обычный HTTPS.
/// Чем выше оценка, тем сложнее ТСПУ отличить подключение от визита на популярный сайт.
/// </summary>
internal static class NodeRanking
{
    /// <summary>Чем больше, тем предпочтительнее сервер при выборе и попадании в конфиг.</summary>
    public static int Score(ProxyNode node)
    {
        var json = node.OutboundJson;
        var reality = Has(json, "\"reality\":");
        var utls = Has(json, "\"utls\":");
        var vision = Has(json, "xtls-rprx-vision");
        var tls = reality || Has(json, "\"tls\":") || IsHysteria2(node);
        var transport = HasTransport(json);
        var obfs = Has(json, "\"obfs\":");

        var score = 0;
        if (reality)
        {
            score += 100;
        }

        if (utls)
        {
            score += 15;
        }

        if (vision)
        {
            score += 15;
        }

        if (transport)
        {
            score += 10;
        }

        if (IsHysteria2(node))
        {
            score += 30;
        }

        if (obfs)
        {
            score += 15;
        }

        if (tls)
        {
            score += 10;
        }
        else
        {
            score -= 50;
        }

        // Отключённая проверка сертификата — риск перехвата: такой сервер выбираем последним.
        if (node.AllowInsecure)
        {
            score -= 40;
        }

        return score;
    }

    /// <summary>
    /// Оценка связи звёздами (0 — ещё не проверен): задержка, открытые проверочные домены,
    /// доверие к сертификату и измеренная скорость. Единая для интерфейса и выбора сервера,
    /// чтобы подключался именно сервер с лучшими звёздами, а не только с меньшим пингом.
    /// </summary>
    public static int QualityStars(ProxyNode node)
    {
        // На Android общая задержка — это Cloudflare: сервер, у которого он не
        // проверялся, но открылся Telegram/YouTube/Discord, всё равно имеет данные
        // о скорости. Берём лучшую из известных задержек, чтобы не показывать
        // рабочий сервер «0 из 5» (причина жалобы 25.12.2026).
        if (EffectivePing(node) is not { } ping)
        {
            return 0;
        }

        var stars = PingStars(ping);

        // Сейчас проверяются три домена (googlevideo.com, discord.com, t.me):
        // 2–3 открытых — норма, один — неполный доступ, ноль — совсем плохо.
        if (node.OpenDomains <= 0)
        {
            stars -= 2;
        }
        else if (node.OpenDomains < 2)
        {
            stars--;
        }

        if (node.AllowInsecure)
        {
            stars--;
        }

        if (node.SpeedMbps is { } speed && speed < 5)
        {
            stars--;
        }

        return Math.Clamp(stars, 1, 5);
    }

    /// <summary>
    /// Качество сервера для конкретного сервиса: YouTube оценивается по задержке
    /// страницы YouTube и наличию видео-CDN, Telegram и Discord — по своим задержкам.
    /// Универсальный режим и обычная карточка используют общую оценку
    /// <see cref="QualityStars"/>.
    /// </summary>
    public static int ServiceQualityStars(ProxyNode node, string? service)
    {
        var key = service?.Trim().ToLowerInvariant();
        if (key is not ("youtube" or "telegram" or "discord"))
        {
            return QualityStars(node);
        }

        int? ping = key switch
        {
            "youtube" => node.YoutubeOk == true ? node.YoutubeDelayMs ?? EffectivePing(node) : null,
            "telegram" => node.TelegramOk == true ? node.TelegramDelayMs ?? EffectivePing(node) : null,
            _ => node.DiscordOk == true ? node.DiscordDelayMs ?? EffectivePing(node) : null,
        };
        if (ping is null)
        {
            // Сервер не проверялся под этот сервис (например, подключён запасной
            // Discord/универсальный, когда выбран Telegram): не показываем 0 из 5,
            // а оцениваем скорость и качество самого сервера (25.12.2026).
            return QualityStars(node);
        }

        var stars = PingStars(ping.Value);
        if (key == "youtube")
        {
            // GooglevideoOk (проверка redirector.googlevideo.com) не штрафуем: проба часто
            // не проходит, хотя реальное видео YouTube идёт хорошо (в т.ч. 2K, через другие
            // GGC/QUIC). Штраф только за измеренную высокую задержку видео-CDN.
            if (node.GooglevideoOk == true &&
                node.GooglevideoDelayMs is { } videoPing && videoPing > 500)
            {
                stars--;
            }
        }

        if (node.AllowInsecure)
        {
            stars--;
        }

        if (node.SpeedMbps is { } speed && speed < 5)
        {
            stars--;
        }

        return Math.Clamp(stars, 1, 5);
    }

    /// <summary>
    /// Лучшая (наименьшая) из известных задержек сервера: общая (Cloudflare) или
    /// любого из проверенных сервисов. null — данных о скорости ещё нет.
    /// </summary>
    private static int? EffectivePing(ProxyNode node)
    {
        int? best = node.DelayMs;
        if (node.YoutubeOk == true && node.YoutubeDelayMs is { } youtube &&
            (best is null || youtube < best))
        {
            best = youtube;
        }

        if (node.TelegramOk == true && node.TelegramDelayMs is { } telegram &&
            (best is null || telegram < best))
        {
            best = telegram;
        }

        if (node.DiscordOk == true && node.DiscordDelayMs is { } discord &&
            (best is null || discord < best))
        {
            best = discord;
        }

        return best;
    }

    private static int PingStars(int ping)
    {
        var stars = 5;
        if (ping > 80)
        {
            stars--;
        }

        if (ping > 200)
        {
            stars--;
        }

        if (ping > 500)
        {
            stars--;
        }

        return stars;
    }

    /// <summary>Сервер маскирует трафик под обычный HTTPS/CDN — его и оставляет фильтр «только маскированные».</summary>
    public static bool IsMasked(ProxyNode node)
    {
        var json = node.OutboundJson;
        if (Has(json, "\"reality\":") || IsHysteria2(node))
        {
            return true;
        }

        return Has(json, "\"tls\":") && (Has(json, "\"utls\":") || HasTransport(json));
    }

    /// <summary>Короткая пометка для таблицы; значок ⚠ — TLS-сертификат не проверяется.</summary>
    public static string Label(ProxyNode node) => LabelCore(node) + (node.AllowInsecure ? " ⚠" : string.Empty);

    private static string LabelCore(ProxyNode node)
    {
        var json = node.OutboundJson;
        var reality = Has(json, "\"reality\":");
        var utls = Has(json, "\"utls\":");
        var vision = Has(json, "xtls-rprx-vision");

        if (reality)
        {
            return vision ? "REALITY · Vision" : "REALITY";
        }

        if (IsHysteria2(node))
        {
            return Has(json, "\"obfs\":") ? "Hysteria2 · obfs" : "Hysteria2";
        }

        if (Has(json, "\"tls\":"))
        {
            if (Has(json, "\"type\":\"ws\""))
            {
                return utls ? "WS · TLS · uTLS" : "WS · TLS";
            }

            if (Has(json, "\"type\":\"grpc\""))
            {
                return utls ? "gRPC · TLS · uTLS" : "gRPC · TLS";
            }

            if (Has(json, "httpupgrade"))
            {
                return "HTTPUpgrade · TLS";
            }

            if (Has(json, "\"type\":\"quic\"") || Has(json, "\"type\":\"http\""))
            {
                return "QUIC/HTTP · TLS";
            }

            return utls ? "TLS · uTLS" : "TLS";
        }

        return node.Protocol.Equals("shadowsocks", StringComparison.OrdinalIgnoreCase)
            ? "Shadowsocks"
            : "без TLS";
    }

    /// <summary>Домен, под который маскируется TLS-рукопожатие (server_name).</summary>
    public static string CamouflageHost(ProxyNode node)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            node.OutboundJson,
            "\"server_name\"\\s*:\\s*\"([^\"]+)\"");
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    /// <summary>
    /// Семейство камуфляжа. Позволяет не ставить подряд серверы с одним и тем же
    /// заблокированным шаблоном: умер YouTube-SNI — пробуем Yandex-SNI.
    /// </summary>
    public static string Family(ProxyNode node)
    {
        var host = CamouflageHost(node).ToLowerInvariant();
        if (host.Length == 0)
        {
            return "none";
        }

        if (EndsWithAny(host, "youtube.com", "googlevideo.com", "google.com", "gstatic.com", "googleapis.com", "ytimg.com"))
        {
            return "google";
        }

        if (EndsWithAny(host, "yandex.ru", "yandex.net", "yandex.com", "ya.ru", "yastatic.net"))
        {
            return "yandex";
        }

        if (host.Contains("cloudflare", StringComparison.Ordinal))
        {
            return "cloudflare";
        }

        if (EndsWithAny(host, "vk.com", "vk.ru", "userapi.com"))
        {
            return "vk";
        }

        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? parts[^2] + "." + parts[^1] : host;
    }

    /// <summary>Пометка камуфляжного домена для таблицы.</summary>
    public static string CamouflageLabel(ProxyNode node) =>
        Family(node) switch
        {
            "google" => "YouTube/Google",
            "yandex" => "Yandex",
            "cloudflare" => "Cloudflare",
            "vk" => "VK",
            "none" => "—",
            var family => family,
        };

    private static bool EndsWithAny(string host, params string[] suffixes) =>
        suffixes.Any(suffix => host.Equals(suffix, StringComparison.Ordinal) ||
                               host.EndsWith("." + suffix, StringComparison.Ordinal));

    private static bool IsHysteria2(ProxyNode node) =>
        node.Protocol.Equals("hysteria2", StringComparison.OrdinalIgnoreCase) ||
        node.Protocol.Equals("hy2", StringComparison.OrdinalIgnoreCase);

    private static bool HasTransport(string json) =>
        Has(json, "\"type\":\"ws\"") ||
        Has(json, "\"type\":\"grpc\"") ||
        Has(json, "httpupgrade") ||
        Has(json, "\"type\":\"quic\"") ||
        Has(json, "\"type\":\"http\"");

    private static bool Has(string json, string fragment) =>
        json.Contains(fragment, StringComparison.Ordinal);
}
