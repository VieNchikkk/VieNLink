namespace VieNLink;

/// <summary>
/// Порядок серверов при автоматическом переключении и кнопке «Дальше».
/// Выбранный сервис важнее скорости: сначала идут живые серверы, которые его открывают,
/// затем остальные — «и так далее», пока не найдётся рабочий. Без этого при падении
/// «Универсального» приложение могло переключиться на сервер без универсального доступа.
/// </summary>
internal static class NodeFailover
{
    /// <summary>
    /// Перемежает серверы по источникам: один большой список мёртвых серверов не должен
    /// занимать всю партию проверки. Порядок источников — как в уже отсортированном списке
    /// (сильные источники первыми), внутри источника порядок сохраняется.
    /// </summary>
    public static List<ProxyNode> InterleaveBySource(IEnumerable<ProxyNode> nodes, int take)
    {
        if (take <= 0)
        {
            return new List<ProxyNode>();
        }

        var groups = new List<List<ProxyNode>>();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
        {
            var key = FirstSource(node.SourceName);
            if (!index.TryGetValue(key, out var groupIndex))
            {
                groupIndex = groups.Count;
                index[key] = groupIndex;
                groups.Add(new List<ProxyNode>());
            }

            groups[groupIndex].Add(node);
        }

        var result = new List<ProxyNode>(Math.Min(take, groups.Sum(group => group.Count)));
        for (var round = 0; result.Count < take; round++)
        {
            var added = false;
            foreach (var group in groups)
            {
                if (round >= group.Count)
                {
                    continue;
                }

                result.Add(group[round]);
                added = true;
                if (result.Count >= take)
                {
                    break;
                }
            }

            if (!added)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// Отбирает не больше <paramref name="max"/> серверов из собранных из источников:
    /// сначала источники, которые уже дают рабочих, затем остальные; внутри — по кругу
    /// источников, чтобы один большой список не занял всю выборку. Порядок внутри
    /// источника сохраняется: свежие публикуются обычно в начале списка. Так вместо
    /// накопления десятков тысяч непроверенных сразу отбирается порция под лимит,
    /// и проверяется именно она.
    /// </summary>
    public static List<ProxyNode> LimitCollected(
        IReadOnlyList<ProxyNode> nodes,
        int max,
        IReadOnlyDictionary<string, int>? workingBySource = null)
    {
        if (max <= 0 || nodes.Count <= max)
        {
            return nodes as List<ProxyNode> ?? nodes.ToList();
        }

        if (workingBySource is null || workingBySource.Count == 0)
        {
            return InterleaveBySource(nodes, max);
        }

        int WorkingOf(ProxyNode node)
        {
            var count = 0;
            foreach (var source in SplitSources(node.SourceName))
            {
                if (workingBySource.TryGetValue(source, out var working) && working > 0)
                {
                    count += working;
                }
            }

            return count;
        }

        var proven = new List<ProxyNode>();
        var fresh = new List<ProxyNode>();
        foreach (var node in nodes)
        {
            (WorkingOf(node) > 0 ? proven : fresh).Add(node);
        }

        if (proven.Count > 1)
        {
            proven = proven.OrderByDescending(WorkingOf).ToList();
        }

        return InterleaveBySource(proven.Concat(fresh), max);
    }

    private static string FirstSource(string? sourceName) =>
        SplitSources(sourceName).FirstOrDefault() ?? string.Empty;

    /// <summary>
    /// Берёт до <paramref name="take"/> серверов, но в первом проходе — не больше
    /// <paramref name="capOf"/> с одного источника. Так большой мёртвый список не занимает
    /// всю партию: сначала идут источники, которые уже давали рабочие серверы, а «нулевые»
    /// получают по 2–3 попытки. Если мест не хватило, остаток добирается без ограничения.
    /// </summary>
    public static List<ProxyNode> TakeWithSourceCap(
        IEnumerable<ProxyNode> nodes,
        int take,
        Func<ProxyNode, int> capOf)
    {
        if (take <= 0)
        {
            return new List<ProxyNode>();
        }

        var result = new List<ProxyNode>(Math.Min(take, 256));
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var overflow = new List<ProxyNode>();

        foreach (var node in nodes)
        {
            if (result.Count >= take)
            {
                break;
            }

            var key = FirstSource(node.SourceName);
            var cap = Math.Max(1, capOf(node));
            used.TryGetValue(key, out var current);
            if (current < cap)
            {
                result.Add(node);
                used[key] = current + 1;
            }
            else
            {
                overflow.Add(node);
            }
        }

        // Второй проход тоже с ограничением: иначе один большой мёртвый список
        // (или единственный оставшийся источник) занимал бы почти всю партию.
        // Потолок второго прохода — не меньше 10% партии; при недоборе лучше
        // взять меньше серверов в этом такте, чем проверять один мёртвый источник.
        var overflowCap = Math.Max(take / 10, 1);
        foreach (var node in overflow)
        {
            if (result.Count >= take)
            {
                break;
            }

            var key = FirstSource(node.SourceName);
            var cap = Math.Max(Math.Max(1, capOf(node)), overflowCap);
            used.TryGetValue(key, out var current);
            if (current >= cap)
            {
                continue;
            }

            result.Add(node);
            used[key] = current + 1;
        }

        return result;
    }

    /// <summary>Названия источников сервера (в кэше они склеены через «, »).</summary>
    public static IReadOnlyList<string> SplitSources(string? sourceName) =>
        string.IsNullOrWhiteSpace(sourceName)
            ? Array.Empty<string>()
            : sourceName.Split(", ", StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Лучший результат среди источников сервера (0 — данных нет).</summary>
    public static int BestSourceScore(IReadOnlyDictionary<string, int> scores, string? sourceName)
    {
        var best = 0;
        foreach (var source in SplitSources(sourceName))
        {
            if (scores.TryGetValue(source, out var score) && score > best)
            {
                best = score;
            }
        }

        return best;
    }

    /// <summary>
    /// Рабочие, свежие и разрешённые настройками серверы в порядке приоритета:
    /// выбранный сервис → меньше задержка → другое семейство камуфляжа → личные →
    /// больше открытых доменов → лучше оценка маскировки.
    /// <paramref name="service"/> — ключ как у кнопок (youtube/telegram/discord/universal);
    /// null — приоритета сервиса нет.
    /// <paramref name="failedFamily"/> — семейство упавшего сервера: по возможности
    /// берём другое, чтобы не наступить на тот же заблокированный шаблон.
    /// </summary>
    public static List<ProxyNode> Rank(
        IEnumerable<ProxyNode> nodes,
        string? service,
        DateTime nowUtc,
        bool onlyMine,
        string? failedFamily = null,
        bool preferTelegram = false,
        Func<ProxyNode, bool>? filter = null,
        int? recheckMinutes = null)
    {
        // Платформа может передать своё окно выбора: на Android фон проверяет
        // рабочих каждые 10 минут, поэтому свежесть для немедленного выбора шире
        // (15 минут), чем у Windows, где перепроверка идёт каждые 5 минут.
        var minutes = recheckMinutes ?? NetworkProfile.WorkingRecheckMinutes;
        return Order(
            nodes.Where(node => NodeAvailability.IsUsable(
                node, minutes, onlyMine, nowUtc)),
            service, nowUtc, onlyMine, failedFamily, preferTelegram, filter);
    }

    /// <summary>
    /// То же, что <see cref="Rank"/>, но для серверов, которые показывают счётчики
    /// (<see cref="NodeAvailability.IsCountable"/>): проверка могла быть дольше окна
    /// свежести, но сервер по-прежнему показан рабочим в шапке. Нужно кнопке
    /// «Сменить сервер»: иначе при 92 рабочих в шапке она отвечала «нет проверенных
    /// серверов» (жалоба 25.12.2026). Живость всё равно подтвердит health-check.
    /// </summary>
    public static List<ProxyNode> RankCountable(
        IEnumerable<ProxyNode> nodes,
        string? service,
        DateTime nowUtc,
        bool onlyMine,
        string? failedFamily = null,
        bool preferTelegram = false,
        Func<ProxyNode, bool>? filter = null)
    {
        return Order(
            nodes.Where(node => NodeAvailability.IsCountable(node, onlyMine, nowUtc)),
            service, nowUtc, onlyMine, failedFamily, preferTelegram, filter);
    }

    private static List<ProxyNode> Order(
        IEnumerable<ProxyNode> nodes,
        string? service,
        DateTime nowUtc,
        bool onlyMine,
        string? failedFamily,
        bool preferTelegram,
        Func<ProxyNode, bool>? filter)
    {
        return nodes
            .Where(node => filter is null || filter(node))
            .OrderByDescending(node => service is not null &&
                                       NodeAvailability.OpenedFor(node, service))
            // Сначала качество выбранного сервиса (YouTube/Telegram/Discord — по своим
            // задержкам), затем скорость: сервер с 3 звёздами предпочтительнее
            // более быстрого, но с 1–2 звёздами.
            .ThenByDescending(node => NodeRanking.ServiceQualityStars(node, service))
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenByDescending(node => failedFamily is not null &&
                                      NodeRanking.Family(node) != failedFamily)
            .ThenByDescending(node => preferTelegram && node.TelegramOk == true)
            .ThenByDescending(node => node.IsMine)
            .ThenByDescending(node => node.OpenDomains)
            .ThenByDescending(node => node.RankScore)
            .ToList();
    }
}
