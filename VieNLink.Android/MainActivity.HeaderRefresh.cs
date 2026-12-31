using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace VieNLink.Mobile;

public sealed partial class MainActivity : BaseActivity
{
    /// <summary>Счётчики сервисов: рабочие серверы с подтверждённым доступом.</summary>
    private void UpdateServiceCounters(
        NodeStore.HeaderCounts summary,
        int workingServers)
    {
        if (_workingCount is not null)
        {
            // Рабочие — с иконкой-щитом и подписью «рабочих серверов».
            SetText(_workingCount, workingServers.ToString());
        }

        if (_workingDelta is not null)
        {
            // Слот под дельту держим всегда (место зарезервировано), чтобы подпись
            // «рабочих серверов» не прыгала. При нуле показываем пустой слот.
            if (_workingChange == 0)
            {
                SetText(_workingDelta, string.Empty);
                SetVisibility(_workingDelta, ViewStates.Invisible);
            }
            else
            {
                SetText(_workingDelta,
                    _workingChange > 0 ? $"+{_workingChange}" : $"−{-_workingChange}",
                    _workingChange > 0 ? P.Positive : P.Warning);
                SetVisibility(_workingDelta, ViewStates.Visible);
            }
        }

        if (_youtubeCount is not null)
        {
            SetText(_youtubeCount, summary.Youtube.ToString());
        }

        if (_discordCount is not null)
        {
            SetText(_discordCount, summary.Discord.ToString());
        }

        if (_telegramCount is not null)
        {
            SetText(_telegramCount, summary.Telegram.ToString());
        }

        if (_universalCount is not null)
        {
            // Старый кэш не знает UniversalOk: универсальным считаем сервер с задержкой.
            SetText(_universalCount, summary.Universal.ToString());
        }
    }

    /// <summary>
    /// Значки сервисов у выбранного (подключённого) сервера — как блок сервисов
    /// в карточке отсева: пользователь сразу видит, что именно открывает текущий сервер.
    /// В отличие от счётчиков ниже, это не «сколько серверов готовы к сервису», а
    /// «какие сервисы открывает именно этот сервер».
    /// </summary>
    private void UpdateServerServices(ProxyNode? node, bool running)
    {
        if (_serverServicesRow is null || _serverServicesBadges is null)
        {
            return;
        }

        // Показываем только для реально подключённого сервера: до подключения значки
        // относились бы к серверу, через который трафик не идёт.
        if (!running || node is null)
        {
            // Пока нет подключения — заглушка «—»: блок не пустует и не прыгает по высоте.
            if (_serverServicesSignature != "none")
            {
                _serverServicesSignature = "none";
                _serverServicesBadges.RemoveAllViews();
                _serverServicesBadges.AddView(Ui.Badge(this, P, "—", P.Muted));
            }

            _serverServicesRow.Visibility = ViewStates.Visible;
            return;
        }

        // Пересобираем значки только когда сменился сервер или его отметки сервисов:
        // шапка обновляется каждые несколько секунд, лишние View на каждый такт не нужны.
        var signature = string.Join('|',
            node.Id,
            node.YoutubeOk == true,
            node.TelegramOk == true,
            node.DiscordOk == true,
            node.UniversalOk == true);
        if (signature == _serverServicesSignature)
        {
            _serverServicesRow.Visibility = ViewStates.Visible;
            return;
        }

        _serverServicesSignature = signature;
        _serverServicesBadges.RemoveAllViews();
        var any = false;

        if (node.YoutubeOk == true)
        {
            AddServiceBadge(Resource.Drawable.ic_service_youtube_brand, "YT", P.YouTube, tintIcon: false);
            any = true;
        }

        if (node.TelegramOk == true && !DeviceProfile.IsTelevision)
        {
            AddServiceBadge(Resource.Drawable.ic_service_telegram, "TG", P.Telegram);
            any = true;
        }

        if (node.DiscordOk == true && !DeviceProfile.IsTelevision)
        {
            AddServiceBadge(Resource.Drawable.ic_service_discord, "DS", P.Discord);
            any = true;
        }

        if (node.UniversalOk == true)
        {
            AddServiceBadge(
                DeviceProfile.IsTelevision ? Resource.Drawable.ic_service_zona : Resource.Drawable.ic_service_universal,
                DeviceProfile.IsTelevision ? "Zona" : "Другие", P.Universal);
            any = true;
        }

        if (!any)
        {
            // Сервер выбран, но отметок сервисов нет (старый кэш или ещё не проверен).
            var hint = Ui.Text(this, "Сервисы не отмечены", 11f, P.Muted);
            _serverServicesBadges.AddView(hint);
        }

        _serverServicesRow.Visibility = ViewStates.Visible;
    }

