# AGENTS.md — VieNLink

## Что это
Клиент прокси для Windows и Android: собирает публичные серверы (VLESS/VMess/Trojan/Shadowsocks/
Hysteria2) из открытых списков, подписок и Telegram-каналов, проверяет их запросом через сам
сервер и включает системный прокси Windows (или VPN на Android). Плюс обходы DPI, MTProto-прокси
для Telegram и TUN-режимы.

- Статус: бета (флаг `AppInfo.IsBeta` в `VieNLink.Core/AppInfo.cs`). Заморозка от 25.11.2026
  **снята 16.12.2026** (решение владельца): проект развивается обычным порядком.
  **Магазинных сборок (RuStore, Google Play) нет** — удалены 16.12.2026, распространяется
  только сайдлоад-APK. ТВ-сборка выходит своим ритмом (примерно раз в 5 патчей, если
  изменения касаются ТВ).
- Лицензия GPL-3.0 на весь репозиторий (Android линкует `libbox`, GPL). Репозиторий публичный.
- Версия одна на ПК и Android: `build/Version.props` (`VieNLinkVersion`, `VieNLinkVersionCode`,
  `VieNLinkIsBeta`). `versionCode` = major*10000 + minor*100 + patch, только растёт (1.3.3 → 10303).
  Исключение с 22.12.2026: 1.4.3 (после отмены тестовой 1.5.1) получила versionCode **10502**, чтобы
  Android обновил телефон владельца без удаления данных (понижение 10403 → 10501 запрещено).
  Дальше versionCode только растёт от 10502 (1.4.4 → 10503 и т.д.), versionName остаётся 1.4.x.

## Требование владельца (22.12.2026)
- При жалобе на ошибку или по просьбе проверить программу проводить **полный аудит**
  затронутых и смежных алгоритмов (ПК, Android, Android TV, Core), а не только
  точечное место. Исправлять все подтверждённые дефекты, собирать и публиковать
  новую версию, ставить её на ПК и телефон, не останавливаться на первом найденном
  баге. После любых изменений — `CHANGELOG.md`, `docs/plan-2026.md`, `docs/handoff.md`.
- Версии — только патчи (1.4.2 → 1.4.3 → 1.4.4 …); не прыгать на 1.5.x ради новой функции
  (решение владельца 22.12.2026, 1.5.x не публиковались).

## LAN-обмен между устройствами (22.12.2026)
- Все устройства VieNLink в одной сети обмениваются **напрямую, каждый с каждым**
  (телефон ↔ телефон, телефон ↔ ТВ, ТВ ↔ ТВ, ПК ↔ любое устройство). Главного
  устройства/ПК-посредника нет: каждое рассылает UDP-hello на 45879, отвечает на чужие
  hello и опрашивает всех найденных соседей по HTTP (45880+). Код: `LanPeerService`
  (Core), `LanSyncHost` (Android), `MainWindow.LanSync` (Windows). Ручной сбор
  (`RequestFullRefresh`) шлёт hello с `RequestReply=true` — соседи отвечают один раз,
  даже если уже знают отправителя (в ответе `RequestReply=false`, пинг-понга нет);
  иначе после перезапуска LAN-обмена список соседей оставался пустым.
- Частота (обновлено 23.12.2026 по просьбе владельца — ещё реже): UDP-hello
  раз в **30 минут** (метаданные + отпечаток состава, без списка; на ТВ — раз в час),
  свежесть соседа 90 минут (на ТВ — 2 часа); полный список по HTTP — раз в
  **30 минут** или сразу, если у соседа изменился отпечаток состава/адрес/порт;
  изменение состава — по `Fingerprint` (SHA-256 отсортированных RawLink), а не по
  числу серверов; при совпадении отпечатка HTTP-запрос не выполняется, одинаковый
  состав не применяется повторно. Списки не рассылаются push-ом — только по запросу.
- Событийный запуск: при старте приложения, включении устройства
  (`BOOT_COMPLETED` → `LanSyncHost.OnDeviceBoot`), подключении Wi-Fi/Ethernet
  (`NetworkCallback` с транспортами Wifi/Ethernet → перезапуск сокетов/LAN) и
  периодическом обслуживании (~30 мин). ПК: LAN-обмен стартует при запуске
  приложения (при включённом автозапуске — при входе в систему).
- Передаются только рабочие серверы (`Status == Working`, `FailCount <= 0`). Получатель
  **сначала проверяет дубликаты**: уже имеющийся локально сервер (тот же Id) пропускается
  без сброса статуса/результатов/`TriedAtUtc`/`FailCount` и без повторной проверки.
  Новый сервер не считается проверенным: результаты соседа отбрасываются, он добавляется
  как `Unknown` с `IsLanShared` и проверяется в приоритете; в рабочие попадает только
  после успешной проверки на этом устройстве/в сети (требование владельца 22.12.2026).
  После импорта новых запускается приоритетная проверка (`RequestSearchNow` на Android,
  `RunIdleTestAsync(searchNew: true)` на ПК). Недавно провалившиеся локально серверы от
  соседей не добавляются заново (`NodeNegativeCache`).
- Android: `ACCESS_WIFI_STATE`, `CHANGE_WIFI_MULTICAST_STATE`, `ACCESS_LOCAL_NETWORK`
  (Android 16+; это runtime-разрешение — `MainActivity.EnsureStartupPermissions` запрашивает
  его при старте, при выдаче `LanSyncHost` перезапускается; без него система молча блокирует
  LAN-сокеты), `WifiManager.MulticastLock`. ТВ-пакет — `com.vienlink.app.tv`.
- **Осторожно с `NodeLimits.Trim(Nodes, max)`:** при списке не больше лимита Trim
  возвращает **тот же экземпляр** `Nodes`; `Nodes.Clear(); Nodes.AddRange(trimmed)` в этом
  случае очищает весь пул. Очищать/заполнять только при `trimmed`-count > 0 (см.
  `MergeLanNodes` в Android и `EnsureLoaded`).

## Стек и ограничения
- .NET 10, Windows: WPF, `net10.0-windows10.0.26100.0`. Android: `net10.0-android` без MAUI.
- `VieNLink.Core` — общее ядро `net10.0`, без Windows-зависимостей (важно для будущего перехода
  на libXray): модели, парсеры, конфиг sing-box, Clash API, MTProto, TLS/фрагментация, хранилища.
- Ядро — внешний `sing-box.exe` (Windows) и `Libs\libbox.aar` (Android), не NuGet.
- Внешних NuGet-пакетов нет — не добавлять без прямой просьбы.

## Карта файлов (сокращённо)
**Core:** `Models`, `LinkParser`, `SubscriptionParser`, `NodeSources`, `NodeRanking`,
`NodeAvailability`, `NodeFailover`, `NodeDedup`/`NodeHealth`/`NodeLimits` (в `NodeRanking`/`Models`), `ShareLink`,
`SingBoxConfigBuilder`, `ClashApiClient`, `TlsHello`, `TlsFragmentForwarder`, `MtProtoService`,
`MtProtoProbe`, `SourceDiscoveryService`, `JsonFileStore`, `AppLog`, `AppPaths`, `SecretProtector`,
`BypassProfiles`, `LanPeerService` (LAN-обмен).

