using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Simulator;

/// <summary>
/// Parsed + validated messages from an imported source; the basis for N stream instances.
/// </summary>
public sealed record StreamTemplate(
    string TemplateId,
    string Name,
    IReadOnlyList<ParsedMessage> Messages,
    IReadOnlyList<ValidationResult> Validation);
