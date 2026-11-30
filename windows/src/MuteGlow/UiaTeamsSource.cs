using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using MuteGlow.App.Native;
using MuteGlow.Core;

namespace MuteGlow.App;

/// <summary>
/// Reads Microsoft Teams through Windows UI Automation and plain window geometry. Strictly read-only:
/// it never invokes a control, injects input, captures audio or captures the screen.
/// <list type="bullet">
/// <item>Only processes whose executable path proves they are Teams are looked at (<see cref="TeamsProcessIdentity"/>).</item>
/// <item>Every scan is bounded: a node cap and a wall-clock deadline, run off the caller's thread so a
/// hung or hostile UI Automation provider cannot freeze MuteGlow. One scan runs at a time; a scan that
/// outlives its deadline is abandoned (at most two are ever left blocked) and the next one starts clean.</item>
/// <item>Anything it could not read completely (a window that failed, too many windows, a hung provider)
/// is reported as incomplete, never as "no call".</item>
/// <item>Element names are matched against a fixed vocabulary and then discarded; nothing else is kept.</item>
/// </list>
/// </summary>
internal sealed class UiaTeamsSource : ITeamsSource
{
    internal static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ScanBudget = TimeSpan.FromSeconds(3);
    private const int MaxNodesPerWindow = 5000;
    private const int MaxWindows = 24;
    private const int MaxTrackedMics = 4;
    private const int MaxTrackedHints = 4;
    private const int MaxNameLength = 256;
    private const int MaxAbandonedScans = 2;

    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private readonly MonitorTiming _timing;
    private readonly object _gate = new();
    private readonly List<Task> _abandoned = [];
    private Dictionary<IntPtr, Tracker> _trackers = new();
    private volatile HashSet<uint> _trustedPids = [];
    private int _epoch;

    public UiaTeamsSource(MonitorTiming? timing = null) => _timing = timing ?? new MonitorTiming();

    public TeamsScan Scan(MicLabelMatcher matcher)
    {
        Task<TeamsScan>? task = null;
        lock (_gate)
        {
            _abandoned.RemoveAll(t => t.IsCompleted);
            if (_abandoned.Count < MaxAbandonedScans)
            {
                var trackers = _trackers;
                var epoch = _epoch;
                task = Task.Factory.StartNew(
                    () => ScanCore(matcher, trackers, epoch), CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
        }

        if (task is null)
        {
            // Earlier scans are still stuck inside a provider call: don't start more threads. Still answer
            // the one thing that needs no UI Automation, whether Teams is running at all.
            if (FindTeamsProcessIds().Count == 0)
            {
                Reset();
                return TeamsScan.NotRunning;
            }
            throw new TeamsNotRespondingException("Earlier Teams scans are still blocked.");
        }

        if (!task.Wait(ScanTimeout))
        {
            lock (_gate)
            {
                // Abandon the stuck scan and everything it cached; its late result can't touch shared state.
                _abandoned.Add(task);
                _trackers = new Dictionary<IntPtr, Tracker>();
                _epoch++;
            }
            throw new TeamsNotRespondingException("Teams did not answer UI Automation in time.");
        }
        return task.GetAwaiter().GetResult();
    }

    public IReadOnlyList<FrameUpdate> ReadFrames(IReadOnlyCollection<string> windowIds)
    {
        var trusted = _trustedPids;
        var updates = new List<FrameUpdate>(windowIds.Count);
        foreach (var id in windowIds)
        {
            if (!TryParseId(id, out var hwnd))
            {
                updates.Add(new FrameUpdate(id, null, false));
                continue;
            }

            // A destroyed window, a recycled handle now owned by someone else, or a hidden window all
            // read as "gone": the glow is removed rather than left on a stranger's window.
            if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd)
                || NativeMethods.GetWindowThreadProcessId(hwnd, out var pid) == 0 || !trusted.Contains(pid))
            {
                updates.Add(new FrameUpdate(id, null, false));
            }
            else if (NativeMethods.IsIconic(hwnd))
            {
                updates.Add(new FrameUpdate(id, null, true));
            }
            else if (WindowGeometry.IsCloaked(hwnd))
            {
                updates.Add(new FrameUpdate(id, null, false));
            }
            else
            {
                updates.Add(new FrameUpdate(id, WindowGeometry.FrameOf(hwnd), false));
            }
        }
        return updates;
    }

    public void Reset()
    {
        lock (_gate)
        {
            _trackers = new Dictionary<IntPtr, Tracker>();
            _epoch++;
        }
        _trustedPids = [];
    }

    // Scan