**Windows (`VieNLink/`):** `MainWindow.xaml(.cs)` + partial-классы `MainWindow.*.cs` (Loading,
SourcesRefresh, IdleTest, Connect, Zapret, Desync, TunBypass, Telegram, Nodes, Settings, SourceList,
CoreLog, TrayState, ProductFeatures, BypassProfiles, Layout, LanSync); сервисы `SingBoxCore`, `SingBoxRunner`,
`HiddenProbeService`, `ProxyManager`, `SystemProxy`, `ZapretService`, `DesyncService`,
`TunBypassService`, `TrayIconService`, `ZapretWidget`, `AppDialog`/`MessageBox`, `UpdateCenter`
через `AppUpdateService`, `AutostartService`, `TaskbarIdentity`, `SecretStore` (DPAPI).

**Android (`VieNLink.Android/`):** `MainActivity` (+ `.Pages` — шапка и вкладки, `.Header`/
`.HeaderRefresh` — построение и обновление шапки, `.Status`, `.Probe`, `.Connect`, `.Import`,
`.Intents`, `.Navigation`), `Ui`+`ThemeManager`,
`TelegramActivity`, `TunnelActivity`, `NodesActivity`, `SourcesActivity`, `SettingsActivity`,
`AppPickerActivity`, `LogActivity`, `AboutActivity`, `LicenseActivity`, `TunnelService` (VpnService;
partial: `.Health`, `.PrivateDns`, `.Bypass`, `.LibBox`),
`ForwarderHost`, `TunnelWidget`, `Maintenance`(+`Receiver`), `MtProtoScheduler`, `ProbeService`
(процесс `:probe`), `ProbeClient` (partial: `.Batches`, `.Run`, `.Quota`, `.Results`),
`ProbeScheduler`, `ProbeModels`, `NodeStore` (partial: `.Counts`, `.Sources`, `.Merge`,
`.Selection`, `.Config`), `NodeTester`,
`AndroidSettings`, `SettingsStore`, `Automation`, `UpdateCenter`/`AndroidUpdate`/`ApkInstaller`,
`CoreRuntime`, `LibBoxPlatform`, `KeystoreSecretStore`, `NetworkProbe`, `NetworkRegistry`
(реестр сетей на `RegisterNetworkCallback`), `NotificationActions`, `LanSyncHost` (LAN-обмен).
Новый код этих классов добавлять в соответствующий partial-файл, а не в основной (основной —
состояние и точка входа).

**Сборка:** `build/Version.props`, `version.ps1`, `publish-release.ps1`, `publish-installer.ps1`,
`publish-android.ps1` (APK), `signing-backup.ps1` + `windows-signing.ps1` (ключи подписи из
приватного репозитория), `installer.iss`, `VieNLink.Android/TvManifest.xml`, `tv-restore.ps1`
(возврат почищенного ТВ Xiaomi).
**Браузер (отдельное приложение):** `VieNLink.Browser/` — `BrowserWindow` (вкладки, панель VPN,
поиск по странице, история, загрузки, стартовая страница с плитками), `BrowserSettings`,
`BrowserHistory`, `BrowserDownloads`, `VpnClient` (канал к VPN), `VpnInstaller` (проверка и
установка VPN), `BrowserVersion.props`, `publish-browser.ps1`, `browser-installer.iss`.

**Документы:** `docs/plan-2026.md` (журнал работ и решений, архив), `docs/handoff.md` (состояние
и следующий шаг), `docs/qa-plan.md` (план проверок на ошибки), `docs/VERSIONING.md`, `docs/android-design.md`, `docs/privacy.md`,
`docs/tv-cleanup.md` (реестр отключённого/удалённого на ТВ Xiaomi, как вернуть), `CHANGELOG.md`.

## Как работает (ключевое)
- Сервер считается рабочим, только если HTTP-запрос **через него** открыл сайт. Узлы проверяются
  по Cloudflare (`cp.cloudflare.com` — универсальный доступ), YouTube, Telegram, Discord.
  Windows дополнительно по `TlsHello.TargetDomains` (18 заблокированных доменов) → `OpenDomains`.
  Выбор: сначала меньшая задержка (самый быстрый), затем больше открытых доменов и «мои»
  подписки (`NodeRanking`).
  Перед полной проверкой мёртвые `host:port` отсеиваются TCP-опросом (`NodePrecheck`):
  в пробное ядро попадают только отвечающие адреса; UDP-протоколы не трогаются.
  Проверка через уже поднятый прокси (health-check, проверка после подключения) — только повод
  переключиться; `Working`/`FailCount` меняет лишь прямая проверка в скрытом ядре.
- Показ и выбор (29.12.2026; льгота 1 провала — 31.12.2026; **окна 30 минут и 5/10 минут
  убраны 31.12.2026 в 1.4.94**): счётчики в шапке и список «Рабочие» —
  `NodeAvailability.IsCountable` (статус `Working`, есть успешная проверка, не больше
  одного подтверждённого провала `NodeHealth.GraceFailures = 1`, фильтр «Только мои»).
  Возраст проверки на показ не влияет: рабочий сервер не исчезает из счётчиков, пока
  его не перепроверят. Один провал сервер не скрывает, со второго выпадает; стартового
  окна `IsCountableForDisplay` больше нет. Счётчики (`NodeStore.HeaderSummary` Android,
  `MainWindow.UpdateNodesSummary` ПК) обязаны считать по этому же правилу и не резать
  `FailCount > 0` — иначе после ручной проверки живые серверы с первым провалом
  выпадают из шапки («−10»). LAN-раздача и конфиг туннеля по-прежнему без провалов
  (`FailCount <= 0`). Выбор для подключения — `NodeAvailability.IsUsable` (статус
  `Working`, есть успех, `FailCount <= 0` строго, фильтр «Только мои»; без ограничения
  по возрасту проверки). Кнопка сервиса подключается к рабочему сразу, а если он не
  подтвердился — проверяет серверы, которые показывают счётчики, скрытым ядром на месте
  (ПК — `FindNodeForServiceAsync`, Android — `PickVerifiedAsync`), поэтому число на значке
  и результат нажатия не расходятся. Фоновая перепроверка по-прежнему ориентируется на
  `WorkingRecheckMinutes` (`RecheckCutoffUtc`, `IsFresh`, `HasStaleWorking`/`HasStaleWorkingNodes`),
  но это только планирование проверок, а не скрытие из счётчиков. Счётчики в UI: ПК —
  каждые 3 с, Android — каждые 3 с и по ходу партии (`:probe` пишет `probe-live.json`,
  основной процесс применяет сразу).
