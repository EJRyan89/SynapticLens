using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// Request to instantiate a Simulator stream from a registered template, optionally applying
/// field <c>Substitutions</c> (null means none).
/// </summary>
/// <param name="WorkspaceId">The workspace the stream belongs to.</param>
/// <param name="TemplateId">The registered source to replay.</param>
/// <param name="Name">Display name for the stream.</param>
/// <param name="Substitutions">Field substitutions applied once at creation, never during replay.</param>
/// <param name="ValidateAcks">
/// Whether each acknowledgement received is checked. Defaults to true, so a body that omits it gets checking
/// rather than silence — the failure mode of the other default is a stream that reports nothing wrong because
/// nothing was looking.
/// </param>
/// <param name="Standard">The conformance target to check acknowledgements against. Null = the default.</param>
/// <param name="FreshControlIds">
/// Whether every send carries a new MSH-10 instead of the source's. Defaults to false, so replay stays byte-for-byte
/// what the source held unless the operator asks otherwise.
/// </param>
public sealed record CreateStreamRequest(
    Guid WorkspaceId,
    string TemplateId,
    string Name,
    FieldSubstitution[]? Substitutions,
    bool ValidateAcks = true,
    Hl7Standard? Standard = null,
    bool FreshControlIds = false);
