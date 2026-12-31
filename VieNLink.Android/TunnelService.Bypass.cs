using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;

namespace VieNLink.Mobile;

public sealed partial class TunnelService : VpnService
{
    private CancellationTokenSource? _autoTuneCts;

    private static DateTime _lastAutoTuneUtc;

    /// <summary>
    /// TUN-обход без прокси-сервера: TUN → встроенный SOCKS5-форвардер, который режет
    /// TLS ClientHello. Сокеты форвардера идут мимо VPN, потому что процесс исключён
    /// из туннеля на уровне <c>VpnService</c>.
    /// </summary>
    private void StartBypass(StreamFragmentMode mode)
    {
        if (DeviceProfile.IsTelevision)
        {
            AppLog.Write("tun-bypass", "TUN-обход отключён в ТВ-сборке");
            StopTunnel();
            StopSelf();
            return;
        }

        _bypassMode = true; IsBypassMode = true;
        AndroidSettingsStore.Current.LastRunWasBypass = true;
        NetworkPresets.SetPage(this, mode.ToString());
        AndroidSettingsStore.Save();
        var strategy = TlsFragmentForwarder.Strategies.FirstOrDefault(item => item.Mode == mode)
                       ?? TlsFragmentForwarder.Strategies[0];
        AppLog.Write("tun-bypass", $"Сеть: {NetworkPresets.Describe(this)}");

        _ = Task.Run(async () =>
        {
            try
            {
                var previewMode = Enum.TryParse<StreamFragmentMode>(
                    NetworkPresets.GetPreview(this), out var parsedPreview)
                    ? parsedPreview
                    : StreamFragmentMode.None;
                var videoMode = Enum.TryParse<StreamFragmentMode>(
                    NetworkPresets.GetVideo(this), out var parsedVideo)
                    ? parsedVideo
                    : StreamFragmentMode.None;
                var port = await ForwarderHost.StartAsync(
                    mode, SettingsStore.Current.TunBypassAllHosts, videoMode, previewMode).ConfigureAwait(false);

                var settings = SettingsStore.Current;
                var config = SingBoxConfigBuilder.BuildTunBypass(
                    port,
                    CoreRuntime.ApiPort,
                    CoreRuntime.ApiSecret,
                    NetworkPresets.GetBlockQuic(this),
                    processName: null,
                    onlyProcess: null,
                    // На Android системный резолвер ядру недоступен. 1.1.1.1 у российских
                    // операторов часто заблокирован, поэтому по умолчанию Яндекс-DNS.
                    dnsServer: "77.88.8.8");

                _nodeLabel = "TUN-обход (бета): " + strategy.Name;
                StartCore(config);

                if (State == TunnelState.Running)
                {
                    RefreshNotification();
                }

                AppLog.Write("tun-bypass",
                    $"TUN-обход запущен: страница {strategy.Name}, превью {previewMode}, " +
                    $"видео {videoMode}, форвардер {port}");
                ScheduleAutoTune();
            }
            catch (Exception exception)
            {
                AppLog.Write("tun-bypass", "Не удалось запустить TUN-обход", exception);
                try
                {
                    StopTunnel();
                }
                catch (Exception)
                {
                    // Служба могла уже остановиться.
                }

                StopSelf();
            }
        });
    }

    /// <summary>
    /// После включения обхода проверяет, открывается ли страница YouTube через текущую
    /// стратегию. Если нет — сам перебирает стратегии (страница, затем видео), сохраняет
    /// результат в пресет текущей сети и перезапускает обход.
    /// </summary>
    private void ScheduleAutoTune()
    {
        if (DeviceProfile.IsTelevision)
        {
            return;
        }

        _autoTuneCts?.Cancel();
        _autoTuneCts?.Dispose();
        _autoTuneCts = new CancellationTokenSource();
        _ = AutoTuneIfNeededAsync(_autoTuneCts.Token);
    }

    private async Task AutoTuneIfNeededAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            if (State != TunnelState.Running || !_bypassMode)
            {
                return;
            }

            if (DateTime.UtcNow - _lastAutoTuneUtc < TimeSpan.FromMinutes(15))
            {
                return;
            }

            if (BypassAutotune.IsRunning)
            {
                // Ручной подбор мог быть только что отменён запуском обхода:
                // не запускаем второй подбор параллельно и не перезаписываем пресеты.
                AppLog.Write("tun-bypass", "Автоподбор отложен: идёт ручной подбор стратегии");
                return;
            }

