using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace VieNLink.Mobile;

public sealed partial class MainActivity : BaseActivity
{
    // ------------------------------------------------------------------- шапка

    private View BuildHeader()
    {
        // Шапку пересобрали: кэш прошлых текстов/цветов не должен скрыть обновления.
        _probeBadgeText = null;
        _probeBadgeTone = null;
        _connectionStatusTone = null;
        // Значки сервисов пересоздаются пустыми: без сброса подписи обновление
        // посчитало бы их уже нарисованными и оставило строку пустой.
        _serverServicesSignature = string.Empty;

        var card = Ui.HeaderCard(P, this);
        // Логотип и название чуть выше: меньше верхнего отступа карточки.
        card.SetPadding(Ui.Dp(this, 16), Ui.Dp(this, 8), Ui.Dp(this, 16), Ui.Dp(this, 14));

        var top = Ui.Row(this);
        var logo = new ImageView(this);
        logo.SetScaleType(ImageView.ScaleType.CenterCrop);
        logo.SetImageResource(Resource.Mipmap.ic_launcher);
        logo.Background = Ui.Rounded(P.Inner, 12, this, P.Border);
        logo.ClipToOutline = true;
        var logoSide = Ui.Dp(this, Ui.IsCompactLayout ? 40 : 46);
        top.AddView(logo, new LinearLayout.LayoutParams(logoSide, logoSide));

        // Название, метка «БЕТА» и номер версии. Название ужимается первым
        // (одна строка с многоточием), метка и версия не сжимаются никогда:
        // раньше при крупном системном шрифте версия переносилась по буквам.
        var titles = Ui.Row(this);
        titles.SetPadding(Ui.Dp(this, 12), 0, 0, 0);
        var nameText = Ui.Text(this, "VieNLink", 21f, P.TextStrong, bold: true);
        nameText.SetSingleLine(true);
        nameText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        titles.AddView(nameText, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        var betaBadge = Ui.Badge(this, P, "БЕТА", P.Warning);
        var betaLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        betaLayout.LeftMargin = Ui.Dp(this, 8);
        titles.AddView(betaBadge, betaLayout);
        top.AddView(titles, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var versionText = Ui.Text(this, "v" + UpdateCenter.CurrentVersion(this), 12f, P.Muted, bold: true);
        versionText.SetSingleLine(true);
        versionText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        versionText.SetPadding(Ui.Dp(this, 8), 0, 0, 0);
        top.AddView(versionText, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(top);

        var statusRow = Ui.Row(this);
        statusRow.SetPadding(0, 0, 0, Ui.Dp(this, 8));
        // Постоянная высота строки статуса: кнопки появляются, но текст ниже не съезжает.
        statusRow.SetMinimumHeight(Ui.Dp(this, 44));
        _stateDot = Ui.Text(this, "●", 15f, P.Muted);
        statusRow.AddView(_stateDot);
        _statusText = Ui.Text(this, "VPN отключён", 13f, P.TextStrong, bold: true);
        _statusText.SetPadding(Ui.Dp(this, 7), 0, 0, 0);
        // Подпись статуса занимает всё свободное место и обрезается многоточием:
        // кнопки справа всегда прижаты к краю и никогда не выдавливаются за карточку
        // (раньше при крупном шрифте значок «выключить» обрезался).
        _statusText.SetSingleLine(true);
        _statusText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        statusRow.AddView(_statusText, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        // «Сменить сервер» — компактная кнопка: мелкая надпись «сменить» и стрелка «далее».
        _nextNodeButton = Ui.Column(this);
        _nextNodeButton.SetPadding(Ui.Dp(this, 4), Ui.Dp(this, 2), Ui.Dp(this, 4), Ui.Dp(this, 2));
        _nextNodeButton.SetGravity(GravityFlags.Center);
        _nextNodeButton.Background = Ui.Pressable(this,
            Ui.Blend(P.Card, P.Telegram, 0.20f), Ui.Blend(P.Card, P.Telegram, 0.30f), 12,
            Color.Argb(150, P.Telegram.R, P.Telegram.G, P.Telegram.B));
        _nextNodeButton.Clickable = true;
        _nextNodeButton.Focusable = true;
        _nextNodeButton.Click += (_, _) => _ = SwitchToNextNodeAsync();
        _nextNodeButton.ContentDescription = "Сменить сервер";
        _nextNodeButton.Visibility = ViewStates.Visible;
        _nextNodeButton.Enabled = false;
        _nextNodeButton.Alpha = 0.4f;

        var changeLabel = Ui.Text(this, "сменить", 8f, P.Telegram, bold: true);
        changeLabel.Gravity = GravityFlags.CenterHorizontal;
        changeLabel.SetSingleLine(true);
        _nextNodeButton.AddView(changeLabel, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        var nextIconView = new ImageView(this);
        var nextIcon = Ui.Icon(this, Resource.Drawable.ic_next);
        if (nextIcon is not null)
        {
            nextIcon.SetTint(P.Telegram);
            nextIconView.SetImageDrawable(nextIcon);
        }
        var nextIconLayout = new LinearLayout.LayoutParams(Ui.Dp(this, 18), Ui.Dp(this, 18));
        nextIconLayout.Gravity = GravityFlags.CenterHorizontal;
        _nextNodeButton.AddView(nextIconView, nextIconLayout);

        var headerButtonWidth = Ui.Dp(this, Ui.IsCompactLayout ? 46 : 52);
        var headerButtonHeight = Ui.Dp(this, 40);
        var nextNodeLayout = new LinearLayout.LayoutParams(headerButtonWidth, headerButtonHeight);
        nextNodeLayout.LeftMargin = Ui.Dp(this, 8);
        nextNodeLayout.RightMargin = Ui.Dp(this, 6);
        statusRow.AddView(_nextNodeButton, nextNodeLayout);

        // «Отключить/Отмена» — только значок питания, без подписи.
        _disconnect = new ImageView(this);
        var powerIcon = Ui.Icon(this, Resource.Drawable.ic_power);
        if (powerIcon is not null)
        {
            powerIcon.SetTint(P.Danger);
            _disconnect.SetImageDrawable(powerIcon);
        }
        _disconnect.SetPadding(Ui.Dp(this, 10), Ui.Dp(this, 10), Ui.Dp(this, 10), Ui.Dp(this, 10));
        _disconnect.Background = Ui.Pressable(this,
            Ui.Blend(P.Card, P.Danger, 0.18f), Ui.Blend(P.Card, P.Danger, 0.30f), 12,
            Color.Argb(150, P.Danger.R, P.Danger.G, P.Danger.B));
        _disconnect.Clickable = true;
        _disconnect.Focusable = true;
        _disconnect.Click += (_, _) => StopEverything();
        _disconnect.ContentDescription = "Отключить";
        _disconnect.Visibility = ViewStates.Visible;
        _disconnect.Enabled = false;
        _disconnect.Alpha = 0.4f;
        statusRow.AddView(_disconnect, new LinearLayout.LayoutParams(headerButtonWidth, headerButtonHeight));
        // Строка статуса добавляется внутрь блока информации о сервере (ниже).

        // Информация о сервере — отдельный блок с рамкой и стабильными строками,
        // чтобы при подключении ничего не прыгало и не переносилось криво.
        var nodeCard = Ui.Column(this);
        nodeCard.SetPadding(Ui.Dp(this, 12), Ui.Dp(this, 2), Ui.Dp(this, 12), Ui.Dp(this, 9));
        nodeCard.Background = Ui.Rounded(P.Inner, 12, this, P.Border);
        var nodeCardLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        nodeCardLayout.TopMargin = Ui.Dp(this, 6);

        // Строка статуса и кнопки «сменить/выключить» — сверху внутри блока.
        nodeCard.AddView(statusRow);

        var nodeNameRow = Ui.Row(this);
        _nodeText = Ui.Text(this, "Сервер не подключён", 14f, P.TextStrong, bold: true);
        _nodeText.SetSingleLine(true);
        _nodeText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        // Ширина имени — доля экрана с пределом: на узком экране имя не выдавливает
        // задержку за край карточки.
        _nodeText.SetMaxWidth(Ui.Share(this, 0.55, 200));
        nodeNameRow.AddView(_nodeText, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        // Пинг — сразу за названием, а не у правого края.
        _delayText = Ui.Text(this, string.Empty, 12.5f, P.Positive, bold: true);
        _delayText.SetSingleLine(true);
        _delayText.SetPadding(Ui.Dp(this, 8), 0, 0, 0);
        nodeNameRow.AddView(_delayText);
        nodeCard.AddView(nodeNameRow);

        _nodeSubText = Ui.Text(this, "Нажмите кнопку сервиса", 11.5f, P.MutedStrong);
        _nodeSubText.SetSingleLine(true);
        _nodeSubText.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
        _nodeSubText.SetPadding(0, Ui.Dp(this, 3), 0, 0);
        nodeCard.AddView(_nodeSubText);

        // «Выход» и «Трафик» — в одной строке: две отдельные строки съедали
        // высоту шапки, и на низких экранах кнопки не помещались целиком.
        var infoRow = Ui.Row(this);
        infoRow.SetPadding(0, Ui.Dp(this, 3), 0, 0);
        _exitText = Ui.Text(this, "Выход: —", 11.5f, P.Accent);
        _exitText.SetSingleLine(true);
        _exitText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        infoRow.AddView(_exitText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _trafficText = Ui.Text(this, "Трафик: —", 11.5f, P.Positive);
        _trafficText.SetSingleLine(true);
        _trafficText.Gravity = GravityFlags.Right;
        _trafficText.SetPadding(Ui.Dp(this, 8), 0, 0, 0);
        infoRow.AddView(_trafficText, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        nodeCard.AddView(infoRow);

        card.AddView(nodeCard, nodeCardLayout);

        // Что открывает именно выбранный (подключённый) сервер — как значки в отсеве.
        // Сюда попадают только сервисы этого сервера, в отличие от счётчиков ниже,
        // которые показывают, сколько серверов вообще готовы к каждому сервису.
        // Подпись и значки — в одной строке (раньше это были две строки).
        _serverServicesRow = Ui.Row(this);
        _serverServicesRow.SetPadding(0, Ui.Dp(this, 8), 0, 0);
        var servicesLabel = Ui.Text(this, "СЕРВЕР ОТКРЫВАЕТ", 10.5f, P.Positive, bold: true);
        servicesLabel.LetterSpacing = 0.06f;
        servicesLabel.SetPadding(Ui.Dp(this, 8), Ui.Dp(this, 3), Ui.Dp(this, 8), Ui.Dp(this, 3));
        servicesLabel.Background = Ui.Rounded(Color.Argb(36, P.Positive.R, P.Positive.G, P.Positive.B), 8, this,
            Color.Argb(110, P.Positive.R, P.Positive.G, P.Positive.B));
        _serverServicesRow.AddView(servicesLabel, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        _serverServicesBadges = Ui.Row(this);
        _serverServicesBadges.SetPadding(Ui.Dp(this, 6), 0, 0, 0);
        // Горизонтальная прокрутка: четыре значка сервисов на узком экране
        // не помещаются и раньше обрезались справа.
        var servicesScroll = new HorizontalScrollView(this)
        {
            HorizontalScrollBarEnabled = false,
        };
        servicesScroll.AddView(_serverServicesBadges, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        _serverServicesRow.AddView(servicesScroll, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        _serverServicesRow.Visibility = ViewStates.Visible;
        nodeCard.AddView(_serverServicesRow);

        // Заголовок «Быстрое подключение» с дельтой изменения числа рабочих —
        // отдельная строка; кнопка проверки рабочих идёт ниже во всю ширину, чтобы
        // ничего не перекрывать на узком экране (31.12.2026).
        var servicesHeaderRow = Ui.Row(this);
        servicesHeaderRow.SetPadding(Ui.Dp(this, 10), Ui.Dp(this, 3), Ui.Dp(this, 10), Ui.Dp(this, 3));
        servicesHeaderRow.Background = Ui.Rounded(Color.Argb(36, P.Accent.R, P.Accent.G, P.Accent.B), 10, this,
            Color.Argb(110, P.Accent.R, P.Accent.G, P.Accent.B));
        var servicesHeaderLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        servicesHeaderLayout.TopMargin = Ui.Dp(this, 8);

        var servicesTitle = Ui.Text(this, "БЫСТРОЕ ПОДКЛЮЧЕНИЕ", 9f, P.Accent, bold: true);
        servicesTitle.LetterSpacing = 0f;
        servicesTitle.SetSingleLine(true);
        servicesTitle.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        servicesHeaderRow.AddView(servicesTitle, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        // Дельта изменения числа рабочих — справа в строке заголовка; слот
        // зарезервирован, чтобы заголовок не прыгал.
        _workingDelta = Ui.Text(this, string.Empty, 11f, P.Muted, bold: true);
        _workingDelta.SetPadding(Ui.Dp(this, 6), 0, 0, 0);
        _workingDelta.SetMinWidth(Ui.Dp(this, Ui.IsCompactLayout ? 16 : 22));
        _workingDelta.Gravity = GravityFlags.End;
        _workingDelta.Visibility = ViewStates.Invisible;
        servicesHeaderRow.AddView(_workingDelta, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(servicesHeaderRow, servicesHeaderLayout);

        // Кнопка «Проверить рабочие серверы»: щит, число, подпись и явное действие
        // со значком обновления. Заполненная зелёная кнопка во всю ширину с рамкой,
        // тенью и анимацией нажатия — видно, что это кнопка (31.12.2026). По нажатию
        // запускается ручная перепроверка рабочих серверов.
        var onChip = P.AccentContrast;
        var chipTone = P.Positive;
        var workingChip = Ui.Row(this);
        workingChip.SetGravity(GravityFlags.CenterVertical);
        workingChip.SetPadding(Ui.Dp(this, 10), Ui.Dp(this, 4), Ui.Dp(this, 10), Ui.Dp(this, 4));
        workingChip.SetMinimumHeight(Ui.Dp(this, 40));
        workingChip.Background = Ui.PressableGradient(
            this,
            chipTone,
            Ui.Blend(chipTone, Color.Black, 0.28f),
            Ui.Blend(chipTone, Color.White, 0.16f),
            Ui.Blend(chipTone, Color.Black, 0.12f),
            12,
            Ui.Blend(chipTone, Color.White, 0.34f),
            1.2f);
        workingChip.Elevation = Ui.Dp(this, 2);
        workingChip.Clickable = true;
        workingChip.Focusable = true;
        workingChip.ContentDescription = "Проверить рабочие серверы";
        workingChip.Click += (_, _) =>
        {
            // Оборот значка обновления при нажатии. Обработчик Touch не ставим:
            // на некоторых прошивках (RMX5120/ColorOS) он гасил Click, и кнопка
            // «Проверить» вообще не реагировала. Нажатие показывает PressableGradient.
            _workingRefreshIcon?.Animate()?.RotationBy(360f)?.SetDuration(550)?.Start();
            _ = RecheckWorkingServersAsync();
        };
        if (Ui.IsTelevision)
        {
            workingChip.FocusChange += (_, e) =>
            {
                workingChip.ScaleX = e.HasFocus ? 1.06f : 1f;
                workingChip.ScaleY = e.HasFocus ? 1.06f : 1f;
            };
        }

        var shield = new ImageView(this);
        var shieldDrawable = Ui.Icon(this, Resource.Drawable.ic_nodes);
        if (shieldDrawable is not null)
        {
            shieldDrawable.SetTint(onChip);
            shield.SetImageDrawable(shieldDrawable);
        }

        workingChip.AddView(shield,
            new LinearLayout.LayoutParams(Ui.Dp(this, 15), Ui.Dp(this, 15)));
        _workingCount = Ui.Text(this, "—", 12f, onChip, bold: true);
        _workingCount.SetPadding(Ui.Dp(this, 4), 0, 0, 0);
        workingChip.AddView(_workingCount, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        // Подпись «рабочих серверов»: кнопка на всю ширину, места хватает и на
        // узком экране.
        var workingLabel = Ui.Text(this, "рабочих серверов", 10.5f, onChip, bold: true);
        workingLabel.SetSingleLine(true);
        workingLabel.SetPadding(Ui.Dp(this, 4), 0, 0, 0);
        workingChip.AddView(workingLabel, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        // Распорка: действие и значок — у правого края кнопки.
        workingChip.AddView(new Space(this), new LinearLayout.LayoutParams(0, 1, 1f));

        // Явная надпись действия и значок обновления — чтобы было понятно,
        // что это кнопка «Проверить», а не просто счётчик. Во время проверки
        // кнопка становится оранжевой, надпись — «Остановить», значок крутится.
        var workingAction = Ui.Text(this, "Проверить", 10.5f, onChip, bold: true);
        workingAction.SetSingleLine(true);
        workingChip.AddView(workingAction, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        _workingCheckButton = workingChip;
        _workingCheckLabel = workingAction;

        _workingRefreshIcon = new ImageView(this);
        var refreshDrawable = Ui.Icon(this, Resource.Drawable.ic_refresh);
        if (refreshDrawable is not null)
        {
            refreshDrawable.SetTint(onChip);
            _workingRefreshIcon.SetImageDrawable(refreshDrawable);
        }

        var refreshLayout = new LinearLayout.LayoutParams(Ui.Dp(this, 14), Ui.Dp(this, 14));
        refreshLayout.LeftMargin = Ui.Dp(this, 5);
        workingChip.AddView(_workingRefreshIcon, refreshLayout);
        var workingChipLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        workingChipLayout.TopMargin = Ui.Dp(this, 6);
        card.AddView(workingChip, workingChipLayout);
        ApplyWorkingCheckState(_workingCheckRunning);
        var tv = DeviceProfile.IsTelevision;
        var serviceRow1 = Ui.Row(this);
        serviceRow1.SetPadding(0, Ui.Dp(this, 6), 0, 0);
        AddWeighted(serviceRow1, ServiceHeaderButton("YouTube", Resource.Drawable.ic_service_youtube_brand,
            NodeStore.QuickService.YouTube, P.YouTube, P.YouTubeSurface, out _youtubeCount, tintIcon: false),
            tv ? 0 : 8);
        if (!tv)
        {
            AddWeighted(serviceRow1, ServiceHeaderButton("Discord", Resource.Drawable.ic_service_discord,
                NodeStore.QuickService.Discord, P.Discord, P.DiscordSurface, out _discordCount), 0);
        }
        card.AddView(serviceRow1);

        var serviceRow2 = Ui.Row(this);
        var serviceRow2Layout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        serviceRow2Layout.TopMargin = Ui.Dp(this, 6);
        AddWeighted(serviceRow2, ServiceHeaderButton(
            tv ? "Zona" : DeviceProfile.IsTablet ? "Универсальный" : "Универс.",
            tv ? Resource.Drawable.ic_service_zona : Resource.Drawable.ic_service_universal,
            NodeStore.QuickService.Universal, P.Universal, P.UniversalSurface, out _universalCount),
            tv ? 0 : 8);
        if (!tv)
        {
            AddWeighted(serviceRow2, ServiceHeaderButton("Telegram", Resource.Drawable.ic_service_telegram,
                NodeStore.QuickService.Telegram, P.Telegram, P.TelegramSurface, out _telegramCount), 0);
        }
        card.AddView(serviceRow2, serviceRow2Layout);

        // Служебные кнопки — одной строкой: MTProto-прокси и «Добавить».
        // Раньше это были две отдельные строки на всю ширину, и шапка не
        // помещалась на низких экранах (640dp и меньше).
        var utilityRow = Ui.Row(this);
        var utilityLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        utilityLayout.TopMargin = Ui.Dp(this, 8);
        if (!tv)
        {
            var mtproto = Ui.Pill(this, P, DeviceProfile.IsTablet ? "MTProto-прокси" : "MTProto",
                UiButtonKind.Secondary, () => Open(typeof(TelegramActivity)),
                Resource.Drawable.ic_mtproto, tone: P.Telegram);
            CompactHeaderUtilityButton(mtproto);
            StyleHeaderAction(mtproto, P.Telegram, filled: false);
            utilityRow.AddView(mtproto, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1f));
            utilityRow.AddView(new Space(this), new LinearLayout.LayoutParams(Ui.Dp(this, 8), 1));
        }

        // Кнопка принимает и одну ссылку, и файл со списком рабочих серверов.
        _addServerButton = Ui.Pill(this, P, "Добавить серверы",
            UiButtonKind.Accent, ShowAddServerDialog, Resource.Drawable.ic_add);
        CompactHeaderUtilityButton(_addServerButton);
        StyleHeaderAction(_addServerButton, P.Positive, filled: false);
        utilityRow.AddView(_addServerButton, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(utilityRow, utilityLayout);

        var actions = Ui.Row(this);
        actions.SetPadding(0, Ui.Dp(this, 10), 0, 0);
        // Главное действие — на всю ширину, ниже два оформленных действия рядом.
        _findButton = Ui.Pill(this, P, _finding ? "Проверяю серверы…" : "Проверить серверы",
            UiButtonKind.Primary, () => _ = FindNodesAsync(), Resource.Drawable.ic_nodes);
        CompactWideHeaderButton(_findButton);
        actions.AddView(_findButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(actions);

        // «Авто-проверка» — та же кнопка, которую приложение нажимает само:
        // фоновая проверка серверов и отсева. Раньше стояла отдельной строкой;
        // теперь делит ряд с «Поделиться», а «Сменить сервер» — на всю ширину ниже.
        _actionsRow2 = Ui.Row(this);
        _actionsRow2.SetPadding(0, Ui.Dp(this, 6), 0, 0);
        _autoButton = Ui.Pill(this, P, Ui.IsCompactLayout ? "Авто: вкл" : "Авто-проверка: вкл",
            UiButtonKind.Secondary, ToggleAutoCheck, Resource.Drawable.ic_refresh);
        // Отправляет файл со всем списком рабочих серверов (в мессенджеры и др.).
        _shareButton = Ui.Pill(this, P, "Поделиться списком",
            UiButtonKind.Secondary, ShareWorkingServers, Resource.Drawable.ic_export);
        CompactWrapHeaderButton(_autoButton);
        CompactWrapHeaderButton(_shareButton);
        _autoButton.TextSize = Ui.Sp(12f);
        // Оформление: главное действие — зелёный градиент, «Поделиться» — фиолетовая,
        // авто-проверка — бирюзовая; значки в тон текста.
        StyleHeaderAction(_findButton, P.Accent, filled: true);
        StyleHeaderAction(_autoButton, P.Universal, filled: false);
        StyleHeaderAction(_shareButton, P.Discord, filled: false);
        _actionsRow2.AddView(_autoButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _actionsRow2.AddView(new Space(this), new LinearLayout.LayoutParams(Ui.Dp(this, 8), 1));
        _actionsRow2.AddView(_shareButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(_actionsRow2);

        // «Сменить сервер» теперь в строке состояния, рядом с «Отключить/Отмена».
        // «Добавить серверы» — в общем ряду служебных кнопок выше (вместе с MTProto).

        var probeStatusRow = Ui.Row(this);
        probeStatusRow.SetPadding(0, Ui.Dp(this, 8), 0, 0);
        _probeBadge = Ui.Badge(this, P, "○ АВТО-ПРОВЕРКА", P.MutedStrong);
        probeStatusRow.AddView(_probeBadge, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        _connectionStatus = Ui.Hint(this, "Загружаю серверы…", P);
        _connectionStatus.SetPadding(Ui.Dp(this, 8), 0, 0, 0);
        probeStatusRow.AddView(_connectionStatus, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(probeStatusRow);

        return card;
    }

    /// <summary>Кнопка с длинной подписью: две строки, перенос только по словам.</summary>
    private void CompactWrapHeaderButton(TextView button)
    {
        button.SetPadding(Ui.Dp(this, 8), Ui.Dp(this, 3), Ui.Dp(this, 8), Ui.Dp(this, 3));
        button.TextSize = Ui.Sp(11.5f);
        button.SetSingleLine(false);
        button.SetMaxLines(2);
        button.Gravity = Android.Views.GravityFlags.Center;
        button.SetMinHeight(Ui.Dp(this, 42));
        // Без переносов по слогам: «Подел/иться» выглядело как ошибка.
        button.BreakStrategy = Android.Text.BreakStrategy.Balanced;
        button.HyphenationFrequency = Android.Text.HyphenationFrequency.None;
    }

    /// <summary>Кнопка главного действия на всю ширину.</summary>
    private void CompactWideHeaderButton(TextView button)
    {
        button.TextSize = Ui.Sp(12.5f);
        button.SetSingleLine(true);
        button.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        button.SetMinHeight(Ui.Dp(this, 42));
    }

    /// <summary>Служебная кнопка шапки (MTProto, «Добавить»): одна строка, ниже основного действия.</summary>
    private void CompactHeaderUtilityButton(TextView button)
    {
        button.TextSize = Ui.Sp(12f);
        button.SetSingleLine(true);
        button.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        button.SetMinHeight(Ui.Dp(this, 38));
    }

    /// <summary>Градиент и цвет значка для кнопки шапки.</summary>
    private void StyleHeaderAction(TextView button, Color tone, bool filled)
    {
        var from = filled ? tone : Ui.Blend(P.Card, tone, 0.20f);
        var to = filled ? Ui.Blend(tone, Color.Black, 0.30f) : Ui.Blend(P.Card, tone, 0.04f);
        var pressedFrom = filled ? Ui.Blend(tone, Color.White, 0.14f) : Ui.Blend(P.Card, tone, 0.30f);
        var pressedTo = filled ? Ui.Blend(tone, Color.Black, 0.16f) : Ui.Blend(P.Card, tone, 0.18f);
        var border = filled
            ? Ui.Blend(tone, Color.White, 0.28f)
            : Color.Argb(150, tone.R, tone.G, tone.B);
        button.Background = Ui.PressableGradient(this, from, to, pressedFrom, pressedTo, 16, border);
        var textColor = filled ? P.AccentContrast : tone;
        button.SetTextColor(textColor);
        try
        {
            button.GetCompoundDrawables()?.FirstOrDefault()?.SetTint(textColor);
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Не удалось перекрасить значок кнопки", exception);
        }
    }

    /// <summary>
    /// Кнопка сервиса в шапке: нажатие подключает к сервису, а на самой кнопке —
    /// сколько серверов к нему готовы. Раньше это были отдельные кнопки на «Подключении»
    /// и некликабельные счётчики в шапке — теперь одно и то же.
    /// </summary>
    private LinearLayout ServiceHeaderButton(
        string label,
        int icon,
        NodeStore.QuickService service,
        Color tone,
        Color surface,
        out TextView? count,
        bool tintIcon = true)
    {
        var layout = Ui.Row(this);
        layout.SetPadding(Ui.Dp(this, Ui.IsCompactLayout ? 6 : 8), Ui.Dp(this, 6),
            Ui.Dp(this, Ui.IsCompactLayout ? 6 : 8), Ui.Dp(this, 6));
        layout.Background = Ui.Pressable(this, surface, Ui.Blend(surface, tone, 0.16f), 12,
            Color.Argb(120, tone.R, tone.G, tone.B));
        layout.Clickable = true;
        layout.Focusable = true;
        layout.Click += (_, _) => StartForService(service);
        layout.SetMinimumHeight(Ui.Dp(this, 40));

        var image = new ImageView(this);
        var drawable = Ui.Icon(this, icon);
        if (drawable is not null)
        {
            if (tintIcon)
            {
                drawable.SetTint(tone);
            }

            image.SetImageDrawable(drawable);
        }

        var iconSide = Ui.Dp(this, Ui.IsCompactLayout ? 16 : 18);
        layout.AddView(image, new LinearLayout.LayoutParams(iconSide, iconSide));

        var text = Ui.Text(this, label, Ui.IsCompactLayout ? 11.5f : 12.5f, tone, bold: true);
        text.SetSingleLine(true);
        text.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        text.SetPadding(Ui.Dp(this, 6), 0, Ui.Dp(this, 4), 0);
        layout.AddView(text, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        // Счётчик сервиса — прямо на кнопке.
        count = Ui.Text(this, "—", Ui.IsCompactLayout ? 11.5f : 12.5f, tone, bold: true);
        count.SetSingleLine(true);
        layout.AddView(count, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        return layout;
    }

    /// <summary>
    /// Некликабельный счётчик (например, общее число рабочих серверов): иконка + число.
    /// Кнопки сервисов со счётчиками — <see cref="ServiceHeaderButton"/>.
    /// </summary>
    private LinearLayout CounterChip(int icon, Color tone, out TextView? count, bool tintIcon = true)
    {
        var chip = Ui.Row(this);
        chip.SetPadding(Ui.Dp(this, 6), Ui.Dp(this, 4), Ui.Dp(this, 6), Ui.Dp(this, 4));
        chip.Background = Ui.Rounded(Color.Argb(36, tone.R, tone.G, tone.B), 10, this,
            Color.Argb(120, tone.R, tone.G, tone.B));

        var image = new ImageView(this);
        var drawable = Ui.Icon(this, icon);
        if (drawable is not null)
        {
            if (tintIcon)
            {
                drawable.SetTint(tone);
            }

            image.SetImageDrawable(drawable);
        }

        chip.AddView(image, new LinearLayout.LayoutParams(Ui.Dp(this, 15), Ui.Dp(this, 15)));

        count = Ui.Text(this, "—", 12f, tone, bold: true);
        count.SetPadding(Ui.Dp(this, 5), 0, 0, 0);
        chip.AddView(count, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        return chip;
    }
}
