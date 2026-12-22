namespace VieNLink.Mobile;

/// <summary>
/// Итог подбора стратегии обхода. Одинаково используется экраном TUN и главным экраном,
/// чтобы тексты итога и правила применения были одни и те же.
/// </summary>
internal sealed record BypassAutotuneOutcome(
    AutotuneMode Mode,
    AutotuneResult? Page,
    AutotuneResult? Preview,
    AutotuneResult? Video,
    bool QuicProbed,
    bool QuicOk,
    bool Aborted)
{
    public string ModeLabel => Mode == AutotuneMode.Best ? "«Подобрать лучшую»" : "«Первая рабочая»";

    public bool HasPage => Page?.Strategy is not null;

    public bool HasPreview => Preview?.Strategy is not null;

    public bool HasVideo => Video?.Strategy is not null;

    /// <summary>Страница (HTML+API) и превью открылись своими стратегиями — можно включать обход.</summary>
    public bool Strong => HasPage && Page!.Strong && HasPreview && Preview!.Strong;

    /// <summary>Страница в одну строку: стратегия, домены, скорость.</summary>
    public string PageDetail => Page?.Strategy is null
        ? $"{ModeLabel}: страница не найдена"
        : $"{ModeLabel}: страница {Page.Strategy.Name} — {Page.Score} из {Page.Total}" +
          (Page.Strong ? " (страница и API)" : " (страница без API)") +
          (Page.SpeedKbps > 0 ? $", {Page.SpeedKbps} КБ/с" : string.Empty);

    /// <summary>Превью в одну строку: отдельная стратегия и результат.</summary>
    public string PreviewDetail => Preview?.Strategy is null
        ? "не проверено — ни одна стратегия не открыла превью"
        : $"{ModeLabel}: превью {Preview.Strategy.Name} — {Preview.Score} из {Preview.Total}" +
          (Preview.Strong ? " (открылось)" : " (не открылось)") +
          (Preview.SpeedKbps > 0 ? $", {Preview.SpeedKbps} КБ/с" : string.Empty);

    /// <summary>Видео в одну строку, честно: поток / только звук / не проверялось.</summary>
    public string VideoDetail => Video?.Strategy is null
        ? "не проверено — медиасервер не отдал байты"
        : Video.AudioOnly
            ? $"только звук — {Video.Strategy.Name}, {Video.SpeedKbps} КБ/с"
            : Video.SniOnly
                ? $"медиасервер отвечает — {Video.Strategy.Name}, поток не проверялся"
                : $"{Video.Strategy.Name} — {Video.Score} из {Video.Total}, {Video.SpeedKbps} КБ/с";

    /// <summary>Строка про QUIC для экрана «Данные обхода».</summary>
    public string QuicDetail => !QuicProbed
        ? "не проверялась"
        : QuicOk
            ? "проходит (оставляю через релей)"
            : "проба не прошла — решит реальный трафик";

    /// <summary>Короткий итог для всплывающего сообщения и строки состояния.</summary>
    public string Summary(string networkLabel)
    {
        if (Aborted)
        {
            return "Подбор прерван: сеть перестала отвечать.";
        }

        if (!HasPage)
        {
            return "Ни одна стратегия не открыла страницу YouTube.";
        }

        var summary = $"{networkLabel}: " +
                      (Mode == AutotuneMode.Best ? "лучшая" : "первая рабочая") +
                      $" страница {Page!.Strategy!.Name} ({Page.Score}/{Page.Total}" +
                      (Page.Strong ? ")" : ", без API)") +
                      (Page.SpeedKbps > 0 ? $", {Page.SpeedKbps} КБ/с" : string.Empty) +
                      (HasPreview
                          ? $", превью {Preview!.Strategy!.Name} ({Preview.Score}/{Preview.Total}" +
                            (Preview.Strong ? ")" : ", не открылось)") +
                            (Preview.SpeedKbps > 0 ? $", {Preview.SpeedKbps} КБ/с" : string.Empty)
                          : ", превью не найдено") +
                      (HasVideo
                          ? Video!.AudioOnly
                              ? $", видео не идёт — звук {Video.Strategy!.Name} ({Video.SpeedKbps} КБ/с)"
                              : Video.SniOnly
                                  ? $", видео: медиасервер отвечает ({Video.Strategy!.Name}), поток не проверялся"
                                  : $", видео {Video.Strategy!.Name} ({Video.Score}/{Video.Total}" +
                                    (Video.SpeedKbps > 0 ? $", {Video.SpeedKbps} КБ/с)" : ")")
                          : ", видео не проверено (0 байт)");
        return summary;
    }
}

/// <summary>
/// Подбор стратегии TUN-обхода без интерфейса: отдельно страница, превью и видео,
/// проба QUIC, сохранение результата в пресет сети. Вызывается и с экрана TUN,
/// и с главного экрана, чтобы кнопка подбора работала одинаково в обоих местах.
/// </summary>
internal static class BypassAutotune
{
    private static int _running;
    private static int _userOnTunScreen;

    /// <summary>
    /// Идёт подбор TUN-обхода целиком (включая паузы между этапами и пробу QUIC).
    /// Пока он активен, фоновая проверка отсева не имеет права поднимать VPN-сервер.
    /// </summary>
    public static bool IsRunning => Volatile.Read(ref _running) != 0;

    /// <summary>Пользователь сейчас на экране «TUN-обход»: фон не должен включать сервер.</summary>
    public static bool IsUserOnTunScreen
    {
        get => Volatile.Read(ref _userOnTunScreen) != 0;
        set => Volatile.Write(ref _userOnTunScreen, value ? 1 : 0);
    }