            var port = ForwarderHost.Port;
            if (port <= 0)
            {
                return;
            }

            var probe = await StrategyAutotune.CheckPageAsync(port, cancellationToken)
                .ConfigureAwait(false);
            // Если через текущий обход открылась хотя бы страница YouTube — обход рабочий.
            // Раньше требовался ещё и ответ API (Strong); на сетях, где API режется DPI,
            // из-за этого при каждом включении запускался полный перебор 35 стратегий.
            if (probe.Score > 0)
            {
                var runningPreview = ForwarderHost.PreviewMode == StreamFragmentMode.None
                    ? string.Empty
                    : ForwarderHost.PreviewMode.ToString();
                AppLog.Write("tun-bypass",
                    $"Автоподбор: через обход открылась страница ({probe.Score}/3, {probe.Describe}) — " +
                    $"оставляю текущие стратегии: страница {ForwarderHost.Mode}, " +
                    $"превью {ForwarderHost.PreviewMode}, видео {ForwarderHost.VideoMode}");
                AndroidSettingsStore.RecordAutotune(
                    $"Фоновая проверка: страница открылась ({probe.Score}/3, {probe.Describe}), " +
                    $"страница {ForwarderHost.Mode}, превью {ForwarderHost.PreviewMode}, " +
                    $"видео {ForwarderHost.VideoMode}", null);
                // Подтверждаем параметры этой сети: они попадут в базу по операторам.
                NetworkPresets.RememberSuccess(
                    this,
                    ForwarderHost.Mode.ToString(),
                    runningPreview,
                    NetworkPresets.GetVideo(this),
                    NetworkPresets.GetBlockQuic(this));
                return;
            }

            _lastAutoTuneUtc = DateTime.UtcNow;
            AppLog.Write("tun-bypass",
                $"Автоподбор: через обход пришло {probe.Score}/3 ({probe.Describe}), " +
                $"ищу первую рабочую; " + NetworkPresets.Describe(this));
            _nodeLabel = "Автоподбор стратегии…";
            RefreshNotification();

            IProgress<AutotuneStep> progress = new Progress<AutotuneStep>(
                step => AppLog.Write("tun-bypass", "автоподбор: " + step.Text));

            var preferredPage = Enum.TryParse<StreamFragmentMode>(
                NetworkPresets.GetPage(this), out var pageMode)
                ? pageMode
                : (StreamFragmentMode?)null;
            var preferredPreview = Enum.TryParse<StreamFragmentMode>(
                NetworkPresets.GetPreview(this), out var previewMode)
                ? previewMode
                : preferredPage;
            var preferredVideo = Enum.TryParse<StreamFragmentMode>(
                NetworkPresets.GetVideo(this), out var videoMode)
                ? videoMode
                : preferredPage;
            var page = await StrategyAutotune.RunAsync(
                AutotuneScope.Page, progress, cancellationToken, preferredPage).ConfigureAwait(false);
            if (page.Aborted)
            {
                AppLog.Write("tun-bypass", "Автоподбор прерван: сеть перестала отвечать");
                return;
            }

            var preview = await StrategyAutotune.RunAsync(
                AutotuneScope.Preview, progress, cancellationToken, preferredPreview).ConfigureAwait(false);
            var video = await StrategyAutotune.RunAsync(
                AutotuneScope.Video, progress, cancellationToken, preferredVideo).ConfigureAwait(false);

            // QUIC проверяем один раз на подбор: от TCP-стратегии он не зависит.
            var quicOk = await StrategyAutotune.ProbeQuicAsync(port, cancellationToken).ConfigureAwait(false);
            var quicChanged = false;
            if (quicOk)
            {
                if (NetworkPresets.GetBlockQuic(this))
                {
                    NetworkPresets.SetBlockQuic(this, false);
                    quicChanged = true;
                }

                AppLog.Write("tun-bypass", "Автоподбор: QUIC-проба прошла — оставляю через релей");
            }
            else
            {
                // По синтетической пробе не блокируем: решение примет реальный QUIC-трафик.
                AppLog.Write("tun-bypass",
                    "Автоподбор: QUIC-проба не прошла — настройку не меняю (решит реальный трафик)");
            }

            var pageStrategy = page.Strategy;
            var quicProbeText = quicOk
                ? "проходит (через релей)"
                : "проба не прошла — решит реальный трафик";
            if (pageStrategy is null)
            {
                AppLog.Write("tun-bypass", "Автоподбор: рабочая стратегия не найдена");
                AndroidSettingsStore.RecordAutotune(
                    "Фоновый подбор: рабочая стратегия не найдена", quicProbeText);
                _nodeLabel = "TUN-обход (бета): нет рабочей стратегии";
                RefreshNotification();
                return;
            }

