namespace GroovePaper;

internal static class MediaPlatform
{
    public const string NetEaseId = "cloudmusic";
    internal static bool IsQqMusic(string application) => Has(application, "qqmusic");

    internal static string Id(string application) =>
        Has(application, "cloudmusic") ? NetEaseId : application;

    internal static string Name(string application)
    {
        if (IsQqMusic(application)) return "QQ 音乐";
        if (Has(application, "cloudmusic")) return "网易云音乐";
        if (Has(application, "spotify")) return "Spotify";
        if (Has(application, "applemusic")) return "Apple Music";
        if (Has(application, "itunes")) return "iTunes";
        if (Has(application, "kugou") || Has(application, "kgmusic")) return "酷狗音乐";
        if (Has(application, "kuwo") || Has(application, "kwmusic")) return "酷我音乐";
        if (Has(application, "msedge") || Has(application, "microsoftedge")) return "Microsoft Edge";
        if (Has(application, "chrome")) return "Google Chrome";
        if (Has(application, "firefox")) return "Firefox";
        if (Has(application, "foobarmusic") || Has(application, "foobar2000")) return "foobar2000";
        if (Has(application, "musicbee")) return "MusicBee";
        if (Has(application, "zunemusic") || Has(application, "windowsmediaplayer")) return "Windows 媒体播放器";
        if (Has(application, "bilibili")) return "哔哩哔哩";
        return application.Length == 0 ? "系统媒体" : application.Split('!')[0];
    }

    private static bool Has(string application, string fragment) =>
        application.Contains(fragment, StringComparison.OrdinalIgnoreCase);
}

internal sealed record MediaChoice(string Id, string Name);
