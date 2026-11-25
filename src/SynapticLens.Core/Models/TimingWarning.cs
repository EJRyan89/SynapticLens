namespace SynapticLens.Core.Models;

/// <summary>
/// Severity of a timing warning surfaced while building a schedule.
/// </summary>
public enum TimingSeverity
{
    /// <summary>
    /// Advisory; replay may proceed.
    /// </summary>
    Warning,

    /// <summary>
    /// Blocking; the user must resolve before Start (e.g. delta mode on a single message).
    /// </summary>
    Error
}

/// <summary>
/// A timing ambiguity or adjustment surfaced before replay begins, not during it.
/// </summary>
public sealed record TimingWarning(string Code, string Message, TimingSeverity Severity = TimingSeverity.Warning);