- Android (1.4.79): фоновая перепроверка рабочих — **каждые 10 минут** (`ProbeProfile.RecheckInterval`/
  `TickIntervalIdle` = 10 мин, партия 120 `allWorking`; будильник `WORKING_RECHECK`
  `RtcWakeup` каждые 10 минут через `MaintenanceReceiver` → `Maintenance.RunWorkingRecheckAsync`,
  цепочка перепланируется; `Maintenance.Cancel` снимает оба будильника). В шапке Android
  «рабочие серверы» — зелёная кнопка «N рабочих серверов · Проверить» со значком
  обновления и анимацией; ручная проверка берёт ровно показанные в счётчике серверы
  (`IsCountable`) партиями по 200 с TCP-предпроверкой (недоступный по TCP рабочий не
  засчитывается как провал — иначе счётчик обваливается).
  В интерфейсе нет внутренних строк «Подтверждаю провал» и «живых»: «Проверка рабочих
  серверов: проверено N, работают M», «уточняю результаты…», в фоне — «Фоновая проверка
  серверов…». Перед подключением старый кэш проверяется через :probe только по выбранному
  сервису (`OnlyService`, до 8 кандидатов, 9 с), health-check проверяет реальный трафик
  выбранного сервиса (`NetworkProbe.HasServiceTrafficAsync`), подтверждение обновляет все
  флаги служб по факту (`ConfirmProbeResult`/`ConfirmResult`).
- Переключение (`NodeFailover.Rank`): сначала серверы выбранного сервиса («Универсальный»,
  YouTube, Telegram, Discord), затем лучшие из других. Сервис сохраняется при сбое и на кнопке
  «Сменить сервер». Новый сервер выбранного сервиса встаёт первым; если работаем на запасном
  из другого сервиса, приложение плавно возвращается на него (тёплое переключение, если он
  уже в конфиге).
- Квоты: `NodeLimits.MinWorkingNodes` (50), `MinWorkingPerService` (50) для YouTube/Telegram/
  Discord/универсального на ПК и телефоне (поднято с 20 по просьбе владельца 22.12.2026);
  на Android TV — `TvMinWorkingNodes`/`TvMinWorkingPerService` (20), `ProbeProfile` выбирает
  их по `DeviceProfile.IsTelevision`; при дефиците поиск идёт несколькими партиями подряд,
  фокус сервиса меняется по кругу.
- Провалы (1.4.94: 30-минутные оговорки убраны): у рабочего сервера `FailCount` растёт
  с каждого подтверждённого провала; первый провал (`NodeHealth.GraceFailures = 1`) сервер
  не скрывает — он остаётся в счётчиках, но для подключения не выбирается (`IsUsable`
  требует `FailCount == 0`). **С 1.4.95 серверы не удаляются и не уходят в скрытые после
  провала** (ни рабочие после 5, ни непроверенные): запись остаётся в списке с `FailCount`
  и перепроверяется; в счётчиках скрывается при `FailCount > 1`, `IsUsable` — при любом
  провале. Скрытые, накопленные ранее, при загрузке возвращаются в список как непроверенные
  (`HiddenNodeStore.TakeAll` в `NodeStore.EnsureLoaded`); удаляются только несовместимые с
  конфигом (`ProxyManager`). Успех обнуляет счётчик. Ручное «Сменить сервер»
  провал не засчитывает. Массовый провал: партия из 20+ серверов, где ни один не открылся,
  не применяется (Android `ProbeClient.Run`/`Apply` — live-результаты откатываются;
  ПК — `massRollback` в `ProxyManager.TestWithApiAsync`); TCP-предпроверка при 0 ответивших
  не удаляет серверы.
  Фоновая перепроверка скрытых (`ProbeClient.RunHiddenBatchAsync`) не запускается при
  `_manualRun`/`IsRunning`, чтобы не занимать `:probe` во время ручной проверки; Discord
  в подтверждении провала (`NodeTester.ConfirmOnceAsync`) проверяется тем же зондом
  `discord.com/api/v9/gateway`, что и в партии.
  Провал рабочего сервера сначала подтверждается отдельной проверкой после партии
  (`ConfirmFailedWorkingAsync`): если сервер открыл Cloudflare/YouTube/Telegram, провал
  не засчитывается. После провала — пауза `NodeLimits.WorkingRetryMinutes` (3 мин) по
  `TriedAtUtc`; успешная проверка её снимает, ручная перепроверка обходит.
  `WorkingRecheckMinutes` (5 минут на Wi-Fi, 10 на мобильной сети — `NetworkProfile`) —
  цель фоновой перепроверки; на счётчики и выбор (`IsUsable`) не влияет. `NodeFailover.Rank`
  принимает необязательный `recheckMinutes` для совместимости (не ограничивает).
  Живость выбранного проверяется health-check/туннелем сразу после запуска.
  Android 1.3.90: после запуска TUN шапка, уведомление и виджет пишут «Проверяю сервер…»,
  пока `TunnelService.HealthTickAsync` не подтвердит выбранный сервер через Clash API
  (`IsConfirmed`, первый такт через 1 с). До подтверждения переключение после первого же
  провала (запасной из конфига или пересборка `NodeStore.BuildTunnelConfig(..., filter)`),
  провалившиеся серверы не повторяются (`_triedTags`); после подтверждения — прежние
  3 провала подряд с тактом 90 с. Туннель фоновой автопроверки отсева
  (`RejectedBootCheckService`) помечается `BeginTestTunnel`/`EndTestTunnel`, и health-check
  его не трогает.
  Сервер, через который прямо сейчас идёт трафик, скрытая проверка не отсеивает; успешное
  подключение из отсева возвращает его в рабочие автоматически (реальный трафик — доказательство),
  а перепроверка без подключения — по-прежнему только кнопкой «Вернуть». Ручная перепроверка
  отсева (ПК — «Перепроверить выбранные»/«Перепроверить все», Android — «Перепроверить всё»)
  показывает ход на экране (имя проверяемого сервера, счётчик, результат «в рабочие»/«удалён
  из отсева») и итог с именами; открывшиеся возвращаются в рабочие, неработающие полностью
  удаляются из отсева (требование владельца 29.12.2026). Авто-перепроверка (ПК — раз в 6 часов,
  Android — `RejectedBootCheckService` при запуске) неработающие оставляет до следующего прохода.
  При загрузке кэша из отсева убираются «фантомы» — записи, чей сервер уже в рабочем списке,
  и записи старше суток (`RejectedNodeStore.RetentionHours` = 24).
- **Ручные проверки вытесняют фоновую; тестовый VPN отсева не мешает (1.4.88):**
  `ProbeClient.TakeOverProbeAsync` (Cancel + ожидание выхода старого `RunAsync`/`Gate`
  до 10 с + `StopProbeProcess` до 4 с + Resume) вызывается в `RunUserAsync`,
  `RunBatchesAsync` и `RecheckRejectedAsync` — ручной поиск/перепроверка отсева не
  сдаются через ~5 с с «Проверка уже идёт» при занятом фоне. `RejectedBootCheckService`
  и `ProbeScheduler.Tick` не запускают тестовый VPN отсева при `ProbeClient.IsManualRun`/
  `IsRunning` (не занимают основное ядро 20800/20801 и не меняют `Selected` посреди
  проверки). Ядра разведены: `:probe` — отдельный процесс, порты 21800+ (`FindFreePort`),
  `files/probe` и temp `cache/probe`, свой секрет; приложение исключено из TUN
  (`AddDisallowedApplication(PackageName)`); ПК — `probe-config.json`, порты 22000+,
  свой `SingBoxRunner`, ручная проверка ждёт gate (`waitForGate: true`).
  В 1.4.89: `IsLiveTunnelNode` исключает `IsBypassMode` и `IsTestTunnel`; `FindNodesAsync`
  держит `BeginManualRun/EndManualRun` на весь прогон; `SourcesActivity` вытесняет фон
  (`TakeOverForManualAsync` + `manual: true`). **В 1.4.93 запрет проверки при TUN-обходе
  снят** (`ProbeClient`, `ProbeScheduler`, `Maintenance`): на Android приложение и `:probe`
  исключены из VpnService (`AddDisallowedApplication`), на ПК в конфиге TUN-обхода
  `VieNLink.exe` и пробное ядро `sing-box.exe` идут `direct` — проверка идёт напрямую, обход
  не останавливается. `RejectedBootCheckService` (тестовый VPN отсева) при TUN-обходе
  по-прежнему не запускается: VpnService занят обходом.
