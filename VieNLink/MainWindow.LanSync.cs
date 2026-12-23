using System.Windows.Threading;

namespace VieNLink;

public partial class MainWindow
{
    private bool _lanSyncStarted;

    private void ApplyLanSyncState()
    {
        if (_closing || !_settings.LanSyncEnabled || _settings.AutomationPaused)
        {
            StopLanSync();
            return;
        }

        StartLanSync();
    }

    private void StartLanSync()
    {
        if (_lanSyncStarted)
        {
            return;
        }

        _lanSyncStarted = true;
        LanPeerService.Start(new LanPeerOptions
        {
            DeviceName = Environment.MachineName,
            Platform = "Windows",
            // ПК тоже не забирает серверы у соседей чаще раза в 30 минут.
            PeerPullInterval = TimeSpan.FromMinutes(30),
            GetSharedNodes = GetLanSharedNodesForPeer,
            OnNodesReceived = OnLanNodesReceived,
        });
        if (!LanPeerService.IsRunning)
        {
            _lanSyncStarted = false;
        }
    }

    private void StopLanSync()
    {
        if (!_lanSyncStarted)
        {
            return;
        }

        LanPeerService.Stop();
        _lanSyncStarted = false;
    }

    private IReadOnlyList<LanSharedNode> GetLanSharedNodesForPeer()
    {
        try
        {
            return Dispatcher.Invoke(BuildLanSharedNodes);
        }
        catch (Exception exception) when (exception is TaskCanceledException or OperationCanceledException)
        {
            return Array.Empty<LanSharedNode>();
        }
    }

    private IReadOnlyList<LanSharedNode> BuildLanSharedNodes()
    {
        if (_closing)
        {
            return Array.Empty<LanSharedNode>();
        }

        return _workingRows
            .Select(row => row.Node)
            .Where(node => node.Status == NodeStatus.Working &&
                           node.FailCount <= 0 &&
                           NodeAvailability.HasSuccess(node) &&
                           !string.IsNullOrWhiteSpace(node.RawLink))
            .OrderByDescending(node => node.OpenDomains)
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenByDescending(node => node.SpeedMbps ?? 0)
            .Take(150)
            .Select(LanPeerService.ToShared)
            .ToList();
    }

    private void OnLanNodesReceived(LanPeerImport import)
    {
        try
        {
            Dispatcher.BeginInvoke(new Action(() => ApplyLanImport(import)));
        }
        catch (Exception exception) when (exception is TaskCanceledException or OperationCanceledException)
        {
        }
    }

    private void ApplyLanImport(LanPeerImport import)
    {
        if (_closing)
        {
            return;
        }

        var source = "LAN · " + (string.IsNullOrWhiteSpace(import.PeerName) ? "устройство" : import.PeerName.Trim());
        var incoming = new List<ProxyNode>();
        var suppressed = 0;
        var alreadyKnown = 0;
        var existingIds = new HashSet<string>(
            AllRows.Select(row => row.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var item in import.Nodes)
        {
            var raw = item.RawLink?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            ProxyNode? node;
            try
            {
                node = LinkParser.Parse(raw, source)
                       ?? SubscriptionParser.Parse(raw, source).FirstOrDefault();
            }
            catch (Exception)
            {
                node = null;
            }

            if (node is null)
            {
                continue;
            }

            // Сервер уже не прошёл проверку на этом устройстве недавно: не добавляем
            // его заново от соседа каждые 30 секунд (на другой сети он может не работать).
            if (NodeNegativeCache.IsBlocked(node))
            {
                suppressed++;
                continue;
            }

            if (existingIds.Contains(node.Id))
            {
                // Уже есть на этом устройстве — рабочий, в очереди или уже проверялся.
                // Повторный LAN-импорт не сбрасывает его результаты и не проверяет заново.
                alreadyKnown++;
                continue;
            }

            existingIds.Add(node.Id);

            // Новый (не дубликат) сервер от соседа не доверяем: результаты соседа
            // отбрасываем, добавляем как непроверенный и ставим в приоритетную проверку.
            // В рабочие он попадёт только после успешной проверки на этом устройстве.
            node.SourceName = source;
            node.IsLanShared = true;
            node.IsMine = false;
            node.Status = NodeStatus.Unknown;
            node.DelayMs = null;
            node.SpeedMbps = null;
            node.CheckedAtUtc = null;
            node.TriedAtUtc = null;
            node.LastSeenUtc = DateTime.UtcNow;
            node.FailCount = 0;
            node.YoutubeOk = null;
            node.TelegramOk = null;
            node.UniversalOk = null;
            node.DiscordOk = null;
            node.GooglevideoOk = null;
            node.YoutubeDelayMs = null;
            node.TelegramDelayMs = null;
            node.DiscordDelayMs = null;
            node.GooglevideoDelayMs = null;
            node.OpenDomains = 0;
            incoming.Add(node);
        }

        if (incoming.Count == 0)
        {
            if (suppressed > 0 || alreadyKnown > 0)
            {
                AppLog.Write("lan",
                    $"От «{import.PeerName}» ({import.Address}) новых серверов нет: уже локально {alreadyKnown}" +
                    (suppressed > 0 ? $", пропущено по кэшу провалов: {suppressed}" : string.Empty));
            }

            return;
        }

        MergeNodes(incoming);
        AppLog.Write("lan",
            $"От «{import.PeerName}» ({import.Address}) принято новых непроверенных серверов: {incoming.Count} " +
            $"(ставлю в приоритетную проверку)" +
            (alreadyKnown > 0 ? $", уже были локально: {alreadyKnown}" : string.Empty) +
            (suppressed > 0 ? $", пропущено по кэшу провалов: {suppressed}" : string.Empty));
        AppendLog($"LAN: получено новых серверов от «{import.PeerName}»: {incoming.Count} — проверяю в приоритете");

        // Новые серверы проверяем сразу, если фоновая проверка не идёт; иначе
        // следующий такт должен искать новые (в том числе LAN) серверы.
        if (!_busy && !_idleTesting && _settings.IdleTestEnabled && !_settings.AutomationPaused)
        {
            _ = RunIdleTestAsync(userIdle: false, searchNew: true);
        }
        else
        {
            _lastIdleTestUtc = null;
        }
    }
}
