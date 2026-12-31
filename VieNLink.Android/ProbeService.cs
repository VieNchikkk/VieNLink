using Android.App;
using Android.Content;
using Android.OS;
using System.Text;
using System.Text.Json;

namespace VieNLink.Mobile;

/// <summary>
/// Проверка серверов в отдельном процессе :probe. Своё ядро libbox, свои порты и папка
/// кэша: основной VPN и его конфиг не перезапускаются, даже если туннель поднят.
/// Результаты пишутся в файл, основной процесс применяет их к NodeStore.
/// </summary>
[Service(Process = ":probe", Exported = false,
    ForegroundServiceType = Android.Content.PM.ForegroundService.TypeDataSync)]
public sealed class ProbeService : Service
{
    private const string Tag = "probe";
    private const int NotificationId = 1002;
    private const string ChannelId = "vienlink-probe";

    private readonly object _progressLock = new();
    private readonly object _liveLock = new();
    private readonly Dictionary<string, ProbeResultNode> _live = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _workCts = new();
    private DateTime _lastProgressWrite = DateTime.MinValue;
    private DateTime _lastLiveWrite = DateTime.MinValue;
    private DateTime _lastProgressUtc = DateTime.UtcNow;
    private System.Threading.Timer? _watchdog;
    private int _progressTested;
    private int _progressWorking;
    private int _progressNew;
    private int _progressTotal;

    /// <summary>1 — проверка в этом процессе уже идёт: второй запуск писал бы те же файлы.</summary>
    private int _running;

    /// <summary>
    /// Передаёт текстовые отметки NodeTester (ход подтверждения провалов) в файл хода
    /// проверки: основной процесс видит, что проверка жива, и не обрывает её по 100 с.
    /// </summary>
    private sealed class ProbeStageProgress : IProgress<string>
    {
        private readonly ProbeService _owner;

        public ProbeStageProgress(ProbeService owner) => _owner = owner;

        public void Report(string value) => _owner.WriteProgress(
            value,
            Volatile.Read(ref _owner._progressTested),
            _owner._progressTotal,
            Volatile.Read(ref _owner._progressWorking),
            Volatile.Read(ref _owner._progressNew));
    }

    public override void OnCreate()
    {
        base.OnCreate();
        CoreRuntime.ConfigureProbe(this);
        // Уведомление показываем сразу: Android даёт ~5 секунд на startForeground
        // после StartForegroundService, а Libbox.Setup может занять больше.
        StartProbeForeground();
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (string.Equals(intent?.Action, ProbeProtocol.StopAction, StringComparison.Ordinal))
        {
            // Отмена из основного процесса: не ждём конца партии и не тратим трафик.
            StopNow();
            return StartCommandResult.NotSticky;
        }

        var requestPath = intent?.GetStringExtra(ProbeProtocol.ExtraRequest);
        // Две проверки в одном процессе писали бы один и тот же файл прогресса и мешали
        // друг другу. Если прошлая партия ещё идёт — новая команда пропускается.
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            AppLog.Write(Tag, "Проверка уже идёт: повторный запуск процесса пропущен");
            return StartCommandResult.NotSticky;
        }

