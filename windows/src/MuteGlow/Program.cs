using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using MuteGlow.App.Native;
using MuteGlow.Core;

namespace MuteGlow.App;

internal static class Program
{
    private const string MutexName = @"Local\MuteGlow.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        var demo = Has(args, "--demo");
        var capturable = Has(args, "--capturable");

        if (Has(args, "--probe")) return Probe();
        if (Has(args, "--version"))
        {
            Console(Version());
            return 0;
        }

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var isFirst);
        if (!isFirst) return 0; // already running: its tray icon is the UI

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var settings = new SettingsStore(SettingsStore.DefaultPath());
        var context = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(context);

        // --capturable is for taking honest screenshots of the demo; it never persists.
        var exclude = settings.Current.HideGlowFromScreenSharing && !capturable;
        var surfaces = new GlowSurfaceFactory(exclude);
        var source = new UiaTeamsSource();
        var monitor = new TeamsMonitor(source);
        var overlay = new OverlayController(surfaces, new WindowsDisplayMetrics());
        var engine = new MuteGlowEngine(settings, monitor, overlay, new UiDispatcher(context));

        // An unexpected UI-thread error must never leave a stale glow behind a confident status:
        // take the glow down and report "unknown"; the next scan recovers.
        Application.ThreadException += (_, _) =>
        {
            try
            {
                engine.ReportFault();
            }
            catch (Exception)
            {
                // Nothing further can be done here.
            }
        };

        using var app = new TrayApp(engine, surfaces, Version(), demo);
        Application.Run(app);

        engine.Stop();
        return 0;
    }

    /// <summary>Prints the privacy-safe call-control report to the console and exits; handy for support.</summary>
    private static int Probe()
    {
        NativeMethods.AttachConsole(-1);
        var settings = new SettingsStore(SettingsStore.DefaultPath());
        var source = new UiaTeamsSource();
        TeamsScan? scan = null;
        try
        {
            scan = source.Scan(settings.Current.CreateMatcher());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Console("Scan failed: " + e.GetType().Name);
        }

        var status = scan is null ? MuteStatus.Unknown(UnknownReason.ScanIncomplete) : StatusEvaluator.Evaluate(scan).Status;
        Console(DiagnosticsReport.Build(Version(), Environment.OSVersion.VersionString,
            CultureInfo.CurrentUICulture.Name, status, scan));
        return 0;
    }

    private static bool Has(string[] args, string flag) =>
        Array.Exists(args, a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static string Version() =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? "1.0.0";

    private static void Console(string text)
    {
        using var stream = System.Console.OpenStandardOutput();
        using var writer = new StreamWriter(stream);
        writer.WriteLine(text);
    }
}
