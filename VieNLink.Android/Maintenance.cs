using Android.App;
using Android.Content;

namespace VieNLink.Mobile;

/// <summary>
/// Автономное обслуживание без открытого окна: обновление устаревших источников,
/// сбор MTProto-прокси через RSS и удаление просроченных записей. Запускается
/// неточным будильником раз в 30 минут — Android сам решает, когда дать процессу время.
/// </summary>
internal static class Maintenance
{
    private const int RequestCode = 4101;
    private const int WorkingRequestCode = 4102;

    /// <summary>Действие будильника «проверить рабочие серверы» (каждые 10 минут).</summary>
    public const string WorkingRecheckAction = "com.vienlink.app.WORKING_RECHECK";

    private const string MaintenanceAction = "com.vienlink.app.MAINTENANCE";

    /// <summary>Сколько партий по 80 серверов проверять за проход, пока нет сервера для YouTube.
    /// Одна (было 3): обслуживание не должно гонять сотни серверов за один будильник.</summary>
    private const int MaintenanceYouTubeBatches = 1;

    /// <summary>Сколько серверов проверять сразу после первого заполнения списка.</summary>
    private static int StartupProbeBatch => ProbeProfile.StartupBatch;

    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static void EnsureScheduled(Context context)
    {
        try
        {
            if (SettingsStore.Current.AutomationPaused)
            {
                return;
            }

            var alarm = (AlarmManager?)context.GetSystemService(Context.AlarmService);
            if (alarm is null)
            {
                return;
            }

            var intent = new Intent(context, typeof(MaintenanceReceiver))
                .SetAction(MaintenanceAction);
            var pending = PendingIntent.GetBroadcast(
                context, RequestCode, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            if (pending is null)
            {
                return;
            }

            // Один будильник на 60 минут вместо SetInexactRepeating, без RTC_WAKEUP:
            // телефон не будим принудительно (в Doze сработает при ближайшем пробуждении),
            // а следующий ставится при каждом запуске приёмника — цепочка не рвётся,
            // даже если процесс убьют посередине работы.
            var minutes = ProbeProfile.MaintenanceIntervalMinutes;
            var trigger = Java.Lang.JavaSystem.CurrentTimeMillis() + minutes * 60_000L;
            alarm.SetAndAllowWhileIdle(AlarmType.Rtc, trigger, pending);
            AppLog.Write("maintenance", $"Следующее фоновое обслуживание через {minutes} минут");

            // Отдельная лёгкая цепочка: перепроверка рабочих серверов каждые
            // 10 минут, даже если процесс выгружен (31.12.2026, по просьбе владельца).
            EnsureWorkingRecheckScheduled(context);
        }
        catch (Exception exception)
        {
            AppLog.Write("maintenance", "Не удалось запланировать обслуживание", exception);
        }
    }

    /// <summary>
    /// Будильник фоновой перепроверки рабочих серверов каждые 10 минут. Ставится
    /// цепочкой: следующий — в начале обработки текущего, чтобы цепочка не рвалась,
    /// даже если процесс убьют во время проверки. На ТВ фоновой проверки нет.
    /// </summary>
    public static void EnsureWorkingRecheckScheduled(Context context)
    {
        try
        {
            if (DeviceProfile.IsTelevision)
            {
                return;
            }

            var alarm = (AlarmManager?)context.GetSystemService(Context.AlarmService);
            if (alarm is null)
            {
                return;
            }

            var intent = new Intent(context, typeof(MaintenanceReceiver))
                .SetAction(WorkingRecheckAction);
            var pending = PendingIntent.GetBroadcast(
                context, WorkingRequestCode, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            if (pending is null)
            {
                return;
            }

            var minutes = ProbeProfile.WorkingRecheckAlarmMinutes;
            var trigger = Java.Lang.JavaSystem.CurrentTimeMillis() + minutes * 60_000L;
            // RtcWakeup + AllowWhileIdle: в Doze будильник срабатывает не чаще раза
            // в ~9 минут; для 10-минутной перепроверки рабочих это подходит и не
            // требует разрешения на точные будильники.
            alarm.SetAndAllowWhileIdle(AlarmType.RtcWakeup, trigger, pending);
        }
        catch (Exception exception)
        {
            AppLog.Write("maintenance", "Не удалось запланировать проверку рабочих серверов", exception);
        }
    }

    public static void Cancel(Context context)
    {
        try
        {
            var alarm = (AlarmManager?)context.GetSystemService(Context.AlarmService);
            if (alarm is null)
            {
                return;
            }

            var intent = new Intent(context, typeof(MaintenanceReceiver))
                .SetAction(MaintenanceAction);
            var pending = PendingIntent.GetBroadcast(
                context, RequestCode, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            if (pending is not null)
            {
                alarm.Cancel(pending);
            }

            var workingIntent = new Intent(context, typeof(MaintenanceReceiver))
                .SetAction(WorkingRecheckAction);
            var workingPending = PendingIntent.GetBroadcast(
                context, WorkingRequestCode, workingIntent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            if (workingPending is not null)
            {
                alarm.Cancel(workingPending);
            }
        }
        catch (Exception)
        {
            // Отмена не критична: будильник просто не сработает.
        }
    }

    /// <summary>Один проход обслуживания. Ошибки журналируются, но не прерывают остальные шаги.</summary>
    public static async Task RunAsync(Context context, CancellationToken cancellationToken = default)
    {
        if (SettingsStore.Current.AutomationPaused)
        {
            return;
        }

        if (!await Gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            // Перед работами уточняем тип сети: от него зависит окно перепроверки.
            NetworkPresets.SyncProfile(context);
            await Task.Run(NodeStore.EnsureLoaded, cancellationToken).ConfigureAwait(false);

            // Журналы и служебные файлы живут не дольше 72 часов: stderr ядра и
            // промежуточные файлы :probe иначе копятся месяцами и занимают место.
            try
            {
                AppLog.DeleteOldFiles();
                var filesDir = Application.Context.FilesDir?.AbsolutePath;
                if (!string.IsNullOrEmpty(filesDir))
                {
                    AppLog.CleanupFile(Path.Combine(filesDir, "core-stderr.log"));
                }

                AppLog.CleanupFile(ProbeProtocol.RequestPath);
                AppLog.CleanupFile(ProbeProtocol.ResultPath);
                AppLog.CleanupFile(ProbeProtocol.ProgressPath);
                AppLog.CleanupFile(ProbeProtocol.LivePath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLog.Write("maintenance", "Не удалось очистить старые журналы", exception);
            }

            if (DeviceProfile.IsTelevision)
            {
                // ТВ не собирает серверы из интернета, не ищет новые источники и не
                // проверяет серверы в фоне: только LAN-обмен (раз в час/вручную) и
                // редкая проверка обновления приложения.
                try
                {
                    await UpdateCenter.CheckInBackgroundAsync(context).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    AppLog.Write("maintenance", "Проверка обновления не удалась", exception);
                }

                LanSyncHost.SyncState(context);
                return;
            }

            // Экран погашен: тяжёлые работы (обновление источников, MTProto, автопоиск,
            // тестовый VPN отсева, добор квот) не запускаем, но лёгкую перепроверку
            // рабочих делаем — иначе за ночь кэш устаревает и на входе в приложение
            // счётчики показывают уже мёртвые серверы (жалоба 25.12.2026).
            // При энергосбережении не проверяем: пользователь сам просит экономить.
            var power = (Android.OS.PowerManager?)Application.Context.GetSystemService(Context.PowerService);
            var powerSave = power?.IsPowerSaveMode == true;
            if (power is not null && !power.IsInteractive)
            {
                if (!powerSave)
                {
                    // Экран погашен, но перепроверка рабочих идёт: продлеваем
                    // стартовое окно, чтобы после включения экрана (OnResume
                    // снова включает окно) и во время проверки ранее рабочие
                    // не выпадали из счётчиков до своей очереди.
                    await RecheckWorkingCoreAsync(cancellationToken, "Экран погашен — перепроверка рабочих")
                        .ConfigureAwait(false);
                }
                else
                {
                    AppLog.Write("maintenance", "Экран погашен — фоновое обслуживание ограничено");
                }

                return;
            }

            // База параметров обхода: раз в сутки подтягиваем обновлённую из репозитория,
            // чтобы новые операторы появлялись без выпуска версии. Ошибки не мешают работе.
            try
            {
                await ProviderPresetStore.RefreshRemoteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                AppLog.Write("presets", "Обновление базы операторов не удалось", exception);
            }

            // Отправка подборок — только если пользователь поставил галочку согласия.
            if (ProviderPresetShare.Enabled)
            {
                try
                {
                    await ProviderPresetShare.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    AppLog.Write("presets", "Отправка подборок не удалась", exception);
                }
            }

            // Сначала применяем результаты, которые :probe успел записать до прошлой
            // остановки процесса — иначе работа в фоне пропадала бы молча.
            await Task.Run(ProbeClient.ApplyPendingResults, cancellationToken).ConfigureAwait(false);

            // Проверка новой версии на GitHub: раз в 6 часов, без загрузки APK.
            try
            {
                await UpdateCenter.CheckInBackgroundAsync(context).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                AppLog.Write("maintenance", "Проверка обновления не удалась", exception);
            }

            var settings = NodeStore.Settings;
            var android = AndroidSettingsStore.Current;
            var now = DateTime.UtcNow;
            var emptyList = NodeStore.Nodes.Count == 0;
            var counts = NodeStore.Summary();
            // Живых серверов мало (не набрана квота) — списки обновляем чаще: бесплатные
            // серверы вымирают, и старый список уже не даёт рабочих адресов.
            var poorList = !emptyList &&
                           (counts.Working < ProbeProfile.MinWorking ||
                            counts.Youtube < ProbeProfile.MinWorkingPerService ||
                            (!DeviceProfile.IsTelevision &&
                             (counts.Telegram < ProbeProfile.MinWorkingPerService ||
                              counts.Discord < ProbeProfile.MinWorkingPerService)) ||
                            counts.Universal < ProbeProfile.MinWorkingPerService);

            var sourceInterval = settings.AutoRefreshMinutes > 0
                ? TimeSpan.FromMinutes(Math.Clamp(settings.AutoRefreshMinutes, 15, 1440))
                : TimeSpan.FromHours(Math.Clamp(settings.AutoUpdateHours, 1, 168));
            if (poorList)
            {
                sourceInterval = ProbeProfile.SourceRefreshWhenFew;
            }

            if (settings.AutoCollectServers &&
                (emptyList || now - android.LastSourceRefreshUtc >= sourceInterval))
            {
                try
                {
                    await NodeStore.RefreshAsync(null, cancellationToken).ConfigureAwait(false);
                    android.LastSourceRefreshUtc = DateTime.UtcNow;
                    AndroidSettingsStore.Save();
                    // В источниках появились новые серверы — ищем их в ближайшем такте,
                    // не дожидаясь 2–10 минут следующего окна поиска.
                    ProbeScheduler.RequestSearchNow();
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    AppLog.Write("maintenance", "Фоновое обновление источников не удалось", exception);
                }
            }

            // Первый запуск (или список вычистили): не ждём двухминутного тика,
            // сразу проверяем партии, пока не наберём минимум рабочих серверов.
            if (emptyList && settings.IdleTestEnabled && android.AutoProbe && !powerSave &&
                !TunnelService.IsBypassMode && NodeStore.Nodes.Count > 0 &&
                !ProbeClient.IsManualRun && !ProbeClient.IsPaused)
            {
                try
                {
                    var working = await ProbeClient
                        .EnsureWorkingQuotaAsync(3, StartupProbeBatch, cancellationToken)
                        .ConfigureAwait(false);
                    AppLog.Write("maintenance",
                        $"Стартовая проверка: рабочих {working} (минимум {ProbeProfile.MinWorking})");
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    AppLog.Write("maintenance", "Стартовая проверка серверов не удалась", exception);
                }
            }

            var discoveryDue = now - settings.LastDiscoveryUtc >=
                TimeSpan.FromHours(Math.Clamp(settings.AutoDiscoverHours, 1, 168));
            if (!discoveryDue && emptyList &&
                now - settings.LastDiscoveryUtc >= TimeSpan.FromMinutes(30))
            {
                // Пустой список: пробуем искать источники чаще, чем раз в сутки.
                discoveryDue = true;
            }

            if (settings.AutoDiscoverSources && discoveryDue)
            {
                try
                {
                    var discovery = await SourceDiscoveryService.DiscoverAsync(
                        NodeStore.SnapshotSources(), null, cancellationToken,
                        settings.SourceFreshnessHours,
                        includeWeb: !DeviceProfile.IsTelevision).ConfigureAwait(false);
                    var added = NodeStore.AddDiscovered(discovery, settings.AutoCollectServers);
                    var mtproto = MtProtoStore.AddDiscovered(discovery.MtProto);
                    settings.LastDiscoveryUtc = DateTime.UtcNow;
                    SettingsStore.Save();
                    AppLog.Write("maintenance",
                        $"Автопоиск источников: новых {added}, серверов {discovery.Nodes.Count}, MTProto {mtproto}");
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    AppLog.Write("maintenance", "Автопоиск источников не удался", exception);
                }
            }

            if (android.AutoMtProto && !DeviceProfile.IsTelevision)
            {
                var shouldCollect = now - android.LastMtProtoCollectUtc >=
                                    TimeSpan.FromMinutes(
                                        MtProtoStore.WorkingCount < MtProtoSchedule.MinWorking
                                            ? MtProtoSchedule.CollectMinutesWhenFew
                                            : MtProtoSchedule.CollectMinutes) ||
                                    MtProtoStore.Snapshot().Count == 0;
                if (shouldCollect)
                {
                    try
                    {
                        await MtProtoStore.CollectAsync(null, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        AppLog.Write("maintenance", "Фоновый сбор MTProto не удался", exception);
                    }
                }

                // Нет ни одного проверенного прокси — проверяем, не дожидаясь интервала.
                var needTest = now - android.LastMtProtoTestUtc >=
                                   TimeSpan.FromMinutes(MtProtoSchedule.WorkingRecheckMinutes) ||
                               MtProtoStore.WorkingCount == 0;
                if (needTest)
                {
                    try
                    {
                        await MtProtoStore.TestAsync(null, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        AppLog.Write("maintenance", "Фоновая проверка MTProto не удалась", exception);
                    }
                }
            }

            MtProtoStore.Prune();

            if (android.AutoProbe && settings.IdleTestEnabled && !powerSave && !TunnelService.IsBypassMode &&
                !ProbeClient.IsPaused && !ProbeClient.IsManualRun)
            {
                try
                {
                    // Стартовой перепроверки всех рабочих нет: минимум рабочих добираем
                    // сразу, а не ждём, пока поиск новых вытеснит последние результаты.
                    // Одна партия за будильник (было до трёх): меньше FGS и CPU в фоне.
                    var working = await ProbeClient
                        .EnsureWorkingQuotaAsync(1, NodeTester.MaxBatch, cancellationToken)
                        .ConfigureAwait(false);
                    AppLog.Write("maintenance",
                        $"Фоновая проверка: рабочих {working} (минимум {ProbeProfile.MinWorking})");
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    AppLog.Write("maintenance", "Фоновая проверка серверов не удалась", exception);
                }

                // YouTube-сервера нет — проверяем партии дальше, чтобы кнопка YouTube
                // не осталась без живого сервера. Основная причина: бесплатные серверы умирают.
                if (NodeStore.PickForService(NodeStore.QuickService.YouTube) is null)
                {
                    try
                    {
                        var youtube = await ProbeClient
                            .EnsureServiceNodeAsync(NodeStore.QuickService.YouTube, MaintenanceYouTubeBatches,
                                cancellationToken)
                            .ConfigureAwait(false);
                        AppLog.Write("maintenance", youtube is null
                            ? "YouTube: рабочего сервера пока нет, проверка продолжится в фоне"
                            : "YouTube: рабочий сервер найден автоматически");
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        AppLog.Write("maintenance", "Автопоиск сервера для YouTube не удался", exception);
                    }
                }
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Лёгкая фоновая перепроверка рабочих серверов по будильнику (каждые 10 минут)
    /// или из обслуживания при погашенном экране. Полное обслуживание (источники,
    /// MTProto, автопоиск) не запускает — только обновляет рабочие серверы.
    /// </summary>
    public static async Task RunWorkingRecheckAsync(
        Context context, CancellationToken cancellationToken = default)
    {
        if (DeviceProfile.IsTelevision || SettingsStore.Current.AutomationPaused)
        {
            return;
        }

        if (!await Gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            NetworkPresets.SyncProfile(context);
            await Task.Run(NodeStore.EnsureLoaded, cancellationToken).ConfigureAwait(false);
            await Task.Run(ProbeClient.ApplyPendingResults, cancellationToken).ConfigureAwait(false);
            var power = (Android.OS.PowerManager?)context.GetSystemService(Context.PowerService);
            if (power?.IsPowerSaveMode == true)
            {
                return;
            }

            await RecheckWorkingCoreAsync(cancellationToken, "Фоновая проверка рабочих")
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Отмена при сворачивании/паузе автоматики — не ошибка.
        }
        catch (Exception exception)
        {
            AppLog.Write("maintenance", "Фоновая проверка рабочих не удалась", exception);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Общая часть перепроверки рабочих (вызывается под <see cref="Gate"/>).</summary>
    private static async Task RecheckWorkingCoreAsync(CancellationToken cancellationToken, string logPrefix)
    {
        var android = AndroidSettingsStore.Current;
        var settings = NodeStore.Settings;
        if (!android.AutoProbe || !settings.IdleTestEnabled || TunnelService.IsBypassMode ||
            ProbeClient.IsPaused || ProbeClient.IsManualRun || NodeStore.Nodes.Count == 0)
        {
            AppLog.Write("maintenance", $"{logPrefix}: фоновое обслуживание ограничено");
            return;
        }

        try
        {
            NodeStore.ExtendStartupGrace();
            // allWorking: фоновая перепроверка по расписанию касается всех рабочих
            // серверов (от старых к новым), а не только тех, у кого истекло окно:
            // при 10-минутном такте все должны подтверждаться за один проход.
            var recheck = await ProbeClient.RunBatchAsync(
                    ProbeProfile.RecheckBatch,
                    cancellationToken,
                    workingOnly: true,
                    allWorking: true)
                .ConfigureAwait(false);
            if (recheck.Tested > 0)
            {
                // Пока остались устаревшие рабочие, окно показа кэша
                // продлеваем, иначе после партии оно истечёт до следующей.
                NodeStore.ExtendStartupGrace();
                NodeStore.EndStartupGraceIfNoStale();
            }

            AppLog.Write("maintenance",
                recheck.Tested > 0
                    ? $"{logPrefix}: проверено {recheck.Tested}, подтверждено {recheck.Working}"
                    : $"{logPrefix} ограничено ({recheck.Error ?? "проверять нечего"})");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AppLog.Write("maintenance", "Фоновая перепроверка рабочих не удалась", exception);
        }
    }
}

[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class MaintenanceReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null)
        {
            return;
        }

        // В OnReceive нельзя читать настройки, планировать будильник и тем более
        // запускать обслуживание: это главный поток, а полный проход (источники,
        // MTProto, пробная партия) идёт дольше лимита broadcast. Из-за этого система
        // показывала ANR «Broadcast of Intent … MAINTENANCE», и приложение зависало
        // после возврата из фона. Приёмник сразу уходит, работа — в фоне.
        var appContext = context.ApplicationContext;
        var workingOnly = string.Equals(
            intent?.Action, Maintenance.WorkingRecheckAction, StringComparison.Ordinal);
        _ = Task.Run(async () =>
        {
            try
            {
                if (SettingsStore.Current.AutomationPaused)
                {
                    // Автоматика выключена пользователем: не будим процесс
                    // и не ставим следующий будильник.
                    return;
                }

                if (workingOnly)
                {
                    // Следующий будильник рабочих ставим сразу: если процесс убьют
                    // во время проверки, цепочка каждые 10 минут не оборвётся.
                    Maintenance.EnsureWorkingRecheckScheduled(appContext);
                    // Планировщик в этом же процессе продолжит такты; при выгруженном
                    // процессе его запускает Application.OnCreate, а текущая партия
                    // выполняется сразу, не дожидаясь управляемого таймера.
                    ProbeScheduler.Start(appContext);
                    await Maintenance.RunWorkingRecheckAsync(appContext).ConfigureAwait(false);
                    LanSyncHost.SyncState(appContext);
                    return;
                }

                // Следующий будильник ставим сразу: если процесс убьют во время
                // долгой проверки, цепочка обслуживания продолжится.
                Maintenance.EnsureScheduled(appContext);
                await Maintenance.RunAsync(appContext).ConfigureAwait(false);
                // Периодический будильник (раз в ~30 минут) заодно возобновляет LAN-обмен,
                // если процесс после загрузки/смены сети уже успели выгрузить.
                LanSyncHost.SyncState(appContext);
            }
            catch (Exception exception)
            {
                VieNLink.AppLog.Write("maintenance", "Ошибка фонового обслуживания", exception);
            }
        });
    }
}
