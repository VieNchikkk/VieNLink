namespace VieNLink;

/// <summary>
/// Правила «что показывать» и «что предлагать». Выбор сервера для подключения —
/// только <see cref="IsUsable"/> (свежая проверка). Счётчики в шапке считают мягче,
/// по <see cref="IsCountable"/>: иначе значки сервисов обнуляются на каждой
/// перепроверке, хотя рабочие серверы живы. Обе платформы (ПК и Android) обязаны
/// считать одинаково.
/// </summary>
internal static class NodeAvailability
{
    /// <summary>Границы окна свежести в минутах: те же, что у фоновой перепроверки.</summary>
    public const int MinRecheckMinutes = 5;

    /// <summary>Верхняя граница окна свежести в минутах (неделя).</summary>
    public const int MaxRecheckMinutes = 168 * 60;

    /// <summary>Проверка не старше <paramref name="recheckMinutes"/> — результат ещё можно показывать.</summary>
    public static bool IsFresh(ProxyNode node, int recheckMinutes, DateTime nowUtc) =>
        node.CheckedAtUtc is { } checkedAt &&
        checkedAt >= nowUtc.AddMinutes(-Math.Clamp(recheckMinutes, MinRecheckMinutes, MaxRecheckMinutes));

    /// <summary>
    /// Можно ли снова проверять сервер после последней попытки. После провала рабочего
    /// сервера выдерживаем <see cref="NodeLimits.WorkingRetryMinutes"/>: иначе следующие
    /// партии подряд добивают его до <see cref="NodeLimits.RemoveAfterFailures"/>.
    /// Успешная проверка сбрасывает <see cref="ProxyNode.FailCount"/> в ноль, поэтому
    /// пауза действует только после провала и не «замораживает» только что проверенные
    /// серверы. Ручная проверка это ограничение обходит.
    /// </summary>
    public static bool RetryAllowed(ProxyNode node, DateTime nowUtc, int retryMinutes = NodeLimits.WorkingRetryMinutes) =>
        node.FailCount <= 0 ||
        node.TriedAtUtc is not { } triedAt ||
        nowUtc - triedAt >= TimeSpan.FromMinutes(Math.Max(1, retryMinutes));

    /// <summary>
    /// Момент, раньше которого рабочий сервер пора перепроверить: на
    /// <see cref="NodeLimits.RecheckLeadMinutes"/> раньше истечения окна свежести.
    /// Так сервер успевает попасть в партию до того, как счётчик перестанет его учитывать.
    /// </summary>
    public static DateTime RecheckCutoffUtc(DateTime nowUtc) => NetworkProfile.RecheckCutoffUtc(nowUtc);

    /// <summary>
    /// Есть хотя бы один подтверждённый успех: задержка или отметка сервиса. На Android
    /// задержка — это только Cloudflare, поэтому сервер, открывший лишь YouTube/Telegram,
    /// тоже считается проверенным (но не универсальным).
    /// </summary>
    public static bool HasSuccess(ProxyNode node) =>
        node.DelayMs is not null ||
        node.UniversalOk == true ||
        node.YoutubeOk == true ||
        node.TelegramOk == true ||
        node.DiscordOk == true;

    /// <summary>
    /// Годится для подключения прямо сейчас: проверен, жив, проверка свежая
    /// и фильтр «только мои» соблюдён. Окно свежести — в минутах и равно интервалу
    /// перепроверки (<see cref="NodeLimits.WorkingRecheckMinutes"/>): счётчик и кнопка
    /// обязаны считать одинаково.
    /// </summary>
    public static bool IsUsable(ProxyNode node, int recheckMinutes, bool onlyMine, DateTime nowUtc) =>
        node.Status == NodeStatus.Working &&
        // Для выбора/подключения — только без подтверждённого провала: один провал
        // оставляет сервер в счётчиках (GraceFailures), но подключаемся к надёжному.
        node.FailCount <= 0 &&
        HasSuccess(node) &&
        (!onlyMine || node.IsMine) &&
        IsFresh(node, recheckMinutes, nowUtc);