- **Скрытая проверка не стирает live-флаги выбранного сервера (1.4.86):**
  `ProbeClient.Apply`/`ApplyLiveResults` не сбрасывают уже подтверждённые `YoutubeOk`/
  `TelegramOk`/`DiscordOk`/`UniversalOk` у сервера, через который идёт трафик туннеля
  (`IsLiveTunnelNode`: `NodeStore.Selected` + `TunnelService.State == Running` или
  `CoreRuntime.IsRunning`): `:probe` проверяет через Clash API и может ложно не подтвердить
  Discord, хотя через туннель он работает. `TunnelService.RefreshSelectedServiceBadgesAsync`
  перепроверяет недостающие службы смешанным трафиком не чаще раза в минуту (было 10).
- **Поиск рабочих на Android (1.3.99):** `ProbeProfile.SearchBatch` = 200,
  `SearchIntervalWhenFew` = 1 мин; в `RunBatchAsync` сортировка `Working` →
  `sourceScore` → `TriedAtUtc` → `LastSeenUtc`, чтобы партии не уходили целиком
  в большие мёртвые списки (как на ПК, где партия 150–200 даёт 44–52 рабочих).
- **Подтверждение подключения (1.3.96, Android):** после Clash-API delay-проверки
  `HealthTickAsync` требует реальные байты через mixed-порт
  (`NetworkProbe.HasRealTrafficAsync`, ≥256 байт тела, таймаут 5 с на адрес;
  для `ActiveService=YouTube` — `www.youtube.com/`, иначе Cloudflare trace/YouTube/
  jsDelivr). До подтверждения один провал → переключение; после подтверждения
  провал health-check повторяется через 8 с (3 провала → переключение), а провал
  автоматического замера скорости вызывает `RequestHealthCheck()` сразу. Так
  отсеиваются узлы, которые отвечают на `/generate_204`, но зависают на теле ответа.
- **TUN и QUIC (1.3.95):** в TUN-режиме `BuildRouteRules` добавляет правило
  `network=udp, port=443, action=reject` (после `ip_is_private`): VLESS с
  `flow=xtls-rprx-vision` и большинство публичных узлов не пропускают UDP/443,
  без reject видео YouTube зависает на буферизации, хотя проверка и health-check
  проходят по TCP. С reject YouTube/браузер переходят на TCP через тот же сервер.
- Проверки идут во **вспомогательном** ядре (`HiddenProbeService`, порты 22000+ на Windows;
  процесс `:probe`, порты 21800+ на Android) — текущее подключение и TUN не перезапускаются.
  При активном TUN (VPN, ПК) проверяются только уже загруженные серверы; при TUN-обходе
  проверка работает и обход не останавливается (VieNLink.exe и пробное ядро `sing-box.exe`
  — `direct`; на Android приложение и `:probe` исключены из VpnService).
  Партия перемешивается по источникам; фон-такт ограничен 6 минутами, затем следующий такт.
  Рабочему серверу при перепроверке проверяются все службы, включая ранее отмеченные
  `false` (иначе служба, однажды не открывшаяся, больше не проверялась бы и пропадала
  из счётчиков/распределения по сервисам; 1.4.96), а полный перебор 18 доменов повторяется
  не чаще раза в 30 минут — поэтому стартовая перепроверка после входа в приложение
  занимает секунды, а не десятки секунд (`NodeTester.TestBatchAsync`,
  `ProbeProfile.ProbeConcurrency` 8/10). На ПК то же (`ProxyManager.TestWithApiAsync`).
- Дедупликация (`NodeDedup.Collapse`): точные дубли по outbound убираются, на один хост:порт
  остаётся до `NodeLimits.MaxPerEndpoint` (4) вариантов; результаты проверок переносятся только
  между точными дублями.
- Свежесть данных: `LastSeenUtc` при сборе; в кэше удаляются не встречавшиеся дольше
  `KeepUnseenNodeDays` (7). Лимит списка `NodeLimits.DefaultMaxTotal` (1000 — и ПК, и Android,
  было 5000; на ТВ тоже 1000), из Telegram — посты за `TelegramText.FreshHours` (12 ч),
  источники — обновлявшиеся за `SourceFreshnessHours` (12 ч, было 24; схема настроек 7).
  При переполнении `NodeLimits.Trim` оставляет личные, рабочие/проверенные, не из медленных
  источников, с большим `OpenDomains`, затем самые свежие по `LastSeenUtc`; при следующей
  загрузке источников новые свежие серверы вытесняют старые непроверенные.
- Чёрный список источников (`sources-blacklist.json`, `SourceBlacklist`): ручная блокировка
  навсегда, автоматическая — мягкая на 30 дней. Причины `barren`/`mirror`/`gone`/`manual`;
  ключи — URL, репозиторий (GitHub/GitLab/Gitee) и «семейство» ежедневных URL с датой.
  Проверяется при автопоиске (до скачивания), в `LoadSources`/`CollectAsync`, при ручном
  добавлении и при удалении автоисточника. «Мои» подписки авто-блокировкой не трогаются.
- Негативный кэш серверов (`servers-blacklist.json`, `NodeNegativeCache`): провалы ядра —
  по полному `Id` узла (24 ч, у подтверждённо мёртвого рабочего 48 ч), TCP-отсев — по
  `host:port` (6 ч), успешная проверка снимает запись. Фильтр — в `CollectAsync`/`ParseText`
  до `RegisterNodes`; пропущенное считается в `LastSuppressedCount`/`SuppressedNodeCount`.
  Процесс `:probe` кэш только читает (`SuppressWrites`), пишет основной процесс.
- Журнал: один суточный файл `vienlink-YYYYMMDD.log` с тегом категории, ротация 2 МБ.
  Категории (`AppLogCategories`) — «Всё · Обход · Проверки · MTProto · Обновления · Ошибки»,
  на ПК и Android одинаковые. Хранение — **72 часа** (`AppLog.RetentionHours`): старые
  журналы, `.log.1`, `core-stderr.log`, временные `runtime/*.json`, файлы `rawcache` и
  `probe-*.json` удаляются; чистка при старте и раз в час/в обслуживании.
