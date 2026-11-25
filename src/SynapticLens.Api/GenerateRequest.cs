using SynapticLens.Hl7.Generator;

namespace SynapticLens.Api;

/// <summary>
/// Request to synthesize a message set from <c>Spec</c> and register it in the shared source library.
/// <c>Name</c> is an optional display label; a type-based default is used when null or blank.
/// </summary>
/// <remarks>
/// <c>Spec</c> is nullable because a request body can omit it and deserialization has no obligation to the
/// nullable annotation — it fills the parameter with null and hands it on. Declaring it non-null said
/// otherwise and made the endpoint's guard read as dead code, which is the wrong half to delete: the value
/// really does arrive null, and the endpoint answers it with a 400 of its own.
/// </remarks>
public sealed record GenerateRequest(GenerationSpec? Spec, string? Name);
