using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace VieNLink;

public partial class MainWindow
{
    private readonly ObservableCollection<RejectedNodeRow> _rejectedRows = new();
    private ICollectionView? _rejectedView;
    private string? _rejectedService;

    /// <summary>Загружает файл отсева и подключает его к вкладке.</summary>
    private void InitializeRejectedRows()
    {
        _rejectedView = CollectionViewSource.GetDefaultView(_rejectedRows);
        _rejectedView.Filter = FilterRejected;
        if (RejectedGrid is not null)
        {
            RejectedGrid.ItemsSource = _rejectedView;
        }

        ReloadRejected();
        UpdateRejectedAutoButton();
    }

    private void ReloadRejected()
    {
        var items = RejectedNodeStore.Load();
        _rejectedRows.Clear();
        foreach (var item in items)
        {
            _rejectedRows.Add(new RejectedNodeRow(item));
        }

        _rejectedView?.Refresh();
        UpdateRejectedSummary();
    }

    /// <summary>Кладёт переставший работать сервер в отдельный файл для ручной перепроверки.</summary>
    private void ArchiveRejectedNode(ProxyNode node)
    {
        // В отсев попадают только те, кто раньше реально работал. Мусорные
        // непроверенные серверы просто удаляются и не занимают место.
        // FailCount >= RemoveAfterFailures бывает только у рабочего сервера:
        // непроверенный отсеивается уже на втором провале. Это страхует случай,
        // когда быстрая проверка одного сервиса стёрла флаги успеха, — иначе
        // сервер исчезал бы и из «Рабочих», и из «Отсева».
        if (!NodeAvailability.HasSuccess(node) &&
            node.FailCount < NodeLimits.RemoveAfterFailures)
        {
            return;
        }

        RejectedNodeStore.Add(node, RejectedNode.Describe(node));
        ReloadRejected();
    }

    /// <summary>
    /// Убирает из отсева «фантомные» записи: сервер уже лежит в рабочем списке.
    /// Старый откат партии сначала писал сервер в отсев, а потом возвращал статус,
    /// из-за чего рабочий сервер годами висел в отсеве. Настоящий отсев — это только
    /// те, кого в рабочем списке нет.
    /// </summary>
    private void DropWorkingFromRejected()
    {
        var working = new HashSet<string>(
            _workingRows.Select(row => row.Id), StringComparer.OrdinalIgnoreCase);
        if (working.Count == 0)
        {
            return;
        }

        var items = RejectedNodeStore.Load();
        var ghosts = items
            .Where(item => item.Node is not null && working.Contains(item.Node.Id))
            .Select(item => item.Node.Id)
            .ToList();
        if (ghosts.Count == 0)
        {
            return;
        }

        RejectedNodeStore.Remove(ghosts);
        AppLog.Write("nodes", $"Из отсева убрано {ghosts.Count}: сервер уже в рабочем списке");
        ReloadRejected();
    }

    private bool FilterRejected(object item)
    {
        if (item is not RejectedNodeRow row)
        {
            return false;
        }

        return _rejectedService switch
        {
            "youtube" => row.Node.YoutubeOk == true,
            "telegram" => row.Node.TelegramOk == true,
            "discord" => row.Node.DiscordOk == true,
            "universal" => row.Node.UniversalOk == true,
            _ => true,
        };
    }

    private void OnRejectedServiceChecked(object sender, RoutedEventArgs e)
    {
        _rejectedService = ((sender as RadioButton)?.Tag as string) switch
        {
            "youtube" => "youtube",
            "telegram" => "telegram",
            "discord" => "discord",
            "universal" => "universal",
            _ => null,
        };
        _rejectedView?.Refresh();
    }

    private void UpdateRejectedSummary()
    {
        if (RejectedSummaryText is null)
        {
            return;
        }

        var total = _rejectedRows.Count;
        var youtube = _rejectedRows.Count(row => row.Node.YoutubeOk == true);
        var telegram = _rejectedRows.Count(row => row.Node.TelegramOk == true);
        var discord = _rejectedRows.Count(row => row.Node.DiscordOk == true);
        var universal = _rejectedRows.Count(row => row.Node.UniversalOk == true);
        var working = _rejectedRows.Count(row => row.Node.Status == NodeStatus.Working);
        RejectedSummaryText.Text =
            $"Всего в отсеве: {total} · проверка прошла: {working} · YouTube: {youtube} · " +
            $"Telegram: {telegram} · Discord: {discord} · Универсальный: {universal}";
    }

