using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace VieNLink;

public partial class MainWindow
{
    // ---------- подключение ----------

    private async void OnConnectSelectedClick(object sender, RoutedEventArgs e)
    {
        ApplyRoutingSettingsFromUi();
        SaveSettings();

        if (_settings.TunnelMode == TunnelMode.Tun && !IsAdministrator())
        {
            AskElevation();
            return;
        }

        var node = SelectedNode() ?? PickBestNode();
        if (node is null)
        {
            var text = _settings.ConnectOnlyMine
                ? "Нет проверенных серверов в ваших подписках.\n\nДобавьте свой сервер на вкладке «Источники», проверьте его — и подключитесь снова."
                : "Нет проверенных серверов для подключения.\n\nОбновите списки, откройте «Серверы → Непроверенные» и нажмите «Все серверы». К непроверенным серверам приложение подключаться не будет.";
            MessageBox.Show(this, text, "VieNLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await ConnectAsync(node);
    }

    private async void OnDisconnectClick(object sender, RoutedEventArgs e)
    {
        await DisconnectEverythingAsync();
    }

    /// <summary>Кнопка шапки «Отключить»: снимает сервер и все включённые обходы.</summary>
    private async Task DisconnectEverythingAsync()
    {
        if (!BeginOperation("отключение"))
        {
            return;
        }

        _failedForSession.Clear();
        _activeService = null;
        var stopped = new List<string>();
        try
        {
            if (_tunBypass.IsRunning || _tunBypassStartedDesync)
            {
                await StopTunBypassAsync();
                stopped.Add("TUN-обход");
            }

            if (_zapret.IsRunning)
            {
                _zapret.Stop();
                UpdateZapretUi();
                stopped.Add("обход DPI (zapret)");
            }

            if (_desync.IsRunning)
            {
                _desync.Stop();
                UpdateDesyncUi();
                stopped.Add("свой обход DPI");
            }

            if (_manager.IsConnected || _manager.IsKillSwitchHeld)
            {
                SetStatus("Отключаюсь", "Возвращаю системный прокси…");
                await _manager.DisconnectAsync();
                stopped.Add("прокси-сервер");
            }

            SetStatus("Отключено", stopped.Count == 0
                ? "Активных подключений не было"
                : "Остановлено: " + string.Join(", ", stopped));
            FooterText.Text = "Отключено";
        }
        catch (Exception exception)
        {
            ReportError("Ошибка при отключении", exception);
        }
        finally
        {
            EndOperation();
            UpdateConnectionUi();
        }
    }

    /// <summary>
    /// Быстрое подключение к сервису: берём уже проверенный сервер с нужным доступом.
    /// Сортировка скрыта — сначала больше открытых заблокированных доменов, затем быстрее.
    /// </summary>
    private async void OnQuickServiceClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string service })
        {
            return;
        }

        // Любая кнопка быстрого подключения возвращает со страницы Telegram.
        if (TelegramTab.IsChecked == true)
        {
            TelegramTab.IsChecked = false;
        }

        ApplyRoutingSettingsFromUi();
        EnsureServiceRouting(service);
        SaveSettings();

        if (_settings.TunnelMode == TunnelMode.Tun && !IsAdministrator())
        {
            AskElevation();
            return;
        }

        // Если уже подключены через другой сервис (например, «Универсальный»),
        // нажатие «YouTube» должно именно переподключить: текущий сервер исключаем,
        // чтобы кнопка не оставила старое подключение «как есть».
        var avoidId = _activeService is { } active && active != service
            ? _manager.CurrentNode?.Id
            : null;
        var node = PickNodeForService(service, avoidId) ?? PickCachedForService(service, avoidId);
        if (node is null)
        {
            // Свежих серверов нет: проверяем тех, кто раньше открывал этот сервис.
            SetStatus("Ищу сервер", "Нет свежего сервера: " + ServiceDisplayName(service));
            node = await FindNodeForServiceAsync(service, avoidId);
        }

        if (node is null)
        {
            // Последний шанс: счётчик сервиса показывает рабочие серверы — берём любой
            // рабочий с доступом к сервису как есть (health-check/проверка обновят статус).
            node = AllRows
                .Select(row => row.Node)
                .Where(n => n.Status == NodeStatus.Working &&
                            (avoidId is null || n.Id != avoidId) &&
                            NodeAvailability.OpenedFor(n, service) &&
                            (!_settings.ConnectOnlyMine || n.IsMine))
                .OrderByDescending(n => NodeRanking.ServiceQualityStars(n, service))
                .ThenBy(n => n.DelayMs ?? int.MaxValue)
                .FirstOrDefault();
        }

