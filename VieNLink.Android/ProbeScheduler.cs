namespace VieNLink.Mobile;

/// <summary>
/// Фоновая проверка серверов: такт раз в минуту. Пока живы прошлые результаты, каждый
/// такт перепроверяет только рабочие серверы, у которых истекает окно свежести (5 минут);
/// поиск новых серверов идёт отдельно, реже (2–5 минут). Основной туннель не трогается.
/// </summary>
internal static class ProbeScheduler
{
    private static TimeSpan TickInterval => ProbeProfile.TickInterval;

    /// <summary>Как часто искать новые серверы: чаще при недоборе квоты, реже когда всё в порядке.</summary>
    private static TimeSpan SearchInterval => ProbeProfile.SearchInterval;
    private static TimeSpan SearchIntervalWhenFew => ProbeProfile.SearchIntervalWhenFew;

    /// <summary>Сколько партий по 150 серверов проверять за такт, пока нет сервера для YouTube.</summary>
    private const int YouTubeBatches = 2;

    /// <summary>Сколько рабочих серверов перепроверять за минутный такт.</summary>
    private static int RecheckBatch => ProbeProfile.RecheckBatch;

    private static Timer? _timer;
    private static DateTime _lastSearchUtc = DateTime.MinValue;
    private static int _searchNow;
    private static int _busy;

    /// <summary>Искать новые серверы в ближайшем такте (например, сразу после обновления источников).</summary>
    public static void RequestSearchNow() => Interlocked.Exchange(ref _searchNow, 1);

    public static void Start(Android.Content.Context context)
    {
        if (_timer is not null || IsProbeProcess() || SettingsStore.Current.AutomationPaused)
        {
            return;
        }

        // Первый такт через 2 секунды: после запуска счётчики должны наполниться
        // свежими проверками, а не показывать ноль до первой минуты. В первом такте
        // при нехватке рабочих сразу ищем новые серверы, при достатке — отсчитываем
        // обычный интервал от первого такта (список остаётся по прошлой проверке).
        _lastSearchUtc = DateTime.MinValue;
        Interlocked.Exchange(ref _searchNow, 0);
        _timer = new Timer(_ => Tick(context), null, TimeSpan.FromSeconds(2), TickInterval);
        AppLog.Write("probe",
            $"Фоновая проверка серверов запущена (такт {TickInterval.TotalMinutes:0} мин, " +
            $"рабочие — каждые {NetworkProfile.WorkingRecheckMinutes} мин)");

        // Результаты, записанные :probe перед тем, как основной процесс убили,
        // применяем при старте: фоновая работа не должна пропадать.
        _ = Task.Run(ProbeClient.ApplyPendingResults);
    }