    private TeamsScan ScanCore(MicLabelMatcher matcher, Dictionary<IntPtr, Tracker> trackers, int epoch)
    {
        var pids = FindTeamsProcessIds();
        lock (_gate)
        {
            if (epoch == _epoch) _trustedPids = pids;
        }
        if (pids.Count == 0)
        {
            trackers.Clear();
            return TeamsScan.NotRunning;
        }

        var (windows, overflow) = EnumerateWindows(pids);
        var live = windows.Select(w => w.Handle).ToHashSet();
        foreach (var stale in trackers.Keys.Where(h => !live.Contains(h)).ToList()) trackers.Remove(stale);

        var deadline = Stopwatch.StartNew();
        var scans = new List<WindowScan>();
        foreach (var window in windows)
        {
            if (!trackers.TryGetValue(window.Handle, out var tracker))
            {
                tracker = new Tracker();
                trackers[window.Handle] = tracker;
            }

            WindowInspection inspection;
            try
            {
                inspection = deadline.Elapsed > ScanBudget
                    ? new WindowInspection { Truncated = true }
                    : Inspect(window.Handle, tracker, matcher, pids);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                trackers.Remove(window.Handle);
                // A window that closed or changed owner mid-scan is simply gone; a live Teams window we
                // could not read may be the call, so the scan must say it is incomplete.
                if (!StillTeamsWindow(window.Handle, pids)) continue;
                inspection = new WindowInspection { Truncated = true };
            }

            scans.Add(new WindowScan(FormatId(window.Handle), window.Frame, window.IsMinimized, inspection));
        }
        return new TeamsScan(true, scans) { Incomplete = overflow };
    }

    private static bool StillTeamsWindow(IntPtr hwnd, HashSet<uint> pids) =>
        NativeMethods.IsWindow(hwnd) && NativeMethods.GetWindowThreadProcessId(hwnd, out var pid) != 0 && pids.Contains(pid);

    private WindowInspection Inspect(IntPtr hwnd, Tracker tracker, MicLabelMatcher matcher, HashSet<uint> pids)
    {
        var age = Environment.TickCount64 - tracker.LastFullScanTicks;
        var tracking = tracker.Mics.Count > 0;
        var interval = (tracking ? _timing.TrackedFullScan : _timing.IdleFullScan).TotalMilliseconds;

        if (tracker.LastInspection is not null && age < interval)
        {
            if (!tracking) return tracker.LastInspection;
            if (TryFastRead(tracker, matcher) is { } fast) return fast;
        }
        return FullScan(hwnd, tracker, matcher, pids);
    }

    /// <summary>
    /// Re-reads just the already-found mic and call-end buttons, one cheap call each instead of walking
    /// Teams' whole tree. Any difference from what the full scan saw, or any error, returns null so the
    /// caller falls back to a full scan.
    /// </summary>
    private static WindowInspection? TryFastRead(Tracker tracker, MicLabelMatcher matcher)
    {
        var nodes = new List<UiaNode>(tracker.Mics.Count + tracker.Hints.Count + 1);
        try
        {
            foreach (var mic in tracker.Mics)
            {
                var current = mic.Element.Current;
                var name = BoundedName(current.Name);
                var id = BoundedName(current.AutomationId);
                if (matcher.Reading(name, id) is null) return null;
                nodes.Add(new UiaNode(mic.ControlType, name, id, current.IsEnabled));
            }

            foreach (var hint in tracker.Hints)
            {
                var current = hint.Element.Current;
                var name = BoundedName(current.Name);
                var id = BoundedName(current.AutomationId);
                if (!IsCallEndHint(name, id)) return null;
                nodes.Add(new UiaNode(hint.ControlType, name, id, current.IsEnabled));
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or System.Runtime.InteropServices.COMException
                                       or InvalidOperationException)
        {
            return null;
        }

        if (tracker.HasWebContent) nodes.Add(new UiaNode(UiaControlTypes.Document));
        return TeamsInspector.Inspect(nodes, tracker.Truncated, matcher);
    }

    private static bool IsCallEndHint(string? name, string? automationId) =>
        MicLabelMatcher.IsCallEndLabel(name)
        || string.Equals(automationId, MicLabelMatcher.HangUpAutomationId, StringComparison.Ordinal);

    private static WindowInspection FullScan(IntPtr hwnd, Tracker tracker, MicLabelMatcher matcher, HashSet<uint> pids)
    {
        AutomationElementCollection found;
        var cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.IsEnabledProperty);

        using (cache.Activate())
        {
            var root = AutomationElement.FromHandle(hwnd);
            // The handle could have been recycled between enumeration and here; never read a non-Teams process.
            if (!pids.Contains((uint)root.Current.ProcessId)) throw new InvalidOperationException("Not a Teams window.");
            found = root.FindAll(TreeScope.Descendants, InterestingControls);
        }

        var truncated = found.Count > MaxNodesPerWindow;
        var count = Math.Min(found.Count, MaxNodesPerWindow);
        var nodes = new List<UiaNode>(count);
        var mics = new List<TrackedControl>();
        var hints = new List<TrackedControl>();
        var micCount = 0;
        var sawDocument = false;

        for (var i = 0; i < count; i++)
        {
            var element = found[i];
            var type = TypeName(element.Cached.ControlType);
            if (type is null) continue;
            var node = new UiaNode(type, BoundedName(element.Cached.Name), BoundedName(element.Cached.AutomationId),
                element.Cached.IsEnabled);
            nodes.Add(node);

            if (type == UiaControlTypes.Document) sawDocument = true;
            else if (matcher.Reading(node.Name, node.AutomationId) is not null)
            {
                micCount++;
                if (mics.Count < MaxTrackedMics) mics.Add(new TrackedControl(element, type));
            }
            else if (IsCallEndHint(node.Name, node.AutomationId))
            {
                if (hints.Count < MaxTrackedHints) hints.Add(new TrackedControl(element, type));
            }
        }

        // More mic-like controls than the fast path can re-read means it could hide a conflict:
        // don't track any, so every pass re-walks the tree.
        if (micCount > MaxTrackedMics) mics.Clear();

        var inspection = TeamsInspector.Inspect(nodes, truncated, matcher);
        tracker.Mics = mics;
        tracker.Hints = hints;
        tracker.HasWebContent = sawDocument;
        tracker.Truncated = truncated;
        tracker.LastInspection = inspection;
        tracker.LastFullScanTicks = Environment.TickCount64;
        return inspection;
    }