- MTProto: сбор только реальных `tg://proxy`, проверка как у Telegram — FakeTLS/obfuscated2,
  полный DH-хендшейк (`req_pq_multi` → `req_DH_params` → `set_client_DH_params` → `dh_gen_ok`)
  и зашифрованный `ping` → `pong` (`MtProtoProbe`). Одного `resPQ` недостаточно. Пинг = время
  TCP-подключения (min из трёх), `HandshakeMs` только для диагностики. Нерабочие живут 24 ч,
  быстрая перепроверка через 30 мин; сбор каналов — раз в 60 мин (30 при недоборе), проверка
  рабочих — раз в 60 мин (`MtProtoSchedule`, 23.12.2026; на Android при погашенном экране и
  энергосбережении `MtProtoScheduler` не выполняется). Держим `MinWorking` (5) рабочих: при
  недоборе сбор чаще и до трёх партий проверки.
- Обходы DPI (Windows): zapret (`winws.exe` + WinDivert), свой движок на WinDivert
  (`DesyncService`), TUN-обход без узла (`TunBypassService` → SOCKS5 `TlsFragmentForwarder`).
  Все взаимоисключающие с прокси-узлом и друг с другом; требуют админа. В TUN-обходе обязательно
  правило `process_name: VieNLink.exe → direct` (иначе петля), плюс `sing-box.exe → direct`
  (пробное ядро проверки, 1.4.93), DNS/`resolve` — `ipv4_only`.
  Форвардер TUN-обхода (`TlsFragmentForwarder`) принимает и UDP (SOCKS5 `UDP ASSOCIATE`):
  когда галочка «Блокировать QUIC» снята, UDP/443 идёт в форвардер, и перед настоящим
  QUIC Initial он шлёт 11 копий фейкового Initial (шаблон zapret в `VieNLink.Core/Assets`,
  безобидный `www.google.com`, TTL 8). Байты не правятся, root не нужен; при блокировке
  по IP/сигнатуре фейк не помогает. С галочкой — прежний `reject` UDP/443.
  Пресеты Android — по конкретной сети (`wifi:<SSID>` / `cell:<MCCMNC>:<оператор>`), затем
  по типу сети, затем общая стратегия; при поднятом VPN VPN-сеть пропускается, иначе
  определяется неверно. Подтверждённые параметры по операторам копятся в
  `provider-presets.json` (локально) и экспортируются кнопкой «Поделиться подборками».
  Порядок применения: своё устройство → обновляемая база → зашитая в сборку.
  **Обновляемая база** (`ProviderPresetStore.RemoteUrl`) — тот же
  `VieNLink.Core/Assets/provider-presets.json`, но читается из репозитория
  (`raw.githubusercontent.com` + зеркала, не чаще раза в сутки, кэш
  `provider-presets-remote.json`), поэтому новые операторы доезжают без релиза; в ней
  принимаются только ключи `cell:` и известные стратегии, SSID Wi-Fi отбрасываются.
  **Отправка с устройств** (`ProviderPresetShare`) — по галочке согласия, которая видна
  всегда («Помогать другим: отправлять подобранные параметры», по умолчанию снята).
  Адрес приёмника берётся из базы — поле `uploadUrl` в `provider-presets.json`, а не из
  константы: включение отправки не требует новой версии, принимаются только http(s).
  Пока адреса нет, записи копятся в очереди (`provider-presets-outbox.json`, до 100,
  однотипная заменяется) и никуда не уходят; когда `uploadUrl` появился — обслуживание
  отправляет очередь в фоне. Уходят только `cell:<MCCMNC>`, стратегии, режим QUIC и версия
  приложения, без SSID, адресов и идентификаторов. Готовый приёмник —
  `build/collector/worker.js` (Cloudflare Worker + KV, лимит по IP, агрегат в формате базы).
  Удачные конфиги копятся в `bypass-profiles.json` и применяются первыми.
  Автоподбор проверяет видео по нескольким хостам googlevideo (до 2) и требует ≥64 КБ
  потока; если curl/HttpClient получают 0 (YouTube подписывает поток в JS, n-sig/PO-токен),
  вызывается **yt-dlp** (`YtDlpVideoProbe`, клиент `android`), который качает реальные
  байты. `yt-dlp.exe` скачивается один раз в `%LOCALAPPDATA%\VieNLink`. При ≥64 КБ
  стратегия получает `VideoOk`, перебор останавливается, профиль пишется с Quality 100.
  Список стратегий — кликабельные плашки (`StrategyRadioButton`), ручной выбор сохраняется
  (`DesyncManual`); «Только QUIC-фейк» проверяется QUIC-рукопожатием. Проверено
  23.11.2026: видео идёт по TCP со стратегией №2, yt-dlp скачал 629 172 байта.
- TUN на Windows требует `wintun.dll` и админа; системный прокси — WinINET (реестр +
  `InternetSetOption`), прежние настройки в `proxy-backup.json`, восстановление при старте.
- **ПК: стратегия обхода запоминается по сети (25.11.2026).** `NetworkIdentity` определяет
  текущую сеть (`wifi:<SSID>` через `netsh wlan show interfaces` в кодировке OEM,
  `eth:<адаптер>` по проводному адаптеру со шлюзом). Кэш 30 с, а обновление идёт **в фоне**:
  интерфейс получает прежнее значение и не ждёт `netsh` (процесс может отвечать сотни мс);
  синхронно сеть определяется только один раз, когда данных ещё нет. `BypassProfile.Networks`
  хранит сети, где конфиг реально работал; `BypassProfileStore.Ranked(mode, network)`
  поднимает их вверх, `Fits` — проверка совпадения. Так же упорядочены `ZapretService.GetPriorityOrder`
  и `DesyncService.GetPriorityOrder`. В строке состояния TUN-обхода видно сеть и сохранённую
  для неё стратегию. База операторов (`provider-presets.json`) на ПК не применяется: MCCMNC
  там не определить, а база по сетям — это `bypass-profiles.json`.
- `AppSettings.KillSwitch`: при падении ядра прокси не снимается (трафик не уходит напрямую).
- sing-box запускается в job-объекте с `KILL_ON_JOB_CLOSE`; конфиг с UUID удаляется после
  отключения и выхода (`runtime\sing-box-config.json`, UTF-8 без BOM).
- Источники: `sources.dat` шифруется DPAPI (`SecretStore`). Все источники включены по умолчанию
  (миграция схемы настроек 3). Каналы Telegram — только источники MTProto (читаются через RSS-
  зеркала), их `NodeSourceService.CollectAsync` пропускает.
- Автоматику можно выключить целиком: `AppSettings.AutomationPaused` («Остановить все процессы» /
  «Запустить все процессы») — гаснут проверки, MTProto, будильник, автообновления,
  автопереключение; туннель и ручные кнопки работают. Отдельные работы выключаются
  переключателями в настройках: `AutoDiscoverSources`, `AutoCollectServers`,
  `IdleTestEnabled`, `AutoMtProto`, `AutoUpdateCore`, `AutoCheckAppUpdates`.
- Отказы: при недоступном прямом интернете партия откатывается (`HasDirectInternetAsync`);
  если не открылась вся партия, а интернет есть, проверяется прямой выход `direct` самого
  пробного ядра (Clash API) — при его отказе партия тоже откатывается (`NodeTester`), иначе
  подтверждённые провалы рабочих серверов сохраняются и доходят до отсева. Неудачная
  проверка обновления не сдвигает следующую.
