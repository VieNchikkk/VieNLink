using System.IO;

namespace VieNLink;

/// <summary>
/// Скрытый список серверов, не прошедших первую проверку. В рабочий список и в конфиг
/// туннеля они не попадают; периодически перепроверяются скрыто (в :probe) и
/// возвращаются в рабочие только после успешной проверки. Требование владельца
/// 25.12.2026: «те серверы, которые при первой проверке статус не рабочие, их в список
/// рабочих не надо вносить, отдельно пусть проверяются скрыто».
/// </summary>
internal static class HiddenNodeStore
{
    public const int MaximumCount = 500;

    /// <summary>Сколько живёт запись: сутки, потом сервер забывается.</summary>
    public const int RetentionHours = 24;

    /// <summary>Сколько скрытых серверов перепроверять за один такт.</summary>
    public const int RecheckBatch = 10;

    /// <summary>Для SelfTest: отдельный файл и время, чтобы не трогать данные ПК.</summary>
    internal static string? PathOverride { get; set; }
    internal static DateTime? NowOverride { get; set; }

    private static string FilePath => PathOverride ?? AppPaths.HiddenNodesPath;
    private static DateTime UtcNow => NowOverride ?? DateTime.UtcNow;

    public static List<RejectedNode> Load()
    {
        var items = JsonFileStore.Read<List<RejectedNode>>(FilePath) ?? new();
        var cutoff = UtcNow.AddHours(-RetentionHours);
        var expired = 0;
        var result = new List<RejectedNode>();
        foreach (var item in items.OrderByDescending(item => item.RejectedAtUtc))
        {
            if (item.RejectedAtUtc < cutoff)
            {
                expired++;
                continue;
            }

            var node = RejectedNode.FromCached(item.NodeData);
            if (node is null && item.LegacyNode is not null)
            {
                node = RejectedNode.FromCached(RejectedNode.ToCached(item.LegacyNode));
            }

            if (node is null)
            {
                continue;
            }

            item.Node = node;
            item.LegacyNode = null;
            result.Add(item);
            if (result.Count >= MaximumCount)
            {
                break;
            }
        }

        if (expired > 0)
        {
            Save(result);
            AppLog.Write("nodes", $"Скрытые: удалено по сроку {RetentionHours} ч — {expired}, осталось {result.Count}");
        }

        return result;
    }

    public static void Save(IEnumerable<RejectedNode> items)
    {
        var list = items
            .Where(item => item.Node is not null)
            .OrderByDescending(item => item.RejectedAtUtc)
            .Take(MaximumCount)
            .Select(item => new RejectedNode
            {
                NodeData = RejectedNode.ToCached(item.Node),
                LegacyNode = null,
                RejectedAtUtc = item.RejectedAtUtc,
                Reason = item.Reason,
            })
            .ToList();
        try
        {
            JsonFileStore.WriteCompact(FilePath, list);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("nodes", "Не удалось сохранить скрытый список серверов", exception);
        }
    }

    /// <summary>
    /// Забирает все скрытые серверы и очищает скрытый список: используется, чтобы вернуть
    /// их в основной список (как непроверенные) — серверы не должны пропадать из списка.
    /// </summary>
    public static List<ProxyNode> TakeAll()
    {
        var items = Load();
        var nodes = items
            .Where(item => item.Node is not null)
            .Select(item => item.Node!)
            .ToList();
        if (items.Count > 0)
        {
            Save(Array.Empty<RejectedNode>());
        }

        return nodes;
    }

    /// <summary>Добавляет или обновляет сервер в скрытом списке.</summary>
    public static void Add(ProxyNode node, string reason = "не прошёл первую проверку")
    {
        var items = Load();
        var existing = items.FirstOrDefault(item =>
            item.Node.Id.Equals(node.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            items.Add(RejectedNode.Create(node, reason));
        }
        else
        {
            existing.Node = node;
            existing.RejectedAtUtc = UtcNow;
            existing.Reason = reason;
        }

        Save(items);
    }

    /// <summary>Провал скрытой перепроверки: срок не продлеваем, только запоминаем попытку.</summary>
    public static void MarkFailed(ProxyNode node, string reason)
    {
        var items = Load();
        var existing = items.FirstOrDefault(item =>
            item.Node.Id.Equals(node.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            items.Add(RejectedNode.Create(node, reason));
        }
        else
        {
            existing.Node = node;
            existing.Reason = reason;
        }

        Save(items);
    }

    public static void Remove(IEnumerable<string> nodeIds)
    {
        var ids = nodeIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = Load();
        if (items.RemoveAll(item => ids.Contains(item.Node.Id)) > 0)
        {
            Save(items);
        }
    }

    /// <summary>
    /// Партия для скрытой перепроверки: сначала те, кого давно не пробовали.
    /// Возвращает пустой список, если скрытых серверов нет.
    /// </summary>
    public static List<ProxyNode> TakeForCheck(int max)
    {
        if (max <= 0)
        {
            return new List<ProxyNode>();
        }

        return Load()
            .OrderBy(item => item.NodeData.TriedAtUtc ?? DateTime.MinValue)
            .ThenByDescending(item => item.RejectedAtUtc)
            .Take(max)
            .Select(item => item.Node)
            .ToList();
    }
}