    /// <summary>
    /// Правило «действительно рабочего» сервера для счётчиков, списка «Рабочие»,
    /// LAN-обмена и «Поделиться списком». Оно мягче немедленного выбора
    /// (<see cref="IsUsable"/>): результат не стирается через 5 минут, иначе значки
    /// «таяли» бы между партиями перепроверки. Но сервер с подтверждённым провалом
    /// (<c>FailCount &gt; 0</c>), без успешной проверки или без даты проверки, а также
    /// не подтверждавшийся дольше <see cref="NodeLimits.WorkingDeadAfterMinutes"/>
    /// (30 минут по требованию владельца 29.12.2026) рабочим не считается и не
    /// показывается — ни в счётчиках, ни в списке «Рабочие», кроме стартового окна
    /// показа кэша (<see cref="IsCountableForDisplay"/>), пока идёт первая перепроверка
    /// после входа в приложение.
    /// Подключение по-прежнему предпочитает <see cref="IsUsable"/>; если свежих нет,
    /// кнопка проверяет этих же серверов скрытым ядром на месте.
    /// </summary>
    public static bool IsCountable(ProxyNode node, bool onlyMine, DateTime nowUtc) =>
        IsWorkingResult(node, onlyMine) &&
        node.CheckedAtUtc is { } checkedAt &&
        nowUtc - checkedAt < TimeSpan.FromMinutes(NodeLimits.WorkingDeadAfterMinutes);

    /// <summary>
    /// Рабочий сервер без учёта возраста проверки: статус «рабочий», есть подтверждённый
    /// успех (задержка или отметка сервиса), нет подтверждённого провала и соблюдён фильтр
    /// «только мои». Само по себе это ещё не «действительно рабочий» — возраст проверки
    /// проверяет <see cref="IsCountable"/>. Нужно для стартового показа кэша, пока после
    /// входа в приложение идёт первая перепроверка рабочих.
    /// </summary>
    public static bool IsWorkingResult(ProxyNode node, bool onlyMine) =>
        node.Status == NodeStatus.Working &&
        HasSuccess(node) &&
        (!onlyMine || node.IsMine) &&
        (node.FailCount <= 0 ||
         (node.FailCount <= NodeHealth.GraceFailures &&
          node.CheckedAtUtc is { } checkedAt &&
          DateTime.UtcNow - checkedAt < TimeSpan.FromMinutes(NodeLimits.WorkingDeadAfterMinutes)));

    /// <summary>
    /// Правило показа счётчиков и списка «Рабочие» с учётом стартового окна: пока
    /// <paramref name="startupGrace"/> активно (первая перепроверка рабочих после входа
    /// в приложение, не дольше StartupGraceLimit), ранее рабочие серверы из кэша видны
    /// сразу, не дожидаясь обновления CheckedAtUtc. Без окна — строго
    /// <see cref="IsCountable"/> (без провала и проверка не старше
    /// WorkingDeadAfterMinutes). Подтверждённый провал не показывается и в окне.
    /// </summary>
    public static bool IsCountableForDisplay(ProxyNode node, bool onlyMine, DateTime nowUtc, bool startupGrace) =>
        IsCountable(node, onlyMine, nowUtc) ||
        (startupGrace && IsWorkingResult(node, onlyMine));

    /// <summary>
    /// Набор для счётчиков: только быстрые серверы, а если их меньше квоты — все рабочие.
    /// Медленные (задержка выше <see cref="NodeSpeedPolicy.SlowDelayMs"/>) остаются в списке
    /// и могут подключаться, но значок сервиса их не обещает, пока есть быстрые.
    /// </summary>
    public static List<ProxyNode> CountableForDisplay(
        IEnumerable<ProxyNode> nodes, bool onlyMine, DateTime nowUtc,
        int minFast = NodeLimits.MinWorkingNodes)
    {
        var countable = new List<ProxyNode>();
        foreach (var node in nodes)
        {
            if (IsCountable(node, onlyMine, nowUtc))
            {
                countable.Add(node);
            }
        }

        var fast = countable.Where(NodeSpeedPolicy.IsFast).ToList();
        return fast.Count >= Math.Max(1, minFast) ? fast : countable;
    }

    /// <summary>
    /// Открывает ли сервер сервис. Ключи — как в тегах кнопок Windows:
    /// <c>youtube</c>, <c>telegram</c>, <c>discord</c>, всё остальное — универсальный доступ
    /// (проверочный адрес Cloudflare), а не «хоть что-нибудь открылось».
    /// </summary>
    public static bool OpenedFor(ProxyNode node, string service)
    {
        // Сравнение без ToLowerInvariant: счётчики в шапке перебирают тысячи серверов
        // несколько раз в секунду, и новые строки на каждый вызов сильно грузили GC.
        if (string.Equals(service, "youtube", StringComparison.OrdinalIgnoreCase))
        {
            return node.YoutubeOk == true;
        }

        if (string.Equals(service, "telegram", StringComparison.OrdinalIgnoreCase))
        {
            return node.TelegramOk == true;
        }

        if (string.Equals(service, "discord", StringComparison.OrdinalIgnoreCase))
        {
            return node.DiscordOk == true;
        }

        return node.UniversalOk == true;
    }
}