        if (node is null)
        {
            MessageBox.Show(this,
                $"Сейчас нет серверов с подтверждённым доступом: {ServiceDisplayName(service)}.\n\n" +
                "Проверенные ранее серверы не отвечают. Фоновая проверка продолжает искать замену — " +
                "попробуйте через минуту или нажмите «Все серверы» на вкладке «Серверы».",
                "VieNLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Проверяем сервер именно тем сервисом, ради которого нажата кнопка: иначе
        // «Discord» мог подключиться к серверу, открывающему только YouTube.
        await ConnectAsync(node, probeUrls: ProbeUrlsForService(service), service: service);
        if (_manager.IsConnected)
        {
            RememberService(service);
            // Карточка в шапке показывает качество выбранного сервиса (YouTube/Telegram/Discord).
            UpdateHeaderConnectionInfo();
        }
    }

    /// <summary>Проверочные адреса кнопки сервиса — те же, по которым ставится отметка доступа.</summary>
    private static IReadOnlyList<string> ProbeUrlsForService(string service) => service switch
    {
        // YouTube проверяем не только страницей: видео-CDН (googlevideo) — отдельный
        // домен, и сервер, открывающий только www.youtube.com, для видео не годится.
        "youtube" => new[] { ProxyManager.YoutubeTestUrl, "https://redirector.googlevideo.com/generate_204" },
        "telegram" => ProxyManager.TelegramTestUrls,
        "discord" => new[] { ProxyManager.DiscordTestUrl },
        _ => new[] { ProxyManager.UniversalTestUrl },
    };

    /// <summary>
    /// Кнопка сервиса должна заворачивать в туннель сам сервис, а не только страницу:
    /// в режиме «только сайты из списка» добавляем его домены. Иначе проверка проходит
    /// (сервер открывает сайт), а Telegram и видео-CDН YouTube идут напрямую и не работают.
    /// </summary>
    private void EnsureServiceRouting(string service)
    {
        ApplyRoutingSettingsFromUi();
        var domains = ServiceRoutingDomains(service);
        if (_settings.SiteRouteMode != SiteRouteMode.OnlyListed || domains.Count == 0)
        {
            return;
        }

        var list = SiteListBox.Text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var added = new List<string>();
        foreach (var domain in domains)
        {
            if (!list.Contains(domain, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(domain);
                added.Add(domain);
            }
        }

        if (added.Count == 0)
        {
            return;
        }

        // Сначала список в поле, затем перечитываем настройки: конфиг собирается из них.
        SiteListBox.Text = string.Join(Environment.NewLine, list);
        RefreshSiteChips();
        ApplyRoutingSettingsFromUi();
        FooterText.Text = $"«{ServiceDisplayName(service)}» добавлен в туннель: {added.Count} домен(ов)";
        AppendLog($"Кнопка «{ServiceDisplayName(service)}»: в список туннеля добавлены домены {string.Join(", ", added)}");
    }

    /// <summary>
    /// Домены, без которых сервис не работает: у YouTube это видео-CDН и API,
    /// у Telegram — сам мессенджер и CDN, у Discord — CDN и шлюз.
    /// </summary>
    private static List<string> ServiceRoutingDomains(string service) => service switch
    {
        // Тот же набор, что у «Видео YouTube через сервер» в TUN-обходе.
        "youtube" => SplitDomains(YouTubeProxyDomains),
        "telegram" => new List<string>
        {
            "t.me", "telegram.org", "telegram.me", "telegram.dog",
            "tdesktop.com", "telegra.ph", "telegram-cdn.org", "cdn-telegram.org",
        },
        "discord" => new List<string>
        {
            "discord.com", "discordapp.com", "discordapp.net", "discord.gg",
            "discord.media", "discordstatus.com",
        },
        _ => new List<string>(),
    };

    private void OnTelegramTabChecked(object sender, RoutedEventArgs e)
    {
        if (TelegramPage is null || QuickConnectPage is null)
        {
            return;
        }

        TelegramPage.Visibility = Visibility.Visible;
        QuickConnectPage.Visibility = Visibility.Collapsed;
    }

    private void OnTelegramTabUnchecked(object sender, RoutedEventArgs e)
    {
        if (TelegramPage is null || QuickConnectPage is null)
        {
            return;
        }

        TelegramPage.Visibility = Visibility.Collapsed;
        QuickConnectPage.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Сервер для сервиса: только свежая проверка, сначала лучшие по качеству сервиса
    /// (скорость и открытые домены/трафик), затем самый быстрый по пингу.
    /// Правило то же, что у счётчиков в шапке: число на значке и результат кнопки
    /// не должны расходиться.
    /// </summary>
    private ProxyNode? PickNodeForService(string service, string? avoidId = null)
    {
        var now = DateTime.UtcNow;
        return _workingRows
            .Select(row => row.Node)
            .Where(node => (avoidId is null || node.Id != avoidId) &&
                           NodeAvailability.IsUsable(
                node, NodeLimits.WorkingRecheckMinutes, _settings.ConnectOnlyMine, now) &&
                           NodeAvailability.OpenedFor(node, service))
            // Сначала лучшие по качеству выбранного сервиса, затем самые быстрые из них.
            .OrderByDescending(node => NodeRanking.ServiceQualityStars(node, service))
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenByDescending(node => node.OpenDomains)
            .ThenByDescending(node => node.IsMine)
            .FirstOrDefault();
    }

    /// <summary>
    /// Лучший ранее рабочий сервер для сервиса, который показывают счётчики (в том числе
    /// в стартовом окне показа кэша после открытия приложения). Живость подтвердит
    /// проверка через прокси при подключении, а не ожидание скрытой партии.
    /// </summary>
    private ProxyNode? PickCachedForService(string service, string? avoidId = null)
    {
        var now = DateTime.UtcNow;
        return _workingRows
            .Select(row => row.Node)
            .Where(node => (avoidId is null || node.Id != avoidId) &&
                           IsCountableForDisplay(node, _settings.ConnectOnlyMine, now) &&
                           NodeAvailability.OpenedFor(node, service) &&
                           (!_settings.ConnectOnlyVerified || node.DelayMs is not null))
            .OrderByDescending(node => NodeRanking.ServiceQualityStars(node, service))
            .ThenBy(node => node.DelayMs ?? int.MaxValue)
            .ThenByDescending(node => node.OpenDomains)
            .ThenByDescending(node => node.IsMine)
            .FirstOrDefault();
    }

    /// <summary>
    /// Запоминает сервис, к которому подключились: при следующем открытии приложение
    /// само подключится к лучшему серверу именно для него.
    /// </summary>
    private void RememberService(string service)
    {
        _activeService = service;
        var normalized = AppSettings.NormalizeService(service);
        if (!string.Equals(_settings.AutoConnectService, normalized, StringComparison.Ordinal))
        {
            _settings.AutoConnectService = normalized;
            SaveSettings();
        }
    }

    /// <summary>
    /// Автоподключение при открытии приложения (и по --tunnel): сразу выбирает лучший
    /// сервер для сервиса, который пользователь выбирал последним, по кэшу и скрытой
    /// проверке — не дожидаясь полного сбора и перепроверки всех серверов.
    /// </summary>
    private async Task ConnectForSavedServiceAsync()
    {
        if (_closing || _busy || _manager.IsConnected)
        {
            return;
        }

        var service = AppSettings.NormalizeService(_settings.AutoConnectService);
        ApplyRoutingSettingsFromUi();
        EnsureServiceRouting(service);
        SaveSettings();

        if (_settings.TunnelMode == TunnelMode.Tun && !IsAdministrator())
        {
            AppendLog("Автоподключение пропущено: TUN-режим требует запуска от администратора");
            SetStatus("Автоподключение пропущено", "Для TUN-режима запустите программу от администратора");
            return;
        }

        // Сначала свежие, затем ранее рабочие, которые показывают счётчики (стартовое
        // окно после открытия), и только потом скрытая проверка устаревших записей.
        var node = PickNodeForService(service) ?? PickCachedForService(service);
        if (node is null)
        {
            SetStatus("Ищу сервер", "Автоподключение: " + ServiceDisplayName(service));
            node = await FindNodeForServiceAsync(service);
        }

        if (node is null)
        {
            node = _workingRows
                .Select(row => row.Node)
                .Where(n => IsCountableForDisplay(n, _settings.ConnectOnlyMine, DateTime.UtcNow) &&
                            NodeAvailability.OpenedFor(n, service) &&
                            (!_settings.ConnectOnlyVerified || n.DelayMs is not null))
                .OrderByDescending(n => NodeRanking.ServiceQualityStars(n, service))
                .ThenBy(n => n.DelayMs ?? int.MaxValue)
                .ThenByDescending(n => n.OpenDomains)
                .ThenByDescending(n => n.IsMine)
                .FirstOrDefault();
        }

        if (node is null)
        {
            AppendLog($"Автоподключение: нет серверов с доступом ({ServiceDisplayName(service)})");
            SetStatus("Автоподключение не удалось", "Нет проверенных серверов: " + ServiceDisplayName(service));
            return;
        }

        AppendLog($"Автоподключение: {ServiceDisplayName(service)} → {node.Name}");
        await ConnectAsync(node, automatic: true, probeUrls: ProbeUrlsForService(service), service: service);
        if (_manager.IsConnected)
        {
            RememberService(service);
            UpdateHeaderConnectionInfo();
        }
    }

    /// <summary>Название сервиса для сообщений.</summary>
    private static string ServiceDisplayName(string service) => service switch
    {
        "youtube" => "YouTube",
        "telegram" => "Telegram",
        "discord" => "Discord",
        _ => "универсальный доступ",
    };

    /// <summary>
    /// Свежих серверов для сервиса нет: проверяем скрытым ядром тех, кто раньше открывал
    /// этот сервис (данные устарели), и снова выбираем. null — живых не нашлось
    /// или пробное ядро занято фоновой проверкой.
    /// </summary>
    private async Task<ProxyNode?> FindNodeForServiceAsync(string service, string? avoidId = null)
    {
        var now = DateTime.UtcNow;
        var candidates = AllRows
            .Select(row => row.Node)
            .Where(node => node.Status != NodeStatus.Dead &&
                           (avoidId is null || node.Id != avoidId) &&
                           NodeAvailability.OpenedFor(node, service) &&
                           (!_settings.ConnectOnlyMine || node.IsMine) &&
                           !NodeAvailability.IsUsable(
                               node, NodeLimits.WorkingRecheckMinutes, _settings.ConnectOnlyMine, now))
            .OrderBy(node => node.DelayMs ?? int.MaxValue)
            .Take(Math.Clamp(_settings.IdleTestBatch, 5, 40))
            .ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        if (!BeginOperation("поиск сервера"))
        {
            return null;
        }

        try
        {
            SetStatus("Ищу сервер", $"Проверяю {candidates.Count} серверов: {ServiceDisplayName(service)}");
            var progress = new Progress<string>(line => StatusDetail.Text = line);
            var summary = await _probe.TestAsync(
                candidates,
                _settings,
                progress,
                node => Dispatcher.BeginInvoke(() => ApplyTestedNode(node)),
                _operation!.Token,
                concurrency: 8,
                timeoutMs: 3000,
                waitForGate: false,
                precheck: !(_manager.IsConnected && _settings.TunnelMode == TunnelMode.Tun));
            await RepartitionAndSaveAsync();
            if (summary.Total == 0)
            {
                // Пробное ядро занято фоновой партией. Значки сервисов эти же серверы
                // продолжают показывать, поэтому кнопка не должна отвечать «нет серверов»:
                // берём лучшего из них и пробуем подключиться (health-check переключит).
                return candidates
                           .Where(node => IsCountableForDisplay(node, _settings.ConnectOnlyMine, DateTime.UtcNow))
                           .OrderBy(node => node.DelayMs ?? int.MaxValue)
                           .FirstOrDefault()
                       ?? candidates
                           .Where(node => node.Status == NodeStatus.Working)
                           .OrderBy(node => node.DelayMs ?? int.MaxValue)
                           .FirstOrDefault()
                       ?? candidates.FirstOrDefault();
            }

            AppendLog($"Поиск сервера: проверено {summary.Total}, рабочих {summary.Working}");
            return PickNodeForService(service, avoidId);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Поиск сервера перед подключением не удался", exception);
            return null;
        }
        finally
        {
            EndOperation();
            UpdateConnectionUi();
        }
    }

    private async Task ConnectAsync(ProxyNode node, bool automatic = false, IReadOnlyList<string>? probeUrls = null, string? service = null)
    {
        if (!automatic && !await TryTakeOverAutoAsync())
        {
            return;
        }

        if (_zapret.IsRunning || _desync.IsRunning || _tunBypass.IsRunning)
        {
            if (!automatic)
            {
                var mode = _tunBypass.IsRunning
                    ? "TUN-обход без прокси-сервера"
                    : _desync.IsRunning
                        ? "свой обход DPI (WinDivert)"
                        : "обход DPI (zapret)";
                var answer = MessageBox.Show(
                    this,
                    $"Сейчас включён {mode}.\n\n" +
                    "Подключение к серверу остановит обход. Продолжить?",
                    "VieNLink",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            if (_zapret.IsRunning)
            {
                _zapret.Stop();
                AppendLog("Обход DPI остановлен: подключаемся через сервер");
                UpdateZapretUi();
            }

            if (_desync.IsRunning)
            {
                _desync.Stop();
                _tunBypassStartedDesync = false;
                AppendLog("Свой обход DPI остановлен: подключаемся через сервер");
                UpdateDesyncUi();
            }

            if (_tunBypass.IsRunning)
            {
                await _tunBypass.StopAsync();
                AppendLog("TUN-обход остановлен: подключаемся через сервер");
                UpdateTunBypassUi();
            }
        }

        if (_settings.ConnectOnlyVerified && node.DelayMs is null)
        {
            SetStatus("Сервер не проверен", "Сначала проверьте серверы: «Все серверы» на вкладке «Серверы»");
            return;
        }

        if (_settings.ConnectOnlyMine && !node.IsMine)
        {
            SetStatus("Публичные серверы отключены", "Включено «Подключаться только к моим подпискам»");
            return;
        }

        if (!BeginOperation("подключение"))
        {
            return;
        }

        if (!automatic)
        {
            _failedForSession.Clear();
        }

        try
        {
            // Задержка ещё не гарантирует доступ к сайту: пробуем сервер, затем следующие по скорости.
            // Адрес проверки зависит от режима: Telegram — несколько его доменов, видео — YouTube.
            // Без явного сервиса проверяем то, чем сервер уже подтвердил работу: универсальный
            // Cloudflare и один открытый сервис. Проверка только по YouTube браковала сервер,
            // который на этом провайдере открывает лишь Telegram/Cloudflare, — после нескольких
            // таких подключений рабочий сервер удалялся.
            var explicitUrls = probeUrls;
            var targetLabel = explicitUrls is null
                ? "проверочные адреса сервера"
                : explicitUrls.Count == 1
                    ? explicitUrls[0]
                    : explicitUrls[0] + $" и ещё {explicitUrls.Count - 1}";
            var telegramNeeded = _sources.Any(s => s.Enabled && SourceKinds.IsProxy(s));
            var firstFamily = NodeRanking.Family(node);
            var nowUtc = DateTime.UtcNow;
            var candidates = new List<ProxyNode> { node };
            candidates.AddRange(_workingRows
                .Select(r => r.Node)
                // Только свежая проверка (для автоподключения и кнопок сервиса — ещё и
                // ранее рабочие из стартового окна): старый рабочий сервер с маленьким
                // пингом из кэша мог умереть, и не надо тратить на него попытки подключения.
                .Where(n => n.Id != node.Id &&
                            (service is null || NodeAvailability.OpenedFor(n, service)) &&
                            !(automatic && _failedForSession.Contains(n.Id)) &&
                            (NodeAvailability.IsUsable(
                                 n, NetworkProfile.WorkingRecheckMinutes, _settings.ConnectOnlyMine, nowUtc) ||
                             ((automatic || service is not null) &&
                              IsCountableForDisplay(n, _settings.ConnectOnlyMine, nowUtc) &&
                              (!_settings.ConnectOnlyVerified || n.DelayMs is not null))))
                .OrderBy(n => NodeRanking.Family(n) == firstFamily ? 1 : 0)
                .ThenByDescending(n => telegramNeeded && n.TelegramOk == true)
                .ThenByDescending(n => NodeRanking.ServiceQualityStars(n, service))
                .ThenByDescending(n => n.OpenDomains)
                .ThenByDescending(n => n.IsMine)
                .ThenByDescending(n => n.RankScore)
                .ThenBy(n => n.DelayMs)
                .Take(3));

            Exception? lastError = null;
            foreach (var candidate in candidates)
            {
                _operation!.Token.ThrowIfCancellationRequested();
                _headerConnectingNode = candidate;
                UpdateHeaderConnectionInfo();
                SetStatus("Подключаюсь", candidate.Name + " · " + candidate.Protocol);
                var progress = new Progress<string>(line => StatusDetail.Text = line);
                var targetUrls = explicitUrls ?? RouteVerificationUrls(candidate);

                try
                {
                    await _manager.ConnectAsync(candidate, progress, _operation.Token, targetUrls);
                    StatusDetail.Text = explicitUrls is null
                        ? "Проверяю, открывается ли сайт через сервер"
                        : "Проверяю, открывается ли " + targetLabel;
                    if (await _manager.VerifyAnyThroughProxyAsync(_operation.Token, targetUrls))
                    {
                        StatusDetail.Text = explicitUrls is null
                            ? "Сайт открылся через сервер"
                            : "Открылось: " + targetLabel;
                        FooterText.Text = $"Прокси 127.0.0.1:{_manager.ActiveMixedPort} — сайт открылся через «{candidate.Name}»";
                        var backup = PickBackupNode(candidate);
                        if (backup is not null)
                        {
                            FooterText.Text += $" · запасной камуфляж: {NodeRanking.CamouflageLabel(backup)} ({backup.DelayMs} мс)";
                            AppendLog($"Запасной сервер: {backup.Name} — {NodeRanking.CamouflageLabel(backup)}"); 
                        }
                        _tray?.ShowBalloon("Прокси включён", candidate.Name + Environment.NewLine + "127.0.0.1:" + _manager.ActiveMixedPort);
                        _headerConnectingNode = null;
                        if (service is not null)
                        {
                            RememberService(service);
                        }

                        UpdateConnectionUi();
                        _ = RefreshExitInfoAsync();

                        // t.me напрямую недоступен, но теперь канал можно прочитать через прокси.
                        if (_settings.AutoMtProto &&
                            _sources.Any(s => s.Enabled && SourceKinds.IsProxy(s)))
                        {
                            try
                            {
                                StatusDetail.Text = "Читаю каналы Telegram через прокси…";
                                var found = await CollectMtProtoCoreAsync(_operation!.Token);
                                AppendLog($"После подключения собрано MTProto-ссылок: {found}");
                                SetStatus("Подключено: " + candidate.Name, $"MTProto в списке: {_mtprotoRows.Count}");
                            }
                            catch (Exception exception) when (exception is not OperationCanceledException)
                            {
                                AppLog.Write("mtproto", "Не удалось прочитать каналы после подключения", exception);
                            }
                        }

                        return;
                    }

                    AppLog.Write("proxy", $"Сервер «{candidate.Name}» не открыл проверочный адрес — пробую следующий");
                    // Проверка через уже поднятый прокси — только повод переключиться.
                    // Status и FailCount меняет лишь прямая проверка в скрытом ядре:
                    // иначе одна неудачная попытка подключения отправляла в отсев
                    // рабочие серверы, которые на самом деле живы.
                    candidate.TriedAtUtc = DateTime.UtcNow;
                    AppendLog($"Сервер «{candidate.Name}» не открыл {targetLabel} — оставляю в списке");

                    lastError = new InvalidOperationException("Сервер не открыл " + targetLabel);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    lastError = exception;
                    AppLog.Write("proxy", $"Сервер «{candidate.Name}» не подключился", exception);
                }
            }

            await _manager.DisconnectAsync();
            throw new InvalidOperationException(
                "Ни один сервер не открыл проверочный адрес. Обновите списки и проверьте серверы ещё раз. " + lastError?.Message,
                lastError);
        }
        catch (OperationCanceledException)
        {
            // Если отмена пришла уже после ConnectAsync (во время проверки через прокси),
            // менеджер остался подключён к непроверенному серверу с включённым системным
            // прокси — обязательно откатываем подключение.
            try
            {
                if (_manager.IsConnected)
                {
                    await _manager.DisconnectAsync();
                }
            }
            catch (Exception exception)
            {
                AppLog.Write("proxy", "Не удалось откатить отменённое подключение", exception);
            }

            SetStatus("Подключение отменено", string.Empty);
        }
        catch (Exception exception)
        {
            if (automatic)
            {
                AppLog.Write("proxy", "Автопереключение не удалось", exception);
                SetStatus("Не удалось переключиться", "Проверьте серверы и попробуйте снова");
            }
            else
            {
                ReportError("Не удалось подключиться", exception);
            }
        }
        finally
        {
            _headerConnectingNode = null;
            EndOperation();
            UpdateConnectionUi();
        }
    }

    private async Task DisconnectAsync()
    {
        if (!BeginOperation("отключение"))
        {
            return;
        }

        _failedForSession.Clear();
        _activeService = null;

        try
        {
            SetStatus("Отключаюсь", "Возвращаю системный прокси…");
            await _manager.DisconnectAsync();
            StatusDetail.Text = "Прокси отключён, настройки Windows восстановлены";
            FooterText.Text = "Отключено";
        }
        catch (Exception exception)
        {
            ReportError("Ошибка при отключении", exception);
        }
        finally
        {
            EndOperation();
            UpdateConnectionUi();
        }
    }

    private ProxyNode? SelectedNode()
    {
        // Кнопки в шапке работают с той подвкладкой, которая открыта сейчас.
        if (ReferenceEquals(MainTabs.SelectedItem, ToolsTab) &&
            ReferenceEquals(ToolsTabs.SelectedItem, NodesTab))
        {
            if (ReferenceEquals(NodesTabs.SelectedItem, NodesWorkingTab))
            {
                return (WorkingGrid.SelectedItem as NodeRow)?.Node;
            }

            return (NodesGrid.SelectedItem as NodeRow)?.Node;
        }

        return (NodesGrid.SelectedItem as NodeRow)?.Node;
    }

    private ProxyNode? PickBestNode()
    {
        // Только проверенные серверы со свежей проверкой: «рабочий» из старого кэша
        // мог умереть, пока приложение было закрыто. Первым — самый быстрый.
        var now = DateTime.UtcNow;
        var pool = _workingRows
            .Select(r => r.Node)
            .Where(n => NodeAvailability.IsUsable(
                n, NodeLimits.WorkingRecheckMinutes, _settings.ConnectOnlyMine, now))
            .OrderByDescending(n => NodeRanking.QualityStars(n))
            .ThenBy(n => n.DelayMs ?? int.MaxValue)
            .ThenByDescending(n => n.IsMine)
            .ThenByDescending(n => n.OpenDomains)
            .ThenByDescending(n => n.RankScore)
            .ToList();

        if (pool.Count == 0 && !_settings.ConnectOnlyVerified)
        {
            // Пользователь явно разрешил непроверенные — берём из общего списка.
            pool = _rows
                .Select(r => r.Node)
                .Where(n => !_settings.ConnectOnlyMine || n.IsMine)
                .OrderByDescending(n => n.IsMine)
                .ThenByDescending(n => n.RankScore)
                .ThenBy(n => n.DelayMs ?? int.MaxValue)
                .ToList();
        }

        var quick = pool.FirstOrDefault(n => n.DelayMs <= _settings.MaxDelayMs);
        return quick ?? pool.FirstOrDefault();
    }

    private async void OnNodesGridDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_manager.IsConnected || SelectedNode() is not { } node)
        {
            return;
        }

        _activeService = null;
        await ConnectAsync(node);
    }

    /// <summary>Сервер перестал отвечать: молча переключаемся на следующий рабочий.</summary>
    private void OnNodeUnhealthy(ProxyNode node)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_settings.AutoFailover)
            {
                AppendLog("Сервер перестал отвечать, автопереключение выключено");
                SetStatus("Сервер перестал отвечать", "Автопереключение выключено — нажмите «Отключиться» и выберите другой сервер");
                return;
            }

            // Пока шла проверка, пользователь мог нажать «Дальше» и выбрать другой сервер.
            // Событие относится к прежнему серверу — текущий не трогаем и не удаляем.
            if (_manager.CurrentNode is not { } current || current.Id != node.Id)
            {
                AppendLog("Сбой сервера пришёл после ручного переключения — пропускаю");
                return;
            }

            // Проверка серверов или другая операция: событие не теряем, вернёмся после неё.
            if (_busy)
            {
                _pendingFailoverNode = node;
                AppendLog("Сбой сервера замечен во время операции — переключусь после её окончания");
                return;
            }

            _ = HandleUnhealthyNodeAsync(node);
        }));
    }

    private async Task HandleUnhealthyNodeAsync(ProxyNode unhealthy)
    {
        if (_busy || _closing || !_manager.IsConnected || _manager.CurrentNode is not { } current)
        {
            return;
        }

        // Сервер уже сменили вручную — обрабатывать сбой нечего.
        if (current.Id != unhealthy.Id)
        {
            return;
        }

        var nodeName = unhealthy.Name;
        var stopwatch = Stopwatch.StartNew();
        _failedForSession.Add(current.Id);
        // Сервис сохраняем: если упал «Универсальный», переключаемся на следующий
        // универсальный, а не на первый попавшийся.
        // Проверка живости идёт через сам туннель, и её провал — повод переключиться,
        // но не доказательство смерти сервера: один заторможенный домен (YouTube у
        // провайдера) или занятый канал дают тот же результат. Статус и FailCount
        // меняет только прямая проверка в скрытом ядре, иначе рабочие серверы
        // удалялись бы именно во время работы VPN.
        AppLog.Write("proxy",
            $"Сервер «{nodeName}» перестал открывать проверочный адрес — переключаюсь, статус не меняю");
        AppendLog($"Сервер «{nodeName}» перестал отвечать — ищу замену");

        var failedFamily = NodeRanking.Family(current);
        var next = PickFailoverNode(failedFamily);

        if (next is null)
        {
            SetStatus("Сервер перестал отвечать", "Рабочих серверов для замены нет — обновите списки и проверьте серверы");
            await DisconnectAsync();
            return;
        }

        // Если запасной сервер уже в конфиге — переключаемся без перезапуска ядра.
        if (_manager.IsNodeLoaded(next) && BeginOperation("переключение сервера"))
        {
            try
            {
                SetStatus("Переключаюсь", $"«{next.Name}» вместо «{nodeName}»");
                var progress = new Progress<string>(line => StatusDetail.Text = line);
                if (await _manager.SwitchToAsync(next, progress, _operation!.Token))
                {
                    StatusDetail.Text = "Проверяю новый сервер…";
                    if (await _manager.VerifyAnyThroughProxyAsync(
                            _operation.Token, RouteVerificationUrls(next)))
                    {
                        _failoverCount++;
                        _warmSwitchCount++;
                        _lastFailoverUtc = DateTime.UtcNow;
                        _lastFailoverNote =
                            $"тёплое: {NodeRanking.CamouflageLabel(current)} → {NodeRanking.CamouflageLabel(next)}, {stopwatch.ElapsedMilliseconds} мс";
                        FooterText.Text = $"Прокси 127.0.0.1:{_manager.ActiveMixedPort} — сервер заменён на «{next.Name}»";
                        _tray?.ShowBalloon("Сервер заменён", next.Name + Environment.NewLine + "127.0.0.1:" + _manager.ActiveMixedPort);
                        _ = RefreshExitInfoAsync();
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Отмена операции не должна переходить в холодное переподключение.
                return;
            }
            catch (Exception exception)
            {
                AppLog.Write("proxy", "Тёплое переключение не удалось", exception);
            }
            finally
            {
                EndOperation();
                UpdateConnectionUi();
            }

            _failedForSession.Add(next.Id);
            next = PickFailoverNode(null);
            if (next is null)
            {
                SetStatus("Сервер перестал отвечать", "Рабочих серверов для замены нет — обновите списки и проверьте серверы");
                await DisconnectAsync();
                return;
            }
        }

        SetStatus("Переключаюсь", $"«{next.Name}» вместо «{nodeName}»");
        await ConnectAsync(next, automatic: true);
        if (_manager.IsConnected)
        {
            _failoverCount++;
            _coldSwitchCount++;
            _lastFailoverUtc = DateTime.UtcNow;
            _lastFailoverNote =
                $"полное: {NodeRanking.CamouflageLabel(current)} → {NodeRanking.CamouflageLabel(next)}, {stopwatch.ElapsedMilliseconds} мс";
            UpdateDiagnostics();
        }
    }

    /// <summary>
    /// Адреса проверки через активный прокси. При режиме «только сайты из списка»
    /// проверять Cloudflare бессмысленно: он идёт напрямую, и любой рабочий сервер
    /// выглядел бы мёртвым. Берём сайты, которые действительно завернуты в туннель.
    /// </summary>
    private IReadOnlyList<string> RouteVerificationUrls(ProxyNode node) =>
        ProxyManager.VerificationUrls(node, _settings);

    /// <summary>
    /// Кнопка «Дальше»: следующий проверенный сервер в порядке приоритета.
    /// Сначала серверы выбранного сервиса (по возрастанию пинга), затем остальные —
    /// поэтому при «Универсальном» переключение не уходит на сервер без универсального доступа.
    /// </summary>
    private async void OnNextNodeClick(object sender, RoutedEventArgs e) => await SwitchToNextNodeAsync();

    /// <summary>Переключение на следующий сервер: кнопка шапки и панель VPN в браузере.</summary>
    private async Task SwitchToNextNodeAsync()
    {
        if (!_manager.IsConnected || _closing)
        {
            return;
        }

        var next = PickNextNode();
        if (next is null)
        {
            SetStatus("Нет других серверов", "Проверенных серверов больше нет — нажмите «Все серверы» на вкладке «Серверы»");
            return;
        }

        if (!BeginOperation("переключение сервера"))
        {
            return;
        }

        // Ручное переключение остаётся в выбранном сервисе: «Универсальный» и «Дальше»
        // должны по-прежнему искать универсальные серверы. Сервис сбрасывается только
        // при отключении или выборе конкретного сервера в списке.
        try
        {
            var progress = new Progress<string>(line => StatusDetail.Text = line);
            SetStatus("Переключаюсь", $"{next.Name} · {next.DisplayDelay}");
            if (_manager.IsNodeLoaded(next) &&
                await _manager.SwitchToAsync(next, progress, _operation!.Token))
            {
                StatusDetail.Text = "Проверяю новый сервер…";
                if (await _manager.VerifyAnyThroughProxyAsync(
                        _operation.Token, RouteVerificationUrls(next)))
                {
                    _warmSwitchCount++;
                    _lastFailoverUtc = DateTime.UtcNow;
                    FooterText.Text = $"Прокси 127.0.0.1:{_manager.ActiveMixedPort} — сервер {next.Name}";
                    _tray?.ShowBalloon("Сервер переключён", next.Name + Environment.NewLine +
                                                          "127.0.0.1:" + _manager.ActiveMixedPort);
                    _ = RefreshExitInfoAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Отмена переключения не должна запускать новое холодное подключение.
            SetStatus("Переключение отменено", string.Empty);
            return;
        }
        catch (Exception exception)
        {
            AppLog.Write("proxy", "Переключение на следующий сервер не удалось", exception);
        }
        finally
        {
            EndOperation();
            UpdateConnectionUi();
        }

        await ConnectAsync(next, automatic: true);
    }

    /// <summary>
    /// Очередь «Дальше»: следующий сервер в порядке приоритета, с переходом по кругу.
    /// Выбранный сервис важнее пинга, поэтому «Универсальный» не переключится на сервер
    /// без универсального доступа, пока есть живые универсальные.
    /// </summary>
    private ProxyNode? PickNextNode()
    {
        var ordered = NodeFailover.Rank(
            _workingRows.Select(row => row.Node),
            _activeService,
            DateTime.UtcNow,
            _settings.ConnectOnlyMine,
            filter: node => !_failedForSession.Contains(node.Id));
        if (ordered.Count == 0)
        {
            return null;
        }

        var currentId = _manager.CurrentNode?.Id;
        var currentIndex = currentId is null
            ? -1
            : ordered.FindIndex(node => string.Equals(node.Id, currentId, StringComparison.OrdinalIgnoreCase));
        if (currentIndex < 0)
        {
            return ordered[0];
        }

        // Идём по кругу от текущего: все серверы участвуют, а свежие и лучшие —
        // первыми в своей группе приоритета.
        for (var step = 1; step <= ordered.Count; step++)
        {
            var candidate = ordered[(currentIndex + step) % ordered.Count];
            if (!string.Equals(candidate.Id, currentId, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Поделиться подключённым сервером: ссылка копируется в буфер обмена.</summary>
    private void OnShareNodeClick(object sender, RoutedEventArgs e)
    {
        var node = _manager.CurrentNode;
        if (node is null)
        {
            SetStatus("Нечего отправить", "Сначала подключитесь к серверу");
            return;
        }

        // Владелец просил делиться только адресом сервера: IP (или домен) и порт.
        var endpoint = string.IsNullOrWhiteSpace(node.Server)
            ? node.Name
            : $"{node.Server}:{node.Port}";
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            SetStatus("Нечего отправить", "У сервера нет адреса");
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(endpoint);
            SetStatus("Адрес сервера скопирован", endpoint);
            _tray?.ShowBalloon("Адрес сервера скопирован", endpoint);
        }
        catch (Exception exception)
        {
            ReportError("Не удалось скопировать адрес сервера", exception);
        }
    }

    /// <summary>Следующий рабочий сервер, по возможности из другого семейства камуфляжа.</summary>
    private ProxyNode? PickFailoverNode(string? failedFamily)
    {
        // Выбранный сервис — главный приоритет: сначала серверы, которые его открывают,
        // затем следующий лучший из остальных. Свежесть обязательна: переключаться
        // на «рабочий» из старого кэша нельзя.
        var ordered = NodeFailover.Rank(
            _workingRows.Select(row => row.Node),
            _activeService,
            DateTime.UtcNow,
            _settings.ConnectOnlyMine,
            failedFamily,
            preferTelegram: _sources.Any(s => s.Enabled && SourceKinds.IsProxy(s)),
            filter: node => !_failedForSession.Contains(node.Id));
        return ordered.FirstOrDefault();
    }

    /// <summary>Запасной сервер другого камуфляжного семейства — показываем его после подключения.</summary>
    private ProxyNode? PickBackupNode(ProxyNode current) =>
        _workingRows
            .Select(r => r.Node)
            .Where(n => n.DelayMs is not null && n.Id != current.Id &&
                        NodeRanking.Family(n) != NodeRanking.Family(current))
            .OrderByDescending(n => n.IsMine)
            .ThenByDescending(n => NodeRanking.QualityStars(n))
            .ThenByDescending(n => n.OpenDomains)
            .ThenByDescending(n => n.RankScore)
            .ThenBy(n => n.DelayMs)
            .FirstOrDefault();

    private void OnManagerStateChanged(string message)
    {
        Dispatcher.BeginInvoke(() =>
        {
            UpdateConnectionUi();
            if (!_manager.IsConnected && message.Contains("остановилось", StringComparison.Ordinal))
            {
                _tray?.ShowBalloon("Прокси отключён", message, warning: true);
            }
        });
    }

    private void UpdateConnectionUi()
    {
        BrowserVpnStateChanged?.Invoke();
        var connected = _manager.IsConnected;
        var held = _manager.IsKillSwitchHeld;
        var delay = _manager.CurrentNode?.DelayMs;
        StatusText.Text = connected
            ? "Подключено · " + (delay is { } ms ? ms + " мс" : "проверенный сервер")
            : held
                ? "Трафик заблокирован (kill switch)"
                : "Отключено";
        StatusDot.Fill = (Brush)FindResource(connected ? "AccentBrush" : held ? "DangerBrush" : "MutedBrush");
        _tray?.UpdateStatus(connected, null, held);
        Title = connected
            ? $"{AppInfo.DisplayName} — подключено"
            : $"{AppInfo.DisplayName} — свободные серверы";
        if (!connected)
        {
            _lastTrafficSample = null;
        }

        UpdateHeaderState();
        UpdateHeaderConnectionInfo();
        UpdateTrayNodes();
        UpdateDiagnostics();
    }

    /// <summary>Показывает, что именно делает наша логика: активный камуфляж, запасной и статистику переключений.</summary>
    private void UpdateDiagnostics()
    {
        if (DiagnosticsText is null)
        {
            return;
        }

        if (!_manager.IsConnected || _manager.CurrentNode is not { } node)
        {
            DiagnosticsText.Text = "Не подключено. Подключитесь, чтобы увидеть активный и запасной камуфляж.";
            return;
        }

        var backup = PickBackupNode(node);
        var last = _lastFailoverUtc is null
            ? "Последнее переключение: —"
            : $"Последнее: {_lastFailoverUtc.Value.ToLocalTime():HH:mm:ss} — {_lastFailoverNote}";

        DiagnosticsText.Text = string.Join(Environment.NewLine,
            $"Активный сервер: проверенный" + (node.DelayMs is { } delay ? $" · {delay} мс" : string.Empty),
            $"Маскировка: {NodeRanking.Label(node)} · камуфляж: {NodeRanking.CamouflageLabel(node)}",
            backup is null
                ? "Запасной: нет сервера другого камуфляжа"
                : $"Запасной: другой камуфляж ({NodeRanking.CamouflageLabel(backup)}, {backup.DelayMs} мс)",
            $"Проверенных рабочих: {_workingRows.Count(r => r.Node.DelayMs is not null)} · " +
            $"моих: {_workingRows.Count(r => r.Node.IsMine && r.Node.DelayMs is not null)}",
            $"Переключений: {_failoverCount} · тёплых: {_warmSwitchCount} · полных: {_coldSwitchCount}",
            last);
    }

    /// <summary>Сводка кэша и лимитов — чтобы было видно, что и когда удаляется.</summary>
    private void UpdateCacheSummary()
    {
        if (CacheSummaryText is null)
        {
            return;
        }

        var nodes = _rows.Count + _workingRows.Count;
        var mtproto = _mtprotoRows.Count + _mtprotoDeadRows.Count;
        CacheSummaryText.Text =
            $"Кэш: {nodes} серверов · MTProto {mtproto}. " +
            $"Непроверенные серверы удаляются после первой неудачной проверки, уже рабочие — после {NodeLimits.RemoveAfterFailures} провалов подряд; " +
            $"нерабочие MTProto не хранятся: удаляются после проверки и {MtProtoRetention.DeadTtlHours} ч не проверяются заново.";
    }

    /// <summary>Ручная очистка: убирает нерабочие MTProto, серверы остаются.</summary>
    private void OnClearCacheClick(object sender, RoutedEventArgs e)
    {
        var dead = _mtprotoDeadRows.Count;
        if (dead == 0)
        {
            MessageBox.Show(this, "Лишнего в кэше нет: нерабочие MTProto не хранятся.",
                "VieNLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(
            this,
            $"Удалить из кэша:\n• нерабочих MTProto: {dead}\n\n" +
            "Серверы и рабочие MTProto останутся.",
            "VieNLink",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        var keepMtProto = _mtprotoRows.Select(r => r.Proxy).ToList();
        RebuildMtProtoRows(keepMtProto);
        MtProtoService.SaveCache(keepMtProto);

        AppendLog($"Кэш очищен: удалено нерабочих MTProto {dead}");
        SetStatus("Кэш очищен", $"Удалено нерабочих MTProto: {dead}");
        UpdateCacheSummary();
    }

    /// <summary>Ведёт на вкладку «Источники» для добавления своего сервера/подписки.</summary>
    private void OnAddPersonalServerClick(object sender, RoutedEventArgs e)
    {
        MainTabs.SelectedItem = ToolsTab;
        ToolsTabs.SelectedItem = SourcesTab;
        NewSourceUrl.Focus();
        FooterText.Text = "Вставьте ссылку на свой сервер (vless://, trojan://…) или личную подписку";
    }

}