    private async void OnRecheckRejectedClick(object sender, RoutedEventArgs e)
    {
        var rows = RejectedGrid?.SelectedItems?.OfType<RejectedNodeRow>().ToList() ?? new List<RejectedNodeRow>();
        if (rows.Count == 0)
        {
            SetStatus("Ничего не выбрано", "Выберите сервер в отсеве");
            return;
        }

        await RecheckRejectedAsync(rows, removeFailed: true);
    }

    private async void OnRecheckAllRejectedClick(object sender, RoutedEventArgs e)
    {
        // В отсеве может быть больше 200 записей: проверяем первые 200 (как и раньше),
        // но явно пишем на вкладке, сколько проверяется и сколько всего.
        var all = (_rejectedView?.Cast<RejectedNodeRow>() ?? _rejectedRows).ToList();
        var rows = all.Take(200).ToList();
        if (rows.Count == 0)
        {
            SetStatus("Отсев пуст", "Перепроверять нечего");
            return;
        }

        if (all.Count > rows.Count)
        {
            SetRejectedProgress($"Проверяю первые {rows.Count} из {all.Count} серверов отсева (лимит 200)…");
        }

        await RecheckRejectedAsync(rows, removeFailed: true);
    }

    /// <summary>Строка хода/итога перепроверки отсева на вкладке «Отсев — Перепроверка».</summary>
    private void SetRejectedProgress(string text)
    {
        if (RejectedProgressText is null)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            RejectedProgressText.Text = text;
        }
        else
        {
            Dispatcher.BeginInvoke(new Action(() => RejectedProgressText.Text = text));
        }
    }

    private static string ShortNames(IEnumerable<string> names, int max = 8)
    {
        var list = names.Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
        if (list.Count == 0)
        {
            return string.Empty;
        }

        return list.Count <= max
            ? string.Join(", ", list)
            : string.Join(", ", list.Take(max)) + $" и ещё {list.Count - max}";
    }

    /// <summary>
    /// Перепроверка серверов из отсева. Ручная (кнопки «Перепроверить выбранные»/«Перепроверить
    /// все»): открывшиеся возвращаются в рабочие, неработающие полностью удаляются из отсева.
    /// Авто-перепроверка (<paramref name="removeFailed"/> = false): неработающие остаются в отсеве
    /// до следующего прохода, чтобы фоновый проход не вычистил весь список.
    /// Ход проверки виден на вкладке отсева: имя проверяемого сервера, счётчик и результат.
    /// </summary>
    private async Task RecheckRejectedAsync(IReadOnlyList<RejectedNodeRow> rows, bool removeFailed = false)
    {
        if (!BeginOperation("перепроверку отсева"))
        {
            return;
        }

        var total = rows.Count;
        var done = 0;
        var okSoFar = 0;
        var failedSoFar = 0;
        try
        {
            SetStatus("Перепроверяю отсев", $"{total} серверов…");
            SetRejectedProgress($"Проверяю отсев: 0 из {total}…");
            var nodes = rows.Select(row => row.Entry.Node).ToList();
            var progress = new Progress<string>(line => StatusDetail.Text = line);
            var summary = await _probe.TestAsync(
                nodes,
                _settings,
                progress,
                node =>
                {
                    // onNodeTested вызывается из рабочих потоков (и повторно для
                    // подтверждённых провалов) — обновление вкладки через Dispatcher.
                    var checkedCount = Interlocked.Increment(ref done);
                    var working = node.Status == NodeStatus.Working;
                    if (working)
                    {
                        Interlocked.Increment(ref okSoFar);
                    }
                    else
                    {
                        Interlocked.Increment(ref failedSoFar);
                    }

                    var result = working
                        ? "работает → в рабочие"
                        : removeFailed ? "не работает → удалён из отсева" : "не работает";
                    var line = $"Проверяю отсев ({checkedCount} из {total}): {node.Name} — {result}";
                    SetRejectedProgress(line);
                    AppLog.Write("probe", "Отсев: " + line);
                },
                _operation!.Token,
                concurrency: 3,
                timeoutMs: 4000);

            var recovered = nodes
                .Where(node => node.Status == NodeStatus.Working)
                .ToList();
            var failed = nodes
                .Where(node => node.Status != NodeStatus.Working)
                .ToList();

            // Успешные сразу возвращаем в рабочие: это та же проверка, что и кнопка,
            // а не отдельное ручное решение. Из отсева они при этом удаляются.
            if (recovered.Count > 0)
            {
                RestoreRejectedNodes(recovered, "Перепроверка отсева",
                    $"В рабочие возвращено: {recovered.Count}");
            }

            if (removeFailed)
            {
                // Ручная перепроверка: неработающие серверы полностью удаляем из отсева.
                if (failed.Count > 0)
                {
                    RejectedNodeStore.Remove(failed.Select(node => node.Id));
                }
            }
            else
            {
                // Авто-перепроверка: неработающие остаются в отсеве до следующего прохода.
                var remaining = RejectedNodeStore.Load();
                var testedById = nodes.ToDictionary(node => node.Id, StringComparer.OrdinalIgnoreCase);
                var changed = false;
                foreach (var item in remaining)
                {
                    if (testedById.TryGetValue(item.Node.Id, out var tested))
                    {
                        item.Node = tested;
                        item.RejectedAtUtc = DateTime.UtcNow;
                        changed = true;
                    }
                }

                if (changed)
                {
                    RejectedNodeStore.Save(remaining);
                }
            }

            ReloadRejected();
            var recoveredNames = ShortNames(recovered.Select(node => node.Name));
            var failedNames = ShortNames(failed.Select(node => node.Name));
            var resultText = removeFailed
                ? $"Проверено {total} серверов: в рабочие {recovered.Count}" +
                  (recovered.Count > 0 ? $" ({recoveredNames})" : string.Empty) +
                  $" · удалено из отсева {failed.Count}" +
                  (failed.Count > 0 ? $" ({failedNames})" : string.Empty)
                : $"Авто-перепроверка: проверено {total}, в рабочие {recovered.Count}, " +
                  $"осталось в отсеве {failed.Count}";
            SetRejectedProgress(resultText);
            SetStatus("Перепроверка отсева",
                $"Проверено {total}: в рабочие {recovered.Count}, " +
                (removeFailed ? $"удалено из отсева {failed.Count}" : $"осталось в отсеве {failed.Count}") +
                $", доменов: {summary.BestDomains}.");
            var logLine = $"Отсев: перепроверено {total}, в рабочие {recovered.Count}" +
                          (recovered.Count > 0 ? $" ({string.Join(", ", recovered.Select(node => node.Name))})" : string.Empty) +
                          (removeFailed
                              ? $", удалено из отсева {failed.Count}" +
                                (failed.Count > 0 ? $" ({string.Join(", ", failed.Select(node => node.Name))})" : string.Empty)
                              : $", осталось в отсеве {failed.Count}");
            AppendLog(logLine);
            AppLog.Write("probe", logLine + (removeFailed ? " [вручную]" : " [авто]"));
        }
        catch (OperationCanceledException)
        {
            SetStatus("Перепроверка отсева отменена", string.Empty);
            SetRejectedProgress($"Перепроверка отсева отменена: проверено {done} из {total}");
        }
        catch (Exception exception)
        {
            ReportError("Не удалось перепроверить отсев", exception);
            SetRejectedProgress("Ошибка перепроверки отсева: " + exception.Message);
        }
        finally
        {
            EndOperation();
        }
    }

    /// <summary>Кнопка «Авто-перепроверка» на вкладке отсева.</summary>
    private void OnToggleRejectedAutoClick(object sender, RoutedEventArgs e)
    {
        _settings.AutoRecheckRejected = !_settings.AutoRecheckRejected;
        SaveSettings();
        UpdateRejectedAutoButton();
        SetStatus("Авто-перепроверка отсева",
            _settings.AutoRecheckRejected ? "включена — раз в 6 часов, только просроченные" : "выключена");
    }

    private void UpdateRejectedAutoButton()
    {
        if (RejectedAutoButton is null)
        {
            return;
        }

        RejectedAutoButton.Content = _settings.AutoRecheckRejected
            ? "● Авто-перепроверка: вкл"
            : "○ Авто-перепроверка: выкл";
    }

    private async void OnRejectConnectClick(object sender, RoutedEventArgs e)
    {
        if (RejectedGrid?.SelectedItem is not RejectedNodeRow row)
        {
            SetStatus("Ничего не выбрано", "Выберите сервер в отсеве");
            return;
        }

        var node = row.Entry.Node;
        await ConnectAsync(node);
        if (_manager.IsConnected)
        {
            if (_manager.CurrentNode is { } current &&
                current.Id.Equals(node.Id, StringComparison.OrdinalIgnoreCase))
            {
                // Реальный трафик через сервер — лучшее доказательство, что он рабочий.
                // Возвращаем в рабочий список сразу; скрытая проверка могла ошибиться.
                RestoreRejectedNodes(new[] { node }, "VPN подключён",
                    $"«{node.Name}» возвращён в рабочие: через него идёт трафик");
            }
            else
            {
                // Подключился запасной: иначе статус «Сервер не подключился» висел,
                // хотя прокси уже работает и видео идёт через другой сервер.
                var backup = _manager.CurrentNode?.Name ?? "запасной сервер";
                SetStatus("Подключён запасной сервер",
                    $"«{node.Name}» не открыл сайт — работает «{backup}». Сервер остался в отсеве");
            }
        }
        else
        {
            SetStatus("Сервер не подключился", "Остался в отсеве для следующей попытки");
        }
    }

    private void OnRejectCancelClick(object sender, RoutedEventArgs e)
    {
        _operation?.Cancel();
        SetStatus("Отмена", "Останавливаю текущую перепроверку/подключение");
    }

    private void OnRejectNextClick(object sender, RoutedEventArgs e)
    {
        if (RejectedGrid is null || RejectedGrid.Items.Count == 0)
        {
            return;
        }

        var index = RejectedGrid.SelectedIndex;
        index = index < 0 || index + 1 >= RejectedGrid.Items.Count ? 0 : index + 1;
        RejectedGrid.SelectedIndex = index;
        RejectedGrid.ScrollIntoView(RejectedGrid.SelectedItem);
        if (RejectedGrid.SelectedItem is RejectedNodeRow row)
        {
            SetStatus("Следующий в отсеве", row.Name + " · " + row.ServerPort);
        }
    }

    private void OnRejectReturnClick(object sender, RoutedEventArgs e)
    {
        var rows = RejectedGrid?.SelectedItems?.OfType<RejectedNodeRow>().ToList() ?? new List<RejectedNodeRow>();
        if (rows.Count == 0)
        {
            SetStatus("Ничего не выбрано", "Выберите сервер в отсеве");
            return;
        }

        RestoreRejectedNodes(rows.Select(row => row.Entry.Node).ToList(),
            "Возвращено в рабочие", string.Empty);
    }

    /// <summary>
    /// Возвращает серверы из отсева в рабочий список. Используется кнопкой «Вернуть»
    /// и успешным подключением: если через сервер реально пошёл трафик, он рабочий,
    /// даже если скрытая проверка его забраковала.
    /// </summary>
    private void RestoreRejectedNodes(IReadOnlyList<ProxyNode> nodes, string title, string detail)
    {
        var now = DateTime.UtcNow;
        foreach (var node in nodes)
        {
            // Ручное возвращение: пользователь сам решил, что сервер нужно вернуть.
            node.Status = NodeStatus.Working;
            node.FailCount = 0;
            // Свежая отметка проверки — иначе IsCountable/IsUsable не засчитают сервер
            // (последний успех старше часа) и он «пропадёт» из счётчиков.
            node.CheckedAtUtc = now;
            // Возвращённый сервер снова в списке — не должен выпасть
            // по сроку давности при следующей загрузке кэша.
            node.LastSeenUtc = now;
        }

        MergeNodes(nodes);
        var ids = nodes.Select(node => node.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var present = AllRows
            .Select(row => row.Node.Id)
            .Where(ids.Contains)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (present.Count > 0)
        {
            RejectedNodeStore.Remove(present);
        }

        ReloadRejected();
        SetStatus(title, string.IsNullOrEmpty(detail)
            ? $"{present.Count} из {nodes.Count}"
            : detail);
    }

    private void OnRemoveRejectedClick(object sender, RoutedEventArgs e)
    {
        var rows = RejectedGrid?.SelectedItems?.OfType<RejectedNodeRow>().ToList() ?? new List<RejectedNodeRow>();
        if (rows.Count == 0)
        {
            SetStatus("Ничего не выбрано", "Выберите сервер в отсеве");
            return;
        }

        RejectedNodeStore.Remove(rows.Select(row => row.Node.Id));
        ReloadRejected();
        SetStatus("Удалено из отсева",
            $"удалено {rows.Count}, в отсеве осталось {_rejectedRows.Count}");
    }
}
