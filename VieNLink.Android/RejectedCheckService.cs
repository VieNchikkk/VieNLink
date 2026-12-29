namespace VieNLink.Mobile;

/// <summary>Итог ручной перепроверки отсева (с именами вернувшихся и удалённых).</summary>
internal sealed record RejectedCheckResult(
    int Tested,
    int Working,
    int Restored,
    string? Error,
    IReadOnlyList<string>? RestoredNames = null,
    IReadOnlyList<string>? RemovedNames = null)
{
    public int Removed => RemovedNames?.Count ?? 0;
}

/// <summary>Итог одного прохода :probe по отсеву: сколько проверено и имена групп.</summary>
internal sealed record RejectedRecheckOutcome(
    int Tested,
    List<string> Restored,
    List<string> Removed);

/// <summary>
/// Ручная перепроверка отсева через отдельный процесс :probe: он не трогает VpnService
/// и текущее подключение. DNS — явный UDP (как в пакетной проверке), серверы
/// проверяются партиями по 20. Открывшиеся возвращаются в рабочие, неработающие
/// удаляются из отсева (требование владельца 29.12.2026).
/// </summary>
internal static class RejectedCheckService
{
    private static int _running;

    public static bool IsRunning => Volatile.Read(ref _running) == 1;

    public static async Task<RejectedCheckResult> RecheckAsync(
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return new RejectedCheckResult(0, 0, 0, "Перепроверка уже идёт");
        }

        try
        {
            NodeStore.EnsureLoaded();
            var items = RejectedNodeStore.Load();
            if (items.Count == 0)
            {
                return new RejectedCheckResult(0, 0, 0, "В отсеве нет серверов для проверки");
            }

            var batch = items
                .Take(NodeTester.MaxBatch)
                .ToList();
            progress?.Report(items.Count > batch.Count
                ? $"Перепроверяю отсев: первые {batch.Count} из {items.Count} серверов (лимит {NodeTester.MaxBatch})"
                : $"Перепроверяю отсев: {batch.Count} серверов");
            var outcome = await ProbeClient.RecheckRejectedAsync(batch, progress, cancellationToken);
            return new RejectedCheckResult(
                outcome.Tested, outcome.Restored.Count, outcome.Restored.Count, null,
                outcome.Restored, outcome.Removed);
        }
        catch (System.OperationCanceledException)
        {
            return new RejectedCheckResult(0, 0, 0, "Перепроверка отменена");
        }
        catch (Exception exception)
        {
            AppLog.Write("nodes", "Перепроверка отсева не удалась", exception);
            return new RejectedCheckResult(0, 0, 0,
                "Ошибка перепроверки: " + exception.Message);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }
}
