using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace VieNLink.Mobile;

public sealed partial class MainActivity : BaseActivity
{
    // ------------------------------------------------------------ поиск серверов

    /// <summary>
    /// Кнопка шапки «Проверить серверы»: проверяет ещё не проверенные серверы в процессе :probe
    /// и показывает ход прямо в шапке, не уводя на другие вкладки. Одно нажатие прогоняет
    /// несколько партий подряд (по 200 серверов), повторное нажатие останавливает поиск
    /// и текущую партию, и очередь следующих.
    /// </summary>
    private async Task FindNodesAsync()
    {
        if (_finding)
        {
            try
            {
                _findCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Прогон уже закончился.
            }

            ProbeClient.Cancel();
            // Кнопка обязана отвечать сразу: если прошлая партия ещё доигрывает отмену,
            // её завершение не должно съедать следующее нажатие.
            _finding = false;
            _headerDetail = "Поиск серверов остановлен";
            _headerDetailUntil = DateTime.UtcNow.AddSeconds(15);
            UpdateFindButton("Проверить серверы");
            RefreshHeader();
            return;
        }

        // Идёт фоновая партия: она уступает место ручному прогону, иначе нажатие
        // «Проверить серверы» просто отменяло бы её и ничего не запускало.
        if (ProbeClient.IsRunning)
        {
            ProbeClient.Cancel();
            await Task.Delay(800);
        }

        // Явное действие пользователя снимает прежнюю остановку.
        ProbeClient.Resume();
        _finding = true;
        // Держим ручной режим на весь прогон (включая перепроверку рабочих после
        // партий новых): иначе фон успевает занять :probe между вызовами.
        var previousManualRun = ProbeClient.BeginManualRun();
        // Ручная проверка перепроверяет и ранее рабочие: на время прогона показываем
        // их в счётчиках (окно продлевается перед каждой партией ниже), чтобы они
        // не выпадали из шапки просто из-за возраста проверки, пока идёт очередь.
        NodeStore.ExtendStartupGrace();
        UpdateProbeBadge();
        // Запоминаем, сколько рабочих было до прогона: в итоговой строке покажем
        // суммарное изменение за прогон.
        _workingBaseline = NodeStore.HeaderSummary().Working;
        var cts = new CancellationTokenSource();
        _findCts = cts;
        var first = $"Проверяю серверы: партия 1 из {ProbeClient.ManualBatches}…";
        _headerDetail = first;
        UpdateFindButton("Остановить поиск");
        RefreshHeader();

        try
        {
            await Task.Run(() => NodeStore.EnsureLoaded(), cts.Token);

            // Поиск новых серверов и перепроверка рабочих — разные проходы.
            // Рабочие не занимают места в партиях поиска: иначе одна и та же десятка
            // живых серверов проверялась бы в каждой партии.
            var (summary, batches) = await ProbeClient.RunBatchesAsync(
                ProbeClient.ManualBatches,
                NodeTester.MaxBatch,
                cts.Token,
                recheckWorking: false,
                batchStarted: (batch, total) => RunOnUiThread(() =>
                {
                    _headerDetail = $"Проверка серверов: партия {batch} из {total}…";
                    RefreshHeader();
                }),
                progress: (batch, state) => RunOnUiThread(() =>
                {
                    // Уточнение результатов показываем понятным текстом, без внутренней
                    // стадии «Подтверждаю провал» и без скачущих технических строк.
                    _headerDetail = state.Stage.StartsWith("Подтверждаю", StringComparison.Ordinal)
                        ? $"Партия {batch} из {ProbeClient.ManualBatches}: уточняю результаты…"
                        : state.Total > 0
                            ? $"Партия {batch} из {ProbeClient.ManualBatches}: " +
                              $"проверено {state.Tested} из {state.Total}" +
                              (state.NewWorking > 0 ? $", новых рабочих {state.NewWorking}" : string.Empty)
                            : $"Проверка серверов: партия {batch} из {ProbeClient.ManualBatches}…";
                    RefreshHeader();
                }),
                batchFinished: (batch, totalBatches, result) => RunOnUiThread(() =>
                {
                    _headerDetail = result.Tested > 0
                        ? $"Партия {batch} из {totalBatches}: проверено {result.Tested}" +
                          (result.NewWorking > 0 ? $", новых рабочих {result.NewWorking}" : string.Empty)
                        : $"Партия {batch} из {totalBatches}: проверять нечего";
                    RefreshHeader();
                }));

            // Отдельный проход по уже рабочим серверам: их немного, и они важнее
            // найденных только что. Показываем его другой строкой.
            var recheckedWorking = 0;
            var recheckedAlive = 0;
            if (!cts.IsCancellationRequested && NodeStore.WorkingCount > 0)
            {
                RunOnUiThread(() =>
                {
                    _headerDetail = "Проверка рабочих серверов…";
                    RefreshHeader();
                });
                var workingProgress = new Progress<ProbeProgress>(state => RunOnUiThread(() =>
                {
                    _headerDetail = state.Stage.StartsWith("Подтверждаю", StringComparison.Ordinal)
                        ? "Проверка рабочих серверов: уточняю результаты…"
                        : state.Total > 0
                            ? $"Проверка рабочих серверов: {state.Tested} из {state.Total}" +
                              (state.Working > 0 ? $", работают {state.Working}" : string.Empty)
                            : "Проверка рабочих серверов…";
                    RefreshHeader();
                }));
                NodeStore.ExtendStartupGrace();
                var recheck = await ProbeClient.RunBatchAsync(
                    NodeTester.MaxBatch, cts.Token, workingProgress, workingOnly: true, manual: true);
                recheckedWorking = recheck.Tested;
                recheckedAlive = recheck.Working;
                NodeStore.EndStartupGraceIfNoStale();
            }

            var live = NodeStore.HeaderSummary().Working;
            var change = live - _workingBaseline;
            var changeText = change == 0
                ? string.Empty
                : change > 0 ? $" (+{change})" : $" (−{-change})";
            _headerDetail = cts.IsCancellationRequested
                ? "Проверка серверов остановлена"
                : summary.Tested == 0
                    ? summary.Error ?? "Проверять нечего: все серверы проверены недавно"
                    : $"Проверка завершена: проверено {summary.Tested} серверов" +
                      (recheckedWorking > 0
                          ? $", перепроверено рабочих {recheckedWorking} (работают {recheckedAlive})"
                          : string.Empty) +
                      $". Рабочих серверов: {live}{changeText}";
        }
        catch (System.OperationCanceledException)
        {
            _headerDetail = "Поиск серверов остановлен";
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Проверка серверов из шапки не удалась", exception);
            _headerDetail = "Проверка серверов не удалась: " + exception.Message;
        }
        finally
        {
            var mine = ReferenceEquals(_findCts, cts);
            if (mine)
            {
                _findCts = null;
                _finding = false;
                _headerDetailUntil = DateTime.UtcNow.AddSeconds(20);
                UpdateProbeBadge();
                // Итог прогона — в кэш сразу, не дожидаясь пятиминутной очереди.
                _ = Task.Run(() => NodeStore.SaveNodes(force: true));
                UpdateFindButton("Проверить серверы");
                RefreshHeader();
            }

            ProbeClient.EndManualRun(previousManualRun);
            cts.Dispose();
        }
    }