- `NodeSourceService.FetchRawAsync` при ошибке прокси повторяет запрос напрямую.

## UI-конвенции
- Русский язык во всём: интерфейс, логи, комментарии. В пользовательском тексте Android слово
  «узел» заменено на «сервер».
- Windows: верхний уровень «Подключение» / «Обход блокировок» / «Инструменты» /
  «Отсев — Перепроверка» / «Журнал» / «Общие». Кнопки шапки: «Отключить» (видна при активности),
  «Сменить сервер», «Поделиться» (копирует только `IP:порт`), «Отменить» во время операции.
  Список серверов скрыт — только сводка и проверка.
- Android, форм-фактор: `DeviceProfile` — телефон (портрет), планшет `sw600dp+`
  (`FullSensor`, две колонки), ТВ (`UiMode.TypeTelevision`, landscape, `Ui.LayoutScale` 1.35,
  подсветка фокуса для пульта). Не фиксировать портрет на больших экранах: Android 16
  всё равно игнорирует ограничение. ТВ-сборка — `publish-android.ps1 -TvBuild`
  (`com.vienlink.app.tv`, `LEANBACK_LAUNCHER`, баннер, без обязательного тача).
  Логика проверок на ТВ та же, что на телефоне (`ProbeProfile`: квоты 20/20, старт 150,
  партия 200, такт 1 мин, поиск 10/2 мин, лимит списка 1000), но только нужное для ТВ:
  проверяются Zona (универсальный доступ) и YouTube, без Telegram/Discord/MTProto, полного
  списка доменов и веб-автопоиска; `NodeTester.Concurrency` — 12 (слабый CPU), итоги и
  сводка показывают только Zona/YouTube. Сборка: `publish-android.ps1 -TvBuild -NoAot
  -Abi armeabi-v7a` → `release\VieNLink-<версия>-tv-arm32.apk` (релиз `v<версия>-android-tv`).
- Android: 4 нижние вкладки «Подключение / Обход / Инструменты / Настройки». Журнал —
  плитка в «Инструментах» (отдельный экран `LogActivity`). В шапке — счётчики сервисов,
  «Проверить серверы» (во время поиска «Остановить поиск»), «Авто-проверка» и
  «Поделиться списком», а также «MTProto» и «Добавить серверы»; «Сменить сервер» —
  в строке состояния. Пока идёт подключение кнопка называется «Отмена». Экран портретный
  (`BaseActivity`), приложение не включает автоповорот и не меняет системную настройку.
- Android: «Поделиться списком» упаковывает все текущие рабочие серверы в файл
  `vienlink-working-servers.txt` (одна ссылка на строку, `cache/share`, отдаётся через
  `UpdateFileProvider` по `ACTION_SEND`/`EXTRA_STREAM`; запасной путь — буфер обмена).
  «Добавить серверы» принимает ссылку/`IP:порт` (проверяется вне общей очереди) или список:
  несколько строк, файл через «Из файла» (`ACTION_OPEN_DOCUMENT`) либо входящий
  `ACTION_SEND` с файлом в `MainActivity.HandleImport` (`GetSharedFileUri`). Серверы
  добавляются как «мои» (`NodeStore.AddManualBatch`) и сразу проверяются через
  `ProbeClient.RunUserAsync` (отменяет фоновую партию), лучший подключается. На ТВ те же
  «Поделиться списком» и «Добавить серверы» (MTProto на ТВ нет).
- Все диалоги — `AppDialog` через класс `VieNLink.MessageBox` (перекрывает системный), не
  `System.Windows.MessageBox`.
- Долгие операции обязаны показывать ход и отменяться: `BeginOperation`/`EndOperation`,
  `TryTakeOverAutoAsync` (ручное действие вытесняет автообновление), в MTProto — кнопки
  «Остановить сбор»/«Остановить проверку».
- Иерархия кнопок: `PrimaryButton` — главное действие, `AccentSmallButton` — следующий шаг,
  остальное `SmallButton`.

## Релизы
- Перед сборкой закрыть `VieNLink.exe` (для `publish-installer.ps1` есть `-AllowRunning` —
  собирает, не трогая запущенный установленный exe).
- Windows: `build\publish-installer.ps1` → портативный ZIP + `setup.exe` (подпись `CN=VieN`).
  Быстрый вариант для релиза: `build\publish-installer.ps1 -NoPortable` — только `setup.exe`,
  без ZIP и без ожидания упаковки. `publish-release.ps1` сам берёт SDK из
  `%LOCALAPPDATA%\dotnet\dotnet.exe` (в PATH бывает только runtime без SDK).
