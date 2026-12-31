using Android.Net;

namespace VieNLink.Mobile;

/// <summary>
/// Совместимость перечисления сетей: <c>GetAllNetworks()</c> помечен устаревшим в Android 12
/// (API 31), но синхронной замены «все сети» в ConnectivityManager нет — нужен снимок
/// здесь и сейчас. Прячется в одном месте, чтобы остальной код не повторял подавление.
/// </summary>
internal static class NetworkCompat
{
    public static Network[] AllNetworks(ConnectivityManager manager)
    {
#pragma warning disable CA1422
        return manager.GetAllNetworks();
#pragma warning restore CA1422
    }
}
