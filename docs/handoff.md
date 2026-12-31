# Передача контекста (handoff)

Обновлено: 31.12.2026. Читать в порядке: `AGENTS.md` → этот файл → `docs/plan-2026.md`
(журнал и архив решений). Перед передачей сессии — обновить этот файл.

- **1.4.96 (31.12.2026): иконка Android снова как на ПК; серверы правильно распределяются
  по сервисам.** Иконка: удалена адаптивная иконка из 1.4.92 (`mipmap-anydpi-v26/ic_launcher.xml`,
  `drawable/ic_launcher_foreground.xml`, `ic_launcher_background.xml`, `ic_launcher_monochrome.xml`) —
  вектор рисовал «WL» вместо «VL»; на Android снова прежняя PNG-иконка из `mipmap-*`
  (как на ПК: тёмный скруглённый квадрат, рамка, знак VL с градиентом), шапка и «О программе» —
  `@mipmap/ic_launcher`. Сервисы: с 1.4.85 `NodeTester.SelectProbes` (Android) и
  `ProxyManager` (ПК) проверяли рабочему серверу только Cloudflare и уже отмеченные службы,
  поэтому служба с `false` (ложный таймаут/быстрая проверка перед подключением) больше
  никогда не проверялась — сервер открывал больше сервисов, чем показывали счётчики,
  кнопки и карточка «СЕРВЕР ОТКРЫВАЕТ». Теперь Android `SelectProbes` снова проверяет все
  службы (кроме `onlyService`), `fullDomains` управляет только 18 доменами; ПК
  `ProxyManager.TestWithApiAsync` — `checkYoutube/checkTelegram/checkDiscord = true`.
  Android `ConfirmOnceAsync` использует `ProbeUrls` (на ТВ — только Zona/YouTube, без
  Cloudflare/Telegram/Discord); сводка партии считает Discord по `node.DiscordOk`; health
  Discord сначала пробует `discord.com/api/v9/gateway`; `TunnelService` на ТВ для
  «Универсального» (Zona) проверяет адреса Zona. ПК `ProbeBlockedDomainsAsync` больше не
  перезаписывает `DiscordOk` и проверяет `discord.com` через API-шлюз; Android
  `BuildFullProbes` — так же. SelfTest `parsers`, `checkconfigs` — «ИТОГ: всё в порядке»,
  `statuslogic` — 2 сетевых теста gstatic/google не прошли (таймаут внешней сети),
  `parsers`/`checkconfigs` — «ИТОГ: всё в порядке»; Windows Release/Android Debug — 0 ошибок.
  Собрано: setup 97 006 128 б (`F6104862…`), ZIP 104 952 062 б (`E41818B9…`), phone APK
  45 868 775 б (`84F8B8C4…`), TV APK 40 805 319 б (`615188D8…`). Установлено: ПК 1.4.96.0
  (`ProductVersion 1.4.96-beta+42ca1a7…`, `%LOCALAPPDATA%\Programs\VieNLink`, установщик
  exit=0, запущен `--minimized`), RMX5120 1.4.96/10541 (`adb install -r`, запускается,
  MainActivity на переднем плане); на ТВ не устанавливалось (просьба владельца). Опубликованы
  pre-release `v1.4.96-beta`, `v1.4.96-android`, `v1.4.96-android-tv` на коммите `c843807`
  (ассеты сверены по размерам и SHA-256); удалены `v1.4.92-android`, `v1.4.92-android-tv`,
  `v1.4.93-beta`; на GitHub остались Android/ТВ 1.4.89 (защищённая) и 1.4.93–1.96 (5),
  Windows 1.4.89 (Latest, защищена) + 1.4.94–1.96 (три последних). Версия 1.4.96 / 10541.
- **1.4.95 (31.12.2026): серверы не удаляются при провале, скрытые возвращаются, TUN-проверка
  снова работает.** `NodeHealth.RegisterFailure` не ставит `Dead` (ни рабочим после 5, ни
  непроверенным) — запись остаётся в списке с `FailCount` и перепроверяется; в счётчиках
  скрывается при `FailCount > 1`, `IsUsable` — при любом провале. `HiddenNodeStore.TakeAll`
  в `NodeStore.EnsureLoaded` возвращает накопленные скрытые в список как непроверенные
  (на телефоне вернулось 500 — лимит скрытого списка, затем список подрезан лимитом 400;
  в логе «Возвращено из скрытых в список: 500»). Проверка в TUN-обходе снова разрешена
  (как в 1.4.93/1.4.94: Android — приложение и `:probe` вне VpnService; ПК — `VieNLink.exe`
  и `sing-box.exe` direct; обход не останавливается). Сохранены защита от массового провала
  и снятые окна 30/5/10 минут из 1.4.94. SelfTest `statuslogic`/`parsers`/`checkconfigs` —
  «ИТОГ: всё в порядке»; Windows/SelfTest — 0/0; Debug и Debug `AndroidJavaPlatform=false` —
  0/0 (после очистки obj). Собрано и опубликовано: setup 97 010 056 б `5391381E…`, ZIP
  104 952 146 б `3171ED28…`, phone APK 45 873 124 б `995B0CFC…`, TV APK 40 809 668 б
  `840E5D9A…`. Первая Windows-сборка 1.4.95 (setup 97 010 344 б `A5F521D0…`, ZIP
  104 952 374 б `E2F0B402…`) собралась без `VieNLink.Core` (шла одновременно с фоновой
  Android-сборкой; падала с `FileNotFoundException: VieNLink.Core`) — пересобрано
  последовательно после очистки `VieNLink\bin`/`obj`/`VieNLink.Core\bin`, установка
  проверена (запуск, ядро 1.14.12, прокси), ассеты `v1.4.95-beta` перезалиты (`--clobber`,
  новый `SHA256SUMS.txt` `72F5C144…`). Установлено: ПК 1.4.95.0
  (`ProductVersion 1.4.95-beta+e1b7298…`, запущен
  `--minimized`), RMX5120 1.4.95/10540 (возвращено из скрытых 500, в логе «Возвращено из
  скрытых в список: 500»; список подрезан лимитом 400; 48 рабочих, авто-проверка включена,
  удалено 0). Опубликованы pre-release `v1.4.95-beta`, `v1.4.95-android`,
  `v1.4.95-android-tv` на коммите `e1b7298`; удалены `v1.4.91-android`,
  `v1.4.91-android-tv`, `v1.4.92-beta`. На GitHub: Android/ТВ 1.4.89 (защищённая) и
  1.4.92–1.4.95 (5 версий), Windows 1.4.89 (Latest, защищена) + 1.4.93–1.4.95 (три
  последних). Версия 1.4.95 / 10540.
- **1.4.94 (31.12.2026): защита от массового провала и удаление окон 30/5/10 минут.**
  После инцидента 1.4.93 (фоновая :probe проверила 186 новых, получила 0 рабочих и удалила
  139 непроверенных в скрытые; плюс 30-минутное окно скрыло устаревших рабочих из счётчика)
  добавлена защита: партия 20+ с 0 успешных не применяется (`ProbeClient.RunAsync` откатывает
  live-результаты, `Apply` защищён; на ПК уже был `massRollback`), TCP-предпроверка при 0
  ответивших не удаляет. Убрано 30-минутное окно (`IsCountable`/`IsWorkingResult`/`NodeHealth`
  — льгота 1 провала и удаление после 5 подряд без 30 минут; `WorkingDeadAfterMinutes`
  удалён), окно свежести 5/10 минут из `IsUsable`, стартовое окно `IsCountableForDisplay`,
  подписи «не проверялись за 30 мин». TUN-обход сохранён (проверка в нём работает; ПК:
  `VieNLink.exe` и `sing-box.exe` direct; Android: приложение и `:probe` вне VpnService).
  SelfTest `statuslogic`/`parsers`/`checkconfigs` — «ИТОГ: всё в порядке»; Windows/SelfTest,
  Android Debug/Release/TestBuild/TvBuild/JavaPlatform=false — 0/0. Собрано и опубликовано:
  setup 97 013 536 б `74461DEA…`, ZIP 104 952 087 б `FCD18C99…`, phone APK 45 873 124 б
  `DDE40116…`, TV APK 40 809 668 б `92750FB7…`. Установлено: ПК 1.4.94.0 (`ProductVersion
  1.4.94-beta+0c3f743…`, запущен `--minimized`, SS-GB подключён), RMX5120 1.4.94/10539
  (авто-проверка включена; перепроверка 50 рабочих — 42 подтверждено, 8 с провалом, удалено
  0; скрытые перепроверяются партиями, удалено 0). Опубликованы pre-release `v1.4.94-beta`,
  `v1.4.94-android`, `v1.4.94-android-tv` на коммите `0c3f743`; удалены `v1.4.90-android`,
  `v1.4.90-android-tv`, `v1.4.91-beta`. На GitHub: Android/ТВ 1.4.89 (защищённая) и
  1.4.91–1.4.94 (5 версий), Windows 1.4.89 (Latest, защищена) + 1.4.92–1.4.94 (три
  последних). Версия 1.4.94 / 10539.
- **1.4.93 (31.12.2026): проверка серверов работает при TUN-обходе (Android и ПК), обход не
  останавливается.** Android: сняты запреты `IsBypassMode` в `ProbeClient` (`RunAsync`,
  `RunBatchAsync`, `EnsureWorkingQuotaAsync`), `ProbeScheduler` (фон и добор сервисов) и
  `Maintenance` (стартовая, фоновая, перепроверка рабочих); `vpnActive` учитывает TUN-обход
  (тяжёлый поиск реже); `IsLiveTunnelNode` по-прежнему исключает `IsBypassMode`; тестовый VPN
  отсева при обходе не запускается (VpnService занят). Приложение и `:probe` уже исключены
  из VpnService (`AddDisallowedApplication`), поэтому проверка идёт напрямую. ПК:
  `SingBoxConfigBuilder.BuildTunBypass` добавляет в direct-правило `sing-box.exe` рядом с
  `VieNLink.exe` (трафик скрытого ядра и TCP-предпроверка идут напрямую); `RunTestAsync`
  не останавливает TUN-обход; `RunIdleTestAsync` работает при обходе, но с партией ≤5 и
  параллельностью ≤4 (ручная — 8). SelfTest `checkconfigs`/`parsers` — «ИТОГ: всё в
  порядке»; Windows Release/SelfTest — 0/0; Android Debug/Release/TestBuild/TvBuild/
  JavaPlatform=false — 0/0. TestBuild 1.4.93 на RMX5120 (10538) при работающем TUN-обходе:
  ручной поиск `:probe` проверил партии 169/162/157 (4/77 рабочих, рабочие подтверждены),
  TUN-обход не останавливался; «Остановить поиск» завершил `:probe`, обход продолжил работу.
  Живой TUN-обход на ПК не запускался (нет прав администратора), конфиг проверен SelfTest.
  Собрано и опубликовано: setup 97 001 480 б `6E96E019…`, ZIP 104 952 454 б `1762BAAF…`,
  phone APK 45 873 124 б `EB132622…`, TV APK 40 809 668 б `1196ED4D…`; установлено
  ПК 1.4.93.0 (`ProductVersion 1.4.93-beta+886fef9…`, `%LOCALAPPDATA%\Programs\VieNLink`,
  запущен `--minimized`, прокси и ядро работают) и RMX5120 1.4.93/10538 (`adb install -r`,
  TUN Running, `Подключение подтверждено: 🇳🇱NL_6`); pre-release `v1.4.93-beta`,
  `v1.4.93-android`, `v1.4.93-android-tv` на коммите `886fef9` (ассеты сверены по размерам
  и SHA-256). Удалены `v1.4.88-android`, `v1.4.88-android-tv`, `v1.4.90-beta`; на GitHub
  остались Android/ТВ 1.4.89–1.4.93 (5) и Windows 1.4.89 (Latest, защищена) + 1.4.91–1.93.
  Версия 1.4.93 / 10538; стабильная 1.4.89 защищена.
- **1.4.92 (31.12.2026): Android — ядро sing-box 1.14.12 и адаптивная иконка.**
  `libbox.aar` пересобран из `SagerNet/sing-box` v1.14.12 (arm64: 37 459 284 б, SHA-256
  `A510E945…`; `x/mobile v0.0.0-20261210021432-8278c22f72ca`; PT_LOAD `p_align=0x4000`);
  для ТВ пересобран arm32 (`libgojni-armeabi-v7a.so.zip` 35 679 911 б, SHA-256 `3E3B2E23…`).
  В `PlatformInterface` 1.14.12 добавлен `underAppStore()` — реализован в
  `VieNLinkJavaPlatform.java` и `LibBoxPlatform.cs` как `false` (сайдлоад).
  Иконка: `mipmap-anydpi-v26/ic_launcher.xml` + `drawable/ic_launcher_foreground.xml`
  (векторный WL `#9CCDB0`), `drawable/ic_launcher_background.xml` (градиент) и
  `<monochrome>` для Android 13+; PNG в `mipmap-*` остаются запасными. Сборки Android
  Debug/Release/TestBuild/TvBuild/JavaPlatform=false — 0/0; TestBuild 1.4.92 на RMX5120
  (10537): иконка адаптивная, `TUN поднят`, `Ядро запущено, состояние: Running`,
  `Подключение подтверждено`; тестовый пакет удалён. Собрано и опубликовано: setup 97 008 504 б
  `07153DD4…`, ZIP 104 952 616 б `09F656AD…`, phone APK 45 873 124 б `E9870D2F…`, TV APK
  40 809 668 б `0911B723…` (`libgojni.so` в phone/TV APK побайтно совпал с новыми
  arm64/arm32 сборками). Установлено: ПК 1.4.92.0 (`ProductVersion 1.4.92-beta+0060c0b…`,
  `%LOCALAPPDATA%\Programs\VieNLink`, запущен `--minimized`, прокси и ядро работают); RMX5120
  1.4.92/10537 (`adb install -r`, TUN Running, `Подключение подтверждено: 🇬🇧 SS-GB`).
  Опубликованы pre-release `v1.4.92-beta`, `v1.4.92-android`, `v1.4.92-android-tv` на коммите
  `0060c0b` (ассеты сверены по размерам и SHA-256); удалены `v1.4.87-android`,
  `v1.4.87-android-tv`; на GitHub остались Android/ТВ 1.4.88–1.4.92 (5) и Windows
  1.4.89–1.4.92 (1.4.89 — Latest и защищена + три последних). Версия 1.4.92 / 10537.
- **1.4.91 (31.12.2026): Android — сети через `RegisterNetworkCallback`, без `#pragma`/`NoWarn`.**
  `NetworkCompat.cs` удалён; добавлен `NetworkRegistry` (подстановочный
  `RegisterNetworkCallback`, отдельный `HandlerThread`, снимки с `NetworkCapabilities` и
  `LinkProperties`, onAvailable/onCapabilitiesChanged/onLinkPropertiesChanged/onLost,
  короткий прогрев, старт в `VieNLinkApp.OnCreate`). На `NetworkRegistry.Snapshot()`
  переведены `DefaultNetworkPicker`, `NetworkPresets.Detect`, SSID Wi-Fi, `HasUnderlyingNetwork`,
  `GetUpstreamDnsServers`, `FindStrictPrivateDns`, `VpnStarter.IsOtherVpnActive`. В
  `VieNLinkJavaBridge` `pickPhysicalNetwork` берёт снимок кэша существующего сетевого
  `NetworkCallback` (кэш обновляется в его обратных вызовах, очищается в
  `stopInterfaceMonitor`); `getAllNetworks()` больше нет ни в C#, ни в Java. В проекте нет
  `#pragma` и `NoWarn`. Сборки Android Debug/Release/TestBuild/TvBuild/JavaPlatform=false —
  0/0; SelfTest `parsers` — «ИТОГ: всё в порядке». TestBuild 1.4.91 установлен на RMX5120
  (10536): в logcat `Тест реестра сетей: WIFI+VALIDATED` (тестовый пакет удалён).
  Собрано и опубликовано: setup 97 008 296 б `2EE7D85A…`, ZIP 104 952 563 б `6104F32D…`,
  phone APK 45 504 231 б `E4CB2ED6…`, TV APK 40 461 255 б `75F3E886…`; установлено
  ПК 1.4.91.0 (`ProductVersion 1.4.91-beta+993535e…`, `%LOCALAPPDATA%\Programs\VieNLink`,
  запущен `--minimized`) и RMX5120 1.4.91/10536 (`adb install -r`, TUN Running, подключение
  подтверждено); pre-release `v1.4.91-beta`, `v1.4.91-android`, `v1.4.91-android-tv` на
  коммите `993535e`, ассеты сверены по SHA-256. Удалены `v1.4.86-android`,
  `v1.4.86-android-tv`, `v1.4.88-beta`; на GitHub остались Android/ТВ 1.4.87–1.4.91 (5) и
  Windows 1.4.89–1.4.91 (3). Версия `1.4.91` / `versionCode` 10536; стабильная 1.4.89
  по-прежнему защищена (`stable-1.4.89-protection`, Latest, полные релизы).
- **1.4.90 (31.12.2026): структурный рефакторинг Android + чистая сборка + ядро
  libbox под 16-КБ страницы.** Четыре самых крупных класса разбиты на partial-файлы по
  ответственности: `MainActivity` (4011 строк) → `MainActivity.cs` + `.Navigation`,
  `.Header`, `.HeaderRefresh`, `.Status`, `.Probe`, `.Connect`, `.Import`, `.Intents`
  (+ прежний `.Pages`); `NodeStore` (2397) → `.Counts`, `.Sources`, `.Merge`, `.Selection`,
  `.Config`; `TunnelService` (2447) → `.Health`, `.PrivateDns`, `.Bypass`, `.LibBox`;
  `ProbeClient` (1959) → `.Batches`, `.Run`, `.Quota`, `.Results`. Перенос членов проверен
  Roslyn-сверкой (94, 96, 52, 151 членов до и после — расхождений нет), поправлен
  XML-комментарий `NodeStore.Summary` (CS1734).
  Android доведён до **0 предупреждений / 0 ошибок** в Debug, Release и при
  `-p:AndroidJavaPlatform=false`; `NoWarn` из csproj убран. Единственное подавление —
  `NetworkCompat.AllNetworks` (`#pragma CA1422` вокруг `GetAllNetworks()`): синхронной
  замены перечисления всех сетей в Android нет. Устранены nullable- и платформенные
  предупреждения: `OperatingSystem.IsAndroidVersionAtLeast`, `NotificationActions`
  (`Notification.Action.Builder`), `GetParcelableExtra(name, class)` на API 33+, SSID через
  `NetworkCapabilities.TransportInfo` на API 31+, `WindowInsetsController` (создание
  `DecorView` до обращения и повтор в `OnResume` — иначе в `OnCreate` падало «тема окна:
  ...DecorView.getWindowInsetsController() on a null object reference», найдено в живом
  тесте), `Ui.GetInsets(SystemBars() | Ime())` на API 30+, общий `NodeStore.ReadAssetText`,
  nullable-прогресс `StrategyAutotune`, `CoreRuntime`/`TunnelService._tunDenied` под
  `#if !JAVA_PLATFORM`, Javadoc моста (CS1572). `TypeSpecialUse` — только с API 34+,
  `VpnStarter.IsOtherVpnActive` на API <30 сразу возвращает false (`OwnerUid` с API 30).
  `libbox.aar` пересобран 31.12.2026 из `SagerNet/sing-box` v1.14.4 (gomobile + NDK r27c)
  с `-extldflags=-Wl,-z,max-page-size=16384`: все PT_LOAD `p_align=0x4000`, `classes.jar`
  и `AndroidManifest.xml` побайтно совпали со старыми (`classes.jar` SHA-256
  `AB73B491…`), размер AAR 37 107 809 б, SHA-256 `B17DBD50…`. `XA0141` исчезло;
  `publish-android.ps1` теперь вызывает `zipalign -P 16 -f 4`. AAR подхватывается SDK
  автоматически (явные `<AndroidAarLibrary>`/`AndroidAarLibrariesDirectory` удалены —
  было двойное включение и `XA4301`), тип привязки переименован `Transforms\Metadata.xml`
  в `Libbox.LibboxCore` (`BG8403`). Живая проверка: тестовая сборка
  (`publish-android.ps1 -TestBuild -NoAot`) ставилась на RMX5120 (Android 17, arm64):
  `libgojni.so` загрузилась, `CommandServer создан`, `TUN поднят`, «Ядро запущено,
  состояние: Running», скорость замерилась; тестовый пакет и APK удалены. Проверки:
  Windows Release/Browser/Core/SelfTest — 0/0; Android Debug/Release — 0/0; Android
  Debug `-p:AndroidJavaPlatform=false` — 0/0; SelfTest `statuslogic`, `parsers`,
  `autoconnect` — «ИТОГ: всё в порядке». Версия `1.4.90` / `versionCode` 10535.
  Стабильная версия **1.4.89** защищена от удаления: релизы на GitHub помечены как полные
  (Windows — Latest), теги защищены ruleset `stable-1.4.89-protection` (id 30954091,
  удаление/изменение запрещены), локальные артефакты сохраняются `clean.ps1` через
  `build/StableVersion.props`. Артефакты 1.4.90: setup 97 009 216 б `BE615CE1…`, ZIP
  104 952 646 б `3381D382…`, phone APK 45 496 039 б `9E9F82D0…` (versionCode 10535), TV
  APK 40 457 159 б `D4FFE0B2…`. Установлено: ПК 1.4.90.0 в
  `%LOCALAPPDATA%\Programs\VieNLink` (ProductVersion `1.4.90-beta+f3b4e01…`, запущен
  `--minimized`); RMX5120 — `adb install --no-incremental -r` 1.4.90 (10535, данные
  сохранены; после запуска `libgojni.so` загружается, `TUN поднят`, `Ядро запущено:
  Running`). Опубликованы pre-release `v1.4.90-beta`, `v1.4.90-android`,
  `v1.4.90-android-tv` на коммите `f3b4e01` (ассеты сверены по размерам и SHA-256); на
  GitHub остались Android/ТВ 1.4.86–1.4.90 (5 версий) и Windows 1.4.88–1.4.90 (3);
  удалены `v1.4.85-android`, `v1.4.85-android-tv`, `v1.4.87-beta`.
  Замечание по окружению: локальный SDK (`%LOCALAPPDATA%\dotnet`) не содержит runtime 10 —
  SelfTest запускается с `DOTNET_ROLL_FORWARD=LatestMajor` или системным `dotnet` 10.0.15.
  `statuslogic` делает реальные HTTP-запросы к gstatic/google: при сбое внешней сети
  проверки «обе отметки YouTube/Telegram» и «сводка считает оба сервиса» могут ложно
  упасть — повторный прогон проходит.
- **1.4.89 (31.12.2026): продолжение аудита конфликтов ядер и проверок — TUN-обход,
  ручной поиск и обновление источников.** `ProbeClient.RunAsync` сам проверяет
  `TunnelService.IsBypassMode` и возвращает «В TUN-обходе проверка серверов недоступна…»
  — раньше запрет обходили `RunUserAsync` (кнопка «Проверить»), `RecheckRejectedAsync`,
  `RunHiddenBatchAsync`, `PickVerifiedAsync`, и :probe запускался в TUN-обходе, где
  провайдер режет трафик (ложные провалы). `IsLiveTunnelNode` исключает `IsBypassMode`
  и `IsTestTunnel`. `FindNodesAsync` держит `BeginManualRun`/`EndManualRun` на весь
  прогон (включая перепроверку рабочих после партий новых) — фон не вклинивается
  между `RunBatchesAsync` и `RunBatchAsync(workingOnly, manual: true)`.
  `SourcesActivity.RunRefreshAsync` вытесняет фоновую партию
  (`TakeOverForManualAsync` + `RunBatchAsync(manual: true)`), а не получает «Проверка
  уже идёт». Проверено дополнительно: `Maintenance`/`ProbeScheduler` (guard'ы, Gate),
  `NodeStore.SaveNodes` под `Gate`, ПК (скрытое ядро `probe-config.json`/22000+, свой
  `SingBoxRunner`, ручная `waitForGate: true`, фон `false`, `RunIdleTestAsync` не идёт
  при TUN-обходе), DNS :probe явный, порты/конфиги разведены. SelfTest `statuslogic` —
  «ИТОГ: всё в порядке»; Windows Release/Android Debug — 0 ошибок. Артефакты 1.4.89:
  setup 97 010 896 б (`C48354B3AEE315F8C031D0DE96752DA48EBFB7D2E4D94F0D98FB4D186BA34783`),
  ZIP 104 952 687 б (`9EE517379170C9496EC8A6D77591056EBC235E251FA99F7E1327F894644D8507`),
  phone APK 45 479 655 б (`EAA7BB96ED563487092C5A1003D17987CB4B084DDA0BE37D11C83B7571F48EB1`),
  TV 40 448 967 б (`DE46A2F90AFCAF6C1308F44EB1FA9D41B100E862F5786576FC1E75C35103F1A6`).
  Установлено на RMX5120 (versionCode 10534) и ПК (1.4.89.0). Опубликованы pre-release
  `v1.4.89-beta`, `v1.4.89-android`, `v1.4.89-android-tv` (ассеты сверены: размеры
  совпадают). На GitHub: Android/ТВ 1.4.85, 1.4.86, 1.4.87, 1.4.88, 1.4.89 (5 версий);
  Windows 1.4.87, 1.4.88, 1.4.89 (3 версии). Удалены `v1.4.83-android`,
  `v1.4.83-android-tv`, `v1.4.86-beta`. Коммит `12126db`, все три тега `v1.4.89-*` на
  нём. `versionCode` 10534.
- **1.4.88 (31.12.2026): аудит конфликтов ядер и проверок — ручные проверки вытесняют
  фоновую, тестовый VPN отсева не мешает проверке серверов.** `ProbeClient`:
  `TakeOverProbeAsync` (отмена фоновой, ожидание выхода старого `RunAsync`/`Gate` до 10 с
  и `StopProbeProcess` до 4 с, снятие паузы) теперь вызывается и в `RunBatchesAsync`
  (ручной поиск «Проверить серверы»), и в `RecheckRejectedAsync`, а не только в
  `RunUserAsync` — раньше они при занятом фоне сдавались через ~5 с с «Проверка уже
  идёт». `RejectedBootCheckService.RunAsync` и `ProbeScheduler.Tick` не запускают тестовый
  VPN отсева при `ProbeClient.IsManualRun`/`IsRunning` (не занимали основное ядро
  20800/20801 и не меняли `Selected` посреди :probe). Подтверждено разделение ядер:
  `:probe` — отдельный процесс, порты 21800+ (`FindFreePort`), `files/probe` и temp
  `cache/probe`, свой секрет; приложение исключено из TUN во всех режимах; ПК —
  `probe-config.json`, порты 22000+, свой `SingBoxRunner`, ручная проверка ждёт gate.
  SelfTest `statuslogic` — «ИТОГ: всё в порядке»; Windows Release/Android Debug — 0
  ошибок. Артефакты 1.4.88: setup 97 010 328 б
  (`D8A59FC2BEB745C134476048F68B82746C891A7D784E5434239D72F31180DA84`), ZIP 104 952 712 б
  (`0C3431EEF0B04C0B968426BA3E7832566E6D7D9EE2A9EEAD156A6201020ACF0C`), phone APK
  45 479 655 б (`AD49DC2777FA3130498E44D09AE1C9D47C0BB26C9EBE2AEC304AB19F9C14D39F`),
  TV 40 448 967 б (`D320C187D9B0B03EB95F0C3913F05C4F24006C51B8794AF71564C4E84CB9148A`).
  Установлено на RMX5120 (versionCode 10533) и ПК (1.4.88.0). Опубликованы pre-release
  `v1.4.88-beta`, `v1.4.88-android`, `v1.4.88-android-tv` (ассеты сверены: размеры
  совпадают). На GitHub: Android/ТВ 1.4.83, 1.4.85, 1.4.86, 1.4.87, 1.4.88 (5 версий);
  Windows 1.4.86, 1.4.87, 1.4.88 (3 версии). Удалены `v1.4.82-android`,
  `v1.4.82-android-tv`, `v1.4.85-beta`. Коммит `b6f3b35`, все три тега `v1.4.88-*` на
  нём. `versionCode` 10533.
- **1.4.87 (31.12.2026): свежие рабочие серверы не копят провалы выше одного;
  меньше ложных провалов и конфликтов фона с ручной проверкой.** Жалоба владельца:
  «опять −2 сервера на андройде» — после ручной проверки IL_3 и US St Louis получили
  второй подтверждённый провал через 6 минут после успеха и скрылись. Причина: льгота
  «3 минуты после успеха» в `NodeHealth.RegisterFailure` стояла после `FailCount++` и
  фактически не откатывала провал — счётчик рос на каждой проверке. Теперь пока успех
  моложе `WorkingDeadAfterMinutes` (30 мин), первый провал ставит `FailCount = 1`
  (`IsUsable` такой сервер не выбирает, `IsCountable` показывает), повторные счётчик не
  растят; после 30 минут без успеха провалы копятся, 5 → `Dead`/отсев. Дополнительно:
  `NodeTester.ConfirmOnceAsync` проверяет Discord тем же зондом
  `discord.com/api/v9/gateway`, что и партия (страница `discord.com/` ложно не
  проходила); `ProbeClient.RunHiddenBatchAsync` и `ProbeScheduler` не запускают фоновую
  перепроверку скрытых при `_manualRun`/`IsRunning` — фон больше не занимает `:probe`
  между партиями ручной проверки. SelfTest `statuslogic` обновлён — «ИТОГ: всё в
  порядке»; Windows Release/Android Debug — 0 ошибок. Проверено на RMX5120 (1.4.87):
  ручная «Проверить» — «проверено 44 из 44, работают 44. Рабочих серверов в списке: 44»
  (сервер с подтверждённым провалом FailCount 1 остался в счётчике), `DS` на карточке
  во всех 12 замерах; фоновая партия 61 нового удалила 42 мёртвых непроверенных, счётчик
  44 не изменился. Артефакты 1.4.87: setup
  97 014 816 б (`0CDA11735F70AC30B6D19BEAF4D30F7113E66CE0A287805E18DA1C7BA22217BE`),
  ZIP 104 952 623 б (`EC0FD86B60002A0CDE8582339307303E043622222CB6E0A0C92C26A0AC0F61F4`),
  phone APK 45 479 655 б (`33AD5A33F33093EDE43FE56577A5AA94D3D50E6A0315D2B3C2105C78C8A9DF38`),
  TV 40 448 967 б (`7E516B42830B21AE4289529EA0641DB4FD2E85CB42942E72CE4F11080A61FDEE`).
  Установлено на RMX5120 (versionCode 10532) и ПК (1.4.87.0). Опубликованы pre-release
  `v1.4.87-beta`, `v1.4.87-android`, `v1.4.87-android-tv` (ассеты сверены: размеры
  совпадают). На GitHub: Android/ТВ 1.4.82, 1.4.83, 1.4.85, 1.4.86, 1.4.87 (5 версий);
  Windows 1.4.85, 1.4.86, 1.4.87 (3 версии). Удалены `v1.4.81-android`,
  `v1.4.81-android-tv`, `v1.4.83-beta`. Коммит `35c306e`, все три тега `v1.4.87-*` на
  нём. `versionCode` 10532.
- **1.4.86 (31.12.2026): исправлен обвал счётчика после «Проверить» (−10) и пропадание
  Discord у выбранного сервера.** Жалоба владельца «-10 серверов!!!!!»: на 1.4.85 ручная
  проверка 42 рабочих дала «проверено 42 из 42, работают 39. Рабочих серверов в списке:
  29 (−10)». Причина: льгота одного провала добавлена в `NodeAvailability`, но счётчики
  продолжали отбрасывать любой `FailCount > 0`. Исправлено: Android
  `NodeStore.HeaderSummary` и ПК `MainWindow.UpdateNodesSummary` учитывают
  `NodeHealth.GraceFailures` (скрытие со второго провала);
  `ProbeClient.Apply`/`ApplyLiveResults` не стирают уже подтверждённые флаги служб
  выбранного сервера, через который идёт трафик (`IsLiveTunnelNode`), а
  `TunnelService.RefreshSelectedServiceBadgesAsync` перепроверяет недостающие службы
  смешанным трафиком не чаще раза в минуту (было 10 минут) и не ставит паузу при полном
  наборе флагов; в лог `probe` пишется расхождение Discord от `:probe`. SelfTest
  `statuslogic` дополнен проверками льготы — «ИТОГ: всё в порядке». Проверено вживую на
  RMX5120 (1.4.86): ручная «Проверить» — «проверено 39 из 39, работают 39. В списке: 39»;
  следующая — «проверено 42 из 42, работают 38. В списке: 38 (−4)» (−4 — четыре сервера
  со вторым подтверждённым провалом); `DS` на карточке остаётся. Отсев на телефоне — 0
  (было 83; владелец убрал), на ПК в отсеве 216
  (авто-проверка проверила 37 просроченных и неработающие не удаляет — ручная
  «Перепроверить всё» удаляет). Артефакты 1.4.86: setup 97 010 584 б
  (`5B9E3963AC86F861064899440844D7E33B059D348CF6E7128E38AE59E85BF3F1`), ZIP 104 952 740 б
  (`90C3F72B8ECD218D51B9BFC57D18EFFCC777EE62C20165AC48F65B70152491FB`), phone APK
  45 479 655 б (`86B58B990EF535DB19F2C34DCE8DCB74C4FCD0AAB08E49DA7DB6AD8EDA9028C2`),
  TV 40 448 967 б (`EC0558C252B9C06CB4F284439349A8F5160AAF45509FCA1C7272377B39B3DB60`).
  Установлено на RMX5120 (versionCode 10531) и ПК (1.4.86.0). Опубликованы pre-release
  `v1.4.86-beta`, `v1.4.86-android`, `v1.4.86-android-tv` (ассеты сверены: размеры
  совпадают). На GitHub: Android/ТВ 1.4.81, 1.4.82, 1.4.83, 1.4.85, 1.4.86 (5 версий);
  Windows 1.4.83, 1.4.85, 1.4.86 (3 версии) — лимиты соблюдены, старые 1.4.78/1.4.80 и
  Windows 1.4.81/1.4.82-beta уже были удалены при 1.4.85. Коммит `0fd7286`, все три тега
  `v1.4.86-*` на нём. `versionCode` 10531.
- **1.4.85 (31.12.2026): один подтверждённый провал больше не убирает рабочий сервер
  из счётчиков.** Жалоба владельца «-3 снова / серверы исчезают через минуту».
  `NodeAvailability` не соблюдал `NodeHealth.GraceFailures=1`: при `FailCount=1`
  сервер выпадал из шапки и «Рабочих». Теперь `IsCountable`/`IsWorkingResult`
  допускают `FailCount <= GraceFailures` (1 провал), скрывают со второго;
  `IsUsable` (выбор подключения) остался строгим `FailCount <= 0`; `IsWorkingResult`
  с провалом требует свежести < 30 мин; `ProbeClient.Apply` считает такого сервера
  рабочим. `NodeTester.SelectProbes` и `ProxyManager` (1.4.84): фоновая перепроверка
  рабочего лёгкая — Cloudflare + отмеченные службы, без шести параллельных запросов
  на слабый сервер; новые и полные проверки — все службы. SelfTest обновлён (2
  проверки) и `statuslogic` проходит «ИТОГ: всё в порядке». 1.4.84 — промежуточная
  (не публиковалась). Артефакты 1.4.85: setup 97 004 536 б
  (`F220361A957821724DCAC09EE48C00D60E01B0CCED3DEA032C5F42ACBDE6CF8F`), ZIP
  104 952 659 б (`412ACCEF0CF294376DCC3E5D9FAE3A795477F8957FF39A1DFD8AFD76AF190A9C`),
  phone APK 45 475 559 б (`2994665CCF7ED4A50F525CD1006B8BD8160AE0CC56A351C41D823FCAA72C8064`),
  TV 40 448 967 б (`339887D197F3573D8B19F5E013624E1EDD3237333D33C7B29D2A1E4DDA735776`).
  Установлено на RMX5120 (versionCode 10530) и ПК (1.4.85.0). Опубликованы
  pre-release `v1.4.85-beta`, `v1.4.85-android`, `v1.4.85-android-tv`;
  удалены старые Android/ТВ 1.4.78 и Windows 1.4.81 (на GitHub: Android/ТВ
  1.4.80–1.4.83, 1.4.85; Windows 1.4.82, 1.4.83, 1.4.85). Мониторинг 1.4.85 на
  RMX5120 (5 замеров раз в 20 с): карточка `DS` присутствует во всех замерах
  («Подключено»), счётчик `38 → 39 → 39 → 36 → 38` (список 103) — колебания на
  ±3 остались (серверы со вторым провалом/старше 30 мин скрываются, новые
  добавляются); нужен разбор по файловому журналу приложения, если владелец
  считает эти колебания ошибкой. `versionCode` 10530.
- **1.4.83 (31.12.2026): свежие рабочие не перепроверяются каждую минуту; Discord
  подтверждается на устройстве; MTProto проверяется чаще (10 мин).** Причина
  «добавились и через минуту исчезли»: при очереди устаревших `allWorking` игнорировал
  `CheckedAtUtc` — свежие рабочие тестировались каждую минуту; флаг убран. Плюс льгота
  3 минуты после успеха в `NodeHealth.RegisterFailure`. Discord: проверка недостающих
  служб идёт смешанным трафиком + Clash API, зонд — `discord.com/api/v9/gateway`;
  проверено на RMX5120 (ShatakVPN 142961): `YT/TG/DS`, счётчик 36→33 (устаревшие
  отсеялись после полной перепроверки) и далее стабильно 33 в течение минуты.
  MTProto: `WorkingRecheckMinutes=10`, `WorkingBatch=30`, сбор 30/15 мин, проверка при
  погашенном экране (кроме энергосбережения). Артефакты 1.4.83: setup 97 001 672 б
  (`BED8B0C898E1B415DD4D8E16349117A039607E4238B3C96D92C78656259C4B5C`), ZIP
  104 952 699 б (`DB624ABBA4489F4770082F36A0AD858E3DFE1C505547F132284EB068CE775B35`),
  phone APK 45 475 559 б (`3CB37765A57B49C08A7BC78940F86F1A17A030545B836A7139F3560C110CBDC9`),
  TV 40 448 967 б (`B5889F6CC918BCFD2A3750B8D2C77D50CE7BF735988B0C8FBA730E5FA60DCEAF`).
  Установлено на ПК (1.4.83.0) и RMX5120 (versionCode 10528). Опубликованы
  pre-release `v1.4.83-beta`, `v1.4.83-android`, `v1.4.83-android-tv`;
  удалены старые Android/TV 1.4.77 и Windows 1.4.80. `versionCode` 10528.
- **1.4.82 (31.12.2026): кнопка «N рабочих серверов · Проверить» снова нажимается.**
  На RMX5120 обработчик `Touch` (масштаб) гасил `Click` — нажатие не запускало
  проверку и не меняло кнопку на оранжевую «Остановить». Обработчик убран; отклик
  даёт `PressableGradient`, поворот значка — в `Click`. Проверено вживую на 1.4.82:
  нажатие выполнило проверку, итог «проверено 38 из 38, работают 36»; карточка
  «СЕРВЕР ОТКРЫВАЕТ» на NL_6 показывает YT/TG/DS (Discord подтверждён). На сервере
  без discord.com значок DS не ставится — корректно.
  Артефакты 1.4.82: setup 97 010 448 б (`1DDCD1E6680E2487955B291D636B3731EA23E6AAA13D895268F253C84B7DB119`);
  ZIP 104 952 368 б (`47622C3CC2C830067B800EB0F57F822DA37EFEA808F8E07709741DCC2663EA05`);
  phone APK 45 475 559 б (`45FD5A13AB42D2A168ADCC3A499BA2BD67572BFC1EC0C501BCA845BAE7100833`);
  TV APK 40 448 967 б (`30D25ABEF47C43595E49B44BE955212E85AA90A8942C3BD593BF321BB1761491`).
  Установлено: ПК `%LOCALAPPDATA%\Programs\VieNLink` 1.4.82.0 (запущено `--minimized`);
  RMX5120 — `adb install -r` 1.4.82, versionCode 10527 (данные сохранены).
  Опубликованы pre-release `v1.4.82-beta`, `v1.4.82-android`,
  `v1.4.82-android-tv`; удалены старые Android/TV 1.4.76 и Windows 1.4.78
  (на GitHub: Android/ТВ 1.4.77, 1.4.78, 1.4.80–1.4.82; Windows 1.4.80–1.4.82).
  `versionCode` 10527.
- **1.4.81 (31.12.2026): Discord у работающего сервера снова отмечается.**
  Жалоба владельца после 1.4.80: «сервер открывает дискорд, но он не указан что
  открывает». Причина: `NodeTester.SelectProbes` для рабочего сервера пропускал
  службу с `false` навсегда (в `ProxyManager` ПК Discord проверялся только при
  полном переборе доменов), а уточнение в `TunnelService` шло через смешанный порт
  и могло не пройти при выборочной маршрутизации или записать флаг в устаревший
  экземпляр узла после слияния. Исправлено: Android `SelectProbes` всегда проверяет
  все службы (ТВ — Zona/YouTube); `TunnelService.RefreshSelectedServiceBadgesAsync`
  проверяет недостающие службы через Clash API выбранного исходящего (как
  health-check), перечитывает узел из `NodeStore.Selected`, сбрасывает кэш счётчиков
  и сохраняет; `ProxyManager` ПК всегда проверяет Discord в общей партии и обновляет
  `DiscordOk`/`DiscordDelayMs`; если сервер не ответил, повтор через минуту.
  Windows Release/Android Debug — 0 ошибок, `SelfTest statuslogic` — ок.
  - Артефакты 1.4.81: `VieNLink-1.4.81-setup.exe` 97 013 280 б (SHA-256
    `8AA7E42202B235B4CE36FD42B75D549A176C4786F94FF9AB782C9AFCC37836FA`);
    ZIP 104 952 335 б (`61D40C76ED1328713CDB5F70FBCF8260765BA158AC8F311218B8EAD2E9897CB2`);
    phone APK 45 475 559 б (`47B39679688F3C0EA4A9B049AAB49E1C5F4F47159432544B353858C5395B7722`);
    TV APK 40 448 967 б (`DE00418EE4E52DEB07485A8CEFAC10E841673A595EBB28B6528464BA24FEA4FE`).
  - Установлено: Windows 1.4.81.0 (`%LOCALAPPDATA%\Programs\VieNLink`, запущено с
    `--minimized`); телефон RMX5120 — `adb install -r` 1.4.81, versionCode 10526
    (данные сохранены). Опубликованы pre-release `v1.4.81-beta`,
    `v1.4.81-android`, `v1.4.81-android-tv`; удалены старые `v1.4.74/75` (Android/ТВ)
    и `v1.4.76/77-beta` (Windows). На GitHub остались 1.4.76–78, 1.4.80, 1.4.81 для
    Android/ТВ и 1.4.78, 1.4.80, 1.4.81 для Windows.
  - `versionCode` 10526.
- **1.4.80 (31.12.2026): исправлены конфликты ручной/фоновой проверок, потеря
  рабочих серверов, неполные значки служб; удобная шапка ПК.** Жалобы владельца:
  «35 рабочих то 32», «серверы исчезли и в отсеве нету», «конфликты», «сервер
  показывает только ютуб и телеграм, но работает и дискорд», «кнопка проверки не
  меняет цвет».
  - Android (`ProbeClient.cs`, `MainActivity.cs`): ручная проверка рабочих идёт
    через `RunUserAsync` (отменяет фоновую партию, ждёт `:probe`, повторяет при
    «Проверка уже идёт»), весь цикл держит `_manualRun` (`BeginManualRun`/
    `EndManualRun`), фон не вклинивается между партиями. Остановка —
    `StopCurrent`, без паузы всей автоматики; новый запуск ждёт завершения старого
    `StopProbeProcess` (`_stopTask`). `ApplyPendingResults` пропускает ручной прогон.
    Кнопка во время проверки оранжевая «Остановить» с вращением; повторное нажатие
    останавливает; чужой ручной поиск отменяется и ожидается. Кэш счётчиков
    сбрасывается сразу (`InvalidateCountsNow`), итог и счётчик не расходятся.
  - Android (`ProbeClient.cs`, `NodeStore.cs`, `HiddenProbeService.cs` ПК,
    `MainWindow.Rejected.cs` ПК): TCP-предпроверка больше не выбрасывает рабочие
    серверы из партии — они идут в ядро; упавший рабочий сервер при
    `FailCount >= RemoveAfterFailures` попадает в отсев (даже если флаги служб
    стёрты), а не в скрытый список.
  - Android (`TunnelService.cs`): после подтверждения туннеля недостающие службы
    выбранного сервера (YouTube/Telegram/Discord/Другие) проверяются реальным
    трафиком через mixed-порт и дописываются в узел; карточка «СЕРВЕР ОТКРЫВАЕТ»
    показывает Discord, если он реально работает (не чаще раза в 10 мин, только
    при `SiteRouteMode.All`).
  - ПК (`MainWindow.xaml`, `Themes/Styles.xaml`, `SourcesRefresh.cs`,
    `Loading.cs`): «N рабочих · Проверить» — кнопка (во время проверки оранжевая
    «Остановить»), счётчики сервисов — кнопки быстрого подключения, подпись «из N
    серверов» с обрезкой и подсказкой.
  - Проверки: `SelfTest statuslogic` — «ИТОГ: всё в порядке»; Windows (Release) и
    Android (Debug) — 0 ошибок.
  - Артефакты 1.4.80: `VieNLink-1.4.80-setup.exe` 97 008 328 б (SHA-256
    `3EE60901A34F6149C8EEE2D2C8AA9D96FCF73BAE3C4EC5DFB99DE612CC1EE192`);
    ZIP 104 952 296 б (`84BE4A5938873ED2A756C2C1C848EE20292B05B46AE05CA0BC57C8E051B6A440`);
    phone APK 45 475 559 б (`BB99BAEC5854364A3510C1B124202FC342A67880BEAC6F68907D0237A129DDAA`);
    TV APK 40 448 967 б (`08475C322F8AA0DB2EF6A4FEC82A8FB7340832059E5496CFD42CEE5969C64B40`).
  - Установлено на ПК (`%LOCALAPPDATA%\Programs\VieNLink`, 1.4.80.0, запущено с
    `--minimized`): в журнале — LAN нашёл RMX5120 (32 сервера, принято 2 новых
    непроверенных), автоподключение подтверждено (Hysteria2, 🇸🇪). Телефон RMX5120:
    `adb install -r` финального phone APK, versionCode 10525 (данные сохранены).
  - Релизы GitHub для 1.4.79 не публиковались (есть только теги) — при публикации
    1.4.80 удалить старые Android/TV ≤1.4.74, Windows 1.4.76-beta и теги 1.4.79.
  - `versionCode` 10525.
- **1.4.79 (31.12.2026): рабочие серверы проверяются в фоне каждые 10 минут; быстрое
  подключение к нужному сервису; подключённый сервер реально проверяется по сервису;
  щит «рабочих серверов» в шапке — ручная перепроверка.** Жалоба владельца: на Android
  долго подключается к «рабочим» серверам, а к которому подключился — не работает; нужны
  фоновая проверка рабочих каждые 10 минут, всегда живые серверы и быстрое подключение к
  нужному сервису после открытия. Причины: в покое/при VPN перепроверка рабочих шла раз
  в 15 минут, окно выбора 5/10 минут не покрывало 10-минутный такт; `PickVerifiedAsync`
  подключал устаревший кэш из стартового окна без проверки; подтверждение провала
  оставляло старый флажок неработающего сервиса; health-check Telegram/Discord проверял
  Cloudflare; фоновый поиск не добирал квоты при VPN и на погашенном экране. Что
  изменено:
  - Android (`ProbeProfile.cs`): `RecheckBatch` 60 → 120, `SelectionFreshMinutes = 15`,
    `WorkingRecheckAlarmMinutes = 10`, `RecheckInterval` / `RecheckIntervalIdle` /
    `TickIntervalIdle` = 10 минут.
  - Android (`ProbeScheduler.cs`): рабочие перепроверяются каждые 10 минут
    (`RunBatchAsync(RecheckBatch, workingOnly: true, allWorking: true)`, лёгкие адреса);
    `staleRecheck` работает и при выключенном экране; при `quotaMissing` поиск новых и
    добор сервисов идут в фоне (без 18 доменов) и при VPN; добор сервисов приоритетно
    для `TunnelService.PreferredService`; период такта считается от начала (длинная
    партия не сдвигает ритм), при остатке устаревших следующая партия через минуту;
    `Start()` больше не сдвигает 10-минутный такт частыми возвратами в приложение, а
    будит только просроченную проверку/устаревших.
  - Android (`Maintenance.cs`): отдельный будильник `com.vienlink.app.WORKING_RECHECK`
    (`RtcWakeup` + `SetAndAllowWhileIdle`, 10 минут, `MaintenanceReceiver` →
    `Maintenance.RunWorkingRecheckAsync`/`RecheckWorkingCoreAsync`, перепланирование
    цепочки в начале обработки, `Cancel` снимает оба будильника); закадровая ветка
    `RunAsync` использует тот же `RecheckWorkingCoreAsync` (партия 120 `allWorking`).
  - Android (`NodeStore.cs`, `ProbeClient.cs`, `ProbeModels.cs`, `ProbeService.cs`):
    `StartupGraceLimit` 10 минут; окно выбора/подключения 15 минут во всех местах
    (`Summary(requireFresh)`, `BestVerified`, `PickAutoNode`, `PickForService`,
    `PickVerifiedAsync`); `PickVerifiedAsync` сразу берёт только свежий ≤15 минут,
    старый кэш проверяет в :probe (до 8 кандидатов, `OnlyService`, `fullDomains:false`,
    9 с; при занятом :probe до 3 с ждёт свежий; только реально проверенный сейчас, без
    подстановки мёртвого); `RunAsync`/`RunBatchAsync` получили `onlyService` и
    `fullDomains`; автопоиск при автоподключении в `MainActivity` — партии по 40 без
    доменов; ручной `FindNodeForServiceAsync` принимает `automatic`.
  - Android (`NodeTester.cs`): `SelectProbes`/`OnlyService` (быстрая проверка одного
    сервиса), универсальный флаг обновляется только если Cloudflare реально проверялся,
    `ConfirmResult` возвращает задержки всех проверенных адресов; полное подтверждение
    обновляет все флаги служб по факту (ложные больше не остаются от прошлой проверки),
    `ApplyServiceResult` для одного сервиса; при целевом провале `FailCount` не растёт,
    `DelayMs` сбрасывается, если служб не осталось.
  - Android (`NetworkProbe.cs`, `TunnelService.cs`): `HasServiceTrafficAsync` — реальные
    байты именно выбранного сервиса (YouTube/Telegram/Discord/универсальный);
    health-check сначала проверяет задержку URL выбранного сервиса, затем реальный
    трафик; при сбое — тёплый переход на загруженный сервер (окно 15 минут, затем
    `RankCountable`), только потом пересборка конфига.
  - Android (`MainActivity.cs`): «рабочие серверы» в шапке — зелёная заполненная кнопка
    «N рабочих серверов · Проверить» со значком обновления, тенью, рамкой и анимацией
    нажатия (масштаб по Touch + поворот значка по Click); нажатие запускает
    `RecheckWorkingServersAsync`: проверяются ровно серверы, показанные в счётчике
    (`IsCountableForDisplay`), партиями по 200, с прежней TCP-предпроверкой в
    `ProbeClient.RunAsync` (важно: `precheck:false` пробовали и откатили — одна
    ручная проверка тогда помечала 54 недоступных по TCP сервера провалом и обваливала
    счётчик 84 → 30; недоступный по TCP рабочий сервер теперь, как и раньше, не
    засчитывается как провал). В прогрессе — «проверено N», без скачущего «из 117»;
    итог — «Проверка рабочих серверов завершена: проверено 35 из 35, работают 31.
    Рабочих серверов в списке: 31 (−4)»; повторное нажатие/«Остановить поиск» отменяет;
    `finally` ручных прогонов сбрасывает состояние только если это тот же `_findCts`;
    окно выбора 15 минут в добавлении/импорте/«Дальше».
  - Android. Понятные тексты (`ProbeModels.Describe`, `MainActivity`, `NodesActivity`,
    `TelegramActivity`): внутренняя стадия «Подтверждаю провал» нигде не выводится —
    «Уточняю результаты проверки…», «уточняю результаты…»; вместо «живых» — «работают»;
    в фоне вместо месива этапов — «Фоновая проверка серверов…» (ошибки — как есть);
    «живой сервер» при подключении заменён на «сервер проверен».
  - Core (`NodeFailover.cs`): `Rank(..., int? recheckMinutes = null)`.
  - ПК (`ProxyManager.cs`, `MainWindow.xaml`, `MainWindow.SourcesRefresh.cs`):
    `ConfirmProbeResult` — подтверждение обновляет все флаги служб по факту;
    `HeaderWorkingChip` в шапке кликабелен (`OnHeaderWorkingChipClick` →
    `RecheckWorkingServersAsync`: ручная проверка серверов, показанных в счётчике
    (`IsCountableForDisplay`), партиями с прогрессом и отменой).
  - Проверки: `SelfTest statuslogic`, `autoconnect` (добавлены проверки 15-минутного
    окна выбора), `parsers`, `checkconfigs` — «ИТОГ: всё в порядке»; Windows Release и
    Android Debug — 0 ошибок.
  Сборки: `VieNLink-1.4.79-setup.exe` (97 012 744 Б, SHA-256 `5F2C0C1E…`),
  `VieNLink-1.4.79-win-x64.zip` (104 951 937 Б, `D78DB126…`),
  `VieNLink-1.4.79-phone.apk` (45 471 463 Б, `24B90D7F…`, AOT, versionCode 10524),
  `VieNLink-1.4.79-tv-arm32.apk` (40 444 871 Б, `E978ABCD…`, `-NoAot -Abi armeabi-v7a`).
  Установлено: ПК — 1.4.79.0 в `%LOCALAPPDATA%\Programs\VieNLink` (`installerExit=0`,
  запущен с `--minimized`), автоподключение через ~2 с (Hysteria2 Швеция), LAN нашёл
  RMX5120 (25 серверов); телефон RMX5120 (adb по Wi-Fi `192.168.3.13:46051`) —
  `adb install -r` (versionCode 10524, данные сохранены). Проверено вживую (финальный
  APK `24B90D7F…`):
  - Телефон: при открытии «Автоподключение при открытии: YouTube», через ~4 с
    «Подключение подтверждено: 🇳🇱NL_6 · 3.5MB/s»; в финальной переустановке подключение
    подтверждено автоматически (TUN, 🏳️ ShatakVPN 142961), в шапке зелёная кнопка
    «35 рабочих серверов · Проверить»; в журнале «Фоновая проверка серверов запущена
    (такт 1 мин, в покое 10 мин, рабочие — каждые 10 мин)», «Перепроверка рабочих…:
    проверено 30, подтверждено 27» (до TCP-отсева 120 кандидатов; 30 ответили по TCP);
    в `dumpsys alarm` стоят `RTC_WAKEUP` `com.vienlink.app.WORKING_RECHECK` на 04:27:52 и
    `MAINTENANCE` на 05:17:52.
  - Телефон, ручная кнопка «Проверить»: после перенажа — «Проверка рабочих серверов
    завершена: проверено 35 из 35, работают 31. Рабочих серверов в списке: 31 (−4)»;
    в ходе — «Проверка рабочих серверов: проверено N, работают M» и «уточняю
    результаты…»; слов «живых»/«провал» в интерфейсе нет.
  Опубликованы pre-release `v1.4.79-beta`, `v1.4.79-android`, `v1.4.79-android-tv`.
  На GitHub оставлены версии 1.4.75–1.79 для Android/ТВ (5 версий) и 1.4.77–1.79 для
  Windows (3 версии); удалены `v1.4.74-android`, `v1.4.74-android-tv`, `v1.4.76-beta`.
  Следующий шаг: проверить на телефоне, что через 10 минут после запуска (в т.ч. в фоне)
  срабатывает будильник `WORKING_RECHECK` и в журнале появляется «Фоновая проверка
  рабочих: …», а при отсутствии свежих серверов автоподключение находит живой за 1–9 с.
- **1.4.78 (30.12.2026): рабочие серверы не пропадают разом — перепроверка устаревших в
  приоритете при VPN и нехватке квоты.** Жалоба владельца: на телефоне в шапке
  «24 рабочих серверов −56» вместо ~80 из стартового окна. Причина: `ProbeScheduler`
  отключал стартовую перепроверку при активном VPN (`startupRecheck` требовал
  `!vpnActive`), такт уходил на поиск новых или ждал `RecheckIntervalIdle` (15 мин), а
  стартовое окно показа кэша (3 мин) истекало — ранее рабочие с проверкой старше 30 минут,
  ещё не перепроверенные, разом выпадали из `IsCountableNow`. На ПК приоритет
  перепроверки был привязан к активному окну: после длинной партии окно истекало, а
  `ExtendStartupGrace` не включал его заново. Что изменено:
  - Android (`NodeStore.cs`): `HasStaleWorking()`, `StartupGraceLimit` 3 → 5 минут
    (партия 60 рабочих с подтверждением занимает 2–3 минуты), `BeginStartupGrace`/
    `EndStartupGraceIfNoStale` используют общий `HasStaleWorking`.
  - Android (`ProbeScheduler.cs`): `staleRecheck = interactive && HasStaleWorking()` без
    `!vpnActive`; пока есть устаревшие рабочие, такт перепроверяет их (`workingOnly`), а не
    ищет новые — даже при VPN и нехватке квоты; отложенный первый поиск не сдвигает
    таймер поиска; окно продлевается до и после партии, `EndStartupGraceIfNoStale` — после.
  - Android (`ProbeClient.cs`): в `workingOnly` входят и рабочие с `CheckedAtUtc == null`;
    выборка сортируется по самому старому `CheckedAtUtc`, устаревшие гарантированно
    попадают в партию 60 (раньше их могли вытеснить недавние рабочие).
  - Android (`Maintenance.cs`): после фоновой перепроверки окно продлевается, а когда
    устаревших не осталось — снимается.
  - Android (`NodeTester.cs`): `DelayMs` при успехе только через Telegram/Discord (без
    Cloudflare/YouTube) берёт задержку проверенной службы, как на ПК (раньше оставался
    `null`).
  - Android (`MainActivity.cs`): дельта изменения числа рабочих скрывается через 2 минуты
    без новых изменений (раньше «−56» могло висеть в шапке неограниченно долго).
  - ПК (`MainWindow.xaml.cs`, `MainWindow.IdleTest.cs`): `StartupGraceLimit` 3 → 5 минут;
    `ExtendStartupGrace` включает/продлевает окно только при наличии устаревших рабочих;
    `OnIdleTick` при устаревших отдаёт приоритет перепроверке (ждёт 45-секундный шаг, не
    уходя в поиск новых); `EnsureCountersFresh` не выходит по «достаточно свежих», пока
    есть устаревшие; после партии перепроверки окно продлевается или снимается, когда
    устаревших не осталось.
  - Проверки: `SelfTest statuslogic`, `autoconnect`, `parsers`, `checkconfigs` — «ИТОГ: всё
    в порядке»; `dotnet build` Windows (Release) и Android (Debug) — 0 ошибок.
  Сборки: `VieNLink-1.4.78-setup.exe` (97 006 040 Б, SHA-256 `1F6B1457…`),
  `VieNLink-1.4.78-win-x64.zip` (104 949 425 Б, `FC648490…`),
  `VieNLink-1.4.78-phone.apk` (45 455 079 Б, `4D741858…`, AOT, versionCode 10523),
  `VieNLink-1.4.78-tv-arm32.apk` (40 432 583 Б, `45E40AAE…`, `-NoAot -Abi armeabi-v7a`).
  Установлено: ПК — 1.4.78.0 в `%LOCALAPPDATA%\Programs\VieNLink` (`installerExit=0`,
  запущен с `--minimized`); телефон RMX5120 — `adb install -r` (versionCode 10523, данные
  сохранены). Проверено вживую:
  - Телефон: при запуске 82 рабочих сервера; при активном VPN фоновая перепроверка
    ранее рабочих запустилась сразу после открытия («Перепроверка рабочих (экран включён,
    VPN): 3, живых 0», затем 13, затем 2) — раньше при VPN она не запускалась; счётчик
    не падал.
  - ПК: при запуске 1.4.78 сразу стартовала перепроверка устаревших рабочих (скрытое
    ядро, TCP-отсев 56 из 56), при этом стартовое окно продолжало показывать рабочие
    серверы из кэша. Автоподключение при этом перебрало несколько серверов и отключилось
    (в момент проверки сеть/серверы не открывались) — к правкам 1.4.78 не относится.
  Опубликованы pre-release `v1.4.78-beta`, `v1.4.78-android`, `v1.4.78-android-tv`
  (ассеты проверены: размеры и SHA-256 совпадают с локальными сборками). Удалены старые
  релизы и теги `v1.4.73-android`, `v1.4.73-android-tv`, `v1.4.75-beta`: на GitHub
  остались версии 1.4.74–1.78 для Android/ТВ и 1.4.76–1.78 для Windows. Коммит кода и
  документации `f992178` в `main`, все три тега `v1.4.78-*` на нём.
- **1.4.77 (30.12.2026): автоподключение при открытии к лучшему серверу нужного сервиса
  и ускорение проверки.** Жалоба владельца: при запуске приложение очень долго проверяет
  серверы (~5 минут), не находит рабочих и не подключается; при открытии сразу нужны рабочие
  и подключение — к лучшему (самому быстрому и хорошо работающему по трафику) серверу именно
  для выбранного сервиса (не просто универсальному). Причины: гонка `RunIdleTestAsync`
  (повторный вызов видел `Summary.Total == 0`, писал «Квота ещё не набрана» и в `finally`
  сбрасывал чужой `_idleTesting`/`_idleCts`), избыточная перепроверка служб/доменов у ранее
  рабочих, отсутствие автоподключения при открытии и хранение сервиса только в памяти.
  Что изменено:
  - Core (`Models.cs`, `SettingsUpgrade.cs`): схема настроек 8; `AutoConnectOnStartup=true`,
    `AutoConnectService="universal"`, `AppSettings.NormalizeService`; миграция <8 включает
    автоподключение и нормализует сервис.
  - ПК (`MainWindow.IdleTest.cs`): guard `if (_idleTesting) return;` в начале
    `RunIdleTestAsync`, локальный `cts`, `_idleCts = cts`; в `finally` сброс
    `_idleTesting`/`_idleCts`/отметок и закрытие стартового окна только при
    `ReferenceEquals(_idleCts, cts)`, затем `cts.Dispose()`.
  - ПК (`ProxyManager.cs`): `TestWithApiAsync` для ранее рабочих не проверяет службы с
    ранее `false` и сохраняет флаги, `ProbeBlockedDomainsAsync` — не чаще раза в 30 мин
    (если домены уже есть); `ConfirmFailedWorkingAsync`/`ConfirmOnceAsync` — параллельная
    проверка адресов одной попытки, таймаут 4000 мс, 2 попытки с паузой 800 мс, limiter 16,
    в подтверждении добавлен Discord.
  - ПК (`MainWindow.xaml.cs`, `MainWindow.Connect.cs`, `MainWindow.Zapret.cs`):
    `ConnectForSavedServiceAsync` запускается после `_initialLoad`/LAN и до
    `AutoRefreshIfStaleAsync`: свежий лучший (`PickNodeForService`) → ранее рабочий из
    стартового окна (`PickCachedForService`) → `FindNodeForServiceAsync` (скрытая проверка
    до 40) → любой рабочий с доступом; выбор по `ServiceQualityStars` (задержка сервиса +
    скорость трафика) → пинг → домены → «мои». `ConnectAsync(..., automatic, probeUrls,
    service)` запоминает сервис (`RememberService`) при успехе, для `automatic`/сервиса
    добавляет запасных из `_workingRows` (свежие или стартовое окно, до 3); `--tunnel`
    вызывает `ConnectForSavedServiceAsync`; `DisconnectEverythingAsync` сбрасывает
    `_activeService`; `OnQuickServiceClick`/`WidgetConnectServiceAsync` используют
    `PickCachedForService` и `RememberService`. Автоподключение пропускается при
    `AutomationPaused`, `--widget`, обходах (`--zapret/--desync/--tun-bypass/--store-loopback`),
    `--tunnel` (его ветка ниже) и TUN без администратора.
  - Android (`AndroidSettings.cs`, `TunnelService.cs`, `NodeStore.cs`, `MainActivity.cs`):
    `LastService` в `android-settings.json` (нормализуется при чтении);
    `TunnelService.ActiveService` — свойство с backing field: при установке не-null
    сохраняет `LastService`, сброс в null сохранённый сервис не стирает;
    `SavedService`/`PreferredService`; `ActionAuto`, `RestoreAfterSystemRestart` и
    health-check (`BuildTunnelConfig(..., preferService: PreferredService)`), а также
    `SwitchToLoadedNodeAsync` и `preferYouTube` используют `PreferredService`;
    `NodeStore.ParseService`; `PickAutoNode` при `preferService` и отсутствии свежих
    берёт лучший ранее рабочий по `IsCountableNow` с `OpenedFor(wanted)` (по
    `ServiceQualityStars`/пингу/доменам). `PickVerifiedAsync` для сервиса сразу возвращает
    `PickForService` (свежий или ранее рабочий по правилу счётчиков) без `:probe` —
    живость подтверждает health-check через туннель. `MainActivity`: в `OnCreate`
    `_startupAutoConnectPending = savedInstanceState is null && nextNode != true`; в
    `OnResume` один раз вызывается `TryAutoConnectOnOpen` (пропуск при работающем
    VPN/ядре, `AutomationPaused`, `LastRunWasBypass`, `autoConnect`; при необходимости
    запрашивает разрешение VPN и продолжает в `OnActivityResult`); `StartForService` получил
    `automatic` (без тостов об ошибке и без блокировки на `RejectedCheckService`,
    `FindNodeForServiceAsync` для automatic — 2 партии/25 с). На ТВ работает так же.
  - Android (`NodeTester.cs`): `TestAsync` приведён к `TestBatchAsync` (gating `wasWorking`,
    лимиты 50/25 с, пересчёт доменов раз в 30 мин, подтверждение провалов рабочих после
    партии, откат через `HasDirectInternetAsync`/`ProbeCoreWorksAsync`/`MarkTried`);
    `ConfirmFailedWorkingAsync`/`ConfirmOnceAsync` — параллельные адреса, таймаут от
    4000 мс, limiter 16, heartbeat 15 с; удалена мёртвая ветка `massRollback`.
  - Проверки: `SelfTest autoconnect` (новый режим) — «ИТОГ: всё в порядке»;
    `statuslogic`, `parsers`, `checkconfigs` — «ИТОГ: всё в порядке»; `dotnet build`
    Windows (Release) и Android (Debug) — 0 ошибок.
  Сборки: `VieNLink-1.4.77-setup.exe` (97 008 768 Б, SHA-256 `E90390B1…`),
  `VieNLink-1.4.77-win-x64.zip` (104 949 385 Б, `2E68DAFE…`),
  `VieNLink-1.4.77-phone.apk` (45 455 079 Б, `81AF551B…`, AOT, versionCode 10522),
  `VieNLink-1.4.77-tv-arm32.apk` (40 432 583 Б, `A80D7066…`, `-NoAot -Abi armeabi-v7a`).
  Установлено: ПК — 1.4.77.0 в `%LOCALAPPDATA%\Programs\VieNLink` (`installerExit=0`,
  запущен с `--minimized`); телефон RMX5120 — `adb install -r` (versionCode 10522, данные
  сохранены). Проверено вживую:
  - ПК: через ~1 с после запуска «Ядро готово» → «Системный прокси включён» →
    «Подключено: 🇺🇸US_1989|3.7MB/s|A004-260618» (shadowsocks) — без ручного нажатия.
  - Телефон: после запуска «Автоподключение при открытии: универсальный», health-check
    переключил неответившие серверы (`none → avecenturio.com → none`) и подтвердил живой
    (`Подключение подтверждено: 🇺🇸 SS-US`).
  Опубликованы pre-release `v1.4.77-beta`, `v1.4.77-android`, `v1.4.77-android-tv`
  (ассеты проверены: размеры совпадают с локальными сборками). Удалены старые релизы и
  теги `v1.4.72-android`, `v1.4.72-android-tv`, `v1.4.74-beta`: на GitHub остались версии
  1.4.73–1.4.77 для Android/ТВ и 1.4.75–1.4.77 для Windows. Коммит кода и документации
  `cecac03` в `main`, все три тега `v1.4.77-*` на нём.
- **1.4.76 (30.12.2026): ранее рабочие не выпадают из счётчиков, пока их перепроверяют.**
  Жалоба владельца: «Так надо их проверять, а не удалять просто так» — на телефоне
  после 1.4.75 было 97 рабочих, потом 65 с дельтой «−32», хотя шла ручная проверка
  5 партиями и часть серверов просто ещё не успели перепроверить. Причина — жёсткий
  лимит стартового окна 180 с (`NodeStore.StartupGraceLimit` / `MainWindow.StartupGraceLimit`):
  партии не укладывались, и непроверенные stale-рабочие (>30 мин) выпадали из счётчиков.
  Исправление: `NodeStore.ExtendStartupGrace()` (Android) продлевает окно перед каждой
  партией перепроверки рабочих (планировщик, Maintenance, `EnsureFreshCountersAsync`,
  ручные проверки в `MainActivity`/`NodesActivity`); на ПК `ExtendStartupGrace()`
  вызывается в `RunIdleTestAsync(searchNew: false)`, `RunTestAsync`, `OnTestClick`,
  `OnTestAllClick`; окно снимается через `EndStartupGraceIfNoStale` / `EndStartupGrace`,
  когда stale-рабочих не осталось. `SelfTest statuslogic` — ок, Windows/Android Debug —
  0 ошибок, версия 1.4.76 (versionCode 10521). Релиз 1.4.76 опубликован (Windows, phone
  APK, TV APK), установлен на ПК и телефон.
- **1.4.75 (29.12.2026): стартовый показ рабочих из кэша — шапка не показывает 0 до перепроверки.**
  Жалобы владельца: «приложение показало 0 рабочих серверов, потом началась проверка и
  серверы прибавляются»; «было в последний раз 50+ рабочих серверов, куда делись»; «включил
  телефон». Причина — регресс 1.4.73: стартовое окно убрали из счётчиков
  (`NodeStore.IsCountableNow` его не использовал, `HeaderSummary` вызывал строгий
  `IsCountable`; на ПК стартового окна не было), а окно рабочего сервера сократили до
  30 минут: после простоя весь `nodes-working.json` старше 30 минут, и до конца фоновой
  перепроверки счётчики были 0.
  Что изменено:
  - Core (`NodeAvailability`): `IsWorkingResult` (рабочий без учёта возраста: статус
    Working, есть успех, `FailCount == 0`, «только мои»), `IsCountableForDisplay` —
    строгое `IsCountable` либо ранее рабочий кэш, пока активно стартовое окно;
    `IsCountable` переписан через `IsWorkingResult` (поведение то же). Провал, отсутствие
    успеха, «только мои» и конец окна — как обычно.
  - Android (`NodeStore`, `MainActivity`, `ProbeScheduler`, `ProbeClient`): окно
    включается при чтении рабочего кэша (`EnsureLoaded`, ранний снимок) и в
    `MainActivity.OnResume` (включение экрана/возврат), ограничено 3 минутами; снимается
    через `EndStartupGraceIfNoStale` (когда все старые рабочие перепроверены/провалились)
    или при «проверять нечего». `HeaderSummary`/`Summary`/`DetailedSummary`/
    `PickAnyForService` считают по `IsCountableNow`. `ProbeScheduler` при активном окне
    первым тактом перепроверяет рабочих (`workingOnly`), даже при нехватке квоты, а не
    ищет новые; `RequestSearchNow` не теряется; при занятом `:probe`/ошибке повтор
    следующим тактом. `NothingToCheckError` — константа. LAN и «Поделиться списком» —
    по-прежнему строгий `IsCountable`.
  - ПК (`MainWindow.*`): окно включается после чтения кэша и в `EnsureCountersFresh` на
    `Activated` (если есть устаревшие рабочие и включена автоматика); `HeaderWorkingCount`,
    `UpdateNodesSummary`, `UpdateSummary` («Рабочие (N)», пустое состояние), нижняя строка
    «Доступных серверов», трей и fallback выбора сервиса считают по `IsCountableForDisplay`;
    `OnIdleTick` при активном окне перепроверяет рабочих (`searchNew: false`); окно
    снимается, когда старых записей в рабочих не осталось (или через 3 минуты).
  - `SelfTest statuslogic`: проверки стартового окна; «ИТОГ: всё в порядке». `dotnet build`
    Windows и Android (Debug) — 0 ошибок.
  Сборки (подпись Windows `CN=VieN`, Android-ключ `bde48b2f…`):
  `VieNLink-1.4.75-setup.exe` (96 997 152 Б, SHA-256 `67573CC9…`),
  `VieNLink-1.4.75-win-x64.zip` (104 939 771 Б, `44EB586B…`),
  `VieNLink-1.4.75-phone.apk` (45 487 847 Б, `DC11358C…`, AOT, versionCode 10520),
  `VieNLink-1.4.75-tv-arm32.apk` (40 432 583 Б, `0B039DAC…`, `-NoAot -Abi armeabi-v7a`).
  Установлено: ПК — 1.4.75.0 в `H:\VieNLink` (`installerExit=0`, запущен); телефон
  RMX5120 — `adb install -r` (versionCode 10520, данные сохранены).
  Проверено вживую:
  - ПК: кэш искусственно состарен (`CheckedAtUtc`/`SavedAtUtc` в `nodes*.json` сдвинуты
    на 3 часа; 112 рабочих `Working` без провала — все старше 30 минут). После запуска
    1.4.75 в шапке сразу «112 рабочих из 336 серверов» (yt 75, tg 62, dc 84, univ 63),
    одновременно стартовала перепроверка: «TCP-отсев: проверено 47 из 134 не отвечают,
    дальше проверяются 87» → «Партия: проверено 87 из 87 · открыли адрес 60 (новых 0,
    старых подтверждено 60)», 27 рабочих ушли на подтверждение провала (часть
    подтвердилась после провала партии, часть получила `FailCount 1`). Нулей в шапке
    не было ни в один момент.
  - Телефон RMX5120: после `force-stop` и запуска 1.4.75 — «97 рабочих серверов»
    (YouTube 63, Discord 33, Универс. 82, Telegram 57), «TCP-отсев: осталось 42 из 60».
  - `SelfTest statuslogic` — «ИТОГ: всё в порядке»; `dotnet build` Windows и Android
    (Debug) — 0 ошибок.
  Опубликованы pre-release `v1.4.75-beta`, `v1.4.75-android`, `v1.4.75-android-tv`
  (ассеты проверены HEAD: HTTP 200, размеры совпадают). Удалены старые релизы и теги
  `v1.4.70-android`, `v1.4.70-android-tv`, `v1.4.72-beta`: на GitHub остались версии
  1.4.71–1.75 для Android/ТВ и 1.4.73–1.75 для Windows. Коммит кода и документации
  `676e2dd` в `main`, все три тега `v1.4.75-*` на нём.

- **1.4.74 (29.12.2026): отсев — видимая ручная перепроверка, неработающие удаляются.**
  Жалоба владельца: при «Проверить все серверы» в отсеве не видно, какие проверяются
  и какие уходят в рабочие; неработающие после ручной перепроверки должны удаляться
  из списка вообще.
  Что изменено:
  - ПК (`MainWindow.Rejected.cs`, `MainWindow.xaml`): на вкладке «Отсев — Перепроверка»
    добавлен `RejectedProgressText` — во время проверки «Проверяю отсев (i из N): имя —
    работает → в рабочие / не работает → удалён из отсева», по каждому серверу строка
    в `AppLog`/журнал; после — итог с именами вернувшихся и удалённых. Кнопки
    «Перепроверить выбранные»/«Перепроверить все» удаляют неработающие из отсева
    (`RejectedNodeStore.Remove`), открывшиеся возвращаются в рабочие; авто-перепроверка
    (раз в 6 часов) по-прежнему оставляет неработающие (`removeFailed: false`).
    При >200 записей — «первые 200 из N».
  - Android (`ProbeClient.RecheckRejectedAsync`, `RejectedCheckService`,
    `RejectedActivity`): ручная перепроверка партиями по 20 через :probe (вместо
    одиночных запусков); в статусе — «Проверяю из отсева (1–20 из 42): имена…», после
    партии — «Партия (1–20 из 42): в рабочие N (…) · удалено из отсева M (…)»; итог с
    именами в статусе и тосте, полный список — в `AppLog probe`. Неработающие удаляются
    из отсева (`RejectedNodeStore.Remove`); `RejectedRecheckOutcome`/`RejectedCheckResult`
    возвращают `Restored`/`Removed` и имена. Ошибка сети/ядра или отмена — не удаляем
    (сервер не проверен).
  - `SelfTest statuslogic` — «ИТОГ: всё в порядке»; `dotnet build` Windows (Release) и
    Android (Debug) — 0 ошибок.
  Сборки: `VieNLink-1.4.74-setup.exe` (97 003 848 Б, `E602C921…`),
  `VieNLink-1.4.74-win-x64.zip` (104 939 818 Б, `87C1BE19…`),
  `VieNLink-1.4.74-phone.apk` (45 487 847 Б, `F84880DE…`, AOT, versionCode 10519),
  `VieNLink-1.4.74-tv-arm32.apk` (40 432 583 Б, `B1426203…`, `-NoAot -Abi armeabi-v7a`).
  Установлено: ПК — 1.4.74.0 в `H:\VieNLink` (`installerExit=0`, запущен с окном через
  WMI, процесс 7272); телефон RMX5120 — `adb install -r` (versionCode 10519, данные
  сохранены). Проверено вживую:
  - ПК: в отсеве 149 (все Dead). Нажата «Перепроверить всё» → на вкладке шли строки
    «Проверяю отсев (56 из 149): NL — не работает → удалён из отсева»; итог «Проверено
    149 серверов: в рабочие 0 · удалено из отсева 149 (XX #1…, DE @Raydikalx…, и ещё 141)»,
    таблица и отсев пусты (`nodes-rejected.json` — 0). Полный список имён — в `AppLog`.
  - Телефон: отсев 50 → (первая одиночная сборка до force-stop успела удалить 8
    неработающих) → 42. После пересборки с партиями: «Проверяю из отсева (1–20 из 42):
    …», затем «Перепроверено 42 сервера: в рабочие 8 (🌐 ConfigsDuke VLESS-XX, … и ещё 2) ·
    удалено из отсева 34 (🇺🇸 Chicago…, … и ещё 28)», «Отсев пуст». 8 вернувшихся
    сразу вошли в рабочие (фоновая перепроверка подхватила 40 рабочих).
  Опубликованы pre-release `v1.4.74-beta`, `v1.4.74-android`, `v1.4.74-android-tv`
  (ассеты проверены HEAD: HTTP 200, размеры совпадают). Удалены старые релизы и теги
  `v1.4.69-android`, `v1.4.69-android-tv`, `v1.4.71-beta`: на GitHub остались версии
  1.4.70–1.74 для Android/ТВ и 1.4.72–1.74 для Windows. Коммит кода и документации
  `66efc44` в `main`, все три тега `v1.4.74-*` на нём.

- **1.4.73 (29.12.2026): «Рабочие серверы» — только действительно рабочие; окно 30 минут.**
  Жалоба владельца: на ПК 1.4.72 в шапке 131 «рабочих» из 152 серверов (по `IsCountable`
  было 78: 27 с провалом и 47 старше 60 минут), на телефоне RMX5120 — 107 «рабочих»
  (LAN-список без провала — 66, из них только 34 проверены за час). Причина: после 1.3.85
  щит/`HeaderSummary` считали все записи `Status == Working`, игнорируя `FailCount > 0`
  и возраст проверки, хотя `SelfTest`/`AGENTS.md` требуют `NodeAvailability.IsCountable`.
  Что изменено:
  - `NodeLimits.WorkingDeadAfterMinutes` 60 → 30 (требование владельца «проверка должна
    быть раз в 30 минут»); `IsCountable` требует наличие даты проверки (`CheckedAtUtc`).
  - ПК: `UpdateNodesSummary` (щит, значки сервисов, строка сводки), `UpdateSummary`
    (`Рабочие (N)`), `HeaderWorkingCount`, трей (`UpdateTrayNodes`) и LAN-раздача
    (`BuildLanSharedNodes`) — по `IsCountable`; в сводке «не проверялись за 30 мин».
  - Android: `NodeStore.HeaderSummary`/`DetailedSummary`/`PickAnyForService`,
    `LanSyncHost.GetSharedNodes`, `ShareWorkingServers` — по `IsCountable`;
    `IsCountableNow` = `IsCountable` (стартовое окно 2 мин больше не игнорирует возраст);
    `ProbeProfile.RecheckBatch` 40 → 60 (фон успевает перепроверять всех за 30 минут);
    в сводке экрана «Серверы» — «не проверялись за 30 мин».
  - `SelfTest exportseed` берёт только `IsCountable`: `seed.txt` — 82 сервера (было 136).
  - `SelfTest statuslogic`: новые проверки 29/31 минуты и отсутствия даты, тексты про
    30 минут — «ИТОГ: всё в порядке».
  Сборки (подпись Windows `CN=VieN`, Android-ключ `bde48b2f…`):
  `VieNLink-1.4.73-setup.exe` (97 000 744 Б, SHA-256 `A2892B5B…`),
  `VieNLink-1.4.73-win-x64.zip` (104 939 189 Б, `A3B4F978…`),
  `VieNLink-1.4.73-phone.apk` (45 483 751 Б, `61F68BA3…`, AOT, versionCode 10518),
  `VieNLink-1.4.73-tv-arm32.apk` (40 432 583 Б, `7DE8409A…`, `-NoAot -Abi armeabi-v7a`).
  Установлено: ПК — 1.4.73.0 в `H:\VieNLink` (`installerExit=0`, запущен `--minimized`
  через WMI, процесс 25300 жив); телефон RMX5120 — `adb install -r` (versionCode 10518,
  данные сохранены). Проверено: на ПК шапка — 82 «рабочих из 351 серверов» = `IsCountable`
  в `nodes-working.json` = LAN-раздача (82; yt 46, tg 62, univ 57, dc 45); на телефоне
  в шапке 43 «рабочих серверов» = LAN-раздача (43; yt 27, tg 26, univ 36, dc 9), значки
  совпадают; через минуту фоновая перепроверка подняла телефон до 47, затем ПК до 87 и
  телефон до 50 — по-прежнему только `IsCountable`. Серверы с провалом и старше 30 минут
  в шапке, «Рабочих» и LAN-раздаче больше не показываются.
  Опубликованы pre-release `v1.4.73-beta`, `v1.4.73-android`, `v1.4.73-android-tv`
  (ассеты проверены HEAD: HTTP 200, размеры совпадают). Удалены старые релизы и теги
  `v1.4.68-android`, `v1.4.68-android-tv`, `v1.4.70-beta`: на GitHub остались версии
  1.4.69–1.73 для Android/ТВ и 1.4.71–1.73 для Windows. Коммит кода и документации
  `9ac07bf` в `main`, все три тега `v1.4.73-*` на нём.
  Примечания: в `%LOCALAPPDATA%\VieNLink\core` оставался `sing-box.exe.tmp` от старого
  запуска — из-за него автообновление ядра на старте писало `UnauthorizedAccessException`
  (MoveFile); временный файл удалён, ошибка ушла. ПК-процесс после установки запускается
  через WMI (`Win32_Process.Create`), т.к. `Start-Process` из агентской сессии завершается
  вместе с её job-объектом.

- **1.4.72 (27.12.2026): TUN-обход — задержка ~4 с при переключении видео YouTube
  не устранена; улучшения QUIC-релея и LAN `RequestReply`; выпущены сборки.**
  Жалоба владельца (RMX5120, TUN-обход без сервера): каждое переключение видео
  замирает примерно на 5 с. По logcat: `MedialibPlayer.loadOnesieVideo` начинается
  сразу, `YT.onesie` через ~4,0 с падает с `net.read`/`net.connect` и
  `cerrcode.-356` (`ERR_QUIC_PROTOCOL_ERROR`), затем `MedialibPlayer.loadVideo` /
  `onPlaying` (ещё ~0,3–0,5 с). В режиме прокси-сервера переключение быстрое
  (0,3–0,4 с, QUIC отклоняется, TCP идёт через сервер); проблема только в TUN-обходе.
  Что проверено на RMX5120:
  - TTL фейкового QUIC Initial реально применяется: `64 → 8 → 64`
    (`TrySetTtl` + диагностика `ReadTtl`), TTL 8 оставлен.
  - Все 35 TCP-стратегий автоподбора (`Первая рабочая`) проверены вручную — ни одна
    не открывает поток `googlevideo` (`0/1 — нет ответа` / `SNI проходит, потока нет`);
    прямой TCP к `rr*.googlevideo.com` возвращает 0 байт. На ПК `videohost` — то же.
  - GGC `rr1/rr2/rr3---sn-hxb54vo-238s.googlevideo.com` резолвится в
    `178.176.143.236–239`; новая QUIC-сессия получает ответ 40 Б, затем 1250 Б, но
    Onesie всё равно падает через ~4 с. Существующая видео-сессия
    (`178.176.143.239:443`) живёт сотнями пакетов.
  - Временные эксперименты **откатаны**: TTL 6 (ломал TUN-обход/QUIC), TTL 9
    (без изменений), reject `network=udp, port=443` для `178.176.143.0/24` (убирал
    4 с, но видео зависало на буферизации — QUIC к GGC нужен), безусловный отброс
    коротких (<200 Б) серверных Initial (ломал настоящих клиентов), фильтр коротких
    Initial по `SentFake` (не помог). **Не включать это снова без нового способа
    поднять видео.**
  Что оставлено в 1.4.72:
  - `TlsFragmentForwarder`: кэш DNS UDP-релея (5 мин, до 512 записей), потокобезопасный
    снимок `UdpClientAddress` (Volatile), переиспользуемый буфер ответа, `QuicDownlinkSeen`
    из пула потоков (с CAS-защёлкой 10 с), таймаут частичного TLS-заголовка 250 мс
    после первых байт (`ReadFirstChunkAsync`), быстрый отказ обречённому TCP-потоку
    видео-CDN (`FailFastSilentVideoTcpAsync`, 700 мс тишины при QUIC за последние
    60 с), фильтр серверного пакета с пустым DCID при непустом SCID клиента
    (`IsZeroDcidQuicPacket`, счётчик `FakeQuicReplies`; для Cronet с пустым SCID не
    применяется), диагностика TTL/первого пакета/ответов/закрытия ассоциации.
  - `ForwarderHost`: `FakeQuicReplies`, общая защёлка `TryTakePresetSlot` (без гонки
    при подтверждении профиля); `BypassActivity` показывает отброшенные ответы.
  - `LanPeerService`: `LanPacket.RequestReply` — `RequestFullRefresh` шлёт hello с
    `true`, соседи отвечают unicast-hello один раз (`RequestReply=false`), даже если
    уже знают отправителя. Исправляет ситуацию «после перезапуска LAN (ТВ) список
    соседей пуст, ПК/телефоны знают ТВ и молчат, ручная кнопка ничего не находит».
  - SelfTest: `forwarderudp` — отброс ответа на поддельный Initial (клиентский SCID
    непустой), быстрый отказ TCP-видео (~0,25 с), прежние проверки; `videohost` —
    таймаут curl 12 → 4 с. `parsers`, `statuslogic`, `ranking`, `blacklist`,
    `providerpresets`, `forwarderudp` — «ИТОГ: всё в порядке».
  Сборки (все подписаны; Android-ключ `bde48b2f…`): `VieNLink-1.4.72-setup.exe`
  (97 006 808 Б, SHA-256 `51452168…`), `VieNLink-1.4.72-win-x64.zip` (104 941 674 Б,
  `5CF0A1E7…`), `VieNLink-1.4.72-phone.apk` (45 450 983 Б, `5C62FB40…`, AOT,
  versionCode 10517), `VieNLink-1.4.72-tv-arm32.apk` (40 432 583 Б, `57F5A362…`,
  `-NoAot -Abi armeabi-v7a`). Установлено: ПК — 1.4.72.0 в
  `%LOCALAPPDATA%\Programs\VieNLink` (`installerExit=0`, запущен `--minimized`,
  процесс жив, LAN получил 65 серверов от RMX5120); телефон RMX5120 — `adb install
  -r` (versionCode 10517, данные сохранены), TUN-обход включён (OOB, страница/превью/
  видео — Oob), открылась страница обхода, YouTube видео играет (`PlaybackState
  PLAYING`). Телевизор на момент выпуска офлайн (`adb` его не видит) — 1.4.72 TV
  опубликована, установится/обновится при появлении в сети. Опубликованы
  pre-release `v1.4.72-beta`, `v1.4.72-android`, `v1.4.72-android-tv` (ассеты
  проверены HEAD: HTTP 200, размеры совпадают). Удалены старые релизы и теги
  `v1.4.67-android`, `v1.4.67-android-tv`, `v1.4.69-beta`: на GitHub остались
  версии 1.4.68–1.72 для Android/ТВ и 1.4.70–1.72 для Windows. Коммит кода и
  документации `bafa587` в `main`, все три тега `v1.4.72-*` на нём.
  **Следующий шаг по задержке:** искать способ заставить Onesie/YouTube не ждать
  новый QUIC к GGC: например, переиспользовать существующую QUIC-ассоциацию (Cronet
  connection migration / 0-RTT), либо договориться с провайдерской блокировкой TCP
  к `googlevideo`; при этом не ломать воспроизведение. Пользователь предупреждён, что
  в 1.4.72 задержка осталась; в прокси-режиме её нет. Телевизор MiTV-MOOQ1
  (192.168.3.16:5555) на момент выпуска офлайн; на нём была 1.4.71 TV и 50/50
  серверов, полученных с ПК по LAN (автообновление подхватит 1.4.72, когда включится).

- **1.4.71 (26.12.2026): Android — «Не удалось запустить ядро» из-за дубля внутреннего
  тега outbound.** Жалоба владельца (телефон RMX5120, 1.4.70). По logcat телефона
  (00:56:59): `TunnelService.StartCore` → `Libbox.CheckConfig` →
  `decode config: duplicate outbound/endpoint tag: n0ADB0CAA33`. Перед этим
  `NodeStore.BuildTunnelConfig`: `Проверка конфига ядром: decode config: duplicate
  outbound/endpoint tag: n0ADB0CAA33`, `Проверок конфига: 13, осталось серверов 67
  из 67` — `FilterIncompatible` принимал половины по отдельности, а после объединения
  дубль возвращался; итоговый конфиг после фильтра не проверялся. Причина: внутренний
  `"tag"` в `OutboundJson` мог разойтись с `ProxyNode.Tag` (старые записи
  отсева/скрытого списка и кэша после восстановления): два разных сервера с разными
  `Tag` имели одинаковый тег внутри JSON, а `SingBoxConfigBuilder` дедуплицировал
  только по `node.Tag`. Исправления:
  - Core `SingBoxConfigBuilder.Build`: `outbound["tag"]` принудительно равен
    `node.Tag` (пустые, зарезервированные `proxy`/`direct` и дубли пропускаются);
    selector/default/Clash API/LoadedTags используют один фактический тег. Если теги
    совпадали — JSON не меняется; при исправлении пишется строка в журнал
    «Конфиг: тег outbound'а выровнен…».
  - Core `LinkParser.TryNormalizeOutbound(..., string? tag = null)` выравнивает тег;
    применяется в `RejectedNode.FromCached` и `NodeSourceService.LoadCache` для
    готового `OutboundJson` (лечит существующий кэш, отсев и скрытый список).
  - Android `NodeStore.BuildTunnelConfig`: итоговый конфиг после `FilterIncompatible`
    проверяется `CoreAcceptsConfig(out error)` и недействительный не возвращается.
  - `NodeStore.FilterIncompatible` теперь `internal` и используется в `NodeTester` и
    `ProbeService`: пакетное ядро `:probe` проверяет конфиг через `Libbox.CheckConfig`
    и отбрасывает несовместимые серверы, не валя партию. `RejectedBootCheckService`
    проверяет конфиг каждого сервера из отсева до запуска (несовместимый помечается
    причиной и пропускается), `RejectedActivity.Connect` проверяет конфиг и показывает
    ошибку.
  - Android `TunnelService`: запуск/остановка/сбои тестового туннеля отсева
    (`_testTunnel`) не выставляют и не очищают пользовательский `LastError` —
    фоновый тест больше не показывает «Не удалось запустить ядро» на главном экране.
  - SelfTest: новые тесты в `parsers` (расхождение тегов: выравнивание, дублей нет,
    selector совпадает) и `checkconfigs` (тот же случай проходит настоящий
    `sing-box check`). Все режимы `parsers`, `statuslogic`, `ranking`, `blacklist`,
    `providerpresets`, `checkconfigs`, `forwarderudp` — «ИТОГ: всё в порядке».
    Android Debug, release phone/TV, Windows — 0 ошибок.
  - Сборки: `VieNLink-1.4.71-setup.exe` (97 004 200 Б, SHA-256 `D68DFD33…`),
    `VieNLink-1.4.71-win-x64.zip` (104 938 152 Б, `85A53A9A…`),
    `VieNLink-1.4.71-phone.apk` (45 442 791 Б, `D71BB459…`, versionCode 10516),
    `VieNLink-1.4.71-tv-arm32.apk` (40 428 487 Б, `3B8348F5…`).
  - Установлено: ПК — 1.4.71.0 в `%LOCALAPPDATA%\Programs\VieNLink`
    (`installerExit=0`, запущен `--minimized`, процесс жив); телефон RMX5120 —
    `adb install -r` `VieNLink-1.4.71-phone.apk` (versionCode 10516, данные
    сохранены). Проверено на телефоне: кнопка «Универс.» подняла туннель
    (`TUN поднят`, `Ядро запущено, состояние: Running`), через ~2 с
    `Подключение подтверждено: BIN ✓ verified 25.12 17:17 UTC · VLESS 5`; ошибок
    «Не удалось запустить ядро» и `duplicate outbound/endpoint tag` нет. Телевизор
    оставлен на 1.4.62 (ТВ-сборка 1.4.71 собрана и опубликована).
  - Опубликованы pre-release `v1.4.71-beta` (setup.exe, win-x64.zip,
    SHA256SUMS.txt), `v1.4.71-android` (APK + .apk.sha256), `v1.4.71-android-tv`
    (APK + .apk.sha256); удалены старые `v1.4.68-beta`, `v1.4.66-android`,
    `v1.4.66-android-tv` (Windows остались 1.4.69–1.4.71, Android/ТВ — 1.4.67–1.4.71).
    Коммит кода `d450ba6` в `main`, три тега `v1.4.71-*` на нём; документация
    обновлена следующим коммитом. На GitHub старых `v1.4.67-beta` (Windows) уже не
    было — Windows-релизов 3 (1.4.69–1.4.71).

- **1.4.70 (25.12.2026): убраны проверки подписи обновлений (требование владельца).**
  Жалоба владельца на ошибку «подпись не прошла проверку: файл подписан другим
  сертификатом (BCA07B1E…)» при обновлении старой локальной 1.3.61 до 1.4.69.
  Решение: проверки подписи после загрузки удалены из обновления ПК
  (`SignedFileVerifier`, `AppUpdateService.IsTrustedSignedFile`,
  `MainWindow.AppUpdate.cs`), Android (`ApkSignatureVerifier`, `UpdateCenter.cs`),
  браузера (`VpnInstaller.cs`); SelfTest-режим `updatesig` удалён. SHA-256 APK
  обязателен и остался. Сами сборки подписываются: Windows — `BCA07B1E…`
  (локальный `build/signing.thumbprint` — `BCA07B1E…`, файл в `.gitignore`),
  APK — прежним ключом Android (`bde48b2f…`).
  Также в `installer.iss`: `zapret\WinDivert64.sys` исключён из `ignoreversion`
  и ставится отдельной записью с `restartreplace` — иначе загруженный драйвер
  WinDivert блокирует перезапись и установка откатывается (проверено на 1.3.61).
  Версия 1.4.70, `versionCode 10515`; CHANGELOG и решение в plan-2026 обновлены.
  Тесты: `parsers`, `statuslogic`, `ranking`, `blacklist`, `providerpresets`,
  `checkconfigs`, `forwarderudp` — «всё в порядке»; сборки Windows (Debug и release),
  phone APK, TV APK — 0 ошибок. Установка на ПК: `VieNLink-1.4.70-setup.exe` тихо
  установлен (`installerExit=0`, `Need to restart Windows? No`), все файлы совпали
  по SHA-256 с релизной папкой, приложение запущено (`--minimized`), системный прокси
  выключен. На этой машине `H:\VieNLink` нет — установлено в
  `%LOCALAPPDATA%\Programs\VieNLink` (там же была 1.4.69). На телефон/ТВ не
  установлено: `adb devices` пуст, известные Wi-Fi-порты 192.168.3.13:46531 и
  192.168.3.15:5555 не ответили.
  Сборки: `VieNLink-1.4.70-setup.exe` (97 041 768 Б, SHA-256 `124DEE80…`),
  `VieNLink-1.4.70-win-x64.zip` (104 963 573 Б, `019824DA…`),
  `VieNLink-1.4.70-phone.apk` (45 442 791 Б, `3D9D66F9…`),
  `VieNLink-1.4.70-tv-arm32.apk` (40 428 487 Б, `1A035C90…`).
  Опубликованы pre-release `v1.4.70-beta` (setup.exe, ZIP, SHA256SUMS.txt),
  `v1.4.70-android` (APK + .apk.sha256), `v1.4.70-android-tv` (APK + .apk.sha256);
  удалены старые `v1.4.67-beta`, `v1.4.65-android`, `v1.4.65-android-tv`
  (остались Windows 1.4.68–1.4.70, Android/ТВ 1.4.66–1.4.70). Коммит кода `f5115bd`
  в `main`, три тега `v1.4.70-*` на нём; документация обновлена следующим коммитом.

- **1.4.69 (25.12.2026): Android — «сервер не подключён»: битый ключ из старого кэша
  валил запуск всего ядра.** Жалобы владельца (телефон RMX5120, 1.4.68): «vienlink на
  андройде не работает», «не подключается», «сервер не подключён». По logcat
  (`VieNLinkLog`): `Libbox.CheckConfig` → `initialize outbound[28]: decode key: illegal
  base64 data at input byte 43`, затем `Ошибка запуска ядра`, «Туннель остановлен»
  (при этом приложение писало «VPN не поднят: другой VPN занимает подключение» — это
  ложный вывод из общей ветки ошибки, TUN просто не создавался). Причина: `LoadCache`
  при `SchemaVersion >= 3` брал готовый `OutboundJson` без переразбора, поэтому
  исправления парсера 1.4.68 (SS 2022 → канонический base64, Reality `public_key`
  без `=`) не действовали на старые записи `nodes.json`/`nodes-working.json`; один
  битый рабочий сервер валил весь конфиг. Исправления:
  - Core `LinkParser`: `TryNormalizeOutbound` / `TryNormalizeOutboundObject` —
    проверка/нормализация готового outbound (SS 2022: 16/32 байта, multi-user
    `ключ:ключ`, URL-safe/без padding → канонический base64; Reality: `public_key`
    43 символа base64url, `short_id` hex чётной длины ≤16; uTLS fingerprint →
    известный или `chrome`). Если менять нечего — исходная строка не меняется
    (Id/кэш стабильны). Мусорный ключ → `false`.
  - Core `SubscriptionParser.FromJsonOutbound`: нормализация JSON-подписок до
    вычисления `Identity` (раньше JSON-подписка с битым ключом шла в конфиг как есть).
  - Core `SchemaVersions.NodeCache` = 4; `NodeSourceService.LoadCache`: кэш старой
    схемы переразбирается из `RawLink`; готовый `OutboundJson` любой схемы проходит
    `TryNormalizeOutbound`, при отказе — переразбор из ссылки, при неудаче запись
    отбрасывается (`dropped`). Касается ПК, Android и ТВ.
  - Core `RejectedNode.FromCached` (отсев и скрытый список): `OutboundJson` из файла
    берётся только если валиден, иначе остаётся заново разобранный из `RawLink`.
  - Core `SingBoxConfigBuilder.Build`: outbound'ы отбираются через
    `TryNormalizeOutbound` + разбор JSON до построения selector; битые не попадают ни
    в `outbounds`, ни в `selector`. Это же закрывает пробное ядро и партии проверки.
  - Android `NodeStore.BuildTunnelConfig`: фильтр невалидных outbound'ов до лимита;
    проверка собранного конфига `Libbox.CheckConfig`; при отказе `FilterIncompatible`
    делит список пополам (до 80 проверок) и оставляет принятые серверы — копия
    `ProxyManager.FilterBrokenNodesAsync` для Android (телефон и ТВ).
  - SelfTest `parsers`: тесты нормализации/отбрасывания SS 2022 и Reality в готовом
    `OutboundJson`, сборки конфига с битым сервером, переразбора старого кэша схемы 3.
    `parsers`, `statuslogic`, `checkconfigs` — «всё в порядке»; сборка Android Debug и
    Windows — 0 ошибок.
  - Грабли сборки (25.12.2026): `publish-installer.ps1` и `publish-android.ps1` нельзя
    запускать параллельно — оба в конце вызывают `clean.ps1` и чистят общие
    `VieNLink\bin`, `VieNLink\obj`, `VieNLink.Core\bin`. Windows-публикация собрала
    single-file exe без `VieNLink.Core.dll`, и установленная 1.4.69 падала с
    `FileNotFoundException: VieNLink.Core, Version=1.4.69.0`; пересобрано
    последовательно, релизы собирать строго по одному. Добавлено в `AGENTS.md`
    («Грабли»).
  - Проверка на телефоне RMX5120 (1.4.69): после `adb install -r` приложение само
    подняло туннель — `шаг 2: конфиг проверен`, `TUN поднят`, `Ядро запущено,
    состояние: Running`, ошибок `decode key` нет; фоновая автопроверка отсева идёт.
  - Собрано (последовательно): `VieNLink-1.4.69-setup.exe` (96 002 200 Б, SHA-256
    `5F2D15E2…`), `VieNLink-1.4.69-win-x64.zip` (103 592 536 Б, `AFCE8C87…`),
    `VieNLink-1.4.69-phone.apk` (45 541 095 Б, `9EA65A0D…`, versionCode 10514),
    `VieNLink-1.4.69-tv-arm32.apk` (40 461 255 Б, `2E0B504E…`). Портативный exe
    проверен запуском, затем установлен на ПК (1.4.69, `H:\VieNLink`, `/VERYSILENT`,
    запуск `--minimized`) — процесс жив, лог пишется. Телефон RMX5120 — 1.4.69 через
    `adb install -r`, туннель поднялся. Опубликованы pre-release `v1.4.69-beta`
    (setup.exe, win-x64.zip, SHA256SUMS.txt), `v1.4.69-android` (apk, .sha256),
    `v1.4.69-android-tv` (apk, .sha256); удалены `v1.4.66-beta`,
    `v1.4.64-android`, `v1.4.64-android-tv` (Windows — 3: 1.4.69/68/67;
    Android/ТВ — 5: 1.4.69/68/67/66/65). Коммит кода `db1e730` в `main`.

- **1.4.68 (25.12.2026): звёзды — качество сервера; фоновая перепроверка рабочих;
  скрытый список непрошедших первую проверку.** Жалобы владельца (телефон RMX5120,
  1.4.67): (1) выбран Telegram, подключился запасной сервер Discord/«Другие» (Telegram
  через него работает), а у сервера «0 из 5» звёзд; (2) «почему в фоне не проверяются
  рабочие серверы»; (3) «вижу 92 сервера, но пишет они не проверенные»; (4) «те серверы,
  которые при первой проверке статус не рабочие, в список рабочих не надо вносить,
  отдельно пусть проверяются скрыто». Диагностика по logcat (`VieNLinkLog`): ночью
  23:36–07:35 `Maintenance` на каждом будильнике писал «Экран погашен — фоновое
  обслуживание ограничено», `ProbeScheduler.Tick` выходил при `!interactive`; утром
  «Подтверждаю провал 49 рабочих серверов» (последний успех 14 ч назад) — кэш за ночь
  устарел. В UI: «Казахстан #4 · 574 мс · 0,7 Мбит/с · ☆☆☆☆☆», сервер открывает DS+Другие.
  Правки:
  - Core `NodeRanking`: `QualityStars` при `DelayMs is null` берёт лучшую из задержек
    проверенных сервисов; `ServiceQualityStars` при отсутствии данных по сервису
    возвращает `QualityStars(node)` (не 0). Android `MainActivity.RefreshHeader` и
    карточка Windows (`RateConnection(node)` + `QualityNote(node, null)`) показывают
    общую оценку качества/скорости сервера; сервисная оценка осталась для выбора.
  - Android фон: `ProbeScheduler.Tick` при погашенном экране и активном VPN делает
    лёгкую перепроверку рабочих (`workingOnly`, партия 40) раз в 15 минут
    (`ProbeProfile.RecheckIntervalIdle` 60 → 15); тяжёлый поиск новых, тестовый VPN
    отсева и добор квот при `!interactive` не запускаются; запрос `RequestSearchNow`
    при погашенном экране не забирается. `Maintenance.RunAsync` при `!interactive`
    делает одну перепроверку рабочих (кроме энергосбережения), затем выходит.
    `ProbeScheduler.Start` при возврате в приложение сбрасывает `_lastRecheckUtc`
    и `_lastHiddenCheckUtc`.
  - Android «Сменить сервер»: `NodeFailover.RankCountable` (фильтр `IsCountable`,
    порядок как у `Rank`), `SwitchToNextNodeAsync` использует его, если свежих
    (`IsUsable`) нет; иначе при 92 в счётчиках был тост «Нет проверенных серверов».
  - Android конфиг туннеля: `NodeStore.BuildTunnelConfig` берёт только `Working` с
    `FailCount <= 0` (+ выбранный), непроверенные в конфиг/селектор не попадают
    (в логах подтверждено: один битый VLESS/ключ валил всё ядро `decode key: illegal
    base64 data at input byte 43`).
  - Core `HiddenNodeStore` (`nodes-hidden.json`, `AppPaths.HiddenNodesPath`, TTL 24 ч,
    лимит 500, партия 10): `NodeStore.DropDeadNodes` кладёт туда Dead-серверы без
    успеха (`negativeCache: true`, не TCP-отсев); `ProbeClient.RunHiddenBatchAsync` +
    `ApplyHidden` (успех → `NodeStore.RestoreHidden` + `NodeNegativeCache.Forget`;
    провал → остаётся до срока); `ProbeScheduler` запускает раз в 15 минут.
  - Core `LinkParser`: ключ Shadowsocks 2022 проверяется при разборе (16/32 байта,
    multi-user `сервер:пользователь`, обычный и URL-safe base64 → канонический);
    мусорный ключ больше не валит ядро `decode key: illegal base64 data at input byte 22`
    (по логам телефон 1.4.68: партия 101 сервера падала целиком). :probe переразбирает
    RawLink новым парсером, поэтому битые SS 2022 в партии больше не появляются.
  - SelfTest: новые проверки звёзд (запасной сервер без Telegram, сервисная задержка),
    `RankCountable`, `HiddenNodeStore`, ключи SS 2022; `parsers` и `statuslogic` —
    «ИТОГ: всё в порядке»; сборки Windows/Android — 0 ошибок.
  - Собрано: `VieNLink-1.4.68-setup.exe` (96 009 768 Б, SHA-256 `CFAF1B5C…`),
    `VieNLink-1.4.68-win-x64.zip` (103 593 624 Б, `A2CF853C…`),
    `VieNLink-1.4.68-phone.apk` (45 541 095 Б, `D42216FC…`),
    `VieNLink-1.4.68-tv-arm32.apk` (40 461 255 Б, `82E0A17F…`); установлено:
    ПК — 1.4.68 (`H:\VieNLink`, `/VERYSILENT`, запущен `--minimized`), телефон
    RMX5120 — 1.4.68 (versionCode 10513) через `adb install -r`. Опубликованы
    pre-release `v1.4.68-beta` (setup.exe, win-x64.zip, SHA256SUMS.txt),
    `v1.4.68-android` (apk, .sha256), `v1.4.68-android-tv` (apk, .sha256);
    удалены `v1.4.63-android`, `v1.4.63-android-tv`, `v1.4.65-beta` (Windows — 3:
    1.4.68/67/66; Android/ТВ — 5: 1.4.68/67/66/65/64). На телефоне после установки
    проверено: звёзды ★☆☆☆☆ вместо 0; :probe-партии 108/33/10 серверов запускаются
    без `decode key`; «Перепроверка рабочих (экран включён): 33, живых 18»;
    «Скрытая перепроверка: проверено 10, вернулось в рабочие 0». Фон при погашенном
    экране (экран выключен в 09:03, телефон в Doze) проверен по логу: запуск `:probe`
    из фона прошёл (ошибки `StartForegroundService` нет), скрытая партия 10 серверов
    в 09:12:02–09:12:23 отработала; перепроверка рабочих в том же такте в Doze
    не уложилась в watchdog 75 с («Проверка не двигается 75 с — завершаю процесс
    :probe», «Перепроверка рабочих не удалась: Проверка не отвечает»), после
    пробуждения в 09:13:34 пошла партия 143 сервера (75 рабочих). Т. е. в Doze
    перепроверка рабочих может срываться по watchdog — повторится в следующем такте
    (15 мин); при включённом экране проходит штатно (33 сервера, 18 живых).

- **1.4.67 (24.12.2026): Android — обновление источников заменяет список свежей порцией,
  как на ПК.** Требование владельца после вопроса «откуда 35 745?»: «так надо чтоб было
  как на пк. Нам не надо хранить десятки тысяч. А брать свежие и проверять». Причина:
  Android `NodeStore.RefreshAsync` добавлял отобранную порцию к старому списку (`Merge`)
  и обрезал общий список лимитом — старые непроверенные оставались и занимали места.
  Теперь `NodeStore.ReplaceFromCollected` (аналог `ReplaceNodes` на ПК): в списке только
  свежая отобранная порция, прежние рабочие (`Working`) и личные/LAN-серверы (`IsPinned` —
  `IsMine`, `IsLanShared`, `SourceName` «LAN · …»); проверки и флаги переносятся по Id.
  `collectLimit = MaxTotalNodes − рабочие − личные/LAN непроверенные`, поэтому порция
  целиком помещается в список и сразу проверяется. Сводка как на ПК: «загружено N серверов
  (из X собранных отобрано N, лимит 400), рабочих K».
  **MTProto тоже не копится** (требование владельца: «прокси для тг так-же должно быть.
  Не надо копить старые не актуальные»): `MtProtoRetention.MaxProxies = 100`,
  `DeadTtlHours = 24`, `SelectFresh` (чередование источников, без дублей); `MergeMtProto`
  (ПК) и `MtProtoStore.ReplaceFromCollected` (Android) оставляют текущих рабочих + свежую
  порцию, старые непроверенные/мёртвые удаляют; свежая порция проверяется сразу (до 8
  раундов, все непроверенные); мёртвые не хранятся — `MtProtoNegativeCache`
  (`mtproto-dead.json`, TTL 24 ч) помнит только Id, чтобы сутки не проверять заново;
  `MtProtoService.LoadCache` чистит мёртвых и Unknown; `TestAsync` пишет/снимает кэш.
  В логе источников: «источник отдал N серверов, отсеяно по кэшу K — в проверку идёт
  только отобранная порция». `MtProtoRetention.BestWorking` сокращает старый кэш рабочих
  сверх `MaxProxies` до самых быстрых.
  **Настройки туннелирования на Android больше не слетают** («после обновлений слетают
  настройки туннелирования… они должны сохраняться»): из `SettingsStore.Load()` удалён
  блок `Use(...)`, который при каждой загрузке перезаписывал `TunStrictRoute`,
  `TlsFragment`, `TlsRecordFragment`, `MaxTotalNodes`, `MaxDelayMs`, `IdleTestBatch`,
  `AutoRefreshMinutes` и др. значениями по умолчанию. `RoutingReset` в
  `AndroidSettingsStore` сбрасывает только устаревшее `SplitTunnel`, не трогая
  `AppRouteMode`/`AllowedPackages`.
  **Автоповорот:** проверено — приложение не пишет `accelerometer_rotation` (`WRITE_SETTINGS`
  нет, только `GetInt`), на RMX5120 автоповорот=0, sw=360dp, `планшет=False`, манифест без
  orientation (кроме ТВ), `BaseActivity` ставит `Portrait` в `OnCreate`/`OnResume`; добавлен
  `ApplyOrientation()` в `OnConfigurationChanged` (страховка от сброса ориентации прошивкой
  после обновления APK). Планшеты `sw≥600dp` — `FullSensor`, ТВ — `Landscape`, системный
  автоповорот не меняется. Проверки: `SelfTest statuslogic` (новые проверки `SelectFresh`
  и `MtProtoNegativeCache`), `blacklist` — «ИТОГ: всё в порядке»; сборки Windows/Android —
  0 ошибок.
  Собрано: `VieNLink-1.4.67-setup.exe` (91,56 МБ, SHA-256 `22CE3B5E…`),
  `VieNLink-1.4.67-win-x64.zip` (98,79 МБ, `395198E4…`), `VieNLink-1.4.67-phone.apk`
  (43,42 МБ, `719D0E09…`), `VieNLink-1.4.67-tv-arm32.apk` (38,6 МБ, `7CA6F2EE…`);
  `release\` чистый. Установлено: ПК — 1.4.67 (`/VERYSILENT /DIR="H:\VieNLink"`,
  запущен `--minimized`, PID 14992; кэш MTProto при старте сокращён до 100 лучших рабочих),
  телефон RMX5120 — 1.4.67 (versionCode 10512) через `adb install -r`; после обновления
  `accelerometer_rotation=0` (автоповорот не включился). Опубликованы pre-release
  `v1.4.67-beta` (setup.exe, win-x64.zip, SHA256SUMS.txt), `v1.4.67-android` (apk, .sha256),
  `v1.4.67-android-tv` (apk, .sha256); удалены старые `v1.4.64-beta`, `v1.4.61-android`,
  `v1.4.61-android-tv` (Windows — 3 версии: 1.4.67/66/65; Android/ТВ — 5: 1.4.67/66/65/64/63).

- **1.4.66 (24.12.2026): источники ничего не накапливают.** Требование владельца после
  уточнения про счётчик «всего зарегистрировано»: «не понял, просто сделай нормально и
  всё» / «собирать надо только актуальные серверы и их проверять, ничего копить не надо».
  У `SourceDefinition` удалены `TotalNodeCount`, `TotalWorkingNodeCount`, `RegisteredNodeIds`,
  `RegisteredWorkingNodeIds`, `SuppressedNodeCount`, `RegisterNodes`/`RegisterId`/
  `RegisterWorkingId`; удалены `NodeSourceStats.SeedTotals`, `RegisterWorking`; MTProto
  пишет `LastNodeCount` = число прокси последнего сбора. `sources.dat` (9,6 МБ из-за
  `RegisteredNodeIds`) очистится при следующем сохранении. ПК: колонки «Найдено»
  (`LastNodeCount`) и «Рабочих» (текущие `WorkingBySource`), убраны `TotalLabel`,
  `TotalWorkingLabel`, `_sourceTotalsDirty`, `RegisterWorkingNode`. Android: карточка
  «в последнем сборе · сейчас рабочих · отсеяно по кэшу», убраны `NodeStore.RegisterWorking`
  и вызовы из `ProbeClient`/`NodeTester`. `RotateBarrenSources` получает `workingBySource`
  (текущие рабочие из `knownNodes`) и считает объём по `LastNodeCount + LastSuppressedCount`.
  `SourceBlacklist` пишет `LastNodeCount`, `SourceDiscoveryService` больше не вызывает
  `RegisterNodes`. SelfTest: `blacklist` (TTL кэша 72 ч/168 ч/336 ч, бесплодные, зеркала) и
  `statuslogic` — «ИТОГ: всё в порядке»; сборка Windows/Android — 0 ошибок.
  Собрано: `VieNLink-1.4.66-setup.exe` (91,55 МБ, SHA-256 `D9BC4650…`),
  `VieNLink-1.4.66-win-x64.zip` (98,78 МБ, `7062D940…`), `VieNLink-1.4.66-phone.apk`
  (43,42 МБ, `3EBFCB95…`), `VieNLink-1.4.66-tv-arm32.apk` (38,6 МБ, `41B87B0A…`);
  `release\` чистый. Установлено: ПК — 1.4.66 (`/VERYSILENT /DIR="H:\VieNLink"`,
  запущен `--minimized`, PID 7396), телефон RMX5120 — 1.4.66 (versionCode 10511) через
  `adb install -r`. `sources.dat` очистится при первом сохранении источников новой версией.
  Опубликованы pre-release `v1.4.66-beta` (setup.exe, win-x64.zip, SHA256SUMS.txt),
  `v1.4.66-android` (apk, .sha256), `v1.4.66-android-tv` (apk, .sha256); удалён старый
  `v1.4.63-beta` (Windows — 3 версии: 1.4.66/65/64; Android/ТВ — 5: 1.4.66/65/64/63/61).

- **1.4.65 (24.12.2026): не копим десятки тысяч собранных серверов — проверяем порцию
  сразу.** Жалоба владельца: «почему там вообще 37 700 серверов? Их старых не должно быть.
  Всё, что собирается, должно сразу проверяться». Факты: 37 700 — все уникальные узлы из
  ~50 публичных источников (не кэш; в `nodes.json` было 400 непроверенных, `sources.dat`
  раздут `RegisteredNodeIds`), старые и мёртвые в публичных списках без проверки неотличимы,
  а Trim отбрасывал 35 935 без проверки; негативный кэш был коротким (TCP 6 ч, узел 24 ч,
  рабочий 48 ч), поэтому мёртвые возвращались каждый сбор. Правки:
  - Core `NodeSourceService.CollectAsync(maxNodes, knownNodes)` + `CollectResult.CollectedCount`:
    из собранного сразу отбирается порция `NodeFailover.LimitCollected` (источники с
    рабочими первыми, внутри — чередование источников; порядок внутри источника сохраняется);
  - ПК `RefreshSourcesCoreAsync`: `collectLimit = MaxTotalNodes - рабочих`, в сводке
    «из N собранных отобрано M»; отобранное сверх лимита (`overflow`) всё равно проверяется;
  - ПК `ApplyTestedNode`: узел вне списка — рабочий добавляется в список, остальные уходят
    в негативный кэш (`RecordDead`), чтобы не проверяться каждый сбор;
  - Android `NodeStore.RefreshAsync`: `collectLimit = MaxTotalNodes - рабочих`, сводка
    «собрано N, отобрано M»;
  - Core `NodeNegativeCache`: TCP 72 ч, непроверенный 168 ч, подтверждённо мёртвый 336 ч,
    `MaxEntries` 150 000;
  - SelfTest `statuslogic`: проверки `LimitCollected` (порция 100 из 1201 → живой=50,
    новый=50; меньше лимита — целиком).
  Проверки: `dotnet build` Windows/Android — 0 ошибок; `SelfTest statuslogic` — новые
  проверки прошли, но два сетевых теста (`обе отметки YouTube/Telegram`, `сводка считает
  оба сервиса`) упали из-за недоступности gstatic/google/youtube/t.me в сети (таймауты
  Invoke-WebRequest); `cache`, `parsers` — в порядке.
  Собрано: `VieNLink-1.4.65-setup.exe` (91,55 МБ, SHA-256 `79F5BC64…`),
  `VieNLink-1.4.65-win-x64.zip` (98,79 МБ, `B9AB39D3…`), `VieNLink-1.4.65-phone.apk`
  (43,42 МБ, `D310F0B1…`), `VieNLink-1.4.65-tv-arm32.apk` (38,6 МБ, `12D288DC…`);
  `release\` чистый. Установлено: ПК — 1.4.65 (`/VERYSILENT /DIR="H:\VieNLink"`,
  запущен `--minimized`, PID 19872), телефон RMX5120 — 1.4.65 (versionCode 10510) через
  `adb install -r`. Опубликованы pre-release `v1.4.65-beta` (setup.exe, win-x64.zip,
  SHA256SUMS.txt), `v1.4.65-android` (apk, .sha256), `v1.4.65-android-tv` (apk, .sha256);
  удалены старые `v1.4.6-android-tv`, `v1.4.6-android`, `v1.4.62-beta`, `v1.4.62-android`,
  `v1.4.62-android-tv` (осталось 5 версий Android/ТВ и 3 Windows).

- **1.4.64 (24.12.2026): ПК — новые рабочие серверы при лимите 400.** Жалоба владельца:
  «на ПК не собирает новые рабочие серверы, там остались старые». Причина: `NodeLimits.Trim`
  при переполнении (37 710 → 400) оставлял 400 с максимальным `RankScore` (Reality/utls из
  немногих крупных источников); остальные ~37 тыс. отбрасывались, партии проверяли одни и те
  же «красивые» мёртвые конфиги. Лог 24.12: 400 → TCP-отсев 291 → в ядре 109/75 → открыли
  адрес 11 старых, новых 0; через 2 партии в списке 15, `nodes.json` пуст; LAN с телефона
  в 09:03 дал 2 новых рабочих из 5 — ядро и сеть исправны, дело в выборке. Правки:
  - Core `NodeLimits.Trim`: личные/проверенные первыми, затем непроверенные перемешиваются
    по источникам (`NodeFailover.InterleaveBySource`), источники с рабочими — первыми;
  - ПК `RunIdleTestAsync`: сортировка `Working → LAN → sourceScore (или источники с рабочими)
    → TriedAtUtc → LastSeenUtc`, `SourceCap` 6 слотов источникам с рабочими (было 3);
  - ПК `AutoTickAsync`: при недоборе квоты и отсутствии Unknown сбор через 5 мин (было 30);
  - ПК `RefreshSourcesCoreAsync`: сохраняет старых рабочих, не попавших в сбор; возвращает
    фактическое число в списке;
  - ПК `AtNodeLimit`: блокирует только когда все места заняты рабочими/личными (раньше
    `Math.Max(1000, …)` при лимите 400 не срабатывал; жёсткий порог 400 заблокировал бы
    обновление навсегда);
  - Android: получает перемежение Trim из Core.
  Проверки: `SelfTest statuslogic` (новая проверка Trim: `живой=51, новый=49`), `parsers`,
  `cache` — в порядке; `dotnet build` Windows (0 ошибок), Android Debug (0 ошибок).
  Собрано: `VieNLink-1.4.64-setup.exe` (91,6 МБ, SHA-256 `50B0AA60…`) +
  `VieNLink-1.4.64-win-x64.zip` (98,8 МБ, `1353F6D4…`) + `SHA256SUMS.txt`,
  `VieNLink-1.4.64-phone.apk` (43,4 МБ, `A5E78039…`), `VieNLink-1.4.64-tv-arm32.apk`
  (38,6 МБ, `EF65335F…`); `seed.txt` перегенерирован сборкой Windows. Установлено:
  ПК — 1.4.64 (тихий `/VERYSILENT /DIR="H:\VieNLink"`, запущен `--minimized`; лог 09:14:
  собрано 35935 → 400, партия 150 → после TCP-отсева 106 в ядре → 09:15:51
  «открыли адрес 8 (новых 8, старых подтверждено 0) из 106» — новая выборка сразу дала
  новых рабочих, до правки было «новых 0»); RMX5120 — 1.4.64 (versionCode 10509) через
  `adb connect 192.168.0.157:5555` + `adb install -r`; ТВ не устанавливалась.
  Релизы: `v1.4.64-beta`, `v1.4.64-android`, `v1.4.64-android-tv`; старые релизы/теги
  удалены (осталось 5 версий Android/ТВ, 3 — Windows).
- **1.4.63 (23.12.2026): Android — фоновое потребление батареи, реже MTProto/LAN, свежесть 12 ч.**
  Замер `batterystats` на RMX5120 (19 ч на батарее): VieNLink UID 10467 — 323 мА·ч (7,8%),
  из них `fgs` 209 мА·ч (CPU 206), экран 100; foreground service 7 ч 10–13 мин, 95 запусков
  `ProbeService`, суммарное CPU приложения ~8 ч 50 мин (основной процесс, из них `:probe` ~4 мин),
  5 убийств за CPU (до 78% за 5 мин), Wi-Fi 5,5 ГБ rx / 5,24 ГБ tx; ComfyRemote — 421 мА·ч
  (386 — экран, 36 — CPU), фон ~7 мА·ч за 19 ч (норма). Правки 1.4.63:
  `Maintenance.RunAsync` при погашенном экране выходит сразу, при энергосбережении не гоняет
  `AutoProbe`, за будильник 1 партия (было 3+3: `EnsureWorkingQuotaAsync(1, 200)`,
  `MaintenanceYouTubeBatches = 1`), будильник раз в 60 мин и `AlarmType.Rtc` (был `RtcWakeup`);
  `ProbeScheduler` — одноразовый таймер с перепланированием (1 мин экран вкл. / 15 мин экран
  выкл.), при погашенном экране фоновые партии не запускаются совсем, `RejectedBootCheckService`
  только при экране, при энергосбережении такт пропускается; `RecheckIntervalIdle` 15→60 мин,
  `RecheckBatch` 20→40, добор квоты 1 партия, `_searchBackoff` не сбрасывается, пока квота не
  набрана; MTProto: сбор 15→60 мин (10→30 при недоборе), проверка 15→60 мин, быстрая 20→30,
  `MtProtoScheduler` не работает при погашенном экране/энергосбережении; LAN: UDP-hello 2 мин→30 мин,
  сосед жив 90 мин, HTTP-список раз в 30 мин или сразу при изменившемся `Fingerprint` (было до
  10–30 мин ожидания), ТВ — hello/опрос раз в час, свежесть 2 ч; свежесть источников 24→12 ч
  (`SourceFreshnessHours` = 12, схема настроек 7, старое значение 24 мигрирует на 12), Telegram
  посты 48→12 ч. Полный замер фона в покое прерван по просьбе владельца (нужен телефон): при
  погашенном экране после установки новых партий `:probe` не запускалось, доигрывалась только
  начатая до гашения. Собрано: `VieNLink-1.4.63-phone.apk` (43,4 МБ, SHA-256 `F9E50224…`),
  `VieNLink-1.4.63-tv-arm32.apk` (38,6 МБ, `D2E7D6F5…`), `VieNLink-1.4.63-setup.exe` (91,6 МБ,
  `8DDCDDD4…`) + `VieNLink-1.4.63-win-x64.zip` (98,8 МБ, `E40D4473…`) + `SHA256SUMS.txt`.
  Установлено: RMX5120 — 1.4.63 (versionCode 10508) через `adb install -r`. На ПК тихая установка
  `VieNLink-1.4.63-setup.exe /S` не встала: установщик (Inno Setup 6.7.3) зависает на старте после
  «RedirectionGuard status…» (лог `%TEMP%\vien_setup2.log`), на ПК осталась 1.4.62; на ТВ не
  устанавливалась (MiTV-MOOQ1 в сети не найден). Релизы на GitHub: `v1.4.63-beta` (Windows),
  `v1.4.63-android` (phone), `v1.4.63-android-tv`; старые релизы/теги удалены — осталось 5 версий
  Android/ТВ (1.4.5, 1.4.6, 1.4.61–1.4.63) и 3 версии Windows (1.4.61–1.4.63).
- **1.4.62 (23.12.2026): Android — «Поделиться списком» и «Добавить серверы».**
  По просьбе владельца: «Поделиться списком» (бывш. «Поделиться сервером») собирает
  все текущие рабочие серверы (`Working`, `FailCount <= 0`, `HasSuccess`, непустой
  `RawLink`) в `cache/share/vienlink-working-servers.txt` (по ссылке на строку) и
  отправляет через системное «Поделиться» (`ACTION_SEND`/`EXTRA_STREAM`,
  `UpdateFileProvider` теперь отдаёт и `cache/share` с MIME `text/plain`); запасной
  путь — буфер обмена. «Добавить серверы» (бывш. «Добавить сервер»/«Добавить»)
  принимает одну ссылку/`IP:порт`, несколько строк, файл через «Из файла»
  (`ACTION_OPEN_DOCUMENT`) и входящий `ACTION_SEND` с файлом (`GetSharedFileUri` →
  `ImportServersFromUriAsync` в `HandleImport`, добавлен MIME
  `application/octet-stream`). Разбор: JSON seed, `SubscriptionParser`, построчный
  `LinkParser`, дубли по `Id` убираются; серверы добавляются как «мои»
  (`NodeStore.AddManualBatch`) и сразу проверяются. Новый `ProbeClient.RunUserAsync`
  для ручного добавления/импорта отменяет фоновую партию, ждёт освобождения `:probe`,
  снимает паузу и запускает проверку — иначе импорт получал «Проверка уже идёт».
  Обновлены инструкции в приложениях: «Как это работает» и баннер «Быстрое
  подключение» на Android (на ТВ — «Рабочие серверы приходят с ПК и телефона по
  Wi-Fi»), карточка «Как это работает» быстрого подключения Windows (кнопка
  «Поделиться» копирует `IP:порт`), `README.md`, `AGENTS.md`.
  Проверено на RMX5120 (1.4.62 / versionCode 10507): кнопки в шапке переименованы;
  «Поделиться списком» открывает системное «Поделиться 1 файлом» с
  `vienlink-working-servers.txt` (15 КБ, 72 рабочих сервера); «Добавить серверы» →
  «Из файла» открывает DocumentsUI; тестовый файл из 2 ссылок разобран, добавлен и
  проверен даже при идущей фоновой партии (`:probe` отменён, поиск возобновлён,
  проверено 2, рабочих 0 — ссылки тестовые); после проверки VPN восстановлен,
  тестовый файл удалён. Собрано: `VieNLink-1.4.62-phone.apk`,
  `VieNLink-1.4.62-setup.exe` + `VieNLink-1.4.62-win-x64.zip` + `SHA256SUMS.txt`.
  Установлено: ПК 1.4.62 (тихая установка, запущен с `--minimized`), RMX5120 1.4.62
  (versionCode 10507, VPN `tun0` поднят), MiTV-MOOQ1 1.4.62 (versionCode 10507,
  `com.vienlink.app.tv`).
  ТВ-замер на MiTV-MOOQ1 (Android 11, 4 ядра, 1,7 ГБ ОЗУ, один процесс без `:probe`;
  LAN принял 76 серверов с ПК и 58 с телефона, в списке 50): PSS **103,4 МБ** в
  стабильном фоне (101–107 МБ в работе; RSS 194–197 МБ), CPU **0% одного ядра** в
  стабильном фоне (0 тиков за 20 с) и **0,05% одного ядра** на главном экране
  (1 тик за 20 с; в 1.4.61 было 0,07–0,1%). Краткий всплеск при стартовом LAN-приёме
  — 1,9% одного ядра в среднем за 15 с (сам приём ~2 с). Уровень 1.4.61 не ухудшился.
  Собрано: `VieNLink-1.4.62-phone.apk`, `VieNLink-1.4.62-tv-arm32.apk` (без AOT,
  armeabi-v7a), `VieNLink-1.4.62-setup.exe` + `VieNLink-1.4.62-win-x64.zip` +
  `SHA256SUMS.txt`. Релизы на GitHub: `v1.4.62-beta` (setup `32C5A84F…`, zip
  `B21FD43B…`), `v1.4.62-android` (phone `B733C7AD…`), `v1.4.62-android-tv` (tv
  `7C6AB08F…`).
- **1.4.5 — батарея Android (23.12.2026).** Замер `batterystats` на RMX5120 за 5 ч:
  UID VieNLink 535 мА·ч, из них 435 — экран (приложение на переднем плане 1 ч 51 мин),
  собственно приложение ~100 мА·ч (CPU 98, радио 1,8, wakelock 0,07); в фоне при
  погашенном экране 2,3 мА·ч за 20 мин. Настораживало: 1 ч 48 мин CPU основного
  процесса, 2 убийства системой за CPU, 109 запусков `:probe` и 41 мин Wi-Fi
  Multicast Wakelock за цикл. Причины и правки: квота 50/сервис не набирается →
  `ProbeScheduler` искал каждую минуту партией 200 (`SearchIntervalWhenFew` 1→5 мин,
  `SearchBatch` 200→100, backoff до 30 мин при пустых партиях, при выключенном
  экране 15 мин / при VPN 10 мин, перепроверка рабочих раз в 3 мин / 10 мин в фоне,
  добор квоты 2 партии, поиск под сервис раз в 10 мин); `RejectedBootCheckService`
  — 2 сервера за запуск и не запускается при погашенном экране; `LanSyncHost` — убран
  постоянный `MulticastLock` (UDP-broadcast его не требует); кэш `Summary`/`HeaderSummary`
  на 2,5 с (меньше перебора/мусора в шапке), обновление источников при недоборе
  квоты раз в 60 мин (было 30), MTProto реже (сбор 15/10 мин, проверка 15).
  Версия 1.4.5 собрана (Windows + phone APK) и опубликована на GitHub; на ТВ не
  устанавливалась (по просьбе владельца), на телефон/ПК — по желанию после проверки.
- **1.4.61 (23.12.2026): ТВ-сборка без TUN-обхода и фонового поиска.** На ТВ:
  вкладки «Обход» нет (3 вкладки), карточки обхода на главной нет, `BypassActivity`
  закрывается сразу, `VpnStarter`/`TunnelService` (включая восстановление
  `LastRunWasBypass`) TUN-обход не запускают; `ProbeScheduler`,
  `RejectedBootCheckService`, стартовый добор `EnsureFreshCountersAsync` и
  фоновая часть `Maintenance` на ТВ отключены. LAN-обмен на ТВ — hello/опрос раз
  в 1 час (свежесть соседа 2 часа), при старте/подключении Wi-Fi сразу; ручная
  кнопка «Собрать серверы с устройств в сети» в «Инструментах». Серверы от ПК и
  телефона на ТВ принимаются как рабочие (обновляются при повторном сборе), лимит
  списка 50 (`TvMaxTotalNodes`), квоты ТВ 50; `NodeLimits.Trim` исправлен (cap=max,
  а не 1000). Новые источники на ТВ не ищутся (кнопка скрыта, автопоиск отключён).
  Телефон и ПК забирают серверы у соседей по LAN не чаще раза в 30 минут (ТВ — раз
  в час; первый опрос нового соседа — сразу, дальше строго по интервалу).
  **Найден и исправлен бесконечный LAN-hello пинг-понг:** unicast-hello в ответ
  отправлялся на каждое полученное hello, устройства отвечали друг другу без остановки
  (на ТВ — до 90% ядра в фоне, непрерывный GC); теперь unicast-ответ только новому
  соседу или при смене адреса/порта.
  Версия 1.4.61 (versionCode 10506; дальше формат 1.4.62, 1.4.63…), собрано и
  опубликовано на GitHub (Windows, Android, Android TV).
- **1.4.6 (23.12.2026).** По просьбе владельца: квота рабочих серверов на ПК/телефоне
  снова 20 (было 50); фоновый поиск при набранной квоте — раз в 30 мин партией 200
  (недобор — 10 мин, экран выключен — 60 мин, VPN — 30 мин, backoff до 30 мин);
  перепроверка рабочих 5/15 мин; лимит списка при загрузке из источников — 400
  (было 1000; схема настроек 6, `MaxTotalNodes` ограничивается 400, минимум поля на
  ПК — 400). Собрано и опубликовано на GitHub (Windows + Android), на устройства
  не устанавливалось.

- **1.4.4 — проверка ТВ и исправления (23.12.2026).** Собраны
  `release\VieNLink-1.4.4-tv-arm32.apk` (versionCode 10503) и
  `release\VieNLink-1.4.4-phone.apk`; установлены на ТВ MiTV-MOOQ1 и телефон
  RMX5120. Исправлено: краш `BypassActivity` на ТВ (`Spinner.Click` — AdapterView,
  `setOnClickListener` запрещён) — экран TUN-обхода открывается; «Первая рабочая»
  и фоновый автоподбор больше не гоняют все 35 стратегий, если страница YouTube уже
  открылась; при недоступном `TCP_MD5SIG` (на ТВ `setsockopt` → 92) фейк уходит с
  TTL 8, а не 64; `LinkParser` нормализует Reality `pbk` в base64url из 43 символов
  (`:probe` больше не падает «illegal base64 data»); в TUN-обходе шапка показывает
  «Выход: без прокси (TUN-обход)»; «Настройки VPN Android» на ТВ сообщают об
  отсутствии экрана; ручной выбор стратегии применяется сразу; в журнал пишутся SNI
  форвардера и старт/итог ручного поиска источников.
  **Ограничение ТВ:** в сети Lena11 ни одна из 35 TCP-стратегий не открывает
  `youtubei.googleapis.com` (API YouTube) и поток `googlevideo`; OOB и «Фейк SNI
  (TTL 3)» частично открывают `www.youtube.com`/`i.ytimg.com`, QUIC-релей без
  устойчивого потока. Ядро ТВ не поддерживает `TCP_MD5SIG`, поэтому аналог рабочей
  ПК-стратегии «Фейк + multidisorder, TTL 64» на ТВ недоступен. На телефоне/ПК
  (где MD5 поддерживается/используется desync) TUN-обход не затронут. Следующий шаг
  по ТВ: искать обход SNI без MD5 (комбинация «фейк TTL 3 + разрез настоящего
  ClientHello») или подтвердить, что TUN-обход нужен на ТВ через прокси-сервер.

- **LAN-обмен и полный аудит (1.4.3, 22.12.2026).** Добавлен обмен рабочими
  серверами между всеми устройствами VieNLink в одной локальной сети по схеме
  «каждый с каждым» (`LanPeerService` в Core: UDP 45879 + HTTP 45880+;
  `LanSyncHost` на Android, `MainWindow.LanSync` на ПК; hello раз в 2 минуты, полный
  список по HTTP не чаще раза в 10 минут и только при смене отпечатка состава; запуск
  событийно: старт приложения, `BOOT_COMPLETED`, подключение Wi-Fi/Ethernet
  (`NetworkCallback`), обслуживание ~30 мин; на ПК — при запуске приложения).
  Полученные серверы сначала
  проверяются на дубликаты: уже известные локально (тот же Id) пропускаются без сброса
  статуса/результатов/TriedAtUtc/FailCount. Новые результаты соседа отбрасывают,
  добавляются как `Unknown` с `IsLanShared` и проверяются в приоритете; в рабочие
  попадают только после успешной локальной проверки. Недавно провалившиеся локально
  отсекаются `NodeNegativeCache`. После импорта новых запускается приоритетная проверка.
  Версии 1.5.x (LAN без аудита) не публиковались; владелец попросил оставаться
  на патчах 1.4.x. Квоты рабочих серверов для ПК и телефона подняты до 50 на сервис
  (ТВ — 20). Исправлены 20 дефектов повторного аудита Android/Core/Windows
  (см. `CHANGELOG.md` 1.4.3): отмена QUIC-пробы и автоподбора, `ActiveRuns` в
  `StrategyAutotune`, отказ от вечной защёлки ссылок видео, условие QUIC-блокировки
  в `ForwarderHost`, спиннеры без ложного `manual`, привязка автовозврата из отсева
  к сессии, видео-пресет только при реальном потоке, `PreviewSet`/`VideoSet`,
  сериализация загрузок APK; в браузере — канонический URL установщика и проверка
  Authenticode (`SignedFileVerifier`), `IsTrustedSignedFile` больше не принимает
  `0x800B0108`, тайм-аут команд канала 120 с, отмена MTProto не считается провалом,
  `MergeMtProto` сохраняет `FailCount`, устойчивый `SubscriptionParser`,
  `TunBypass` без неподдерживаемых Fake-SNI на Windows, `onSource` в UI-потоке,
  удаление встроенных источников через чёрный список. Удалён старый кэш Android
  после ошибки LAN-импорта (Trim возвращал тот же список), исправлено и проверено
  на телефоне. Итог 1.4.3 собран и установлен на все три устройства: ПК
  `1.4.3.0`, телефон `RMX5120` (`192.168.3.13:46531`, Android 17) — 1.4.3 /
  versionCode 10502, ТВ `MiTV-MOOQ1` (`192.168.3.15:5555`, Android 11,
  armeabi-v7a) — 1.4.3 / versionCode 10502. SelfTest пройдены: `parsers`,
  `statuslogic`, `checkconfigs`, `ranking`, `blacklist`, `providerpresets`,
  `updatesig` (установщик подписан ключом VieNLink). LAN-обмен проверен на всех
  парах ПК ↔ телефон ↔ ТВ.
- **Полный аудит Android + Core/Windows (1.4.2, 22.12.2026).** Исправлены 20
  подтверждённых дефектов: отмена проверок больше не засчитывается как провал
  (`ClashApiClient`, `NetworkHealth`, `ProxyManager`, `MainWindow.Connect`);
  `PickVerifiedAsync` не делает fallback при отмене/остановке; воркер
  `PersistSelectedInBackground` пишет зафиксированный ID и не сохраняет пробный
  узел; `RejectedBootCheckService` корректно отменяется пользовательской
  остановкой (`ExtraInternalStop`/`StopTestTunnel`), не запускает Private DNS
  монитор на тестовом туннеле, не оставляет тестовый узел Selected и не пишет
  ложный провал; `CheckPrivateDnsAsync` держит флаг self-restart до фактического
  запуска; live-результаты `:probe` откатываются при отмене/таймауте/ошибке;
  `_searchNow` атомарен; ТВ не учитывает Telegram/Discord в `quotaMissing`;
  `universalDelay` — лучший из адресов; ПК: массовый откат восстанавливает
  непроверенные, тёплое переключение и health-check используют маршрутно-зависимые
  URL, `_probeUrls` сбрасывается, `OnNodeUnhealthy` в UI-потоке; Core:
  `NodePrecheck` не трогает QUIC-транспорт, IPv6-ссылки и `wsSettings.headers.Host`
  в `SubscriptionParser`, пустой рабочий кэш не подменяется основным `.bak`,
  QUIC-счётчики на ассоциацию.
- **Углублённый аудит (1.4.1, 22.12.2026).** Исправлены: `OnlyListed`-проба тела
  (любой HTTP-ответ через прокси, включая 204/403/404/короткое тело); полный откат
  маленьких партий в `NodeTester` и откат непроверенных на ПК в `ProxyManager`;
  повтор `RequestHealthCheck` при занятом такте; `EnsureExitAsync` (health-check при
  неопределившемся выходе, сброс `_speedMeasured` после неудачного замера);
  ограничение второго прохода `TakeWithSourceCap` (≥10% партии); повтор поиска в
  `ProbeScheduler` после любой ошибки; `ProbeService` помечает `TriedAtUtc` серверы,
  не принятые ядром.
- **Аудит алгоритмов проверок и поиска (1.4.0, 22.12.2026).** Исправлены два
  краевых случая: в `OnlyListed` проверка реальных байт не должна уходить на
  запасные адреса (они идут напрямую и маскируют неработающий прокси) — теперь
  только `preferredUrl`; `ProbeScheduler` при `BusyError` сохраняет `_searchNow`,
  чтобы поиск после обновления источников не терялся при полной квоте.
- **Поиск рабочих серверов на Android (1.3.99, 22.12.2026).** `ProbeProfile.SearchBatch`
  = 200, `SearchIntervalWhenFew` = 1 мин; в `ProbeClient.RunBatchAsync` порядок
  сортировки: `Working` → `sourceScore` → `TriedAtUtc` → `LastSeenUtc` (раньше
  непроверенные из любых источников шли выше проверенных источников). Проверено на
  RMX5120: партия 200 после обновления источников дала 3 новых рабочих, счётчик
  26 → 29, YouTube 7 → 9, Discord 8 → 10 за несколько минут.
- **Подтверждение подключения реальными байтами (1.3.96, 22.12.2026).**
  `NetworkProbe.HasRealTrafficAsync` читает ≥256 байт тела через mixed-порт (таймаут 5 с
  на адрес; для `ActiveService=YouTube` первым идёт `www.youtube.com/`, иначе Cloudflare
  trace/YouTube/jsDelivr). `TunnelService.HealthTickAsync` вызывает её после
  Clash-API delay-проверки; до подтверждения один провал → переключение. После
  подтверждения при провале health-check повтор через 8 с (3 провала → переключение);
  провал автоматического замера скорости вызывает `RequestHealthCheck()` сразу.
  Проверено на RMX5120 (1.3.96): проблемный узел «Испания #1», отдававший только
  заголовки, не подтверждается; рабочий узел подключается, видео YouTube играет.
- **YouTube через прокси: QUIC/UDP/443 и VLESS Vision (1.3.95, 22.12.2026).**
  В TUN-режиме `SingBoxConfigBuilder.BuildRouteRules` теперь добавляет
  `network=udp, port=443, action=reject`: VLESS с `flow=xtls-rprx-vision` (и
  большинство публичных узлов) не пропускает QUIC, из-за чего видео YouTube
  зависало на буферизации при «рабочем» сервере. Отклонение QUIC переводит
  YouTube/браузер на TCP через тот же узел. Проверено на RMX5120 (1.3.95):
  `PlaybackState state=PLAYING`; `SelfTest parsers` проходит. Если понадобится
  вернуть QUIC для UDP-протоколов (Hysteria2) — делать исключение по типу
  выбранного outbound.
- **Фоновая проверка Android (1.3.93, 22.12.2026).** Такт поиска теперь проверяет
  только новые серверы (`newOnly`), партия 30 (было 10), приоритет источникам с
  рабочими (`WorkingBySource` → `sourceScore`), при нехватке квоты поиск идёт сразу
  в первом такте, после обновления источников — `ProbeScheduler.RequestSearchNow()`;
  при `BusyError` окно не сдвигается. `EnsureServiceNodeAsync` больше не возвращает
  существующий сервер сразу: пока счётчик сервиса меньше 20, он ищет партии до 80
  серверов. Исправлен зависший тестовый туннель `RejectedBootCheckService`:
  «свой» = `TunnelService.IsTestTunnel`, `finally` гасит его всегда, прежний выбор
  восстанавливается только если его не сменил `ApplyPendingResults`.
- **Память Android (1.3.93, 22.12.2026).** Замеры на RMX5120: после обычного цикла
  «подключение → отключение» и пассивной автопроверки отсева PSS ~170–190 МБ
  (`Unknown` ~110–120 МБ, `Native Heap` ~47–50 МБ, `Dalvik` ~5 МБ), повторные
  подключения/отключения прирост не дают; наблюдавшийся ранее разовый пик
  566–743 МБ (`Unknown` ~600 МБ) после серии подъёмов TUN и обновления источников
  не воспроизводится как устойчивая утечка (после перезапуска процесса PSS снова
  ~170–280 МБ). Для страховки от раздувания managed-кучи в `Environment.txt`
  добавлен `soft-heap-limit=192m`; добавлена диагностика `mem` (PSS, managed,
  committed, Java, native/dalvik) — пишется при старте, запуске/остановке TUN и в
  конце такта проверки, только при изменении PSS > 64 МБ или раз в 10 минут.
  Если PSS снова вырастет — смотреть в журнале строки `mem` (какая куча выросла).
- **Глубокая проверка 1.3.90 (22.12.2026) и выпуск 1.3.91.** Проверены сборки
  (Windows Debug/Release, Android Debug/Release, TV), SelfTest (кроме `liveness`,
  который в этот раз не открыл YouTube через выбранный сервер), APK/подписи/манифест,
  реальный телефон RMX5120 (Android 17) и ПК. Найдено и исправлено: **S1** — гонка
  `RejectedBootCheckService` с ручным подключением на Android (UI показывал
  «Подключено» на сервере из отсева и не подтверждал его; в конце фоновая проверка
  гасила пользовательский VPN через ~20 с; воспроизведено дважды) и цепочка
  обновлений Windows без проверки (`setup.exe` с зеркал запускался без подписи,
  `sing-box.exe` — без хэша); **S2** — необязательный SHA-256 APK и хэш с того же
  зеркала, `KeyNotFoundException 'fp'` в `ClashToLink` (ронял автопоиск 20.12 и
  22.12), `ArgumentException` в `MergeMtProto` при дубликате Id (8 срывов автосбора
  20.12), ожидание подключения ~75 с при занятом `:probe`, 2 устаревших FAIL в
  `SelfTest statuslogic` (CI гоняет только `parsers`); **S3/S4** — второй экземпляр
  Windows создавал MainWindow без `SecretProtector` и писал «Не удалось сохранить
  sources.dat» (до 13 раз в сутки), `_healthFailures` не сбрасывался при тёплом
  переключении, `VpnPipeServer` без `CurrentUserOnly`/таймаута, отладочные команды
  в экспортированной `MainActivity`, статический секрет Clash API, debug-логи ядра,
  `PROPERTY_SPECIAL_USE_FGS_SUBTYPE`, обрезанные подписи кнопок и противоречивая
  плашка «АВТО-ПРОВЕРКА ВЫКЛ», отсутствие `<property>` specialUse. Подробности — в
  `CHANGELOG.md` (1.3.91) и `docs/plan-2026.md`. После установки 1.3.91 на телефон
  и ПК проверить повторно: гонку (кнопка сервиса сразу после холодного старта),
  «Подключено» только после проверки, обновление с подписью/хэшем.
- **План проверок на ошибки:** `docs/qa-plan.md` (составлен 19.12.2026). Обязательный
  дымовой прогон P0 перед каждой сборкой — раздел 4; регрессии 1.3.68 — раздел 8;
  углублённая проверка — разделы 5–7. Результаты прогона 19.12.2026 —
  `docs/qa-runs/2026-12-19-1.3.68.md`: 49 OK, 1 FAIL (BLD-05: `probe 8` — 0 из 8 при
  одновременно работающем ПК-клиенте и общем кэше), 101 BLOCKED (нет чистой установки,
  второй сети/устройства, root/отладочной сборки, смены часов, длительных ожиданий).
  Открытых S1/S2 нет.
- **Повторный прогон 1.3.69 (19.12.2026):** `docs/qa-runs/2026-12-19-1.3.69.md`.
  Найдено и исправлено 8 дефектов (3 — S2): Wi-Fi принимался за мобильную сеть при
  одновременно `VALIDATED` LTE (окно 10 мин вместо 5, пресеты уходили в `cell:…`);
  `IsUsable` не учитывал `FailCount`, поэтому только что провалившийся сервер выбирался
  лучшим/для подключения; итог ручной проверки писал «рабочих 1» вместо «перепроверен 1
  (живых 0)»; прогресс застывал на «N из N» во время подтверждения провалов; автообход
  отсева при запуске каждый раз проверял одни и те же 4 записи; «Отмена» в отсеве не
  гасила `:probe`; на экране «Серверы → Проверить» итог смешивал все партии с последней
  и затирался строкой активности `:probe`; стартовая перепроверка обрывалась при
  открытии другого экрана/сворачивании (токен Activity в `OnPause`) и помечалась
  выполненной с «0, живых 0», оставляя `:probe` сиротой. Итоговый APK 1.3.69 —
  `release/VieNLink-1.3.69-phone.apk` (SHA-256 `EB6C3CFB…`, `versionCode 10369`),
  установлен на RMX5120 поверх 1.3.68 и промежуточных сборок с сохранением данных.

## Android: «мало рабочих, много в отсеве» — разбор (20.12.2026)

- **Симптом (со слов владельца):** на Android (RMX5120, 1.3.69) очень мало рабочих серверов,
  в «Отсеве» много записей. На ПК в той же сети (192.168.0.42, проводной) — 87 рабочих,
  131 в отсеве; на телефоне на момент разбора — 6–11 рабочих.
- **Диагностика (adb, logcat `VieNLinkLog`, UI):**
  - телефон был на LTE t2 Black (Wi-Fi выключен); TCP с телефона до 10 из 10 «рабочих»
    адресов с ПК (hopnode.icu, tamberly.top, 109.66.98.63, Cloudflare-CDN и др.) открывается;
  - но VLESS/VMess-сессии через LTE почти не проходят: за партии 0–4 рабочих из 48–120,
    подтверждение провалов по одному — та же картина (34 из 36 старых рабочих провалились);
    при этом DNS 77.88.8.8 резолвит корректно, `outbound connection to …` идут, ошибок ядра
    почти нет (единичные `DNS query loopback` у доменных серверов при `dnsThroughProxy: true`);
  - с 18:20 до 22:29 телефон не проверял серверы (сон в фоне), последний успех рабочих —
    6 ч назад; на LTE они и ушли в отсев по правилам (5 провалов + успех > 60 мин);
  - на Wi-Fi (WIFI-441, 5 ГГц, та же подсеть 192.168.0.0/24, что ПК) поиск пошёл:
    00:50 — 5 из 102, 00:52 — 2 из 86, 00:53 — 12 из 133, к 01:03 квота 15 из 20; на ПК в это же
    время 30–75 % перепроверки — но у ПК в партии почти только свои 87 рабочих, у Android —
    200 непроверенных (1–5 % выхода — норма для пула 5000, у ПК накоплено 87 за 6 ч работы).
- **Вывод:** это не ошибка проверки: на LTE оператор режет прокси-сессии (TCP открыт);
  пул рабочих на телефоне обнулился за 6 ч фонового сна, а на Wi-Fi он заново набирается.
- **Найден и исправлен баг (DNS loopback в отсеве):** перепроверка отсева
  (`ProbeClient.RecheckRejectedAsync` → `ProbeService` → `SingBoxConfigBuilder.Build`),
  ручное «Подключение» из отсева (`RejectedActivity.Connect`), автоподключение отсева
  (`RejectedBootCheckService`) и `NodeTester.TestAsync` собирали конфиг с
  `dnsThroughProxy: true` — DNS `tcp 1.1.1.1 detour proxy`. У сервера с доменным адресом
  резолв его имени уходит в тот же прокси (`DNS query loopback in transport[remote]`),
  поэтому такие серверы из отсева никогда не проверялись и не подключались (в логе
  00:16:10 — `lookup failed for e3lobcdp.edgecdn.pro: … DNS query loopback`). Заменено на
  явный UDP-DNS, как в обычном VPN-подключении (`NodeStore.BuildConfig`: `dnsThroughProxy: false,
  explicitDns: true`; в `ProbeClient.RecheckRejectedAsync` — `dnsThroughProxy: false`, в
  `ProbeService` это ветка `explicitDns: true`). Обновлены комментарии в `RejectedCheckService`,
  `RejectedBootCheckService`, `ProbeClient`.
- **Проверка:** `dotnet build VieNLink.Android\VieNLink.Android.csproj -c Debug` — 0 ошибок
  (91 предупреждение); `build\publish-android.ps1 -NoAot` (1.3.70) — 0 ошибок.
- **Версия поднята до 1.3.70 (10370)** (`build/Version.props`, `CHANGELOG.md`); APK
  `release\VieNLink-1.3.70-phone.apk` (SHA-256 `D9CE43EC6160386F24C2FC93FF0320DB451434EE8430406E2BA6CB984595C382`).
  Тестовая сборка `-TestBuild` (`com.vienlink.app.test`) ставилась рядом и удалена
  (владелец: «не нужно тестовую»).
- **Установка 1.3.70 поверх 1.3.69 невозможна без ключа подписи:** `adb install -r` →
  `INSTALL_FAILED_UPDATE_INCOMPATIBLE`. Установленный 1.3.69 был подписан сертификатом
  `2EFDB85C366C…` (релизный APK 1.3.68/1.3.69), а `%LOCALAPPDATA%\VieNLink\signing\vienlink-android.jks`
  даёт `BDE48B2F53F9…` — им подписывались локальные сборки прошлых сессий (по логам
  `9ae51a85…`). Ключа `2EFDB85C…` в системе нет (проверены профили `C:\Users`, `Projects`,
  `H:\VieNLink`, `AppData`, `Temp`, `.android`, `Downloads`, `Desktop`, `Documents`, `.config`,
  git-история); `allowBackup=false`, root нет — сохранить данные без ключа нельзя.
- **Сделано (решение владельца «делай как надо»):** переустановка — `adb uninstall com.vienlink.app`,
  затем `adb install release\VieNLink-1.3.70-phone.apk` (Success, `versionCode 10370`,
  `lastUpdateTime 2026-12-20 01:24:03`). Старые данные (источники/настройки/кэш 1.3.69)
  потеряны; приложение запущено в 01:26, интерфейс v1.3.70, идёт сбор источников с нуля.
- **Состояние устройства:** Wi-Fi на RMX5120 включён (сеть WIFI-441), чтобы телефон мог
  набрать рабочих; на LTE проверка почти ничего не находит. На ПК-клиент
  (`VieNLink.exe`, `H:\VieNLink`) не влияли.
- **1.3.71 — массовый импорт (20.12.2026, установлена поверх 1.3.70):** `MainActivity`
  принимает `linksB64` (base64 списка ссылок через `\n`) и многострочный `link`/`ActionSend`:
  `vless/…` → «мои» серверы одним `NodeStore.AddManualBatch` (один `Merge`/запись кэша),
  `http(s)` → источники; дубликаты пропускаются; итог в журнале «Импорт: серверов N,
  источников M». Инструмент `build\import-to-phone.ps1` (UTF-8 с BOM) берёт
  `nodes-working.json` (и `-IncludeSources` через `SelfTest sources`) и шлёт пачками по 10;
  `adb`-Warning про top-most instance подавлен. Перенесено: источники 34→62→132 (+2 при
  импорте = 134), рабочих серверов с ПК 81 (в отсев/пул добавлены как «мои»).
- **1.3.72 — вшивание seed и проверенных источников (20.12.2026):** `SelfTest exportseed`
  пишет JSON `seed.txt` (рабочие серверы с задержкой/сервисами/доменами, быстрые первыми,
  до 300; RawLink без `://` отбрасываются) и `sources-seed.json` (включённые источники);
  `publish-android.ps1` и `publish-release.ps1` обновляют оба файла перед сборкой
  (`exportseed`), APK кладёт их в `assets/seed.txt` и `assets/sources-seed.json`,
  установщик ПК копирует рядом с exe. `ParseSeedLinks` понимает JSON (статус `Working`,
  `CheckedAtUtc = now`, `IsMine = true` — на первой установке серверы сразу рабочие) и
  прежний список ссылок; `ParseSeedSources`/`LoadSeedSources` + Android `NodeStore` при
  первой установке (`sources.dat` ещё нет) добавляют вшитые проверенные источники.
- **1.3.73 — мобильная сеть и смена сети (20.12.2026, установлена поверх 1.3.71):**
  `ProxyNode.LastOkMobile` (в `CachedNode`, `RejectedNode`, `ProbeRequestNode/ProbeResultNode`,
  `NodeDedup.Absorb &=`, `ProbeClient.Apply`, `NodeStore.Merge`, ПК `SourceList`/`SourcesRefresh`)
  — где был последний успех (`NodeHealth.RegisterSuccess`). `NodeHealth.RegisterFailure`:
  на мобильной сети (`NetworkProfile.IsMobile`) рабочий сервер с `LastOkMobile == false`
  (подтверждён на Wi-Fi) провал не засчитывает (`FailCount` не растёт, `Dead` не ставится);
  `ConfirmFailedWorkingAsync` пишет «на мобильной сети провал не засчитан — сервер работал
  на Wi-Fi» и не считает провал подтверждённым; в `:probe` перед проверкой
  `NetworkPresets.SyncProfile(this)`. Смена сети: `NetworkPresets.SyncProfile` ловит переход
  Wi-Fi ↔ мобильная → `NodeStore.OnNetworkTypeChanged` снимает `TriedAtUtc` у рабочих с
  `LastOkMobile != текущая`, `ProbeClient.RunBatchAsync` берёт такие серверы в партию сразу
  (мимо окна свежести; пауза `RetryAllowed` после провала сохраняется).
- **Проверено в 1.3.73 на RMX5120 (Wi-Fi WIFI-441):** после импорта с ПК — 22 рабочих
  (YouTube 16, Discord 15, Универсальный 21), стартовая партия 30 → 26 живых; при выключении
  Wi-Fi в 01:54:25 в журнале «Сеть сменилась на мобильную: серверы, работавшие на Wi-Fi, —
  в быструю перепроверку», «Партия: серверов 10, из них рабочих 10»; подтверждение на LTE:
  «Бесплатный… на мобильной сети провал не засчитан — сервер работал на Wi-Fi»,
  «Sweden… провал не засчитан», итог «рабочих 9 из 10, удалено 0, с провалом 0»; Wi-Fi
  возвращён и подключён.
- **1.3.74 — перенос с ПК сразу рабочими (20.12.2026, установлена поверх 1.3.73):**
  `MainActivity.HandleWorkingImport` — `linksB64`/`link` с JSON-массивом формата seed (ссылка +
  результаты проверки с ПК: `DelayMs`, сервисы, домены, скорость) разбирается
  `NodeSourceService.ParseSeedLinks` → серверы «мои», `Working`, `CheckedAtUtc = now`,
  `AddManualBatch`; прежний построчный список ссылок/URL работает как раньше. Скрипт
  `build\import-to-phone.ps1` шлёт рабочие серверы JSON-пачками по 8 (быстрые первыми),
  источники с `-IncludeSources` — по 10 URL. Проверено на RMX5120 (1.3.74, Wi-Fi):
  «Импорт: рабочих серверов 8…» (83 сервера, 11 пачек, ~17 с) → в шапке **72 рабочих**
  (YouTube 51, Discord 38, Универсальный 64, Telegram 60). Причина жалобы «не отображаются
  перенесённые»: раньше bulk-импорт добавлял только ссылки (Unknown, ждали проверки) и на
  экране «Серверы» список скрыт by design («СПИСОК СКРЫТ»); сводка показывает «мои подписки».
- **1.3.75 — откат разделения по сетям и стартовой перепроверки (21.12.2026):** по просьбе
  владельца убрано разделение серверов на Wi-Fi и мобильную сеть из 1.3.73 (`LastOkMobile`,
  «провал на мобильной не засчитывается», быстрая перепроверка при смене сети,
  `NodeStore.OnNetworkTypeChanged`); логика проверок/отсева снова общая для всех сетей.
  Также убрана стартовая перепроверка всех рабочих (`ProbeScheduler.EnsureStartupRecheckAsync`
  и вызовы из `MainActivity`/`Maintenance`): при включении приложение сразу показывает
  результат последней проверки из `nodes-working.json`, дальше — обычная фоновая
  перепроверка по расписанию (первый поиск новых — через обычный интервал, не на первом
  такте). Изменения 1.3.70–1.72 и 1.3.74 сохранены. `versionCode 10375`.
- **1.3.77 — без конфликта с другим VPN (21.12.2026):** Android разрешает один `VpnService`.
  `VpnStarter.IsOtherVpnActive` видит чужую VPN-сеть (транспорт VPN, чужой `OwnerUid`), но
  Happ исключает VieNLink из своего VPN, и его сеть `ConnectivityManager` не видна — слот
  при этом занят. Поэтому добавлен второй признак: `VieNLinkJavaBridge.openTun` /
  `TunnelService.OpenTun` при `Builder.Establish() == null` выставляют `tunDenied` →
  `TunnelService.LastTunDenied` (сбрасывается в `VpnStarter.StartForeground`, переживает
  `StopTunnel`). `RejectedBootCheckService` при чужом VPN или `LastTunDenied` не записывает
  попытку и не помечает серверы «не поднявшимися», откладывает автоподключение отсева на
  5 минут (один раз пишет «отложено: подключение VPN занято другим приложением»),
  `WaitForStateAsync` сразу выходит при отказе TUN; `_done` — только после полного цикла.
  `TunnelService` при `Establish() == null` показывает «Отключите другой VPN и повторите»
  и останавливает службу с уведомлением; `LastError` теперь
  переживает `StopTunnel` (сброс в `StartCore` и `ActionStop`) и виден в шапке главного
  экрана. `versionCode 10377`.
- **Ключ подписи Android сохранён и подтягивается сам (21.12.2026):**
  `%LOCALAPPDATA%\VieNLink\signing\` (`vienlink-android.jks`, alias `vienlink`, +
  `android-signing.pass`, SHA-256 `BD:E4:8B:2F:…:24:63:C7`) продублирован в
  **приватном** репозитории GitHub `VieNchikkk/VieNLink-signing-backup` (секреты в
  публичный `VieNLink` не попадают). `publish-android.ps1` берёт ключ из
  `%LOCALAPPDATA%\VieNLink\signing\`; если его там нет — из соседней папки
  `..\VieNLink-signing-backup\`, а если нет и её — сам скачивает из приватного
  репозитория через `gh` (или `git` с сохранённым входом, общий
  `build\signing-backup.ps1`) и кладёт в `%LOCALAPPDATA%\VieNLink\signing\`. Новый
  ключ молча не создаётся (только при явном `-Keystore`). На новом ПК пользователю
  нужно один раз выполнить `gh auth login` (или заранее клонировать бэкап рядом) —
  дальше `publish-android.ps1` работает сам. Проверено: без локального ключа и без
  соседнего клона сборка скачивает ключ из GitHub, хэши файлов совпадают, подпись
  `bde48b2f…`. Релизный ключ `2EFDB85C…` на этом ПК отсутствует; с этим бэкапом
  сборки ставятся поверх 1.3.70+ (включая 1.3.75–1.3.77), но не поверх старых
  релизов с GitHub.
- **Подпись Windows на другом ПК (21.12.2026):** старый сертификат CN=VieN
  (`2EFDB85C…`, им подписаны старые APK и setup.exe 1.3.69) утрачен — закрытого
  ключа на ПК нет (проверены хранилища, H:\VieNLink, диски, профиль). Создан новый
  самоподписанный сертификат CN=VieN (RSA 4096, Code Signing, до 21.12.2036;
  SHA-1 `BCA07B1E83B0B6D18F9EB59F19FE41453045425A`, SHA-256 `F06FDAE3…B1EAE`),
  PFX + пароль лежат в том же приватном репозитории (`vienlink-windows.pfx`,
  `windows-signing.pass`). `build\windows-signing.ps1` (через общий
  `build\signing-backup.ps1`) сам находит сертификат в `Cert:\CurrentUser\My` или
  берёт PFX из `%LOCALAPPDATA%\VieNLink\signing\`, соседнего клона бэкапа либо
  GitHub, импортирует в `CurrentUser\My` и пишет `build\signing.thumbprint`; так
  работают `publish-release.ps1` и `publish-installer.ps1`. Новый сертификат молча
  не создаётся. `publish-release.ps1` теперь берёт SDK из
  `%LOCALAPPDATA%\dotnet\dotnet.exe` (в PATH бывает только runtime без SDK), у
  `publish-installer.ps1` есть `-AllowRunning`. Проверено на чистом профиле (без
  сертификата, PFX и соседнего клона): сертификат скачан из GitHub,
  `release\VieNLink-1.3.77-setup.exe` и `VieNLink.exe` подписаны `CN=VieN`
  (`BCA07B1E…`, метка времени DigiCert); статус `UnknownError` — самоподписанный
  корень не в доверенных, как и у старых релизов. Windows-релиз 1.3.77 не
  публиковался (собран только setup.exe в `release\`).
- **Лимит списка серверов 1000 (21.12.2026):** `NodeLimits.DefaultMaxTotal` уменьшен с
  5000 до **1000** — и на ПК, и на Android (ТВ тоже 1000; ранее на ТВ было 1500). Схема
  настроек поднята до 5: `SettingsUpgrade` при миграции ограничивает `MaxTotalNodes` до 1000
  (на Android `SettingsStore` и так приводит к значению по умолчанию). `NodeLimits.Trim`
  при переполнении оставляет личные, рабочие/проверенные, не из медленных источников, с
  большим `OpenDomains`, затем самые свежие по `LastSeenUtc` — старые непроверенные
  вытесняются, при следующей загрузке источников приоритет у свежих серверов.
  `SelfTest` проверяет миграцию схемы 3→5 и 4→5.
- **ТВ-логика как на телефоне, только нужное для ТВ (21.12.2026):** `ProbeProfile` больше
  не занижает квоты/интервалы для ТВ (`MinWorking`/`MinWorkingPerService` 20/20, старт 150,
  перепроверка 20/такт, такт 1 мин, поиск 10/2 мин, обслуживание 30 мин);
  `NodeTester.MaxBatch` = 200 и на ТВ (ручная проверка 5 × 200 = 1000 — весь лимит),
  `Concurrency` на ТВ 12 (слабый CPU). Проверяются только Zona и YouTube (без
  Telegram/Discord/MTProto, полного списка доменов и веб-автопоиска); `NodesActivity` и
  `DescribeTestResult` на ТВ показывают только Zona/YouTube; в `SettingsActivity` скрыт
  переключатель MTProto; тексты на ТВ без Telegram/MTProto. Дополнительно на ТВ скрыты:
  секция Telegram-прокси и кнопка «Собрать Telegram-прокси» в `SourcesActivity`, метрики,
  фильтры и бейджи Telegram/Discord в `RejectedActivity`, Telegram-упоминания в `AboutActivity`
  и `RunDiscoveryAsync`; в `NodesActivity`/`DescribeTestResult` на ТВ убраны «макс. доменов»
  и «лучший открывает доменов» (на ТВ `OpenDomains` не считается).
- **Релиз 1.3.78 (21.12.2026):** собраны и опубликованы pre-release:
  `v1.3.78-beta` (Windows: `VieNLink-1.3.78-setup.exe` — SHA-256 `4C0C5A78…`,
  `VieNLink-1.3.78-win-x64.zip` — `96A20DFC…`, `SHA256SUMS.txt`),
  `v1.3.78-android` (`VieNLink-1.3.78-phone.apk` — `FC5C5B18…`, `.apk.sha256`),
  `v1.3.78-android-tv` (`VieNLink-1.3.78-tv-arm32.apk` — `C6FB6C56…`, `.apk.sha256`;
  ТВ-сборка пересобрана после скрытия Telegram-прокси/каналов и метрик отсева на ТВ,
  релиз и тег `v1.3.78-android-tv` обновлены на итоговый коммит).
  APK подписаны ключом `bde48b2f…`; Windows setup/exe — `CN=VieN` (`BCA07B1E…`).
  Установлено: ПК — setup.exe 1.3.78 в `H:\VieNLink` (тихая установка с `/DIR`,
  FileVersion 1.3.78.0, запущен `--minimized`), RMX5120 — phone APK 1.3.78
  (`versionCode 10378`, `adb install -r` поверх 1.3.77, данные сохранены,
  приложение запущено). ТВ-APK не устанавливался (устройство не подключено).
- **1.3.79 (Windows, 21.12.2026): «новых N» при проверке и разбор жалобы «нашлись, но не добавились».**
  В `TestSummary` добавлено `NewWorking`; `ProxyManager.TestWithApiAsync` считает новые рабочие
  (`wasWorking == false` и адрес открылся), `HiddenProbeService`, `RunTestAsync` и `IdleTest`
  показывают «(новых N)» в прогрессе партии, итоге и журнале. Разбор по логу 21.12 22:56–23:01
  и кэшу: `nodes-working.json` до и после — те же 69 рабочих (новых 0, удалённых 0);
  15/16 «открывших адрес» во второй партии и 24 из 25 в третьей — уже имевшиеся рабочие
  (перепроверка), все 756 непроверенных не открыли ни одного адреса и удалены; «TCP: проверено
  20 из 20, живых 20» — TCP-отсев третьей партии (хвост из 25 старых рабочих). «33 из 69 в
  списке» в шапке — 33 быстрых доступных (`fastCountable`, при ≥20 быстрых показываются только
  быстрые), а не все рабочие (их 69). Собрано и установлено на ПК `H:\VieNLink` (FileVersion
  1.3.79.0, запущен `--minimized`), опубликован `v1.3.79-beta` (setup.exe `3CCAF55C…`,
  win-x64.zip `21727990…`, `SHA256SUMS.txt`); Android остаётся 1.3.78.
- **1.3.80 (Windows, 21.12.2026): понятные итоги проверки.** В шапке
  «33 доступно из 69 серверов» (`HeaderNodesText`; ToolTip объясняет быстрые/доступные);
  в «Серверах» — «В списке: 69 · рабочих: 69 · быстрых доступно: 33 · из них свежих: N».
  Ход: «Партия: проверено 230 из 230 · открыли адрес 15 (новых 0, старых подтверждено 15)»;
  TCP-отсев подписан «TCP-отсев (проверка портов): 20 из 20, отвечают 20» и
  «TCP-отсев: 170 из 400 не отвечают, дальше проверяются 230». Итог партии: «из 400 серверов
  проверено 230 (170 отсеяно по TCP) · открыли адрес 15 (новых рабочих 0, старых
  подтверждено 15) · лучший открывает доменов 2» (`TestSummary.Tested`, `_lastTestSummary`).
  Итог «Проверить все серверы»: «Идёт проверка: 800 из 825 · новых рабочих 0 · удалено 756 ·
  рабочих в списке 69» → «Проверка завершена: проверено 825 из 825 · новых рабочих 0 ·
  удалено 756 · рабочих в списке 69». Собрано/установлено на ПК `H:\VieNLink` (1.3.80.0,
  `--minimized`), релиз `v1.3.80-beta` (setup.exe `FBB3EB52…`, win-x64.zip `DF2129AB…`).
- **1.3.81 (Windows, 21.12.2026): состав партии и расшифровка «доступно».** В заголовке
  проверки всех серверов — состав партии: «Проверка всех серверов (458 из 458: новых 0,
  рабочих 58)» (в `OnTestAllClick` считаются `batchWorking`/`batchNew`). В «Серверах»:
  «В списке: 268 серверов · рабочих: 64 · доступно быстрых: 31 · медленных: 10 · с провалом:
  23 · из них свежих: N». Разбор вопроса «почему 40 открыли адрес» (партия 23:42–23:44:
  58 серверов = только старые рабочие; после TCP 47; 40 открыли хотя бы один проверочный
  адрес — это подтверждение старых рабочих, новых 0; 7 провалились, провал подтверждён;
  «доступно 31» — быстрые без провала среди 64 рабочих: 41 без провала, из них 10 медленных
  >2000 мс). Собрано/установлено на ПК `H:\VieNLink` (1.3.81.0, `--minimized`), релиз
  `v1.3.81-beta` (setup.exe `2954B468…`, win-x64.zip `D8BD8901…`). Android остаётся 1.3.78.
- **1.3.82 (Windows, 21.12.2026): уточнения счётчиков.** Заголовок партии — «(800 из 1000:
  в партии новых 400, старых 0)»; итог проверки всех серверов — «… · рабочих в списке K
  (доступно D)»; в подсказках значков сервисов — «один сервер может входить в несколько
  значков, они не складываются». Проверка счётчиков по кэшу/журналу: щит = быстрые
  (`NodeSpeedPolicy.SlowDelayMs` 2000) рабочие без подтверждённого провала; значки сервисов —
  те же быстрые с отметкой сервиса (могут пересекаться); «из 1000» — все строки списка,
  включая непроверенные; новые рабочие текущей партии применяются сразу и входят в счётчики.
  Собрано/установлено на ПК `H:\VieNLink` (1.3.82.0), релиз `v1.3.82-beta` (setup.exe
  `44B31C6E…`, win-x64.zip `2371969C…`). Android остаётся 1.3.78.
- **1.3.83 (Windows, 21.12.2026): в шапке — число рабочих серверов.** Щит показывает
  `working` (все рабочие серверы в списке), подпись — «рабочих из {total} серверов»;
  значки сервисов (YouTube/Discord/Telegram/универсальный) считаются по всем рабочим с
  отметкой сервиса (каждый значок самостоятельный, не складывается). «Доступно быстрых»,
  «медленных», «с провалом» остались в «Серверах». На момент выпуска в кэше ПК: 95 рабочих
  из 1000 (905 непроверенных); среди рабочих YouTube 66, Telegram 83, Discord 58,
  универсальный 76. Собрано/установлено на ПК `H:\VieNLink` (1.3.83.0), релиз `v1.3.83-beta`
  (setup.exe `A9C33462…`, win-x64.zip `9138A0CD…`). Android остаётся 1.3.78.
- **1.3.84 (Windows, Android, Android TV, 21–22.12.2026): счётчик «подтверждено».** Щит в
  шапке (ПК и Android) — рабочие без подтверждённого провала, проверенные за окно свежести
  (5 мин Wi-Fi / 10 мин мобильная); значки сервисов — по подтверждённым. «Серверы»:
  «В списке: 1000 · рабочих: 95 · подтверждено сейчас: 66 (быстрых 56, медленных 10) ·
  с провалом: 29 · не проверялись за 5 мин: 13»; у Android — `HeaderSummary()`/`DetailedSummary()`,
  `DescribeTestResult` с «новых N». Квоты (`NodeStore.Summary`) и выбор не менялись.
  Разбор «почему стало много»: старый щит показывал 33 только быстрых доступных; 95 — все
  записи «Рабочих» (за сегодня проверками найдено 44 новых, 310 подтверждений старых),
  подтверждено 66–68, 29 с провалом, 13 старых (>5 мин, из них 11 старше суток). Собрано и
  установлено: ПК `H:\VieNLink` 1.3.84.0 (`--minimized`), RMX5120 1.3.84 (`versionCode 10384`).
  Релизы: `v1.3.84-beta` (setup.exe `64A5E635…`, win-x64.zip `04248CE9…`),
  `v1.3.84-android` (phone.apk `6B4C866A…`), `v1.3.84-android-tv` (tv-arm32.apk `ADD5F53D…`).
- **1.3.86 (Windows, Android, Android TV, 22.12.2026): работающий сервер не переключается.**
  Убраны автоматический возврат на «выбранный сервис»/«лучший» после проверок
  (ПК: `TryUpgradeToActiveServiceAsync` и вызов из `ApplyTestedNode`; Android/ТВ:
  `TunnelService.MaybeReturnToActiveService`, `SwitchWarmAsync`, вызов из `ProbeClient.Apply`).
  Health-check переключает только после **3 провалов подряд** (было 2): ПК
  `ProxyManager.TickHealthAsync`, Android `TunnelService.HealthTickAsync`. Ручные «Сменить
  сервер»/«Дальше» без изменений. Щит — все рабочие (стабильно, как 1.3.85), разбивка
  «подтверждено / с провалом / не проверялись» — в «Серверах». (1.3.85 собрана, но не
  публиковалась — заменена 1.3.86.) Установлено: ПК `H:\VieNLink` 1.3.86.0 (`--minimized`),
  RMX5120 1.3.86 (`versionCode 10386`). Релизы: `v1.3.86-beta` (setup.exe `49A940A4…`,
  win-x64.zip `5811D34C…`), `v1.3.86-android` (phone.apk `87842467…`),
  `v1.3.86-android-tv` (tv-arm32.apk `19DAB414…`).
- **Очистка GitHub (22.12.2026, по просьбе владельца):** удалены все старые релизы (117)
  и их теги; на GitHub и локально остались только `v1.3.86-beta`, `v1.3.86-android`,
  `v1.3.86-android-tv` (последняя версия 1.3.86). Обновлятор Android и Windows видит
  только актуальную 1.3.86.
- **Правило GitHub (с 22.12.2026):** хранить только последние **5 версий** (по номеру
  версии; одна версия = все её платформенные релизы/теги). Для ПК (Windows-релизы
  `v<версия>-beta`) — **не больше 3 последних версий**. При публикации новой версии более
  старые релизы и теги удалять (`gh release delete <tag> --yes --cleanup-tag`,
  `git push origin --delete <tag>`). Записано в `AGENTS.md` и `docs/VERSIONING.md`.
- **1.3.87 (Windows, Android, Android TV, 22.12.2026): точнее проверка и оценка звёзд.**
  `GooglevideoOk` и полный перебор доменов проверяют `https://redirector.googlevideo.com/generate_204`
  вместо корневого `googlevideo.com` (ПК `ProbeUrlForDomain`; Android `BuildFullProbes`).
  Повтор при полном провале — для любого сервера (ПК `TestWithApiAsync`, Android
  `NodeTester.TestBatchAsync`/`TestAsync`), таймаут повтора ≥5 с; на ПК «тяжёлые» домены
  (`googlevideo`, `discord`) перепроверяются с увеличенным таймаутом; Android
  `CountOpenDomainsAsync` — ≥5 с. Health-check: ПК — `VerificationUrls` (Cloudflare +
  сервис), Android — два адреса (Cloudflare и YouTube), жив при открытии любого; переключение
  после 3 провалов подряд. Штраф YouTube за `GooglevideoOk == false` убран (321 мс → 3 звезды;
  −1 только за измеренную задержку видео-CDN > 500 мс), в карточке ПК — `QualityNote`
  (причина снижения). `SelfTest parsers` обновлён. Установлено: ПК `H:\VieNLink` 1.3.87.0
  (`--minimized`), RMX5120 1.3.87 (`versionCode 10387`). Релизы: `v1.3.87-beta` (setup.exe
  `71300858…`, win-x64.zip `C0071943…`), `v1.3.87-android` (phone.apk `54EE067E…`),
  `v1.3.87-android-tv` (tv-arm32.apk `D7314289…`); старые релизы/теги 1.3.86 удалены
  с GitHub (осталась только 1.3.87).
- **1.3.88 (Windows, Android, Android TV, 22.12.2026): кнопка сервиса подключает сервер из
  счётчика.** Счётчик сервиса (Telegram и др.) считает все рабочие с доступом (включая не
  свежие/с провалом), а подключение требовало свежей проверки — при занятом `:probe`/скрытом
  ядре кнопка отвечала «нет проверенных». Добавлен `NodeStore.PickAnyForService` (Android) и
  fallback в `PickVerifiedAsync`, `MainActivity.ConnectServiceAsync`/`FindNodeForServiceAsync`,
  `TelegramActivity.ConnectTelegramViaNodeAsync`; на ПК — `FindNodeForServiceAsync` и
  `OnQuickServiceClick` берут любой рабочий с доступом к сервису. Установлено: ПК
  `H:\VieNLink` 1.3.88.0 (`--minimized`), RMX5120 1.3.88 (`versionCode 10388`); на
  `192.168.0.157:5555` — второй RMX5120 (TV-APK не подходит по ABI, не ставился). Релизы:
  `v1.3.88-beta` (setup.exe `64477668…`, win-x64.zip `844F6ED1…`), `v1.3.88-android`
  (phone.apk `0FEC8B82…`), `v1.3.88-android-tv` (tv-arm32.apk `0900AEBD…`); старые
  релизы/теги 1.3.87 удалены (на GitHub только 1.3.88).
- **1.3.89 (Android, 22.12.2026): смена сети Wi-Fi ↔ мобильная и интерфейс ядра.**
  Причина жалобы «после долгого Wi-Fi на мобильной сети серверы не работают»: в
  Java-платформе libbox (`VieNLinkJavaBridge.startDefaultInterfaceMonitor`) монитор
  интерфейса был заглушкой — один `refreshDefaultInterface` при старте ядра, без
  `NetworkCallback`; в `:probe` (`service == null`) интерфейс не передавался вовсе. В
  логах RMX5120 (1.3.88): после выключения Wi-Fi основной процесс сыпал
  `no available network interface` с 10:38 до 11:09, пока ядро не перезапустили. Второй
  дефект — `refreshDefaultInterface` брал первую сеть из `getAllNetworks()` с INTERNET
  вместо сети по умолчанию: на LTE в журнале `updated default interface wlan0, type cellular`.
  Третий — `TunnelService.HealthTickAsync`: если выбранный сервер не в `LoadedTags`, а
  запасных в конфиге нет, писал «выбранного сервера нет в конфиге, запасных нет» каждые
  90 с и не пересобирал конфиг (в логах 10:40–13:59).
  Исправлено: Java-мост регистрирует `NetworkCallback` (onAvailable/onLost/
  onCapabilitiesChanged) на все сети с INTERNET, выбирает физическую сеть по умолчанию
  или под нашим VPN (по транспорту) с приоритетом VALIDATED, шлёт интерфейс ядру только
  при изменении; контекст приложения передаётся из C# (`setContext`), поэтому монитор
  работает и в `:probe`. C#-платформа: `DefaultNetworkPicker` (общий выбор) и
  `DefaultNetworkCallback.OnCapabilitiesChanged`. Health-check пересобирает конфиг под
  выбранный сервер (`BuildTunnelConfig(preferWorking: false)` + `StartCore`).
  Проверено на RMX5120 (1.3.89, 10389): VPN на Wi-Fi → `sudo svc wifi disable` →
  через ~30 с основной процесс и `:probe` получили `ccmni2, index 16, type cellular`,
  трафик пошёл (`UnderlyingNetworks: [587]`, `cp.cloudflare.com` через VLESS), ошибок
  `no available network interface` нет; `svc wifi enable` → снова `wlan0`.
  Собрано/установлено: ПК `H:\VieNLink` 1.3.89.0 (`--minimized`), RMX5120 1.3.89
  (`versionCode 10389`, `adb install -r` поверх 1.3.88). Релизы: `v1.3.89-beta`
  (setup.exe `A82C6783…`, win-x64.zip `16DDFAD3…`), `v1.3.89-android` (phone.apk
  `26D9FD70…`), `v1.3.89-android-tv` (tv-arm32.apk `5BC1E1CB…`); на GitHub остались
  1.3.88 и 1.3.89 (лимит 5 версий / 3 Windows-релиза не превышен).
- **1.3.90 (Android, 22.12.2026): быстрое подключение и честный статус «Подключено».**
  Жалоба владельца: «долго сервер подключается, уже написано что подключился, а всё ещё
  некоторое время не работает». Причины по коду и логам 1.3.89: (1) `PickVerifiedAsync`
  на каждое нажатие кнопки сервиса запускал проверку до 8 серверов через `:probe`
  (5–10 с), даже когда свежий рабочий сервер уже был; (2) после запуска TUN статус
  «Подключено» выставлялся сразу, а health-check ждал 3 провала по 90 с (около 3 минут),
  прежде чем заменить неответивший сервер; (3) health-проверка не меняет статус/FailCount,
  поэтому пересборка конфига выбирала тот же мёртвый сервер по кругу.
  Сделано: `NodeStore.PickVerifiedAsync` при наличии свежего (`IsUsable`) сервера нужного
  сервиса выбирает его сразу без `:probe`; `TunnelService.IsConfirmed` — «Подключено»
  в шапке/уведомлении/виджете только после успешного `TestDelayAsync` через выбранный
  сервер (первый такт health через 1 с, было 10 с), до этого «Проверяю сервер…»;
  до подтверждения порог переключения 1 провал (таймаут 3 с), после подтверждения —
  прежние 3 провала по 90 с; провалившиеся в этой попытке запоминаются (`_triedTags`) и
  не выбираются повторно (`SwitchToLoadedNodeAsync`, `NodeFailover.Rank`,
  `NodeStore.BuildTunnelConfig(..., filter)`); при отсутствии новых — повтор через 10 с
  без перезапуска ядра. Тёплое переключение (`NotifyNodeSwitched` из `MainActivity`,
  `TelegramActivity`) тоже сбрасывает подтверждение и перепроверяется.
  Побочный эффект, найденный при проверке: health-check вмешивался в фоновую автопроверку
  отсева (`RejectedBootCheckService` поднимает VPN на серверах отсева) и пересобирал конфиг
  под выбранный сервер по кругу. Теперь `RejectedBootCheckService` помечает свой туннель
  `TunnelService.BeginTestTunnel()`/`EndTestTunnel()`, и health его не трогает
  (`_testTunnel` проверяется в `StartHealthMonitor`, `ScheduleHealthTick`, `HealthTickAsync`);
  пользовательские запуски (`MainActivity.StartWithConfig`, `TelegramActivity`,
  `RejectedActivity.StartPending`, `NotifyNodeSwitched`) снимают флаг.
  Проверено на RMX5120 (1.3.90, 10390): тап «Универсальный» → TUN поднят за ~1 с (без
  `:probe`), подтверждение через 1,5 с («Подключение подтверждено: IE 14CB3A»), шапка
  «Подключено», выход/трафик пошли; «сменить» → «Проверяю сервер…», неответившие серверы
  заменяются за ~7 с каждый (1/1), через ~16 с найден живой IE 14CB3A и снова
  «Подключено»; автопроверка отсева (4 сервера) проходит штатно, health её не перехватывает.
  Установлено: ПК `H:\VieNLink` 1.3.90.0 (`--minimized`), RMX5120 1.3.90 (10390, `adb install -r`
  поверх 1.3.89). Релизы: `v1.3.90-beta` (setup.exe `92E843DB…`, win-x64.zip `DD7A3184…`,
  SHA256SUMS.txt), `v1.3.90-android` (phone.apk `1887C923…`, `.apk.sha256`),
  `v1.3.90-android-tv` (tv-arm32.apk `A6F120A8…`, `.apk.sha256`); на GitHub 1.3.88–1.3.90.
- **Следующий шаг:** проверить на чистой установке (эмулятор/второй профиль) вшитые
  `seed.txt`/`sources-seed.json` (сразу рабочие с задержкой и проверенные источники);
  проверить «Отсев → Перепроверить всё» на доменных серверах (без `DNS query loopback`);
  для будущих сборок, устанавливаемых поверх старых релизных APK с GitHub, нужен
  ключ `2EFDB85C…` (или переустановка с новым ключом `BD:E4:8B:2F…`).

## Android 1.3.69: сеть, выбор сервера, итоги и отсев (19.12.2026)

- **DEF-69-01 (S2), `NetworkPresets.Detect`:** `GetAllNetworks()` отдаёт сначала
  `CELLULAR VALIDATED`, потом `WIFI VALIDATED`; код брал первую проверенную сеть, поэтому
  на Wi-Fi с зарегистрированной LTE приложение считало сеть мобильной
  (`NetworkProfile.IsMobile = true`, ключ `cell:25020`, «мобильная сеть · t2 Black»).
  Исправлено: проверенный Wi-Fi приоритетнее при любом порядке. На 1.3.69 экран TUN
  пишет «Wi-Fi · ключ «wifi» · сети: CELLULAR VALIDATED, …, WIFI VALIDATED».
- **DEF-69-02 (S2), `NodeAvailability.IsUsable`:** добавлено `node.FailCount <= 0`.
  Раньше сервер с подтверждённым провалом оставался «годным» до истечения окна свежести
  (на 1.3.68 из-за DEF-69-01 — 10 минут): «🇨🇭 Швейцария #1» получила
  `провал подтверждён — FailCount 1 (было 0)` в 05:49:55 и через 9 с была выбрана
  «лучшим сервером». Теперь не выбирается до нового успеха. В `SelfTest statuslogic`
  добавлена проверка; на 1.3.69 стартовая партия 47 → 44 живых, выбран сервер не из
  провалившихся.
- **DEF-69-03 (S3), `MainActivity.FindNodesAsync`:** итог ручной проверки теперь
  «…, перепроверено рабочих 15 (живых 14): рабочих 43 (+4)» вместо «рабочих 1: рабочих 43»
  (раньше в «рабочих» подставлялось число перепроверенных `recheck.Tested`).
- **DEF-69-04 (S3), прогресс:** при стадии «Подтверждаю провал…» шапка, строка фоновой
  проверки и `ProbeProgress.Describe` показывают `Stage` (например,
  «Партия 2 из 5: Подтверждаю провал: 1 из 6 (15 с)…»), а не застывшее «N из N».
- **DEF-69-05 (S3), `RejectedBootCheckService`:** первые 4 записи отсева выбираются по
  самой давней попытке (`NodeData.TriedAtUtc ?? DateTime.MinValue`), а не по
  `RejectedAtUtc` — иначе каждый запуск поднимал VPN к одним и тем же 4 мёртвым серверам
  (`@NamiraConfigs`, `VLESS-NL`, `AetrisVPN`, `SE B52F52` в 05:29 и 05:50). При проверке
  выяснилось, что одной сортировки мало: `RejectedNodeStore.Save` пересобирает `NodeData`
  из `item.Node`, поэтому в ветке провала нужно выставлять и `node.TriedAtUtc = UtcNow`
  (промежуточная сборка без этого снова брала те же 4 записи). В итоговой 1.3.69 проверено:
  запуск 06:18 — `Эстония #2`, `США #27`, `Бесплатный`, `US 10611B`; следующий запуск
  06:22–06:23 — уже `VLESS-US`, `US 3C5F7C`, `⚡15`, `VLESS-CA`. Текст «Что это» в
  `RejectedActivity` приведён к факту: автоочередь при запуске поднимает VPN (если он
  выключен), ручная «Перепроверить всё» идёт через `:probe` и VPN не трогает.
- **DEF-69-06 (S3), `RejectedActivity.Cancel` + `ProbeClient.StopCurrent()`:** «Отмена»
  в отсеве теперь гасит и `:probe` (раньше только прекращалось ожидание, процесс
  дорабатывал сервер и мог дописать `probe-results.json` после отмены; при перезапуске
  приложения результат мог примениться как оставшийся). Проверено на итоговой 1.3.69:
  06:20:03 «Отмена» при живом `:probe` → 06:20:04 `Процесс :probe завершён принудительно`,
  статус «Перепроверка отменена», фоновый поиск не приостановлен.
- **DEF-69-07 (S3), экран «Серверы → Проверить»:** `RunBatchesAsync` возвращал
  `last with { Tested = totalTested }` — проверено по всем партиям, а рабочие/сервисы/
  удалено только из последней; `NodesActivity` подменял `Stage` на «Партия N из 5» (стадия
  подтверждения терялась); после окончания итог на следующем такте (2 с) затирался
  `ProbeClient.ActivityText` последней партии («Проверено 200: рабочих 2»). Исправлено:
  суммы по всем партиям в `RunBatchesAsync`, стадия «Партия N из 5: Подтверждаю провал: …»
  в `NodesActivity`, удержание итога 20 с (`_resultUntilUtc`); `ProbeProgress.Describe`
  узнаёт «Подтверждаю» и с префиксом партии. Проверено на итоговой `EB6C3CFB…`
  (06:49:19–06:55:48): 5 партий (126/84/84/77/90 через `:probe`), сводки 50/3, 1/17, 3/6,
  1/3, 41/7 → на экране `Проверено 995: рабочих 96 (универс. 85, YouTube 52, Telegram 45,
  Discord 43), лучший открывает доменов 2, удалено 36` (96 = 50+1+3+1+41, 36 = 3+17+6+3+7),
  итог не затёрт фоновой партией; стадии `Партия 1 из 5: Подтверждаю провал: 1 из 12…` и
  `Партия 5 из 5: Подтверждаю провал: 9 из 10 (60 с)…` видны.
- **DEF-69-08 (S2), стартовая перепроверка и `OnPause`:** `MainActivity.OnResume` передавал
  в общую `EnsureStartupRecheckAsync` токен `_resumeCountersCts`, а `OnPause` (открыли
  «Серверы»/«Журнал», свернули) его отменял. В 06:29:01 стартовая партия 50 оборвалась,
  `:probe` 20459 остался жив, в журнале появилось «Старт: рабочие перепроверены — 0, живых 0»,
  `EndStartupGrace` закрылся, `_startupRecheckDone = 1`, на «Серверах» висело «Поиск серверов
  остановлен». Исправлено: `EnsureStartupRecheckAsync(CancellationToken.None)` из
  `MainActivity`; `RunAsync` при отмене вызывающим (не `_paused`) гасит `:probe`;
  `EnsureStartupRecheckAsync` не помечает перепроверку сделанной при отмене/`BusyError`/
  `StoppedError`. Проверено на `AD333137…`: «Серверы» открыты в 06:31:08.9 во время
  стартовой партии 47 → на экране «Проверяю серверы: 12 из 47 · рабочих 11» →
  «Проверено 47: рабочих 44»; журнал 06:32:38.944 `Старт: рабочие перепроверены — 47, живых 44`.
- **Проверено на RMX5120 (Android 17), 1.3.69:** ручная проверка целиком (5 партий, итог
  `Проверено 998 серверов за 5 партий, перепроверено рабочих 15 (живых 14): рабочих 43
  (+4)`, 06:10:52), стадии подтверждения в шапке, фоновая проверка при активном VPN туннель
  не рвёт, «Универсальный» / «Сменить сервер» / «Отключить» работают, `am force-stop` во
  время `:probe` не портит данные, все `adb install -r` 1.3.69 сохранили данные; определение
  сети проверено на Wi-Fi+LTE, только LTE (`cell:25020`) и снова Wi-Fi; ротация автообхода
  отсева — два запуска дали разные наборы; «Отмена» в отсеве гасит `:probe`; «Серверы»
  открываются во время стартовой перепроверки без её обрыва. Сборка: Android Debug —
  0 ошибок; `publish-android.ps1 -NoAot` — 0 ошибок; SelfTest `parsers`, `statuslogic`,
  `ranking`, `blacklist`, `providerpresets` — «ИТОГ: всё в порядке».
- **Наблюдения (не менялись):** OBS-1 — при применении партии с удалением серверов
  `SaveNodes` пишет весь пул (~5000 записей) и это даёт паузу 6–8 с с интенсивным GC
  (05:39:58→05:40:06, 06:02:38→06:02:47); без записи пула применение 0,4 с. OBS-2 — в итог
  «Проверено N» входят и серверы, отсеянные TCP-опросами до `:probe` (998 = 597 через
  `:probe` + 401 TCP-отсев). OBS-3 — автопроверка отсева при запуске поднимает настоящий
  VPN на ~12 с на сервер.
- **Релиз 1.3.69 опубликован (19.12.2026, коммит `fed0d2a`):**
  - Windows: https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.69-beta
    (`VieNLink-1.3.69-setup.exe` — SHA-256 `F217EC74CE82B838833F343A91704FEAF71B57A2593E80BE75D35E0054A72FFA`,
    `VieNLink-1.3.69-win-x64.zip` — `8ACD688382EF3EA390D9E65A512FA996BEF07E78A57CCCCBC7876973EB894C11`,
    `SHA256SUMS.txt`; подписи `CN=VieN` — Valid; exe `1.3.69-beta+fed0d2a`);
  - Android: https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.69-android
    (`VieNLink-1.3.69-phone.apk` — SHA-256 `EB6C3CFBFAA54EFE11213281DEAC85FA1D75B603B9E1F58994302BF45FB00B57`,
    `VieNLink-1.3.69-phone.apk.sha256`). Оба релиза — Pre-release.
- **Следующий шаг:** закрыть оставшиеся BLOCKED из 1.3.68 (чистая установка на рабочем
  устройстве/эмуляторе с ядром, реальная мобильная сеть для окна 10 мин, `UPD-*`, `SET-*`,
  `SRC-*`, `MT-*`, HLT-12/13/17/18/19, ADV-*); оптимизировать запись пула (OBS-1).

## Android 1.3.68: провалы доходят до отсева, счётчики на входе (19.12.2026)

- **Симптом:** на Android 1.3.67 при входе «рабочих серверов —», затем счётчик падал
  (например, 90 → 34, «−56»), а эти серверы не появлялись в «Отсеве» и навсегда застревали
  в «Рабочих» с `FailCount`, который сбрасывался.
- **Причина:** `NodeTester.TestBatchAsync` после подтверждения провалов
  (`ConfirmFailedWorkingAsync`, `FailCount++`) вызывал массовый откат
  `RestoreWorkingFromSnapshot` по условию «ни один рабочий в партии не открылся, а прямой
  интернет есть», возвращая `FailCount = 0/1`; на следующем такте (пауза 3 мин по
  `TriedAtUtc`) те же серверы снова проваливались, счётчик сбрасывался, до 5 не доходило.
  Вдобавок подтверждение многих серверов шло дольше 75 с и сторож `:probe` убивал процесс
  («Проверка не двигается 75 с»), а в `summary.Working` при откате попадало
  `workingBefore + working` (ложное «рабочих 10 из 10»).
- **Исправлено (`NodeTester.cs`, `ProbeService.cs`, `ProbeClient.cs`, `NodeStore.cs`,
  `MainActivity.cs`):**
  - откат оставлен только при отсутствии прямого интернета или при отказе прямого выхода
    `direct` пробного ядра (`ProbeCoreWorksAsync` через Clash API `/proxies/direct/delay`),
    и только когда не открылась вся партия; подтверждённые провалы сохраняются, `FailCount`
    растёт до 5, при последнем успехе старше 60 мин сервер становится `Dead` и уходит в
    «Отсев» (`DropDeadNodes`);
  - во время подтверждения пишется прогресс (heartbeat каждые 15 с и после каждого сервера),
    сторож `:probe` (75 с) и основной процесс (100 с без изменения прогресса) не обрывают
    проверку; ожидание результата в основном процессе поднято до 30 минут;
  - `NodeStore.EnsureLoaded` читает `nodes-working.json` до источников и общего кэша и сразу
    поднимает `EarlySnapshotPublished`; `MainActivity` по событию обновляет шапку, не
    дожидаясь разбора кэша и такта 3 с.
- **Проверка на RMX5120 (Android 17), итог:** детальный прогон по `docs/qa-plan.md` —
  `docs/qa-runs/2026-12-19-1.3.68.md`. Итоговый APK: `release\VieNLink-1.3.68-phone.apk`
  (SHA-256 `237ADBE66C5316664D67B0785AF564958C0270CC29B942D69C39CADD35B73959`, подпись
  `2efdb85c…`), Release и Debug — 0 ошибок (92 предупреждения), установлен поверх 1.3.67 и
  затем поверх промежуточных 1.3.68 с сохранением данных (64 источника, ~5000 серверов,
  отсев 82). Холодный старт: 1154 мс, число рабочих из `nodes-working.json` в шапке ≤ 3 с.
  Стартовые и фоновые партии: `FailCount` 1→5 без сбросов, 5-й провал + успех > 60 мин →
  «В отсев», длинные подтверждения (до 244 с) доходят до итога без сторожа 75 с; сводки
  согласованы (напр., 37 из 39, удалено 0, с провалом 2); авиарежим — откат и «Нет сети:
  статусы серверов не изменены.»; подключение/отключение VPN, «Отсев» (фильтр, «Вернуть»,
  «Перепроверить всё»), журнал по категориям, «О программе» — проверены.
- **Найдено и исправлено в ходе прогона (в этом же APK):** `ProbeClient.Apply` завышал
  «рабочих» и показывал противоречивую сводку (S2); «Перепроверить всё» в «Отсеве» молча
  ничего не делала после «Остановить поиск» (S3); отмена перепроверки отсева показывала
  «Перепроверено N» вместо «Перепроверка отменена» (S3). Дополнительно по проверке серверов:
  прогресс «рабочих/живых» считал только новые серверы (при перепроверке рабочих —
  «живых 0»), итог «новых N» занижался после промежуточного применения, `:probe` при откате
  писал «рабочих 0 из N», «Нет сети…» не попадало в журнал, отмена подтверждения могла
  засчитать провал, индивидуальный таймаут 50 с на подсчёте доменов мог уронить всю партию,
  «Перепроверить всё» конкурировала с фоновым планировщиком. Всё исправлено и проверено на
  итоговом APK `237ADBE6…`: при старте «Проверяю серверы: 39 из 39 · рабочих 36» (раньше
  было бы «рабочих 0»), сводка «37 из 39, удалено 0, с провалом 2»; ручная перепроверка
  отсева, запущенная во время стартовой партии, дождалась её и начала проверку сервера
  сразу после итога (без пропуска), «Отмена» → «Перепроверка отменена»; в авиарежиме
  `:probe` — «Отдельный процесс: рабочих 1 из 10», в журнале «Нет сети: статусы серверов
  не изменены.», откат без потерь; `SelfTest statuslogic` — в порядке.
- **Ограничения прогона:** `SelfTest` и рабочий стол делят `%LOCALAPPDATA%\VieNLink` и
  системный прокси, а ПК-клиент запущен с правами администратора — его нельзя остановить из
  пользовательской консоли. При активном прокси ПК `statuslogic`/`connectflow` падали; после
  временного `ProxyEnable=0` — `statuslogic` 7/7 OK, `connectflow` 2/2 OK, `mtprotocheck 10`
  OK, `hiddenprobe 3` OK, `liveness 20` OK. `probe 8` — FAIL (0 из 8) при одновременно идущей
  скрытой проверке ПК и общем кэше; после прогона прокси восстановлен (127.0.0.1:20800).
  `SHA256SUMS.txt` в `release/` переписан на актуальный APK (был от 1.3.67).
- **Следующий шаг:** повторить `probe` (и при возможности `liveness 20`) при остановленном
  ПК-клиенте и чистом профиле данных SelfTest; закрыть BLD-05 и SMK-01 (чистая установка),
  затем BLOCKED-пункты P1 из отчёта (VPN, SRC, UPD, SET, MT, HLT-12/13/15/17/18/19, ADV).

## Android 1.3.65: стратегии ПК/zapret в TUN-обходе (16.12.2026)

- В `StreamFragmentMode`/`TlsFragmentForwarder.Strategies` добавлены пользовательские
  TCP-аналоги стратегий ПК: «Только QUIC-фейк» (`None`), `Split2` (`split2 pos=2`),
  `SplitSniExt` (`split2 sniext`), `DisorderMid` (`disorder 1,midsld`),
  `MultiSplitExt`/`MultiDisorderExt` (`multisplit`/`multidisorder 1,sniext+1`),
  `MultiDisorder2/4/8` (TTL 2/4/8). Всего в списке Android теперь 36 стратегий; они
  участвуют в ручном выборе и трёхэтапном автоподборе.
- Сырые пакетные режимы ПК (`ipfrag`, `hopbyhop`, `destopt`, `synack`, `syndata`, `rst`,
  `rstack`, `tamper`, составные `fake+split` через badseq/MD5 в одном пакете) на Android
  без root невозможны: TUN-форвардер работает через обычные TCP-сокеты.
- Сборка: `publish-android.ps1 -NoAot` → `release\VieNLink-1.3.65-phone.apk`; установлена
  поверх 1.3.64, в списке TUN видны новые стратегии.

## Android 1.3.64: TUN-обход — три слота стратегий (16.12.2026)

- **Страница / превью / видео теперь подбираются и применяются отдельно.** В
  `TlsFragmentForwarder` добавлен третий слот `previewMode` (`TlsHello.PreviewDomains`:
  `ytimg.com`, `ggpht.com`, `googleusercontent.com`); `PlanFor` сначала проверяет превью-хосты,
  затем видео-хосты, иначе страница. `previewMode=None` означает «как для страниц».
- `AndroidSettings`: `TunBypassPreviewStrategyWifi/Mobile`, `BypassPreset.Preview`;
  `NetworkPresets`: `GetPreview/SetPreview/ResolvePreview`, превью в `NetworkSnapshot.Describe`.
  `ProviderPreset`/`ProviderPresetStore`: поле `Preview`, перегрузки `RecordChoice/RecordSuccess/
  RecordVideo` с превью, проверка в `TryParseRemote` и `SameContent`.
- `StrategyAutotune`/`BypassAutotune`: три этапа — страница (HTML + API), превью (`i.ytimg.com`),
  видео (`googlevideo.com`), три независимых результата и сохранение трёх стратегий в пресет
  сети. `BypassAutotuneOutcome.Strong` = страница с API + превью; `Summary` показывает каждый слот.
  `TunnelService.StartBypass` передаёт в форвардер все три режима; фоновый автоподбор обновляет
  каждый слот отдельно и перезапускает обход при изменении любого из них.
- `BypassActivity`: добавлен селектор «Стратегия для превью», три строки в «Что применяется»,
  отдельная строка «Превью» в итоге подбора; ручной выбор любого слота пишется в базу как manual.
- Сборка/установка: `build\publish-android.ps1 -NoAot` → `release\VieNLink-1.3.64-phone.apk`
  (43,2 МБ, versionCode 10364), установлен поверх 1.3.63 с сохранением данных. Debug-сборка и
  Release — 0 ошибок. Живой прогон «Первая рабочая» на LTE t2 Black: страница OOB 2/2
  (HTML+API), превью — все 26 стратегий 0/1 (оператор режет i.ytimg.com), видео OOB —
  медиасервер отвечает; TUN поднялся со всеми слотами одновременно.

## Android: серверы на входе и быстрая перепроверка (16.12.2026)

- На входе в приложение счётчики показывали 0, пока `:probe` не перепроверит рабочих:
  после долгого простоя `NodeAvailability.IsCountable` отбрасывал рабочих старше часа,
  а полный кэш читался целиком до публикации снимка.
- Исправлено: `VieNLinkApp` запускает `NodeStore.EnsureLoaded` в фоне до первого кадра;
  `NodeStore.EnsureLoaded` читает `nodes-working.json` первым и сразу публикует его в `_snapshot`
  (шапка в `RefreshHeader` обновляет счётчики даже до `IsLoaded`). На время стартовой
  перепроверки (не дольше 120 с) `NodeStore.IsCountableNow` показывает ранее рабочих без
  ограничения «час», затем `ProbeScheduler.EnsureStartupRecheckAsync` снимает окно
  (`NodeStore.EndStartupGrace`) — остаются подтверждённые и не старше часа. Условия
  `FailCount == 0`, наличие успеха и «только мои» сохранены; `PickForService`/`BestVerified`/
  `DetailedSummary` используют то же правило, чтобы значки и кнопки не расходились.
- Проверка: `dotnet build VieNLink.Android\VieNLink.Android.csproj -c Debug` (локальный SDK) —
  0 ошибок (89 платформенных предупреждений, как раньше); `SelfTest statuslogic` — всё в порядке.
- Собрана и установлена на RMX5120 **1.3.62** (`release\VieNLink-1.3.62-phone.apk`, 43,2 МБ,
  SHA-256 `7521D7B1…`, versionCode 10362). Старая 1.3.61 удалена: release-ключа с этой машины
  нет, APK подписан новым ключом `%LOCALAPPDATA%\VieNLink\signing\vienlink-android.jks`
  (SHA-256 сертификата `bde48b2f…`), данные старой установки сброшены. Приложение запущено.
- **Данные с ПК перенесены на телефон (16.12.2026):** 45 источников (`sources.dat` ПК
  расшифрован DPAPI → plaintext `sources.json` → на телефоне зашифрован Keystore),
  91 рабочий VPN-сервер (`nodes-working.json`, в шапке 61 быстрый/доступный, стартовая
  перепроверка идёт в :probe) и 1318 MTProto из `mtproto.json` (28 рабочих, 500 нерабочих
  после лимита). Перенос сделан через временную debuggable-сборку с тем же release-ключом
  (`run-as`), затем поверх установлена обычная Release 1.3.62 (данные сохранились).
- **MTProto — исправлено (16.12.2026):** раньше `MtProtoProbe` проверял только
  FakeTLS + obfuscated2 + `req_pq_multi` → `resPQ`, а Telegram после этого делает полный
  DH-хендшейк и шлёт зашифрованный `ping` к DC2, поэтому слабые/нерабочие прокси у нас
  считались рабочими. Теперь `MtProtoProbe` выполняет полный хендшейк
  (`req_pq_multi` → факторизация `pq` → RSA `req_DH_params` → AES-IGE `server_DH_params_ok`
  → `client_DH_inner_data` → `set_client_DH_params` → `dh_gen_ok` с проверкой
  `new_nonce_hash1`) и зашифрованный MTProto v2 `ping` → расшифровка `pong` (таймаут 12 с).
  Проверено: `SelfTest statuslogic` — всё в порядке, `SelfTest mtprotocheck 10` — 7/10
  живых, 3 отсеяны; Android 1.3.63 установлен на RMX5120, на телефоне проверка 40 прокси
  дала 19 живых (ложные «рабочие» отсеяны). APK: `release\VieNLink-1.3.63-phone.apk`,
  SHA-256 `8F874251…`.
- Дальше: проверить на телефоне холодный старт после простоя (на входе рабочие из кэша,
  затем «Проверяю серверы…» в :probe и обновление счётчиков по ходу партии).

## Проверка туннелирования ПК (16.12.2026)

- Сборка Release (`VieNLink`, `VieNLink.SelfTest`) — 0 ошибок; `SelfTest checkconfigs` —
  все 23 варианта конфига (системный прокси, TUN, TUN-обход, протоколы) проходят `sing-box check`.
- **Исправлено:** `SelfTest hiddenprobe` читал основной `nodes.json` (там все сервера `Unknown`)
  и говорил «в кэше нет рабочих узлов». Теперь читает `AppPaths.WorkingNodesPath`
  (`nodes-working.json`, его пишет `NodeCacheWriter`); `hiddenprobe 5` → 5/5 рабочих, 279 мс.
- Живой тест на ПК (запущена старая сборка `H:\VieNLink\VieNLink.exe` от 30.11):
  «Подключить» → `sing-box` mixed 20800, `ProxyEnable=1`, `ProxyServer=127.0.0.1:20800`,
  узел «Бесплатный» (vless). **Но** внешний `curl --proxy 127.0.0.1:20800` (YouTube, t.me,
  Cloudflare) получает CONNECT 200 и падает за ~0,1 с с HTTP 000; в журнале `sing-box ERROR:
  connection upload handshake: … forcibly closed by the remote host`. Приложение при этом
  считает подключение живым (провала проверки в журнале нет). Причина не разобрана —
  проверить на сборке из текущих исходников и на других узлах.
- TUN-режим вживую не проверялся (нужны права админа; `wintun.net` доступен, HTTP 200).
- Мелочь: `dotnet` в PATH — рантайм без SDK; сборка через `%LOCALAPPDATA%\dotnet\dotnet.exe`.

## 1.3.62: блок поддержки Boosty восстановлен (16.12.2026)

- На телефоне владельца стоит **1.3.61** (versionCode 10361, `com.vienlink.app`, подпись
  release, SHA-256 сертификата `2efdb85c…`), а в `main` была 1.3.59: релизы 1.3.60/1.3.61
  опубликованы 30.11.2026 из кода, который в репозиторий не попал. В них была карточка
  поддержки Boosty.
- Сверка `VieNLink-1.3.61-phone.apk` с репозиторием: сборки из
  `lib/arm64-v8a/libassembly-store.so` распакованы (XALZ/LZ4), `VieNLink.Android.dll`
  декомпилирован `ilspycmd`; строкам всех сборок искали пару в исходниках — других
  отличий, кроме Boosty и номера версии, нет (в `VieNLink.Core` всё совпало).
- Восстановлено в репозитории: `AboutActivity.cs` (блок «Проект» и раздел «Поддержка»
  с кнопкой «Поддержать на Boosty», `ic_star`), `MainActivity.Pages.cs` (карточка
  «Проект любительский и бесплатный» с кнопкой «Boosty» в начале `BuildConnectionPage`,
  `OpenBoosty`), ПК: `MainWindow.xaml` (блок «О проекте» в «Общих») и `OnBoostyClick`
  в `MainWindow.Settings.cs`. Ссылка `https://boosty.to/vienchik`.
- Тексты Android — дословно из IL. ПК-тексты составлены из Android-формулировок:
  exe собран `PublishSingleFile` + `EnableCompressionInSingleFile`, строки в нём сжаты
  и без запуска не читаются (разбор bundle-заголовка не сошёлся, `ilspycmd` по нему не идёт).
- `build/Version.props` → **1.3.62 / 10362**, потому что 10361 уже установлен на телефоне:
  откат versionCode Android не ставит.
- **Блокер для установки на телефон:** release-ключа подписи на этой машине нет
  (`%LOCALAPPDATA%\VieNLink\signing\vienlink-android.jks` отсутствует, `publish-android.ps1`
  создаст новый). APK с новым ключом встанет поверх 1.3.61 только после удаления старого
  приложения (настройки и серверы пропадут). Решение за владельцем: найти бэкап ключа
  или удалить 1.3.61.
- **Грабли среды (исправлено):** `build\*.ps1` были в UTF-8 без BOM — PowerShell 5.1 на
  русской локали читал их как cp1251 и падал при разборе (`clean.ps1`). Всем 9 скриптам
  добавлен BOM; `clean.ps1 -DryRun` теперь проходит.
- **Дальше:** собрать APK 1.3.62 (`build\publish-android.ps1`), решить вопрос с ключом
  подписи, проверить карточку Boosty на телефоне; при желании привести ПК-тексты к 1.3.61,
  если найдётся исходник Windows-сборки.

## Магазинные сборки удалены, заморозка снята (16.12.2026)

- По прямой просьбе владельца магазины больше не понадобятся, поэтому удалены все магазинные
  варианты: `build/publish-store.ps1`, папка `store/` (иконка, фичеграфика, скриншоты,
  тексты карточки), `VieNLink.Android/StoreBuildInfo.cs`, overlay `Store/SideloadManifest.xml`,
  `docs/store-listing.md`, `docs/store-publication.md`, `docs/rustore-moderation.md`.
- В коде: `REQUEST_INSTALL_PACKAGES` перенесён в основной `AndroidManifest.xml`;
  `TvManifest.xml` — в корень проекта (папки `Store/` больше нет); из
  `VieNLink.Android.csproj` убраны свойство `StoreBuild` и константа `STORE_BUILD`;
  из `UpdateCenter` и `SettingsActivity` — ветки `StoreBuildInfo`; из `AndroidUpdate` —
  фильтр `-store`. Осталась одна сборка Android: сайдлоад-APK (`build\publish-android.ps1`)
  с самообновлением с GitHub.
- Заморозка от 25.11.2026 снята — проект развивается обычным порядком.

### Среда разработки (16.12.2026, эта машина)

- **.NET SDK 10.0.405** — `%LOCALAPPDATA%\dotnet` (пользовательская установка, без админа).
- **JDK 17** (Temurin 17.0.21.1) — `%LOCALAPPDATA%\jdk17`.
- **Android SDK** — `%LOCALAPPDATA%\android-sdk`: `cmdline-tools`, `platform-tools`,
  `platforms;android-36`, `build-tools;36.0.0`. Ставили через `sdkmanager`, потому что
  таргет `-t:InstallAndroidDependencies` падает с `XARAT7001 NullReferenceException`.
- **NDK 28.2.13676358** — `%LOCALAPPDATA%\android-sdk\ndk\28.2.13676358`.
- **Go 1.27.5** — `%LOCALAPPDATA%\go-sdk`; `gomobile` — `%USERPROFILE%\go\bin`.
  В РФ `sum.golang.org` недоступен: ставить с `GOPROXY=https://goproxy.cn` и `GOSUMDB=off`.
- В пользовательский `PATH` добавлены `dotnet`, `jdk17\bin`, `android-sdk\platform-tools`,
  `go-sdk\bin`, `%USERPROFILE%\go\bin`; заданы `JAVA_HOME`, `ANDROID_HOME`, `ANDROID_SDK_ROOT`.
- **`Libs\libbox.aar` пересобран** (35,4 МБ, arm64-v8a) из `SagerNet/sing-box` v1.14.4
  командой из `docs/android-design.md` §15 — размер совпал с прежним.
- **Проверено:** `VieNLink.csproj` — 0 ошибок и 0 предупреждений; Android Debug — 0 ошибок
  (89 предупреждений `CA1416`/`CA1422`/`XA4301` — платформенные, прежние); `SelfTest parsers`
  и `statuslogic` — «всё в порядке». Debug-APK 76,9 МБ, `REQUEST_INSTALL_PACKAGES` в манифесте.

## «Сервер рабочий, а сервисы не работают» (27.11.2026)

- **Android.** На телефоне (1.3.58, Android 16, строгий Private DNS `dns.google`) сервер
  был живой (Clash API: Cloudflare 2,3 с, YouTube 1,3 с), но в VPN не резолвились имена:
  `ping cp.cloudflare.com` → `unknown host`, YouTube не открывал соединений, VPN-сеть
  висела с `PrivateDnsBroken`. Выключение Private DNS сразу восстановило резолв, YouTube
  загрузился; включение обратно — Android перепроверил DoT через туннель, и всё работало.
  Причина: Android проверяет частный DNS один раз при создании VPN-сети; проверка VieNLink
  идёт в `:probe` вне VPN и сломанный DNS не видит.
- **Что сделано:** `TunnelService.StartPrivateDnsMonitor` — раз в 90 с смотрит
  `IsPrivateDnsActive` + `ValidatedPrivateDnsAddresses` (строка `LinkProperties`,
  Android 14+), при неподтверждённом строгом DNS и живом выбранном сервере перезапускает
  службу (новая VPN-сеть → новая проверка DoT). Не чаще 2 раз за сессию и раза в 10 минут;
  `_privateDnsSelfRestart` не сбрасывает счётчик при своём же перезапуске.
- **ПК.** Сервер был живой (`t.me` через узел 436 мс, YouTube 243 мс), но включён режим
  «только сайты из списка», а в списке были лишь `www.youtube.com` и `discord.com`:
  Telegram и видео-CDН YouTube шли `direct` и не открывались. Кнопки сервисов теперь
  добавляют полный набор доменов сервиса в список (YouTube — `YouTubeProxyDomains`,
  Telegram — t.me/telegram.org/CDN, Discord — discordapp/CDN); `ProbeUrlsForService`
  для YouTube проверяет ещё `redirector.googlevideo.com`.
- **Сборка:** `dotnet build VieNLink.slnx` (Android — через локальный SDK) — 0 ошибок;
  `SelfTest parsers`, `checkconfigs`, `statuslogic` — в порядке.
- **Опубликовано 27.11.2026:** `v1.3.59-beta` (Windows: `setup.exe` 97 934 968 байт,
  SHA-256 `1F6E3590…`; ZIP 106 507 680, SHA-256 `535410C8…`; `SHA256SUMS.txt`) и
  `v1.3.59-android` (`VieNLink-1.3.59-phone.apk` 45 254 305, versionCode 10359,
  SHA-256 `1126BF5A…`, + `.apk.sha256`), оба pre-release, теги на коммите `bd90729`.
  ТВ не пересобирали (ритм — раз в ~5 патчей), магазинные сборки не собираются (заморозка).
- **Дальше:** если тема повторится — проверить на телефоне `dumpsys connectivity`
  (`InterfaceName: tun0`, `ValidatedPrivateDnsAddresses`), а на ПК —
  `runtime\sing-box-config.json` (`route.rules`: какие домены идут в `proxy`, а какие
  в `direct`). Telegram Desktop на ПК системный прокси не использует: нужен TUN-режим
  или собственный прокси `127.0.0.1:20800`.

## 1.3.58 — правки по списку владельца, замеры и релиз (26.11.2026)

**Опубликовано 26.11.2026:** `v1.3.58-beta` (Windows: `setup.exe` 93,4 МБ,
SHA-256 `D86CCF19…`, + `SHA256SUMS.txt`) и `v1.3.58-android`
(`VieNLink-1.3.58-phone.apk` 43,2 МБ, SHA-256 `65EC50C4…`, + `.apk.sha256`),
оба pre-release, ссылки проверены head-запросами — HTTP 200 и правильные размеры
(97 935 840 и 45 250 209 байт). Исходники запушены — коммит `8d953e7` (ветка `main`),
теги на нём. ТВ не пересобирали — по ритму раз в ~5 патчей (последняя 1.3.55).
Версия 1.3.57 собиралась локально и в релиз не попала.

- **Порядок в `ProbeClient`:** прошлый `:probe` гасится и ожидается до 3 с, затем удаляются
  `probe-results/progress/live`. Результаты применяются по `Id` к актуальному снимку
  (`NodeStore.IndexById`), поэтому `Merge` во время партии больше не «съедает» успехи.
  `ApplyPendingResults` применяет файл только свежее 60 минут (`SavedAtUtc`; старые файлы —
  по времени файла).
- **Выбор сервера:** `MainActivity.StartForService` вызывает `NodeStore.Select(node)` до
  ветвления warm/cold. `NodeStore.Select` пишет `selected-node.json` в фоне (очередь
  pending/running), `PersistenceSuppressed` отключает запись на время автопроверки отсева.
- **Ручной сервер:** `NodeStore.AddManual` ставит `IsMine = true`.
- **Отсев:** `RejectedActivity` возвращает сервер только при реальных байтах
  (`_downBytes + _upBytes > 0`, поток Clash слушается всегда), `RejectedBootCheckService` —
  партия 4 сервера, запрос через туннель (`ClashApiClient.TestDelayAsync`), `_done`
  ставится после проверок, `selected-node.json` не трогается.
- **Оптимизации:** `NetworkProbe` — один `HttpClient` на направление, `LookupExitAsync`
  отдаёт кэш и не ходит в сеть до его истечения (5 мин), клиенты сбрасываются в
  `Invalidate`; шапка Android (`SetText`/`SetTextColor`/`SetVisibility`) и плашка обхода
  обновляются только при изменении; `ProbeService` пишет прогресс/live не чаще раза в
  секунду, `ProbeClient` читает файл прогресса только при изменении метки времени.
- **ПК «Источники»:** колонка «Пинг» = `NodeSourceStats.MedianDelayBySource` (медиана по
  проверенным, минимум 3 замера). `NodeLimits.Trim` при обрезке до лимита ставит серверы
  источников с медианой ≥1500 мс после остальных (`TrimBadSourceMedianMs`), неизвестная
  медиана не наказывается. Проверено скриншотом: в колонке 45 / 92 / 2243 мс.
- **Тексты:** подсказка авто-перепроверки отсева на ПК — «раз в 6 часов, только записи, не
  проверявшиеся дольше 6 часов»; комментарии в `MainWindow.IdleTest.cs` приведены к факту.
- **SelfTest:** ожидания `statuslogic` обновлены под правило «непроверенный получает второй
  шанс» (`NodeHealth.UnverifiedFailures = 2`); добавлены проверки медианы источника и
  обрезки списка по плохой медиане.
- **Сборки:** APK `release\VieNLink-1.3.58-phone.apk` (43,2 МБ, SHA-256
  `65EC50C4EFC171F2F21C26E18FD522AC6490C174603B08547F5D99E569D76A95`) установлен на
  RMX5120; `release\VieNLink-1.3.58-setup.exe` (93,4 МБ) установлен на ПК (1.3.58-beta),
  приложение запускается, системный прокси после проверок выключен.
- **Android: подбор и QUIC на главном экране.** В карточке «Обход блокировок без сервера»
  рядом с «Использовать обход» — кнопка «Подобрать стратегию» (быстрый перебор; пока идёт —
  «Остановить подбор») и галочка «Блокировать QUIC (UDP/443)» с короткой подсказкой, что
  пробовать при проблемах с видео. Логика перебора вынесена в `BypassAutotune` и общая
  с экраном TUN (там остался и подробный «Подобрать лучшую»). Проверено на RMX5120:
  кнопка показывает ход («Страница YouTube: первая рабочая «OOB» — 2/3 … · 93 КБ/с»),
  отмена возвращает «Подбор остановлен», галочка переключается и возвращается к пресету
  сети (для Wi-Fi «Lena11» — снята, QUIC через релей).
- **ПК: действия подключения — под шапкой и компактнее.** «Сменить сервер», «Поделиться»,
  «Отключить» (и «Отменить» во время операции) вынесены из шапки в отдельную полосу под
  ней, значки 13 px, шрифт 11,5, отступы 9,3. В шапке остались состояние подключения
  и карточка сервера. Проверено скриншотом подключённого состояния.
- **ПК: показатели сверены с кэшем.** 4895 = 75 рабочих + 4820 непроверенных; щит 52 —
  ровно быстрые доступные из 60 (медленнее 2000 мс отброшены), значки 35/30/37/48 — те же
  быстрые по сервисам (совпали до единицы). Строка «Проверено 15 из 15: рабочих 13» была
  ходом партии — теперь «Партия: 15 из 15 · открыли адрес 13», после партии — «Фон: партия
  15 · открыли адрес 13 · доступных в шапке 52». На вкладке «Серверы» «свежих» больше не
  может быть больше «доступных» («из них свежих» считается по показанным).
- **Автоповорот на телефоне — не приложение.** Проверено на RMX5120: `accelerometer_rotation`
  приложение не пишет (в коде нет обращений к `Settings.System`); запуск с иконки при
  выключенном системном автоповороте оставляет его выключенным. `requestedOrientation`
  у `MainActivity` — `SCREEN_ORIENTATION_PORTRAIT` (`sw360dp`, `w360dp h785dp`), при
  принудительном системном ландшафте экран остался `ROTATION_0`. Планшет по дизайну
  получает `FullSensor`, ТВ — `Landscape`. Системный тумблер автоповорота живёт своей
  жизнью (его включает ОС/другие приложения; даже `monkey` в проверке включал его).
  **Добавлена диагностика и страховка:** ориентация повторно запрашивается в `OnResume`;
  в журнал пишется значение `accelerometer_rotation` при старте приложения, при открытии
  системного установщика APK, после установки обновления и при изменении настройки на ходу
  (`Поворот (...)`). По этим строкам после следующего обновления видно, на каком шаге
  системный тумблер включился — приложение его не меняет.

### Замеры ресурсов (26.11.2026)

Окно 60 с на режим. Телефон RMX5120 (Android 16, Wi-Fi «Lena11»), UID 10402; ПК —
12 логических ядер, установленная 1.3.57.

| Телефон | CPU main | CPU `:probe` | PSS main | PSS `:probe` | Wi-Fi ↓/↑ за 60 с |
|---|---|---|---|---|---|
| простой (авто выкл.) | 0,8 % | — | 465 МБ | — | 61 / 84 КБ |
| фоновая проверка | 1,2 % | 5,6 % | 447 МБ | 90 МБ | 270 / 406 КБ |
| TUN-обход + видео (QUIC через релей) | 12,0 % | — | 503 МБ | — | 12,4 МБ / 309 КБ |

| ПК | CPU | RAM | запись/чтение за 60 с | сеть ↓/↑ за 60 с |
|---|---|---|---|---|
| простой (`AutomationPaused`) | 0 % | 389 МБ | 0 / 0 КБ | 186 / 362 КБ |
| фоновая проверка | VieNLink 0,3 %, sing-box 0,2 % | 430 / 56 МБ | 16,0 / 7,9 МБ | 2,37 / 1,68 МБ |
| видео через прокси-сервер | VieNLink 0,1 %, sing-box 0 % | 487 / 45 МБ | 10,1 / 5,2 МБ | 24,2 / 0,76 МБ |

Ограничения замеров:
- **ПК TUN-обход не снят:** запуск требует прав администратора и интерактивного UAC
  (`ConsentPromptBehaviorAdmin = 5`, окно на защищённом рабочем столе). Вместо него снят
  ближайший доступный режим — видео через прокси-сервер (системный прокси), он же нагружает
  `sing-box.exe`.
- **`dumpsys netstats` по UID не обновился** за время сессии (история `bucketDuration=7200`
  и редкие флеши): дельты по UID = 0, поэтому трафик по режимам считан по
  `/proc/net/dev` (`wlan0`, устройство целиком, без разбивки по приложениям).
- **Батарея:** оценка `batterystats` по UID обновляется редко; за 60 с дельта 0, накопленная
  оценка за сессию — 43,7 → 45,6 мА·ч (включает прежние запуски того же UID).
- Запись на диск ПК (10–16 МБ/мин при проверке) — это кэш `nodes-working.json` и журналы;
  отдельного троттлинга на ПК в этот заход не делали (в списке не было).

## Состояние сборок (26.11.2026)

> **Проект заморожен 25.11.2026** (решение владельца). Магазинные сборки отменены.
> Исключение по просьбе владельца — **1.3.56**: доделан клиент автоматической отправки
> подборок (галочка и очередь) и добавлен готовый приёмник в репозитории.
> **ТВ-сборка заморозкой не отменяется:** у неё свой ритм — примерно раз в 5 патчей,
> если изменения касаются ТВ; 1.3.55 ТВ собрали финальной. Дальнейшие правки — только
> по прямой просьбе.

- **1.3.57 (26.11.2026):** окно перепроверки рабочего сервера зависит от сети — 5 минут
  на Wi-Fi, 10 на мобильной (`NetworkProfile`); стартовая перепроверка ускорена (рабочему
  серверу 1–3 адреса вместо шести, 18 доменов не чаще раза в 30 минут, параллельность
  `:probe` 8/10, пауза при возврате 2,5→1,2 с); отсев удаляется через сутки
  (`RejectedNodeStore.RetentionHours = 24`). На ПК вместо голого «1» в статусе —
  «удалено N, в отсеве осталось M».
- **Версия:** 1.3.56 (`versionCode 10356`), Android. Изменения 1.3.56 — только клиент
  отправки подборок: галочка согласия видна всегда, адрес приёмника берётся из базы
  (`uploadUrl`), очередь копится без адреса и уходит сама, когда он появится. Приёмник —
  `build/collector/worker.js` (Cloudflare Worker + KV), разворачивается владельцем за пару
  минут; адрес вписывается в `VieNLink.Core/Assets/provider-presets.json` → `uploadUrl`.
  Windows-сборку не пересобирали (менялся только Android), магазинные — не собираем.
- **Проверено на телефоне, 1.3.56 (26.11.2026):** APK 1.3.56 (`versionCode 10356`) установлен
  на RMX5120. В «Настройки → Данные и VPN» галочка «Помогать другим: отправлять подобранные
  параметры» видна, по умолчанию снята, подпись объясняет, что приёмник ещё не подключён;
  переключение срабатывает и сохраняется после перезапуска приложения (проверено: вкл →
  перезапуск → состояние на месте; выкл → перезапуск → снята). **Не проверено:** реальная
  отправка — её не увидеть, пока в базе нет `uploadUrl`; после разворачивания
  `build/collector/worker.js` адрес вписывается в `VieNLink.Core/Assets/provider-presets.json`
  и проверяется на телефоне с мобильным интернетом (в журнале — «Отправлено параметров
  обхода: N»).
- **Релиз 1.3.56 опубликован (25.11.2026):** `v1.3.56-android` — `VieNLink-1.3.56-phone.apk`
  (43,1 МБ, SHA-256 `360FE446…`) + `.apk.sha256`, pre-release; ссылки проверены (HTTP 200,
  45 233 825 и 93 байта). Исходники запушены — коммит `98ced79` (11 файлов), тег
  `v1.3.56-android` переставлен на него; `build/collector/worker.js` лежит в репозитории.
  Windows-сборку не пересобирали (менялся только Android), ТВ — по ритму (следующая
  пачка изменений).
- **Релизы 1.3.55 опубликованы (25.11.2026):** `v1.3.55-beta` — `VieNLink-1.3.55-setup.exe`
  (93,4 МБ) + `SHA256SUMS.txt`; `v1.3.55-android` — `VieNLink-1.3.55-phone.apk` + `.sha256`;
  `v1.3.55-android-tv` — `VieNLink-1.3.55-tv-arm32.apk` (38,5 МБ) + `.sha256`.
  Оба pre-release, все ссылки проверены head-запросами — HTTP 200 и правильные размеры
  (97 933 768 и 45 233 825 байт). Публикация шла через GitHub API: `gh` на этой машине
  требует git, которого нет в PATH (лежит в `C:\Program Files\Git\cmd\git.exe`), поэтому
  токен брали из `gh auth token`. **Исходники запушены** (коммит `eafac94`, 62 файла):
  этот каталог не git-репозиторий, поэтому пушили через временный клон; теги
  `v1.3.55-beta`/`-android`/`-android-tv` переставлены на `eafac94`.
  Установщик установлен на ПК (`%LOCALAPPDATA%\Programs\VieNLink`, версия 1.3.55.0),
  приложение запущено, системный прокси выключен.
- **База параметров обхода (25.11.2026):** два этапа. **Этап 1 готов и работает** —
  `ProviderPresetStore.RemoteUrl` (тот же `Assets/provider-presets.json` из ветки `main`)
  тянется раз в сутки и при открытии экрана TUN, через зеркала GitHub, кэш
  `provider-presets-remote.json`; порядок: устройство → обновляемая база → зашитая.
  Проверено живьём: `SelfTest presetsremote` скачал файл из репозитория (сейчас 0 записей).
  **Этап 2 — только заготовка:** `ProviderPresetShare.Endpoint` пуст, поэтому галочка
  «Помогать другим» в настройках скрыта, очередь `provider-presets-outbox.json` пуста,
  в сеть ничего не уходит. Следующий шаг, когда решим поднимать приём: вписать URL
  в `Endpoint` (Cloudflare Worker / Yandex Cloud Function), тогда отправка пойдёт сама
  при включённой галочке; `docs/privacy.md` и `docs/store-listing.md` в этот момент
  придётся дополнить (сейчас политика обещает, что данные не уходят разработчику, — и это
  по-прежнему правда).
- **ПК: пресеты обхода по сетям (25.11.2026):** `NetworkIdentity` (`wifi:<SSID>` через
  `netsh`, иначе `eth:<адаптер>`; кэш 30 с, обновление в фоне — интерфейс не ждёт `netsh`,
  синхронно сеть определяется один раз при первом обращении), `BypassProfile.Networks`, `Ranked(mode, network)`
  и `Fits`; сеть учитывается в выборе zapret/desync/TUN и в порядке перебора. В строке
  состояния — «сеть: Wi-Fi «…» · сохранено: «…»». ПК-сборка — 0 ошибок. База операторов
  на ПК не используется (MCCMNC не определить), её аналог — `bypass-profiles.json`.
- **Проверено на телефоне, 1.3.55 (25.11.2026):** APK установлен (SHA-256
  `8D317BAB…`). Подтверждено на экране: «Последний подбор» показывает результат
  **фонового** подбора с датой, подтверждений 17→19, «последний успех» обновился,
  и главное — строка `поток по QUIC через релей, замечен 25.11 10:44` (отметка ставится
  по ходу трафика и сохраняется после выключения TUN — это история, а не живое состояние).
  «Поделиться подборками» при отсутствии `cell:`-записей показывает объяснение
  («Подборок по операторам пока нет. Записи для Wi-Fi не выгружаются…») вместо пустого
  JSON. **Не проверено:** выгрузка при реальных операторских записях (на телефоне их нет)
  и ПК-детектор в бою (на этой машине `netsh` отдаёт `SSID : Lena11`, ключ `wifi:Lena11`).
  Навигация для проверки: `input tap` приложению не подходит, работает
  `input touchscreen swipe x y x y 150`; экран «Обход» → «Настроить и включить» →
  «ВКЛЮЧИТЬ TUN-ОБХОД», подождать ~25 с (фоновый подбор стартует через 10 с).
- **Карточка «Данные обхода» и «Поделиться подборками» (25.11.2026, после скриншота
  с телефона):** сообщение «поток не подтверждён» при видео по QUIC, «Последний подбор:
  ещё не запускался» после фонового подбора и пустой экспорт на Wi-Fi — исправлено.
  `ProviderPreset.VideoSeenUtc` + `RecordVideo` пишут транспорт без роста подтверждений
  (QUIC отмечается не чаще 5 мин), итог подбора и QUIC-проба сохраняются в
  `AndroidSettings` (`RecordAutotune`) из ручного и фонового подбора, JSON подборок
  копируется в буфер, а при отсутствии `cell:`-записей показывается объяснение.
  `SelfTest providerpresets` — 16 проверок.
- **Живой тест на втором телефоне, Мегафон (25.11.2026):** TUN-обход без сервера —
  автоподбор подобрал рабочую стратегию, YouTube заработал полностью (страница и видео).
  Запись базы операторов по Мегафону осталась локально на этом устройстве; чтобы она
  доехала до всех, её достаточно перенести в `VieNLink.Core/Assets/provider-presets.json`
  в репозитории — новая версия APK для этого больше не нужна (этап 1).
- **Android, 25.11.2026:** готовы журнал по категориям и QUIC-ответы (downlink) в «Данных
  обхода»; добавлены чёрный список источников, негативный кэш серверов и чистка журналов
  за 72 часа. Сборка Release — 0 ошибок, `SelfTest parsers/blacklist/statuslogic` — в порядке;
  APK 1.3.54 установлен на RMX5120 и запущен.
- **ПК, 25.11.2026:** `setup.exe` 1.3.54 собран (`-NoPortable`) и установлен; приложение
  запускается, системный прокси после установки выключен. При принудительном `Stop-Process`
  прокси не снимается — закрывать штатно или восстанавливать из `proxy-backup.json`.
- **Чёрный список и журналы (25.11.2026):** `SourceBlacklist` (URL/репозиторий/семейство
  дат; ручная блокировка навсегда, авто на 30 дней), `NodeNegativeCache` (ядро 24/48 ч,
  TCP 6 ч), фильтрация при сборе и в автопоиске. На ПК журнал читается из файла с теми же
  категориями, что на Android; старые журналы и служебные файлы удаляются через 72 часа.
  На ТВ экран чёрного списка скрыт, сам кэш в ядре работает.
- **Телефон:** установлена 1.3.54 (`versionCode 10354`). Проверено на устройстве: TUN-обход
  (OOB, QUIC через релей) поднимается, страница и видео работают.
- **Второй телефон, Мегафон (25.11.2026):** TUN-обход без сервера — автоподбор подобрал
  рабочую стратегию, YouTube заработал полностью (страница и видео). Ключ сети будет
  вида `cell:25002:<оператор>` — точное имя оператора берётся из экспорта.
- **ТВ:** микрофон возвращён 25.11.2026 — включены `com.google.android.katniss` (Google
  Ассистент) и `com.google.android.tts`, привязки `assistant`/`voice_recognition_service`
  и разрешение на микрофон на месте (см. `docs/tv-cleanup.md`). Цена — снова ~210 МБ ОЗУ.
  Приложение на ТВ — `VieNLink-1.3.55-tv-arm32.apk` (1.3.56 — Android-телефон,
  ТВ собираем пачкой).
- **ПК:** `setup.exe` 1.3.54 в `release\` (подпись `CN=VieN`), ZIP не собирали (`-NoPortable`).
- **Магазин:** магазинную сборку (`-store.apk`/`.aab`) в 1.3.53 **не собираем** — решение
  владельца (25.11.2026).
- **Релизы 1.3.53 опубликованы (25.11.2026):** `v1.3.53-beta` (Windows: `setup.exe`,
  `win-x64.zip`, `SHA256SUMS.txt`), `v1.3.53-android` (`-phone.apk` + `.sha256`),
  `v1.3.53-android-tv` (`-tv-arm32.apk` + `.sha256`) — все pre-release, теги на коммите
  `317a4cf`. Все ссылки ассетов проверены — HTTP 200.
- **Правило релизов с 1.3.54:** для ПК публикуем **только `setup.exe`** (без ZIP —
  `publish-installer.ps1 -NoPortable`), для Android — APK + `.sha256`, как раньше.
  Если менялся только Android, Windows-сборку не пересобираем.
  **ТВ — накопительные обновления:** собираем не каждый релиз, а пачкой примерно раз
  в 5 патчей, если изменения касаются ТВ (в 1.3.54 не делали; 1.3.55 собрали финальной
  при заморозке).
- **Публикуем пачками (25.11.2026, решение владельца):** исправления копятся на всех
  платформах, релиз на GitHub — когда накопилось достаточно. Телефон обновляем **локально**
  (собрать APK и поставить), без публикации.

## ПК: тексты и вкладки (25.11.2026)

- Вкладки обхода названы «Обход DPI (zapret)» / «Свой обход DPI» / «TUN-обход»;
  MTProto-страница — «Telegram (MTProto)», подвкладка — «Собранные» (там и непроверенные).
- Убрано устаревшее и мёртвое: версия `v1.0.10-beta` в шапке, галочки «Автоматически
  выбирать самый быстрый сервер» и «Перепроверять рабочие, ч» (не использовались),
  неиспользуемая памятка `OnMaskingHelpClick`.
- Исправлены факты: удаление после **5** провалов (было «10»), авто-перепроверка отсева
  **раз в минуту** (статус говорил «5»), «Поделиться» копирует `IP:порт` (было «ссылку»),
  сбор MTProto на ПК автоматический — кнопки «Собрать из каналов» нет.
- Сортировка выбора — **сначала самый быстрый**, затем домены; тексты приведены к этому.
  С Android совпадает: `PickBestNode`/`PickNodeForService`/`NodeFailover.Rank` уже delay-first.
- Колонки «Источников» и «Отсева» подогнаны под ширину окна (не обрезаются); стратегии
  zapret/desync — 4 колонки без горизонтальной прокрутки.
- Сборка Windows — 0 ошибок, `SelfTest parsers` — «всё в порядке».

## Журнал по категориям и QUIC-ответы (25.11.2026, Android)

- **Журнал:** в `LogActivity` вкладки «Всё · Обход · Проверки · MTProto · Обновления ·
  Ошибки», фильтр по тегу строки (`AppLogCategories` в Core). «Ошибки» — строки с
  исключением, они остаются видны и в своей категории. «Поделиться» отдаёт выбранную
  категорию. Хранение — один суточный файл с префиксом (вариант из плана),
  ротация 2 МБ, **72 часа**.
- **QUIC-ответы:** форвардер считает байты вверх/вниз. В «Данных обхода» →
  ФОРВАРДЕР: `QUIC: N сессий, M фейков · вверх X, вниз Y`, а «Видео» — «по QUIC через
  релей — X ответов» или «ответов нет — возможно, режут».
- **Карточка обхода:** бейдж «РАБОТАЕТ/ВЫКЛЮЧЕН» и кнопки на главной/вкладке «Обход»
  теперь обновляются каждые 3 с (`RefreshBypassState`). Раньше они строились один раз:
  после включения с плитки или из уведомления на главной висело «ВЫКЛЮЧЕН».
- **Проверка «Резать все сайты»:** на Wi-Fi «Lena11» Telegram не работает и **без обхода**
  (TCP к `149.154.167.41:443` → Timeout), это IP-блок; WhatsApp с включённой галочкой
  работал (сообщения 06:43–06:45). Галочка не влияет на не-TLS приложения (MTProto/Noise);
  для Telegram/BiP нужен прокси-сервер. BiP отдельно не проверен.
- **Сборка и установка:** Release APK 1.3.54 (`release\VieNLink-1.3.54-phone.apk`,
  SHA-256 `FEBA90F2…`) собран и установлен на телефон; проверены старт/стоп обхода
  (`tun0` появляется и исчезает за <0,5 с), карточка «РАБОТАЕТ → ВЫКЛЮЧЕН», вкладки
  журнала и фильтр «Обход». Сборка — 0 ошибок, `SelfTest parsers` — в порядке.

## База параметров обхода по операторам (25.11.2026)

- **Зачем:** собрать на устройствах проверенные параметры обхода под конкретного оператора
  и потом зашить их в сборку, чтобы у новых пользователей эти параметры применялись сразу.
- **Локальная база:** `%LOCALAPPDATA%\VieNLink\provider-presets.json` (Android — каталог
  данных приложения). Схема: `version`, `updatedUtc`, `presets[]` — на запись
  `key` («cell:&lt;MCCMNC&gt;:&lt;оператор&gt;»), `page`, `video`, `blockQuic`,
  `source` (`auto`/`manual`), `successes`, `lastSuccessUtc`. Читается с кэшем по
  времени изменения файла (экран обхода спрашивает пресеты каждые 2 с).
- **Зашитая база:** `VieNLink.Core/Assets/provider-presets.json` (встроенный ресурс,
  сейчас пустая). 25.11.2026 добавлен промежуточный слой — **обновляемая база**: тот же
  файл читается из ветки `main` репозитория (`ProviderPresetStore.RemoteUrl`) раз в сутки
  и при открытии экрана TUN, через зеркала GitHub; кэш — `provider-presets-remote.json`.
  Поэтому пополнять базу теперь можно правкой файла в репозитории, без новой версии APK.
  Порядок: своё устройство → обновляемая база → зашитая.
- **Когда пишется:** автоподбор, подтвердивший страницу и превью (`Strong`), вызывает
  `ProviderPresetStore.RecordSuccess` — параметры обновляются, счётчик растёт. Запуск
  «Включить TUN-обход» вручную пишет `RecordChoice` (`source=manual`): автоподбор такие
  записи не перезаписывает, только увеличивает счётчик. Сеть не определена — ключ пустой,
  запись не делается.
- **Порядок применения:** пресет этой сети → база по операторам (своё устройство, затем
  обновляемая из репозитория, затем зашитая) → пресет типа сети → общая стратегия.
  QUIC (`blockQuic`) тоже стал параметром сети:
  галочка на экране TUN сохраняется для текущей сети/оператора, а `BuildTunBypass` берёт
  `NetworkPresets.GetBlockQuic`. Автоподбор проверяет известный пресет сети **первым**,
  затем OOB и «Разрез TLS-записей» — знакомая рабочая стратегия не теряется в конце очереди.
- **Экспорт:** на экране TUN кнопка «Поделиться подборками под операторов» — отдаёт JSON
  через «Поделиться» и пишет его в журнал (тег `presets`). В экспорт попадают **только
  мобильные операторы**: Wi-Fi SSID — личные данные и не выгружаются, в зашитой базе их
  тоже нет.
- **Полное логирование:** при открытии экрана, старте обхода и автоподборе в журнал идёт
  снимок сети: `Сеть: мобильная сеть · МТС · ключ «cell:25001:МТС» · сети: CELLULAR
  VALIDATED, VPN (пропущен) · страница Oob (база операторов (зашитая)) · видео как для
  страниц (...) · QUIC блокируется (локальный пресет сети)`. Каждый шаг автоподбора
  (`Страница YouTube · 3/25: «OOB» — проверяю…`), смена видео-стратегии и галочки QUIC
  тоже попадают в журнал.
- **Проверка:** `SelfTest providerpresets` — 8 проверок (подтверждение, ручной выбор,
  приоритеты, экспорт без SSID, зашитая база) — всё в порядке.

## Пресеты обхода: на каждого оператора и Wi-Fi отдельно (25.11.2026)

- **Было:** два пресета — Wi-Fi и мобильная сеть; на новой сети/операторе стратегия
  сбрасывалась в OOB, хотя пользователь уже подобрал рабочую на другом.
- **Стало (`NetworkPresets`):** ключ конкретной сети — `wifi:<SSID>` или
  `cell:<MCCMNC>:<оператор>` (например, `cell:25001:МТС`), хранится в
  `android-settings.json` → `BypassPresets`. Для новой сети порядок: пресет сети → пресет
  типа (старые поля `TunBypassStrategyWifi/Mobile`) → последняя использованная
  (`TunBypassStrategy`). Пустое видео в пресете = «как для страниц».
- **Определение сети:** при поднятом VPN активная сеть — сам VPN, и Android помечает её
  `CELLULAR|VPN`; поэтому перебираем все сети, пропускаем VPN и IMS без INTERNET.
  Валидированная сеть приоритетнее (Wi-Fi без интернета + LTE → мобильная). Если физической
  сети нет, ключ пустой и **пресет не пишется** (раньше по умолчанию было Wi-Fi и стратегия
  попадала в чужой пресет).
- **Проверено на устройстве (25.11.2026):** Wi-Fi выключен, в `dumpsys connectivity` одна
  физическая сеть `MOBILE[LTE]` (VALIDATED, Private DNS `dns.google`), VPN-сеть
  `CELLULAR|VPN` с `UnderlyingNetworks:[1122]` — детектор обязан вернуть «мобильная сеть».
  SSID Wi-Fi читается только с разрешением на геолокацию; без него все Wi-Fi идут под
  общим ключом `wifi` (это ограничение Android 10+, не баг).
- **Видно в интерфейсе и журнале:** на экране TUN — «Стратегия фрагментации ·
  мобильная сеть · <оператор>»; при открытии экрана и при запуске обхода в журнал
  пишется `Сеть: <метка> · пресет «<ключ>»: страница X, видео Y`. Если обход уже
  работает, экран показывает выбранной реально запущенную стратегию (`ForwarderHost.Mode`).
- **Проверка:** сборка Android — см. результат ниже.

## Что сработало на телефоне: LTE, OOB, QUIC разрешён (25.11.2026)

Зафиксировано по живому логу (`logcat` + `media_session`) на realme RMX5120, Android 16,
сборка **1.3.52 (10352)**.

- **Сеть:** мобильная (Wi-Fi выключен: `cmd wifi status` → `Wifi is disabled`), Private DNS
  `dns.google` (DoT) — без него на этом операторе `youtube.com` не резолвится.
- **Оператор:** Tele2 («t2 Black») — приложение определило как `мобильная сеть · t2 Black`;
  ключ пресета `cell:25020:t2 Black` (MCCMNC 25020).
- **Стратегия TUN-обхода:** **OOB (срочный байт)** — в журнале у всех TLS-соединений
  `первые … байт → OOB на позиции …`; отдельная видео-стратегия не задана (как для страниц).
- **QUIC разрешён** (галочка «Блокировать QUIC» снята): sing-box пускал UDP/443 напрямую,
  YouTube тянул видео по QUIC (`router: sniffed packet protocol: quic, domain:
  rr3---sn-gvnuxaxjvh-axqd.googlevideo.com, client: quic-go`).
- **Видео действительно играло:** `media_session` — `PlaybackState position=1256037`
  (20:56), ролик SHIMOROSHOW «GTA 6 — ГРАБЛЮ ДОМА БОГАТЫХ…»; превью шли
  (`видео i.ytimg.com: 30580 байт получено`).
- **Повторено на тестовой сборке той же версии (03:0x, `com.vienlink.app.test`):** быстрый
  подбор (`Первая рабочая`) с первой же стратегии выбрал **OOB — 3/3 (страница ✓, превью ✓,
  API ✓) · 80 КБ/с**, после чего обход поднялся и **картинки и видео работают** — при этом
  в тестовой сборке QUIC **блокирован** (галочка стоит), то есть видео шло по TCP через OOB.
- **Часть видео-хостов при этом падает — это норма:** в QoE-логе YouTube
  `rr3---sn-gvnuxaxjvh-axqd.googlevideo.com` (`net.connect`, `cerrcode.-7`) и
  `r4---sn-aj5goc-5j.googlevideo.com` (`connecttimeout`); плеер переключается на SABR и
  другие узлы, воспроизведение продолжается. Один упавший `rr*` ≠ «видео не работает».
- **Найден и исправлен баг пробы видео:** старая ссылка `videoplayback?id=…&itag=18` без
  подписи отдаёт ~5 КБ HTML, поэтому проба писала `0 байт`, хотя видео играло. Теперь проба
  берёт свежую подписанную ссылку со страницы `watch?v=jNQXAC9IVRw` (regex по
  `"url":"https:\/\/rr…videoplayback…"`, кэш 15 мин), принимает `video/*`, `audio/*` и
  `application/octet-stream`, порог 64 КБ и замер скорости 3 с.
- **Wi-Fi (проверено 25.11.2026, тестовая сборка):** с **заблокированным QUIC** видео не
  идёт — `rr*` отдают 0 байт по TCP (SNI-блок). С **разрешённым QUIC через релей** всё
  работает: в журнале `QUIC: UDP-ассоциация №…` и `QUIC: фейк Initial ×11 (TTL 8)`,
  форвардер насчитал 283 соединения / 17 разрезано / 10 QUIC-сессий / 88 фейков, а карточка
  показала `Видео шло: по QUIC через релей (TCP-потока от медиасервера нет), сессий 10`.
  Отсюда и «раньше по Wi-Fi видео грузилось» — оно шло по QUIC, TCP-стратегия на него не влияла.
  Рабочая связка для Wi-Fi: **OOB для TCP + QUIC разрешён (релей с фейком)**.
  **Подтверждено пользователем 25.11.2026:** «заработало и на Wi-Fi».
- **YouTube может застрять после смены режима (25.11.2026):** туннель при этом жив
  (в карточке — 148 соединений, 97 QUIC-сессий, 583 фейка, «Видео: по QUIC через релей»),
  но приложение YouTube держит старую сессию/кэш и не начинает воспроизведение.
  Помогает перезапуск приложения YouTube (не обхода). На 1.3.54: не перезапускать туннель,
  пока идёт видео, и показывать QUIC-ответы (downlink) в «Данных обхода».
- **Важно для новой сборки:** в 1.3.52 снятая галочка означала «QUIC напрямую». С UDP-релеем
  та же галочка означает «QUIC через форвардер с фейковым Initial». Если с фейком станет хуже —
  верните галочку (TCP) или проверьте без фейка: это единственное отличие от записанной
  рабочей связки.

## Подбор стратегии: честные проверки и отмена (25.11.2026)

- **Симптом (устройство, 1.3.52):** подбор объявлял стратегию рабочей, когда грузилась
  только картинка/лента, а видео не играло. В живом логе: `i.ytimg.com: 0 байт` при
  «страница открылась», видео шло по QUIC к `rr3---…googlevideo.com` и часть узлов
  отваливалась по таймауту. То есть проверка по HTML/коду ответа ничего не говорила о видео.
- **Проверки ужесточены (`StrategyAutotune`):**
  - страница: `www.youtube.com` — только 200 + `text/html` + ≥2 КБ тела; превью
    `i.ytimg.com/…jpg` — 200 + `image/*` + ≥4 КБ; API — любой ответ < 500 (слабый сигнал);
  - стратегия «сильная» только если пришли байты и страницы, и превью, — иначе подбор
    идёт дальше и в итоге честно пишет «страница открывается, превью нет»;
  - видео: redirector → rr*-узел, успех только при 200, финальном хосте `googlevideo.com`,
    типе `video/*` и **≥64 КБ** потока (прежние 4 КБ проходили даже при заморозке ТСПУ);
  - видео-пресет сохраняется **только** по подтверждённым байтам; раньше при неудаче он
    молча подменялся страничной стратегией — отсюда «видео: X (0/1)», хотя видео не шло;
  - порядок перебора: известный пресет сети, затем OOB и «Разрез TLS-записей» (чаще работают
    на Android), затем остальные; остановки на первой удачной нет — см. «Выбор лучшей»;
  - фоновый health-check учитывает то же самое: `Strong` = страница + превью, иначе запускает
    подбор; слабый результат (не лучше текущего) не применяется — нет цикла перезапусков.
- **Выбор лучшей, а не первой (25.11.2026):** на экране TUN два варианта подбора:
  - **«Первая рабочая»** — быстрый: останавливается на первой стратегии, где открылись
    страница и превью (и на первом видео-потоке);
  - **«Подобрать лучшую»** — перебирает **все** и сравнивает: страница — число доменов →
    «страница + превью» → скорость (КБ/с по HTML до 64 КБ и превью до 32 КБ, окно 3 с);
    видео — КБ/с реального потока (3 с, до 512 КБ), а не «дотянуло до 64 КБ»;
  - известный пресет сети (включая зашитую базу оператора) проверяется первым, но в полном
    режиме не останавливает перебор — он может проиграть по скорости;
  - в прогрессе и итоге видно каждую стратегию (`3/3 — страница ✓, превью ✓, API ✓ ·
    412 КБ/с`) и итог (`лучшая «OOB» — 3/3 … · 420 КБ/с, прошли 7 из 26`).
  - фоновый health-check всегда ищет первую рабочую (полный перебор — только по кнопке).
  - Проверка: сборка Android — 0 ошибок, `SelfTest parsers/statuslogic/checkconfigs/
    providerpresets` — в порядке.
- **Звук отдельно от видео (25.11.2026):** видео-проба проверяет два потока со страницы
  просмотра (подписанные ссылки на `itag` видео и звука, кэш 15 мин). Если видео не идёт,
  а звук качается (порог 24 КБ, замер 3 с) — стратегия сохраняется с пометкой «только звук»,
  в итоге так и написано. Это спасает, когда DPI режет видеопоток, но пропускает аудио.
  Проба берёт **свежие подписанные** ссылки: старый `videoplayback?id=…&itag=18` отдавал HTML.
- **Подтверждение по реальному видеопотоку (25.11.2026):** форвардер считает байты
  **медиасерверов** (`*.googlevideo.com`; превью ytimg/ggpht — это картинки и в счёт видео
  не идут) через `VideoBytes`/`VideoConnections`; при первом реальном потоке в журнал идёт
  `видео идёт: <host> — N байт`, и стратегия **автоматически подтверждается** в базе
  операторов для текущей сети (не чаще раза в 5 минут). Так случай «звук прошёл, а за ним
  пошло видео» попадает в статистику сам, без ручного подбора. Счётчик виден на экране:
  `Видео в реальном трафике: N КБ за M соединений`.
- **Транспорт видео записывается в базу (25.11.2026):** у пресета сети есть
  `VideoTransport` (`tcp`/`quic`/пусто) и `VideoKbps`. TCP подтверждается реальными байтами
  медиасервера (`rr*`, ≥24 КБ) — это и есть «видео через обход»; если TCP-потока нет,
  а QUIC-сессии через релей есть, в карточке так и пишется. На экране:
  `Видео шло: по TCP через обход — N КБ за M соединений` или
  `Видео шло: по QUIC через релей (TCP-потока от медиасервера нет)`;
  в «Сохранённых подборках» добавляется `поток по TCP`. Это отвечает на вопрос
  «чем шло видео на этом Wi-Fi» без догадок: если видео играет, а TCP-байт нет — это QUIC.
- **Диагностика видео-пробы (25.11.2026, проверено на телефоне):** журнал показал
  `страница видео: ссылки — видео нет, звук нет` и `видео-проба: «Video»: статус 403, хост
  redirector.googlevideo.com` — страница `watch` не отдаёт подписанные ссылки (согласие/JS),
  а старая ссылка без подписи отдаёт 403. Поэтому видео-перебор останавливается сразу
  (`страница не отдала ссылки на поток — перебор остановлен`), а не гоняет 26 стратегий;
  подтверждение видео идёт по реальному трафику. Карточка на экране теперь называется
  «Сохранённые подборки» (в ней бывают и Wi-Fi-записи, они не экспортируются).
- **Экран «Данные обхода» (25.11.2026):** под статусом — всё, что участвует в выборе,
  простыми словами: сеть и сети устройства; стратегия страницы, видео и QUIC **с источником**
  («сохранено для этой сети», «из базы операторов (вшита в сборку)», «для всех сетей этого
  типа», «по умолчанию»); режим «какие сайты резать»; запись базы операторов (подтверждено
  подбором/вручную, число подтверждений, последний успех); счётчики форвардера (порт, режим,
  соединения, разрезано, QUIC-сессии, фейки); «видео в реальном трафике» (КБ и соединения);
  итог последнего подбора (режим, стратегия, домены, скорость, видео или только звук).
- **Честный итог и защита от обрыва сети (25.11.2026, по логу теста):** если видео-проба не
  получила ссылки, итог теперь `видео: не проверялось — страница не отдала ссылки`, а не
  «ни одна из 26 не прошла». Если три стратегии подряд падают быстрее 200 мс — считается,
  что пропала сеть: подбор останавливается (`сеть перестала отвечать — подбор остановлен`),
  результат не применяется. Провал QUIC-пробы при недоступной сети **не меняет** настройку
  QUIC (проверка живой сети TCP-подключением к 1.1.1.1/8.8.8.8) — иначе обрыв сети
  выставлял «QUIC блокируется» и видео шло по заблокированному TCP.
- **Уточнение по обрыву сети (25.11.2026, после живого теста):** трёх мгновенных провалов
  недостаточно для вывода «сеть пропала» — проверяется TCP-подключение к 1.1.1.1/8.8.8.8,
  и если сеть жива (или в этом прогоне уже что-то открылось), перебор **продолжается**.
  Если страница прервана из-за сети — видео-фаза и QUIC-проба не запускаются.
  В живом тесте видео-фаза прошла все 26 стратегий с результатами
  (`SNI проходит, потока нет` / `нет ответа`) — проверка видео теперь полная.
- **Проверено на устройстве (25.11.2026, тестовая сборка):** карточка показала
  `Сеть: мобильная сеть · t2 Black`, `Сети устройства: мобильная без интернета, мобильная —
  интернет есть`, `Страница YouTube: Oob — сохранено для этой сети`, `Видео: как для страниц —
  сохранено для этой сети`, `QUIC: заблокирован (YouTube идёт по TCP) — из базы операторов
  (собрана на телефоне)`, `База операторов: Oob, подтверждено подбором, подтверждений 2,
  последний успех 25.11 03:07`. Быстрый подбор снова выбрал OOB (3/3, 80 КБ/с), после чего
  **страницы и видео идут**. Видео-проба по подписанной ссылке всё ещё давала 0 — добавлены
  диагностика в журнал (`страница видео: ссылки — …`, `видео-проба: …`) и ранний выход
  перебора, если ссылок нет; подтверждение видео теперь идёт по реальному трафику.
- **Интерфейс (`BypassActivity`):** удалена устаревшая карточка «Автоподбор стратегии ·
  В РАЗРАБОТКЕ» (она противоречила рабочей кнопке и путала). Кнопка подбора теперь
  «Подобрать всё» ↔ «Остановить подбор» и **не блокируется** во время работы — отмена
  реально работает. Кнопки запуска названы явно: на вкладке «Обход» — одна
  **«Настроить и включить»** (открывает экран TUN; старую «Включить обход», непонятную
  и висевшую при уже работающем обходе, убрали), на экране TUN — «Включить TUN-обход» /
  «Выключить обход».
- **Первая страница (25.11.2026):** прямо под шапкой — карточка **«Обход блокировок без
  сервера»** со статусом (РАБОТАЕТ/ВЫКЛЮЧЕН) и кнопками **«Использовать обход»** /
  **«Выключить обход»**; подробности и настройка — на вкладке «Обход» (одна строка-подсказка,
  без простыни текста). Кнопки неактивны в неподходящем состоянии (включить — когда уже
  работает или поднят прокси; выключить — когда обход не запущен).
- **«Данные обхода» оформлены блоками (25.11.2026):** СЕТЬ · ЧТО ПРИМЕНЯЕТСЯ (страница,
  видео, QUIC, какие сайты — с источником) · СОХРАНЁННЫЕ ПОДБОРКИ · ФОРВАРДЕР (порт,
  соединения, разрезано, QUIC-сессии/фейки, чем шло видео) · ПОСЛЕДНИЙ ПОДБОР (страница,
  видео, QUIC-проба) · ЧЕМ ПРОВЕРЯЕТСЯ (какие домены/потоки).
- **QUIC выбирается автоматически (25.11.2026):** обход стартует с QUIC (через релей с
  фейком). Дальше решает **реальный трафик**: если QUIC-сессии уходят, а ответов от сервера
  нет (≥50 пакетов вверх, 0 вниз и ни одного байта видео), QUIC блокируется **при следующем
  включении обхода** — туннель не перезапускается, чтобы не рвать работающую сессию
  (в 1.3.53 перезапуск посреди видео оставлял YouTube «залипшим»). Если ответы есть — режим
  остаётся. Синтетическая проба (Initial на `www.google.com`) только разрешает: если она
  прошла, QUIC точно оставляем; по её провалу ничего не блокируем. Галочка — ручное
  переопределение (тоже применяется при следующем включении).
- **Одновременность:** любой запуск через `VpnStarter` (обход, сервер, плитка, автозапуск)
  вызывает `StrategyAutotune.CancelActive()` — подбор не может крутиться поверх поднятого
  туннеля (именно так на устройстве одновременно работали автоподбор и старый обход).
- **Проверка:** сборка Android — 0 ошибок. Собрана тестовая сборка
  `release\VieNLink-1.3.52-test.apk` для проверки на телефоне.

## TUN-обход: UDP-релей и фейковый QUIC Initial (25.11.2026)

- **Что сделано:** SOCKS5-форвардер (`TlsFragmentForwarder`) теперь принимает
  `UDP ASSOCIATE` (команда 3) и релеит QUIC. Перед первым настоящим QUIC Initial
  к назначению он отправляет 11 копий фейкового Initial с безобидным SNI
  (`www.google.com`, шаблон zapret `quic_initial_www_google_com.bin`, встроен в
  `VieNLink.Core/Assets`, 1200 байт) с TTL 8; настоящее соединение идёт следом.
  Дедупликация — 10 с на пару «локальный порт + назначение», счётчики
  `UdpAssociations`/`FakeQuicPackets` видны в статусе экрана «Обход» на Android.
- **Конфиг:** при снятой галочке «Блокировать QUIC» `BuildTunBypass` маршрутизирует
  UDP/443 в outbound `fragment` (форвардер) вместо `direct`; с галочкой — прежний
  `reject`. Другие UDP-порты идут напрямую, как раньше.
- **Почему без raw-сокетов:** фейк — это отдельная датаграмма с тем же адресом
  назначения и малым TTL, байты настоящего пакета не правятся, root не нужен.
  Ограничение то же, что у zapret: если провайдер режет по IP/по сигнатуре, а не по
  SNI, фейк не поможет — нужен сервер.
- **Проверка:** `dotnet run --project VieNLink.SelfTest -- forwarderudp` — локальный
  UDP-эхо-сервер, SOCKS5 UDP ASSOCIATE, настоящий Initial 1300 байт, 11 фейков,
  ответ клиенту, дедупликация и пропуск коротких датаграмм (13 проверок).
  `forwarderudpvia` — то же через настоящий `sing-box` (socks inbound → socks outbound):
  цепочка «sing-box → форвардер → эхо» работает, фейк уходит, ответ возвращается.
  `forwarder`, `forwardertls`, `checkconfigs`, `statuslogic`, `desync` — в порядке;
  сборка ПК и Android — 0 ошибок.
- **Дальше:** проверить на телефоне (Wi-Fi «Lena11»): «Обход» → снять «Блокировать
  QUIC» → «Включить обход» → YouTube; в журнале `QUIC: UDP-ассоциация №…` и
  `QUIC: фейк Initial ×11`. Если видео по-прежнему 0 байт — это IP-блок, нужен сервер.

## TUN-обход Android: подбор останавливается, стратегия сохраняется (25.11.2026)

- **Исправлено 4 бага** (проверено на телефоне RMX5120, Wi-Fi «Lena11», обычное приложение
  `com.vienlink.app`; тестовую сборку `com.vienlink.app.test` с устройства снял):
  1. **«Вариант не запомнился»** — `NetworkPresets.IsWifi` определял сеть по
     `ConnectivityManager.ActiveNetwork`. При поднятом VPN это сам VPN (`TRANSPORT_VPN`),
     поэтому Wi-Fi считался мобильной сетью, и найденная стратегия сохранялась не в тот
     пресет. Теперь перебираем `GetAllNetworks()`, пропуская VPN и сети без `INTERNET` (IMS).
  2. **Подбор не останавливался** — `StrategyAutotune.RunCoreAsync` останавливался только на
     полном счёте `3/3`/`4/4` (недостижим: `rr*` не отвечают на `/generate_204`). Теперь порог
     `GoodEnoughScore = 2` + ранний выход из цикла доменов.
  3. **`redirector.googlevideo.com` падал по редиректу** — `ProbeAsync` шёл по редиректам
     (`AllowAutoRedirect=true`) на мёртвый `rr*` и падал по таймауту. Теперь `false`: ответ 3xx
     от самого домена — уже успех (SNI не заблокирован).
  4. **Health-check перезапускал подбор зря** — `CheckPageAsync` проверял один строгий
     `www.youtube.com/generate_204`. Теперь 3 домена (сайт + API + превью), порог 2 — подбор
     не перезапускается, если лента/превью живы.
- **Рабочая пара на Wi-Fi «Lena11»:** страница = «Перестановка (TTL 1)» (`DisorderSni`),
  видео = та же. Видео играет (`media_session` PLAYING, position > 0), превью/аватары идут
  (`i.ytimg.com`, `yt3.ggpht.com`, `redirector.googlevideo.com` — сотни байт и более).
- **QUIC-блокировку держать включённой**: обход режет только TCP (ClientHello/SNI), а QUIC
  (HTTP/3) идёт по UDP/443 мимо форвардера; блокировка заставляет приложение перейти на TCP.
- **Грабли:** на усиленном фильтре (~с 23:00 провайдер блокирует `youtubei`/`redirector`/`yt3`)
  подбор по `/generate_204` может не набрать порог 2 и идти по всем 25 стратегиям — это
  блокировка сети, а не баг остановки. Видео-хост `rr*` всегда отдаёт 0 байт по `/generate_204`;
  реальный поток видно по `media_session` и по счётчику байт при закрытии долгого соединения
  (счётчик пишется только при закрытии, поэтому активный поток в лог не попадает).
- **Видео `rr*` — SNI-блок, не IP-блок (25.11.2026):** TCP-подключение к `rr*` проходит, но данные
  не идут (0 байт) — DPI режет по SNI, а не по адресу. Добавлен фейк `FakeSni1` (TTL 1) под
  дистанцию до GGC (1–3 хопа); в логе `видео …: 0 байт — TCP-подключение прошло, вероятен
  SNI-блок`. `SelfTest forwardertls` — 26/26.
- **Пробник на реальные URL, а не `/generate_204` (25.11.2026):** `/generate_204` возвращает
  пустой ответ (0 байт) и давал ложные провалы — health-check перезапускал подбор, хотя лента
  и превью шли. Теперь страница проверяется по `www.youtube.com/` + реальному превью
  `i.ytimg.com/vi/…/hqdefault.jpg` + `youtubei.googleapis.com/youtubei/v1/browse`; видео — по
  **реальной ссылке `videoplayback`** (`redirector.googlevideo.com/videoplayback?id=jNQXAC9IVRw
  &itag=18` → rr*-узел), успех — только 200 + ≥4 КБ реальных байт. После этого health-check
  корректно пишет «страница открылась, стратегия рабочая».
- **Вывод по видео (25.11.2026):** `FakeSni1` (TTL 1) видео не пробивает (rr* всё равно 0 байт,
  MD5 в ядре выключен); разрешение QUIC (UDP/443 напрямую) тоже не помогает — режется тот же SNI.
  QUIC-блокировку держать включённой. Видео флапает вместе с фильтром провайдера: на слабом
  фильтре `redirector.googlevideo.com` отдаёт байты и ролик идёт, на усиленном — 0 байт (SNI-блок).
  Рабочая стратегия — `DisorderSni` («Перестановка (TTL 1)»), отдельная видео-стратегия не нужна
  («Как для страниц»). Без сервера видео на усиленном фильтре стабильно не поднять; UDP-fake для
  QUIC (нужен UDP ASSOCIATE в форвардере) — возможный, но большой следующий шаг.
- **Исправлен цикл перезапусков туннеля (25.11.2026):** на усиленном фильтре health-check
  не открывал страницу → автоподбор находил ту же `DisorderSni` → `StopTunnel()+StartBypass()` →
  health-check снова падал → цикл каждые ~50 с. Фикс: если автоподбор нашёл ту же стратегию
  (`pageStrategy.Mode == ForwarderHost.Mode`), туннель **не перезапускается**; плюс
  `_lastAutoTuneUtc` сделан `static`, чтобы кулдаун 15 мин переживал пересоздание службы.

## TUN-обход Android: OOB, автоподбор и слот видео (24.11.2026)

- **OOB (срочный байт) работает и для страниц, и для видео — на Wi-Fi и на LTE.** Проверено
  пользователем на мобильной сети: YouTube-приложение играло ролик (позиция 11:22, `media_session`
  `PAUSED position=682731`). Автоподбор выбирает OOB для страниц; видео идёт на той же стратегии.
- Ранее был сделан неверный вывод «видео заблокировано»: проверял Chrome mobile web (там плеер
  капризный), автоподбор — по TLS-пробе `/generate_204` на медиасервере `rr*` (он не отвечает на
  этот путь), а счётчик байт писал только при **закрытии** соединения — успешный долгий поток
  в лог не попадал. Правильно: проверять воспроизведение в приложении YouTube (`media_session`)
  или качать реальный `videoplayback`-URL.
- **Режимы взаимоисключающие (24.11.2026):** `VpnStarter.CanStartBypass/CanStartServer` + проверки
  в `BypassActivity`, `MainActivity` (кнопки сервисов и результат разрешения VPN), `RejectedActivity`,
  `TelegramActivity`. В `TunnelService` — страховка: новый режим поверх работающего игнорируется
  с записью в журнал. Плитка быстрых настроек и автозапуск (`StartPreferred`) поднимают
  **последний** режим (обход или сервер), а не всегда сервер.
- **Страница YouTube:** в целевые домены добавлены `youtubei.googleapis.com`,
  `youtube.googleapis.com`, `gstatic.com`, `googleusercontent.com`, а видео-хосты (`i.ytimg.com`,
  `yt3.ggpht.com`) теперь тоже фрагментируются (раньше проходили напрямую). После этого страница
  догружается: рекомендации/аватары идут (`yt3.ggpht.com` 9,7 КБ), видео качается
  (`rr3---sn-…googlevideo.com` — 759 096 байт). Если приложение YouTube было подключено
  к прокси-серверу, TUN-обход не работает — сначала «Отключить» на главном экране.
- **Автоподбор (24.11.2026):** одна кнопка «Подобрать всё» — сначала все стратегии по доменам
  страницы (`www.youtube.com`, `youtubei.googleapis.com`, `i.ytimg.com`), сохраняет рабочую,
  затем по доменам видео (`redirector.googlevideo.com`, `yt3.ggpht.com`, `rr2/rr3---…googlevideo.com`),
  сохраняет видео-стратегию (если видео не нашлось — берётся стратегия страницы), и сразу включает
  обход. Домены проверяются как у приложения, не как у браузера; для API/превью успех — любой
  HTTP-ответ (<500). После включения обхода служба через 10 с проверяет страницу через свой
  форвардер: если не открылась — **сама** запускает подбор (страница, затем видео), сохраняет
  в пресет сети и перезапускает обход (кулдаун 15 мин). Замер 24.11.2026: по доменам приложения
  лучшей оказалась «Перестановка (TTL 1)» 2/4, а не OOB — поэтому автоподбор обязателен.
- **Пресеты по сети (24.11.2026):** `TunBypassStrategyWifi/Mobile` и
  `TunBypassVideoStrategyWifi/Mobile` + `NetworkPresets` (определяет Wi-Fi/мобильную по
  `ConnectivityManager`). Экран «TUN-обход» показывает текущий пресет, автоподбор сохраняет
  в пресет текущей сети. По умолчанию и для страниц, и для видео — **OOB**; он помечен
  «РЕКОМЕНДУЕТСЯ» и стоит первым. Видео проверять в приложении YouTube (`media_session`),
  а не в Chrome mobile web.
- `StrategyAutotune` на телефоне: поднимает форвардер со стратегией и делает HTTPS-запросы через
  SOCKS5 к `www.youtube.com` и `discord.com`; выбирает лучшую для текущей сети. Видео-пробу
  убрали — медиасервер не отвечает на `/generate_204`, результат был ложным.
- **Видео-слот:** `TunBypassVideoStrategy` + селектор «Стратегия для видео» в `BypassActivity`;
  пусто = как для страниц. По умолчанию OOB, ручной выбор сохраняется.
- Fake с TTL проверен пошагово: TTL 8 → `ERR_SSL_PROTOCOL_ERROR` (фейк доходит до сервера),
  TTL 4 → таймаут, TTL 5/6/7 — без эффекта. `TCP_MD5SIG` на телефоне недоступен
  (`setsockopt` = 92, `ENOPROTOOPT`), поэтому fake как на ПК не воспроизвести.
  Перестановка («disorder») в обычном TCP-сокете невозможна — `DisorderSni` удалена.
- Из ByeByeDPI/FAQ (полезное): современные ТСПУ **склеивают TCP-поток**, поэтому нужен fake
  и `--auto=ssl_err`; QUIC и IPv6 выключать; Wi-Fi и LTE подбирать **отдельно**; при NXDOMAIN
  включать Private DNS (DoT).
- На LTE без DoT `youtube.com` не резолвился (`DNS_PROBE_FINISHED_NXDOMAIN`). С Private DNS
  `dns.google` резолвинг восстановлен; **приложение YouTube и видео работают через OOB** на LTE.
  Chrome mobile web на LTE может отдавать `ERR_CONNECTION_RESET/ERR_TIMED_OUT` — это поведение
  браузера/плеера, не приговора обходу.
- **Вывод:** локальный обход (OOB) достаточен для страниц и видео и на Wi-Fi, и на LTE. Сервер
  нужен для GeoIP-сервисов (ChatGPT и т.п.) и как резерв, когда ТСПУ обновит сигнатуры.
- `TunBypassAllHosts` — резать все TLS-хосты; `SplitSniBand` (4 сегмента), `SplitSniEnd`,
  `SplitStagger` (1/6/11 байт), `SplitSlow` (пауза 40 мс) — дополнительные разрезы.
- Исправлен краш выбора стратегии: лямбда карточки захватывала переменную цикла `for`, после
  отрисовки `_selected` становился `Count`. Теперь индекс копируется, перед запуском — проверка.
- Проверки: `SelfTest forwardertls` — настоящее TLS-рукопожатие через каждую стратегию (15/15),
  `forwarder`, `desync`, `parsers`, `checkconfigs` — в порядке.
- Тестовая сборка: `build\publish-android.ps1 -TestBuild` → `release\VieNLink-1.3.52-test.apk`
  (`com.vienlink.app.test`), ставится рядом с обычной. Проверять: «Обход» → «TUN-обход» →
  «Подобрать» → «Включить обход» → YouTube в Chrome.
- **Дальше:** отдельные пресеты стратегий для Wi-Fi и LTE (сейчас одно значение, автоподбор
  на другой сети его перезаписывает) и ручной выбор видео-стратегии в UI.

## Релиз 1.3.52 (24.11.2026) — источники по умолчанию и счётчики

- **Версия 1.3.52 / 10352 опубликована** (pre-release): `v1.3.52-beta` (Windows:
  `VieNLink-1.3.52-setup.exe`, `win-x64.zip`, `SHA256SUMS.txt`), `v1.3.52-android`
  (`VieNLink-1.3.52-phone.apk` + `.sha256`), `v1.3.52-android-tv`
  (`VieNLink-1.3.52-tv-arm32.apk` + `.sha256`). Магазинные `-store.apk`/`.aab` (10352)
  собраны, в RuStore/Play не публикуются. Тег всех релизов — коммит `3de05fd`.
- **Источники:** 9 новых списков в `NodeSources.DefaultSources()` (см. раздел ниже).
  Новые источники **добавляются к текущим** при чтении `sources.dat`, а не заменяют файл:
  после обновления на ПК осталось 50 источников (все прежние + 9), на планшете — 39
  (было 30 + 9). Пользовательские подписки (`IsMine`) сохраняются.
- **ПК:** подписи счётчиков — «из N в списке» рядом со щитом, подсказка про правило часа,
  нижняя строка показывает общий счётчик доступных.
- **Проверено:** все ссылки релизов отдают HTTP 200, setup/exe — `CN=VieN` (Valid),
  APK — `CN=VieNLink`; 1.3.52 установлена на ПК и планшет (версия 10352, источники
  не сброшены). Сборка — 0 ошибок, `SelfTest parsers/statuslogic` — в порядке.
- `SHA256SUMS.txt` (Windows): setup `6F4B23…828F6D`, ZIP `0F8DBF…37AD23`.

## Релиз 1.3.50 (24.11.2026) — адаптивный интерфейс Android и ПК

- **Версия 1.3.50 / 10350** опубликована: `v1.3.50-beta` (Windows: `setup.exe`,
  `win-x64.zip`, `SHA256SUMS.txt`), `v1.3.50-android` (`-phone.apk` + `.sha256`),
  `v1.3.50-android-tv` (`-tv-arm32.apk` + `.sha256`). Магазинные `-store.apk`/`.aab`
  собраны (10350), в GitHub не выкладывались — по правилу, при следующей публикации
  в RuStore/Play брать их из `release\`.
- **Android:** адаптация под экраны и системный шрифт (см. следующий раздел), шапка
  главного экрана помещается на 360×640dp, ничего не обрезается на 320dp и при
  шрифте 1.3. Проверено на телефоне RMX5120 (360×784dp, шрифт 1.0 и 1.3) и эмуляторах
  320/360dp, на планшете Lenovo TB-J706F (1280×800dp, шрифт 1.15). Установлено:
  планшет и эмулятор `vienlink-phone-360` (1.3.50); телефон отключился от adb до
  установки — поставить `release\VieNLink-1.3.50-phone.apk`, когда подключится.
- **Windows:** окно подстраивается под рабочую область, счётчики шапки переносятся,
  вкладки прокручиваются, ряды кнопок «Отсева»/TUN-обхода переносятся, нижняя строка
  в колонках. Собрано `setup.exe` 93.4 МБ и ZIP 101.5 МБ, подпись `CN=VieN` проверена.
- **Исходники:** коммит в `main` с этой версией; теги релизов указывают на него.
  В коммит вошли и накопившиеся локальные правки прошлых сессий: `NodeTester.cs`
  (подтверждение провала проверяет ещё Telegram/Discord) и `MainWindow.ProductFeatures.cs`
  (значки сервисов в шапке ПК) — они уже были в сборках 1.3.49.
- **Грабли публикации:** `gh` в этой среде не находил git; git есть только внутри
  Visual Studio — `…\Team Explorer\Git\cmd\git.exe`. Релизы можно создавать через
  `gh release create --repo VieNchikkk/VieNLink` (без локального remote), а коммит/пуш —
  этим git с `http.extraHeader="AUTHORIZATION: bearer <gh auth token>"`.
- **Проверено:** все ссылки релизов отдают HTTP 200; APK подписаны ключом `CN=VieNLink`
  (`versionCode` 10350, телефон arm64+x86_64, ТВ armeabi-v7a), Windows `setup.exe` — `CN=VieN`,
  магазинные APK/AAB без `REQUEST_INSTALL_PACKAGES`. Теги всех трёх релизов — на коммите
  `daf100e`. Телефон `RMX5120` на момент установки отключился от adb; планшет и эмулятор
  `vienlink-phone-360` обновлены до 1.3.50 и запускаются (шапка влезает, версия `v1.3.50`).
- `SHA256SUMS.txt` (Windows): setup `30A5BD…D87E`, ZIP `5EF5EB…1510`.
  Телефон `E2C407…02DD`, ТВ `D7C74A…CD92` (см. `.sha256` рядом с файлами).

## ПК: подписи счётчиков (24.11.2026, версия не поднималась)

- **Симптом:** в шапке «щит 12», следом «Серверы: 26» — выглядело как ошибка счёта.
  Числа верны: 26 — все записи кэша со статусом `Working`, 12 — `IsCountable`. Разница
  14 записей: их последняя удачная проверка была ~10,5 ч назад, и часовое окно
  `WorkingDeadAfterMinutes` их уже не пропускает (при этом из рабочего списка они ещё
  не удалены — ждут перепроверки).
- **Правки (только отображение, подсчёт не менялся):** рядом со щитом теперь
  «из N в списке»; подсказка щита объясняет правило часа и подтверждённого провала;
  нижняя строка после партии показывает общий счётчик «Доступных серверов: N»,
  а не «рабочих» последней партии (давало 13 против щита 12).
- Проверено: `dotnet build VieNLink` — 0 ошибок, `SelfTest statuslogic` — всё в порядке.
- Собрано `build\publish-installer.ps1` (setup.exe + ZIP 1.3.51, подпись `CN=VieN` — Valid)
  и установлено поверх локальной 1.3.51 (`%LOCALAPPDATA%\Programs\VieNLink`); `SHA256SUMS.txt`
  пересчитан под новые setup/ZIP. На запущенном приложении шапка показывает
  «🛡11 из 25 в списке». Правки вошли в **1.3.52**; локальные сборки ПК и Android
  (планшет Lenovo, 39 источников) обновлены.

## Источники серверов (24.11.2026, версия не поднималась)

- **Добавлены 9 активных источников** (все скачались после установки, приложение проверяет
  их в фоне):
  - `igareck/vpn-configs-for-russia` — чёрные списки РФ VLESS (900), SS/Hy2/VMess/Trojan (616),
    белые списки Reality для мобильных (150). 9,8 тыс. звёзд, файлы обновлены 24.11.2026.
  - `kort0881/vpn-vless-configs-russia` — RU-SNI VLESS (479), обновлён 24.11.2026.
  - `Dima198987/vless-neko-subscription` — 257 серверов, по статистике приложения 13 рабочих (5,1 %).
  - `mehrtat/vless-collector` — 225 серверов, 7 рабочих (3,1 %).
  - `Mahdi0024/ProxyCollector` — 350, автор проверяет серверы, обновлён 23.11.2026.
  - `LeilaoMi/AutoMergePublicNodes-Optimized` — 255, отбор через sing-box.
  - `awesome-vpn/awesome-vpn` — 34, 7 тыс. звёзд, ежедневное обновление.
- **Не добавлены:** `Hidashimora/free-vpn-anti-rkn` (файл `configs/vpn.txt` от 11.02.2026),
  `V2RayRoot/V2RayConfig` (`Config/vless.txt` от 05.07.2026), `alireza786786/Free-V2ray-Configs`
  (raw отдаёт 404, репозиторий недоступен).
- **Проверка:** быстрый прогон `SelfTest sourceprobe` по 25 верхним серверам новых списков дал
  0 рабочих — при обычной доле 0,1–3 % это ожидаемо; окончательное решение даёт накопленная
  статистика приложения. После запуска: 50 источников, в списке 5000 серверов (лимит),
  отброшено 27 957 лишних. Через несколько минут в рабочем списке (21 сервер) уже были
  серверы из `igareck` и `mehrtat`.
- Собрано `publish-installer.ps1` и установлено; `SHA256SUMS.txt` пересчитан.
- Источники входят через `NodeSources.DefaultSources()` (строки 460–468): новые установки
  получают их сразу, существующие — слиянием при чтении `sources.dat` (файл не заменяется).
  Опубликованы в **1.3.52**; в 1.3.51 их не было.

## Android: адаптивный интерфейс и эмуляторы (24.11.2026, версия не поднималась)

- **Запрос:** «интерфейс со всеми кнопками и надписями адаптировать под разные разрешения;
  вся основная шапка с управлением главного экрана должна помещаться целиком».
- **Симптомы (проверено на устройстве через `uiautomator dump`):** на 320dp и/или системном
  шрифте 1.3 «выключить» обрезалась, версия `v1.3.49` переносилась по буквам, значки сервисов
  и подпись «БЫСТРОЕ ПОДКЛЮЧЕНИЕ» выдавливали друг друга, а шапка (≈600dp) не влезала на
  экран 360×640dp.
- **`DeviceProfile`** теперь считает реальные `WidthDp`/`HeightDp`/`SmallestWidthDp`,
  `IsLandscape`, `IsCompact` (<360dp), `IsShort` (<520dp). `Ui.LayoutScale`: 0.92 на узком
  телефоне и ×0.94 на низком экране; `Ui.FontLimit` ограничивает системный «Размер текста»
  (телефон 1.28, ТВ 1.12), чтобы подписи не рвали ряды кнопок.
- **`Ui`**: `Sp` учитывает `FontLimit`; новые `Share`/`ShareHeight` (доля экрана с пределом),
  `StyleSystemText` (CheckBox/RadioButton/Button/EditText — раньше системный масштаб не был
  ограничен), `ApplyInsets` (реальные `WindowInsets` + вырез, с откатом на высоты из ресурсов).
  У `Text`/`Title` выключено лишнее поле шрифта; `Title` — одна строка с многоточием.
- **Шапка главного экрана** компактнее: «Выход» и «Трафик» — в одной строке; «СЕРВЕР ОТКРЫВАЕТ»
  и значки сервисов — в одной строке (значки в `HorizontalScrollView`); MTProto и «Добавить
  сервер» — один ряд (`MTProto` + `Добавить сервер`, на узком — «Добавить»); уменьшены отступы.
  Статус-строка: текст с `weight 1` и многоточием, кнопки 52×40dp прижаты к правому краю
  (нет фиксированной ширины 125dp и распорки). Итог: шапка ≈ 493dp и целиком влезает на
  360×640dp, в том числе при шрифте 1.3 (проверено).
- **Поворот/размер окна:** `BaseActivity.OnConfigurationChanged` пересчитывает метрики;
  `MainActivity` перестраивает оболочку (`BuildShell`) и вкладку, поэтому две колонки на
  планшете и одна на телефоне всегда соответствуют текущему экрану. `FontScale` добавлен в
  `ConfigurationChanges`.
- **Прочие экраны:** журнал — высота 42% экрана (было 460dp), `TunnelActivity`/`BypassActivity`/
  `SettingsActivity`/`LogActivity`/`SourcesActivity` — размеры текста через `Ui.Sp`;
  длинные заголовки сокращаются на узком экране («Отсев», «MTProto»).
- **Проверено (Android):** `dotnet build VieNLink.Android` — 0 ошибок. Установлено на телефон
  (RMX5120, 360×784dp) и эмуляторы: 360×640dp (шрифт 1.0 и 1.3 — шапка влезает),
  320×667dp (шрифт 1.0 и 1.3 — без обрезки), планшет 1280×800dp (две колонки, шапка слева).
  Все экраны прогнаны скриптом (`uiautomator dump`) на 320dp + системный шрифт 1.3:
  вкладки «Подключение/Обход/Инструменты/Настройки» и экраны «Серверы», «Источники»,
  «Настройки», «TUN-обход», «Туннелирование», «MTProto», «Отсев», «Журнал», «О программе»,
  «Лицензия», «Выбор приложений» — ни одна подпись не выходит за край экрана.
  Реальный планшет Lenovo TB-J706F (1280×800dp, системный шрифт 1.15): шапка слева влезает
  целиком, второстепенные экраны ограничены 900dp и стоят по центру (проверено на «Серверах»
  и «Настройках»). ADB по Wi-Fi после сопряжения: `adb pair 192.168.3.14:43939 <код>` →
  `adb connect 192.168.3.14:36765` (порт меняется при каждом включении отладки).
- **Проверено (ПК):** `dotnet build VieNLink` — 0 ошибок. Окно подстраивается под рабочую
  область (`MainWindow.Layout.cs`): на большом мониторе 980×680, на маленьком — меньше,
  минимум `min(953, area.Width-24) × min(620, area.Height-24)`; раньше жёсткий минимум
  953×620 выносил окно за нижний край на 1366×768 при масштабе 125–150 %.
  Счётчики в шапке — `WrapPanel` (переносятся, а не обрезаются), вкладки — в горизонтальной
  прокрутке (`Styles.xaml`), нижняя строка разложена по колонкам с многоточием, ряды кнопок
  в «Отсеве» и TUN-обходе — `WrapPanel`. Запуск на 1920×1032dp: окно 980×680, UI Automation
  не нашёл ни одного элемента за пределами окна, вкладка «Инструменты» выбирается.
  Экран меньше рабочего стола на этом ПК не воспроизвести (проверена логика подгонки).
- **Не проверялось в этом проходе:** ТВ (устройство было не подключено, отдельный ТВ-образ
  эмулятора не ставился) — ветки `IsTelevision` не менялись, шапка там тоже стала компактнее,
  но на 960×540dp она по-прежнему прокручивается (две колонки).
- **Эмуляторы для тестов** (`%LOCALAPPDATA%\android-sdk`): `emulator`, образ
  `system-images;android-36;google_apis;x86_64`, AVD `vienlink-phone-320` (Nexus S),
  `vienlink-phone-360` (Nexus 5), `vienlink-phone-411` (Pixel 7), `vienlink-tablet-600`
  (Medium Tablet). Запуск: `emulator -avd vienlink-phone-360`; проверка раскладки —
  `adb shell uiautomator dump` (в XML видны `bounds` всех кнопок). Шрифт/размер для проверки:
  `adb shell settings put system font_scale 1.3`, `adb shell wm size 960x2000`.
  **Грабли:** в AVD-образе нет `libgojni.so` под x86_64 — UI и раскладка работают, но VPN-ядро
  на эмуляторе не поднимется; для проверки соединения — только реальное устройство.
- **Открыто:** релиз не публиковался, `versionCode` не менялся. Тестовый APK — Debug,
  переподписанный ключом `CN=VieNLink` (ставится поверх 1.3.49 без потери данных).

## Релиз 1.3.49 (24.11.2026) — фиксы шапки Android

- **Версия 1.3.49 / 10349** опубликована: `v1.3.49-beta` (Windows: `setup.exe`, `win-x64.zip`,
  `SHA256SUMS.txt`), `v1.3.49-android` (`-phone.apk` + `.sha256`), `v1.3.49-android-tv`
  (`-tv-arm32.apk` + `.sha256`). Магазинные `-store.apk`/`.aab` собраны (10349), не выкладывались.
  Телефон и планшет обновлены через `adb install` до 1.3.49.
- **Android, блок сервера.** Кнопки «сменить» (стрелка) и «выключить» (питание, 52×40dp) видны
  всегда: без активности — приглушены (`Alpha=0.4`) и неактивны (`Enabled=false`), поэтому при
  подключении ничего не прыгает и не обрезается. Статус — 13f, `VPN отключён`/`Подключено`,
  фикс. ширина 125dp (`SetMinimumWidth`). Пинг — сразу за названием (`_delayText` без weight,
  у имени `SetMaxWidth(200)`).
- **Что чинили:** «выключить» обрезалась справа (статус + две кнопки шире блока — уменьшили),
  пинг был прижат к правому краю.
- **Windows** — без функциональных изменений (пересборка на 1.3.49).

## Релиз 1.3.48 (24.11.2026) — шапка Android, отсев

- **Версия 1.3.48 / 10348** опубликована: `v1.3.48-beta` (Windows: `setup.exe`, `win-x64.zip`,
  `SHA256SUMS.txt`), `v1.3.48-android` (`-phone.apk` + `.sha256`), `v1.3.48-android-tv`
  (`-tv-arm32.apk` + `.sha256`). Магазинные `-store.apk`/`.aab` собраны (versionCode 10348),
  в GitHub не выкладывались. Телефон и планшет обновлены через `adb install` до 1.3.48.
- **Android, шапка.** Информация о сервере собрана в отдельный блок (`nodeCard` в
  `MainActivity.BuildHeader`): сверху строка статуса («● Подключено») с компактными кнопками
  «сменить» (значок-стрелка + мелкая подпись) и «выключить» (значок питания) — одинакового
  размера, не сдвигают текст; затем имя+пинг, адрес/скорость/звёзды (цветные через
  `SpannableString`), выход, трафик и «СЕРВЕР ОТКРЫВАЕТ» со значками YT/TG/DS/Другие.
  Высота стабильна: строка статуса фикс. высоты, полоса значков есть всегда (пусто → «—»).
- **Android, прочее.** Кнопки сервисов перенесены из «Подключения» в шапку со счётчиками,
  «Быстрое подключение» и «рабочих серверов» — в одной рамке (дельта +N/−N), уникальная
  версия справа от названия, подпись «Прокси, обход…» убрана, логотип выше. MTProto — в шапке.
- **Отсев (Android).** `NodeTester.ConfirmOnceAsync` проверяет Telegram и Discord, как на ПК.
- **Windows.** В карточке подключения шапки — значки сервисов сервера (YT/TG/DS/Другие).
- Следующий шаг: при необходимости — публикация магазинных сборок (RuStore/Play), ТВ-обновление
  на устройстве (`-tv-arm32.apk` собран). Размеры/отступы блока — по вкусу владельца.

## Android: рабочие серверы в отсеве — правка подтверждения провала (24.11.2026)

- **Симптом:** на Android в «Отсев — Перепроверка» попадают серверы, которые реально
  открывают сайты; на ПК отсев стабилен.
- **Причина (найдена по коду):** последняя защита от ложного «мёртвого» сервера —
  `NodeTester.ConfirmOnceAsync` (подтверждение провала после партии в процессе `:probe`) —
  на Android проверяла только **Cloudflare и YouTube**, а на ПК (`ProxyManager.ConfirmOnceAsync`)
  — Cloudflare, YouTube и **Telegram**. Рабочий сервер, который после партии открыл только
  Telegram/Discord, на Android считался мёртвым, на ПК — нет.
- **Исправление:** в `VieNLink.Android/NodeTester.cs` список подтверждения расширен до
  Cloudflare + YouTube + Telegram (`t.me`, `web.telegram.org`) + Discord, а в блоке
  «подтверждён» добавлена запись `DiscordOk` (раньше флаг не обновлялся).
- **Проверено:** `dotnet build VieNLink.Android` (локальный dotnet c android workload) — 0 ошибок.
- **Открытый вопрос (наблюдать):** если ложный отсев повторится, причина может быть в DNS
  пробного ядра `:probe` (пакетная проверка использует UDP `77.88.8.8`, перепроверка отсева —
  TCP через сервер): при недоступном `77.88.8.8` на мобильной сети пакетная проверка ложно
  валит рабочие серверы. Нужны логи `probe`/`test` с устройства для подтверждения.

## Android: в шапке — значки сервисов подключённого сервера (24.11.2026)

- **Запрос:** видеть в шапке главной страницы, какие сервисы открывает текущий сервер
  (как бейджи сервисов в карточке отсева).
- **Сделано:** в `VieNLink.Android/MainActivity.cs`, в информационный блок шапки (под
  «Трафик») добавлен блок «СЕРВЕР ОТКРЫВАЕТ» — иконка + подпись для каждого сервиса,
  который открывает выбранный/подключённый сервер: YouTube, Telegram, Discord, универсальный
  («Сайты», на ТВ — «Zona»). Telegram/Discord на ТВ не показываются.
- **Логика:** `UpdateServerServices` в `RefreshHeader` берёт `NodeStore.Selected`, показывает
  блок только при активном туннеле; значки пересобираются лишь при смене сервера/его отметок
  (подпись в `_serverServicesSignature`), поэтому шапка не аллоцирует View каждые 3 с.
  Это про конкретный сервер, в отличие от счётчиков ниже («сколько серверов готовы к сервису»).
- **Проверено:** `dotnet build VieNLink.Android` — 0 ошибок.

## Браузер вынесен в отдельное приложение (24.11.2026)

- **`VieNLink.Browser`** — самостоятельный WPF-проект (WebView2) со своей версией
  (`build/BrowserVersion.props`, сейчас 1.0.0) и установщиком (`build/publish-browser.ps1`,
  `build/browser-installer.iss`). Локальные артефакты: `release\VieNLink-Browser-1.0.0-setup.exe`
  и `-win-x64.zip`. **На GitHub браузер пока не публикуется** (решение владельца).
- **Связь с VPN — named pipe `VieNLink.Vpn`**: `VpnPipeServer` в `VieNLink.exe` отдаёт состояние
  (`Available/Connected/Held/Busy/Server/Delay/Zapret/Desync/Mode`) и принимает команды
  `connect/disconnect/switch/zapret/desync/open`; `VpnClient` в браузере опрашивает раз в 2 с.
  Браузер ядро не запускает — поэтому обновления VPN и браузера независимы.
- **Проверка установки VPN в браузере** (`VpnInstaller`): ищет `VieNLink.exe` рядом, в
  `%LOCALAPPDATA%\Programs\VieNLink`, `Program Files` и по записям Uninstall; если нет —
  предлагает скачать установщик с GitHub (API + зеркала) и поставить; если версия < 1.3.47
  (нет канала) — предлагает обновиться. Канал появился в **1.3.47**, она опубликована
  (`v1.3.47-beta`), поэтому автообновление теперь ведёт на рабочую версию.
- **Стартовая страница** — как в Яндекс Браузере: градиентные обои, крупная строка
  «Введите запрос или адрес», чипы сервисов, плитки с favicon (или буквой), режим «Изменить»:
  строка «адрес или название сайта», добавление, ✎ переименование и ✕ удаление своих плиток.
- **Панель VPN** в браузере: статус, подключиться/отключиться, «Другой сервер», «Только через
  VPN», сервисы, обходы zapret/свой движок; крепится к левому или правому краю (Ctrl+Shift+V).
- В VPN-приложении кнопка «Браузер» и Ctrl+Shift+B запускают внешний `VieNLink.Browser.exe`.
- Не сделано: светлая рамка браузера под светлую стартовую страницу; публикация браузера;
  коммит разделения в git.

## Seed в релизе + правки отсева (24.11.2026, версия 1.3.45)

- **Seed в релизе**: `SelfTest exportseed` выгружает свежие рабочие серверы в `seed.txt`
  (сейчас 15 ссылок); `NodeSourceService.LoadSeed`/`ParseSeedLinks` читают его и метят «своими».
  ПК подхватывает `seed.txt` рядом с exe при пустом кэше, Android — из `assets/seed.txt`.
  Упаковка: `publish-release.ps1` копирует `seed.txt` в поставку Windows; csproj включает
  `..\seed.txt` условным `AndroidAsset`. Перед релизом — положить свежий `seed.txt` в корень.
- **Отсев, ложные провалы (ПК и Android)**: `ConfirmFailedWorkingAsync` теперь делает **две**
  попытки подтверждения (800 мс между ними), вынесен `ConfirmOnceAsync` (Android
  `NodeTester`, ПК `ProxyManager`); разовая заминка не считается.
- **Диагностика отсева (ПК и Android)**: `RejectedNode.Describe` пишет причину («N провалов
  подряд, последний успех …») в `RejectedNodeStore.Add` и в лог подтверждённого провала.
- **«Вернул → пропал / счётчики не обновились» (ПК и Android)**: при возврате из отсева
  (Android `RejectedActivity.Return`/`RejectedBootCheckService`, ПК `RestoreRejectedNodes`)
  теперь ставится свежий `CheckedAtUtc`, иначе `IsCountable`/`IsUsable` не засчитывали сервер
  (последний успех был старше часа) — сервер возвращался в список, но не показывался
  в счётчиках/«доступных».
- **Релиз 1.3.45 опубликован (24.11.2026)**: pre-release `v1.3.45-beta` (`setup.exe`,
  `win-x64.zip`, `SHA256SUMS.txt`), `v1.3.45-android` (`-phone.apk` + `.sha256`) и
  `v1.3.45-android-tv` (`-tv-arm32.apk` + `.sha256`). Магазинные `-store.apk`/`-store.aab`
  в GitHub не выкладывались (решение владельца), `.idsig` не публикуются.
- **Почему ТВ отдельным релизом**: установленный обновлятор (1.3.44) брал последний
  `*.apk.sha256` в релизе, и при двух APK телефон сверял свой файл с хешем ТВ-сборки
  (ошибка «Контрольная сумма APK не совпала»). В `AndroidUpdate` исправлено (пара «APK ↔ его
  `.sha256`»; atom-фолбэк строит `-phone.apk`/`-tv-arm32.apk` и отбирает тег по платформе, а
  не `-android.apk`, которого нет с 1.3.38).
- **Релиз 1.3.46 опубликован (24.11.2026)**: `v1.3.46-beta`, `v1.3.46-android`
  (`-phone.apk` + `.sha256`), `v1.3.46-android-tv` (`-tv-arm32.apk` + `.sha256`);
  магазинные `-store.apk`/`-store.aab` собраны (`versionCode 10346`), но в GitHub не
  выкладывались. Телефон и планшет обновлены по `adb install -r` до 1.3.46.
  Проверено: atom-фолбэк теперь даёт существующие файлы (`v1.3.46-android` →
  `VieNLink-1.3.46-phone.apk` 44 955 227 Б; ТВ → `-tv-arm32.apk` 40 182 587 Б, HTTP 200).
  Так как у пользователей на 1.3.44/1.3.45 ещё старый обновлятор, 1.3.46 тоже разложен
  по двум релизам; объединять APK в один `…-android` можно начиная со следующей версии.
- **Обновление с телефона (24.11.2026)**: `api.github.com` отдавал `403 rate limit exceeded`,
  зеркала API — тоже 403; JSON иногда приходит через `gh-proxy.com`, иногда помогает только
  atom-лента. Поэтому обновлятор обязан уметь atom-фолбэк (умеет с 1.3.46).

## Улучшение сбора серверов (24.11.2026, локально, версия не поднималась)

Четыре правки в сборе бесплатных источников (P0), проверены на ПК:

- **Каналы Telegram — теперь и серверы.** `SourceKinds.IsServerSource` включает t.me-каналы
  в `CollectAsync` (раньше они были только MTProto). Сайты `SourceKind.MtProto` — по-прежнему
  только прокси. У канала нет даты на GitHub, поэтому `GitHubSourceFreshness.CheckAsync`
  пропускает его (не удаляет). При заблокированном t.me канал в сборе серверов падает с
  подсказкой, не роняя остальные.
- **Кэш дат публикации на диске** — `freshness.json` (`GitHubSourceFreshness.PersistCache`),
  чтобы после перезапуска не жечь квоту GitHub API заново.
- **Условные GET + кэш сырого ответа** — `raw-etags.json` + `rawcache/`. Источник возвращает
  ETag; при 304 список пересобирается из кэша без скачивания, поэтому серверы источника не
  пропадают из `ReplaceNodes`. Текст > 4 МБ не кэшируется.
- **Зеркала для raw-контента** — `FetchRawAsync` после прокси/прямого пробует
  `ghfast.top`/`gh-proxy.com` для `raw.githubusercontent.com`.
- **Разбор `tuic://`** — `LinkParser.ParseTuic` (TUIC v5, sing-box). `ssr://` не добавляем:
  sing-box не умеет ShadowsocksR.
- **Ротация «бесплодных» источников** (след. пункт P1) — `NodeSourceStats.RotateBarrenSources`:
  серверный источник (не мой, не MTProto) с ≥200 серверов и нулём рабочих отключается через
  3 дня после `FirstSeenUtc` и удаляется через 7 дней карантина (`BarrenSinceUtc`).
  `FirstSeenUtc` ставится при загрузке списка (миграция без смены схемы). Решения приходят
  из `CollectAsync` в `SourcesToDisable`/`SourcesToRemove`; применяют `RefreshSourcesCoreAsync`
  (ПК) и `NodeStore.RefreshAsync` (Android).
- **Контент-дедуп источников** (след. пункт P1) — `FetchOutcome.ContentHash` (SHA-256 текста)
  и `NodeSourceStats.DedupMirrors`: источники с одинаковым текстом — зеркала; лучший остаётся,
  автоподобранные зеркала удаляются (`SourcesToRemove`), встроенные просто не дублируют узлы.
- **Telegram-каналы серверов через RSS** — `FetchAsync` разложен на `FetchTelegramAsync`
  (прямой t.me → RSS-зеркала `NodeSourceService.TelegramRssMirrors`, общие с MTProto) и
  `ParseText` (общий разбор). При заблокированном t.me конфиг-каналы дают серверы через RSS
  (проверено: `@v2rayng_config` — 1 сервер вместо нуля). Зеркала перенесены из `MtProtoService`
  в общий `NodeSourceService`, MTProto-путь не менялся.
- **Бюджет обращений к GitHub API** — `GitHubSourceFreshness.ApiBudget` (30 на сбор):
  источники сверх лимита собираются без проверки даты, а не пропускаются. `CheckAsync`
  принимает опциональный `budget`; проверено `statuslogic` (2 теста) и `seed`.
- **«Переехал ≠ умер»** — источник без определяемой даты публикации больше не удаляется
  сразу: карантин (`QuarantineSinceUtc`, отключение через `SourcesToDisable`), удаление —
  `RotateQuarantinedSources` после `QuarantineRemoveAfter` (7 дней). Дата снова появилась —
  карантин снимается. Недоступный API карантин не вызывает. Проверено `statuslogic` (3 теста).
- **Автопоиск сайтов + GitLab/Gitee** — `DiscoverWebAsync` оживлён (дата из адреса →
  `LastPublishedUtc`), `SourceLocation.Host` разбирает GitLab/Gitee raw и свежесть через их
  API; автопоиск теперь ищет и по GitLab/Gitee (поиск → дерево → файлы). `includeWeb=false`
  отключает обход сайтов на ТВ (в `Maintenance`, `MainActivity.Pages`, `SourcesActivity`).
  Windows и Android собираются, `statuslogic`/`parsers` — всё в порядке.

Проверено: `dotnet build` (Core/Win/SelfTest) — 0 ошибок; `SelfTest parsers` — всё в порядке
(добавлены тесты tuic и `IsServerSource`); `SelfTest fetch <raw-url>` — 4803 узла, повторный
запуск вернул те же 4803 из кэша (304-путь работает); `SelfTest seed` — 33 815 узлов из всех
источников, Telegram-каналы корректно упали с подсказкой (t.me недоступен), `freshness.json`
(31 ключ) и `rawcache/` (30 файлов) записаны. Внимание: `seed` перезаписал реальный
`nodes.json` свежими непроверенными узлами — это нормально, далее их проверяет фон.
Android не собирался (правки в общем ядре, платформ-независимые); UI-списки источников на
Android по-прежнему показывают t.me-каналы в разделе MTProto (косметика, сбор идёт корректно).

## ИСПРАВЛЕНО: YouTube/трафик не шёл в VPN на телефоне/планшете (24.11.2026, 1.3.43+)

- **Симптом:** после перехода на Java-платформу (1.3.36+) телефон и планшет подключались,
  показывали выход через сервер, но трафик приложений в туннель не попадал: Chrome/YouTube
  висели, `tun0` почти не рос, в логе ядра только `inbound DNS packet` (без TCP).
- **Причина:** в `VieNLink.Android/Java/VieNLinkJavaBridge.java`, метод `openTun`, счётчик
  добавленных маршрутов считал и **адреса** (`Inet4Address` = 172.19.0.1/30), поэтому
  fallback `addRoute("0.0.0.0", 0)` не срабатывал при пустом `Inet4RouteAddress` (так
  `auto_route: true` и ведёт себя). В VPN-таблице был только собственный подсет
  `172.19.0.0/30` — DNS доходил (на 172.19.0.1), а TCP шёл напрямую.
- **Исправление:** счётчик теперь считает только маршруты (как в C#-платформе `TunnelService.OpenTun`).
- **Проверено:** `dotnet build` — 0 ошибок; собран и установлен на телефон
  (`release\VieNLink-1.3.43-phone.apk`): в VPN-таблице появился `default dev tun0`,
  tun0 RX 3,9 КБ → 5,6 МБ, TCP идёт `inbound/tun → outbound/vless` к YouTube.
- **Релиз 1.3.44:** версия поднята (1.3.44 / 10344), CHANGELOG обновлён, собраны все сборки
  (телефон `-phone.apk`, ТВ `-tv-arm32.apk`, магазинная `-store.apk/.aab`, Windows `setup.exe` + ZIP +
  `SHA256SUMS.txt`). Опубликовано на GitHub: `v1.3.44-beta` (Windows) и `v1.3.44-android`
  (телефон/планшет). Установлено и проверено на телефоне и планшете. ТВ не был подключён по adb —
  `-tv-arm32.apk` собран, но на ТВ не установлен (ТВ этим багом не затронут).

## Планшет и ТВ, адаптивный интерфейс (23.11.2026, 1.3.35+)

- **Форм-фактор:** `DeviceProfile` (телефон / планшет `sw600dp+` / ТВ по `UiMode.TypeTelevision`).
  Телефон — портрет, планшет — `FullSensor`, ТВ — `Landscape`. `Ui.LayoutScale`/`FontScale`
  (ТВ 1.35/1.22, планшет 1.08/1.04), `Ui.IsTelevision` включает подсветку фокуса.
- **Две колонки:** `MainActivity` на больших экранах строит шапку/действия слева
  (`_headerHost`), страницу справа (`_pageHost`), у каждой свой `ScrollView`; на телефоне
  всё как раньше в одной колонке. `MainActivity` ловит `Orientation|ScreenSize|SmallestScreenSize|UiMode`,
  поэтому поворот не пересоздаёт экран.
- **ТВ-сборка:** `build\publish-android.ps1 -TvBuild` → `release\VieNLink-1.3.35-tv.apk`
  (`com.vienlink.app.tv`, «VieNLink TV», Java-платформа). `Store\TvManifest.xml`:
  `LEANBACK_LAUNCHER`, `android:banner="@drawable/tv_banner"`, landscape,
  `touchscreen required=false`; баннер `Resources\drawable-nodpi\tv_banner.png` (320×180).
  Фокус пульта: `StateFocused` в `Ui.Pressable*`, рамка/масштаб у нижней навигации,
  начальный фокус на «Проверить серверы».
- **Android 11 (Lenovo TB-J706F) и AOT:** Release с AOT падал **SIGSEGV (signal 11)**
  через ~1 с после старта (Debug работал). В `csproj` выключены `RunAOTCompilation`
  и `AndroidEnableProfiledAot`; в `publish-android.ps1` есть `-NoAot` (сейчас no-AOT
  по умолчанию через csproj). Планшетная сборка `release\VieNLink-1.3.35-tablet.apk`
  установлена и работает. Старый AOT-артефакт `VieNLink-1.3.35-android.apk` на Android 11
  не ставить.
- **Проверено на планшете:** две колонки (шапка x≈70–1074, страница x≈1143–2525),
  landscape, TUN-обход: `TUN поднят fd=98`, `ping cp.cloudflare.com` — 0 % потерь.
  ADB по Wi-Fi: `192.168.3.14:39821` (Lenovo TB-J706F, Android 11).
- **Телефон:** та же no-AOT adaptive-сборка (`VieNLink-1.3.35-tablet.apk`) установлена
  поверх основной `com.vienlink.app`; данные сохранены. Одна колонка, портрет,
  TUN-обход: `TUN поднят fd=222`, ping 0 %.
- **ТВ Xiaomi подключён:** `192.168.3.10:5555`, `MiTV-MOOQ1` (`tarzan`), Android 11 (SDK 30),
  **только `armeabi-v7a`** (32-бит). `release\VieNLink-1.3.35-tv.apk` (arm64-v8a + x86_64)
  на нём не ставится: `INSTALL_FAILED_NO_MATCHING_ABIS`. Нужна ТВ-сборка под `android-arm`
  и 32-битный `libgojni.so` для текущего AAR: в `Libs\libbox.aar` есть только
  `jni/arm64-v8a/libgojni.so`, а у SFA 1.14.4 библиотека называется `libbox.so` и экспортирует
  `Java_io_nekohasekai_libbox_*` (не подходит к нашему `classes.jar` с пакетом `libbox`).
  Значит нужен свой `gomobile bind -javapkg libbox -target android/arm`: Go SDK есть
  (`%LOCALAPPDATA%\go-sdk`), NDK есть (`%LOCALAPPDATA%\android-ndk`), `gomobile.exe` —
  в `%USERPROFILE%\go\bin`, модульный кэш заполнен (614 МБ); исходники sing-box 1.14.4
  нужно скачать заново.
- **Телевизор почищен** (память/место): PatchWall, Play Фильмы и ТВ, Play Игры, Amazon,
  Netflix, Яндекс.Браузер TV; 12 пакетов отключены (Google Ассистент, TTS, TalkBack,
  заставки, рекомендации, галерея, Alexa и др.). Play Маркет возвращён. Свободно ~1,36 ГБ.
  Полный реестр и пояснения — `docs/tv-cleanup.md`, возврат всего — `build\tv-restore.ps1`.
- **ТВ-клиент собран и работает** (24.11.2026): `release\VieNLink-1.3.35-tv-arm32.apk`
  (`com.vienlink.app.tv`, 38,3 МБ, только `armeabi-v7a`). Проверено на MiTV-MOOQ1:
  запуск с `LEANBACK_LAUNCHER`, две колонки, фокус пульта (D-pad), разрешение VPN с пульта,
  TUN-обход (`TUN поднят fd=87`, ping 0 %), прокси-режим (VPN + health/автопереключение).
  Память: основной процесс ~150 МБ PSS, `:probe` ~41 МБ; CPU в покое 0 %, в партии до ~100 %
  в `:probe`.
- **ТВ-профиль ресурсов:** `VieNLink.Android\ProbeProfile.cs` — лимит 1500 серверов,
  партия 60/6 потоков, `:probe` 6/4, квоты 6 и 4, такт 2 мин, поиск 20/5 мин,
  обслуживание 60 мин, MTProto 5 мин. Проверка «от источника»:
  `NodeFailover.TakeWithSourceCap` (3/6/10 слотов по выходу источника) и
  `NodeSourceStats.BarrenSources` (источники с ≥50 проверками и нулём рабочих не проверяются
  фоном).
- **ТВ: только YouTube и Zona.** Проверяются домены `az1.zona.pub` и `sync.zonasearch.com`
  (взяты из APK `mobi.zona` 3.0.79), Telegram/Discord/MTProto убраны из UI, квот и проверок,
  полный список 18 доменов на ТВ не гоняется. Иконка Zona — `drawable/ic_service_zona.xml`.
  DNS на ТВ — прямой UDP (`explicitDns`): DNS через прокси зацикливался
  (`DNS query loopback in transport[remote]`) на доменных адресах серверов.
  Проверено: `ping apirn1.mzona.net` 0 %, каталог и воспроизведение Zona идут через VPN.

## Android, Java-платформа libbox и тестовая сборка (23.11.2026, 1.3.35+)

- **Зачем:** убрать горячие вызовы ядра из MonoVM. `PlatformInterface` целиком на Java
  (`VieNLink.Android/Java`, package `com.vienlink.platform`): `VieNLinkJavaBridge`
  (один `CommandServer` на процесс, TUN, `protect`, интерфейсы, монитор сети),
  `VieNLinkJavaPlatform`, `VieNLinkServerHandler`, `VieNLinkDnsTransport`.
- **Мост C#:** `JavaBridge.cs` ищет класс через
  `Class.forName(name, false, Application.Context.ClassLoader)` — **не** через
  `Class.forName(name)`, тот берёт boot loader и Java-класс приложения не видит.
  C# вызывает Java только `setService`/`start`/`stop`/`closeTun`/`hasTun`;
  всё остальное ядро дёргает на Java.
- **Сборка:** `-p:AndroidJavaPlatform=true`. **С 24.11.2026 Java-платформа включена
  по умолчанию во все сборки** (`TestBuild=false/true`, ТВ): на телефоне она не даёт
  зависаний MonoVM после фона, проверена на телефоне, планшете и ТВ. Параметр
  `-p:AndroidJavaPlatform=false` остаётся как аварийный откат на C#-платформу.
  `build\publish-android.ps1 -TestBuild` по-прежнему собирает отдельный package
  `com.vienlink.app.test` («VieNLink Test»), но он больше не нужен для проверки Java —
  основная сборка `com.vienlink.app` тоже на Java.
  Для Release Java-классы держит `keep-java.txt` (`-keep class com.vienlink.platform.**`).
- **Проверено на телефоне:** `JavaBridge: VpnService готов`, `CommandServer создан`,
  `TUN поднят fd=210/232`, `StartOrReloadService выполнен`, `inbound/tun`-пакеты,
  health и автопереключение, партии `:probe` — всё через Java; ANR нет.
  Отдельно проверен **TUN-обход без сервера** в Release-тестовой сборке:
  `TUN-обход запущен`, `inbound/tun[tun-bypass-in]`, `ping cp.cloudflare.com` — 0 % потерь.
  Тестовая сборка `release\VieNLink-1.3.35-test.apk` установлена
  (`com.vienlink.app.test`, `versionCode` 10335); обычная Debug-сборка — 0 ошибок.
  Прототип `VieNLink.JavaTest` (отдельный package) удалён: его экран не наследовал
  `BaseActivity` и не фиксировал портрет; в основном клиенте все экраны портретные
  (`RequestedOrientation = Portrait`), системный `accelerometer_rotation` приложение
  не меняет (проверено: 0 до/после запуска и TUN-обхода).
  Тестовая сборка ставит свои данные отдельно, при первом запуске собирает 39 источников
  (~34 000 серверов, в списке 5000) и проверяет их; свежий пул в этот момент был
  в основном мёртвый (0 рабочих в первых партиях), но платформа работает.
- **Дальше:** после проверки тестовой сборки включить Java-платформу в обычной
  (`AndroidJavaPlatform=true` по умолчанию) и вынести в Java split-tunnel
  (`AppRouteMode`/`AllowedPackages` сейчас не передаются — TUN заворачивает все
  приложения, кроме себя). Ветку C# можно оставить как запасную.

## Android, зависание после простоя в фоне (23.11.2026, 1.3.35+)

- **Симптом:** приложение возвращается из фона пустым и не реагирует; система показывает
  ANR `Broadcast of Intent … MAINTENANCE`. На телефоне это воспроизвелось 23.11.2026
  несколько раз (19:50, 20:20, 21:06, 21:50).
- **Причина — не наш код:** в ANR-трейсе главный поток и все управляемые потоки стоят
  в `suspend_signal_handler`/`sigsuspend`, а поток остановки мира — в
  `mono_threads_wait_pending_operations`. Окно не рисуется (`reportedDrawn=false`),
  broadcast не обрабатывается. Это дедлок STW в MonoVM (.NET 10):
  dotnet/runtime#114064 (вытесняющая остановка на pthread-замке bionic) и
  #111485 (attach/GC). В `MainActivity`/`MaintenanceReceiver` его не исправить.
- **Обход:** `VieNLink.Android/Environment.txt` + `<AndroidEnvironment>` в csproj:
  - `MONO_GC_PARAMS=nursery-size=16m` — в 4 раза реже сборки (по умолчанию 4 МБ) и,
    значит, реже вызовы GC-моста, который останавливает мир;
  - `MONO_THREADS_SUSPEND=coop` — кооперативная остановка без вытесняющих сигналов
    и pthread-замков.
  В журнале при старте процесса видно `Mono: GC_PARAMS=…, THREADS_SUSPEND=…` —
  так проверяется, что файл доехал (строка в `VieNLinkApp.OnCreate`).
- **Код:** `EnsureFreshCountersAsync` теперь `async Task` с `CancellationToken`, идёт
  в `Task.Run`, ждёт 2,5 с (окно успевает нарисоваться), все `await` —
  `ConfigureAwait(false)`; `OnPause` отменяет задачу. `UpdateProbeBadge` кэширует
  текст/цвет/фон — больше не создаёт `GradientDrawable` и Java-строку каждые 3 с.
- **Проверено:** HOT-возврат из фона `am start -W` — 86/94/95/97 мс; до правки
  `am start -W` истекал по таймауту 10 с, окно оставалось пустым, `reportedDrawn=false`.
  Фоновая партия продолжается при ушедшем в фон приложении, ANR нет. Тестовый
  signed APK 1.3.35 (`versionCode` 10335) установлен на телефон; версия не поднималась,
  релиз не публиковался.
- **Наблюдать дальше:** если зависание повторится — убрать `MONO_THREADS_SUSPEND=coop`
  и оставить только `nursery-size`. Следующий надёжный шаг — реализовать
  `libbox.PlatformInterface` на Java (`protect`, `OpenTun`, `FindConnectionOwner`),
  чтобы Go-потоки не входили в managed-код и не создавали операции attach:
  это главный источник «pending operations» в этом приложении. Проверять по
  `dumpsys activity lastanr` и `dumpsys dropbox --print data_app_anr`.

## Локальные правки после 1.3.34: счётчики и сводка (23.11.2026)

- **Симптом:** на ПК в шапке щит показывал 3 рабочих, а значки сервисов — 0; на Android
  счётчики показывали серверы, а подключение отвечало «рабочий сервер не нашёлся».
  Причина: щит считал все записи со статусом `Working` (включая устаревшие и с провалом),
  значки — только проверки не старше 5 минут, выбор — тоже только свежие. Партия проверки
  занимает минуты, поэтому значки честно падали в ноль.
- **Решение:** новое правило показа `NodeAvailability.IsCountable` — `Working`, есть
  последний успех, `FailCount == 0`, результат не старше `WorkingDeadAfterMinutes` (60 мин),
  фильтр «Только мои». По нему считают щит и значки на ПК и Android; выбор для подключения
  остался на `IsUsable` (свежие 5 минут). `PickForService`/`BestVerified` (Android) и
  `FindNodeForServiceAsync` (ПК) при занятом пробном ядре возвращают сервер, который
  показывают счётчики, а не null — иначе кнопка говорила «серверов нет».
- **Android, живое обновление:** `:probe` пишет готовые результаты в `probe-live.json`
  (не чаще 2 раз в с; временный файл + `File.Move`), `ProbeClient.ApplyLiveResults`
  применяет новые записи к `NodeStore` прямо по ходу партии; итоговый `Apply` и отсев —
  как прежде. Экран «Серверы» показывает те же «доступные», что и шапка.
- **ПК, цвет:** `NodesSummaryText` («В списке: …») больше не чёрный на тёмном фоне —
  `Foreground` из темы, добавлена подсказка «рабочие / доступные / свежие».
- Проверки: `dotnet build VieNLink` — 0 ошибок, Android — 0 ошибок,
  `SelfTest statuslogic` — в порядке (добавлены проверки `IsCountable`).

## Локальные правки после 1.3.34: свой обход DPI (23.11.2026)

- **Причина «ошибочно определяет стратегию»:** автоподбор своего обхода DPI выбирал
  стратегию по странице YouTube и задержке, потому что проверка видео давала ложный
  «нет». `ProbeVideoDetailAsync` открывал новое TCP-соединение к подписанному адресу
  `videoplayback` и получал HTTP 0 / 0 байт, хотя в браузере видео шло (и наоборот —
  через несколько секунд замирало). Проверка также брала только первый видео-хост
  и считала успехом 1 КБ. Теперь: до 2 разных хостов googlevideo, успех — HTTP 200/206
  и ≥64 КБ, после трёх подряд пустых проверок видео больше не проверяется (экономия
  времени). Автоподбор останавливается сразу, как только видео подтвердилось.
- **Ручной выбор:** список стратегий снова кликабельный (раньше был только для чтения),
  рядом с «Включить обход» — кнопка **«Подобрать заново»**. Ручной выбор сохраняется
  (`AppSettings.DesyncManual`), и при следующем включении автоподбор больше не
  подменяет его сохранённым профилем. Это главный обходной путь, пока проверка видео
  на конкретном провайдере врёт.
- **QUIC-стратегия:** «Только QUIC-фейк» больше не пропускается жёстко. Она проверяется
  QUIC-рукопожатием (`ProbeQuicAsync`, `System.Net.Quic`, h3) и при успехе выбирается
  с выключенной блокировкой QUIC (`DesyncProbeResult.BlockQuic`). На проверенном
  провайдере QUIC заблокирован полностью: рукопожатие не проходит ни напрямую, ни с
  фейком при TTL 2/4/8/64/128 — эта стратегия не помогла, но код теперь универсален.
- **Скорость:** страница видео 12 с (было 25), видео-хост 8 с, HTTP-проба 6 с,
  максимум 2 хоста; перебор останавливается на первом видео; при недоступном
  googlevideo видео для остальных стратегий не проверяется.
- **Факт с ПК 23.11.2026:** видео **реально идёт** со стратегией **№2 «Фейк + multidisorder,
  TTL 64, seq настоящий»** — пользователь перемотал в середину, воспроизведение продолжилось
  с новых байтов. Браузер держит установленные TCP-соединения к `178.176.143.237` и
  `178.176.143.238` (локальные видео-узлы googlevideo), то есть движок до них трафик
  пропускает. Стратегия записана в `bypass-profiles.json` с **Quality 100, VideoOk=true**;
  автоподбор и следующий запуск выбирают именно её (`DesyncStrategy=2`).
- **Почему прямая проверка видео врёт:** `curl` и .NET `HttpClient` (Schannel) при запросе
  `videoplayback` получают 0 байт, хотя браузер играет: ТСПУ/узел пропускает браузерный
  TLS, а YouTube подписывает поток в JS (`n`/PO-токен).
- **Решение — yt-dlp:** `YtDlpVideoProbe` скачивает `yt-dlp.exe` (23 МБ) в
  `%LOCALAPPDATA%\VieNLink\yt-dlp.exe` (GitHub + зеркала `ghfast.top`, `gh-proxy.com`)
  и запускает его с `--extractor-args youtube:player_client=android -f worst[height<=360]
  --max-filesize 6M`. Android-клиент yt-dlp получает подписанный URL и качает реальные
  байты; проверено — **629 172 байта** за доли секунды. В `AutoTuneAsync` после неудачи
  curl вызывается yt-dlp; при ≥64 КБ стратегия получает `VideoOk=true`, перебор
  останавливается, профиль пишется в `bypass-profiles.json` с качеством 100.
  Сейчас там: «Фейк + multidisorder, TTL 64, seq настоящий» — Quality 100, VideoOk=true,
  поэтому автоподбор и следующий запуск выбирают именно её. Проверка yt-dlp не зависит
  от элевации (в отличие от браузерного CDP, который из админ-приложения обрывался).
- **Итог:** обход DPI (#2) рабочий, видео идёт без сервера; автоподбор теперь
  **видит видео** и запоминает рабочую стратегию у всех пользователей. «Подобрать заново»
  проверяет выбранную стратегию первой (`preferredIndex`), поэтому подтверждение занимает
  один проход, а не 15.
- **UI:** стратегии и пресеты zapret — кликабельные плашки-переключатели
  (`StrategyRadioButton`) с подсветкой выбранной; рядом кнопки «Подобрать заново»;
  все кнопки получили градиент, тень, hover/pressed/focus-состояния; вкладки —
  цветные подчёркивания и плашки (`TabItem.Tag` → цвет: подключение/серверы зелёные,
  zapret красный, свой DPI синий, TUN индиго, инструменты бирюзовые, отсев красный);
  шапка больше не дублирует название сервера (имя + отдельный адрес), карточка
  фиксированной ширины `Hidden`, а не `Collapsed`, поэтому кнопки не смещаются;
  выделение вкладок и стратегий — синее (`SelectionSurfaceBrush`), плашки стратегий
  синевато-серые; окно **фиксированного размера 980×680**: края не тянутся
  (`WM_NCHITTEST` → `HTBORDER`), «свернуть/развернуть» работают (проверено
  980×680 → 1936×1048 → 980×680), последняя позиция сохраняется (при свёрнутом —
  по `RestoreBounds`).
- **Zapret — то же самое:** `ZapretService.AutoTuneAsync` теперь тоже проверяет видео
  через `yt-dlp` (после страницы и `redirector.googlevideo.com`), пишет `VideoOk`
  в `ZapretProbeResult` и в профиль (`ZapretProfile` → Quality 100), останавливается на
  реальном видео и проверяет сохранённый пресет первым (`GetPriorityOrder(preferred)`).
  Пресеты кликабельные, есть «Подобрать заново», ручной выбор (`ZapretManual`).
- **Пропажа рабочих серверов без отсева:** причина — `NodeSourceService.LoadCache`
  молча выбрасывал запись `Working` без `DelayMs` и сервисных флагов при `FailCount=0`
  (например, сервер открыл только Cloudflare), а следующая запись `nodes-working.json`
  теряла её совсем; в `nodes-rejected.json` она не попадала. Теперь записи текущей схемы
  сохраняются (удаляются только старые схемы без счётчика, отметки времени и доменов),
  а судьбу сервера решает перепроверка.
- **Android, зависание после фона (23.11.2026):** `MainActivity.OnResume` каждый раз
  вызывал `SelectTab` — полная пересборка страницы (шапка + список). Теперь страница
  пересобирается только после возврата из `SettingsActivity`, обычный возврат — только
  `RefreshHeader` (HOT-старт 156 → 91 мс). Вторая причина — `MaintenanceReceiver`:
  `OnReceive` на главном потоке читал настройки, планировал будильник и держал `GoAsync`
  на всё обслуживание; система давала ANR `Broadcast of Intent … MAINTENANCE`
  (в логах 19:50 и 20:20). Теперь `OnReceive` сразу возвращается, вся работа — в
  `Task.Run`; ручной broadcast завершается `result=0` без ANR.
- **Сборки:** Windows `Release` — 0 ошибок; `SelfTest desync` — 37/37,
  `SelfTest statuslogic` — в порядке (при выключенном обходе; при включённом DPI
  тест «непроверенный удаляется» падает, потому что YouTube/t.me открываются через
  обход — это не ошибка кода); Android signed `Release` APK 1.3.34 собран и
  установлен на телефон (`versionCode=10334`, подпись `CN=VieNLink`).
- **Android, уведомление и шапка (23.11.2026):** в уведомлении туннеля вместо
  нерабочей «Лучший» теперь **«Следующий»** — открывает `MainActivity` с extra
  `nextNode` и использует существующий `SwitchToNextNodeAsync` (выбор сервера
  выбранного сервиса, затем остальные, тёплое переключение через Clash API);
  кнопки уведомления: «Следующий», «Серверы», «Отключить». В виджете кнопка тоже
  переименована в «Следующий». В шапке главного экрана «Авто-проверка» и
  «Сменить сервер» поменяны местами: «Проверить серверы» → [«Авто-проверка» |
  «Поделиться»] → «Сменить сервер» на всю ширину → «Добавить сервер».
  Проверено через `uiautomator`: порядок и подписи совпадают. APK установлен.
- **Файлы:** `VieNLink/DesyncService.cs` (`ProbeVideoDetailAsync`, `ProbeQuicAsync`,
  `AutoTuneAsync`, `GetPriorityOrder(preferredIndex)`, `DesyncProbeResult`),
  `VieNLink/YtDlpVideoProbe.cs` (новый), `VieNLink/MainWindow.Desync.cs`,
  `VieNLink/MainWindow.Zapret.cs`, `VieNLink/MainWindow.ProductFeatures.cs` (шапка),
  `VieNLink/MainWindow.xaml`, `VieNLink/Themes/Styles.xaml`, `DarkTheme.xaml`,
  `LightTheme.xaml`, `VieNLink.Core/Models.cs` (`DesyncManual`),
  `VieNLink.SelfTest/Program.cs` (`videoprobe`, `quicprobe`).
- **Проверки:** компиляция `dotnet build VieNLink\VieNLink.csproj
  -p:OutDir=...` — 0 ошибок; `SelfTest desync` — 37 из 37; `quicprobe` — QUIC заблокирован;
  автоподбор с yt-dlp: «видео да — yt-dlp: 629172 байт», выбран №2, профиль Quality 100.
  Полную сборку и `SelfTest` повторить при закрытом приложении.
- **Зависимость:** yt-dlp (Unlicense) скачивается при первом подборе; добавить в
  `THIRD-PARTY-NOTICES.md` и проверить, что релизный установщик не блокирует его запуск.
- Версия не поднималась (`build/Version.props` — 1.3.34), релиз не публиковался.

## Состояние на 23.11.2026 (1.3.35)

Версия **1.3.35 / 10335** — опубликована (Windows и Android). Вошли локальные правки
после 1.3.34 (свой обход DPI с проверкой видео через yt-dlp, кликабельные стратегии и
оформление ПК, фиксированное окно, возврат пропавших рабочих серверов из кэша,
уведомление Android «Следующий») и правки счётчиков:

- Правило показа `NodeAvailability.IsCountable`: щит и значки сервисов не обнуляются по
  таймеру 5 минут, а уменьшаются по подтверждённому провалу. Выбор для подключения —
  `IsUsable`; при отсутствии свежих кнопка проверяет «считаемые» серверы скрытым ядром.
- Android: `:probe` пишет `probe-live.json`, `ProbeClient.ApplyLiveResults` применяет
  результаты по ходу партии (файл читается только при изменении, без общего замка).
- ПК: `NodesSummaryText` («В списке: …») получил цвет темы.
- ANR 21:06 на телефоне (старый билд, `RegisterWorking` под замком на каждом
  промежуточном результате) — устранён облегчённым live-применением; после установки
  1.3.35 новых ANR не было.

Релизы:

- Windows: `release\VieNLink-1.3.35-setup.exe` (подпись `CN=VieN`) +
  `VieNLink-1.3.35-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.35-beta
- Android: `release\VieNLink-1.3.35-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.35-android
  (установлен на телефон, `versionCode` 10335).
- Магазинные (в RuStore/Play не публикуем): `release\VieNLink-1.3.35-store.apk` и
  `VieNLink-1.3.35-store.aab`.
- Проверки: `dotnet build` — 0 ошибок, Android — 0 ошибок, `SelfTest statuslogic` — в порядке.

## Состояние на 23.11.2026 (1.3.34)

Версия **1.3.34 / 10334** — быстрая фоновая проверка ПК и значки сервисов после запуска.

- ПК: стартовая перепроверка ранее рабочих серверов запускается сразу после чтения кэша
  (`MainWindow.xaml.cs`, `Loaded`), до `AutoRefreshIfStaleAsync`/`AutoTickAsync`: значки
  сервисов заполняются в первые секунды, а не после скачивания источников.
- `ApplyTestedNode` (`MainWindow.IdleTest.cs`): результат проверки переносится на
  актуальный объект сервера по Id, если список пересобрали (`MergeNodes`) во время
  проверки — иначе результат уже проверенной партии терялся.
- ПК, скорость фона: параллельность скрытого ядра 24 в простое / 16 при работе /
  12 при подключении / 3 при обходе (было 12/8/6/2); партия при работе — половина
  `IdleTestBatch`, но не больше 60 (было 30); проход только для перепроверки рабочих —
  до 40 (было 20). `ProxyManager.TestWithApiAsync`: разгон параллельности после первых
  40 серверов больше не требует ≥20 % живых — мёртвая партия это таймауты, они канал
  не занимают.
- Android: без функциональных изменений; `versionCode` 10334, чтобы не отставал.
- Проверки: `dotnet build VieNLink\VieNLink.csproj` — 0 ошибок; `SelfTest statuslogic` —
  в порядке. Собирать при закрытом `VieNLink.exe` (блокирует `bin\...\VieNLink.Core.dll`).
- Релиз 1.3.34: Windows — `release\VieNLink-1.3.34-setup.exe` (подпись `CN=VieN`, Valid) +
  `VieNLink-1.3.34-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.34-beta; Android —
  `release\VieNLink-1.3.34-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.34-android. Магазинные —
  `release\VieNLink-1.3.34-store.apk/.aab` (в RuStore/Play не публикуем).

## Где проект

- Репозиторий: `C:\MyProg\MyrrProxy`, ветка `main`; GitHub:
  https://github.com/VieNchikkk/VieNLink (публичный, GPL-3.0).
- Телефон: realme 16 Pro 5G (Android 16, RMX5120), `adb` по USB, оператор Tele2.
  Серийный номер и SSID в публичные файлы не писать.
- `adb`: `%LOCALAPPDATA%\android-sdk\platform-tools\adb.exe`; сборка Android —
  `%LOCALAPPDATA%\dotnet\dotnet.exe` (в системном SDK нет workload android).
- Ключ подписи Android: `%LOCALAPPDATA%\VieNLink\signing` (`vienlink-android.jks` +
  `android-signing.pass`) — не терять, обновление ставится только поверх той же подписи.

## Состояние на 23.11.2026 (1.3.33)

Версия **1.3.33 / 10333** — автоподключение отсева при запуске.

- Android: `RejectedBootCheckService` после стартовой перепроверки, если VPN
  **выключен**, по очереди поднимает настоящий VPN (TUN + `dnsThroughProxy`) на
  каждый сервер из отсева, ждёт `TunnelState.Running`, возвращает сервер в рабочие
  и **отключает VPN**, затем следующий. Если обычный VPN уже подключён — пропуск:
  второй VpnService на Android одновременно невозможен.
- Ручная «Перепроверить всё» при подключённом VPN идёт через `:probe` (отдельный
  процесс, без VpnService) и текущий VPN не трогает.
- ПК: автоперепроверка отсева в скрытом ядре, текущее подключение не трогается.
- Квоты 20/20, 31+8 источников, DNS 77.88.8.8 / DNS через сервер сохранены.
- Проверено на телефоне 23.11.2026: отсев из 3 серверов, из них два на порту **443**
  (`166.0.25.92:443`, `188.225.46.6:443`) и один на `43000`; все три поднялись,
  возвращены в рабочие, VPN после каждого отключён. После проверки VPN-интерфейсов нет,
  `ping 8.8.8.8` — 0% потерь, обычный интернет работает.
- Релиз 1.3.33: Windows — `release\VieNLink-1.3.33-setup.exe` (подпись `CN=VieN`) +
  `VieNLink-1.3.33-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.33-beta; Android —
  `release\VieNLink-1.3.33-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.33-android. Магазинные —
  `release\VieNLink-1.3.33-store.apk/.aab` (в RuStore/Play не публикуем). APK 1.3.33
  установлен на телефон (`versionCode=10333`).

## Состояние на 23.11.2026 (1.3.32)

Версия **1.3.32 / 10332** — перепроверка отсева без конфликта с VPN.

- Android: `RejectedCheckService` использует отдельный процесс `:probe`
  (`ProbeClient.RecheckRejectedAsync`), по одному серверу, с `DnsThroughProxy=true`.
  VpnService и текущее подключение не трогаются; ручная кнопка работает и при VPN.
- При запуске приложения, после стартовой перепроверки, `RejectedBootCheckService`
  один раз прогоняет отсев тем же `:probe`; если обычный VPN уже подключён — пропуск.
- ПК: `RecheckRejectedAsync` идёт через `HiddenProbeService` на отдельных портах,
  не трогает `ProxyManager.CurrentNode`; автоперепроверка раз в минуту на вкладке отсева.
- DNS ПК — явный 77.88.8.8 (из 1.3.31), Android — 77.88.8.8 для пакетов и DNS через
  сервер для одиночной проверки.
- Квоты 20/20, 31+8 источников.
- Релиз 1.3.32: Windows — `release\VieNLink-1.3.32-setup.exe` (подпись `CN=VieN`) +
  `VieNLink-1.3.32-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.32-beta; Android —
  `release\VieNLink-1.3.32-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.32-android. Магазинные —
  `release\VieNLink-1.3.32-store.apk/.aab` (в RuStore/Play не публикуем). APK 1.3.32
  установлен на телефон (`versionCode=10332`).

## Состояние на 23.11.2026 (1.3.31)

Версия **1.3.31 / 10331** — DNS-проверка ПК через Wi-Fi.

- ПК тоже может стоять за Wi-Fi-роутером с фильтрацией DNS. `HiddenProbeService`
  теперь строит конфиг с `explicitDns: true` — явный **77.88.8.8**, а не системный
  резолвер. Это убирает ложные провалы живых серверов при «плохом» DNS роутера.
- Android без изменений: пакетные пробы — 77.88.8.8, одиночная перепроверка отсева —
  DNS через сам сервер (`dnsThroughProxy`).
- Квоты 20/20, авто-перепроверка отсева (ПК/Android), 31+8 источников сохранены.
- Релиз 1.3.31: Windows — `release\VieNLink-1.3.31-setup.exe` (подпись `CN=VieN`) +
  `VieNLink-1.3.31-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.31-beta; Android —
  `release\VieNLink-1.3.31-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.31-android. Магазинные —
  `release\VieNLink-1.3.31-store.apk/.aab` (в RuStore/Play не публикуем). APK 1.3.31
  установлен на телефон (`versionCode=10331`).

## Состояние на 23.11.2026 (1.3.30)

Версия **1.3.30 / 10330** — паритет ПК и Android.

- ПК, вкладка «Отсев — Перепроверка»: кнопка **«● Авто-перепроверка: вкл»**
  (`AppSettings.AutoRecheckRejected`, по умолчанию true). `OnIdleTick` раз в 5 минут
  вызывает `RecheckRejectedAsync` для всех записей — тот же путь, что и кнопка.
- `RecheckRejectedAsync` теперь сразу возвращает найденные рабочие серверы
  (`RestoreRejectedNodes`), остальные остаются; ничего не удаляется.
- Android: кнопка «● Авто-проверка: вкл» и DNS-исправления из 1.3.29 сохранены.
- Квоты 20/20, `WorkingRecheckMinutes = 5`, 31+8 источников.
- Релиз 1.3.30: Windows — `release\VieNLink-1.3.30-setup.exe` (подпись `CN=VieN`) +
  `VieNLink-1.3.30-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.30-beta; Android —
  `release\VieNLink-1.3.30-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.30-android. Магазинные —
  `release\VieNLink-1.3.30-store.apk/.aab` (в RuStore/Play не публикуем). APK 1.3.30
  установлен на телефон (`versionCode=10330`).

## Состояние на 23.11.2026 (1.3.29)

Версия **1.3.29 / 10329** — видимая кнопка авто-проверки.

- Android, главный экран: под «Проверить серверы» кнопка **«● Авто-проверка: вкл»**.
  `IdleTestEnabled`/`AutoProbe` включены по умолчанию, поэтому она активируется сама
  при запуске; нажатие выключает/включает фоновую проверку серверов и отсева.
  Состояние сохраняется в настройках.
- Авто-проверка отсева — раз в 5 минут, только при отключённом VPN; ручная кнопка
  «Перепроверить всё» делает то же самое в любой момент.
- Проверка отсева — по одному серверу, DNS через сервер (`dnsThroughProxy`), обычные
  пробы — 77.88.8.8.
- Релиз 1.3.29: Windows/Android/магазинные — собрать и опубликовать.

## Состояние на 23.11.2026 (1.3.28)

Версия **1.3.28 / 10328** — автоматическое нажатие «Перепроверить всё».

- `RejectedCheckService` — общий путь для кнопки и фона: временное ядро в основном
  процессе, проверка отсева, успешные серверы возвращаются в рабочие
  (`NodeStore.RestoreRejected`), остальные остаются. Ничего не удаляется.
- `ProbeScheduler` раз в 5 минут вызывает `RejectedCheckService.RecheckAsync`, если
  VPN отключён, фон не занят и в отсеве есть серверы. Это то же действие, что и
  кнопка «Перепроверить всё».
- Кнопка на экране отсева использует тот же `RejectedCheckService`; после проверки
  успешные сразу возвращаются в рабочие.
- **Причина, почему автоматическая проверка расходилась с кнопкой:** кнопка
  «Подключение» строит TUN-конфиг с `dnsThroughProxy: true`, а пробное ядро
  использовало `explicitDns` с 1.1.1.1. На мобильном операторе 1.1.1.1 режется,
  и живые VLESS/Reality-серверы браковались. Теперь `RejectedCheckService` проверяет
  по одному серверу с `dnsThroughProxy: true`, `ProbeService` — тоже; обычный
  `explicitDns` заменён на 77.88.8.8. Автопроверка по-прежнему запускается только
  при отключённом VPN; кнопка «Подключение» из отсева — самый надёжный путь.
- Рабочие серверы — раз в 5 минут, квоты 20/20, вшитые 31+8 источников и исправления
  1.3.25–1.3.27 сохранены.
- Релиз 1.3.28: Windows — `release\VieNLink-1.3.28-setup.exe` (подпись `CN=VieN`) +
  `VieNLink-1.3.28-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.28-beta; Android —
  `release\VieNLink-1.3.28-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.28-android. Магазинные —
  `release\VieNLink-1.3.28-store.apk/.aab` (в RuStore/Play не публикуем). APK 1.3.28
  установлен на телефон (`versionCode=10328`).

## Состояние на 23.11.2026 (1.3.27)

Версия **1.3.27 / 10327** — автоперепроверка отсева и повышенные квоты.

- **Отсев проверяется автоматически раз в 5 минут, по одному серверу.** В партию
  добавляется самый давно проверенный (`NodeData.TriedAtUtc ?? RejectedAtUtc`).
  Открылся — `NodeStore.RestoreRejected` возвращает в рабочие; не открылся — запись
  остаётся в отсеве, обновляются `FailCount`/`TriedAtUtc`. Ничего не удаляется.
- `RejectedNodeStore.Load` больше не фильтрует старые записи; лимит файла — 5000.
  Старые записи 1.3.24 снова видны и тоже участвуют в автоперепроверке.
- На экране «Отсев — Перепроверка» пояснение: «проверяются по одному раз в 5 минут
  и возвращаются в рабочие, если сервер открылся».
- **Квоты подняты: `MinWorkingNodes = 20`, `MinWorkingPerService = 20`** (было 10/10)
  по просьбе владельца. Фон ищет партии подряд, пока каждый сервис не наберёт 20.
- **В `DefaultSources()` вшиты 12 текущих источников** с рабочей установки:
  3inker, amirkma, farshid78, Fl1pse, iboxz, Mehinator, NamiraNet, SylphNet,
  SoliSpirit/all_configs, TigerVpn, V2HUBIR, zxcursed. Вместе с прежними — 31 серверный
  источник + 8 Telegram/MTProto. Не включены `jafarm83/ConfigV2Ray/singbox.json` и
  `SoliSpirit/SolVPN/sub6.txt`: их файлы не обновлялись больше суток.
- Настройки по умолчанию — в `AppSettings`/`NodeLimits`: автоподключение, автосмена,
  сбор, MTProto, обновления, квоты 20/20, порог 5/60, отсев раз в 5 минут. Личные
  `SiteList`, позиции окна и виджета не переносятся — это состояние пользователя.
- Проверка рабочих серверов снова раз в **5 минут** (`WorkingRecheckMinutes = 5`);
  временная минутная проверка из 1.3.25–1.3.26 отключена.
- Релиз 1.3.27: Windows — `release\VieNLink-1.3.27-setup.exe` (подпись `CN=VieN`) +
  `VieNLink-1.3.27-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.27-beta; Android —
  `release\VieNLink-1.3.27-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.27-android. Магазинные —
  `release\VieNLink-1.3.27-store.apk/.aab` (в RuStore/Play не публикуем). На телефоне
  1.3.27 (`versionCode=10327`): автоперепроверка отсева сработала — AetrisVPN проверен
  отдельно, не открылся и **оставлен** в отсеве; источников 33+8, старые записи видны.

## Состояние на 23.11.2026 (1.3.26)

Версия **1.3.26 / 10326** — только Android-интерфейс (исправления 1.3.25 сохранены).

- В шапке под кнопками появилась цветная плашка режима проверки:
  «● РУЧНАЯ ПРОВЕРКА» (жёлтая), «● АВТО-ПРОВЕРКА» (синяя),
  «✓ ПРОВЕРКА ЗАВЕРШЕНА» (зелёная), «○ АВТО-ПРОВЕРКА ВЫКЛ» (серая).
  Рядом — ход проверки: «Партия 1 из 5: 0 из 200 · нашёл 0» или
  «Проверяю серверы: 3 из 17 · рабочих 0».
- Бейдж обновляется в `RefreshHeader`/`UpdateProbeBadge`; ручной прогон делает текст
  ярче, автоматический — синий, завершение — зелёная галочка.
- Проверено на телефоне (1.3.26): скриншоты с «● АВТО-ПРОВЕРКА», «● РУЧНАЯ ПРОВЕРКА»
  и «✓ ПРОВЕРКА ЗАВЕРШЕНА»; вёрстка не ломается, кнопки не перекрываются.

**Релиз 1.3.26:** Windows — `release\VieNLink-1.3.26-setup.exe` (подпись `CN=VieN`) +
`VieNLink-1.3.26-win-x64.zip` + `SHA256SUMS.txt` →
https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.26-beta; Android —
`release\VieNLink-1.3.26-android.apk` + `.apk.sha256` →
https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.26-android. Магазинные —
`release\VieNLink-1.3.26-store.apk/.aab` (в RuStore/Play не публикуем). APK 1.3.26
установлен на телефон (`versionCode=10326`), плашки «АВТО-ПРОВЕРКА», «РУЧНАЯ ПРОВЕРКА»
и «ПРОВЕРКА ЗАВЕРШЕНА» проверены скриншотами.

## Состояние на 23.11.2026 (1.3.25)

Версия **1.3.25 / 10325** — исправление 1.3.24, в котором живые серверы всё ещё уходили
в отсев после трёх провалов. Причина: проверки шли раз в 3 минуты, но сами партии давали
ложные провалы, а 60-минутного запаса не было.

- **Подтверждение провала.** Рабочий сервер, не открывший адреса в партии, проверяется
  ещё раз поодиночке (`ConfirmFailedWorkingAsync`, Cloudflare/YouTube; на ПК —
  YouTube/Telegram). Открылся — провал не засчитывается. В логах Android 1.3.25:
  из 7 «провалившихся» один подтверждён (Cloudflare, 270 мс), остальные 6 — нет.
- **Порог 5 + 60-минутный запас.** `RemoveAfterFailures = 5`, но `Dead` только если
  с последнего успеха (`CheckedAtUtc`) прошло `WorkingDeadAfterMinutes = 60`.
  «Моргающий» VLESS/Reality-сервер остаётся рабочим, пока хоть иногда открывает сайт.
- **Временно:** `WorkingRecheckMinutes = 1` — проверка рабочих каждую минуту
  (по просьбе владельца, для наблюдения). Окно свежести `IsFresh` по-прежнему ≥5 мин,
  поэтому счётчики не мигают. Вернуть 5 в следующем релизе.
- VLESS/Reality: бесплатные серверы ограничивают соединения и зависят от SNI-цели;
  подтверждение идёт по одному адресу, а не 48 параллельными соединениями.
- Старые записи отсева с `FailCount < 5` (ложный отсев 1.3.24) не показываются:
  `RejectedNodeStore.Load` их отфильтровывает. На телефоне после 1.3.24 было 3 такие
  записи (AetrisVPN и др.) — они исчезают из «Отсева» без ручных действий.
- Тесты `SelfTest statuslogic` обновлены: 5 провалов за час не убивают недавно
  работавший сервер; после часа без успеха — убивают.

**Релиз 1.3.25:** Windows — `release\VieNLink-1.3.25-setup.exe` (подпись `CN=VieN`) +
`VieNLink-1.3.25-win-x64.zip` + `SHA256SUMS.txt` →
https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.25-beta; Android —
`release\VieNLink-1.3.25-android.apk` + `.apk.sha256` →
https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.25-android. Магазинные —
`release\VieNLink-1.3.25-store.apk/.aab` (в RuStore/Play не публикуем). На телефоне
проверено: 18 рабочих, 11–13 по сервисам; подтверждение провала сработало (1 из 7
восстановлен, 6 подтверждены), новых записей в «Отсеве» нет, старые 3 скрыты —
экран «Отсев пуст». У 1.3.24 в описании релиза стоит предупреждение скачать 1.3.25.

## Состояние на 23.11.2026 (1.3.24)

Версия поднята до **1.3.24 / 10324**. Локальные правки после 1.3.23 вошли в неё.

- **Ложный отсев рабочих серверов (Android и ПК).** После провала рабочего сервера
  выдерживается пауза `NodeLimits.WorkingRetryMinutes` (3 мин) по `TriedAtUtc`;
  `NodeAvailability.RetryAllowed` не применяет паузу при `FailCount == 0`, поэтому
  успешная проверка не «замораживает» сервер и счётчики не мигают. Ручная перепроверка
  паузу обходит. Причина: на Android фон запускал 4 партии за 2–3 минуты, и 6 живых
  серверов ушли в отсев после одной перегруженной партии.
- **Массовый откат.** Если проверено ≥3 ранее рабочих сервера и ни один не открылся,
  провалы не засчитываются (`NodeTester.TestBatchAsync`, `ProxyManager.TestWithApiAsync`).
  Успешные серверы откат не трогает; откатываются только провалившиеся.
- **Проверка на Android мягче:** рабочему серверу 6 с вместо 3, параллельность 6 вместо 8,
  лимит на сервер 50 с (иначе подсчёт 18 доменов обрезался). `failedWorking` теперь
  считается по росту `FailCount` и реально виден в журнале.
- **Фантомы отсева** чистятся после каждой партии: `ProbeClient.Apply` (Android) и
  `DropWorkingFromRejected` в `RepartitionAndSaveAsync` (ПК).
- **Новые источники (включены по умолчанию):** MatinGhanbari (base64), Barabama FreeNodes,
  DukeMehdi, rtwo2 FastNodes, 4n0nymou3, FlareFeed Top500, NoMoreWalls (base64),
  ConfigForge V2Ray. Проверены 23.11.2026: свежие (0,2–13 ч), сотни–тысячи ссылок,
  все протоколы. `DefaultSources()` — единственное место, откуда новые пользователи
  и существующие установки получают источники.
- **Настройки по умолчанию** остаются «настроенными из коробки»: автоподключение,
  автосмена, сбор серверов, MTProto, обновления ядра/приложения и фоновые проверки
  включены; `AutoDiscoverSources`, `IdleTestEnabled`, `AutoCollectServers` — true.
- **Сбор при недоступном GitHub API:** если дату публикации определить нельзя из-за
  недоступности API (`DateKnown=false, ApiReached=false`), источник собирается без
  проверки даты. Раньше в этом случае пропускались все источники (в логах Android —
  «пропущен по свежести» для существующих и новых), и список не пополнялся.

Выпущена **1.3.24** (`versionCode` 10324), релизы pre-release:

- Windows: `release\VieNLink-1.3.24-setup.exe` (подпись `CN=VieN`, Authenticode — Valid)
  + `VieNLink-1.3.24-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.24-beta
- Android: `release\VieNLink-1.3.24-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.24-android
  (APK установлен на телефон: `versionCode=10324`, `versionName=1.3.24`; после установки
  рабочие перепроверены 9/9 и 17/17. В партии 17/17 восемь серверов получили провал и
  остались «рабочими»; повторно они проверены только через 3+ минуты (04:50:05 → 04:53:21)
  и все открылись. В отсев не ушёл ни один — пауза работает.)
- Магазинные артефакты (в RuStore/Play не публикуем):
  `release\VieNLink-1.3.24-store.apk`, `-store.aab` + `.sha256`.

## Состояние на 22.11.2026

**Локальные правки, вошедшие в 1.3.24 (23.11.2026):**
- ПК: счётчики в шапке обновляются каждые 3 секунды (было раз в минуту); строка стала
  «Серверы: N · рабочих: M», как на Android. Счётчик рабочих вынесен в зелёный значок-щит
  рядом со значками сервисов (как на Android), текст «Серверы: N» остался рядом.
- ПК, причина «рабочие серверы попадают в отсев»: проверка через уже подключённый прокси
  (`ConnectAsync` → `DropFailedNode`) считала провал и увеличивала `FailCount`, а при откате
  партии («ни один сервер не открылся») статусы восстанавливались, но сервер уже был записан
  в отсев. Исправлено: подключение только переключает сервер, статус меняет лишь скрытая
  проверка; отсев пополняется после завершения партии (`RepartitionAndSaveAsync`), после
  отката — не пополняется. `DropFailedNode` и параметр `markFailures` удалены.
- Отсев, защита от ложных записей: при загрузке кэша «фантомы» (сервер уже в рабочем списке)
  удаляются из `nodes-rejected.json`; сервер, через который идёт трафик, скрытая проверка
  не отсеивает (ПК — `_manager.CurrentNode`, Android — `NodeStore.Selected`); успешное
  подключение из отсева возвращает сервер в рабочие автоматически. Перепроверка без
  подключения — по-прежнему «Вернуть» вручную. На ПК в отсеве колонка «Состояние»
  (`РАБОТАЕТ · N мс` / `НЕ РАБОТАЕТ`) и «проверка прошла: N», на Android — значок
  «ПРОВЕРКА ПРОШЛА».
- Проверка непроверенных (Android): после TCP-отсева нерабочие непроверенные серверы теперь
  сразу удаляются (`NodeStore.DropDeadNodes`, в журнале «Убрано нерабочих серверов: N»),
  а не остаются в кэше мёртвыми до перезагрузки. Битая ссылка с одиночным «%» в пути ws
  больше не валит запуск всей партии (`LinkParser`).
- Квоты: `MinWorkingPerService` поднят с 5 до **10** — по 10 свежих рабочих серверов
  на каждый сервис (YouTube, Telegram, Discord, универсальный); общий `MinWorkingNodes`
  остался 10. Фон при дефиците проверяет партии подряд, поэтому расход трафика и время
  проверки вырастут, пока квота не набрана.
- Источники: удалены `V2RayAggregator`, `ShadowsocksAggregator`, `get_subscribe`,
  `freenode`, `openproxylist V2RAY`, `free-nodes (ежедневно)`, `ConfigV2Ray`, `zhuhaiuk` —
  за всё время они дали 0–9 серверов и ни одного рабочего. URL добавлены в
  `ObsoleteSourceUrls`, поэтому у существующих установок (ПК и Android) они удалятся
  при следующей загрузке списка. Осталось 19 источников: 11 серверных + 8 MTProto/Telegram.
- Android, причина «рабочие серверы постоянно в отсеве»: пробное ядро в `:probe` не могло
  разрешить доменные адреса серверов — в logcat `dns: lookup failed … empty result`
  (сотни за партию), после чего живые серверы получали провал. `local`-DNS в libbox
  тоже отдавал пустой ответ; пробному ядру Android теперь задаётся явный `udp 1.1.1.1`
  + `strategy: ipv4_only` (`SingBoxConfigBuilder.Build(..., explicitDns: true)`).
  Проверено на телефоне: после обновления `dns: lookup failed` — **0**, перепроверка
  рабочих дала 6 из 7.
- ПК, статус после подключения из отсева: если выбранный сервер не открыл сайт и приложение
  подключило запасной, в шапке теперь «Подключён запасной сервер «…»», а не ложное
  «Сервер не подключился» (прокси уже работает через другой сервер).
- Проверка Namira (`cdn.yemnaro.ir`, Reality, SNI `opensuse.org`): источник
  `NamiraNet/V2Configs` отдаёт ту же ссылку; отдельное ядро + `curl` через неё дают
  `000` на YouTube/Cloudflare, вариант через `www.pexqelo.ir` — тоже `000`.
  Сервер сейчас недоступен; YouTube у пользователя шёл через `2513` (`5.182.4.17`).
- Разбор адресов серверов приведён к одному виду: `LinkParser.NormalizeHost` снимает
  квадратные скобки у IPv6, канонизирует IP, убирает завершающую точку домена и переводит
  национальные домены в punycode. IP-адрес больше не подставляется в TLS `server_name`
  (там только домен или явный `sni`). Это чинит IPv6-серверы в TCP-отсеве/подключении
  и TLS-серверы, у которых в ссылке не было SNI. Тесты `SelfTest parsers` добавлены.
- Защита от массового ложного отсева: если **все** серверы партии, которые уже были рабочими,
  разом не открылись, а прямой интернет есть — им возвращаются прежние статусы (`FailCount`
  не растёт). Одна плохая партия (DNS, сеть, пробное ядро) больше не отправляет живые
  серверы в отсев. ПК и Android. Защита включается, когда рабочих в партии **не меньше трёх**,
  чтобы одиночный сервер всё-таки мог быть признан мёртвым.
- Провалы рабочего сервера: `NodeLimits.RemoveAfterFailures` поднят с 2 до **3**. Бесплатные
  серверы отвечают с задержкой, и два случайных таймаута подряд больше не отправляют живой
  сервер в отсев; непроверенный по-прежнему удаляется после первой неудачной проверки.
- Устойчивость проверки: `NetworkHealth.HasDirectInternetAsync` проверяет три адреса
  параллельно (Cloudflare, gstatic, Google, общий предел 7 с) — ложный «нет интернета»
  больше не откатывает партию. `HiddenProbeService` при отказе `sing-box check` делит
  список пополам и проверяет остальные серверы (`FilterValidNodesAsync`), а не отменяет
  всю партию; исключённые помечаются `TriedAtUtc` в статусах не меняются.
- Возврат в рабочие (ПК и Android): `Status=Working`, `FailCount=0`,
  `LastSeenUtc=сейчас` — возвращённый сервер не выпадет по сроку давности при загрузке кэша.
- Android, экран «Отсев — Перепроверка»: после «Подключение» появилась карточка
  «Состояние подключения» — `Подключено / Подключаюсь… / Ошибка подключения`, сервер,
  `IP:порт`, протокол, задержка, выходной IP и страна, трафик ↓/↑ и время сессии;
  обновляется раз в секунду, есть кнопка «Отключить». При подключении из карточки
  списка экран сам прокручивается к сводке.
- `TunnelService` (`VieNLink.Android`): `LastError` и `StartedAtUtc` — причина сбоя
  запуска ядра/TUN и время сессии для экранов; свойство `State` само ведёт время старта,
  `Stopped` его сбрасывает. `StopTunnel` очищает `LastError`.
- Подключение из отсева запоминает сервер через `NodeStore.Select`: уведомление, виджет,
  health-check и главный экран показывают тот же сервер, а не прошлый выбор.
- `LinkParser` (Core): путь транспорта `ws`/`http`/`httpupgrade` санитизируется — одиночный
  «%» из ссылок с кириллицей превращается в `%25`. Без этого sing-box падал с
  `invalid URL escape "%2\xe2"` и не запускал всю партию проверки (`:probe` в logcat).
- Android «Отсев»: действия карточки разнесены на две строки — «Подключение» на всю ширину,
  ниже «Вернуть» и «Убрать»; подписи больше не ломаются посреди слова. Метрика
  «Универсальный» сокращена до «Универс.».
- Версии: в `build/Version.props` по-прежнему 1.3.23. Установленная на ПК копия была
  **1.3.18** (отставала от Android 1.3.23) — пересобрана и установлена локально;
  Android APK 1.3.23 с этими правками тоже пересобран и установлен на телефон.
  **Важно:** локальные `release\VieNLink-1.3.23-*` пересобраны и не совпадают по SHA-256
  с опубликованными 1.3.23 — выкладывать их под тем же тегом нельзя. Для публикации
  этих правок поднять версию (1.3.24) и выпустить обычным порядком.

**Политика публикации (23.11.2026):** публичная версия — **1.3.35**, её assets не обновляем
задним числом. Сначала копим и исправляем ошибки локально; когда наберётся значимый
набор правок — поднимаем версию и выпускаем патч. `build/Version.props` без команды
владельца не поднимаем. В GitHub остаются релизы 1.3.7–1.3.34 (`v1.3.7-beta`,
`v1.3.7-android`, `v1.3.8-beta`, `v1.3.8-android`, `v1.3.9-beta`, `v1.3.9-android`,
`v1.3.10-beta`, `v1.3.10-android`, `v1.3.11-beta`, `v1.3.11-android`,
`v1.3.12-beta`, `v1.3.12-android`, `v1.3.13-beta`, `v1.3.13-android`,
`v1.3.14-beta`, `v1.3.14-android`, `v1.3.15-beta`, `v1.3.15-android`,
`v1.3.16-beta`, `v1.3.16-android`, `v1.3.17-beta`, `v1.3.17-android`,
`v1.3.18-beta`, `v1.3.18-android`, `v1.3.19-beta`, `v1.3.19-android`,
`v1.3.20-beta`, `v1.3.20-android`, `v1.3.21-beta`, `v1.3.21-android`,
`v1.3.22-beta`, `v1.3.22-android`, `v1.3.23-beta`, `v1.3.23-android`,
`v1.3.24-beta`, `v1.3.24-android`, `v1.3.25-beta`, `v1.3.25-android`,
`v1.3.26-beta`, `v1.3.26-android`, `v1.3.27-beta`, `v1.3.27-android`,
`v1.3.28-beta`, `v1.3.28-android`, `v1.3.29-beta`, `v1.3.29-android`,
`v1.3.30-beta`, `v1.3.30-android`, `v1.3.31-beta`, `v1.3.31-android`, `v1.3.32-beta`, `v1.3.32-android`,
`v1.3.33-beta`, `v1.3.33-android`, `v1.3.34-beta`, `v1.3.34-android`,
`v1.3.35-beta`, `v1.3.35-android`).

**Что вошло в 1.3.8–1.3.9 (ранее локальные правки):**
- Android, причина зависаний: UI ждал `NodeStore.Gate`, пока фон разбирал кэш на 12 000
  серверов (системный ANR «Input dispatching timed out» на старте и при нажатиях).
  Теперь список публикуется неизменяемым снимком (`NodeStore._snapshot`), счётчики,
  выбранный сервер и сводка читаются без замка; тяжёлая работа — только в фоне.
- Android, причина потери рабочих серверов: `:probe` — отдельный процесс, он разбирал
  ссылки в новые объекты и не знал прежний `Status`/`FailCount`, поэтому рабочий сервер
  после **одного** провала помечался мёртвым и удалялся. Теперь история едет в запросе
  (`ProbeRequestNode.Status/FailCount`), правило «2 провала подряд» работает и на Android.
  Плюс при загрузке кэша рабочий сервер с провалом (schema ≥ 3, `FailCount ≥ 1`) не
  выбрасывается как «мусор старого кэша».
- Android: рабочее и непроверенное хранятся отдельно — `nodes-working.json` (маленький,
  пишется после каждой проверки) и `nodes.json` (куча, не чаще раза в минуту/5 минут).
- Android: на запуске сначала грузятся рабочие из своего файла и сразу перепроверяются
  (`Старт: рабочие перепроверены — N, живых M`), только потом поиск новых.
- Рабочий сервер переживает один провал и сохраняет результат последней удачной проверки;
  удаляется после 2 провалов подряд, непроверенный — после первой неудачной. Счётчики в шапке считают
  по одной базе (без учёта свежести), поэтому общее число и значки сервисов сходятся
  по смыслу: сумма значков больше общего числа, т.к. один сервер открывает несколько сервисов.
- Android: в шапке отдельный значок «рабочих серверов» — число берётся из списка рабочих
  (`nodes-working.json`), туда же сразу попадают найденные при проверке; рядом
  «+прибавилось −убыло». Во время ручного прогона фоновая проверка не запускается,
  кнопка «Остановить поиск» относится только к ручному прогону.
- Рабочие серверы проверяются мягче (обе платформы): первый провал не стирает результат,
  вторая попытка в том же проходе, TCP-отсев не наказывает рабочие; удаление — после 2 провалов.
- Clash API: таймаут 10 с (было 30) и свой предел на запрос задержки — проверка не замирает.
- Windows: то же разделение через `VieNLink\NodeCacheWriter.cs`; на ПК правило
  «2 провала» работало и раньше (`HiddenProbeService` + `ProxyManager` меняют настоящие
  объекты), общий для платформ остался только фильтр загрузки кэша.
- Windows, обновление приложения: в «Общих» появились кнопка «Проверить обновление»,
  строка статуса и кнопка «Скачать и установить» → «Запустить установщик». Автопроверка
  при запуске ведёт к тем же шагам: процент скачивания виден в «Общих» и в строке
  состояния, установщик запускается обычным окном (`/CLOSEAPPLICATIONS /NORESTART`),
  а не `/SILENT`, и после установки предлагает запустить новую версию.
- Статистика источников: в списке источников ПК колонки «Всего» (уникальные серверы
  за всё время, `TotalNodeCount` + `RegisteredNodeIds`) и «Рабочих» (текущие), на Android —
  `всего: N · рабочих: M`. Повторный сбор не раздувает «Всего», старый кэш заполняет его
  при запуске (`NodeSourceStats.SeedTotals`). По нулю рабочих видно, какой источник
  можно удалить.
- Автоматика: в настройках ПК раздел «Автоматические работы» — отдельные переключатели
  автопоиска источников, авто-сбора серверов, обновления подписок при запуске, MTProto,
  ядра sing-box и обновлений приложения; проверка серверов — рядом. На Android такие же
  переключатели в «Настройках»; `AutomationPaused` по-прежнему гасит всё сразу.
- Android: нижние вкладки «Подключение / Обход / Инструменты / Настройки». Журнал —
  плитка в «Инструментах» (`LogActivity`), четвёртая вкладка открывает `SettingsActivity`
  и после возврата показывает прежнюю вкладку.
- Android: одно нажатие «Проверить серверы» — 5 партий по 200 (до 1000 серверов),
  подпись «Партия N из 5»; рабочие проверяются отдельным проходом после поиска новых.
- Android: пока идёт ручной прогон, фоновая проверка партии не запускает (`IsManualRun`),
  иначе `:probe` переходил из рук в руки и счётчик замирал.
- Android: ожидание результата `:probe` прерывается, если счётчики прогресса не меняются
  100 с (раньше «живой» файл прогресса держал ожидание все 10 минут); второй запуск
  в том же процессе `:probe` игнорируется.
- Android: «Остановить поиск» реагирует сразу (снимает состояние, принудительно гасит
  `:probe`), повторное нажатие запускает новую партию, а не «ничего».
- Android: лимит списка 5000 (схема настроек 4; старый кэш подрезается при чтении),
  партия проверки 200, `OpenedFor` без `ToLowerInvariant` (меньше мусора для GC).
- Журнал Android дублируется в logcat: `adb logcat -s VieNLinkLog`.
- Замер на телефоне (VPN включён): PSS основного процесса 351 → **~150 МБ**, холодный
  старт ~0,9 с, новых ANR нет; `:probe` — отдельный процесс ~180–220 МБ на время партии.
  APK для проверки собран как `1.3.7`/`10308`
  (`release\VieNLink-1.3.7-android.apk`) — ставится поверх, в GitHub не выкладывать.

Выпущена **1.3.3** (Windows и Android, `versionCode` 10303):

- Windows: `release\VieNLink-1.3.3-setup.exe` (подпись `CN=VieN`) + `VieNLink-1.3.3-win-x64.zip`
  + `SHA256SUMS.txt` → https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.3-beta
- Android: `release\VieNLink-1.3.3-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.3-android
  (APK на телефоне установлен, проверено live: подключение, счётчики, «Поделиться» = `IP:порт`,
  «Добавить сервер» в шапке, остановка сбора/проверки MTProto).
- Магазинные артефакты (в RuStore/Play ещё не публикуем):
  `release\VieNLink-1.3.3-store.apk` и `-store.aab` с `.sha256`.

Опубликована **1.3.4** (`versionCode` 10304), релизы pre-release:

- Windows: `release\VieNLink-1.3.4-setup.exe` (подпись `CN=VieN`) + `VieNLink-1.3.4-win-x64.zip`
  + `SHA256SUMS.txt` → https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.4-beta
- Android: `release\VieNLink-1.3.4-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.4-android
  (APK установлен на телефон через `adb install -r`, `versionCode=10304`, `versionName=1.3.4`).
- Магазинные артефакты (в RuStore/Play ещё не публикуем):
  `release\VieNLink-1.3.4-store.apk`, `-store.aab` + `.sha256`.

Опубликована **1.3.5** (`versionCode` 10305), релизы pre-release:

- Windows: `release\VieNLink-1.3.5-setup.exe` (подпись `CN=VieN`) + `VieNLink-1.3.5-win-x64.zip`
  + `SHA256SUMS.txt` → https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.5-beta
- Android: `release\VieNLink-1.3.5-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.5-android
  (APK установлен на телефон, `versionCode=10305`, `versionName=1.3.5`).
- Магазинные артефакты: `release\VieNLink-1.3.5-store.apk`, `-store.aab` + `.sha256`.

Опубликована **1.3.6** (`versionCode` 10306), релизы pre-release:

- Windows: `release\VieNLink-1.3.6-setup.exe` (подпись `CN=VieN`) + `VieNLink-1.3.6-win-x64.zip`
  + `SHA256SUMS.txt` → https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.6-beta
- Android: `release\VieNLink-1.3.6-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.6-android
  (APK установлен на телефон, `versionCode=10306`, `versionName=1.3.6`).
- Магазинные артефакты: `release\VieNLink-1.3.6-store.apk`, `-store.aab` + `.sha256`.

Опубликована **1.3.7** (`versionCode` 10307), релизы pre-release:

- Windows: `release\VieNLink-1.3.7-setup.exe` (подпись `CN=VieN`) + `VieNLink-1.3.7-win-x64.zip`
  + `SHA256SUMS.txt` → https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.7-beta
- Android: `release\VieNLink-1.3.7-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.7-android
  (APK установлен, проверено live: имя сервера, IP:порт, задержка, выход `🇵🇱 144.31.0.101 · Польша`).
- Магазинные артефакты: `release\VieNLink-1.3.7-store.apk`, `-store.aab` + `.sha256`.
- Windows 1.3.7 установлен на ПК тихой установкой; при обновлении поверх 1.3.4
  был запущен VieNLink — перед установкой его надо закрыть (файлы блокируются).

Содержимое 1.3.7: Android — в шапке имя сервера, `IP:порт`, задержка, качество и выход
(флаг, IP, страна), уведомление/виджет обновляются; флаги-эмодзи из источников
(`\U0001F1EC...`) декодируются в нормальные символы на ПК и Android.

Опубликована **1.3.8** (`versionCode` 10308), релизы pre-release:

- Windows: `release\VieNLink-1.3.8-setup.exe` (подпись `CN=VieN`) + `VieNLink-1.3.8-win-x64.zip`
  + `SHA256SUMS.txt` → https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.8-beta
- Android: `release\VieNLink-1.3.8-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.8-android
- Магазинные артефакты: `release\VieNLink-1.3.8-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: `:probe` получает сеть; партия проверки 200; квота 5 на сервис; мягкая
  проверка рабочих (5 провалов); отдельный `nodes-working.json`; счётчики по одной базе.

Опубликована **1.3.9** (`versionCode` 10309), релизы pre-release:

- Windows: `release\VieNLink-1.3.9-setup.exe` (подпись `CN=VieN`, Authenticode — Valid)
  + `VieNLink-1.3.9-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.9-beta
- Android: `release\VieNLink-1.3.9-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.9-android
- Магазинные артефакты: `release\VieNLink-1.3.9-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: статистика источников «Всего / Рабочих»; отдельные переключатели автоматики
  на ПК и Android; ручная проверка и установка обновления на ПК; Android — журнал
  в «Инструментах», «Настройки» на месте четвёртой вкладки.
- APK на телефон **не устанавливался** в этой сессии: сначала проверить вкладки
  «Инструменты → Журнал» и «Настройки», затем `adb install -r` можно делать поверх 1.3.8.

Опубликована **1.3.10** (`versionCode` 10310), релизы pre-release:

- Windows: `release\VieNLink-1.3.10-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.10-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.10-beta
- Android: `release\VieNLink-1.3.10-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.10-android
- Магазинные артефакты: `release\VieNLink-1.3.10-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: в статистике источников добавлено «Рабочих всего» — уникальные серверы,
  которые хотя бы раз были рабочими (`TotalWorkingNodeCount` + `RegisteredWorkingNodeIds`).

Опубликована **1.3.11** (`versionCode` 10311), релизы pre-release:

- Windows: `release\VieNLink-1.3.11-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.11-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.11-beta
- Android: `release\VieNLink-1.3.11-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.11-android
- Магазинные артефакты: `release\VieNLink-1.3.11-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: автопоиск источников на GitHub берёт только репозитории, обновлённые
  за последние 24 часа; если даты публикации нет — не отсеивает.

Опубликована **1.3.12** (`versionCode` 10312), релизы pre-release:

- Windows: `release\VieNLink-1.3.12-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.12-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.12-beta
- Android: `release\VieNLink-1.3.12-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.12-android
- Магазинные артефакты: `release\VieNLink-1.3.12-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: фильтр свежести 24 ч теперь применяется и к **сбору серверов**
  (`NodeSourceService.CollectAsync`): проверяется дата последнего коммита файла, затем
  `pushed_at` репозитория; старый GitHub-источник пропускается, без даты/при недоступном
  API — собирается. Ручное «Обновить выбранный» не фильтруется.

Опубликована **1.3.13** (`versionCode` 10313), релизы pre-release:

- Windows: `release\VieNLink-1.3.13-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.13-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.13-beta
- Android: `release\VieNLink-1.3.13-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.13-android
- Магазинные артефакты: `release\VieNLink-1.3.13-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: при выключенном авто-сборе фоновый автопоиск добавляет только источники,
  серверы не подмешивает (`AddDiscovered(..., includeNodes)` / `DiscoverSourcesCoreAsync`);
  ручной автопоиск по-прежнему добавляет и серверы. Остановка авто-сбора не удаляет
  уже собранные серверы — они уходят после провалов проверки.

Опубликована **1.3.14** (`versionCode` 10314), релизы pre-release:

- Windows: `release\VieNLink-1.3.14-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.14-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.14-beta
- Android: `release\VieNLink-1.3.14-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.14-android
- Магазинные артефакты: `release\VieNLink-1.3.14-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: пересборка 1.3.13 без функциональных изменений; версия поднята для
  автообновления установленных копий.

Опубликована **1.3.15** (`versionCode` 10315), релизы pre-release:

- Windows: `release\VieNLink-1.3.15-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.15-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.15-beta
- Android: `release\VieNLink-1.3.15-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.15-android
- Магазинные артефакты: `release\VieNLink-1.3.15-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: `NodeLimits.RemoveAfterFailures = 2` — рабочий сервер переживает один
  провал, удаляется после второго; непроверенный тоже после двух. Тесты `SelfTest`
  обновлены под новый порог.

Опубликована **1.3.16** (`versionCode` 10316), релизы pre-release:

- Windows: `release\VieNLink-1.3.16-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.16-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.16-beta
- Android: `release\VieNLink-1.3.16-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.16-android
- Магазинные артефакты: `release\VieNLink-1.3.16-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: `NodeHealth.UnverifiedFailures = 1` — непроверенный сервер удаляется
  после первой неудачной проверки (включая TCP-отсев); рабочий по-прежнему после двух.

Опубликована **1.3.17** (`versionCode` 10317), релизы pre-release:

- Windows: `release\VieNLink-1.3.17-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.17-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.17-beta
- Android: `release\VieNLink-1.3.17-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.17-android
- Магазинные артефакты: `release\VieNLink-1.3.17-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: новые источники `free-nodes`, `0xRadikal`, `SoliSpirit`, `hamedcode`,
  `AutoAiVPN`, `V2ray-Collector`, `ConfigV2Ray`, `node-sub-zixf`, `zhuhaiuk`;
  `IsTrustedNow` и иконка ✓ при публикации за последние 24 ч; `Kwinshadow` удалён
  у существующих пользователей (`ObsoleteSourceUrls`). Источники без даты публикации
  удаляются, веб-автопоиск отключён; окно свежести настраивается
  (`SourceFreshnessHours`, по умолчанию 24 ч). Новая вкладка «Отсев — Перепроверка»:
  `nodes-rejected.json`, счётчики по сервисам, фильтр и кнопки подключения/возврата.
  Telegram/MTProto источники не изменялись.

Опубликована **1.3.18** (`versionCode` 10318), релизы pre-release:

- Windows: `release\VieNLink-1.3.18-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.18-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.18-beta
- Android: `release\VieNLink-1.3.18-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.18-android
- Магазинные артефакты: `release\VieNLink-1.3.18-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: Android-экран «Отсев — Перепроверка» (`RejectedActivity`) с тем же
  функционалом, что на ПК; `NodeTester.TestNodesAsync` для произвольного набора,
  `NodeStore.RestoreRejected`; источники и свежесть как в 1.3.17.

Опубликована **1.3.19** (`versionCode` 10319), релизы pre-release:

- Windows: `release\VieNLink-1.3.19-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.19-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.19-beta
- Android: `release\VieNLink-1.3.19-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.19-android
- Магазинные артефакты: `release\VieNLink-1.3.19-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: переработан экран отсева на Android (сводная карточка, метрики,
  горизонтальный фильтр, карточки с сервисами и действиями); функционал 1.3.17–1.3.18.

Опубликована **1.3.20** (`versionCode` 10320), релизы pre-release:

- Windows: `release\VieNLink-1.3.20-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.20-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.20-beta
- Android: `release\VieNLink-1.3.20-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.20-android
- Магазинные артефакты: `release\VieNLink-1.3.20-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: исправлено «Подключение» из отсева на Android — конфиг теперь с TUN
  (`TunnelMode.Tun`, DNS через сервер), а не SystemProxy; сервер убирается из отсева
  через 3 с только при состоянии VPN Running.

Опубликована **1.3.21** (`versionCode` 10321), релизы pre-release:

- Windows: `release\VieNLink-1.3.21-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.21-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.21-beta
- Android: `release\VieNLink-1.3.21-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.21-android
- Магазинные артефакты: `release\VieNLink-1.3.21-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: отсев хранится через `CachedNode` (исправлен краш «Нет серверов для
  запуска прокси» из-за `[JsonIgnore] OutboundJson`), старый формат 1.3.19 читается;
  подключение из отсева на Android собирает TUN-конфиг и возвращает сервер только
  после запуска VPN; новый вид экрана отсева.

Опубликована **1.3.22** (`versionCode` 10322), релизы pre-release:

- Windows: `release\VieNLink-1.3.22-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.22-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.22-beta
- Android: `release\VieNLink-1.3.22-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.22-android
- Магазинные артефакты: `release\VieNLink-1.3.22-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: проверка через активный туннель при `SiteRouteMode.OnlyListed` идёт
  на первый сайт из списка, а не на Cloudflare/YouTube; провал health-check больше
  не меняет `Status`/`FailCount`; сервисное/ручное подключение на ПК не помечает
  сервер мёртвым.

Опубликована **1.3.23** (`versionCode` 10323), релизы pre-release:

- Windows: `release\VieNLink-1.3.23-setup.exe` (подпись `CN=VieN`)
  + `VieNLink-1.3.23-win-x64.zip` + `SHA256SUMS.txt` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.23-beta
- Android: `release\VieNLink-1.3.23-android.apk` + `.apk.sha256` →
  https://github.com/VieNchikkk/VieNLink/releases/tag/v1.3.23-android
- Магазинные артефакты: `release\VieNLink-1.3.23-store.apk`, `-store.aab` + `.sha256`.
- Содержимое: перепроверка отсева и подключение из отсева больше не возвращают сервер
  в рабочие автоматически; перенос — только кнопкой «Вернуть (В рабочие)» (ПК и Android).

Содержимое 1.3.6: Android — сторожевой таймер `:probe` (75 с без прогресса → процесс
завершается, следующий такт проверяет заново), партия уменьшена до 100, при сбое партии
серверы помечаются `TriedAtUtc`, чтобы не повторять тот же набор.

Содержимое 1.3.5: рабочие серверы не отбрасываются при загрузке кэша по возрасту источника
(`KeepUnseenNodeDays`), их судьбу решает только перепроверка — важно после обновления/простоя.

Содержимое 1.3.2–1.3.3: счётчики раз в минуту и перепроверка серверов каждые 5 минут с мгновенным
обновлением после запуска; «Поделиться» только `IP:порт`; кнопки сервисов действительно меняют
сервер; «Остановить/Запустить все процессы»; Android-шапка из трёх кнопок + «Добавить сервер»
строкой ниже; вкладка «Общие» удалена (4 вкладки); прогресс и отмена сбора/проверки MTProto;
защита от ANR и стабильность фона; зеркала обновлений; все источники и виджет включены.

1.3.4 (22.11.2026): проверка серверов во время VPN. Прямая проверка идёт мимо VPN
(скрытое ядро на ПК, `:probe` на Android). Исправлено: проверка через прокси — по универсальному
Cloudflare и открытому сервису, а не только по YouTube (иначе рабочий сервер удалялся после
5 подключений); провал health-check больше не понижает статус сервера; граница свежести в фоне
пересчитывается в каждом проходе. Переключение серверов (`NodeFailover`, ПК и Android): приоритет
выбранного сервиса, затем лучшие из других; сервис сохраняется при сбое и на «Сменить сервер»;
новый сервер выбранного сервиса встаёт первым, при работе на запасном — плавный возврат
(тёплое переключение без перезапуска ядра, если сервер уже в конфиге). Ускорена проверка
найденных серверов: TCP-отсев мёртвых `host:port` (`NodePrecheck`), выше параллельность,
перемешивание партии по источникам, фон-такт не дольше 6 минут. Android: убраны нереализованные
карточки «Обход Zapret» и «Свой обход DPI» (без root не работают, остаётся TUN-обход), экран
зафиксирован в портретной ориентации без изменения системного автоповорота. Сборки Windows/Android
и `SelfTest parsers/statuslogic` проходят.

## Грабли, проверенные на практике

- ПК нельзя автоматизировать через UI Automation: кастомный `TabItem` не отдаёт содержимое
  вкладок. Проверять через `SelfTest` (`parsers`, `checkconfigs`, `statuslogic`, `hiddenprobe`)
  и журнал `%LOCALAPPDATA%\VieNLink\logs`.
- Android Activity не экспортированы: `am start` не откроет Telegram/Nodes и т.п. — только
  запуск главного экрана и тапы по координатам (скриншот 1080×2354, координаты `input tap`
  в пикселях устройства).
- Зависания Android ищутся так: `adb shell dumpsys activity lastanr`,
  `adb shell dumpsys dropbox --print data_app_anr` (там причина и стек главного потока).
  Главный поток в `__rt_sigsuspend`/`pollOnce` — приложение было занято (или его держал GC),
  а не «мертво». Смотреть также `dumpsys meminfo` (PSS) и `ps -A` по `:probe`.
- UI-поток Android не должен трогать замки `NodeStore`: только снимок `_snapshot`
  (`Snapshot`, `Summary`, `DetailedSummary`, `Selected`). Всё тяжёлое — в `Task.Run`.
- Вывод `adb screencap` в перенаправленный файл на Windows может испортиться — снимать в
  `/sdcard`, затем `adb pull`.
- `dotnet build VieNLink.slnx` падает на Android-проекте без workload — собирать
  `VieNLink\VieNLink.csproj` и Android отдельным SDK.
- Перед сборкой закрыть `VieNLink.exe`, иначе файлы в `bin` заблокированы.
- Живых серверов в открытых списках 0,2–3 %; видео YouTube у некоторых провайдеров требует
  прокси-сервер (локальный GGC блокируется по IP).
