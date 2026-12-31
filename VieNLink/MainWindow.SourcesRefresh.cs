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
    // ---------- обновление списков ----------

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        if (AtNodeLimit)
        {
            NotifyNodeLimit();
            SetStatus("Достигнут лимит серверов",
                $"В списке {NodeCount} из {_settings.MaxTotalNodes}. Проверьте накопленные: «Серверы» → «Все серверы» — " +
                "нерабочие удалятся, и обновление разблокируется");
            return;
        }

        if (!BeginOperation("обновление списков"))
        {
            return;
        }

        try
        {
            var count = await RefreshSourcesCoreAsync(_settings.TestAfterRefresh, testLimit: 0);
            SetStatus("Списки обновлены", $"Серверов: {count}, MTProto: {_mtprotoRows.Count}");
            _settings.LastAutoRefreshUtc = DateTime.UtcNow;
            SaveSettings();
        }
        catch (OperationCanceledException)
        {
            SetStatus("Обновление отменено", "Нажмите «Обновить списки», чтобы повторить");
        }
        catch (Exception exception)
        {
            ReportError("Не удалось обновить списки", exception);
        }
        finally
        {
            EndOperation();
            UpdateConnectionUi();
        }
    }

    /// <summary>Общая загрузка всех включённых источников: используется кнопкой, автозапуском и таймером.</summary>
    private async Task<int> RefreshSourcesCoreAsync(bool testAfter, int testLimit)
    {
        SetStatus("Обновляю списки", "Загрузка источников…");
        var progress = new Progress<string>(line =>
        {
            StatusDetail.Text = line;
            AppendLog(line);
        });

        // Не копим десятки тысяч: из всего собранного отбираем порцию под свободные
        // места лимита (занятые рабочими не трогаем), и её же сразу проверяем.
        var workingBefore = AllRows.Count(row => row.Node.Status == NodeStatus.Working);
        var collectLimit = Math.Max(1, _settings.MaxTotalNodes - workingBefore);
        var collected = await NodeSourceService.CollectAsync(
            _sources,
            progress,
            _operation!.Token,
            // CollectAsync вызывает onSource из пула потоков; строки источников
            // привязаны к WPF, поэтому Refresh обязан идти в UI-потоке.
            outcome => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_closing)
                {
                    _sourceRows.FirstOrDefault(r => ReferenceEquals(r.Source, outcome.Source))?.Refresh();
                }
            })),
            _settings.SourceFreshnessHours,
            collectLimit,
            AllRows.Select(row => row.Node).ToList());

        // Источники без даты публикации больше не нужны — убираем из списка.
        foreach (var source in collected.SourcesToRemove)
        {
            _sources.Remove(source);
            var row = _sourceRows.FirstOrDefault(r => ReferenceEquals(r.Source, source));
            if (row is not null)
            {
                _sourceRows.Remove(row);
            }
        }

        // «Бесплодные» источники (давние, ноль рабочих) отключаем — карантин, не удаление.
        foreach (var source in collected.SourcesToDisable)
        {
            source.Enabled = false;
            _sourceRows.FirstOrDefault(r => ReferenceEquals(r.Source, source))?.Refresh();
            AppendLog($"Источник отключён как бесплодный: {source.Name}");
        }

        var nodes = collected.Nodes;
        MergeMtProto(collected.MtProto);

        // Переносим результаты проверок: свежий разбор источников их не знает.
        // Ключ — стабильный Id (тот же outbound). Один сервер:порт может держать
        // разные аккаунты: успех одного не доказывает доступ другого.
        var oldById = new Dictionary<string, ProxyNode>(StringComparer.OrdinalIgnoreCase);
        var oldByEndpoint = new Dictionary<string, ProxyNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var old in NodeDedup.Collapse(AllRows.Select(r => r.Node)))
        {
            oldById[old.Id] = old;
            oldByEndpoint[old.EndpointKey] = old;
        }

        foreach (var node in nodes)
        {
            if (oldById.TryGetValue(node.Id, out var old))
            {
                node.DelayMs = old.DelayMs;
                node.CheckedAtUtc = old.CheckedAtUtc;
                node.TriedAtUtc = old.TriedAtUtc;
                node.YoutubeOk = old.YoutubeOk;
                node.TelegramOk = old.TelegramOk;
                node.UniversalOk = old.UniversalOk;
                node.DiscordOk = old.DiscordOk;
                node.YoutubeDelayMs = old.YoutubeDelayMs;
                node.TelegramDelayMs = old.TelegramDelayMs;
                node.DiscordDelayMs = old.DiscordDelayMs;
                node.GooglevideoOk = old.GooglevideoOk;
                node.GooglevideoDelayMs = old.GooglevideoDelayMs;
                node.OpenDomains = old.OpenDomains;
                node.FailCount = old.FailCount;
                node.SpeedMbps = old.SpeedMbps;
                node.Status = old.Status;
                node.IsMine |= old.IsMine;
                node.IsLanShared |= old.IsLanShared;
            }
            else if (oldByEndpoint.TryGetValue(node.EndpointKey, out old))
            {
                // Тот же адрес, другой аккаунт: только метка «моя» и LAN-приоритет,
                // проверки остаются за этим сервером.
                node.IsMine |= old.IsMine;
                node.IsLanShared |= old.IsLanShared;
            }
        }

        // Старый рабочий сервер, не попавший в текущий сбор (источник пропущен по свежести
        // или временно не ответил), не должен исчезать из списка: переносим его как есть,
        // как это делает Android при объединении. Иначе обновление источников молча
        // выкидывало живые серверы вместе с их проверками.
        var collectedIds = new HashSet<string>(nodes.Select(node => node.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var old in oldById.Values)
        {
            if (old.Status == NodeStatus.Working && collectedIds.Add(old.Id))
            {
                nodes.Add(old);
            }
        }

        _sources = _sources.OrderBy(s => s.Name).ToList();
        ReplaceNodes(nodes);
        NodeSourceService.SaveSources(_sources);

        // ReplaceNodes применил общий лимит: дальше работаем с тем, что реально в списке.
        var kept = AllRows.Select(r => r.Node).ToList();
        var keptIds = new HashSet<string>(kept.Select(node => node.Id), StringComparer.OrdinalIgnoreCase);
        // Отобранное из источников, что не поместилось в список (лимит занят рабочими
        // или перенесёнными рабочими), всё равно проверяем: рабочий попадёт в список,
        // мёртвый — в негативный кэш, и следующий сбор его уже не возьмёт.
        var overflow = collected.Nodes
            .Where(node => node.Status != NodeStatus.Working && !keptIds.Contains(node.Id))
            .ToList();
        // Разбор крупных списков оставляет десятки мегабайт мусора в LOH, а сам кэш
        // пишется в фоне: окно не должно ждать ни диск, ни сборку мусора.
        await Task.Run(() =>
        {
            NodeCacheWriter.Save(kept, force: true);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false, compacting: true);
        });

        var trimmedNote = collected.CollectedCount > kept.Count
            ? $" (из {collected.CollectedCount} собранных отобрано {kept.Count}, лимит {_settings.MaxTotalNodes})"
            : string.Empty;
        var nodeSourceCount = _sources.Count(s => s.Enabled && SourceKinds.IsServerSource(s));
        var summary = $"Загружено {kept.Count} серверов и {_mtprotoRows.Count} MTProto из {nodeSourceCount} источников серверов{trimmedNote}";
        StatusDetail.Text = summary;
        AppendLog(summary);

        var toTest = kept.Concat(overflow).ToList();
        if (testAfter && toTest.Count > 0)
        {
            var batch = SelectBatch(toTest);
            if (testLimit > 0 && batch.Count > testLimit)
            {
                batch = batch.Take(testLimit).ToList();
            }

            await RunTestAsync(batch, "Автопроверка");
        }

        // Фактически в списке после лимита, а не сколько собрано из источников:
        // «обновлено: серверов 37710» при лимите 400 сбивало с толку.
        return kept.Count;
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        if (!await TryTakeOverAutoAsync())
        {
            return;
        }

        if (!BeginOperation("проверку партии серверов"))
        {
            return;
        }

        try
        {
            var candidates = _rows.Select(r => r.Node).ToList();
            var batch = SelectBatch(candidates);
            if (batch.Count == 0)
            {
                SetStatus("Нет серверов", "Сначала обновите списки");
                return;
            }

            // Ручная проверка может идти дольше стартового окна — продлеваем его
            // на время проверки, чтобы ранее рабочие не выпадали из счётчиков.
            ExtendStartupGrace();
            await RunTestAsync(batch, "Проверка серверов");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Проверка отменена", "Результаты уже проверенных серверов сохранены");
        }
        catch (Exception exception)
        {
            ReportError("Не удалось проверить серверы", exception);
        }
        finally
        {
            EndOperation();
            // Проверка завершена: если устаревших рабочих больше нет, снимаем
            // стартовое окно показа кэша — дальше действует обычное правило 30 минут.
            if (_startupGraceActive && !HasStaleWorkingNodes())
            {
                EndStartupGrace();
                UpdateSummary();
            }
            UpdateConnectionUi();
        }
    }

    private bool _checkingWorkingHeader;

    /// <summary>
    /// Нажатие на кнопку «Проверить» рядом со счётчиком рабочих серверов в шапке:
    /// ручная проверка только серверов, показанных в счётчике, — без поиска новых.
    /// Во время проверки кнопка оранжевая «Остановить», повторное нажатие отменяет её.
    /// </summary>
    private async void OnHeaderWorkingChipClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_checkingWorkingHeader)
        {
            _operation?.Cancel();
            return;
        }

        await RecheckWorkingServersAsync();
    }

    /// <summary>Вид кнопки «Проверить · рабочих» во время ручной проверки.</summary>
    private void SetHeaderWorkingChecking(bool checking)
    {
        _checkingWorkingHeader = checking;
        if (HeaderWorkingChip is null)
        {
            return;
        }

        HeaderWorkingChip.Style = (Style)FindResource(checking
            ? "HeaderWorkingActiveButton"
            : "HeaderWorkingButton");
        HeaderWorkingChip.ToolTip = checking
            ? "Идёт проверка рабочих серверов. Нажмите, чтобы остановить"
            : "Нажмите, чтобы вручную проверить рабочие серверы. Число — сколько рабочих серверов сейчас в списке";
        if (HeaderWorkingActionText is not null)
        {
            HeaderWorkingActionText.Text = checking ? "Остановить" : "Проверить";
        }
    }

    private async Task RecheckWorkingServersAsync()
    {
        if (!await TryTakeOverAutoAsync())
        {
            return;
        }

        if (!BeginOperation("проверку рабочих серверов"))
        {
            return;
        }

        SetHeaderWorkingChecking(true);
        try
        {
            // Ровно те серверы, что сейчас в счётчике «рабочих серверов» (как в
            // HeaderWorkingCount): старые и с провалом в ручную проверку рабочих
            // не попадают, иначе число в строке прогресса не совпадало со щитом.
            var now = DateTime.UtcNow;
            var nodes = AllRows
                .Select(row => row.Node)
                .Where(node => IsCountableForDisplay(node, onlyMine: false, now) &&
                               !string.IsNullOrWhiteSpace(node.OutboundJson))
                .Distinct()
                .OrderBy(node => node.CheckedAtUtc ?? DateTime.MinValue)
                .ToList();
            if (nodes.Count == 0)
            {
                SetStatus("Нет рабочих серверов", "Сначала проверьте серверы или обновите списки");
                return;
            }

            var batchSize = Math.Max(50, _settings.MaxNodesInConfig);
            var tested = 0;
            var before = HeaderWorkingCount();
            ExtendStartupGrace();
            for (var index = 0; index < nodes.Count; index += batchSize)
            {
                _operation!.Token.ThrowIfCancellationRequested();
                var batch = nodes.Skip(index).Take(batchSize).ToList();
                _lastTestSummary = null;
                await RunTestAsync(batch,
                    $"Проверка рабочих серверов ({tested + batch.Count} из {nodes.Count})");
                tested += batch.Count;
                SetStatus("Проверка рабочих серверов",
                    $"Проверено {tested} из {nodes.Count} · рабочих сейчас {HeaderWorkingCount()}");
            }

            var after = HeaderWorkingCount();
            var change = after - before;
            var changeText = change == 0
                ? string.Empty
                : change > 0 ? $" (+{change})" : $" (−{-change})";
            SetStatus("Проверка рабочих завершена",
                $"Проверено {tested} рабочих серверов · рабочих {after}{changeText}");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Проверка рабочих остановлена", "Результаты уже проверенных серверов сохранены");
        }
        catch (Exception exception)
        {
            ReportError("Не удалось проверить рабочие серверы", exception);
        }
        finally
        {
            SetHeaderWorkingChecking(false);
            EndOperation();
            if (_startupGraceActive && !HasStaleWorkingNodes())
            {
                EndStartupGrace();
            }

            UpdateSummary();
            UpdateConnectionUi();
        }
    }

    private async void OnTestAllClick(object sender, RoutedEventArgs e)
    {
        if (!await TryTakeOverAutoAsync())
        {
            return;
        }

        if (!BeginOperation("проверку всех серверов"))
        {
            return;
        }

        try
        {
            var all = _rows
                .Concat(_workingRows)
                .Select(r => r.Node)
                .OrderBy(n => n.DelayMs is not null)
                .ThenBy(n => n.CheckedAtUtc ?? DateTime.MinValue)
                .ToList();
            if (all.Count == 0)
            {
                SetStatus("Нет серверов", "Сначала обновите списки");
                return;
            }

            var batchSize = Math.Max(50, _settings.MaxNodesInConfig);
            var before = NodeCount;
            var tested = 0;
            var newTotal = 0;
            // Долгая ручная проверка всех серверов: продлеваем стартовое окно,
            // чтобы ранее рабочие не выпадали из счётчиков до своей очереди.
            ExtendStartupGrace();
            for (var index = 0; index < all.Count; index += batchSize)
            {
                _operation!.Token.ThrowIfCancellationRequested();
                var batch = all.Skip(index).Take(batchSize).ToList();
                // Состав партии виден сразу в заголовке: «новых N, рабочих M» — чтобы
                // «открыли адрес 40, новых 0» не выглядело как потерянные серверы.
                var batchWorking = batch.Count(n => n.Status == NodeStatus.Working);
                var batchNew = batch.Count - batchWorking;
                _lastTestSummary = null;
                await RunTestAsync(batch,
                    $"Проверка всех серверов ({tested + batch.Count} из {all.Count}: " +
                    $"в партии новых {batchNew}, старых {batchWorking})");
                tested += batch.Count;
                newTotal += _lastTestSummary?.NewWorking ?? 0;
                var removedSoFar = Math.Max(0, before - NodeCount);
                SetStatus("Проверка серверов",
                    $"Идёт проверка: {tested} из {all.Count} · новых рабочих {newTotal} · " +
                    $"удалено {removedSoFar} · рабочих {HeaderWorkingCount()}");
            }

            var removed = Math.Max(0, before - NodeCount);
            SetStatus("Проверка завершена",
                $"Проверено {tested} из {all.Count} серверов · новых рабочих {newTotal} · удалено {removed} · " +
                $"рабочих {HeaderWorkingCount()}");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Проверка остановлена", "Результаты сохранены");
        }
        catch (Exception exception)
        {
            ReportError("Не удалось проверить серверы", exception);
        }
        finally
        {
            EndOperation();
            if (_startupGraceActive && !HasStaleWorkingNodes())
            {
                EndStartupGrace();
                UpdateSummary();
            }
            UpdateConnectionUi();
        }
    }

    private async void OnTestSelectedClick(object sender, RoutedEventArgs e)
    {
        if (!await TryTakeOverAutoAsync())
        {
            return;
        }

        var node = SelectedNode();
        if (node is null)
        {
            MessageBox.Show(this, "Выберите сервер в таблице.", "VieNLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!BeginOperation("проверку сервера"))
        {
            return;
        }

        try
        {
            await RunTestAsync(new[] { node }, "Проверка сервера");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Проверка сервера отменена", string.Empty);
        }
        catch (Exception exception)
        {
            ReportError("Не удалось проверить сервер", exception);
        }
        finally
        {
            EndOperation();
            UpdateConnectionUi();
        }
    }

    private async Task RunTestAsync(IReadOnlyList<ProxyNode> nodes, string title)
    {
        ExtendStartupGrace();
        var connected = _manager.IsConnected;
        var tunConnected = connected && _settings.TunnelMode == TunnelMode.Tun;

        // При активном TUN трафик скрытого ядра ушёл бы в туннель — проверяем
        // только уже загруженные серверы. В системном прокси основное ядро не трогаем:
        // проверка идёт через скрытое ядро на отдельных портах.
        if (tunConnected)
        {
            var loaded = nodes.Where(node => _manager.IsNodeLoaded(node)).ToList();
            if (loaded.Count == 0)
            {
                SetStatus("Проверка недоступна", "При активном TUN проверяются только загруженные серверы. Отключитесь, чтобы проверить остальные.");
                return;
            }

            nodes = loaded;
        }

        SetStatus(title, $"0 из {nodes.Count}…");
        var progress = new Progress<string>(line => StatusDetail.Text = line);

        // TUN-обход перехватывает весь трафик, включая скрытое ядро: на время ручной
        // проверки снимаем его и возвращаем после. zapret и свой обход DPI не трогаем —
        // они ограничены целевыми доменами и соединения к серверам серверов не затрагивают.
        var tunBypassMode = !connected && _tunBypass.IsRunning ? _tunBypass.Mode : (StreamFragmentMode?)null;
        if (tunBypassMode is not null)
        {
            await _tunBypass.StopAsync();
            UpdateTunBypassUi();
            AppendLog("TUN-обход приостановлен на время проверки серверов");
        }

        // Проверка идёт в фоне, а списки трогаем только в UI-потоке:
        // сервер с провалами: рабочий остаётся с отметкой, непроверенный убирается сразу.
        void OnNodeTested(ProxyNode node) => Dispatcher.BeginInvoke(() => ApplyTestedNode(node));

        TestSummary summary;
        try
        {
            summary = tunConnected
                ? await _manager.TestLoadedNodesAsync(
                    nodes, progress, OnNodeTested, _operation!.Token, concurrency: 8, timeoutMs: 3000)
                : await _probe.TestAsync(
                    nodes, _settings, progress, OnNodeTested, _operation!.Token,
                    concurrency: _zapret.IsRunning || _desync.IsRunning ? 3 : (_manager.IsConnected ? 8 : 16),
                    timeoutMs: 3000);
        }
        finally
        {
            // Проверку могли отменить или прервать ошибкой — обновляем строки,
            // чтобы в таблице не осталось устаревших отметок.
            foreach (var row in AllRows.ToList())
            {
                row.Refresh();
            }

            await RepartitionAndSaveAsync();

            if (tunBypassMode is { } bypassMode && !_closing)
            {
                try
                {
                    // Тестовое ядро могло остаться запущенным: освобождаем порты и адаптер.
                    await _manager.DisconnectAsync();
                    await _tunBypass.StartAsync(bypassMode, _settings, null, CancellationToken.None);
                    AppendLog("TUN-обход снова включён после проверки");
                }
                catch (Exception exception)
                {
                    AppLog.Write("tun-bypass", "Не удалось вернуть TUN-обход после проверки", exception);
                }

                UpdateTunBypassUi();
            }
        }

        // Понятный итог партии: сколько было, сколько отсеяно по TCP, сколько реально
        // проверено и сколько из открывших адрес — новые, а сколько старых подтверждено.
        _lastTestSummary = summary;
        var oldConfirmed = Math.Max(0, summary.Working - summary.NewWorking);
        var testedCount = summary.Tested > 0 ? summary.Tested : summary.Total;
        var skipped = Math.Max(0, summary.Total - testedCount);
        var testedText = skipped > 0
            ? $"из {summary.Total} серверов проверено {testedCount} ({skipped} отсеяно по TCP)"
            : $"проверено {summary.Total}";
        StatusDetail.Text = $"Итог партии: {testedText} · открыли адрес {summary.Working} " +
                            $"(новых рабочих {summary.NewWorking}, старых подтверждено {oldConfirmed})" +
                            $" · лучший открывает доменов {summary.BestDomains}";

        // В нижней строке — общий счётчик доступных, как щит в шапке. Число рабочих
        // последней партии (например, 13) рядом со щитом (12) читалось как ошибка счёта.
        var available = AllRows.Count(row => IsCountableForDisplay(
            row.Node, _settings.ConnectOnlyMine, DateTime.UtcNow));
        FooterText.Text = available > 0
            ? $"Доступных серверов: {available}. Подключение — 127.0.0.1:{_manager.ActiveMixedPort}"
            : "Доступных серверов не найдено: проверьте серверы или обновите списки";
        if (available == 0)
        {
            _tray?.ShowBalloon("Серверы не отвечают", "Среди проверенных серверов нет доступных. Попробуйте обновить списки.", warning: true);
        }
    }

}
