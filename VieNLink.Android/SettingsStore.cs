namespace VieNLink.Mobile;

/// <summary>
/// Настройки Android-версии: тот же файл <c>settings.json</c>, что у Windows-части,
/// поэтому общие поля (адрес проверки, лимит серверов, TLS-фрагментация) работают одинаково.
/// </summary>
internal static class SettingsStore
{
    private static readonly object Gate = new();
    private static AppSettings? _current;

    public static AppSettings Current
    {
        get
        {
            lock (Gate)
            {
                var settings = _current ??= Load();
                // ТВ: список серверов — не больше 50 самых свежих/лучших в любой момент
                // (даже если settings.json пришёл с ПК/телефона с лимитом 400).
                if (DeviceProfile.IsTelevision && settings.MaxTotalNodes > NodeLimits.TvMaxTotalNodes)
                {
                    settings.MaxTotalNodes = NodeLimits.TvMaxTotalNodes;
                }

                return settings;
            }
        }
    }

    public static void Save()
    {
        lock (Gate)
        {
            if (_current is not null)
            {
                JsonFileStore.Write(AppPaths.SettingsPath, _current);
            }
        }
    }

    private static AppSettings Load()
    {
        AppPaths.EnsureDirectories();

        var settings = JsonFileStore.Read<AppSettings>(AppPaths.SettingsPath);
        if (settings is null)
        {
            // На телефоне конфиг ограничен 200 серверами (память и старт), поэтому
            // сразу пишем это значение, а не виндовые 400. Схему фиксируем сразу,
            // чтобы повторные миграции (партия 200, все источники) не запускались.
            settings = new AppSettings { MaxNodesInConfig = NodeStore.MobileMaxNodesInConfig };
            SettingsUpgrade.Apply(settings);
            JsonFileStore.Write(AppPaths.SettingsPath, settings);
        }
        else if (SettingsUpgrade.Apply(settings))
        {
            JsonFileStore.Write(AppPaths.SettingsPath, settings);
        }

        // Если файл пришёл с Windows, лимит конфига 400 на телефоне всё равно
        // обрезается до 200 — фиксируем фактическое значение, чтобы UI не врал.
        if (settings.MaxNodesInConfig > NodeStore.MobileMaxNodesInConfig)
        {
            settings.MaxNodesInConfig = NodeStore.MobileMaxNodesInConfig;
            JsonFileStore.Write(AppPaths.SettingsPath, settings);
        }

        // На ТВ список серверов — только 50 самых свежих/лучших: фонового поиска нет,
        // рабочие серверы приходят по LAN с ПК и телефона (раз в час и вручную).
        if (DeviceProfile.IsTelevision && settings.MaxTotalNodes > NodeLimits.TvMaxTotalNodes)
        {
            settings.MaxTotalNodes = NodeLimits.TvMaxTotalNodes;
            JsonFileStore.Write(AppPaths.SettingsPath, settings);
        }

        // Пользовательские настройки (включая туннелирование: TunStrictRoute,
        // TlsFragment, TlsRecordFragment, лимиты и интервалы) не перезаписываем
        // значениями по умолчанию при каждой загрузке — иначе они «слетали» после
        // обновления/перезапуска. Новые значения по умолчанию применяются только к
        // новому файлу (выше) и разовым миграциям SettingsUpgrade.Apply.
        return settings;
    }
}