    /// <summary>
    /// Ручная перепроверка именно рабочих серверов (нажатие на значок «рабочих серверов»
    /// в шапке). Проверяет все серверы со статусом «рабочий» партиями по 200, без поиска
    /// новых: показывает ход в шапке, продлевает стартовое окно на время проходов и
    /// снимает его, когда устаревших не осталось. Повторное нажатие останавливает.
    /// </summary>
    private async Task RecheckWorkingServersAsync()
    {
        if (_workingCheckRunning)
        {
            try
            {
                _findCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Прогон уже закончился.
            }

            // Не ставим всю фоновую автоматику на паузу из-за остановки ручной
            // проверки: гасим только текущий прогон, состояние кнопки сбросит
            // завершение задачи.
            ProbeClient.StopCurrent();
            _headerDetail = "Останавливаю проверку рабочих…";
            _headerDetailUntil = DateTime.MaxValue;
            RefreshHeader();
            return;
        }

        if (_finding)
        {
            // Идёт другой ручной поиск (например, «Проверить серверы»): не запускаем
            // две проверки одновременно — останавливаем его и ждём завершения.
            try
            {
                _findCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Прогон уже закончился.
            }

            ProbeClient.StopCurrent();
            for (var wait = 0; wait < 20 && _finding; wait++)
            {
                await Task.Delay(150);
            }

            if (_finding)
            {
                Ui.Toast(this, "Дождитесь окончания текущей проверки");
                return;
            }
        }

        if (_connecting)
        {
            Ui.Toast(this, "Дождитесь окончания подключения");
            return;
        }

        // Пока идёт ручная проверка рабочих, фоновый планировщик не вклинивается
        // между партиями: иначе :probe занят другой партией и ручная проверка
        // обрывается с «Проверка уже идёт» (конфликт двух проверок).
        var previousManualRun = ProbeClient.BeginManualRun();
        _finding = true;
        ApplyWorkingCheckState(true);
        // Автоматический такт не должен перепроверять рабочих сразу после ручной:
        // иначе счётчик в шапке «прыгает» (было 35 → 32 → 35).
        ProbeScheduler.NotifyManualWorkingCheck();
        NodeStore.ExtendStartupGrace();
        UpdateProbeBadge();
        _workingBaseline = NodeStore.HeaderSummary().Working;
        var cts = new CancellationTokenSource();
        _findCts = cts;
        _headerDetail = "Проверка рабочих серверов…";
        _headerDetailUntil = DateTime.MaxValue;
        UpdateFindButton("Остановить поиск");
        RefreshHeader();

        try
        {
            // Проверяем ровно те серверы, которые сейчас показаны в счётчике
            // «рабочих серверов» (IsCountableForDisplay, как в HeaderSummary), а не
            // все записи со статусом Working (там ещё старые и с провалом — их было
            // на 40 больше, и в шапке появлялось «0 из 117» при 78 рабочих).
            var targets = await Task.Run(() =>
            {
                NodeStore.EnsureLoaded();
                var now = DateTime.UtcNow;
                var grace = NodeStore.StartupGraceActive;
                return NodeStore.Snapshot()
                    .Where(node => NodeAvailability.IsCountableForDisplay(
                        node, onlyMine: false, now, grace))
                    .OrderBy(node => node.CheckedAtUtc ?? DateTime.MinValue)
                    .ToList();
            }, cts.Token);
            if (targets.Count == 0)
            {
                _headerDetail = "Рабочих серверов для проверки нет";
                _headerDetailUntil = DateTime.UtcNow.AddSeconds(20);
                return;
            }

            var batches = Math.Max(1,
                (int)Math.Ceiling(targets.Count / (double)NodeTester.MaxBatch));
            var tested = 0;
            var alive = 0;
            for (var batch = 1; batch <= batches && !cts.IsCancellationRequested; batch++)
            {
                var number = batch;
                var chunk = targets
                    .Skip((number - 1) * NodeTester.MaxBatch)
                    .Take(NodeTester.MaxBatch)
                    .ToList();
                if (chunk.Count == 0)
                {
                    break;
                }

                _headerDetail = batches > 1
                    ? $"Проверка рабочих серверов: партия {number} из {batches}…"
                    : "Проверка рабочих серверов…";
                RefreshHeader();
                var progress = new Progress<ProbeProgress>(state => RunOnUiThread(() =>
                {
                    _headerDetail = state.Stage.StartsWith("Подтверждаю", StringComparison.Ordinal)
                        ? "Проверка рабочих серверов: уточняю результаты…"
                        : state.Total > 0
                            ? $"Проверка рабочих серверов: проверено {state.Tested}" +
                              (state.Working > 0 ? $", работают {state.Working}" : string.Empty)
                            : "Проверка рабочих серверов…";
                    RefreshHeader();
                }));
                // Явное действие пользователя: RunUserAsync сам отменяет фоновую
                // партию, дожидается освобождения :probe и повторяет попытку при
                // «Проверка уже идёт». TCP-предпроверка внутри не считает провалом
                // недоступный по TCP рабочий сервер, но и не выбрасывает его из партии.
                var summary = await ProbeClient.RunUserAsync(
                    chunk,
                    cts.Token,
                    progress,
                    fullDomains: false);
                if (summary.Error is not null && summary.Tested == 0)
                {
                    _headerDetail = summary.Error;
                    _headerDetailUntil = DateTime.UtcNow.AddSeconds(20);
                    break;
                }

                tested += summary.Tested;
                alive += summary.Working;
                NodeStore.ExtendStartupGrace();
            }

            NodeStore.EndStartupGraceIfNoStale();
            NodeStore.InvalidateCountsNow();
            ProbeScheduler.NotifyManualWorkingCheck();
            var live = NodeStore.HeaderSummary().Working;
            var change = live - _workingBaseline;
            var changeText = change == 0
                ? string.Empty
                : change > 0 ? $" (+{change})" : $" (−{-change})";
            _headerDetail = cts.IsCancellationRequested
                ? "Проверка рабочих серверов остановлена"
                : tested == 0
                    ? "Рабочих серверов для проверки нет"
                    : $"Проверка рабочих серверов завершена: проверено {tested} из {targets.Count}, " +
                      $"работают {alive}. Рабочих серверов в списке: {live}{changeText}";
            _headerDetailUntil = DateTime.UtcNow.AddSeconds(20);
        }
        catch (System.OperationCanceledException)
        {
            _headerDetail = "Проверка рабочих серверов остановлена";
            _headerDetailUntil = DateTime.UtcNow.AddSeconds(15);
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Проверка рабочих серверов из шапки не удалась", exception);
            _headerDetail = "Проверка рабочих не удалась: " + exception.Message;
            _headerDetailUntil = DateTime.UtcNow.AddSeconds(20);
        }
        finally
        {
            var mine = ReferenceEquals(_findCts, cts);
            if (mine)
            {
                _findCts = null;
                _finding = false;
                ApplyWorkingCheckState(false);
                UpdateProbeBadge();
                _ = Task.Run(() => NodeStore.SaveNodes(force: true));
                UpdateFindButton("Проверить серверы");
                RefreshHeader();
            }

            ProbeClient.EndManualRun(previousManualRun);
            cts.Dispose();
        }
    }

