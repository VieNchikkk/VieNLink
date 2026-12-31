using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace VieNLink.Mobile;

/// <summary>
/// Главный экран Android-версии: шапка с состоянием, четыре нижние вкладки
/// (Подключение / Обход / Инструменты / Настройки) и быстрое подключение.
/// Сервер всегда выбирается автоматически из уже проверенных.
/// </summary>
[Activity(Label = BuildInfo.AppLabel, MainLauncher = true, LaunchMode = Android.Content.PM.LaunchMode.SingleTop,
    ConfigurationChanges = Android.Content.PM.ConfigChanges.Orientation |
                           Android.Content.PM.ConfigChanges.ScreenSize |
                           Android.Content.PM.ConfigChanges.SmallestScreenSize |
                           Android.Content.PM.ConfigChanges.FontScale |
                           Android.Content.PM.ConfigChanges.UiMode,
    Theme = "@style/Theme.VieNLink")]
[IntentFilter(
    new[] { Intent.ActionView },
    Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
    DataScheme = "vienlink")]
[IntentFilter(
    new[] { Intent.ActionSend },
    Categories = new[] { Intent.CategoryDefault },
    DataMimeType = "text/plain")]
[IntentFilter(
    new[] { Intent.ActionSend },
    Categories = new[] { Intent.CategoryDefault },
    DataMimeType = "application/octet-stream")]
public sealed partial class MainActivity : BaseActivity
{
    private const int VpnRequestCode = 1001;

    /// <summary>Выбор файла со списком рабочих серверов (кнопка «Добавить серверы» → «Из файла»).</summary>
    private const int ImportFileRequestCode = 1002;

    private LinearLayout? _pageHost;
    /// <summary>Планшет/ТВ: левая колонка с шапкой; на телефоне null — шапка в странице.</summary>
    private LinearLayout? _headerHost;
    private LinearLayout? _nav;
    private readonly List<ImageView> _navIcons = new();
    private readonly List<TextView> _navLabels = new();
    private int _tab;
    private bool _openingSettings;

    private TextView? _statusText;
    private TextView? _nodeText;
    private TextView? _nodeSubText;
    private TextView? _delayText;
    private TextView? _exitText;
    private TextView? _trafficText;
    private TextView? _stateDot;
    private ImageView? _disconnect;
    private TextView? _youtubeCount;
    private TextView? _workingCount;
    private TextView? _workingDelta;
    private ImageView? _workingRefreshIcon;
    private LinearLayout? _workingCheckButton;
    private TextView? _workingCheckLabel;
    private bool _workingCheckRunning;
    private bool _workingSpin;

    /// <summary>Сколько рабочих было перед текущим (или последним) прогоном.</summary>
    private int _workingBaseline = -1;

    /// <summary>Последнее изменение числа рабочих: одна цифра рядом со значком.</summary>
    private int _workingChange;
    private DateTime _workingChangeUntilUtc;
    private int _lastWorkingSeen = -1;
    private TextView? _discordCount;
    private TextView? _telegramCount;
    private TextView? _universalCount;
    /// <summary>Блок «Сервер открывает»: значки сервисов у выбранного (подключённого) сервера.</summary>
    private LinearLayout? _serverServicesRow;
    private LinearLayout? _serverServicesBadges;
    private string _serverServicesSignature = string.Empty;
    private TextView? _connectionStatus;
    private TextView? _probeBadge;
    private TextView? _shareButton;
    private TextView? _addServerButton;
    private LinearLayout? _actionsRow2;

    private Handler? _handler;
    private Action? _tick;
    private CancellationTokenSource? _resumeCountersCts;
    private string? _probeBadgeText;
    private Color? _probeBadgeTone;
    private Color? _connectionStatusTone;
    private DateTime _lastExitAttempt = DateTime.MinValue;
    private bool _exitFailed;
    private bool _exitBusy;
    private bool _speedMeasured;
    private string? _pendingConfig;
    private NodeStore.QuickService? _pendingAutoService;
    private bool _startupAutoConnectPending;
    private CancellationTokenSource? _trafficCts;
    private long _downBytes;
    private long _upBytes;
    private DateTime _lastTrafficUi = DateTime.MinValue;

    private static readonly string[] PhoneTabTitles = { "Подключение", "Обход", "Инструменты", "Настройки" };

    // На ТВ TUN-обхода нет: вкладки «Обход» нет, остаются «Подключение», «Инструменты», «Настройки».
    private static readonly string[] TvTabTitles = { "Подключение", "Инструменты", "Настройки" };