    private static readonly Condition InterestingControls = new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.SplitButton),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));

    private static string? TypeName(ControlType type)
    {
        if (type == ControlType.Button) return UiaControlTypes.Button;
        if (type == ControlType.CheckBox) return UiaControlTypes.CheckBox;
        if (type == ControlType.RadioButton) return UiaControlTypes.RadioButton;
        if (type == ControlType.SplitButton) return UiaControlTypes.SplitButton;
        if (type == ControlType.Document) return UiaControlTypes.Document;
        return null;
    }

    private static string? BoundedName(string? value) =>
        string.IsNullOrEmpty(value) || value.Length > MaxNameLength ? null : value;

    // Teams processes and windows

    private static HashSet<uint> FindTeamsProcessIds()
    {
        var result = new HashSet<uint>();
        foreach (var name in TeamsProcessIdentity.ProcessNames)
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch (InvalidOperationException) { continue; }

            foreach (var process in processes)
            {
                using (process)
                {
                    if (IsGenuineTeams((uint)process.Id)) result.Add((uint)process.Id);
                }
            }
        }
        return result;
    }

    private static bool IsGenuineTeams(uint pid)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return false;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = (uint)buffer.Capacity;
            return NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size)
                   && TeamsProcessIdentity.IsTeamsImagePath(buffer.ToString(), LocalAppData);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private readonly record struct TeamsWindow(IntPtr Handle, RectI? Frame, bool IsMinimized);

    private static (List<TeamsWindow> Windows, bool Overflow) EnumerateWindows(HashSet<uint> pids)
    {
        var windows = new List<TeamsWindow>();
        var overflow = false;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (NativeMethods.GetWindowThreadProcessId(hwnd, out var pid) == 0 || !pids.Contains(pid)) return true;
            if (!NativeMethods.IsWindowVisible(hwnd)) return true;

            // Skip tooltips, popups and other helper windows that never hold the call controls.
            var exStyle = (uint)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0) return true;
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 && (exStyle & NativeMethods.WS_EX_APPWINDOW) == 0) return true;

            var minimized = NativeMethods.IsIconic(hwnd);
            // A cloaked window (another virtual desktop) still reports status but gets no glow; it is
            // treated like a minimized one (not on screen) so it isn't mistaken for an unframeable window.
            var offScreen = minimized || WindowGeometry.IsCloaked(hwnd);
            RectI? frame = offScreen ? null : WindowGeometry.FrameOf(hwnd);
            if (!offScreen && frame is { } f && f.Width <= 1 && f.Height <= 1) return true;

            if (windows.Count >= MaxWindows)
            {
                // More candidate windows than we will read: say so instead of silently ignoring the rest.
                overflow = true;
                return false;
            }
            windows.Add(new TeamsWindow(hwnd, frame, offScreen));
            return true;
        }, IntPtr.Zero);
        return (windows, overflow);
    }

    internal static string FormatId(IntPtr hwnd) => "0x" + hwnd.ToInt64().ToString("X", CultureInfo.InvariantCulture);

    internal static bool TryParseId(string id, out IntPtr hwnd)
    {
        hwnd = IntPtr.Zero;
        if (id.Length < 3 || id.Length > 18 || !id.StartsWith("0x", StringComparison.Ordinal)) return false;
        if (!long.TryParse(id.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)) return false;
        hwnd = new IntPtr(value);
        return hwnd != IntPtr.Zero;
    }

    private sealed class Tracker
    {
        public List<TrackedControl> Mics { get; set; } = [];
        public List<TrackedControl> Hints { get; set; } = [];
        public bool HasWebContent { get; set; }
        public bool Truncated { get; set; }
        public WindowInspection? LastInspection { get; set; }
        public long LastFullScanTicks { get; set; }
    }

    private sealed record TrackedControl(AutomationElement Element, string ControlType);
}