    /// <summary>Значок сервиса (иконка + подпись) для блока «Сервер открывает».</summary>
    private void AddServiceBadge(int icon, string label, Color tone, bool tintIcon = true)
    {
        if (_serverServicesBadges is null)
        {
            return;
        }

        var chip = Ui.Row(this);
        chip.SetPadding(Ui.Dp(this, 6), Ui.Dp(this, 3), Ui.Dp(this, 7), Ui.Dp(this, 3));
        chip.Background = Ui.Rounded(Color.Argb(40, tone.R, tone.G, tone.B), 9, this,
            Color.Argb(110, tone.R, tone.G, tone.B));

        var image = new ImageView(this);
        var drawable = Ui.Icon(this, icon);
        if (drawable is not null)
        {
            if (tintIcon)
            {
                drawable.SetTint(tone);
            }

            image.SetImageDrawable(drawable);
        }

        chip.AddView(image, new LinearLayout.LayoutParams(Ui.Dp(this, 13), Ui.Dp(this, 13)));
        var text = Ui.Text(this, label, 11f, tone, bold: true);
        text.SetPadding(Ui.Dp(this, 4), 0, 0, 0);
        chip.AddView(text);

        var layout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        layout.RightMargin = Ui.Dp(this, 5);
        _serverServicesBadges.AddView(chip, layout);
    }

