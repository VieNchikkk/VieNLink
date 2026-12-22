namespace VieNLink.Mobile;

/// <summary>
/// Бюджет ресурсов для проверки серверов. Логика работы одна для телефона, планшета
/// и телевизора (квоты 20/20, стартовая партия 150, поиск 10/2 мин, такт 1 мин) — как
/// на телефоне. Для телевизора отличаются только набор проверяемых сервисов и
/// параллельность: YouTube и Zona (без Telegram/Discord/MTProto/веба), а число
/// одновременных проверок и потоков в <c>:probe</c> чуть ниже из-за слабого CPU
/// (1,7 ГБ ОЗУ, 32-битный процесс) — см. DeviceProfile.IsTelevision.
/// </summary>
internal static class ProbeProfile
{
    /// <summary>Сколько «свежих» рабочих серверов держать наготове: 50 на телефоне, 20 на ТВ.</summary>
    public static int MinWorking =>
        DeviceProfile.IsTelevision ? NodeLimits.TvMinWorkingNodes : NodeLimits.MinWorkingNodes;

    /// <summary>Сколько рабочих серверов нужно на каждый сервис: 50 на телефоне, 20 на ТВ.</summary>
    public static int MinWorkingPerService =>
        DeviceProfile.IsTelevision ? NodeLimits.TvMinWorkingPerService : NodeLimits.MinWorkingPerService;

    /// <summary>Партия фоновой перепроверки рабочих серверов.</summary>
    public static int RecheckBatch => 20;

    /// <summary>
    /// Партия поиска новых серверов в такте фоновой проверки. 30 оказалось слишком
    /// мало: при ограничении до 10 серверов на источник партия уходила в 2–3 больших
    /// мёртвых списка (5–8 живых после TCP-отсева) и давала 0 рабочих. 200 — как
    /// фоновая партия ПК: нужный разброс источников, а мёртвые адреса всё равно
    /// отсеиваются быстрым TCP-опросом до пробного ядра.
    /// </summary>
    public static int SearchBatch => 200;

    /// <summary>
    /// Одновременных проверок в процессе :probe. 8 на телефоне: рабочему серверу теперь
    /// подтверждаем 1–3 адреса вместо шести, поэтому полоса и CPU не перегружаются,
    /// а стартовая перепроверка заканчивается заметно быстрее.
    /// </summary>
    public static int ProbeConcurrency => 8;

    /// <summary>Стартовая партия, пока список пуст.</summary>
    public static int StartupBatch => 150;

    /// <summary>Такт фоновой проверки.</summary>
    public static TimeSpan TickInterval => TimeSpan.FromMinutes(1);

    /// <summary>Как часто искать новые серверы, когда квота набрана.</summary>
    public static TimeSpan SearchInterval => TimeSpan.FromMinutes(10);

    /// <summary>
    /// Как часто искать новые серверы, когда рабочих мало. Такт планировщика — минута,
    /// поэтому при недоборе квоты поиск идёт каждый такт (как на ПК, где проход
    /// повторяет партии подряд, пока квота не набрана), а не раз в две минуты.
    /// </summary>
    public static TimeSpan SearchIntervalWhenFew => TimeSpan.FromMinutes(1);

    /// <summary>Обновление списков источников, когда рабочих серверов мало.</summary>
    public static TimeSpan SourceRefreshWhenFew => TimeSpan.FromMinutes(30);

    /// <summary>Такт автономного сбора MTProto (на ТВ не используется).</summary>
    public static TimeSpan MtProtoTick => TimeSpan.FromMinutes(2);

    /// <summary>Интервал фонового обслуживания (будильник).</summary>
    public static int MaintenanceIntervalMinutes => 30;
}