            // Пресеты меняем только по реально подтверждённым слотам. Не найденная
            // стратегия не должна молча подменяться чужой.
            if (preview.Strategy is not null)
            {
                NetworkPresets.SetPreview(this, preview.Strategy.Mode.ToString());
            }

            // Видео-пресет — только если поток видео реально скачался: SNI-only и
            // «только звук» не должны затирать рабочую видео-стратегию.
            var realVideo = video.Strategy is not null && !video.SniOnly && !video.AudioOnly;
            if (realVideo)
            {
                NetworkPresets.SetVideo(this, video.Strategy!.Mode.ToString());
            }

            NetworkPresets.SetPage(this, pageStrategy.Mode.ToString());

            // Итог фонового подбора запоминаем: экран TUN покажет его и после перезапуска.
            AndroidSettingsStore.RecordAutotune(
                $"Фоновый подбор: страница {pageStrategy} — {page.Score} из {page.Total}" +
                (page.Strong ? " (страница и API)" : " (страница без API)") +
                (preview.Strategy is null
                    ? ", превью не найдено"
                    : $", превью {preview.Strategy} — {preview.Score} из {preview.Total}") +
                (video.Strategy is null
                    ? ", видео не проверено"
                    : video.AudioOnly
                        ? $", только звук {video.Strategy}"
                        : $", видео {video.Strategy}"),
                quicProbeText);

            var previewOk = preview.Strategy is not null && preview.Strong;
            if (page.Strong && previewOk)
            {
                NetworkPresets.RememberSuccess(
                    this,
                    pageStrategy.Mode.ToString(),
                    preview.Strategy!.Mode.ToString(),
                    realVideo ? video.Strategy!.Mode.ToString() : NetworkPresets.GetVideo(this),
                    NetworkPresets.GetBlockQuic(this),
                    transport: realVideo ? "tcp" : string.Empty,
                    videoKbps: realVideo ? video.SpeedKbps : 0);
            }

            AppLog.Write("tun-bypass",
                $"Автоподбор: страница {pageStrategy.Name} ({page.Score}/{page.Total}, " +
                $"{(page.Strong ? "страница и API" : "без API")}" +
                $"{(page.SpeedKbps > 0 ? $", {page.SpeedKbps} КБ/с" : string.Empty)}), " +
                $"превью {(preview.Strategy is null ? "не найдено" : $"{preview.Strategy.Name} ({preview.Score}/{preview.Total})")}, " +
                $"видео {(video.Strategy is null ? "не найдено" : video.AudioOnly
                    ? $"не идёт, звук {video.Strategy.Name} ({video.SpeedKbps} КБ/с)"
                    : video.SniOnly
                        ? $"медиасервер отвечает ({video.Strategy.Name}), поток не проверялся"
                        : $"{video.Strategy.Name} ({video.Score}/{video.Total}" +
                          (video.SpeedKbps > 0 ? $", {video.SpeedKbps} КБ/с" : string.Empty) + ")")}");
            _nodeLabel = "Автоподбор: " + pageStrategy.Name;
            RefreshNotification();

            var previewChanged = preview.Strategy is not null && preview.Strategy.Mode != ForwarderHost.PreviewMode;
            var videoChanged = realVideo && video.Strategy!.Mode != ForwarderHost.VideoMode;
            var strategyChanged = pageStrategy.Mode != ForwarderHost.Mode || previewChanged || videoChanged;

            // Не применяем заведомо слабый результат: если что-то не улучшилось и ни один
            // слот не изменился, перезапуск только собьёт туннель.
            if (!page.Strong && !previewOk && page.Score <= probe.Score && !quicChanged &&
                !previewChanged && !videoChanged)
            {
                AppLog.Write("tun-bypass", "Автоподбор: лучше текущей нет, перезапуск не нужен");
                return;
            }

            if (!strategyChanged && !quicChanged)
            {
                AppLog.Write("tun-bypass", "Автоподбор: стратегии не изменились, перезапуск не нужен");
                return;
            }

            // Применяем подобранное: перезапускаем обход с новой стратегией.
            StopTunnel();
            await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);
            StartBypass(pageStrategy.Mode);
        }
        catch (System.OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            AppLog.Write("tun-bypass", "Автоподбор не удался", exception);
        }
    }
}