    private void RefreshHeader()
    {
        if (_statusText is null)
        {
            return;
        }

        var state = TunnelService.State;
        var running = state == TunnelState.Running;
        var serviceStarting = state == TunnelState.Starting;
        // TUN уже поднят, но через выбранный сервер ещё не прошёл проверочный запрос:
        // для человека это ещё «подключаюсь», а не «подключено». Тестовый туннель
        // фоновой проверки отсева тоже не показываем как «Подключено».
        var verifying = running && !TunnelService.IsBypassMode &&
                        (!TunnelService.IsConfirmed || TunnelService.IsTestTunnel);
        // Пока идёт поиск и проверка сервера служба ещё не запущена — для человека это тоже «подключаюсь».
        var connecting = serviceStarting || _connecting || verifying;
        var bypass = TunnelService.IsBypassMode;
        RefreshBypassState(bypass, running && !bypass);

        SetText(_statusText, running
            ? bypass ? "TUN-обход (бета)" : verifying ? "Проверяю сервер…" : "Подключено"
            : connecting
                ? bypass ? "Запускаю TUN-обход (бета)…" : "Подключаюсь…"
                : "VPN отключён");
        if (_stateDot is not null)
        {
            SetTextColor(_stateDot,
                running && !verifying ? P.Positive : connecting ? P.Warning : P.Muted);
        }

        if (_disconnect is not null)
        {
            // Значок питания виден всегда; без активности — приглушён и неактивен.
            var canDisconnect = running || serviceStarting || _connecting || CoreRuntime.IsRunning;
            _disconnect.Visibility = ViewStates.Visible;
            _disconnect.Enabled = canDisconnect;
            _disconnect.Alpha = canDisconnect ? 1f : 0.4f;
        }

        if (_nextNodeButton is not null)
        {
            // «Сменить сервер» виден всегда; без активности — приглушён и неактивен.
            var showNext = running && !_connecting;
            _nextNodeButton.Visibility = ViewStates.Visible;
            _nextNodeButton.Enabled = showNext;
            _nextNodeButton.Alpha = showNext ? 1f : 0.4f;
        }

        var selected = NodeStore.Selected;
        if (_shareButton is not null)
        {
            // Кнопка на месте всегда (вторая в нижнем ряду), но активна только когда
            // есть выбранный сервер: иначе делиться нечем.
            _shareButton.Visibility = ViewStates.Visible;
            _shareButton.Enabled = selected is not null;
            _shareButton.Alpha = _shareButton.Enabled ? 1f : 0.55f;
        }

        if (_addServerButton is not null)
        {
            // Ручное добавление доступно всегда, кроме момента, когда уже идёт подключение.
            _addServerButton.Visibility = ViewStates.Visible;
            _addServerButton.Enabled = !_connecting;
            _addServerButton.Alpha = _addServerButton.Enabled ? 1f : 0.55f;
        }

        if (_actionsRow2 is not null)
        {
            _actionsRow2.Visibility = ViewStates.Visible;
        }

        // Звёзды — оценка скорости и качества самого сервера (задержка, открытые
        // домены, скорость, проверка сертификата), а не привязка к выбранному сервису:
        // иначе запасной сервер (Discord/универсальный) при выбранном Telegram
        // показывал «0 из 5», хотя через него всё работает (жалоба 25.12.2026).
        var rating = selected is null
            ? 0
            : NodeRanking.QualityStars(selected);
        if (_nodeText is { } nodeText &&
            _nodeSubText is { } nodeSubText &&
            _delayText is { } delayText)
        {
            if (bypass)
            {
                SetText(nodeText, "TUN-обход");
                SetText(delayText, string.Empty);
                SetText(nodeSubText, "Прокси-сервер не используется");
            }
            else if (!running)
            {
                // Без активного туннеля не показываем остатки прошлой сессии.
                SetText(nodeText, connecting ? "Подключаюсь…" : "Сервер не подключён");
                SetText(delayText, string.Empty);
                SetText(nodeSubText, connecting
                    ? "Выбираю проверенный сервер…"
                    : TunnelService.LastError ?? "Нажмите кнопку сервиса");
            }
            else if (selected is null)
            {
                SetText(nodeText, "Сервер не выбран");
                SetText(delayText, string.Empty);
                SetText(nodeSubText, string.Empty);
            }
            else
            {
                SetText(nodeText, NodeDisplay.Name(selected));
                SetText(delayText, selected.DisplayDelay,
                    rating >= 4 ? P.Positive : rating >= 2 ? P.Warning : P.Danger);

                // IP, скорость и звёзды — разными цветами.
                var sub = new Android.Text.SpannableStringBuilder();
                void Part(string text, Color color)
                {
                    if (sub.Length() > 0)
                    {
                        sub.Append(" · ");
                    }

                    var start = sub.Length();
                    sub.Append(text);
                    sub.SetSpan(new Android.Text.Style.ForegroundColorSpan(color), start, sub.Length(),
                        Android.Text.SpanTypes.ExclusiveExclusive);
                }

                if (!string.IsNullOrWhiteSpace(selected.Server))
                {
                    var endpoint = $"{selected.Server}:{selected.Port}";
                    // Если имя сервера — это сам адрес, второй раз не дублируем.
                    if (nodeText.Text?.Contains(endpoint, StringComparison.OrdinalIgnoreCase) != true)
                    {
                        Part(endpoint, P.MutedStrong);
                    }
                }

                if (selected.SpeedMbps is { } mbps)
                {
                    Part($"{mbps:0.#} Мбит/с", P.Accent);
                }

                Part(new string('★', rating) + new string('☆', 5 - rating),
                    rating >= 4 ? P.Positive : rating >= 2 ? P.Warning : P.Danger);
                var subText = sub.ToString();
                if (!string.Equals(nodeSubText.Text, subText, StringComparison.Ordinal))
                {
                    nodeSubText.SetText(sub, TextView.BufferType.Spannable);
                }
            }
        }

        if (_exitText is not null)
        {
            var show = NodeStore.Settings.ShowExitInfo;
            SetVisibility(_exitText, show ? ViewStates.Visible : ViewStates.Gone);
            var exit = NetworkProbe.CachedExit;
            SetText(_exitText, !running
                ? "Выход: —"
                : bypass
                    ? "Выход: без прокси (TUN-обход)"
                    : exit is not null
                        ? "Выход: " + exit.Short
                        : _exitFailed
                            ? "Выход: не определён"
                            : "Выход: определяется…");
        }

        if (_trafficText is not null)
        {
            var show = NodeStore.Settings.ShowTraffic;
            SetVisibility(_trafficText, show ? ViewStates.Visible : ViewStates.Gone);
            SetText(_trafficText, !running || (_downBytes == 0 && _upBytes == 0)
                ? "Трафик: —"
                : $"Трафик: ↓ {FormatBytes(_downBytes)} · ↑ {FormatBytes(_upBytes)}");
        }

        // Что именно открывает подключённый сервер — значки сервисов под его данными.
        UpdateServerServices(selected, running);

        if (_connectionStatus is not null)
        {
            UpdateProbeBadge();
            UpdateAutoButton();
            if (!NodeStore.IsLoaded)
            {
                // Ранее рабочие серверы уже могут быть в снимке (маленький файл
                // nodes-working.json читается первым): показываем их счётчики,
                // не дожидаясь разбора всего кэша и перепроверки.
                var loadingSummary = NodeStore.HeaderSummary();
                if (loadingSummary.Total > 0)
                {
                    UpdateServiceCounters(loadingSummary, loadingSummary.Working);
                }

                _connectionStatus.Text = _headerDetail is not null &&
                                         (_finding || DateTime.UtcNow < _headerDetailUntil)
                    ? _headerDetail
                    : "Загружаю серверы…";
                // Одна загрузка на всё время чтения кэша: раньше каждый такт шапки
                // запускал ещё одну задачу, и они толпились на одном замке.
                if (_loadingRequested)
                {
                    return;
                }

                _loadingRequested = true;
                _ = Task.Run(() =>
                {
                    try
                    {
                        NodeStore.EnsureLoaded();
                        RunOnUiThread(RefreshHeader);
                    }
                    catch (Exception exception)
                    {
                        _loadingRequested = false;
                        AppLog.Write("android", "Не удалось прочитать серверы", exception);
                        RunOnUiThread(() => _connectionStatus!.Text = "Серверы не прочитаны: " + exception.Message);
                    }
                });
                return;
            }

            try
            {
                var summary = NodeStore.HeaderSummary();
                // Щит «рабочих серверов» — все рабочие серверы в списке (статус «рабочий»):
                // число стабильно и не скачет от фоновой перепроверки. Значки сервисов —
                // сколько рабочих открывают сервис (каждый значок самостоятельный).
                var workingServers = summary.Working;
                // Последнее изменение числа рабочих фиксируем и держим, пока оно не сменится.
                if (_lastWorkingSeen < 0)
                {
                    _lastWorkingSeen = workingServers;
                }
                else if (workingServers != _lastWorkingSeen)
                {
                    _workingChange = workingServers - _lastWorkingSeen;
                    _lastWorkingSeen = workingServers;
                    // Дельта — про последнее изменение, а не постоянная подпись:
                    // через две минуты без новых изменений скрываем её, чтобы
                    // «−56» не висело рядом с числом рабочих как текущее значение.
                    _workingChangeUntilUtc = DateTime.UtcNow.AddMinutes(2);
                }
                else if (_workingChange != 0 && DateTime.UtcNow >= _workingChangeUntilUtc)
                {
                    _workingChange = 0;
                }

                UpdateServiceCounters(summary, workingServers);

                // Во время подключения показываем ход поиска сервера, а не сводку.
                // Фоновая проверка тоже видна: без этого казалось, что приложение молчит.
                var countText = $"В списке {summary.Total} серверов · рабочих {workingServers}";
                // В строке состояния не показываем внутренние технические этапы
                // («TCP-отсев», «уточняю», «N из M», «живых…»): во время фоновой работы
                // пишем спокойно «Фоновая проверка серверов…», а ошибки — как есть.
                var rawActivity = ProbeClient.ActivityText;
                string? activityLine = null;
                if (!string.IsNullOrWhiteSpace(rawActivity))
                {
                    var isProblem = rawActivity.Contains("Нет сети", StringComparison.Ordinal) ||
                                    rawActivity.Contains("не отвечает", StringComparison.Ordinal) ||
                                    rawActivity.Contains("Ошибка", StringComparison.Ordinal) ||
                                    rawActivity.Contains("Не удалось", StringComparison.Ordinal) ||
                                    rawActivity.Contains("не удалась", StringComparison.Ordinal) ||
                                    rawActivity.Contains("остановлен", StringComparison.OrdinalIgnoreCase);
                    activityLine = isProblem
                        ? rawActivity
                        : ProbeClient.IsRunning
                            ? "Фоновая проверка серверов…"
                            : null;
                }

                SetText(_connectionStatus, _connecting && _connectText is not null
                    ? _connectText
                    : _headerDetail is not null && (_finding || DateTime.UtcNow < _headerDetailUntil)
                        ? _headerDetail
                        : activityLine ?? countText);
                if (_findButton is not null && !_connecting)
                {
                    // «Остановить поиск» — только для ручного прогона: фоновая проверка
                    // не должна выглядеть так, будто пользователь её запустил.
                    SetText(_findButton, _finding ? "Остановить поиск" : "Проверить серверы");
                }
            }
            catch (Exception exception)
            {
                _connectionStatus.Text = "Серверы не прочитаны: " + exception.Message;
            }
        }
    }
}
