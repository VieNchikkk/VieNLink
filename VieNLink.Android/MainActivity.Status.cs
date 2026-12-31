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
    /// Меняет текст, только если он отличается. Шапка перерисовывается каждые 3 секунды
    /// и по ходу проверки; лишнее присваивание TextView.Text каждый раз вызывает
    /// пересчёт разметки и перерисовку — на телефоне это заметная работа впустую.
    /// </summary>
    private static void SetText(TextView? view, string text)
    {
        if (view is null || string.Equals(view.Text, text, StringComparison.Ordinal))
        {
            return;
        }

        view.Text = text;
    }

    /// <summary>Текст вместе с цветом: цвет тоже ставится только при изменении.</summary>
    private static void SetText(TextView? view, string text, Color color)
    {
        if (view is null)
        {
            return;
        }

        SetText(view, text);
        SetTextColor(view, color);
    }

    private static void SetTextColor(TextView? view, Color color)
    {
        if (view is not null && view.CurrentTextColor != color.ToArgb())
        {
            view.SetTextColor(color);
        }
    }

    private static void SetVisibility(View? view, ViewStates state)
    {
        if (view is not null && view.Visibility != state)
        {
            view.Visibility = state;
        }
    }

    /// <summary>
    /// Поток /traffic Clash API: байты за последнюю секунду. Считаем суммарный трафик
    /// сессии, как в шапке Windows, пока экран активен.
    /// </summary>
    private void EnsureTrafficMonitor()
    {
        if (_trafficCts is not null ||
            TunnelService.State != TunnelState.Running ||
            !CoreRuntime.IsRunning ||
            !NodeStore.Settings.ShowTraffic)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _trafficCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                using var api = new ClashApiClient(CoreRuntime.ApiPort, CoreRuntime.ApiSecret);
                await api.StreamTrafficAsync((up, down) =>
                {
                    Interlocked.Add(ref _upBytes, up);
                    Interlocked.Add(ref _downBytes, down);
                    if (DateTime.UtcNow - _lastTrafficUi > TimeSpan.FromSeconds(1))
                    {
                        _lastTrafficUi = DateTime.UtcNow;
                        RunOnUiThread(RefreshHeader);
                    }
                }, cts.Token);
            }
            catch (System.OperationCanceledException)
            {
                // Поток остановлен при уходе с экрана или отключении.
            }
            catch (Exception exception)
            {
                AppLog.Write("traffic", "Поток трафика Clash API не удался", exception);
            }
            finally
            {
                if (ReferenceEquals(_trafficCts, cts))
                {
                    _trafficCts = null;
                }

                cts.Dispose();
            }
        });
    }

    private void StopTrafficMonitor()
    {
        try
        {
            _trafficCts?.Cancel();
        }
        catch (Exception)
        {
            // Поток мог уже закрыться.
        }

        _trafficCts = null;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes + " Б";
        }

        if (bytes < 1024L * 1024)
        {
            return (bytes / 1024.0).ToString("0.#") + " КБ";
        }

        if (bytes < 1024L * 1024 * 1024)
        {
            return (bytes / 1024.0 / 1024.0).ToString("0.#") + " МБ";
        }

        return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.##") + " ГБ";
    }

    private async Task EnsureExitAsync()
    {
        if (_exitBusy || TunnelService.State != TunnelState.Running)
        {
            return;
        }

        // В TUN-обходе внешний IP не меняется, а запрос к сервису определения выхода
        // сам идёт через обход и обычно не проходит — не показываем «не определён».
        var showExit = NodeStore.Settings.ShowExitInfo && !TunnelService.IsBypassMode;
        var showSpeed = NodeStore.Settings.ShowTraffic;
        if (!showExit && !showSpeed)
        {
            return;
        }

        _exitBusy = true;
        _lastExitAttempt = DateTime.UtcNow;
        try
        {
            if (showExit)
            {
                var info = await NetworkProbe.LookupExitAsync(CancellationToken.None);
                _exitFailed = info is null;
                if (info is not null)
                {
                    RunOnUiThread(RefreshHeader);
                    TunnelService.RefreshServerInfo();
                }
                else if (TunnelService.State == TunnelState.Running)
                {
                    // Выход не определился — возможно, сервер отдаёт только заголовки.
                    // Запускаем проверку реальными байтами, не дожидаясь конца замера.
                    TunnelService.RequestHealthCheck();
                }
            }

            // Скорость меряем независимо от страны выхода: один запрос через сервер.
            if (showSpeed && !_speedMeasured)
            {
                _speedMeasured = true;
                var speed = await NetworkProbe.MeasureSpeedAsync(CancellationToken.None);
                if (speed is not null)
                {
                    RunOnUiThread(RefreshHeader);
                }
                else
                {
                    // Ни один адрес не отдал данные через сервер — проверяем туннель
                    // сразу и разрешаем повтор замера в следующем такте (30 с),
                    // если сервер останется прежним.
                    _speedMeasured = false;
                    TunnelService.RequestHealthCheck();
                }
            }
        }
        finally
        {
            _exitBusy = false;
        }
    }

    private async Task RunSpeedAsync(bool silent)
    {
        if (TunnelService.State != TunnelState.Running || !CoreRuntime.IsRunning)
        {
            if (!silent)
            {
                Ui.Toast(this, "Сначала подключитесь к серверу");
            }

            return;
        }

        if (!silent)
        {
            SetConnectionStatus("Замеряю скорость через сервер…");
        }

        var speed = await NetworkProbe.MeasureSpeedAsync(CancellationToken.None);
        RunOnUiThread(() =>
        {
            RefreshHeader();
            if (!silent)
            {
                Ui.Toast(this, speed is null ? "Замер не удался" : $"Скорость: {speed:0.#} Мбит/с");
                SetConnectionStatus(speed is null ? "Замер не удался" : $"Скорость: {speed:0.#} Мбит/с");
            }
        });
    }

    private void UpdateFindButton(string text) => RunOnUiThread(() =>
    {        if (_findButton is not null)
        {
            _findButton.Text = text;
        }
    });

    /// <summary>Временная строка в шапке: ход операции или её итог.</summary>
    private void ShowHeaderDetail(string text, int holdSeconds = 20)
    {
        _headerDetail = text;
        _headerDetailUntil = DateTime.UtcNow.AddSeconds(Math.Max(1, holdSeconds));
        RefreshHeader();
    }

    /// <summary>
    /// Бейдж режима проверки: ручная / автоматическая / завершена / выключена.
    /// Отдельная цветная плашка, чтобы в шапке было видно, кто именно проверяет серверы.
    /// </summary>
    private void UpdateProbeBadge()
    {
        if (_probeBadge is null)
        {
            return;
        }

        var manual = _finding || ProbeClient.IsManualRun;
        var running = ProbeClient.IsRunning;
        var recent = ProbeClient.ActivityText is not null;
        var completed = !manual && !running && (recent ||
            (_headerDetail is not null && DateTime.UtcNow < _headerDetailUntil));
        var paused = ProbeClient.IsPaused;
        var off = NodeStore.Settings.AutomationPaused ||
                  !NodeStore.Settings.IdleTestEnabled;

        string text;
        Color tone;
        if (manual)
        {
            text = "● РУЧНАЯ ПРОВЕРКА";
            tone = P.Warning;
        }
        else if (running)
        {
            text = "● АВТО-ПРОВЕРКА";
            tone = P.Telegram;
        }
        else if (completed)
        {
            text = "✓ ПРОВЕРКА ЗАВЕРШЕНА";
            tone = P.Positive;
        }
        else if (paused)
        {
            // Поиск остановлен кнопкой пользователя — это не то же самое, что
            // выключенная в настройках автопроверка: не показываем «ВЫКЛ» рядом
            // с зелёной кнопкой «Авто-проверка: вкл».
            text = "○ ПОИСК ОСТАНОВЛЕН";
            tone = P.MutedStrong;
        }
        else if (off)
        {
            text = "○ АВТО-ПРОВЕРКА ВЫКЛ";
            tone = P.Muted;
        }
        else
        {
            text = "○ АВТО-ПРОВЕРКА";
            tone = P.MutedStrong;
        }

        // Шапка обновляется каждые 3 секунды и ещё чаще по ходу проверки. Новый
        // GradientDrawable и строка на каждый такт — лишние Java-объекты и лишние
        // сборки мусора; при редком дедлоке GC это лишний шанс зависнуть.
        if (!string.Equals(_probeBadgeText, text, StringComparison.Ordinal))
        {
            _probeBadgeText = text;
            _probeBadge.Text = text;
        }

        if (_probeBadgeTone != tone)
        {
            _probeBadgeTone = tone;
            _probeBadge.SetTextColor(tone);
            _probeBadge.Background = Ui.Rounded(
                Color.Argb(42, tone.R, tone.G, tone.B), 8, this,
                Color.Argb(115, tone.R, tone.G, tone.B));
        }

        var statusTone = manual || running ? P.TextStrong : P.Muted;
        if (_connectionStatusTone != statusTone)
        {
            _connectionStatusTone = statusTone;
            _connectionStatus?.SetTextColor(statusTone);
        }
    }

    private void SetConnectionStatus(string text)
    {
        RunOnUiThread(() =>
        {
            if (_connectionStatus is not null)
            {
                _connectionStatus.Text = text;
            }

            UpdateProbeBadge();
        });
    }
}
