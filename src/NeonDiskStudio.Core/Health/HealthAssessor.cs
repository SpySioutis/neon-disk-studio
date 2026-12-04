using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.Core.Health;

/// <summary>
/// Turns raw SMART readings into a status with human-readable reasons. It only
/// classifies values the device actually reported — a missing reading never
/// counts for or against a disk, and no reading is ever estimated.
/// </summary>
/// <remarks>
/// Thresholds (documented in docs/SAFETY.md):
/// <list type="bullet">
/// <item>Critical: the device's own SMART self-assessment predicts failure, or an
/// NVMe critical-warning bit other than temperature is set (spare below
/// threshold, reliability degraded, read-only media, backup device failed).</item>
/// <item>Warning: any reallocated, pending or uncorrectable sector; any NVMe media
/// error; ≥ <see cref="WearWarningPercent"/> % of rated endurance used; NVMe
/// temperature bit; temperature ≥ <see cref="HddWarningTemperatureC"/> °C
/// (rotational) or ≥ <see cref="SolidStateWarningTemperatureC"/> °C (otherwise).</item>
/// <item>Healthy: at least one reading reported and none of the above.</item>
/// <item>Unsupported: nothing reported.</item>
/// </list>
/// </remarks>
public static class HealthAssessor
{
    /// <summary>Typical maximum operating temperature of hard disks (5–55/60 °C).</summary>
    public const int HddWarningTemperatureC = 55;

    /// <summary>Typical maximum operating temperature of SSDs (0–70 °C).</summary>
    public const int SolidStateWarningTemperatureC = 70;

    public const int WearWarningPercent = 90;

    public static (HealthStatus Status, IReadOnlyList<string> Findings) Assess(SmartData s, bool isRotational)
    {
        var critical = new List<string>();
        var warning = new List<string>();

        if (s.FailurePredicted == true)
            critical.Add("The device's own SMART self-assessment predicts failure.");
        foreach (var attribute in s.FailingAttributes)
            critical.Add($"SMART attribute at or below its failure threshold now: {attribute}.");

        if (s.CriticalWarning is int cw && cw != 0)
        {
            if ((cw & 0x01) != 0) critical.Add("NVMe: available spare capacity has fallen below the threshold.");
            if ((cw & 0x04) != 0) critical.Add("NVMe: reliability is degraded by media or internal errors.");
            if ((cw & 0x08) != 0) critical.Add("NVMe: the media has been placed in read-only mode.");
            if ((cw & 0x10) != 0) critical.Add("NVMe: the volatile memory backup device has failed.");
            if ((cw & 0x02) != 0) warning.Add("NVMe: temperature is outside the device's safe range.");
        }

        if (s.ReallocatedSectors is > 0)
            warning.Add($"{s.ReallocatedSectors} reallocated sector(s): the disk has already remapped bad sectors.");
        if (s.PendingSectors is > 0)
            warning.Add($"{s.PendingSectors} sector(s) pending reallocation (unstable / unreadable).");
        if (s.UncorrectableSectors is > 0)
            warning.Add($"{s.UncorrectableSectors} uncorrectable sector(s).");
        if (s.MediaErrors is > 0)
            warning.Add($"{s.MediaErrors} media / data-integrity error(s) logged by the device.");
        if (s.WearLevelPercent is int wear && wear >= WearWarningPercent)
            warning.Add($"{wear} % of the rated write endurance is used.");

        var limit = isRotational ? HddWarningTemperatureC : SolidStateWarningTemperatureC;
        if (s.TemperatureCelsius is int t && t >= limit)
            warning.Add($"Running hot: {t} °C (warning threshold for this drive type: {limit} °C).");

        if (critical.Count > 0) return (HealthStatus.Critical, critical.Concat(warning).ToList());
        if (warning.Count > 0) return (HealthStatus.Warning, warning);
        return HasAnyReading(s) ? (HealthStatus.Healthy, []) : (HealthStatus.Unsupported, []);
    }

    /// <summary>Applies <see cref="Assess"/> to <paramref name="s"/> (Status, Findings, IsSupported).</summary>
    public static SmartData Apply(SmartData s, bool isRotational)
    {
        var (status, findings) = Assess(s, isRotational);
        s.Status = status;
        s.Findings = findings.ToList();
        s.IsSupported = status != HealthStatus.Unsupported;
        return s;
    }

    public static bool HasAnyReading(SmartData s) =>
        s.FailurePredicted is not null || s.TemperatureCelsius is not null || s.PowerOnHours is not null ||
        s.PowerCycleCount is not null || s.WearLevelPercent is not null || s.ReallocatedSectors is not null ||
        s.PendingSectors is not null || s.UncorrectableSectors is not null || s.MediaErrors is not null ||
        s.CriticalWarning is not null || s.FailingAttributes.Count > 0;
}
