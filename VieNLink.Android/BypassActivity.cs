using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace VieNLink.Mobile;

/// <summary>
/// TUN-обход без прокси-сервера: TUN → встроенный SOCKS5-форвардер, который режет TLS ClientHello.
/// Стратегии те же, что в общем ядре; удачный выбор запоминается в bypass-profiles.json.
/// Автоподбор из Android-версии недоступен: процесс приложения исключён из TUN, поэтому
/// проверить результат можно только из другого приложения или после отключения.
/// </summary>
#if DEBUG
[Activity(Label = "TUN-обход", Theme = "@style/Theme.VieNLink", Exported = true)]
#else
[Activity(Label = "TUN-обход", Theme = "@style/Theme.VieNLink")]
#endif
public sealed class BypassActivity : BaseActivity
{
    private const int VpnRequestCode = 3003;
    private const int StatusIntervalMs = 2000;

    private readonly List<StreamFragmentStrategy> _strategies = TlsFragmentForwarder.Strategies
        .OrderByDescending(strategy => strategy.Mode == StreamFragmentMode.Oob)
        .ThenByDescending(strategy => strategy.Mode == StreamFragmentMode.RecordSplit)
        .ToList();

    private LinearLayout? _list;
    private TextView? _status;
    private TextView? _forwarder;
    private TextView? _strategyHeader;
    private TextView? _statsNetwork;
    private TextView? _statsApplied;
    private TextView? _statsSaved;
    private TextView? _statsForwarder;
    private TextView? _statsAutotune;
    private TextView? _statsChecks;
    private CheckBox? _quicCheck;
    private string? _lastPageResult;
    private string? _lastPreviewResult;
    private string? _lastVideoResult;
    private string? _lastQuicResult;
    private Button? _start;
    private Button? _stop;
    private Button? _autotuneQuick;
    private Button? _autotuneBest;
    private TextView? _autotuneStatus;
    private TextView? _autotunePhase;
    private ProgressBar? _autotuneProgress;
    private CancellationTokenSource? _autotuneCts;
    private Spinner? _previewSpinner;
    private bool _previewSpinnerReady;
    private Spinner? _videoSpinner;
    private bool _videoSpinnerReady;
    // Программная установка выбора счётчика и первичные события Android не должны
    // считаться ручным выбором пользователя (иначе пресет помечается manual и
    // перестаёт обновляться автоподбором).
    private bool _syncingSpinners;
    private bool _previewUserChange;
    private bool _videoUserChange;
    private int _selected;
    private string _lastNetworkKey = string.Empty;
    private Handler? _handler;
    private Action? _tick;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // В ТВ-сборке TUN-обход вырезан: экран не должен открываться даже случайно.
        if (DeviceProfile.IsTelevision)
        {
            Finish();
            return;
        }

        BuildUi();

        var saved = NetworkPresets.ResolvePage(this);

        _selected = Math.Max(0, _strategies.FindIndex(strategy =>
            strategy.Mode.ToString().Equals(saved, StringComparison.OrdinalIgnoreCase)));

        // Если обход уже работает, показываем выбранной реально запущенную стратегию,
        // а не только сохранённый пресет (они могут разойтись после смены сети).
        if (ForwarderHost.IsRunning)
        {
            var running = _strategies.FindIndex(strategy => strategy.Mode == ForwarderHost.Mode);
            if (running >= 0)
            {
                _selected = running;
            }
        }

        AppLog.Write("tun-bypass", "Экран TUN: " + NetworkPresets.Describe(this));
        _lastNetworkKey = NetworkPresets.Key(this);

        // Обновляемая база операторов: проверяем не чаще раза в сутки, экран не ждёт.
        _ = Task.Run(async () =>
        {
            try
            {
                await ProviderPresetStore.RefreshRemoteAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                AppLog.Write("presets", "Обновление базы операторов не удалось", exception);
            }
        });

        if (Intent?.GetBooleanExtra("start", false) == true)
        {
            _ = new Handler(Looper.MainLooper!).Post(StartBypass);
        }