    /// <summary>
    /// Вид кнопки «Проверить» в зависимости от хода ручной проверки рабочих серверов:
    /// обычно зелёная «Проверить», во время проверки — оранжевая «Остановить» с
    /// вращающимся значком обновления.
    /// </summary>
    private void ApplyWorkingCheckState(bool checking)
    {
        _workingCheckRunning = checking;
        if (_workingCheckButton is null)
        {
            return;
        }

        var tone = checking ? P.Warning : P.Positive;
        _workingCheckButton.Background = Ui.PressableGradient(
            this,
            tone,
            Ui.Blend(tone, Color.Black, 0.28f),
            Ui.Blend(tone, Color.White, 0.16f),
            Ui.Blend(tone, Color.Black, 0.12f),
            12,
            Ui.Blend(tone, Color.White, 0.34f),
            1.2f);
        _workingCheckButton.ContentDescription = checking
            ? "Идёт проверка рабочих серверов. Нажмите, чтобы остановить"
            : "Проверить рабочие серверы";
        if (_workingCheckLabel is not null)
        {
            _workingCheckLabel.Text = checking ? "Остановить" : "Проверить";
        }

        if (checking)
        {
            StartWorkingSpin();
        }
        else
        {
            _workingSpin = false;
            _workingRefreshIcon?.Animate()?.Cancel();
            if (_workingRefreshIcon is not null)
            {
                _workingRefreshIcon.Rotation = 0f;
            }
        }
    }

