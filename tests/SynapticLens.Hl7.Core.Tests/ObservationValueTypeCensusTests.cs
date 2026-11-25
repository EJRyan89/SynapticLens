namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// What every imported profile says about <c>OBX-5</c>'s data type, censused against the only two answers the
/// validator is built for.
/// </summary>
/// <remarks>
/// <c>OBX-ValueForm</c> is the one base rule that still speaks under an applied profile, and it decides whether
/// to by asking whether the profile's name for <c>OBX-5</c>'s type is a placeholder. Every imported profile
/// writes <c>var</c>; PCIM's <c>DEV-51</c> and <c>DEV-52</c> write a real type for one placement and mean it.
/// A third spelling arriving in a future import would be read as a real claim, the rule would stand down, and
/// nothing at all would judge the observation values — silently, since a rule that says nothing looks exactly
/// like a rule with nothing to say.
/// <para>
/// A unit test rather than a conformance one, for the same reason <see cref="WaveformAttributeTermsTests"/> is:
/// that the supplement and the profiles state these types is the external fact, while whether our own set
/// matches the artefacts we import is a property of this engine.
/// </para>
/// </remarks>
public class ObservationValueTypeCensusTests
{
    #region Non-Public Data Members

    /// <summary>
    /// The field the census is taken at — HL7's Observation Value, whose type <c>OBX-2</c> names.
    /// </summary>
    private const int ObservationValue = 5;

    /// <summary>
    /// The names the imported profiles give <c>OBX-5</c>, written out rather than read from the validator: an
    /// expectation taken from the thing under test pins nothing.
    /// </summary>
    /// <remarks>
    /// <c>var</c> is the publisher's placeholder — a definition with no components, meaning <em>whatever
    /// <c>OBX-2</c> says</em> — and <c>CWE</c> is the real type PCIM states for one placement of its own.
    /// </remarks>
    private static readonly string[] ExpectedNames = ["CWE", "var"];

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The segment name each of a profile's definition ids governs, read from its published structure.
    /// </summary>
    /// <remarks>
    /// The two field-usage dictionaries are keyed differently — <see cref="IheMessageProfile.FieldUsage"/> by
    /// segment name, <see cref="IheMessageProfile.DefinitionFieldUsage"/> by definition id (<c>OBX_PCD</c>, not
    /// <c>OBX</c>) — so a census reading either alone covers half the corpus and reports a clean sweep of it.
    /// </remarks>
    private static Dictionary<string, string> SegmentNamesByDefinition(IheMessageProfile profile)
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        Queue<IheStructureNode> pending = new(profile.Structure);
        while (pending.Count > 0)
        {
            IheStructureNode node = pending.Dequeue();
            if (node.SegmentRef is string reference && node.SegmentName is string name)
            {
                names[reference] = name;
            }

            foreach (IheStructureNode child in node.Children ?? [])
            {
                pending.Enqueue(child);
            }
        }

        return names;
    }

    /// <summary>
    /// Every name an imported profile gives <c>OBX-5</c>, with the profile and definition that gave it.
    /// </summary>
    private static List<(string Profile, string Definition, string Name)> Census()
    {
        List<(string, string, string)> census = [];
        foreach (IheMessageProfile profile in IheMessageProfiles.All)
        {
            Dictionary<string, string> names = SegmentNamesByDefinition(profile);
            IEnumerable<KeyValuePair<string, IReadOnlyList<IheFieldUsage>>> stated =
                [.. profile.FieldUsage, .. profile.DefinitionFieldUsage];

            foreach ((string key, IReadOnlyList<IheFieldUsage> usages) in stated)
            {
                if (!string.Equals(
                    names.GetValueOrDefault(key, key), Hl7Segments.Obx, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (IheFieldUsage usage in usages)
                {
                    if (usage.Position == ObservationValue
                        && usage.Datatype is string id
                        && profile.Datatypes.TryGetValue(id, out IheDatatype? datatype))
                    {
                        census.Add(($"{profile.ProfileId} {profile.MessageType}", key, datatype.Name));
                    }
                }
            }
        }

        return census;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// No imported profile types <c>OBX-5</c> with a name outside the two the validator is built for.
    /// </summary>
    [Fact]
    public void EveryProfileTypesTheObservationValueAsAPlaceholderOrAsCwe()
    {
        string[] unexpected =
        [
            .. Census()
                .Where(entry => !ExpectedNames.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                .Select(entry => $"{entry.Profile} {entry.Definition}.5 → {entry.Name}")
                .Order(StringComparer.Ordinal),
        ];

        Assert.True(
            unexpected.Length == 0,
            "A name here that is neither the publisher's placeholder nor a type the profile means is read as a "
                + "real claim, so OBX-ValueForm stands down and nothing judges the observation value. Widen "
                + "Hl7Validator's placeholder set if the new name states nothing, or add it here if it does: "
                + string.Join("; ", unexpected));
    }

    /// <summary>
    /// The census reaches both field-usage dictionaries, so the rule above cannot pass by seeing half of one.
    /// </summary>
    /// <remarks>
    /// A census of nothing satisfies "no unexpected name" perfectly, and so does a census of only the
    /// name-keyed half — which is the state a broken definition-id translation leaves it in, since those keys
    /// (<c>OBX_PCD</c>) match no segment name and are simply skipped. Neither failure is visible in the count
    /// alone, so both answers the rule admits are named: <c>var</c> arrives through either dictionary, while
    /// <c>CWE</c> is stated only at PCIM's own definitions and so can be seen only if the translation worked.
    /// </remarks>
    [Fact]
    public void TheCensusReachesBothWaysAProfileStatesTheObservationValuesType()
    {
        List<(string Profile, string Definition, string Name)> census = Census();

        Assert.True(census.Count > 1, $"only {census.Count} profile placements type OBX-5");
        Assert.Contains(census, entry => string.Equals(entry.Name, "var", StringComparison.Ordinal));
        Assert.Contains(census, entry => string.Equals(entry.Name, "CWE", StringComparison.Ordinal));
    }

    #endregion
}