    private static string[] TabTitles => DeviceProfile.IsTelevision ? TvTabTitles : PhoneTabTitles;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Автоподключение при открытии — один раз на новый запуск экрана (не при повороте
        // и не при возврате из фона). Переход «следующий сервер» не дублируем.
        _startupAutoConnectPending = savedInstanceState is null &&
            Intent?.GetBooleanExtra("nextNode", false) != true;

        BuildShell();

        EnsureStartupPermissions();
        ScheduleMaintenance();

        if (Intent?.GetBooleanExtra("openNodes", false) == true)
        {
            OpenNodes();
        }

        if (Intent?.GetBooleanExtra("openTelegram", false) == true)
        {
            Open(typeof(TelegramActivity));
        }

        var initialTab = Intent?.GetIntExtra("tab", -1) ?? -1;
        if (initialTab is >= 0 and < 4)
        {
            _tab = initialTab;
        }

        HandleImport(Intent);
#if DEBUG
        HandleDebugCommands(Intent);
#endif
        SelectTab(_tab);

        if (DeviceProfile.IsTelevision)
        {
            // Пульт: сразу ставим фокус на главное действие, а не «в никуда».
            new Handler(Looper.MainLooper!).Post(() => _findButton?.RequestFocus());
        }

        if (Intent?.GetBooleanExtra("nextNode", false) == true)
        {
            _ = SwitchToNextNodeAsync();
        }

        // Автопроверка обновлений при запуске: релиз с более высокой версией
        // скачивается и предлагается к установке.
        UpdateCenter.StartLaunchCheck(this, Intent?.GetBooleanExtra("checkUpdate", false) == true);
    }