    /// <summary>Непрерывное вращение значка обновления, пока идёт проверка рабочих.</summary>
    private void StartWorkingSpin()
    {
        var icon = _workingRefreshIcon;
        if (icon is null || !_workingCheckRunning)
        {
            _workingSpin = false;
            return;
        }

        _workingSpin = true;
        icon.Rotation = 0f;
        icon.Animate()?.Rotation(360f)?.SetDuration(900)?.Start();
        new Handler(Looper.MainLooper!).PostDelayed(() =>
        {
            if (_workingSpin && ReferenceEquals(icon, _workingRefreshIcon))
            {
                StartWorkingSpin();
            }
            else if (ReferenceEquals(icon, _workingRefreshIcon))
            {
                icon.Rotation = 0f;
            }
        }, 900);
    }

    /// <summary>
    /// Кнопка авто-проверки: показывает, включена ли она, и переключает её.
    /// Включена — приложение само проверяет серверы и отсев; выключена — только вручную.
    /// </summary>
    private void UpdateAutoButton()
    {
        if (_autoButton is null)
        {
            return;
        }

        var enabled = SettingsStore.Current.IdleTestEnabled &&
                      AndroidSettingsStore.Current.AutoProbe;
        var autoLabel = Ui.IsCompactLayout ? "Авто: " : "Авто-проверка: ";
        SetText(_autoButton, (enabled ? "● " : "○ ") + autoLabel + (enabled ? "вкл" : "выкл"),
            enabled ? P.Positive : P.MutedStrong);
    }

    private void ToggleAutoCheck()
    {
        var settings = SettingsStore.Current;
        var enabled = !settings.IdleTestEnabled;
        settings.IdleTestEnabled = enabled;
        AndroidSettingsStore.Current.AutoProbe = enabled;
        SettingsStore.Save();
        AndroidSettingsStore.Save();
        if (enabled)
        {
            ProbeScheduler.Start(this);
        }
        else
        {
            ProbeScheduler.Stop();
        }

        UpdateAutoButton();
        Ui.Toast(this, enabled ? "Авто-проверка включена" : "Авто-проверка выключена");
        RefreshHeader();
    }
}
