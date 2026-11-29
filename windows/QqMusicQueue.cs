using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace GroovePaper;

internal sealed record QqQueueRow(string Title, string Artist, int Seconds)
{
    public string Key => Title + "\u001f" + Artist;
}

internal sealed class QqMusicQueue
{
    private static readonly Regex QueueName = new(
        @"^\s*(?:播放队列|播放列表|当前播放列表|接下来播放|Playback Queue|Play Queue|Up Next)(?:\s*[（(]?\d+[）)]?)?\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DurationText = new(@"^(\d{1,3}):([0-5]\d)$", RegexOptions.Compiled);
    private Task<QqQueueRow[][]>? _read;
    private QqQueueRow[][] _last = [];
    private long _started;

    internal QqQueueRow[] Upcoming(Track track)
    {
        if (_read is { IsCompletedSuccessfully: true }) _last = _read.Result;
        if (_read is null || (_read.IsCompleted && Stopwatch.GetElapsedTime(_started).TotalMilliseconds >= 1500))
            StartRead();
        return Following(MatchList(_last, track.Title, track.Artist), track.Title, track.Artist);
    }

    internal async Task<QqQueueRow[]> ReadForPlaybackAsync(Track track)
    {
        if (_read is null || _read.IsCompleted) StartRead();
        try
        {
            var snapshot = await _read!.WaitAsync(TimeSpan.FromSeconds(3));
            _last = snapshot;
            return MatchList(snapshot, track.Title, track.Artist);
        }
        catch (TimeoutException)
        {
            return [];
        }
    }

    private void StartRead()
    {
        _started = Stopwatch.GetTimestamp();
        // Automation providers live in the player's process and may answer slowly.
        _read = Task.Run(ReadPlayer);
    }

    private static QqQueueRow[][] ReadPlayer()
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("QQMusic"))
        {
            using (process) ids.Add(process.Id);
        }
        if (ids.Count == 0) return [];

        var handles = new List<nint>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var processId);
            if (ids.Contains(processId)) handles.Add(window);
            return handles.Count < 16;
        }, 0);
        return handles.SelectMany(ReadWindow).ToArray();
    }

    internal static QqQueueRow[][] ReadWindow(nint window)
    {
        try
        {
            var root = AutomationElement.FromHandle(window);
            var containerTypes = new OrCondition(HasType(ControlType.List), HasType(ControlType.DataGrid),
                HasType(ControlType.Table), HasType(ControlType.Group), HasType(ControlType.Pane), HasType(ControlType.Custom));
            var lists = new List<QqQueueRow[]>();
            var containers = root.FindAll(TreeScope.Descendants, containerTypes);
            foreach (AutomationElement element in containers.Cast<AutomationElement>().Take(200))
            {
                if (!QueueName.IsMatch(element.Current.Name)) continue;
                var queue = element.FindAll(TreeScope.Descendants,
                    new OrCondition(HasType(ControlType.ListItem), HasType(ControlType.DataItem)));
                var rows = queue.Cast<AutomationElement>().Take(300).Select(row =>
                    ReadRow(row) ?? new QqQueueRow("", "", 0)).ToArray();
                if (rows.Length > 0) lists.Add(rows);
            }
            return lists.ToArray();
        }
        catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException
                                  or ArgumentException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static PropertyCondition HasType(ControlType type) =>
        new(AutomationElement.ControlTypeProperty, type);

    private static QqQueueRow? ReadRow(AutomationElement row)
    {
        var names = row.FindAll(TreeScope.Descendants, HasType(ControlType.Text)).Cast<AutomationElement>()
            .Take(12).Select(text => text.Current.Name.Trim()).Where(text => text.Length > 0).ToArray();
        var elapsed = names.Select(text => DurationText.Match(text)).FirstOrDefault(match => match.Success);
        var seconds = elapsed is null ? 0 : int.Parse(elapsed.Groups[1].Value, CultureInfo.InvariantCulture) * 60
            + int.Parse(elapsed.Groups[2].Value, CultureInfo.InvariantCulture);
        var columns = names.Distinct().Where(text => !DurationText.IsMatch(text) &&
            !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _) &&
            text is not ("VIP" or "MV" or "SQ" or "Hi-Res" or "独家" or "正在播放")).ToArray();
        if (columns.Length >= 2) return new QqQueueRow(columns[0], columns[1], seconds);
        var label = row.Current.Name.Trim();
        var parts = label.Split(["\r\n", "\n", " - ", " – "], 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 ? new QqQueueRow(parts[0], parts[1], seconds) : null;
    }

    private static QqQueueRow[] MatchList(QqQueueRow[][] lists, string title, string artist)
    {
        QqQueueRow[]? match = null;
        foreach (var rows in lists)
        {
            if (FindTrack(rows, title, artist) < 0) continue;
            if (match is not null && !match.SequenceEqual(rows)) return [];
            match = rows;
        }
        return match ?? [];
    }

    internal static int FindTrack(QqQueueRow[] rows, string title, string artist)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) return -1;
        var index = -1;
        for (var i = 0; i < rows.Length; i++)
        {
            if (!TrackSignature.SameName(rows[i].Title, title) || !TrackSignature.SameName(rows[i].Artist, artist)) continue;
            if (index >= 0) return -1;
            index = i;
        }
        return index;
    }

    internal static QqQueueRow[] Following(QqQueueRow[] rows, string title, string artist)
    {
        var current = FindTrack(rows, title, artist);
        return current < 0 ? [] : rows.Skip(current + 1).TakeWhile(row => row.Title.Length > 0).Take(5).ToArray();
    }

    private delegate bool EnumWindow(nint window, nint parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindow callback, nint parameter);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);
}
