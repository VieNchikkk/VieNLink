namespace VieNLink;

/// <summary>
/// Приведение settings.json к текущей схеме. Файлы прежних версий читаются,
/// мигрируются и один раз перезаписываются — настройки пользователя не сбрасываются.
/// </summary>
internal static class SettingsUpgrade
{
    /// <summary>Возвращает true, если файл настроек стоит перезаписать.</summary>
    public static bool Apply(AppSettings settings)
    {
        var changed = false;

        if (settings.SchemaVersion < 1)
        {
            // Схема 1 — первая с явным номером. Все поля уже имеют значения
            // по умолчанию, поэтому достаточно зафиксировать номер.
            settings.SchemaVersion = 1;
            changed = true;
        }

        if (settings.SchemaVersion < 2)
        {
            // Партия 40 в простое не успевала за мёртвыми бесплатными серверами:
            // на ПК можно смело проверять 200 за проход.
            if (settings.IdleTestBatch < 200)
            {
                settings.IdleTestBatch = 200;
            }
        }

        if (settings.SchemaVersion < 3)
        {
            // Все источники по умолчанию включены (и ПК, и телефон): разово включаем
            // и те, что старые версии держали выключенными.
            NodeSourceService.EnableAllSourcesOnce = true;
        }

        if (settings.SchemaVersion < 3)
        {
            settings.SchemaVersion = 3;
            changed = true;
        }

        if (settings.SchemaVersion < 4)
        {
            // 12 000 серверов тяжело для телефона: память, старт и разбор кэша.
            // Оставляем 5 000 — этого достаточно для поиска рабочих.
            if (settings.MaxTotalNodes > NodeLimits.DefaultMaxTotal)
            {
                settings.MaxTotalNodes = NodeLimits.DefaultMaxTotal;
            }

            settings.SchemaVersion = 4;
            changed = true;
        }

        if (settings.SchemaVersion < 5)
        {
            // Список ограничен 1000 серверами (и на ПК, и на Android): меньше старых
            // записей в кэше — при переполнении и следующей загрузке источников
            // приоритет у более свежих серверов.
            if (settings.MaxTotalNodes > NodeLimits.DefaultMaxTotal)
            {
                settings.MaxTotalNodes = NodeLimits.DefaultMaxTotal;
            }

            settings.SchemaVersion = 5;
            changed = true;
        }

        if (settings.SchemaVersion < 6)
        {
            // Список ограничен 400 серверами (по просьбе владельца 23.12.2026): меньше
            // пачка — свежее информация, меньше памяти; старые вытесняются при загрузке.
            if (settings.MaxTotalNodes > NodeLimits.DefaultMaxTotal)
            {
                settings.MaxTotalNodes = NodeLimits.DefaultMaxTotal;
            }

            settings.SchemaVersion = 6;
            changed = true;
        }

        if (settings.SchemaVersion < 7)
        {
            // Свежесть источников 12 часов (было 24): берём серверы только из источников,
            // обновлённых за последние 12 часов. Старое умолчание 24 меняем на 12;
            // иное значение — осознанный выбор пользователя — не трогаем.
            if (settings.SourceFreshnessHours == 24)
            {
                settings.SourceFreshnessHours = 12;
            }

            settings.SchemaVersion = 7;
            changed = true;
        }

        if (settings.SchemaVersion < 8)
        {
            // Автоподключение при открытии к лучшему серверу последнего выбранного
            // сервиса: приложение должно быть готово к работе сразу после запуска.
            // Старые версии поля не имели — включаем автоподключение.
            settings.AutoConnectOnStartup = true;
            settings.AutoConnectService = AppSettings.NormalizeService(settings.AutoConnectService);
            settings.SchemaVersion = 8;
            changed = true;
        }

        if (settings.SchemaVersion > SchemaVersions.Settings)
        {
            AppLog.Write("settings",
                $"Настройки новее приложения (схема {settings.SchemaVersion}, поддерживается {SchemaVersions.Settings}). " +
                "Читаю известные поля; незнакомые исчезнут только при следующем сохранении.");
        }

        if (settings.SourceFreshnessHours < 1)
        {
            settings.SourceFreshnessHours = 12;
            changed = true;
        }

        var normalizedService = AppSettings.NormalizeService(settings.AutoConnectService);
        if (!string.Equals(settings.AutoConnectService, normalizedService, StringComparison.Ordinal))
        {
            settings.AutoConnectService = normalizedService;
            changed = true;
        }

        return changed;
    }
}
