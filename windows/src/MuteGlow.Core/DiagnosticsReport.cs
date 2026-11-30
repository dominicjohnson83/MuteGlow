using System.Text;

namespace MuteGlow.Core;

/// <summary>
/// Builds a privacy-safe, copyable report about what MuteGlow can see in Teams. It lists only
/// meeting-vocabulary control names (Mute mic, Camera, Leave...) and a few well-known AutomationIds,
/// never chat content, window titles, names or message text.
/// </summary>
public static class DiagnosticsReport
{
    public static string Build(string appVersion, string osDescription, string uiLanguage, MuteStatus status, TeamsScan? scan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("MuteGlow diagnostics (privacy-safe: meeting-control names only)");
        sb.AppendLine($"MuteGlow {appVersion} · {osDescription}");
        sb.AppendLine($"Windows UI language: {uiLanguage}");
        sb.AppendLine($"Status: {StatusPresentation.For(status).Headline}");

        if (scan is null)
        {
            sb.AppendLine("No scan available yet.");
            return sb.ToString().TrimEnd();
        }

        sb.AppendLine($"Teams running: {(scan.TeamsRunning ? "yes" : "no")}");
        for (var i = 0; i < scan.Windows.Count; i++)
        {
            var window = scan.Windows[i];
            var inspection = window.Inspection;
            sb.AppendLine();
            var header = $"Window {i + 1}: {inspection.NodeCount} elements";
            if (window.Frame is { } f) header += $", {f.Width}×{f.Height}";
            if (window.IsMinimized) header += ", not on screen (minimized or another desktop)";
            if (inspection.Truncated) header += ", scan truncated";
            if (!inspection.HasWebContent) header += ", no web content exposed";
            sb.AppendLine(header);
            sb.AppendLine($"  mic state: {Describe(inspection.MicState)}");
            foreach (var control in inspection.MicControls)
                sb.AppendLine($"  mic control: [{control.ControlType}] -> {control.Reading.ToString().ToLowerInvariant()}");
            if (inspection.CallHintLabels.Count > 0)
                sb.AppendLine($"  call-end controls: {inspection.CallHintLabels.Count}");
            if (inspection.RelatedIds.Count > 0)
                sb.AppendLine("  known automation ids: " + string.Join(", ", inspection.RelatedIds));
            if (inspection.RelatedLabels.Count > 0)
                sb.AppendLine("  meeting-related controls: " + string.Join(", ", inspection.RelatedLabels.Select(l => $"\"{l}\"")));
        }
        return sb.ToString().TrimEnd();
    }

    private static string Describe(WindowMicState state) => state switch
    {
        WindowMicState.NoMicControl => "no mic control found",
        WindowMicState.Muted => "MUTED (control says Unmute)",
        WindowMicState.Unmuted => "unmuted (control says Mute)",
        _ => "conflicting controls",
    };
}