        StartWatchdog();
        _ = Task.Run(() => RunAsync(requestPath));
        return StartCommandResult.NotSticky;
    }

    /// <summary>
    /// Страховка от зависшего :probe: если прогресс не двигается 75 секунд,
    /// завершаем процесс. Следующий такт запустит чистую проверку.
    /// </summary>
    private void StartWatchdog()
    {
        _lastProgressUtc = DateTime.UtcNow;
        _watchdog?.Dispose();
        _watchdog = new System.Threading.Timer(_ =>
        {
            try
            {
                if (DateTime.UtcNow - _lastProgressUtc < TimeSpan.FromSeconds(75))
                {
                    return;
                }

                AppLog.Write(Tag, "Проверка не двигается 75 с — завершаю процесс :probe");
                Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
            }
            catch (Exception)
            {
                // Процесс уже завершается.
            }
        }, null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(15));
    }

    private void StopWatchdog()
    {
        _watchdog?.Dispose();
        _watchdog = null;
    }

    /// <summary>Останавливает проверку и сразу завершает процесс :probe.</summary>
    private void StopNow()
    {
        StopWatchdog();
        try
        {
            _workCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Проверка уже завершилась.
        }

        try
        {
            StopSelf();
        }
        catch (Exception)
        {
            // Служба могла уже остановиться.
        }

        Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
    }

    public override void OnDestroy()
    {
        StopWatchdog();
        try
        {
            _workCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Источник отмены уже освобождён.
        }

        base.OnDestroy();
    }

    /// <summary>
    /// Проверка может стартовать из фона по будильнику: foreground-служба не даёт
    /// Android убить `:probe` до записи результатов.
    /// </summary>
    private void StartProbeForeground()
    {
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O &&
                GetSystemService(NotificationService) is NotificationManager manager)
            {
                var channel = new NotificationChannel(ChannelId, "Проверка серверов", NotificationImportance.Low)
                {
                    Description = "Фоновая проверка прокси-серверов VieNLink",
                };
                manager.CreateNotificationChannel(channel);
            }

            var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
                ? new Notification.Builder(this, ChannelId)
                : new Notification.Builder(this);
            builder
                .SetContentTitle("VieNLink")
                .SetContentText("Проверка серверов")
                .SetSmallIcon(Resource.Drawable.ic_notification)
                .SetOngoing(true)
                .SetShowWhen(false);

            var notification = builder.Build();
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            {
                StartForeground(NotificationId, notification, Android.Content.PM.ForegroundService.TypeDataSync);
            }
            else
            {
                StartForeground(NotificationId, notification);
            }
        }
        catch (Exception exception)
        {
            // Без foreground-режима проверка всё равно попробует выполниться.
            AppLog.Write(Tag, "Не удалось показать уведомление проверки", exception);
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    /// <summary>
    /// Пишет ход проверки в файл: основной процесс читает его и показывает
    /// «проверено N из M, рабочих K». Частые записи не нужны — не чаще двух в секунду.
    /// </summary>
    private void WriteProgress(string stage, int tested, int total, int working,
        int newWorking = 0, bool force = false)
    {
        _lastProgressUtc = DateTime.UtcNow;
        lock (_progressLock)
        {
            if (!force && DateTime.UtcNow - _lastProgressWrite < TimeSpan.FromMilliseconds(1000))
            {
                return;
            }

            _lastProgressWrite = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                var file = new ProbeProgressFile
                {
                    Stage = stage,
                    Tested = tested,
                    Total = total,
                    Working = working,
                    NewWorking = newWorking,
                };
                File.WriteAllText(ProbeProtocol.ProgressPath,
                    JsonSerializer.Serialize(file, ProbeProtocol.Json), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                AppLog.Write(Tag, "Не удалось записать ход проверки", exception);
            }
        }
    }

    /// <summary>
    /// Пишет готовые результаты по ходу проверки: основной процесс применяет их сразу,
    /// поэтому счётчики в шапке меняются по мере проверки, а не только в конце партии.
    /// Не чаще двух раз в секунду и через временный файл: второй процесс не должен
    /// прочитать недописанный JSON.
    /// </summary>
    private void QueueLiveResult(string id, ProxyNode node)
    {
        ProbeResultNode[] items;
        lock (_liveLock)
        {
            _live[id] = new ProbeResultNode
            {
                Id = id,
                Status = node.Status,
                DelayMs = node.DelayMs,
                CheckedAtUtc = node.CheckedAtUtc,
                TriedAtUtc = node.TriedAtUtc,
                YoutubeOk = node.YoutubeOk,
                TelegramOk = node.TelegramOk,
                UniversalOk = node.UniversalOk,
                DiscordOk = node.DiscordOk,
                YoutubeDelayMs = node.YoutubeDelayMs,
                TelegramDelayMs = node.TelegramDelayMs,
                DiscordDelayMs = node.DiscordDelayMs,
                GooglevideoOk = node.GooglevideoOk,
                GooglevideoDelayMs = node.GooglevideoDelayMs,
                OpenDomains = node.OpenDomains,
                FailCount = node.FailCount,
            };

            if (DateTime.UtcNow - _lastLiveWrite < TimeSpan.FromMilliseconds(1000))
            {
                return;
            }

            _lastLiveWrite = DateTime.UtcNow;
            items = _live.Values.ToArray();
        }

        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            var temp = ProbeProtocol.LivePath + ".tmp";
            var file = new ProbeResultFile { Nodes = items.ToList() };
            File.WriteAllText(temp, JsonSerializer.Serialize(file, ProbeProtocol.Json),
                new UTF8Encoding(false));
            File.Move(temp, ProbeProtocol.LivePath, true);
        }
        catch (Exception exception)
        {
            AppLog.Write(Tag, "Не удалось записать промежуточные результаты", exception);
        }
    }

    /// <summary>Снимок состояния сервера для файла результатов/промежуточных результатов.</summary>
    private static ProbeResultNode ToResultNode(string id, ProxyNode node) => new()
    {
        Id = id,
        Status = node.Status,
        DelayMs = node.DelayMs,
        CheckedAtUtc = node.CheckedAtUtc,
        TriedAtUtc = node.TriedAtUtc,
        YoutubeOk = node.YoutubeOk,
        TelegramOk = node.TelegramOk,
        UniversalOk = node.UniversalOk,
        DiscordOk = node.DiscordOk,
        YoutubeDelayMs = node.YoutubeDelayMs,
        TelegramDelayMs = node.TelegramDelayMs,
        DiscordDelayMs = node.DiscordDelayMs,
        GooglevideoOk = node.GooglevideoOk,
        GooglevideoDelayMs = node.GooglevideoDelayMs,
        OpenDomains = node.OpenDomains,
        FailCount = node.FailCount,
    };

    private async Task RunAsync(string? requestPath)
    {
        var result = new ProbeResultFile();
        var token = _workCts.Token;
        // Первая отметка пишется сразу: по её появлению основной процесс понимает,
        // что служба действительно запустилась, а не пропала без ответа.
        WriteProgress("Запускаю проверку…", 0, 0, 0, force: true);
        // Промежуточные результаты прошлой партии больше не нужны, а новые начнутся
        // с чистого файла: иначе основной процесс применил бы чужие записи.
        lock (_liveLock)
        {
            _live.Clear();
            _lastLiveWrite = DateTime.MinValue;
        }

        try
        {
            try
            {
                File.Delete(ProbeProtocol.LivePath);
            }
            catch (IOException)
            {
                // Файла могло не быть.
            }

            CoreRuntime.EnsureSetup(this);
            if (string.IsNullOrWhiteSpace(requestPath) || !File.Exists(requestPath))
            {
                result.Error = "Нет файла запроса проверки";
                return;
            }

            var request = JsonSerializer.Deserialize<ProbeRequest>(
                await File.ReadAllTextAsync(requestPath, token), ProbeProtocol.Json);
            var requested = request?.Nodes ?? new List<ProbeRequestNode>();
            if (requested.Count == 0)
            {
                result.Error = "Список серверов для проверки пуст";
                return;
            }

            // Разбираем ссылки в этом процессе: NodeStore основного процесса не трогаем.
            var parsed = new List<(string Id, ProxyNode Node)>();
            foreach (var item in requested)
            {
                var node = LinkParser.Parse(item.RawLink, "probe")
                           ?? SubscriptionParser.Parse(item.RawLink, "probe").FirstOrDefault();
                if (node is not null)
                {
                    // Прежний статус, счётчик провалов и результат последней удачной проверки:
                    // без них рабочий сервер удалялся бы после первого же провала (правило
                    // «5 провалов подряд» не работало), а при мягком провале терял бы
                    // «подтверждённый доступ» — RegisterFailure сохраняет флаги, но сохранять
                    // было бы нечего, и основной процесс затирал бы реальные отметки.
                    node.Status = item.Status;
                    node.FailCount = item.FailCount;
                    node.DelayMs = item.DelayMs;
                    node.CheckedAtUtc = item.CheckedAtUtc;
                    node.YoutubeOk = item.YoutubeOk;
                    node.TelegramOk = item.TelegramOk;
                    node.UniversalOk = item.UniversalOk;
                    node.DiscordOk = item.DiscordOk;
                    node.YoutubeDelayMs = item.YoutubeDelayMs;
                    node.TelegramDelayMs = item.TelegramDelayMs;
                    node.DiscordDelayMs = item.DiscordDelayMs;
                    node.GooglevideoOk = item.GooglevideoOk;
                    node.GooglevideoDelayMs = item.GooglevideoDelayMs;
                    node.OpenDomains = item.OpenDomains;
                    parsed.Add((item.Id, node));
                }
            }

            if (parsed.Count == 0)
            {
                result.Error = "Ни одна ссылка не разобралась";
                return;
            }

            _progressTotal = parsed.Count;
            WriteProgress("Готовлю пробное ядро…", 0, _progressTotal, 0, force: true);
            AppLog.Write(Tag,
                $"Получено серверов {parsed.Count}, из них рабочих " +
                $"{parsed.Count(pair => pair.Node.Status == NodeStatus.Working)}");

            // Лимит конфига: не тащим в пробное ядро больше 200 серверов.
            var nodes = parsed.Select(pair => pair.Node).Take(200).ToList();
            var settings = SettingsStore.Current.Clone();
            settings.TunnelMode = TunnelMode.SystemProxy;
            settings.SiteRouteMode = SiteRouteMode.All;
            settings.OnlySelectedApps = false;
            settings.AppRouteMode = AppRouteMode.All;
            settings.AppList = string.Empty;

            string BuildConfig(List<ProxyNode> list) => request?.DnsThroughProxy == true
                ? SingBoxConfigBuilder.Build(
                    list,
                    list[0].Tag,
                    CoreRuntime.MixedPort,
                    CoreRuntime.ApiPort,
                    CoreRuntime.ApiSecret,
                    settings,
                    // Одиночная проверка отсева — как кнопка «Подключение»:
                    // DNS через сам сервер.
                    dnsThroughProxy: true)
                : SingBoxConfigBuilder.Build(
                    list,
                    list[0].Tag,
                    CoreRuntime.MixedPort,
                    CoreRuntime.ApiPort,
                    CoreRuntime.ApiSecret,
                    settings,
                    // Пакетная проверка: DNS 77.88.8.8 (Яндекс) — 1.1.1.1 у части
                    // мобильных операторов блокируется.
                    explicitDns: true);

            var config = BuildConfig(nodes);
            try
            {
                Libbox.Libbox.CheckConfig(config);
            }
            catch (Exception checkError)
            {
                // Один несовместимый сервер не должен валить всю партию проверки.
                AppLog.Write(Tag,
                    "Конфиг не прошёл проверку ядра: " + checkError.Message +
                    " — исключаю несовместимые серверы");
                nodes = NodeStore.FilterIncompatible(nodes, settings);
                if (nodes.Count == 0)
                {
                    result.Error = "Ядро не принимает ни один сервер из партии: " + checkError.Message;
                    return;
                }

                try
                {
                    config = BuildConfig(nodes);
                    Libbox.Libbox.CheckConfig(config);
                }
                catch (Exception secondError)
                {
                    result.Error = "Конфиг не принят ядром: " + secondError.Message;
                    return;
                }
            }

            AppLog.Write(Tag, $"Отдельный процесс: серверов {nodes.Count}, mixed {CoreRuntime.MixedPort}");
            if (!CoreRuntime.Start(config))
            {
                result.Error = "Пробное ядро не создало сервер";
                return;
            }

            using var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret);
            var ready = false;
            for (var attempt = 0; attempt < 40; attempt++)
            {
                if (await api.PingAsync(token))
                {
                    ready = true;
                    break;
                }

                await Task.Delay(150, token);
            }

            if (!ready)
            {
                result.Error = "Clash API пробного ядра не ответил";
                return;
            }

            var loaded = CoreRuntime.LoadedTags;
            var accepted = parsed
                .Where(pair => loaded.Contains(pair.Node.Tag))
                .ToList();
            var skipped = parsed
                .Where(pair => !loaded.Contains(pair.Node.Tag))
                .ToList();
            if (skipped.Count > 0)
            {
                // Ядро не приняло часть серверов (неподдерживаемый/битый outbound).
                // Возвращаем их с отметкой попытки, иначе они снова и снова попадали
                // бы в следующие партии и молча пропадали.
                var skippedAt = DateTime.UtcNow;
                foreach (var (id, node) in skipped)
                {
                    node.TriedAtUtc = skippedAt;
                    result.Nodes.Add(ToResultNode(id, node));
                }

                AppLog.Write(Tag,
                    $"Ядро не приняло серверов: {skipped.Count} — отмечены испробованными");
            }

            if (accepted.Count == 0)
            {
                result.Error = "Пробное ядро не приняло ни одного сервера";
                return;
            }

            // Сопоставление объектов серверов с их Id: NodeTester отдаёт в onTested
            // тот же объект, что получил, поэтому промежуточный результат можно записать сразу.
            var idByNode = accepted.ToDictionary(pair => pair.Node, pair => pair.Id);
            _progressTotal = accepted.Count;
            Interlocked.Exchange(ref _progressTested, 0);
            Interlocked.Exchange(ref _progressWorking, 0);
            Interlocked.Exchange(ref _progressNew, 0);
            WriteProgress("Проверяю серверы…", 0, _progressTotal, 0, 0, force: true);

            var summary = await NodeTester.TestBatchAsync(
                api,
                accepted.Select(pair => pair.Node).ToList(),
                progress: new ProbeStageProgress(this),
                onTested: (node, opened, isNew) =>
                {
                    var tested = Interlocked.Increment(ref _progressTested);
                    if (opened)
                    {
                        // Реально открывшиеся в этой партии, включая повторно
                        // подтверждённых рабочих: иначе при перепроверке рабочих
                        // в статусе висело «живых 0», хотя серверы живы.
                        Interlocked.Increment(ref _progressWorking);
                    }

                    if (isNew)
                    {
                        Interlocked.Increment(ref _progressNew);
                    }

                    WriteProgress("Проверяю серверы…", tested, _progressTotal,
                        Volatile.Read(ref _progressWorking), Volatile.Read(ref _progressNew));
                    if (idByNode.TryGetValue(node, out var id))
                    {
                        QueueLiveResult(id, node);
                    }
                },
                token,
                // Меньше одновременно проверяемых серверов и больше времени на ответ:
                // 8 узлов × 6 адресов на мобильном канале давали ложные провалы,
                // особенно у серверов, которые только что были рабочими.
                concurrency: ProbeProfile.ProbeConcurrency,
                timeoutMs: 4000,
                // На ТВ полный список заблокированных доменов не гоняем: 18 запросов
                // через сервер на каждый узел — это минуты на партию при слабом CPU.
                fullDomains: (request?.FullDomains ?? true) && !DeviceProfile.IsTelevision,
                onlyService: request?.OnlyService);

            foreach (var (id, node) in accepted)
            {
                result.Nodes.Add(ToResultNode(id, node));
            }

            if (summary.Error is not null)
            {
                result.Error = summary.Error;
            }

            AppLog.Write(Tag, $"Отдельный процесс: рабочих {summary.Working} из {summary.Tested}");
        }
        catch (System.OperationCanceledException)
        {
            result.Error = "Проверка остановлена";
            AppLog.Write(Tag, "Проверка остановлена пользователем");
        }
        catch (Exception exception)
        {
            result.Error = exception.Message;
            AppLog.Write(Tag, "Проверка в отдельном процессе не удалась", exception);
        }
        finally
        {
            StopWatchdog();
            WriteProgress(result.Error is null ? "Записываю результаты…" : "Проверка не удалась",
                Volatile.Read(ref _progressTested), _progressTotal, Volatile.Read(ref _progressWorking),
                Volatile.Read(ref _progressNew), force: true);
            try
            {
                CoreRuntime.Stop();
            }
            catch (Exception)
            {
                // Ядро могло уже остановиться.
            }

            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                // Отметка записи: основной процесс не применяет результаты, если файл
                // пролежал дольше ProbeProtocol.ResultsFreshFor (телефон лежал в фоне).
                result.SavedAtUtc = DateTime.UtcNow;
                await File.WriteAllTextAsync(
                    ProbeProtocol.ResultPath,
                    JsonSerializer.Serialize(result, ProbeProtocol.Json),
                    new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                AppLog.Write(Tag, "Не удалось записать результаты проверки", exception);
            }

            // Промежуточный файл больше не нужен: основной процесс применит итог.
            try
            {
                File.Delete(ProbeProtocol.LivePath);
            }
            catch (IOException)
            {
                // Файла могло не быть.
            }

            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                {
                    StopForeground(StopForegroundFlags.Remove);
                }
            }
            catch (Exception)
            {
                // Уведомление могло быть уже снято.
            }

            StopSelf();

            // Процесс :probe нужен только на время проверки: после записи результата
            // завершаем его, чтобы Go-куча не висела в памяти телефона.
            Interlocked.Exchange(ref _running, 0);
            _ = Task.Run(async () =>
            {
                await Task.Delay(500);
                Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
            });
        }
    }
}