- **Не собирать лишнее.** Для локальной проверки/обновления телефона — только phone APK
  (`publish-android.ps1`; при необходимости `-NoAot`). Windows и ТВ — только к общему релизу
  пачкой, не «на всякий случай»: это минуты сборки и мегабайты мусора в `release\`.
- **После любых изменений — обновлять сборку на GitHub.** Владелец ждёт, что каждое
  изменение (код, проверки, UI, оценки) сразу выпускается новой версией: поднять
  `build/Version.props` (+1 patch, versionCode +1), обновить `CHANGELOG.md`, собрать
  Windows (`publish-installer.ps1`), phone APK (`publish-android.ps1`) и ТВ
  (`publish-android.ps1 -TvBuild -NoAot -Abi armeabi-v7a`), установить на ПК
  (`H:\VieNLink`, тихий setup с `/DIR="H:\VieNLink"` + запуск `--minimized`) и на телефон
  (`adb install -r`), опубликовать три pre-release (`v<версия>-beta`, `v<версия>-android`,
  `v<версия>-android-tv`) с ассетами, обновить `docs/handoff.md` и `docs/plan-2026.md`,
  запушить `main` и теги, лишние старые релизы/теги удалить (5 версий, Windows — 3).
- Браузер — **отдельное приложение** `VieNLink.Browser` со своей версией
  (`build/BrowserVersion.props`) и своим установщиком: `build\publish-browser.ps1` →
  `release\VieNLink-Browser-<версия>-setup.exe` + ZIP (`build\browser-installer.iss`).
  Связь с VPN — локальный канал `VieNLink.Vpn` (`VpnClient` в браузере, `VpnPipeServer` в VPN).
  Релизы браузера пока **не публикуются** (решение владельца), сборка только локально.
- Android: `build\publish-android.ps1` (подписанный APK + `.apk.sha256`). Магазинных сборок
  (RuStore/Google Play) в проекте нет — они удалены 16.12.2026, приложение ставится вручную.
- Теги: `v<версия>-beta` (Windows) и `v<версия>-android` (+ `v<версия>-android-tv`); релизы —
  pre-release с assets (`setup.exe`, ZIP, `SHA256SUMS.txt`; APK + `.apk.sha256`).
- **1.4.89 — стабильная версия, защищена от удаления (31.12.2026).** Релизы 1.4.89 на GitHub
  помечены как полные (Windows — Latest), теги защищены ruleset `stable-1.4.89-protection`
  (id 30954091); локальные артефакты 1.4.89 сохраняются всегда через
  `build/StableVersion.props` (`clean.ps1` не удаляет их даже с `-All`). **Никогда не
  удалять релизы, теги и файлы 1.4.89**, даже при чистке старых версий ниже.
- **На GitHub хранить только последние 5 версий; для ПК (Windows) — не больше 3.** После
  публикации новой версии старые релизы и их теги (Windows, Android, Android TV — всё, что
  относится к версиям старше пятой от текущей) удалять: `gh release delete <tag> --yes --cleanup-tag`
  и `git push origin --delete <tag>`. Одна версия = один номер (1.3.87) со всеми её
  платформенными релизами/тегами. **Для ПК (Windows-релизы `v<версия>-beta`) хранить не больше
  3 последних версий**: при выходе новой Windows-версии удалять Windows-релиз/тег старше
  третьего (Android/ТВ при этом живут до 5 версий). Пример: при выходе 1.3.91 на GitHub
  остаются версии 1.3.87–1.3.91 (5 версий), но Windows-релизов — только 1.3.89–1.3.91 (3).
  Сейчас на GitHub: Android/ТВ 1.4.89 (защищённая) и 1.4.92–1.4.95 (5 версий); Windows
  1.4.89 (Latest, защищена) + 1.4.93–1.4.95 (три последних).
- GitHub в РФ часто недоступен: зеркала `ghfast.top`, `gh-proxy.com`; API-лимит — резервная
  atom-лента. Windows-обновлятор пропускает релизы без `setup.exe`.
- Android-обновление: `releases?per_page=30` (не `latest`), выбор максимальной версии с APK,
  проверка SHA-256, установка через `PackageInstaller`. Кэш APK переиспользуется по маркеру.
- Play Protect предупреждает о сайдлоаде — ожидаемо (VPN + установка пакетов), инструкция в README.

## Новый ПК и ключи подписи
- **Окружение (поставить один раз):** .NET 10 SDK (`%LOCALAPPDATA%\dotnet\dotnet.exe` или из PATH),
  Android SDK + JDK 17 (для Android-сборок; `%LOCALAPPDATA%\android-sdk`, `%LOCALAPPDATA%\jdk17`),
  Inno Setup 6 (для `setup.exe`).
- **Ключи подписи** — только в приватном репозитории `VieNchikkk/VieNLink-signing-backup`
  (в публичный `VieNLink` не попадают): Android `vienlink-android.jks` (alias `vienlink`) +
  `android-signing.pass`; Windows `vienlink-windows.pfx` + `windows-signing.pass`. Локальная копия —
  `%LOCALAPPDATA%\VieNLink\signing\`, отпечаток Windows — `build\signing.thumbprint`.
- **На новом ПК один раз:** `gh auth login` (либо заранее
  `gh repo clone VieNchikkk/VieNLink-signing-backup` рядом с проектом). Дальше всё само:
  `build\signing-backup.ps1` скачивает ключи через `gh` (или `git` с сохранённым входом),
  `publish-android.ps1` подписывает APK, `build\windows-signing.ps1` импортирует PFX в
  `Cert:\CurrentUser\My` и подписывает `VieNLink.exe`/`setup.exe`. Новые ключи молча не создаются.
  Без входа в GitHub Android-сборка остановится с подсказкой, Windows соберётся без подписи с
  предупреждением.
- Текущие ключи: Android — SHA-256 `BD:E4:8B:2F:…:24:63:C7`, до 2054; Windows — `CN=VieN`, SHA-1
  `BCA07B1E83B0B6D18F9EB59F19FE41453045425A`, самоподписанный, до 21.12.2036 (статус
  `Get-AuthenticodeSignature` — `UnknownError`, как у старых релизов). Старый сертификат
  `CN=VieN` (`2EFDB85C…`, старые APK и setup 1.3.69) утрачен; для Android-сборок поверх старых
  релизов с GitHub нужна переустановка.

## Грабли
- **Не проверять подпись/сертификат установщика обновления в приложении (25.12.2026).**
  Владелец потребовал убрать такие проверки: они отклоняли обновление 1.3.61 → 1.4.69
  из-за смены самоподписанного сертификата (`5ABC8A0F…` → `BCA07B1E…`). В 1.4.70
  удалены `SignedFileVerifier`, `ApkSignatureVerifier`, `AppUpdateService.IsTrustedSignedFile`
  и SelfTest `updatesig`; SHA-256 APK остался обязательным. Сами сборки по-прежнему
  подписываются (`build/signing.thumbprint` — `BCA07B1E…`, не старый отпечаток).
- **Не запускать `publish-installer.ps1` и `publish-android.ps1` параллельно.** Оба в конце
  вызывают `clean.ps1`, который чистит общие `VieNLink\bin`, `VieNLink\obj`, `VieNLink.Core\bin`:
  Windows-публикация теряет `VieNLink.Core.dll` (single-file exe собирается без неё) и
  установленное приложение падает с `FileNotFoundException: VieNLink.Core, Version=…`
  (подтверждено 25.12.2026 на 1.4.69). Собирать релизы строго последовательно.
- sing-box не понимает BOM; `xhttp/splithttp` не поддерживается (нужен второй движок).
- Без секции `dns` sing-box не разрешает доменные адреса серверов: в Android/libbox
  `local`-DNS отдаёт `empty result`, рабочие серверы с доменным адресом бракуются.
  Пробному ядру Android задаётся явный `udp 1.1.1.1` + `ipv4_only`
  (`SingBoxConfigBuilder.Build(..., explicitDns: true)`); ПК оставлен на системном DNS.
- `flow=xtls-rprx-vision-udp443` нормализуется до `xtls-rprx-vision`.
- `Libs\libbox.aar` SDK .NET Android подхватывает автоматически; не добавлять его в csproj
  через `<AndroidAarLibrary Include>` или `AndroidAarLibrariesDirectory` — двойное включение
  кладёт `libgojni.so` в APK дважды (XA4301). Класс привязки переименован
  `Transforms\Metadata.xml` в `Libbox.LibboxCore` (в Java остаётся `libbox.Libbox`) — иначе
  генератор привязок выдаёт BG8403. AAR пересобран под 16-КБ страницы Android 16
  (`-extldflags=-Wl,-z,max-page-size=16384`, сейчас из sing-box **1.14.12**);
  `publish-android.ps1` выравнивает APK через `zipalign -P 16 -f 4`. При обновлении
  версии libbox новые методы `PlatformInterface` реализовать в `VieNLinkJavaPlatform.java`
  и `LibBoxPlatform.cs` (в 1.14.12 это `underAppStore()` → `false`), а `arm32`-библиотеку
  для ТВ пересобрать из того же тега (`libgojni-armeabi-v7a.so.zip`).
- `ConnectivityManager.GetAllNetworks()` не использовать: список сетей — через
  `NetworkRegistry.Snapshot()` (современный `RegisterNetworkCallback`, подстановочный
  запрос, отдельный `HandlerThread`; старт в `VieNLinkApp.OnCreate`). В Java-мосте
  `pickPhysicalNetwork` берёт снимок кэша существующего `NetworkCallback`; `#pragma` и
  `NoWarn` в Android-проекте отсутствуют — не возвращать их.
