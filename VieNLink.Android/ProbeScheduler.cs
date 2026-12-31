namespace VieNLink.Mobile;

/// <summary>
/// Фоновая проверка серверов: такт раз в минуту на экране (в покое — раз в 10 минут).
/// Рабочие серверы перепроверяются каждые 10 минут (allWorking, все службы без 18 доменов),
/// поиск новых идёт отдельно и при нехватке рабочих работает и в фоне. Основной туннель
/// не трогается: проверка идёт в отдельном процессе :probe.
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
    private static volatile bool _active;
    private static DateTime _lastSearchUtc = DateTime.MinValue;
    private static DateTime _lastRecheckUtc = DateTime.MinValue;
    private static DateTime _lastHiddenCheckUtc = DateTime.MinValue;
    private static DateTime _lastServiceSearchUtc = DateTime.MinValue;
    private static TimeSpan _searchBackoff = TimeSpan.Zero;
    private static int _searchNow;
    private static int _busy;

    /// <summary>Искать новые серверы в ближайшем такте (например, сразу после обновления источников).</summary>
    public static void RequestSearchNow() => Interlocked.Exchange(ref _searchNow, 1);

    /// <summary>
    /// Пользователь только что перепроверил рабочие серверы вручную: не запускаем
    /// автоматическую перепроверку рабочих сразу следом (счётчик не должен прыгать
    /// «35 → 32 → 35»); следующая плановая — через обычные 10 минут.
    /// </summary>
    public static void NotifyManualWorkingCheck() => _lastRecheckUtc = DateTime.UtcNow;

    public static void Start(Android.Content.Context context)
    {
        // На ТВ фонового поиска и проверки нет вообще: рабочие серверы приходят с ПК
        // и телефона по LAN (раз в час и вручную), остальное — только по кнопкам.
        if (DeviceProfile.IsTelevision)
        {
            return;
        }

        if (IsProbeProcess() || SettingsStore.Current.AutomationPaused)
        {
            return;
        }

        if (_timer is not null)
        {
            // Планировщик уже работает (например, после возврата в приложение или
            // по будильнику рабочих). Не перепланируем его каждый раз — иначе
            // частые возвраты в приложение сдвигали бы 10-минутный такт и
            // перепроверка рабочих не наступала бы вовсе. Будим через 2 секунды
            // только когда перепроверка действительно просрочена (срок истёк или
            // в кэше есть устаревшие старше 30 минут).
            if (_active &&
                (DateTime.UtcNow - _lastRecheckUtc >= ProbeProfile.RecheckInterval ||
                 NodeStore.HasStaleWorking()))
            {
                Schedule(context, TimeSpan.FromSeconds(2));
            }

            return;
        }

        // Первый такт через 2 секунды: после запуска счётчики должны наполниться
        // свежими проверками, а не показывать ноль до первой минуты. В первом такте
        // при нехватке рабочих сразу ищем новые серверы, при достатке — отсчитываем
        // обычный интервал от первого такта (список остаётся по прошлой проверке).
        _lastSearchUtc = DateTime.MinValue;
        Interlocked.Exchange(ref _searchNow, 0);
        _active = true;
        // Один таймер на один такт: следующий такт планируется в конце текущего
        // (1 мин при включённом экране, 15 мин при погашенном). Раньше периодический
        // таймер будил процесс каждую минуту даже в фоне.
        Schedule(context, TimeSpan.FromSeconds(2));
        AppLog.Write("probe",
            $"Фоновая проверка серверов запущена (такт {TickInterval.TotalMinutes:0} мин, " +
            $"в покое {ProbeProfile.TickIntervalIdle.TotalMinutes:0} мин, " +
            $"рабочие — каждые {ProbeProfile.RecheckInterval.TotalMinutes:0} мин)");

        // Результаты, записанные :probe перед тем, как основной процесс убили,
        // применяем при старте: фоновая работа не должна пропадать.
        _ = Task.Run(ProbeClient.ApplyPendingResults);
    }

    /// <summary>Останавливает фоновую проверку (кнопка «Остановить всю автоматику»).</summary>
    public static void Stop()
    {
        _active = false;
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>Планирует один такт через указанную задержку (перепечатывает прошлый таймер).</summary>
    private static void Schedule(Android.Content.Context context, TimeSpan delay)
    {
        _timer?.Dispose();
        _timer = new Timer(_ => Tick(context), null, delay, Timeout.InfiniteTimeSpan);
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

        var tickStartedUtc = DateTime.UtcNow;
        var followUpRecheck = false;
        var power = (Android.OS.PowerManager?)context.GetSystemService(Android.Content.Context.PowerService);
        var interactive = power?.IsInteractive ?? true;
        var powerSave = power?.IsPowerSaveMode ?? true;

        try
        {
            if (!IsProbeProcess())
            {
                // Реагируем на переключатель LAN-обмена и паузу автоматики.
                LanSyncHost.SyncState(context);
            }

            if (IsProbeProcess() || ProbeClient.IsRunning ||
                ProbeClient.IsPaused || ProbeClient.IsManualRun || SettingsStore.Current.AutomationPaused ||
                powerSave)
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

            // При погашенном экране тяжёлые работы (поиск новых, тестовый VPN отсева,
            // добор квот) не запускаем — телефон не будим и не тратим батарею.
            // Но лёгкая перепроверка рабочих идёт и в фоне: иначе за ночь кэш
            // устаревает и на входе в приложение счётчики показывают уже мёртвые
            // серверы (жалоба 25.12.2026, см. ниже ветку recheck).
            // Тестовый VPN для проверки отсева — самая дорогая операция: только при
            // включённом экране (внутри RunAsync тоже есть эта проверка).
            if (interactive && !ProbeClient.IsManualRun && !ProbeClient.IsRunning)
            {
                await RejectedBootCheckService.RunAsync(context).ConfigureAwait(false);
            }

            // VPN или TUN-обход активен — тяжёлый поиск реже, чтобы не мешать просмотру.
            var vpnActive = TunnelService.State == TunnelState.Running;

            var counts = NodeStore.Summary();
            // На ТВ Telegram и Discord не проверяются, поэтому их нулевые счётчики
            // не должны делать quotaMissing истинным и гонять поиск каждую минуту.
            bool QuotaMissing((int Total, int Working, int Universal, int Youtube, int Telegram, int Discord) c) =>
                c.Working < ProbeProfile.MinWorking ||
                c.Youtube < ProbeProfile.MinWorkingPerService ||
                (!DeviceProfile.IsTelevision && c.Telegram < ProbeProfile.MinWorkingPerService) ||
                (!DeviceProfile.IsTelevision && c.Discord < ProbeProfile.MinWorkingPerService) ||
                c.Universal < ProbeProfile.MinWorkingPerService;
            var quotaMissing = QuotaMissing(counts);

            // Поиск новых серверов — реже; в остальные минуты только освежаем счётчики
            // рабочих. При активном VPN (пользователь смотрит видео) тяжёлый поиск
            // тоже реже — раз в 10 минут. Если партии подряд не дают рабочих
            // (квота не набрана), интервал растёт до 30 мин.
            var now = DateTime.UtcNow;
            var interval = quotaMissing ? SearchIntervalWhenFew : SearchInterval;
            if (vpnActive && interval < TimeSpan.FromMinutes(10))
            {
                interval = TimeSpan.FromMinutes(10);
            }

            interval += _searchBackoff;
            var firstSearch = _lastSearchUtc == DateTime.MinValue;
            // Пока в кэше есть устаревшие (старше 30 минут) ранее рабочие серверы,
            // первым делом перепроверяем их, а не ищем новые. Приоритет устаревших
            // действует и при активном VPN, и при погашенном экране: :probe — отдельный
            // процесс и туннель не трогает.
            var staleRecheck = NodeStore.HasStaleWorking();
            // При погашенном экране тяжёлый поиск запускаем только при нехватке
            // рабочих серверов — чтобы всегда был живой запас, а не только проверка
            // старых (31.12.2026). Тестовый VPN отсева остаётся только для включённого
            // экрана; добор квот сервисов работает и в фоне.
            var searchAllowed = interactive || quotaMissing;
            // Атомарно забираем запрос: RequestSearchNow из Maintenance между чтением
            // и сбросом не должен теряться. Если сейчас поиск не разрешён (экран
            // погашен и квота набрана) или идёт перепроверка устаревших — запрос не
            // забираем, он выполнится следующим подходящим тактом.
            var requested = searchAllowed && !staleRecheck &&
                            Interlocked.Exchange(ref _searchNow, 0) == 1;
            if (requested)
            {
                _searchBackoff = TimeSpan.Zero;
            }

            var searchDue = searchAllowed && !staleRecheck &&
                            (requested ||
                             (firstSearch ? quotaMissing : now - _lastSearchUtc >= interval));
            // Перепроверка рабочих: без полного списка 18 доменов, но все службы
            // (чтобы ранее отмеченные false перепроверялись), поэтому идёт и при
            // погашенном экране, и при активном VPN. По просьбе владельца
            // (31.12.2026) — каждые 10 минут; проход берёт всех рабочих (allWorking),
            // от самых старых по проверке.
            var recheckDueAtStart = staleRecheck ||
                                    now - _lastRecheckUtc >= ProbeProfile.RecheckInterval;
            if (!searchDue)
            {
                if (firstSearch && searchAllowed && !staleRecheck)
                {
                    // Квота набрана: обычный интервал отсчитываем от первого такта.
                    // После отложенного из-за устаревших рабочих поиска первый такт
                    // не засчитываем: поиск должен пойти сразу, как только они
                    // перепроверены (если квоты всё ещё не хватает).
                    _lastSearchUtc = now;
                }

                if (recheckDueAtStart)
                {
                    _lastRecheckUtc = now;
                    // Пока идут партии перепроверки рабочих, стартовое окно показа
                    // кэша продлевается: иначе при 97 старых рабочих и партии 20
                    // окно истекало после 3-й партии и оставшиеся выпадали из
                    // счётчиков, хотя их ещё не успели проверить.
                    NodeStore.ExtendStartupGrace();
                    var recheck = await ProbeClient
                        .RunBatchAsync(
                            RecheckBatch,
                            CancellationToken.None,
                            workingOnly: true)
                        .ConfigureAwait(false);
                    if (recheck.Tested > 0)
                    {
                        // Продлеваем окно после партии (она может занять минуты),
                        // пока остались устаревшие рабочие, и снимаем его, только когда
                        // все они перепроверены или получили провал: счётчики не должны
                        // обрываться до проверенной части.
                        NodeStore.ExtendStartupGrace();
                        NodeStore.EndStartupGraceIfNoStale();
                        followUpRecheck = NodeStore.HasStaleWorking();
                        if (followUpRecheck)
                        {
                            // Остались устаревшие (рабочих больше партии) — следующую
                            // партию не ждём 10 минут: иначе они выпадут из счётчиков.
                            NodeStore.ExtendStartupGrace();
                        }

                        AppLog.Write("probe",
                            $"Перепроверка рабочих ({(interactive ? "экран включён" : "фон")}" +
                            $"{(vpnActive ? ", VPN" : string.Empty)}): проверено {recheck.Tested}, " +
                            $"подтверждено {recheck.Working}");
                    }
                    else if (recheck.Error == ProbeClient.NothingToCheckError)
                    {
                        // Перепроверять нечего: все рабочие уже свежие — окно показа
                        // старого кэша больше не нужно, дальше обычное правило 30 минут.
                        NodeStore.EndStartupGrace();
                    }
                    else if (recheck.Error is not null && recheck.Error != ProbeClient.BusyError)
                    {
                        AppLog.Write("probe", "Перепроверка рабочих не удалась: " + recheck.Error);
                    }

                    if (recheck.Tested == 0 && recheck.Error is not null &&
                        recheck.Error != ProbeClient.NothingToCheckError)
                    {
                        // :probe занят/ошибка сети: не ждём 5 минут до следующей попытки,
                        // иначе стартовое окно истечёт раньше, чем рабочие перепроверятся.
                        _lastRecheckUtc = DateTime.MinValue;
                    }

                    // Скрытые серверы (не прошли первую проверку): в рабочий список не
                    // входят, перепроверяются отдельно в :probe — не чаще раза в 10 минут,
                    // лёгкой партией. Открывшиеся возвращаются в рабочие.
                    if (DateTime.UtcNow - _lastHiddenCheckUtc >= ProbeProfile.RecheckIntervalIdle &&
                        !ProbeClient.IsManualRun && !ProbeClient.IsRunning)
                    {
                        _lastHiddenCheckUtc = DateTime.UtcNow;
                        var hidden = await ProbeClient
                            .RunHiddenBatchAsync(HiddenNodeStore.RecheckBatch, CancellationToken.None)
                            .ConfigureAwait(false);
                        if (hidden is { Tested: > 0 })
                        {
                            AppLog.Write("probe",
                                $"Скрытая перепроверка: проверено {hidden.Tested}, " +
                                $"вернулось в рабочие {hidden.Working}");
                        }
                    }
                }

                return;
            }

            if (recheckDueAtStart)
            {
                // Поиск новых серверов занял этот такт, но перепроверку рабочих
                // нельзя откладывать до следующего 10-минутного окна: после поиска
                // будим её через минуту (и продлеваем окно показа кэша).
                followUpRecheck = true;
                NodeStore.ExtendStartupGrace();
            }

            // Приоритет источникам, которые уже давали рабочих: для них до 10 слотов
            // на партию, для «пустых» — 3. Раньше счёт источников сюда не передавался.
            var sourceScores = NodeStore.WorkingBySource();
            var summary = await ProbeClient.RunBatchAsync(
                    max: ProbeProfile.SearchBatch,
                    cancellationToken: CancellationToken.None,
                    newOnly: true,
                    sourceScore: node => NodeFailover.BestSourceScore(sourceScores, node.SourceName),
                    // В фоне не считаем 18 доменов у каждого нового сервера — это
                    // главная тяжесть партии, а для работы кнопок нужны флаги сервисов.
                    fullDomains: interactive)
                .ConfigureAwait(false);
            if (summary.Error is not null)
            {
                // Любая ошибка поиска (:probe занят, таймаут, нет сети) не должна
                // сдвигать окно на 10 минут при полной квоте: повторяем в следующем
                // такте, не дожидаясь следующего окна (но не при погашенном экране).
                if (interactive)
                {
                    Interlocked.Exchange(ref _searchNow, 1);
                }
                else
                {
                    _lastSearchUtc = now;
                }
            }
            else
            {
                _lastSearchUtc = now;
                // Сбрасываем backoff только когда квота реально набрана: пара найденных
                // серверов при пустой квоте не повод снова искать каждые 10 минут.
                if (summary.Working > 0 && !QuotaMissing(NodeStore.Summary()))
                {
                    _searchBackoff = TimeSpan.Zero;
                }
                else
                {
                    // Пустая партия или квота всё ещё не набрана: не долбим сеть каждые 5 минут.
                    _searchBackoff = _searchBackoff == TimeSpan.Zero
                        ? TimeSpan.FromMinutes(5)
                        : TimeSpan.FromTicks(Math.Min(_searchBackoff.Ticks * 2,
                            ProbeProfile.SearchBackoffMax.Ticks));
                    AppLog.Write("probe",
                        $"Новых рабочих нет или квота не набрана — следующий поиск не раньше чем через " +
                        $"{(interval + _searchBackoff).TotalMinutes:0} мин");
                }
            }

            if (summary.Tested > 0)
            {
                AppLog.Write("probe",
                    $"Фон :probe: новых проверено {summary.Tested}, рабочих {summary.Working}, " +
                    $"лучший открывает доменов {summary.BestDomains}");
            }

            // Рабочих серверов должно быть не меньше квоты: пока их мало, проверяем
            // одну партию. :probe идёт в отдельном процессе и активному VPN не мешает,
            // поэтому добор работает и при подключённом VPN, и в фоне.
            if (NodeStore.Summary().Working < ProbeProfile.MinWorking)
            {
                var quotaBatch = interactive
                    ? NodeTester.MaxBatch
                    : Math.Min(NodeTester.MaxBatch, 100);
                var working = await ProbeClient
                    .EnsureWorkingQuotaAsync(1, quotaBatch, CancellationToken.None,
                        fullDomains: interactive)
                    .ConfigureAwait(false);
                AppLog.Write("probe",
                    $"Минимум рабочих серверов: {working} (минимум {ProbeProfile.MinWorking})");
            }

            // Кнопки сервисов должны иметь живые серверы: если для YouTube, Telegram,
            // Discord или универсального доступа меньше квоты, ищем под этот сервис,
            // но не чаще раза в 10 минут — в том числе при VPN и в фоне.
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

            if (missing.Count > 0 &&
                now - _lastServiceSearchUtc >= TimeSpan.FromMinutes(10) &&
                !ProbeClient.IsRunning)
            {
                _lastServiceSearchUtc = now;
                // Сервис, выбранный пользователем последним (кнопка/автоподключение),
                // приоритетнее остальных: именно к нему он хочет быстро подключиться.
                var preferredService = TunnelService.PreferredService;
                var focus = missing.Contains(preferredService)
                    ? preferredService
                    : missing[(int)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute) % missing.Count];
                var found = await ProbeClient
                    .EnsureServiceNodeAsync(focus, 1, CancellationToken.None,
                        fullDomains: interactive)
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
            // Следующий такт: раз в минуту при включённом экране и раз в 10 минут
            // в покое. Период считается от начала такта, а не от конца: длинная
            // партия не сдвигает 10-минутный ритм перепроверки рабочих. Если после
            // партии остались устаревшие рабочие — будим следующую партию через
            // минуту, чтобы они не выпали из счётчиков. При выключенной автоматике/
            // остановке таймер не возобновляем.
            if (_active)
            {
                var period = interactive ? TickInterval : ProbeProfile.TickIntervalIdle;
                var next = period - (DateTime.UtcNow - tickStartedUtc);
                if (next < TimeSpan.FromSeconds(5))
                {
                    next = TimeSpan.FromSeconds(5);
                }

                if (followUpRecheck && next > TimeSpan.FromMinutes(1))
                {
                    next = TimeSpan.FromMinutes(1);
                }

                Schedule(context, next);
            }
        }
    }
}