    /// <summary>Останавливает фоновую проверку (кнопка «Остановить всю автоматику»).</summary>
    public static void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>Определяем процесс по cmdline: ApplicationInfo.ProcessName на Android ненадёжен.</summary>
    public static bool IsProbeProcess()
    {
        try
        {
            var cmd = File.ReadAllText("/proc/self/cmdline").TrimEnd('\0');
            return cmd.EndsWith(":probe", StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async void Tick(Android.Content.Context context)
    {
        // Такт длиннее минуты (партия 150 через :probe) не должен наслаиваться
        // на следующий: иначе два прохода одновременно тратят трафик.
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (!IsProbeProcess())
            {
                // Реагируем на переключатель LAN-обмена и паузу автоматики.
                LanSyncHost.SyncState(context);
            }

            if (IsProbeProcess() || ProbeClient.IsRunning || TunnelService.IsBypassMode ||
                ProbeClient.IsPaused || ProbeClient.IsManualRun || SettingsStore.Current.AutomationPaused)
            {
                return;
            }

            NodeStore.EnsureLoaded();
            if (!NodeStore.Settings.IdleTestEnabled ||
                !AndroidSettingsStore.Current.AutoProbe ||
                NodeStore.Nodes.Count == 0)
            {
                return;
            }

            await RejectedBootCheckService.RunAsync(context).ConfigureAwait(false);

            var counts = NodeStore.Summary();
            // На ТВ Telegram и Discord не проверяются, поэтому их нулевые счётчики
            // не должны делать quotaMissing истинным и гонять поиск каждую минуту.
            var quotaMissing =
                counts.Working < ProbeProfile.MinWorking ||
                counts.Youtube < ProbeProfile.MinWorkingPerService ||
                (!DeviceProfile.IsTelevision && counts.Telegram < ProbeProfile.MinWorkingPerService) ||
                (!DeviceProfile.IsTelevision && counts.Discord < ProbeProfile.MinWorkingPerService) ||
                counts.Universal < ProbeProfile.MinWorkingPerService;

            // Поиск новых серверов — реже; в остальные минуты только освежаем счётчики:
            // перепроверяем рабочие, у которых истекает окно свежести (5 минут).
            // В такт поиска берём ТОЛЬКО непроверенные (newOnly): раньше рабочие с
            // истёкшим окном занимали всю маленькую партию, и новые серверы почти
            // не проверялись. После обновления источников ищем в ближайшем такте.
            var now = DateTime.UtcNow;
            var interval = quotaMissing ? SearchIntervalWhenFew : SearchInterval;
            var firstSearch = _lastSearchUtc == DateTime.MinValue;
            // Атомарно забираем запрос: RequestSearchNow из Maintenance между чтением
            // и сбросом не должен теряться.
            var requested = Interlocked.Exchange(ref _searchNow, 0) == 1;
            var searchDue = requested ||
                            (firstSearch ? quotaMissing : now - _lastSearchUtc >= interval);
            if (!searchDue)
            {
                if (firstSearch)
                {
                    // Квота набрана: обычный интервал отсчитываем от первого такта.
                    _lastSearchUtc = now;
                }

                var recheck = await ProbeClient
                    .RunBatchAsync(RecheckBatch, CancellationToken.None, workingOnly: true)
                    .ConfigureAwait(false);
                if (recheck.Tested > 0)
                {
                    NodeStore.EndStartupGrace();
                    AppLog.Write("probe",
                        $"Перепроверка рабочих: {recheck.Tested}, живых {recheck.Working}");
                }

                return;
            }

            // Приоритет источникам, которые уже давали рабочих: для них до 10 слотов
            // на партию, для «пустых» — 3. Раньше счёт источников сюда не передавался.
            var sourceScores = NodeStore.WorkingBySource();
            var summary = await ProbeClient.RunBatchAsync(
                    max: ProbeProfile.SearchBatch,
                    cancellationToken: CancellationToken.None,
                    newOnly: true,
                    sourceScore: node => NodeFailover.BestSourceScore(sourceScores, node.SourceName))
                .ConfigureAwait(false);
            if (summary.Error is not null)
            {
                // Любая ошибка поиска (:probe занят, таймаут, нет сети) не должна
                // сдвигать окно на 10 минут при полной квоте: повторяем в следующем
                // такте, не дожидаясь следующего окна.
                Interlocked.Exchange(ref _searchNow, 1);
            }
            else
            {
                _lastSearchUtc = now;
            }

            if (summary.Tested > 0)
            {
                AppLog.Write("probe",
                    $"Фон :probe: новых проверено {summary.Tested}, рабочих {summary.Working}, " +
                    $"лучший открывает доменов {summary.BestDomains}");
            }

            // Рабочих серверов должно быть не меньше десяти: пока их мало, проверяем
            // партии подряд, не ожидая следующего такта.
            if (NodeStore.Summary().Working < ProbeProfile.MinWorking)
            {
                var working = await ProbeClient
                    .EnsureWorkingQuotaAsync(4, NodeTester.MaxBatch, CancellationToken.None)
                    .ConfigureAwait(false);
                AppLog.Write("probe",
                    $"Минимум рабочих серверов: {working} из {ProbeProfile.MinWorking}");
            }

            // Кнопки сервисов должны иметь живые серверы: если для YouTube, Telegram,
            // Discord или универсального доступа меньше двух проверенных, ищем под этот
            // сервис. Фокус меняется по кругу: иначе первый недостающий сервис забирал
            // все такты, а остальные не искались вовсе.
            var serviceCounts = NodeStore.Summary();
            var missing = new List<NodeStore.QuickService>();
            if (serviceCounts.Youtube < ProbeProfile.MinWorkingPerService)
            {
                missing.Add(NodeStore.QuickService.YouTube);
            }

            if (serviceCounts.Telegram < ProbeProfile.MinWorkingPerService && !DeviceProfile.IsTelevision)
            {
                missing.Add(NodeStore.QuickService.Telegram);
            }

            if (serviceCounts.Discord < ProbeProfile.MinWorkingPerService && !DeviceProfile.IsTelevision)
            {
                missing.Add(NodeStore.QuickService.Discord);
            }

            if (serviceCounts.Universal < ProbeProfile.MinWorkingPerService)
            {
                missing.Add(NodeStore.QuickService.Universal);
            }

            if (missing.Count > 0 && !ProbeClient.IsRunning && !TunnelService.IsBypassMode)
            {
                var focus = missing[(int)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute) % missing.Count];
                var found = await ProbeClient
                    .EnsureServiceNodeAsync(focus, 1, CancellationToken.None)
                    .ConfigureAwait(false);
                AppLog.Write("probe", found is null
                    ? $"{focus}: рабочих серверов меньше {ProbeProfile.MinWorkingPerService}, поиск продолжится"
                    : $"{focus}: рабочий сервер найден автоматически");
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Фоновая проверка в :probe не удалась", exception);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
            MemoryDiagnostics.Log("такт фоновой проверки");
        }
    }
}