- Если `sing-box check` падает, `ProxyManager.FilterBrokenNodesAsync` делит список пополам и
  выбрасывает несовместимые серверы.
- `LinkParser.ApplyTransport` без `default`: неизвестный транспорт молча даёт «VLESS поверх TCP».
- Clash API даёт только задержку; объём/скорость — прямым замером (`MeasureSpeedAsync`).
- ТСПУ «морозит» TCP после ~25 пакетов: «сайт открылся» ≠ «годится для видео».
- В TUN-обходе (C#-форвардер) работают только разрезы в естественном порядке, TLS-записи и OOB.
  Перестановка кусков и fake требуют правки уже отправленных байтов (raw-пакеты): ядро присваивает
  seq в порядке `send`, и сервер собирает «хвост + начало». `DisorderSni`/TTL-стратегии удалены.
  Для TCP-fake нужен native ciadpi (MIT) или root; QUIC-фейк работает без root через UDP-релей
  форвардера (это отдельная датаграмма, байты настоящей не правятся). На практике YouTube (страницы и видео,
  Wi-Fi и LTE) открывается стратегией **OOB**; проверять видео в приложении YouTube
  (`media_session`), а не в Chrome mobile web — он даёт ложные таймауты/сбросы.
- Локальный GGC YouTube у некоторых провайдеров блокируется по IP: видео без прокси-сервера
  не поднять (проверено всеми стратегиями zapret и нашим движком).
- Кастомный `TabItem` не отдаёт содержимое вкладок в UI Automation — автоклики по вкладкам ПК
  не работают; проверять через `SelfTest`, журнал или скриншоты устройства.
- Android может зависнуть после фона из-за **дедлока остановки мира MonoVM** (главный поток
  и все управляемые потоки в `sigsuspend`, ANR `Broadcast … MAINTENANCE`, окно не рисуется,
  `reportedDrawn=false`). В коде не лечится; обход — `VieNLink.Android/Environment.txt`
  (`MONO_GC_PARAMS=nursery-size=16m`, `MONO_THREADS_SUSPEND=coop`), тяжёлая работа после
  возврата — только в фоне с задержкой (см. `docs/handoff.md` от 23.11.2026).
- Android 11 (Lenovo TB-J706F): Release **с AOT** падает SIGSEGV через ~1 с после старта
  (Debug и no-AOT работают). `RunAOTCompilation=false`/`AndroidEnableProfiledAot=false`
  в csproj; `publish-android.ps1 -NoAot` — для планшета/ТВ обязательно.
- Java-платформа (`com.vienlink.platform`) вызывается из C# по имени: `Class.forName` нужен
  **загрузчик приложения** (`Application.Context.ClassLoader`), иначе boot loader не находит
  класс; в Release обязателен `keep-java.txt` (`-keep class com.vienlink.platform.**`).
- Android Activity не экспортированы: `am start` их не откроет, навигация — тапами.
- Без `VieNLink.Android\Libs\libbox.aar` Android **не собирается**: `Java/VieNLinkJavaPlatform.java`
  реализует `libbox.PlatformInterface`, и javac даёт ~109 ошибок `method does not override`.
  `-p:AndroidJavaPlatform=false` не спасает — SDK рекурсивно подхватывает `**/*.java` глобом.
  Лечится сборкой AAR (см. `Libs/README.md` и `docs/android-design.md` §15), а не отключением
  флага.
- Средства управления (`build\*.ps1`) — UTF-8 **с BOM**: без BOM PowerShell 5.1 на русской
  локали читает их как cp1251, и скрипт падает с ошибкой разбора (проверено на `clean.ps1`).
  Новые скрипты сохранять так же.
- Разбор собранного APK (`ilspycmd`): сборки лежат в `lib/<abi>/libassembly-store.so`,
  каждая сжата LZ4 (`XALZ`: 4 байта магии, uint32 индекс, uint32 размер, поток LZ4 block).

## Сборка и проверки
```
dotnet build VieNLink.slnx                     # Android-проект требует workload android
dotnet build VieNLink\VieNLink.csproj
dotnet run --project VieNLink.SelfTest -- parsers      # golden-тесты разбора (без сети)
dotnet run --project VieNLink.SelfTest -- checkconfigs  # все варианты конфига через sing-box check
dotnet run --project VieNLink.SelfTest -- cache|sources
dotnet run --project VieNLink.SelfTest -- statuslogic
dotnet run --project VieNLink.SelfTest -- hiddenprobe 5 # скрытая проверка рабочих серверов
dotnet run --project VieNLink.SelfTest -- forwarderudp # UDP-релей форвардера и QUIC-фейк
dotnet run --project VieNLink.SelfTest -- forwarderudpvia # то же через sing-box (socks → форвардер)
dotnet run --project VieNLink.SelfTest -- providerpresets # база параметров обхода по операторам
dotnet run --project VieNLink.SelfTest -- videoprobe   # проба видео автоподбора (нужен админ)
dotnet run --project VieNLink.SelfTest -- liveness 60 <url>
dotnet run --project VieNLink.SelfTest -- mtprotocheck 40
build\clean.ps1                                # убрать старые артефакты, bin/obj и временные файлы
```
С 24.11.2026 Java-платформа libbox включена во **все** Android-сборки по умолчанию
(обычная, тестовая, ТВ): на телефоне она не даёт зависаний MonoVM после фона.
Аварийный откат — `-p:AndroidJavaPlatform=false`.
Тестовая сборка (отдельный package, ставится рядом с обычной):
`build\publish-android.ps1 -TestBuild` → `release\VieNLink-<версия>-test.apk`
(`com.vienlink.app.test`, «VieNLink Test»).
Android (отдельный SDK, без админа):
```powershell
$dotnet = "$env:LOCALAPPDATA\dotnet\dotnet.exe"
& $dotnet build VieNLink.Android\VieNLink.Android.csproj -c Debug `
    -p:AndroidSdkDirectory="$env:LOCALAPPDATA\android-sdk" `
    -p:JavaSdkDirectory="$env:LOCALAPPDATA\jdk17"
```
Устройство: `adb` из того же SDK. `CI` — `.github/workflows/build.yml` гоняет `parsers`.

## Правила работы
- Только точечные правки, без переписывания архитектуры без просьбы. UI — в XAML (кроме трея).
- Задачу считать сделанной только после прогона проверки (`dotnet build`, нужный режим `SelfTest`),
  а не после написания кода. Результат сборки сообщать.
- **Не копить мусор.** После сборки/релиза в `release\` остаётся только текущая версия; старые
  установщики, ZIP, APK, `.idsig` и распакованные папки удаляются. Для этого есть
  `build\clean.ps1` (его же вызывают `publish-android.ps1` и `publish-installer.ps1` в конце).
  Промежуточные `bin/obj` и временные файлы сборки тоже не держим.
- Архитектурные решения фиксировать в `docs/plan-2026.md` («Решения») с датой и причиной.
- Перед передачей сессии обновлять `docs/handoff.md` (состояние, следующий шаг, грабли).
- Секреты (ключи подписи, токены подписок) в репозиторий не попадают.
