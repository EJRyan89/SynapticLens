using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// A source-library template summary row: id, name, message count, error/warning counts, the target those counts
/// were reached under and any part of it this build could not honour, and the target the messages themselves claim.
/// </summary>
/// <param name="TemplateId">The source id.</param>
/// <param name="Name">The source's display name.</param>
/// <param name="MessageCount">How many messages the source holds.</param>
/// <param name="ErrorCount">Errors found when the source was registered.</param>
/// <param name="WarningCount">Warnings found when the source was registered.</param>
/// <param name="Standard">
/// The target the counts were reached under, when the source was registered. Carried so the row can say what its
/// error count is a verdict against: the same set under another target — the one it claims, say — can differ.
/// </param>
/// <param name="TargetWarnings">
/// What the registering target could not honour, empty when it honoured all of it. Carried on the row rather
/// than only on the registering response because the counts beside it are what mislead: they were reached under
/// whatever was actually applied, and a row that cannot say so disagrees with the Validator for no visible
/// reason.
/// </param>
/// <param name="ClaimedTarget">
/// The target the messages claim in MSH-21, or null when they claim none — what the Validator offers to check the
/// source against.
/// </param>
public sealed record TemplateSummary(
    string TemplateId,
    string Name,
    int MessageCount,
    int ErrorCount,
    int WarningCount,
    Hl7Standard Standard,
    IReadOnlyList<TargetWarning> TargetWarnings,
    Hl7Standard? ClaimedTarget);