        RenderStrategies();
        UpdateButtons();
    }

    private void BuildUi()
    {
        var page = ColumnPage();

        var top = Ui.Row(this);
        top.AddView(Ui.Pill(this, P, "Назад", UiButtonKind.Ghost, Finish));
        var title = Ui.Title(this, "TUN-обход", P);
        title.SetPadding(Ui.Dp(this, 10), 0, 0, 0);
        top.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        top.AddView(Ui.Badge(this, P, "БЕТА", P.Warning));
        page.AddView(top);

        var info = Ui.Banner(P, this, P.Accent, "Без сервера и без root",
            "sing-box поднимает TUN, TCP идёт в собственный SOCKS5-форвардер, который режет TLS " +
            "ClientHello. На SNI-блоке страницы открываются; при блоке по IP (часто видео YouTube) " +
            "нужен прокси-сервер.");
        page.AddView(info);

        var state = Ui.HeaderCard(P, this);
        _status = Ui.Text(this, VpnStarter.StateLabel, 16f, P.TextStrong, bold: true);
        state.AddView(_status);
        _forwarder = Ui.Hint(this, "Форвардер не запущен", P);
        _forwarder.SetPadding(0, Ui.Dp(this, 6), 0, 0);
        state.AddView(_forwarder);
        page.AddView(state);

        // Все данные, которые участвуют в выборе, — отдельными блоками, чтобы читалось.
        var statsCard = Ui.Card(P, this);
        statsCard.AddView(Ui.Text(this, "Данные обхода", 14.5f, P.TextStrong, bold: true));
        _statsNetwork = AddStatsGroup(statsCard, "СЕТЬ");
        _statsApplied = AddStatsGroup(statsCard, "ЧТО ПРИМЕНЯЕТСЯ");
        _statsSaved = AddStatsGroup(statsCard, "СОХРАНЁННЫЕ ПОДБОРКИ");
        _statsForwarder = AddStatsGroup(statsCard, "ФОРВАРДЕР");
        _statsAutotune = AddStatsGroup(statsCard, "ПОСЛЕДНИЙ ПОДБОР");
        _statsChecks = AddStatsGroup(statsCard, "ЧЕМ ПРОВЕРЯЕТСЯ");
        if (_statsChecks is not null)
        {
            _statsChecks.Text =
                "Страница: www.youtube.com · API youtubei\n" +
                "Превью: i.ytimg.com · yt3.ggpht.com\n" +
                "Видео: поток rr*.googlevideo.com (≥64 КБ) или ответ медиасервера\n" +
                "QUIC: настоящий Initial на www.google.com";
        }

        Ui.Add(page, statsCard, 10);

        var actions = Ui.Row(this);
        _start = MakePrimary("Включить TUN-обход", StartBypass);
        _stop = MakeSecondary("Выключить обход", () => VpnStarter.Stop(this));
        actions.AddView(_start, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        actions.AddView(new Space(this), new LinearLayout.LayoutParams(Ui.Dp(this, 8), 1));
        actions.AddView(_stop, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        Ui.Add(page, actions, 12);

        var autotune = Ui.Card(P, this);
        var autotuneTop = Ui.Row(this);
        autotuneTop.AddView(Ui.Text(this, "Подбор стратегии", 14.5f, P.TextStrong, bold: true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        autotuneTop.AddView(Ui.Badge(this, P, "5–10 МИН", P.Accent));
        autotune.AddView(autotuneTop);

        // Показатели хода: какой этап (страница/видео), какая стратегия по счёту и что вышло.
        _autotunePhase = Ui.Text(this, string.Empty, 14f, P.TextStrong, bold: true);
        _autotunePhase.Visibility = ViewStates.Gone;
        _autotunePhase.SetPadding(0, Ui.Dp(this, 6), 0, 0);
        autotune.AddView(_autotunePhase);

        _autotuneProgress = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Indeterminate = false,
            Max = 1,
            Progress = 0,
            Visibility = ViewStates.Gone,
        };
        _autotuneProgress.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(P.Accent);
        _autotuneProgress.ProgressBackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(P.Inner);
        var progressLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Ui.Dp(this, 8));
        progressLayout.TopMargin = Ui.Dp(this, 6);
        progressLayout.BottomMargin = Ui.Dp(this, 6);
        autotune.AddView(_autotuneProgress, progressLayout);

        _autotuneStatus = Ui.Hint(this,
            "Подбор идёт отдельно для страницы, превью и видео и сохраняет три стратегии для " +
            "текущей сети. «Первая рабочая» — быстрый перебор: останавливается на первой рабочей " +
            "стратегии на каждом этапе. «Подобрать лучшую» — проверяет все стратегии и выбирает по " +
            "числу доменов и скорости (КБ/с), для видео — по реальному потоку. Потом обход включается " +
            "сразу: страница, превью и видео работают одновременно, каждое со своей стратегией. " +
            "Подбор можно остановить кнопкой. Если видео идёт, а проба пишет «0 байт» — видео " +
            "тянется по QUIC, TCP-стратегия ему не нужна.", P);
        _autotuneStatus.SetPadding(0, Ui.Dp(this, 4), 0, Ui.Dp(this, 8));
        autotune.AddView(_autotuneStatus);

        var autotuneActions = Ui.Row(this);
        _autotuneQuick = MakeSecondary("Первая рабочая", () => RunAutotune(AutotuneMode.Quick));
        _autotuneBest = MakeSecondary("Подобрать лучшую", () => RunAutotune(AutotuneMode.Best));
        autotuneActions.AddView(_autotuneQuick,
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        autotuneActions.AddView(new Space(this), new LinearLayout.LayoutParams(Ui.Dp(this, 8), 1));
        autotuneActions.AddView(_autotuneBest,
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        autotune.AddView(autotuneActions);

        var sharePresets = MakeSecondary("Поделиться подборками под операторов", ShareProviderPresets);
        var shareLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        shareLayout.TopMargin = Ui.Dp(this, 8);
        autotune.AddView(sharePresets, shareLayout);
        Ui.Add(page, autotune, 12);

        var previewCard = Ui.Card(P, this);
        previewCard.AddView(Ui.Text(this, "Стратегия для превью (i.ytimg.com / yt3.ggpht.com)", 14.5f, P.TextStrong, bold: true));
        previewCard.AddView(Ui.Hint(this,
            "Превью и аватарки YouTube — отдельный слот: стратегия для них не обязана совпадать " +
            "со страницей или видеопотоком. «Как для страниц» — использовать стратегию страницы.", P));
        _previewSpinner = new Spinner(this);
        var previewItems = new List<string> { "Как для страниц" };
        previewItems.AddRange(_strategies.Select(strategy => strategy.Name));
        var previewAdapter = new ArrayAdapter<string>(
            this, Android.Resource.Layout.SimpleSpinnerItem, previewItems);
        previewAdapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        _previewSpinner.Adapter = previewAdapter;
        var savedPreview = NetworkPresets.GetPreview(this);
        var savedPreviewIndex = _strategies.FindIndex(
            strategy => strategy.Mode.ToString().Equals(savedPreview, StringComparison.OrdinalIgnoreCase));
        _previewSpinner.SetSelection(savedPreviewIndex >= 0 ? savedPreviewIndex + 1 : 0, false);
        // Spinner — это AdapterView: Click (setOnClickListener) на нём запрещён и роняет
        // приложение исключением. Пользовательский выбор ловим по касанию/клавише пульта.
        _previewSpinner.Touch += (_, _) => _previewUserChange = true;
        _previewSpinner.KeyPress += (_, _) => _previewUserChange = true;
        _previewSpinner.ItemSelected += (_, args) =>
        {
            if (!_previewSpinnerReady || _syncingSpinners || !_previewUserChange)
            {
                // Первичное событие Spinner после layout и программный SetSelection —
                // не выбор пользователя: не помечаем пресет как manual.
                return;
            }

            _previewUserChange = false;
            var position = (int)args.Position;
            if (position < 0 || position > _strategies.Count)
            {
                return;
            }

            var mode = position <= 0 ? string.Empty : _strategies[position - 1].Mode.ToString();
            if (string.Equals(mode, NetworkPresets.GetPreview(this), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            NetworkPresets.SetPreview(this, mode);
            NetworkPresets.RememberChoice(
                this,
                NetworkPresets.GetPage(this),
                mode,
                NetworkPresets.GetVideo(this),
                NetworkPresets.GetBlockQuic(this));
            AppLog.Write("tun-bypass",
                $"Стратегия превью для «{NetworkPresets.Label(this)}»: " +
                (string.IsNullOrEmpty(mode) ? "как для страниц" : mode));
        };
        _previewSpinner.Post(() => _previewSpinnerReady = true);
        previewCard.AddView(_previewSpinner);
        Ui.Add(page, previewCard, 10);

        var videoCard = Ui.Card(P, this);
        videoCard.AddView(Ui.Text(this, "Стратегия для видео (googlevideo)", 14.5f, P.TextStrong, bold: true));
        videoCard.AddView(Ui.Hint(this,
            "Для видеопотока rr*.googlevideo.com. Если видео идёт по QUIC, эта стратегия " +
            "на него не влияет; для превью и страницы теперь свои отдельные слоты.", P));
        _videoSpinner = new Spinner(this);
        var videoItems = new List<string> { "Как для страниц" };
        videoItems.AddRange(_strategies.Select(strategy => strategy.Name));
        var videoAdapter = new ArrayAdapter<string>(
            this, Android.Resource.Layout.SimpleSpinnerItem, videoItems);
        videoAdapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        _videoSpinner.Adapter = videoAdapter;
        var savedVideo = NetworkPresets.GetVideo(this);
        var savedVideoIndex = _strategies.FindIndex(
            strategy => strategy.Mode.ToString().Equals(savedVideo, StringComparison.OrdinalIgnoreCase));
        _videoSpinner.SetSelection(savedVideoIndex >= 0 ? savedVideoIndex + 1 : 0, false);
        // Spinner — это AdapterView: Click (setOnClickListener) на нём запрещён и роняет
        // приложение исключением. Пользовательский выбор ловим по касанию/клавише пульта.
        _videoSpinner.Touch += (_, _) => _videoUserChange = true;
        _videoSpinner.KeyPress += (_, _) => _videoUserChange = true;
        _videoSpinner.ItemSelected += (_, args) =>
        {
            if (!_videoSpinnerReady || _syncingSpinners || !_videoUserChange)
            {
                // Первичное событие Spinner после layout и программный SetSelection —
                // не выбор пользователя: не помечаем пресет как manual.
                return;
            }

            _videoUserChange = false;
            var position = (int)args.Position;
            if (position < 0 || position > _strategies.Count)
            {
                return;
            }

            var mode = position <= 0 ? string.Empty : _strategies[position - 1].Mode.ToString();
            if (string.Equals(mode, NetworkPresets.GetVideo(this), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            NetworkPresets.SetVideo(this, mode);
            NetworkPresets.RememberChoice(
                this,
                NetworkPresets.GetPage(this),
                NetworkPresets.GetPreview(this),
                mode,
                NetworkPresets.GetBlockQuic(this));
            AppLog.Write("tun-bypass",
                $"Видео-стратегия для «{NetworkPresets.Label(this)}»: " +
                (string.IsNullOrEmpty(mode) ? "как для страниц" : mode));
        };
        _videoSpinner.Post(() => _videoSpinnerReady = true);
        videoCard.AddView(_videoSpinner);
        Ui.Add(page, videoCard, 10);

        var quic = new CheckBox(this)
        {
            Text = "Блокировать QUIC (UDP/443), чтобы браузер шёл по TCP",
            Checked = NetworkPresets.GetBlockQuic(this),
        };
        _quicCheck = quic;
        quic.SetTextColor(P.TextSoft());
        Ui.StyleSystemText(quic);
        quic.CheckedChange += (_, args) =>
        {
            NetworkPresets.SetBlockQuic(this, args.IsChecked);
            AppLog.Write("tun-bypass",
                $"QUIC на «{NetworkPresets.Label(this)}»: " +
                (args.IsChecked ? "блокировать (HTTP-соединения пойдут по TCP)" : "через релей с фейком"));
        };
        page.AddView(quic);
        var quicHint = Ui.Hint(this,
            "QUIC обходит TCP-фрагментацию. Галочка стоит — UDP/443 блокируется и Chrome с YouTube " +
            "переходят на TCP. Галочка снята — QUIC идёт через форвардер: перед настоящим Initial " +
            "уходит фейковый с безобидным SNI (www.google.com). Если с фейком видео стало хуже — " +
            "верните галочку: на некоторых операторах QUIC напрямую работает лучше.", P);
        quicHint.SetPadding(Ui.Dp(this, 28), 0, 0, Ui.Dp(this, 8));
        page.AddView(quicHint);

        var allHosts = new CheckBox(this)
        {
            Text = "Резать все сайты, а не только YouTube / Telegram / Discord",
            Checked = SettingsStore.Current.TunBypassAllHosts,
        };
        allHosts.SetTextColor(P.TextSoft());
        Ui.StyleSystemText(allHosts);
        allHosts.CheckedChange += (_, args) =>
        {
            SettingsStore.Current.TunBypassAllHosts = args.IsChecked;
            SettingsStore.Save();
        };
        page.AddView(allHosts);
        var allHostsHint = Ui.Hint(this,
            "Если провайдер режет сайты вне встроенного списка. Применяется при следующем " +
            "включении обхода; первые запросы к любому сайту могут стать медленнее.", P);
        allHostsHint.SetPadding(Ui.Dp(this, 28), 0, 0, Ui.Dp(this, 8));
        page.AddView(allHostsHint);

        _strategyHeader = Ui.Section(this, "Стратегия фрагментации · " + NetworkPresets.Label(this), P);
        page.AddView(_strategyHeader);
        _list = Ui.Column(this);
        page.AddView(_list);

        var profile = BypassProfileStore.Ranked("tun").FirstOrDefault();
        if (profile is not null)
        {
            var last = Ui.Card(P, this,
                Ui.Text(this, "Последний удачный профиль", 14f, P.TextStrong, bold: true),
                Ui.Hint(this, $"{profile.Name} · качество {profile.Quality}/100 · использован {profile.Uses} раз · " +
                               profile.LastSuccessUtc.ToLocalTime().ToString("dd.MM HH:mm"), P));
            Ui.Add(page, last, 8);
        }

        SetPage(page);
    }

    private Button MakePrimary(string text, Action click)
    {
        var button = new Button(this) { Text = text };
        button.SetTextColor(P.AccentContrast);
        Ui.StyleSystemText(button, 13.5f);
        button.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        button.Background = Ui.Pressable(this, P.Accent, Ui.Blend(P.Accent, P.White, 0.15f), 14);
        button.Click += (_, _) => click();
        return button;
    }

    private Button MakeSecondary(string text, Action click)
    {
        var button = new Button(this) { Text = text };
        button.SetTextColor(P.Text);
        Ui.StyleSystemText(button, 13.5f);
        button.Background = Ui.Pressable(this, P.Surface, P.Inner, 14, P.Border);
        button.Click += (_, _) => click();
        return button;
    }

    private void RenderStrategies()
    {
        if (_list is null)
        {
            return;
        }

        _list.RemoveAllViews();
        for (var index = 0; index < _strategies.Count; index++)
        {
            var strategy = _strategies[index];
            var selected = index == _selected;
            // Лямбда захватывает переменную цикла: без копии после for там остаётся Count.
            var selectedIndex = index;
            var card = Ui.Column(this);
            card.SetPadding(Ui.Dp(this, 14), Ui.Dp(this, 11), Ui.Dp(this, 14), Ui.Dp(this, 11));
            card.Background = Ui.Rounded(selected ? P.AccentSurface : P.Card, 14, this,
                selected ? P.AccentBorder : P.Border);
            card.Clickable = true;
            card.Click += (_, _) =>
            {
                _selected = selectedIndex;
                NetworkPresets.SetPage(this, strategy.Mode.ToString());
                // Ручной выбор: попадает в базу по операторам и не перезаписывается автоподбором.
                NetworkPresets.RememberChoice(
                    this,
                    strategy.Mode.ToString(),
                    NetworkPresets.GetPreview(this),
                    NetworkPresets.GetVideo(this),
                    NetworkPresets.GetBlockQuic(this));
                RenderStrategies();
                // Если TUN-обход уже работает — применяем выбор сразу, без ручного перезапуска.
                if (TunnelService.IsBypassMode && TunnelService.State == TunnelState.Running)
                {
                    VpnStarter.StartBypass(this, strategy.Mode);
                }
            };

            var row = Ui.Row(this);
            row.AddView(Ui.Text(this, strategy.Name, 14f, selected ? P.Accent : P.TextStrong, bold: true),
                new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            if (strategy.Mode == StreamFragmentMode.Oob)
            {
                row.AddView(Ui.Badge(this, P, "РЕКОМЕНДУЕТСЯ", P.Positive));
            }

            if (selected)
            {
                row.AddView(Ui.Badge(this, P, "ВЫБРАНО", P.Accent));
            }

            card.AddView(row);
            var description = Ui.Hint(this, strategy.Description, P);
            description.SetPadding(0, Ui.Dp(this, 3), 0, 0);
            card.AddView(description);

            var layout = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            layout.BottomMargin = Ui.Dp(this, 7);
            _list.AddView(card, layout);
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        // Пока открыт экран TUN-обхода, фоновая проверка отсева не должна
        // самовольно поднимать VPN-сервер (особенно во время подбора стратегии).
        BypassAutotune.IsUserOnTunScreen = true;
        RejectedBootCheckService.CancelIfRunning();
        RefreshStatus();

        _handler = new Handler(Looper.MainLooper!);
        _tick = () =>
        {
            RefreshStatus();
            if (_handler is not null && _tick is not null)
            {
                _handler.PostDelayed(_tick, StatusIntervalMs);
            }
        };
        _handler.PostDelayed(_tick, StatusIntervalMs);
    }

    protected override void OnPause()
    {
        if (_handler is not null && _tick is not null)
        {
            _handler.RemoveCallbacks(_tick);
        }

        _handler = null;
        _tick = null;
        BypassAutotune.IsUserOnTunScreen = false;
        base.OnPause();
    }

    private void StartBypass()
    {
        if (!VpnStarter.CanStartBypass(out var blockedReason))
        {
            Ui.Toast(this, blockedReason);
            return;
        }

        if (_selected < 0 || _selected >= _strategies.Count)
        {
            _selected = 0;
        }

        var strategy = _strategies[_selected];
        NetworkPresets.SetPage(this, strategy.Mode.ToString());
        AppLog.Write("tun-bypass",
            $"Старт TUN-обхода: «{strategy.Name}»; {NetworkPresets.Describe(this)}");

        var request = VpnStarter.PrepareRequest(this);
        if (request is not null)
        {
            StartActivityForResult(request, VpnRequestCode);
            return;
        }

        Launch(strategy);
    }

    private void Launch(StreamFragmentStrategy strategy)
    {
        VpnStarter.StartBypass(this, strategy.Mode);

        BypassProfileStore.Record(new BypassProfile
        {
            Mode = "tun",
            StrategyIndex = _selected,
            Name = strategy.Name,
            Quality = 30,
            BlockQuic = NetworkPresets.GetBlockQuic(this),
            Uses = 1,
        });

        // Ручной выбор запоминается по клику на карточку стратегии (RecordChoice),
        // а простое «Включить» с готовым пресетом ручным выбором не считается:
        // иначе подтверждённый базой оператора пресет нельзя было бы обновить автоподбором.
        Ui.Toast(this, "Запускаю TUN-обход: " + strategy.Name);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != VpnRequestCode)
        {
            return;
        }

        if (resultCode == Result.Ok)
        {
            if (_selected < 0 || _selected >= _strategies.Count)
            {
                _selected = 0;
            }

            Launch(_strategies[_selected]);
        }
        else
        {
            Ui.Toast(this, "Разрешение VPN не выдано");
        }
    }

    private async void RunAutotune(AutotuneMode mode)
    {
        // Пока идёт перебор, кнопка, которой его запустили, работает как «Остановить подбор».
        if (_autotuneCts is not null)
        {
            _autotuneCts.Cancel();
            if (_autotuneStatus is not null)
            {
                _autotuneStatus.Text = "Останавливаю подбор…";
            }

            return;
        }

        if (BypassAutotune.IsRunning)
        {
            Ui.Toast(this, "Подбор уже идёт");
            if (_autotuneStatus is not null)
            {
                _autotuneStatus.Text = "Подбор уже идёт — дождитесь окончания или остановите его.";
            }

            return;
        }

        // Если прямо сейчас фоновая проверка отсева поднимает свой тестовый VPN,
        // останавливаем её: иначе она включает сервер посреди подбора TUN.
        if (RejectedBootCheckService.IsRunning)
        {
            if (_autotuneStatus is not null)
            {
                _autotuneStatus.Text = "Останавливаю фоновую проверку серверов…";
            }

            await RejectedBootCheckService.CancelAndWaitAsync(TimeSpan.FromSeconds(5));
        }

        if (TunnelService.State == TunnelState.Running || ForwarderHost.IsRunning)
        {
            Ui.Toast(this, "Сначала выключите обход");
            return;
        }

        var cts = new CancellationTokenSource();
        _autotuneCts = cts;
        SetAutotuneRunning(true, mode);
        var cancelled = false;
        var modeLabel = mode == AutotuneMode.Best ? "«Подобрать лучшую»" : "«Первая рабочая»";
        AppLog.Write("tun-bypass",
            $"Подбор стратегии ({modeLabel}): " + NetworkPresets.Describe(this));

        if (_autotunePhase is not null)
        {
            _autotunePhase.Visibility = ViewStates.Visible;
            _autotunePhase.Text = "Подбираю стратегию…";
        }

        if (_autotuneProgress is not null)
        {
            _autotuneProgress.Visibility = ViewStates.Visible;
            _autotuneProgress.Max = 1;
            _autotuneProgress.Progress = 0;
        }

        if (_autotuneStatus is not null)
        {
            _autotuneStatus.Text = "Готовлюсь…";
        }

        IProgress<AutotuneStep> progress = new Progress<AutotuneStep>(step =>
        {
            AppLog.Write("tun-bypass", "автоподбор: " + step.Text);
            if (_autotunePhase is not null)
            {
                _autotunePhase.Text = step.Scope switch
                {
                    AutotuneScope.Preview => "Шаг 2 из 3 · превью (i.ytimg.com)",
                    AutotuneScope.Video => "Шаг 3 из 3 · видео (googlevideo)",
                    _ => "Шаг 1 из 3 · страница YouTube",
                };
            }

            if (_autotuneProgress is not null)
            {
                _autotuneProgress.Max = Math.Max(step.Total, 1);
                _autotuneProgress.Progress = Math.Clamp(step.Index, 0, step.Total);
            }

            if (_autotuneStatus is not null)
            {
                _autotuneStatus.Text = step.Text;
            }
        });

        BypassAutotuneOutcome? outcome = null;
        try
        {
            // Вся проверка и сохранение результата — в общем BypassAutotune: та же кнопка
            // работает и на главном экране, и здесь, тексты итога не расходятся.
            outcome = await BypassAutotune.RunAsync(this, mode, progress, cts.Token);
        }
        catch (System.OperationCanceledException)
        {
            cancelled = true;
            AppLog.Write("tun-bypass", "Подбор стратегии: остановлен");
        }
        catch (Exception exception)
        {
            AppLog.Write("tun-bypass", "Подбор стратегии не удался", exception);
            if (_autotuneStatus is not null)
            {
                _autotuneStatus.Text = "Подбор не удался: " + exception.Message;
            }

            Ui.Toast(this, "Подбор не удался: " + exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_autotuneCts, cts))
            {
                _autotuneCts = null;
            }

            cts.Dispose();
            SetAutotuneRunning(false);
        }

        if (cancelled)
        {
            _lastPageResult = modeLabel + ": остановлен";
            _lastPreviewResult = null;
            _lastVideoResult = null;
            PersistAutotuneResult();
            if (_autotunePhase is not null)
            {
                _autotunePhase.Text = "Подбор остановлен";
            }

            if (_autotuneStatus is not null)
            {
                _autotuneStatus.Text = "Подбор остановлен.";
            }

            return;
        }

        if (outcome is null)
        {
            return;
        }

        if (outcome.Aborted)
        {
            _lastPageResult = modeLabel + ": прерван — сеть пропала";
            _lastPreviewResult = null;
            _lastVideoResult = null;
            PersistAutotuneResult();
            if (_autotunePhase is not null)
            {
                _autotunePhase.Text = "Подбор прерван";
            }

            if (_autotuneStatus is not null)
            {
                _autotuneStatus.Text = "Подбор прерван: сеть перестала отвечать. Проверьте подключение и повторите.";
            }

            AppLog.Write("tun-bypass", "Подбор стратегии прерван: сеть перестала отвечать");
            return;
        }

        // QUIC проверен: показываем честный итог и приводим галочку к сохранённому пресету.
        _lastQuicResult = outcome.QuicDetail;
        if (outcome.QuicProbed)
        {
            AppLog.Write("tun-bypass", outcome.QuicOk
                ? "QUIC: проба прошла — оставляю через релей"
                : "QUIC: проба не прошла — настройку не меняю (решит реальный трафик)");
            if (_quicCheck is not null)
            {
                _quicCheck.Checked = NetworkPresets.GetBlockQuic(this);
            }
        }

        // Применяем после снятия состояния подбора: запуск обхода отменяет активный подбор.
        if (outcome.Page?.Strategy is not null)
        {
            var index = _strategies.IndexOf(outcome.Page.Strategy);
            if (index >= 0)
            {
                _selected = index;
                RenderStrategies();
            }
        }

        // Счётчики показывают то, что реально сохранено в пресете. Для видео BypassAutotune
        // сохраняет стратегию только при реальном видеопотоке; при SNI-only/только звук
        // остаётся прежняя видео-стратегия, и счётчик не должен вводить в заблуждение.
        SyncPreviewSpinner(NetworkPresets.GetPreview(this));
        SyncVideoSpinner(NetworkPresets.GetVideo(this));

        var summary = outcome.Summary(NetworkPresets.Label(this));
        _lastPageResult = outcome.PageDetail;
        _lastPreviewResult = outcome.PreviewDetail;
        _lastVideoResult = outcome.VideoDetail;
        if (_autotunePhase is not null)
        {
            _autotunePhase.Text = "Готово";
        }

        if (_autotuneStatus is not null)
        {
            _autotuneStatus.Text = summary;
        }

        Ui.Toast(this, summary);
        AppLog.Write("tun-bypass", "Подбор стратегии: " + summary);
        PersistAutotuneResult();

        // Автоматически включаем только подтверждённую страницу (с превью).
        if (outcome.Strong)
        {
            StartBypass();
        }
    }

    /// <summary>
    /// Отдаёт собранную базу параметров по операторам текстом: разработчик забирает её
    /// и вшивает в следующую сборку. Wi-Fi SSID не экспортируются (личные данные).
    /// </summary>
    private void ShareProviderPresets()
    {
        try
        {
            var count = ProviderPresetStore.ExportCount();
            if (count == 0)
            {
                // На Wi-Fi экспорт пустой: раньше кнопка отдавала «{"presets":[]}»,
                // и это выглядело как «поделиться ничего не копирует».
                AppLog.Write("presets",
                    "Экспорт базы: подборок по операторам нет — делиться нечем (Wi-Fi не выгружается)");
                Ui.Toast(this,
                    "Подборок по операторам пока нет. Записи для Wi-Fi не выгружаются — " +
                    "SSID это личные данные. Подключитесь к мобильной сети и подберите обход там.");
                return;
            }

            var json = ProviderPresetStore.ExportJson();
            AppLog.Write("presets", "Экспорт базы параметров обходов: " + json.ReplaceLineEndings(" "));

            // Сразу кладём в буфер: работает и там, где «Поделиться» не открывается.
            if (GetSystemService(ClipboardService) is ClipboardManager clipboard)
            {
                clipboard.PrimaryClip = ClipData.NewPlainText("VieNLink: параметры обхода", json);
            }
            Ui.Toast(this, $"Скопировано в буфер: записей подборок {count}");

            var intent = new Intent(Intent.ActionSend).SetType("text/plain");
            intent.PutExtra(Intent.ExtraSubject, "VieNLink: параметры обхода по операторам");
            intent.PutExtra(Intent.ExtraText, json);
            StartActivity(Intent.CreateChooser(intent, "Поделиться подборками"));
        }
        catch (Exception exception)
        {
            AppLog.Write("presets", "Не удалось поделиться подборками", exception);
            Ui.Toast(this, "Не удалось поделиться: " + exception.Message);
        }
    }

    /// <summary>Итог подбора сохраняем в настройки: экран TUN покажет его и после перезапуска.</summary>
    private void PersistAutotuneResult()
    {
        var summary = _lastPageResult ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(_lastPreviewResult))
        {
            summary += "\nПревью: " + _lastPreviewResult;
        }

        if (!string.IsNullOrWhiteSpace(_lastVideoResult))
        {
            summary += "\nВидео: " + _lastVideoResult;
        }

        AndroidSettingsStore.RecordAutotune(summary, _lastQuicResult);
    }

    /// <summary>
    /// Программно выставляет счётчик превью на сохранённую стратегию, не считая это
    /// ручным выбором пользователя (флаг сбрасывается и до, и после SetSelection).
    /// </summary>
    private void SyncPreviewSpinner(string mode)
    {
        if (_previewSpinner is null)
        {
            return;
        }

        var index = _strategies.FindIndex(strategy => strategy.Mode.ToString()
            .Equals(mode, StringComparison.OrdinalIgnoreCase));
        _previewUserChange = false;
        _syncingSpinners = true;
        try
        {
            _previewSpinner.SetSelection(index >= 0 ? index + 1 : 0, false);
        }
        finally
        {
            _syncingSpinners = false;
        }
    }

    private void SyncVideoSpinner(string mode)
    {
        if (_videoSpinner is null)
        {
            return;
        }

        var index = _strategies.FindIndex(strategy => strategy.Mode.ToString()
            .Equals(mode, StringComparison.OrdinalIgnoreCase));
        _videoUserChange = false;
        _syncingSpinners = true;
        try
        {
            _videoSpinner.SetSelection(index >= 0 ? index + 1 : 0, false);
        }
        finally
        {
            _syncingSpinners = false;
        }
    }

    private void SetAutotuneRunning(bool running, AutotuneMode mode = AutotuneMode.Quick)    {
        if (_autotuneQuick is null || _autotuneBest is null)
        {
            return;
        }

        if (running)
        {
            var cancel = mode == AutotuneMode.Best ? _autotuneBest : _autotuneQuick;
            var other = mode == AutotuneMode.Best ? _autotuneQuick : _autotuneBest;
            cancel.Text = "Остановить подбор";
            cancel.Enabled = true;
            cancel.Alpha = 1f;
            other.Enabled = false;
            other.Alpha = 0.5f;
            return;
        }

        _autotuneQuick.Text = "Первая рабочая";
        _autotuneQuick.Enabled = true;
        _autotuneQuick.Alpha = 1f;
        _autotuneBest.Text = "Подобрать лучшую";
        _autotuneBest.Enabled = true;
        _autotuneBest.Alpha = 1f;
    }

    protected override void OnDestroy()
    {
        _autotuneCts?.Cancel();
        base.OnDestroy();
    }

    private void RefreshStatus()
    {
        if (_status is null)
        {
            return;
        }

        var running = TunnelService.State == TunnelState.Running;
        var bypass = TunnelService.IsBypassMode;
        _status.Text = bypass ? "TUN-обход (бета) работает" : running ? "Подключён прокси-сервер" : "VPN не подключён";
        _status.SetTextColor(bypass || running ? P.Positive : P.TextStrong);

        if (_strategyHeader is not null)
        {
            // Сеть могла смениться (Wi-Fi ↔ LTE): заголовок показывает, чей пресет загружен.
            _strategyHeader.Text = "Стратегия фрагментации · " + NetworkPresets.Label(this);
        }

        // Смена сети: подхватываем сохранённый пресет уже этой сети (или реально запущенную
        // стратегию), чтобы экран не показывал выбор прошлого оператора.
        var snapshot = NetworkPresets.Snapshot(this);
        RefreshStats(snapshot);
        if (!string.Equals(snapshot.Key, _lastNetworkKey, StringComparison.Ordinal))
        {
            _lastNetworkKey = snapshot.Key;
            var target = ForwarderHost.IsRunning
                ? _strategies.FindIndex(strategy => strategy.Mode == ForwarderHost.Mode)
                : _strategies.FindIndex(strategy => strategy.Mode.ToString()
                    .Equals(snapshot.Page, StringComparison.OrdinalIgnoreCase));
            if (target >= 0 && target != _selected)
            {
                _selected = target;
                RenderStrategies();
            }

            SyncPreviewSpinner(snapshot.Preview);
            SyncVideoSpinner(snapshot.Video);

            AppLog.Write("tun-bypass", "Сеть: " + snapshot.Describe);
        }

        if (_forwarder is not null)
        {
            _forwarder.Text = ForwarderHost.IsRunning
                ? $"Форвардер 127.0.0.1:{ForwarderHost.Port} · стр. {ForwarderHost.Mode}" +
                  $" · превью {ForwarderHost.PreviewMode} · видео {ForwarderHost.VideoMode} · " +
                  $"соединений {ForwarderHost.AcceptedConnections}, разрезано {ForwarderHost.FragmentedConnections}" +
                  (ForwarderHost.UdpAssociations > 0
                      ? $", QUIC-сессий {ForwarderHost.UdpAssociations}, " +
                        $"ответов {ForwarderHost.QuicDownlinkPackets}"
                      : string.Empty)
                : "Форвардер не запущен";
        }

        UpdateButtons();
    }

    /// <summary>Блок «Данные обхода»: маленький заголовок и значение под ним.</summary>
    private TextView AddStatsGroup(LinearLayout card, string title)
    {
        var header = Ui.Text(this, title, 10.5f, P.Muted, bold: true);
        var layout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        layout.TopMargin = Ui.Dp(this, 12);
        card.AddView(header, layout);
        var value = Ui.Text(this, "—", 13f, P.TextSoft());
        value.SetPadding(0, Ui.Dp(this, 3), 0, 0);
        card.AddView(value);
        return value;
    }

    /// <summary>Все данные, участвующие в выборе обхода, — отдельными понятными блоками.</summary>
    private void RefreshStats(NetworkSnapshot snapshot)
    {
        if (_statsNetwork is null)
        {
            return;
        }

        _statsNetwork.Text = $"{snapshot.Label}\nСети устройства: {HumanizeNetworks(snapshot.Details)}";

        if (_statsApplied is not null)
        {
            _statsApplied.Text =
                $"Страница YouTube: {Value(snapshot.Page)} · {Humanize(snapshot.PageSource)}\n" +
                $"Превью: {(string.IsNullOrWhiteSpace(snapshot.Preview) ? "как для страниц" : snapshot.Preview)} · " +
                $"{Humanize(snapshot.PreviewSource)}\n" +
                $"Видео: {(string.IsNullOrWhiteSpace(snapshot.Video) ? "как для страниц" : snapshot.Video)} · " +
                $"{Humanize(snapshot.VideoSource)}\n" +
                $"QUIC: {(snapshot.BlockQuic ? "заблокирован (видео по TCP)" : "через релей с фейком")} · " +
                $"{Humanize(snapshot.BlockQuicSource)}\n" +
                $"Режутся: {(SettingsStore.Current.TunBypassAllHosts ? "все сайты" : "YouTube / Telegram / Discord")}";
        }

        if (_statsSaved is not null)
        {
            var preset = ProviderPresetStore.Find(snapshot.Key);
            var video = string.Equals(preset?.VideoTransport, "tcp", StringComparison.Ordinal)
                ? "поток по TCP"
                : string.Equals(preset?.VideoTransport, "quic", StringComparison.Ordinal)
                    ? "поток по QUIC через релей"
                    : "поток не подтверждён";
            if (preset?.VideoSeenUtc is { } videoSeen && videoSeen != default)
            {
                video += $", замечен {videoSeen.ToLocalTime():dd.MM HH:mm}";
            }

            _statsSaved.Text = preset is null
                ? "Записи для этой сети нет"
                : $"страница {Value(preset.Page)} · превью " +
                  $"{(string.IsNullOrWhiteSpace(preset.Preview) ? "как для страниц" : preset.Preview)} · " +
                  $"видео {(string.IsNullOrWhiteSpace(preset.Video) ? "как для страниц" : preset.Video)} · " +
                  (string.Equals(preset.Source, "manual", StringComparison.Ordinal)
                      ? "выбрано вручную"
                      : "подтверждено подбором") +
                  $" · подтверждений {preset.Successes}\n" +
                  video +
                  (preset.LastSuccessUtc == default
                      ? string.Empty
                      : $" · последний успех {preset.LastSuccessUtc.ToLocalTime():dd.MM HH:mm}");
        }

        if (_statsForwarder is not null)
        {
            var videoKb = ForwarderHost.VideoBytes / 1024;
            var quicDownlink = ForwarderHost.QuicDownlinkBytes;
            var videoLine = videoKb > 0
                ? $"по TCP через обход — {videoKb} КБ за {ForwarderHost.VideoConnections} соединений"
                : quicDownlink > 0
                    ? $"по QUIC через релей (TCP-потока нет) — {FormatBytes(quicDownlink)} ответов, " +
                      $"{ForwarderHost.UdpAssociations} сессий"
                    : ForwarderHost.UdpAssociations > 0
                        ? $"QUIC-сессии есть ({ForwarderHost.UdpAssociations}), ответов нет — возможно, режут"
                        : "пока не наблюдалось";
            var fakeReplies = ForwarderHost.FakeQuicReplies;
            var quicLine = ForwarderHost.UdpAssociations > 0
                ? $"QUIC: {ForwarderHost.UdpAssociations} сессий, {ForwarderHost.FakeQuicPackets} фейков · " +
                  $"вверх {FormatBytes(ForwarderHost.QuicUplinkBytes)}, " +
                  $"вниз {FormatBytes(quicDownlink)}" +
                  (ForwarderHost.QuicDownlinkPackets == 0 ? " (ответов нет)" : string.Empty) +
                  (fakeReplies > 0 ? $" · ответов на фейк {fakeReplies} (отброшено)" : string.Empty)
                : "QUIC: сессий нет";
            _statsForwarder.Text = ForwarderHost.IsRunning
                ? $"Порт {ForwarderHost.Port} · стр. {ForwarderHost.Mode} · превью {ForwarderHost.PreviewMode} · " +
                  $"видео {ForwarderHost.VideoMode} · " +
                  $"{ForwarderHost.AcceptedConnections} соединений, разрезано {ForwarderHost.FragmentedConnections}\n" +
                  quicLine + "\n" +
                  $"Видео: {videoLine}"
                : "Не запущен";
        }

        if (_statsAutotune is not null)
        {
            // В памяти — итог этого запуска; после перезапуска показываем сохранённый,
            // иначе экран врал «Ещё не запускался» после фонового автоподбора.
            var android = AndroidSettingsStore.Current;
            var pageLine = _lastPageResult ??
                (string.IsNullOrWhiteSpace(android.LastAutotuneSummary)
                    ? "Ещё не запускался"
                    : $"{android.LastAutotuneSummary} · {android.LastAutotuneUtc.ToLocalTime():dd.MM HH:mm}");
            var quicLine = _lastQuicResult ??
                (string.IsNullOrWhiteSpace(android.LastQuicProbe)
                    ? "ещё не проверялась"
                    : $"{android.LastQuicProbe} · {android.LastQuicProbeUtc.ToLocalTime():dd.MM HH:mm}");
            _statsAutotune.Text =
                pageLine +
                (_lastPreviewResult is null ? string.Empty : "\nПревью: " + _lastPreviewResult) +
                (_lastVideoResult is null ? string.Empty : "\nВидео: " + _lastVideoResult) +
                "\nQUIC-проба: " + quicLine;
        }
    }

    private static string Value(string value) => string.IsNullOrWhiteSpace(value) ? "не задано" : value;

    /// <summary>Байты в понятном виде: ответы QUIC удобнее читать в КБ/МБ, а не пакетами.</summary>
    private static string FormatBytes(long bytes) => bytes switch
    {
        <= 0 => "0 Б",
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} КБ",
        _ => $"{bytes / (1024.0 * 1024.0):0.##} МБ",
    };

    /// <summary>Названия источников — простыми словами, без технических ключей.</summary>
    private static string Humanize(string source) => source switch
    {
        "локальный пресет сети" => "сохранено для этой сети",
        "база операторов (зашитая)" => "из базы операторов (вшита в сборку)",
        "база операторов (на устройстве)" => "из базы операторов (собрана на телефоне)",
        "пресет типа сети" => "сохранено для всех сетей этого типа",
        "общая стратегия" => "последняя использованная",
        "общая настройка" => "общая настройка",
        "по умолчанию (Oob)" => "по умолчанию",
        _ => source,
    };

    private static string HumanizeNetworks(string details) => details
        .Replace("CELLULAR", "мобильная", StringComparison.Ordinal)
        .Replace("WIFI", "Wi-Fi", StringComparison.Ordinal)
        .Replace("ETHERNET", "Ethernet", StringComparison.Ordinal)
        .Replace(" VALIDATED", " — интернет есть", StringComparison.Ordinal)
        .Replace("(не проверена)", "— интернет не проверен", StringComparison.Ordinal)
        .Replace("VPN (пропущен)", "VPN не считается", StringComparison.Ordinal);

    private void UpdateButtons()
    {
        var bypass = TunnelService.IsBypassMode;
        if (_start is not null)
        {
            _start.Enabled = !bypass;
            _start.Alpha = bypass ? 0.5f : 1f;
        }

        if (_stop is not null)
        {
            _stop.Enabled = TunnelService.State == TunnelState.Running;
            _stop.Alpha = _stop.Enabled ? 1f : 0.5f;
        }
    }
}
