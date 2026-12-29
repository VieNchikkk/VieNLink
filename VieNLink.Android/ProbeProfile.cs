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

    /// <summary>Партия фоновой перепроверки рабочих серверов (40 → 60, 29.12.2026:
    /// окно действительно рабочего сервера теперь 30 минут, и фон должен успевать
    /// перепроверять всех рабочих — с погашенным экраном две партии по 60 за полчаса).</summary>
    public static int RecheckBatch => 60;

    /// <summary>
    /// Партия поиска новых серверов в такте фоновой проверки — 200, но реже (раз в
    /// 30 мин при набранной квоте, см. SearchInterval). По просьбе владельца 23.12.2026.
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

    /// <summary>Как часто искать новые серверы, когда квота набрана: раз в 30 минут
    /// партией 200 (по просьбе владельца 23.12.2026 — реже в фоне).</summary>
    public static TimeSpan SearchInterval => TimeSpan.FromMinutes(30);

    /// <summary>
    /// Как часто искать новые серверы, когда рабочих меньше квоты (20). Квота 20
    /// набирается быстро; при недоборе — раз в 10 минут, с backoff при пустых партиях.
    /// </summary>
    public static TimeSpan SearchIntervalWhenFew => TimeSpan.FromMinutes(10);

    /// <summary>Минимальный интервал перепроверки рабочих, когда поиск не нужен.</summary>
    public static TimeSpan RecheckInterval => TimeSpan.FromMinutes(5);

    /// <summary>Интервал перепроверки рабочих при погашенном экране или активном VPN.
    /// 60 → 15 минут (25.12.2026): рабочие серверы должны проверяться и в фоне, иначе
    /// за ночь кэш устаревает, а на входе в приложение счётчики показывают уже мёртвые
    /// серверы. Партия лёгкая (40 серверов, только ранее открытые сервисы), тяжёлый
    /// поиск новых при погашенном экране не запускается.</summary>
    public static TimeSpan RecheckIntervalIdle => TimeSpan.FromMinutes(15);

    /// <summary>Такт проверки в фоне при погашенном экране: не чаще раза в 15 минут,
    /// чтобы не будить процесс и сеть каждую минуту.</summary>
    public static TimeSpan TickIntervalIdle => TimeSpan.FromMinutes(15);

    /// <summary>
    /// Максимальная добавка к интервалу поиска, когда партии подряд не дают рабочих
    /// серверов (квота 50 недостижима — не долбим сеть каждые 5 минут).
    /// </summary>
    public static TimeSpan SearchBackoffMax => TimeSpan.FromMinutes(30);

    /// <summary>
    /// Обновление списков источников, когда рабочих серверов мало. Раньше 30 минут:
    /// при недостижимой квоте 50 каждые полчаса скачивались все ~50 источников, что
    /// давало всплески CPU/памяти в основном процессе. Теперь раз в час.
    /// </summary>
    public static TimeSpan SourceRefreshWhenFew => TimeSpan.FromMinutes(60);

    /// <summary>Такт автономного сбора MTProto (на ТВ не используется).</summary>
    public static TimeSpan MtProtoTick => TimeSpan.FromMinutes(2);

    /// <summary>Интервал фонового обслуживания (будильник). 30 → 60 минут (23.12.2026):
    /// реже будим процесс и запускаем фоновую проверку серверов.</summary>
    public static int MaintenanceIntervalMinutes => 60;
}
