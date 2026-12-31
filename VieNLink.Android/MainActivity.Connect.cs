using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace VieNLink.Mobile;

public sealed partial class MainActivity : BaseActivity
{
    /// <summary>
    /// Кнопка «Дальше»: переключает на следующий проверенный сервер. Приоритет — сервис,
    /// выбранный кнопкой; внутри него — по пингу, затем остальные серверы.
    /// Если сервер уже в текущем конфиге — переключение через Clash selector, без перезапуска
    /// TUN и без разрыва уже открытых приложений.
    /// </summary>
    private async Task SwitchToNextNodeAsync()
    {
        if (_switchingNode || _connecting)
        {
            return;
        }

        if (TunnelService.State != TunnelState.Running || !CoreRuntime.IsRunning)
        {
            Ui.Toast(this, "Сначала подключитесь к серверу");
            return;
        }

        _switchingNode = true;
        try
        {
            var now = DateTime.UtcNow;
            var settings = NodeStore.Settings;
            // Снимок и сортировка тысяч серверов — в фоне: на UI-потоке это давало ANR
            // при нажатии «Дальше» (ColorOS закрывал приложение).
            // Приоритет — сервис, выбранный кнопкой: сначала его серверы (по пингу),
            // затем остальные, поэтому «Универсальный» не уйдёт на сервер без
            // универсального доступа, пока есть живые универсальные.
            var usable = await Task.Run(() =>
            {
                var snapshot = NodeStore.Snapshot();
                var serviceKey = NodeStore.ServiceKey(_activeService);
                var ranked = NodeFailover.Rank(
                    snapshot, serviceKey, now, settings.ConnectOnlyMine,
                    recheckMinutes: ProbeProfile.SelectionFreshMinutes);
                // В шапке могут показываться рабочие серверы с проверкой старше окна
                // свежести (особенно если фон не успел их перепроверить). Кнопка
                // «Сменить сервер» не должна отвечать «нет проверенных серверов»,
                // когда счётчики показывают рабочие: берём их в том же порядке.
                return ranked.Count > 0
                    ? ranked
                    : NodeFailover.RankCountable(snapshot, serviceKey, now, settings.ConnectOnlyMine);
            });
            if (usable.Count == 0)
            {
                Ui.Toast(this, "Нет проверенных серверов: нажмите «Проверить серверы»");
                return;
            }

            var currentId = NodeStore.Selected?.Id;
            var currentIndex = currentId is null
                ? -1
                : usable.FindIndex(node =>
                    string.Equals(node.Id, currentId, StringComparison.OrdinalIgnoreCase));
            ProxyNode? next;
            if (currentIndex < 0)
            {
                next = usable[0];
            }
            else
            {
                // Идём по кругу от текущего: участвуют все, а свежие и лучшие —
                // первыми в своей группе приоритета.
                next = Enumerable.Range(1, usable.Count - 1)
                    .Select(step => usable[(currentIndex + step) % usable.Count])
                    .FirstOrDefault(node => !string.Equals(
                        node.Id, currentId, StringComparison.OrdinalIgnoreCase));
            }

            if (next is null)
            {
                Ui.Toast(this, "Других проверенных серверов нет");
                return;
            }

            ShowHeaderDetail("Переключаю сервер…", 6);
            if (CoreRuntime.LoadedTags.Contains(next.Tag))
            {
                using var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret);
                await api.SelectAsync(SingBoxConfigBuilder.SelectorTag, next.Tag, CancellationToken.None);
                NodeStore.Select(next);
                TunnelService.UpdateNodeLabel(next.DisplayDelay);
                TunnelService.NotifyNodeSwitched();
                _speedMeasured = false;
                ShowHeaderDetail("Сервер переключён · " + next.DisplayDelay, 10);
                Ui.Toast(this, "Сервер переключён · " + next.DisplayDelay);
                ScheduleExitProbe();
                return;
            }

            // Холодное переключение: сборка конфига. Если она не удалась, возвращаем
            // прежний выбор — иначе шапка показывала бы сервер, которого нет в туннеле.
            // Сортировка и сборка сотен серверов — в фоне, чтобы не блокировать UI.
            var previous = NodeStore.Selected;
            NodeStore.Select(next);
            var built = await Task.Run(() =>
            {
                var config = NodeStore.BuildTunnelConfig(out var error);
                return (Config: config, Error: error);
            });
            var config = built.Config;
            var error = built.Error;
            if (config is null)
            {
                if (previous is not null)
                {
                    NodeStore.Select(previous);
                }

                Ui.Toast(this, error ?? "Не удалось собрать конфиг");
                return;
            }

            _speedMeasured = false;
            ShowHeaderDetail("Переключаю сервер…", 6);
            await StartWithConfigAsync(config);
        }
        catch (Exception exception)
        {
            AppLog.Write("health", "Переключение на следующий сервер не удалось", exception);
            Ui.Toast(this, "Не удалось переключить сервер");
        }
        finally
        {
            _switchingNode = false;
            RefreshHeader();
        }
    }

    /// <summary>
    /// Автоподключение при открытии приложения: к лучшему серверу сервиса, выбранного
    /// последним (он сохраняется в настройках). Не трогает уже работающий VPN, режим
    /// TUN-обхода, адресный запуск и паузу автоматики. Разрешение VPN при необходимости
    /// запрашивается один раз, продолжение — в OnActivityResult.
    /// </summary>
    private void TryAutoConnectOnOpen()
    {
        if (_connecting || TunnelService.State != TunnelState.Stopped || CoreRuntime.IsRunning)
        {
            return;
        }

        if (SettingsStore.Current.AutomationPaused ||
            AndroidSettingsStore.Current.LastRunWasBypass ||
            Intent?.GetBooleanExtra("autoConnect", false) == true)
        {
            return;
        }

        var service = TunnelService.SavedService;
        var request = VpnStarter.PrepareRequest(this);
        if (request is not null)
        {
            // Разрешение VPN ещё не выдано: запросим и продолжим после ответа.
            _pendingAutoService = service;
            StartActivityForResult(request, VpnRequestCode);
            return;
        }

        AppLog.Write("android",
            $"Автоподключение при открытии: {ServiceName(service)}");
        StartForService(service, automatic: true);
    }

    private async void StartForService(NodeStore.QuickService service, bool automatic = false)
    {
        if (_connecting)
        {
            if (!automatic)
            {
                Ui.Toast(this, "Подключение уже идёт");
            }
            return;
        }

        if (!automatic && (RejectedCheckService.IsRunning || NodeTester.IsRunning))
        {
            Ui.Toast(this, "Дождитесь окончания перепроверки отсева");
            return;
        }

        _connecting = true;
        var cts = new CancellationTokenSource();
        _connectCts = cts;
        // Ручное подключение важнее фоновой автопроверки отсева: с этого момента она
        // не стартует, а уже идущая — отменяется и гасит свой тестовый туннель.
        RejectedBootCheckService.BeginUserConnect();
        RefreshHeader();
        try
        {
            await VpnStarter.WaitRejectedBootCheckAsync();
            // Кнопка сервиса — явное действие: снимаем прежнюю остановку поиска.
            ProbeClient.Resume();
            // Кэш читается в фоне: на холодном старте разбор тысяч серверов на UI-потоке
            // выглядел как «приложение долго не открывается» после фоновой работы.
            await Task.Run(() => NodeStore.EnsureLoaded(), cts.Token);
            var name = ServiceName(service);
            var progress = new Progress<string>(ReportConnect);
            ReportConnect("Подключаюсь: ищу проверенный сервер…");

            // Если уже подключены через другой сервис (например, «Универсальный»),
            // нажатие «YouTube» должно именно переподключить: текущий сервер исключаем,
            // чтобы кнопка не оставила старое подключение «как есть».
            var avoidId = _activeService is { } active && active != service
                ? NodeStore.Selected?.Id
                : null;
            var node = await NodeStore.PickVerifiedAsync(service, null, progress, cts.Token, avoidId);

            if (node is null)
            {
                // Готового сервера нет: проверяем непроверенные серверы партиями, пока не найдётся
                // рабочий именно с доступом к выбранному сервису. Автоподключение при открытии
                // не держит экран минутами: одна-две партии, дальше поиск идёт в фоне.
                node = await FindNodeForServiceAsync(
                    service,
                    name,
                    cts.Token,
                    automatic ? 2 : FindForServiceBatches,
                    automatic ? 25 : 90,
                    automatic);
            }

            if (node is null)
            {
                // Последний шанс: счётчик сервиса показывает рабочие серверы — берём лучший
                // из них как есть, а не отвечаем «не проверенные».
                node = NodeStore.PickAnyForService(service, avoidId);
            }

            if (node is null)
            {
                if (automatic)
                {
                    ReportConnect(cts.IsCancellationRequested
                        ? "Поиск сервера отменён"
                        : $"Автоподключение: сервер для «{name}» не нашёлся");
                    AppLog.Write("android", $"Автоподключение при открытии: сервер для «{name}» не найден");
                    return;
                }

                ReportConnect(cts.IsCancellationRequested
                    ? "Поиск сервера отменён"
                    : $"Рабочий сервер для «{name}» не нашёлся");
                if (!cts.IsCancellationRequested)
                {
                    Ui.Toast(this, $"Рабочий сервер для «{name}» не нашёлся — попробуйте ещё раз позже");
                }

                return;
            }

            // Выбор фиксируем до ветвления «тёплое/холодное» подключение: раньше он
            // сохранялся только в ветке тёплого переключения, а при сборке нового
            // конфига в хранилище оставался прежний сервер — уведомление, health-check
            // и главный экран показывали не тот, через который идёт трафик.
            NodeStore.Select(node);

            // Туннель уже работает и сервер загружен — переключаемся без перезапуска TUN.
            if (TunnelService.State == TunnelState.Running && CoreRuntime.IsRunning &&
                CoreRuntime.LoadedTags.Contains(node.Tag))
            {
                using var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret);
                await api.SelectAsync(SingBoxConfigBuilder.SelectorTag, node.Tag, cts.Token);
                TunnelService.UpdateNodeLabel(node.DisplayDelay);
                TunnelService.NotifyNodeSwitched();
                _activeService = service;
                ReportConnect($"{name}: подключено · {node.DisplayDelay}");
                Ui.Toast(this, $"{name}: подключено · {node.DisplayDelay}");
                return;
            }

            var built = await Task.Run(() =>
            {
                var tunnelConfig = NodeStore.BuildTunnelConfig(out var buildError);
                return (Config: tunnelConfig, Error: buildError);
            });
            var config = built.Config;
            if (config is null)
            {
                ReportConnect(built.Error ?? "Не удалось собрать конфиг");
                return;
            }

            _speedMeasured = false;
            _activeService = service;
            ReportConnect($"{name}: сервер проверен · {node.DisplayDelay}");
            await StartWithConfigAsync(config);
        }
        catch (System.OperationCanceledException)
        {
            ReportConnect("Поиск сервера отменён");
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Быстрое подключение не удалось", exception);
            ReportConnect("Ошибка: " + exception.Message);
        }
        finally
        {
            RejectedBootCheckService.EndUserConnect();
            _connecting = false;
            _connectText = null;
            if (ReferenceEquals(_connectCts, cts))
            {
                _connectCts = null;
            }

            cts.Dispose();
            // Не перерисовываем шапку синхронно: служба ещё не успела перейти в «подключаюсь»,
            // и статус мигнул бы на «VPN не подключён». Через мгновение состояние уже настоящее.
            ScheduleHeaderRefresh();
        }
    }

    /// <summary>
    /// Проверяет партии непроверенных серверов, пока не появится рабочий сервер с доступом
    /// к сервису. Уже проверенные серверы не повторяются, поэтому список продвигается вперёд.
    /// </summary>
    private async Task<ProxyNode?> FindNodeForServiceAsync(
        NodeStore.QuickService service,
        string name,
        CancellationToken cancellationToken,
        int maxBatches = FindForServiceBatches,
        int deadlineSeconds = 90,
        bool automatic = false)
    {
        var batches = 0;
        maxBatches = Math.Max(1, maxBatches);
        // Не держим кнопку «зависшей»: ищем не дольше отведённого времени, дальше поиск
        // продолжается в фоне, а пользователь получает понятный ответ.
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(5, deadlineSeconds));
        for (var attempt = 0; batches < maxBatches && DateTime.UtcNow < deadline; attempt++)
        {
            if (attempt > maxBatches * 12)
            {
                return null;
            }

            // Фоновая партия уже идёт: не запускаем вторую, а ждём её результаты —
            // они появятся в NodeStore и могут сразу дать сервер для сервиса.
            if (ProbeClient.IsRunning)
            {
                var ready = NodeStore.PickForService(service) ?? NodeStore.PickAnyForService(service);
                if (ready is not null)
                {
                    return ready;
                }

                ReportConnect($"Жду окончания проверки серверов для «{name}»…");
                await Task.Delay(1500, cancellationToken);
                continue;
            }

            ReportConnect($"Подбираю сервер для «{name}»: партия {batches + 1} из {maxBatches}…");
            var progress = new Progress<ProbeProgress>(state =>
                ReportConnect($"Ищу сервер для «{name}»: {state.Describe()}"));
            var batchStarted = DateTime.UtcNow;
            // Автоподключение при открытии не держит экран минутами: партия меньше
            // (40 серверов, ~5 волн по 8), без подсчёта 18 доменов. Ручной выбор
            // сервиса может проверить больше за раз — пользователь видит прогресс.
            var batchSize = automatic ? Math.Min(NodeTester.MaxBatch, 40) : NodeTester.MaxBatch;
            var batch = await ProbeClient.RunBatchAsync(
                batchSize,
                cancellationToken,
                progress,
                recheckWorking: false,
                fullDomains: !automatic);

            if (batch.Error == ProbeClient.BusyError)
            {
                // Параллельная проверка (фоновая): если счётчик сервиса показывает рабочие
                // серверы — берём лучший из них как есть, а не ждём 90 секунд.
                var busyReady = NodeStore.PickForService(service) ?? NodeStore.PickAnyForService(service);
                if (busyReady is not null)
                {
                    return busyReady;
                }

                await Task.Delay(1500, cancellationToken);
                continue;
            }

            if (batch.Tested == 0)
            {
                ReportConnect(batch.Error ?? "Непроверенных серверов не осталось");
                return null;
            }

            batches++;
            // Только сервер, проверенный в этой партии: прежний «рабочий» мог уже умереть.
            var found = ProbeClient.PickFreshForService(service, batchStarted);
            if (found is not null)
            {
                return found;
            }

            ReportConnect($"Партия {batches} не дала сервер для «{name}», проверяю дальше…");
        }

        return null;
    }

    private void ReportConnect(string text)
    {
        _connectText = text;
        SetConnectionStatus(text);
    }

    private async Task StartWithConfigAsync(string config)
    {
        // Ручное подключение не должно пересекаться с фоновой проверкой отсева:
        // отменяем её, дожидаемся остановки её тестового туннеля и только потом
        // запускаем свой. Флаг держится до перехода службы в «Подключаюсь…».
        RejectedBootCheckService.BeginUserConnect();
        try
        {
            await VpnStarter.WaitRejectedBootCheckAsync();
            await StartWithConfigCoreAsync(config);
        }
        finally
        {
            RejectedBootCheckService.EndUserConnect();
        }
    }

    private async Task StartWithConfigCoreAsync(string config)
    {
        _downBytes = 0;
        _upBytes = 0;
        NetworkProbe.Invalidate();
        if (_trafficText is not null)
        {
            _trafficText.Text = "Трафик: —";
        }
        var request = VpnStarter.PrepareRequest(this);
        if (request is not null)
        {
            _pendingConfig = config;
            StartActivityForResult(request, VpnRequestCode);
            return;
        }

        if (!VpnStarter.CanStartServer(out var blockedReason))
        {
            Ui.Toast(this, blockedReason);
            return;
        }

        // Подключение из интерфейса — точно не тестовый туннель фоновой проверки отсева.
        TunnelService.EndTestTunnel();
        VpnStarter.Start(this, config);
        await VpnStarter.WaitForTunnelStartAsync();
        ScheduleHeaderRefresh();
        ScheduleExitProbe();
    }

    /// <summary>
    /// Ранний снимок рабочих серверов из кэша опубликован: сразу обновляем шапку,
    /// не дожидаясь такта 3 с и конца разбора всего кэша.
    /// </summary>
    private void OnEarlySnapshotPublished()
    {
        RunOnUiThread(() =>
        {
            if (!IsFinishing)
            {
                RefreshHeader();
            }
        });
    }

    /// <summary>
    /// Служба поднимает TUN не мгновенно: обновляем шапку чуть позже,
    /// чтобы «Подключаюсь…» появлялось сразу, а не через такт таймера.
    /// </summary>
    private void ScheduleHeaderRefresh()
    {
        if (_handler is null)
        {
            return;
        }

        _handler.PostDelayed(() =>
        {
            RefreshHeader();
            EnsureTrafficMonitor();
        }, 700);
    }

    private void ScheduleExitProbe()
    {
        _lastExitAttempt = DateTime.MinValue;
        _exitFailed = false;
        _ = Task.Run(async () =>
        {
            await Task.Delay(4000);
            await EnsureExitAsync();
        });
    }

    private void StopEverything()
    {
        _activeService = null;
        // Долгий поиск сервера тоже прерываем: иначе он продолжился бы после «Отключить».
        try
        {
            _connectCts?.Cancel();
        }
        catch (Exception)
        {
            // Источник отмены мог уже освободиться.
        }

        if (_connecting)
        {
            // Проверка перед подключением идёт в :probe — гасим и её,
            // иначе она продолжила бы тратить трафик после отмены.
            ProbeClient.Cancel();
        }

        StopTrafficMonitor();
        VpnStarter.Stop(this);
        SetConnectionStatus("Останавливаю туннель…");
    }

    private static string ServiceName(NodeStore.QuickService service) => service switch
    {
        NodeStore.QuickService.YouTube => "YouTube",
        NodeStore.QuickService.Telegram => "Telegram",
        NodeStore.QuickService.Discord => "Discord",
        // На телевизоре вторая кнопка называется «Zona» — это тот же универсальный доступ.
        _ => DeviceProfile.IsTelevision ? "Zona" : "универсальный",
    };
}