    /// <summary>
    /// Перебирает стратегии и применяет лучшую. Бросает <see cref="OperationCanceledException"/>
    /// при отмене: вызывающий сам решает, как показать «остановлен».
    /// </summary>
    public static async Task<BypassAutotuneOutcome> RunAsync(
        Android.Content.Context context,
        AutotuneMode mode,
        IProgress<AutotuneStep>? progress,
        CancellationToken cancellationToken)
    {
        // Настоящая атомарная защёлка: два одновременных подбора не должны идти
        // параллельно и затирать друг другу _running/пресеты. Interlocked.Exchange
        // здесь не подходил — второй запуск не замечал, что первый ещё идёт.
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            throw new InvalidOperationException("Подбор уже идёт");
        }

        try
        {
            // Фоновая проверка отсева поднимает настоящий VPN-сервер. На время подбора
            // TUN-обхода её останавливаем и ждём, пока тестовый туннель закроется:
            // иначе сервер включался бы прямо во время подбора и мешал обходу.
            await RejectedBootCheckService.CancelAndWaitAsync(TimeSpan.FromSeconds(5));
            return await RunCoreAsync(context, mode, progress, cancellationToken);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private static async Task<BypassAutotuneOutcome> RunCoreAsync(
        Android.Content.Context context,
        AutotuneMode mode,
        IProgress<AutotuneStep>? progress,
        CancellationToken cancellationToken)
    {
        // Известный пресет (включая зашитую базу оператора) проверяем первым.
        var preferredPage = Enum.TryParse<StreamFragmentMode>(
            NetworkPresets.GetPage(context), out var pageMode)
            ? pageMode
            : (StreamFragmentMode?)null;
        var preferredPreview = Enum.TryParse<StreamFragmentMode>(
            NetworkPresets.GetPreview(context), out var previewMode)
            ? previewMode
            : preferredPage;
        var preferredVideo = Enum.TryParse<StreamFragmentMode>(
            NetworkPresets.GetVideo(context), out var videoMode)
            ? videoMode
            : preferredPage;

        var page = await StrategyAutotune.RunAsync(
            AutotuneScope.Page, progress, cancellationToken, preferredPage, mode);
        AutotuneResult? preview = null;
        AutotuneResult? video = null;
        var quicProbed = false;
        var quicOk = false;

        // Если страница не проверилась из-за обрыва сети — превью, видео и QUIC не трогаем.
        if (!page.Aborted)
        {
            preview = await StrategyAutotune.RunAsync(
                AutotuneScope.Preview, progress, cancellationToken, preferredPreview, mode);
            video = await StrategyAutotune.RunAsync(
                AutotuneScope.Video, progress, cancellationToken, preferredVideo, mode);

            // QUIC не зависит от TCP-стратегии: проверяем один раз и выставляем автоматически.
            var quicForwarder = new TlsFragmentForwarder();
            try
            {
                await quicForwarder.StartAsync(StreamFragmentMode.None);
                quicOk = await StrategyAutotune.ProbeQuicAsync(quicForwarder.Port, cancellationToken);
                quicProbed = true;
            }
            finally
            {
                await quicForwarder.StopAsync();
            }

            // Отмена во время QUIC-фазы (включая 4-секундный таймаут внутри пробы,
            // если пользователь нажал «Остановить подбор») не должна доходить до
            // сохранения пресетов и возврата «успешного» результата: иначе экран
            // сам запускал обход после остановки.
            cancellationToken.ThrowIfCancellationRequested();

            if (quicOk)
            {
                // Синтетическая проба Initial прошла — разрешаем QUIC через релей.
                NetworkPresets.SetBlockQuic(context, false);
            }
            // Если не прошла — настройку не меняем: решение примет реальный QUIC-трафик
            // (синтетическая проба ненадёжна, Google может молча отбросить чужой Initial).
        }

        if (page.Strategy is not null)
        {
            NetworkPresets.SetPage(context, page.Strategy.Mode.ToString());
        }

        if (preview?.Strategy is not null)
        {
            NetworkPresets.SetPreview(context, preview.Strategy.Mode.ToString());
        }

        // Видео-пресет меняем только если проба реально скачала видеопоток. SNI-only
        // и «только звук» не должны заменять сохранённую видео-стратегию (и попадать
        // в базу операторов как видео-выбор): иначе видео перестанет работать.
        var realVideo = video?.Strategy is not null && !video.SniOnly && !video.AudioOnly;
        if (realVideo)
        {
            NetworkPresets.SetVideo(context, video!.Strategy!.Mode.ToString());
        }

        // Подтверждение в базе — только когда открылись страница с API и превью.
        if (page.Strategy is not null && page.Strong && preview?.Strategy is not null && preview.Strong)
        {
            var recordedVideo = realVideo
                ? video!.Strategy!.Mode.ToString()
                : NetworkPresets.GetVideo(context);
            NetworkPresets.RememberSuccess(
                context,
                page.Strategy.Mode.ToString(),
                preview.Strategy.Mode.ToString(),
                recordedVideo,
                NetworkPresets.GetBlockQuic(context),
                transport: realVideo ? "tcp" : string.Empty,
                videoKbps: realVideo ? video!.SpeedKbps : 0);
        }

        return new BypassAutotuneOutcome(mode, page, preview, video, quicProbed, quicOk, page.Aborted);
    }
}
