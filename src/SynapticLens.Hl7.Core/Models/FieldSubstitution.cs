namespace SynapticLens.Hl7.Core.Models;

/// <summary>
/// A field-level replacement. <see cref="Path"/> is 1-based HL7 addressing:
/// {SegmentId}.{Field}[.{Component}[.{Subcomponent}]] e.g. "PV1.3", "MSH.9.2", "PV1.3.1.2".
/// </summary>
public sealed record FieldSubstitution(string Path, string Value);

/// <summary>
/// Reported when a substitution path's segment was absent in a given message (skipped there).
/// </summary>
public sealed record SubstitutionWarning(int MessageIndex, string Path, string Detail);
