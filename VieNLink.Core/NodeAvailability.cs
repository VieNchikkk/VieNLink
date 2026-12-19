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
        // Подтверждённый провал (FailCount > 0) исключает сервер из выбора для подключения,
        // даже если последний успех ещё укладывается в окно свежести: иначе кнопка сервиса
        // и автовыбор предлагали сервер, который только что не прошёл проверку (а
        // PickVerifiedAsync мог выбрать его сразу после провала в этой же проверке).
        node.FailCount <= 0 &&
        HasSuccess(node) &&
        (!onlyMine || node.IsMine) &&
        IsFresh(node, recheckMinutes, nowUtc);

    /// <summary>
    /// Правило счётчиков в шапке (щит и значки сервисов). Оно мягче выбора сервера:
    /// результат последней удачной проверки не стирается по таймеру свежести — иначе
    /// все значки разом падают в ноль на каждой перепроверке (партия занимает минуты,
    /// и граница 5 минут истекает раньше, чем приходит новый результат). Счётчик
    /// уменьшает подтверждённый провал: подряд идущая проверка не открыла адрес
    /// (<c>FailCount &gt; 0</c>), — и запись, не подтверждавшаяся дольше
    /// <see cref="NodeLimits.WorkingDeadAfterMinutes"/>, тоже не показываем: кэш
    /// со вчерашнего запуска не должен изображать живые серверы.
    /// Подключение по-прежнему предпочитает <see cref="IsUsable"/>; если свежих нет,
    /// кнопка проверяет этих же серверов скрытым ядром на месте.
    /// </summary>
    public static bool IsCountable(ProxyNode node, bool onlyMine, DateTime nowUtc) =>
        node.Status == NodeStatus.Working &&
        HasSuccess(node) &&
        (!onlyMine || node.IsMine) &&
        node.FailCount <= 0 &&
        (node.CheckedAtUtc is not { } checkedAt ||
         nowUtc - checkedAt < TimeSpan.FromMinutes(NodeLimits.WorkingDeadAfterMinutes));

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
