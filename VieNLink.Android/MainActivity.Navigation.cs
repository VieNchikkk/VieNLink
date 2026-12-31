using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace VieNLink.Mobile;

public sealed partial class MainActivity : BaseActivity
{
    // ---------------------------------------------------------------- навигация

    private LinearLayout BuildNavigation()
    {
        var nav = Ui.Row(this);
        // Нижний отступ — по реальному инсету панели навигации (кнопочной или жестовой).
        Ui.ApplyInsets(nav, 6, 6, 6, 6, insetTop: false);
        nav.SetBackgroundColor(P.Panel);

        var icons = new[]
        {
            Resource.Drawable.ic_tab_connection,
            Resource.Drawable.ic_tab_bypass,
            Resource.Drawable.ic_tab_tools,
            Resource.Drawable.ic_settings,
        };

        for (var index = 0; index < TabTitles.Length; index++)
        {
            var item = Ui.Column(this);
            item.SetGravity(GravityFlags.Center);
            item.SetPadding(Ui.Dp(this, 2), Ui.Dp(this, Ui.IsShortLayout ? 4 : 7),
                Ui.Dp(this, 2), Ui.Dp(this, 6));
            item.Clickable = true;
            item.Focusable = true;

            var position = index;
            item.Click += (_, _) => SelectTab(position);
            if (Ui.IsTelevision)
            {
                // Пульт: видно, на какой вкладке фокус.
                item.FocusChange += (_, e) =>
                {
                    item.Foreground = e.HasFocus
                        ? Ui.Rounded(Color.Transparent, 12, this, P.Accent, 2.2f)
                        : null;
                    item.ScaleX = e.HasFocus ? 1.08f : 1f;
                    item.ScaleY = e.HasFocus ? 1.08f : 1f;
                };
            }

            var image = new ImageView(this);
            var drawable = GetDrawable(icons[index])?.Mutate();
            if (drawable is not null)
            {
                image.SetImageDrawable(drawable);
            }

            var iconSize = Ui.Dp(this, Ui.IsCompactLayout ? 20 : 22);
            item.AddView(image, new LinearLayout.LayoutParams(iconSize, iconSize));
            var label = Ui.Text(this, TabTitles[index], Ui.IsCompactLayout ? 10f : 10.5f, P.Muted, bold: true);
            label.Gravity = GravityFlags.Center;
            label.SetSingleLine(true);
            label.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            label.SetPadding(0, Ui.Dp(this, 3), 0, 0);
            item.AddView(label, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

            nav.AddView(item, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            _navIcons.Add(image);
            _navLabels.Add(label);
        }

        return nav;
    }

    private void SelectTab(int index)
    {
        // Четвёртая вкладка — «Настройки»: отдельный экран, как и раньше,
        // но теперь на месте журнала. Журнал переехал в «Инструменты».
        if (index >= TabTitles.Length - 1)
        {
            // Настройки — отдельный экран. Возврат должен показывать прежнюю вкладку,
            // а не открывать их снова; если пришли сразу на «Настройки» (intent tab=3),
            // откатываемся на «Подключение».
            if (_tab >= TabTitles.Length - 1)
            {
                _tab = 0;
            }

            if (_openingSettings)
            {
                return;
            }

            _openingSettings = true;
            Open(typeof(SettingsActivity));
            return;
        }

        _tab = Math.Clamp(index, 0, TabTitles.Length - 1);
        if (_pageHost is null)
        {
            return;
        }

        var header = BuildHeader();
        View page = DeviceProfile.IsTelevision
            ? _tab switch
            {
                0 => BuildConnectionPage(),
                _ => BuildToolsPage(),
            }
            : _tab switch
            {
                0 => BuildConnectionPage(),
                1 => BuildBypassPage(),
                _ => BuildToolsPage(),
            };

        if (_headerHost is not null)
        {
            // Планшет/ТВ: шапка слева, страница справа.
            _headerHost.RemoveAllViews();
            _headerHost.AddView(header, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            _pageHost.RemoveAllViews();
            _pageHost.AddView(page, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            _pageHost.RemoveAllViews();
            _pageHost.AddView(header, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            Ui.Add(_pageHost, page, 12);
        }

        UpdateNavigation();
        RefreshHeader();
    }

    private void UpdateNavigation()
    {
        for (var index = 0; index < _navIcons.Count; index++)
        {
            var selected = index == _tab;
            var color = selected ? P.Accent : P.Muted;
            _navIcons[index].SetColorFilter(color);
            _navLabels[index].SetTextColor(color);
            var parent = _navIcons[index].Parent as View;
            if (parent is not null)
            {
                parent.Background = selected
                    ? Ui.Rounded(P.AccentSurface, 12, this, P.AccentBorder, 0.6f)
                    : null;
            }
        }
    }
}
