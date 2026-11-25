using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// Which required segments the base standard lets a message repeat, where no profile publishes the structure.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Consulted only where no applied profile publishes a structure for the type</strong> — the base targets
/// and the ITI common layer, which carries none. Where a profile does publish one, its own bounds decide, read by
/// <see cref="IheMessageProfile.TryReadInstanceCapacities"/>, and a test holds this map to never admitting more than
/// such a profile does.
/// </para>
/// <para>
/// <strong>Generator-only, for the reason <see cref="TriggerEventContent"/> is.</strong> The validator checks no
/// cardinality — HL7 v2 carries no group-instance markers, so a repeated segment cannot be told from the next
/// group instance — so nothing on the reading side consults this, and filing it beside
/// <see cref="Hl7MessageStructures"/> would imply a check that does not exist.
/// </para>
/// <para>
/// <strong>One entry per type, each carrying its source, and absence means one.</strong> Only a segment that opens
/// a repeating group on its own is listed: a lone <c>OBX</c> is a whole instance of the observation group, where a
/// second <c>OBR</c> would open an order the observations then leave.
/// </para>
/// </remarks>
internal static class BaseStructureRepeats
{
    #region Non-Public Data Members

    private static readonly Dictionary<string, string[]> UnboundedByType = new(StringComparer.OrdinalIgnoreCase)
    {
        // v2.5.1 §7.3.1 ORU_R01: { [ OBX [ { NTE } ] ] } — the OBSERVATION group repeats without bound.
        [Hl7MessageTypes.OruR01] = [Hl7Segments.Obx],

        // v2.5.1 §9.5.2 MDM_T02: { OBX [ { NTE } ] } — required, and repeating.
        [Hl7MessageTypes.MdmT02] = [Hl7Segments.Obx],

        // Not base HL7: ORU^R40 is IHE PCD ACM's [PCD-04], whose ALERT_OBSERVATION places OBX_PCD at 1..*. Sourced
        // from that structure, as the Hl7MessageStructures entry for its qualified form is.
        [Hl7MessageTypes.OruR40] = [Hl7Segments.Obx],
    };

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The most instances of <paramref name="segment"/> a <paramref name="msgType"/> admits under the base
    /// standard — null where nothing bounds it, and one for everything not listed.
    /// </summary>
    public static int? MaxInstances(string msgType, string segment)
        => UnboundedByType.TryGetValue(Hl7MessageStructures.KeyOf(msgType, EncodingChars.Default.Component), out string[]? unbounded)
            && unbounded.Contains(segment, StringComparer.Ordinal)
                ? null
                : 1;

    #endregion
}