    /// <summary>
    /// Корневая раскладка: на телефоне одна колонка, на планшете и ТВ — шапка слева,
    /// страница справа. Строится заново при повороте и изменении размера окна,
    /// поэтому отступы и колонки всегда соответствуют текущему экрану.
    /// </summary>
    private void BuildShell()
    {
        _navIcons.Clear();
        _navLabels.Clear();
        _headerHost = null;

        var shell = Ui.Column(this);
        shell.SetBackgroundColor(P.Background);

        if (DeviceProfile.IsLargeScreen)
        {
            // Планшет/ТВ: шапка и действия слева, содержимое вкладки справа.
            // Каждая колонка прокручивается независимо; внизу — общая навигация.
            var row = Ui.Row(this);
            row.SetGravity(GravityFlags.Top);

            var left = new ScrollView(this) { FillViewport = true, VerticalScrollBarEnabled = false };
            _headerHost = Ui.Column(this);
            _headerHost.SetPadding(Ui.Dp(this, 16), Ui.Dp(this, 8), Ui.Dp(this, 8), Ui.Dp(this, 16));
            left.AddView(_headerHost, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var right = new ScrollView(this) { FillViewport = true, VerticalScrollBarEnabled = false };
            _pageHost = Ui.Column(this);
            _pageHost.SetPadding(Ui.Dp(this, 8), Ui.Dp(this, 8), Ui.Dp(this, 16), Ui.Dp(this, 16));
            right.AddView(_pageHost, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            row.AddView(left, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 0.44f));
            row.AddView(right, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 0.56f));
            shell.AddView(row, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
            // Строка состояния и вырез — сверху над обеими колонками; низ закрывает навигация.
            Ui.ApplyInsets(row, 0, 0, 0, 0, insetBottom: false);
        }
        else
        {
            var scroll = new ScrollView(this) { FillViewport = true, VerticalScrollBarEnabled = false };
            _pageHost = Ui.Column(this);
            _pageHost.SetPadding(Ui.Dp(this, 16), Ui.Dp(this, 8), Ui.Dp(this, 16), Ui.Dp(this, 16));
            scroll.AddView(_pageHost, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            shell.AddView(scroll, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
            Ui.ApplyInsets(scroll, 0, 0, 0, 0, insetBottom: false);
        }

        _nav = BuildNavigation();
        shell.AddView(_nav, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        SetContentView(shell);
    }

    /// <summary>Поворот, изменение размера окна, смена системного шрифта.</summary>
    protected override void OnLayoutConfigurationChanged()
    {
        BuildShell();
        SelectTab(_tab);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;

        if (intent?.GetBooleanExtra("openNodes", false) == true)
        {
            OpenNodes();
        }

        if (intent?.GetBooleanExtra("openTelegram", false) == true)
        {
            Open(typeof(TelegramActivity));
        }

        var newTab = intent?.GetIntExtra("tab", -1) ?? -1;
        if (intent is not null && newTab is >= 0 and < 4)
        {
            SelectTab(newTab);
        }

        HandleImport(intent);
#if DEBUG
        HandleDebugCommands(intent);
#endif
        if (intent?.GetBooleanExtra("checkUpdate", false) == true)
        {
            UpdateCenter.StartLaunchCheck(this, force: true);
        }

        if (intent?.GetBooleanExtra("nextNode", false) == true)
        {
            _ = SwitchToNextNodeAsync();
        }

        RefreshHeader();
    }

    protected override void OnResume()
    {
        base.OnResume();
        // Тип сети нужен ядру до выбора серверов: на мобильной окно перепроверки шире.
        NetworkPresets.SyncProfile(this);
        // Галочка QUIC — параметр сети: после смены Wi-Fi/LTE показываем значение этой сети.
        SyncBypassQuic();
        // Настройки открываются отдельным экраном с четвёртой вкладки; после возврата
        // снимаем защиту и показываем прежнюю вкладку. В остальных случаях страницу
        // не пересобираем: при возврате из фона SelectTab заново строил весь экран
        // (шапку и список), и приложение заметно зависало на несколько секунд.
        var returningFromSettings = _openingSettings;
        _openingSettings = false;
        if (returningFromSettings)
        {
            SelectTab(_tab);
        }

        // Ранний снимок рабочих из кэша мог быть опубликован до подписки (загрузка
        // стартует ещё в Application.OnCreate): подписываемся до первого RefreshHeader,
        // чтобы счётчики появились сразу, как только файл прочитан.
        NodeStore.EarlySnapshotPublished -= OnEarlySnapshotPublished;
        NodeStore.EarlySnapshotPublished += OnEarlySnapshotPublished;
        // Включили экран/вернулись в приложение после простоя: ранее рабочие серверы из
        // кэша показываем сразу, не дожидаясь перепроверки (жалоба 29.12.2026: после
        // включения телефона было 50+ рабочих, а приложение показывало 0, пока фон не
        // проверит партию). Окно снимется после первой перепроверки или через
        // StartupGraceLimit; подтверждённый провал и «только мои» действуют как обычно.
        NodeStore.BeginStartupGrace();
        RefreshHeader();
        EnsureTrafficMonitor();

        if (_startupAutoConnectPending)
        {
            _startupAutoConnectPending = false;
            TryAutoConnectOnOpen();
        }

        // Счётчики после возврата из фона обновляем в фоне и не в первом кадре.
        // Раньше работа стартовала прямо из OnResume: снимок тысяч серверов и запуск
        // :probe совпадали с отрисовкой окна. При редком дедлоке остановки мира
        // в Mono это давало пустой экран и ANR «Broadcast of Intent … MAINTENANCE».
        _resumeCountersCts?.Cancel();
        var countersCts = new CancellationTokenSource();
        _resumeCountersCts = countersCts;
        _ = Task.Run(() => EnsureFreshCountersAsync(countersCts.Token));

        _handler = new Handler(Looper.MainLooper!);
        _tick = () =>
        {
            RefreshHeader();
            EnsureTrafficMonitor();
            CheckAutoRotateSetting();
            if (TunnelService.State == TunnelState.Running &&
                NetworkProbe.CachedExit is null &&
                DateTime.UtcNow - _lastExitAttempt > TimeSpan.FromSeconds(30))
            {
                _ = EnsureExitAsync();
            }

            if (_handler is not null && _tick is not null)
            {
                _handler.PostDelayed(_tick, 3000);
            }
        };
        _handler.PostDelayed(_tick, 3000);
    }

    private int _lastAutoRotate = -1;
    private DateTime _lastAutoRotateCheckUtc = DateTime.MinValue;

    /// <summary>
    /// Раз в 15 секунд сверяет системный автоповорот и пишет в журнал, если он
    /// изменился во время работы. Нужно только для разбора жалобы «после обновления
    /// включается автоповорот»: видно, меняет ли его система на ходу.
    /// </summary>
    private void CheckAutoRotateSetting()
    {
        if (DateTime.UtcNow - _lastAutoRotateCheckUtc < TimeSpan.FromSeconds(15))
        {
            return;
        }

        _lastAutoRotateCheckUtc = DateTime.UtcNow;
        int auto;
        try
        {
            auto = Android.Provider.Settings.System.GetInt(
                ContentResolver,
                Android.Provider.Settings.System.AccelerometerRotation,
                -1);
        }
        catch (Exception)
        {
            return;
        }

        if (_lastAutoRotate < 0)
        {
            _lastAutoRotate = auto;
            return;
        }

        if (auto != _lastAutoRotate)
        {
            _lastAutoRotate = auto;
            DeviceProfile.LogRotationState("настройка изменилась на ходу");
        }
    }

    /// <summary>
    /// После возврата в приложение счётчики не должны висеть нулями до пятиминутной
    /// перепроверки: проверяем ранее рабочие серверы одной небольшой партией.
    /// Всё идёт в фоне и с задержкой — окно должно успеть нарисоваться: снимок списка
    /// серверов и запуск :probe на первом кадре давали зависание и ANR.
    /// </summary>
    private async Task EnsureFreshCountersAsync(CancellationToken token)
    {
        // На ТВ фонового поиска нет: счётчики берутся из кэша (LAN/ручные действия).
        if (DeviceProfile.IsTelevision)
        {
            return;
        }

        try
        {
            // Пауза нужна, чтобы тяжёлая работа не совпала с отрисовкой экрана после
            // возврата из фона (дедлок остановки мира MonoVM). 1,2 с хватает: работа
            // идёт в фоне, а не на UI-потоке.
            await Task.Delay(1200, token).ConfigureAwait(false);

            if (SettingsStore.Current.AutomationPaused || ProbeClient.IsPaused ||
                ProbeClient.IsRunning || ProbeClient.IsManualRun)
            {
                return;
            }

            await Task.Run(() => NodeStore.EnsureLoaded(), token).ConfigureAwait(false);

            // Возврат в приложение: будим планировщик — он сбрасывает время последней
            // перепроверки и через 2 секунды проверяет рабочие серверы, а не ждёт
            // 5–15 минут следующего такта (жалоба 25.12.2026: в шапке 92 рабочих,
            // а кнопка сервиса/«Сменить сервер» видит только старые результаты).
            ProbeScheduler.Start(Android.App.Application.Context);

            // Если рабочих достаточно — показываем результат последней проверки из кэша,
            // дальше работает обычный фон. Здесь — только быстрый добор, если их мало.
            if (NodeStore.Summary().Working >= ProbeProfile.MinWorking)
            {
                return;
            }

            // workingOnly: только серверы, которые уже были рабочими и чья проверка истекла.
            NodeStore.ExtendStartupGrace();
            var summary = await ProbeClient
                .RunBatchAsync(20, token, workingOnly: true)
                .ConfigureAwait(false);
            if (summary.Tested > 0 && !token.IsCancellationRequested)
            {
                NodeStore.EndStartupGraceIfNoStale();
                RunOnUiThread(RefreshHeader);
            }
        }
        catch (System.OperationCanceledException)
        {
            // Вернулись в фон до конца обновления — ничего страшного.
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Не удалось быстро обновить счётчики при возврате", exception);
        }
    }

    protected override void OnPause()
    {
        StopTrafficMonitor();
        NodeStore.EarlySnapshotPublished -= OnEarlySnapshotPublished;

        // Обновление счётчиков, запущенное при возврате, уже не нужно: партия
        // не должна занимать :probe, пока приложение в фоне.
        _resumeCountersCts?.Cancel();
        _resumeCountersCts?.Dispose();
        _resumeCountersCts = null;

        // Дописываем кэш при уходе из приложения: рабочий файл маленький,
        // а куча непроверенных могла ждать своей очереди.
        _ = Task.Run(() => NodeStore.SaveNodes(force: true));

        if (_handler is not null && _tick is not null)
        {
            _handler.RemoveCallbacks(_tick);
        }

        _handler = null;
        _tick = null;
        base.OnPause();
    }

    // ------------------------------------------------------------- подключение

    private bool _connecting;
    private string? _connectText;
    private CancellationTokenSource? _connectCts;

    /// <summary>
    /// Выбранный сервис живёт в службе: Activity пересоздаётся, а приоритет
    /// переключения должен сохраниться.
    /// </summary>
    private NodeStore.QuickService? _activeService
    {
        get => TunnelService.ActiveService;
        set => TunnelService.ActiveService = value;
    }

    private bool _finding;
    private CancellationTokenSource? _findCts;
    private bool _loadingRequested;
    private bool _switchingNode;
    private string? _headerDetail;
    private DateTime _headerDetailUntil = DateTime.MinValue;
    private TextView? _findButton;
    private TextView? _autoButton;

    private LinearLayout? _nextNodeButton;

    /// <summary>
    /// Сколько партий по 150 серверов проверять, пока не найдётся сервер с доступом к сервису.
    /// Серверы проверяются без повторов, поэтому следующее нажатие продолжит с этого места.
    /// </summary>
    private const int FindForServiceBatches = 10;

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == ImportFileRequestCode)
        {
            if (resultCode == Result.Ok && data?.Data is { } fileUri)
            {
                _ = ImportServersFromUriAsync(fileUri);
            }

            return;
        }

        if (requestCode != VpnRequestCode)
        {
            return;
        }

        if (resultCode == Result.Ok && _pendingBypass is not null)
        {
            VpnStarter.StartBypass(this, _pendingBypass.Value);
            SetConnectionStatus("Запускаю TUN-обход…");
            ScheduleHeaderRefresh();
            new Handler(Looper.MainLooper!).PostDelayed(() => SelectTab(0), 900);
            _pendingBypass = null;
            _pendingConfig = null;
            return;
        }

        if (resultCode == Result.Ok && _pendingAutoService is { } autoService)
        {
            // Разрешение VPN выдано для автоподключения при открытии.
            _pendingAutoService = null;
            _pendingConfig = null;
            _pendingBypass = null;
            AppLog.Write("android",
                $"Автоподключение при открытии: разрешение VPN выдано — {ServiceName(autoService)}");
            StartForService(autoService, automatic: true);
            return;
        }
        _pendingAutoService = null;

        if (resultCode == Result.Ok && _pendingConfig is not null)
        {
            if (!VpnStarter.CanStartServer(out var blockedReason))
            {
                Ui.Toast(this, blockedReason);
                _pendingConfig = null;
                return;
            }

            // Показываем запрос разрешения VPN — фоновая проверка отсева могла
            // успеть стартовать: StartUserAsync снова её отменит и дождётся.
            _ = VpnStarter.StartUserAsync(this, _pendingConfig);
            SetConnectionStatus("Подключаюсь…");
            ScheduleHeaderRefresh();
            ScheduleExitProbe();
        }
        else
        {
            SetConnectionStatus("Пользователь отклонил разрешение VPN");
        }

        _pendingConfig = null;
        _pendingBypass = null;
    }

    private const int StartupPermissionRequest = 1002;
    private const string LocalNetworkPermission = "android.permission.ACCESS_LOCAL_NETWORK";

    /// <summary>
    /// Стартовые runtime-разрешения одним запросом: уведомления (Android 13+) и доступ к
    /// локальной сети (Android 16+). Без второго система молча блокирует LAN-обмен, даже
    /// если UDP/HTTP-сокеты уже открыты.
    /// </summary>
    private void EnsureStartupPermissions()
    {
        var missing = new List<string>();
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
                CheckSelfPermission(Android.Manifest.Permission.PostNotifications) !=
                Android.Content.PM.Permission.Granted)
            {
                missing.Add(Android.Manifest.Permission.PostNotifications);
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(36) &&
                CheckSelfPermission(LocalNetworkPermission) != Android.Content.PM.Permission.Granted)
            {
                missing.Add(LocalNetworkPermission);
            }

            if (missing.Count > 0)
            {
                RequestPermissions(missing.ToArray(), StartupPermissionRequest);
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Не удалось запросить стартовые разрешения", exception);
        }
    }

    public override void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        Android.Content.PM.Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != StartupPermissionRequest || permissions is null)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(36) &&
            Array.IndexOf(permissions, LocalNetworkPermission) >= 0)
        {
            if (CheckSelfPermission(LocalNetworkPermission) == Android.Content.PM.Permission.Granted)
            {
                // Разрешение могли выдать уже после старта LAN-службы: перезапускаем
                // сокеты, чтобы обмен с соседями пошёл сразу, без перезапуска приложения.
                LanSyncHost.Stop();
                LanSyncHost.SyncState(this);
                AppLog.Write("lan", "Разрешение локальной сети получено — LAN-обмен перезапущен");
            }
            else
            {
                AppLog.Write("lan",
                    "Нет разрешения ACCESS_LOCAL_NETWORK — система блокирует LAN-обмен");
            }
        }
    }

    private void ScheduleMaintenance()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                Maintenance.EnsureScheduled(this);
                await Maintenance.RunAsync(this);
                await Task.Run(() => ProbeScheduler.Start(this));
            }
            catch (Exception exception)
            {
                AppLog.Write("maintenance", "Стартовое обслуживание не удалось", exception);
            }
        });
    }
}

/// <summary>Идентификаторы общих иконок для мест, где имя ресурса нужно явно.</summary>
internal static class DrawableIds
{
    public static int Bolt => Resource.Drawable.ic_bolt;
}
