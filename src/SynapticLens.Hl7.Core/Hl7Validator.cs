using System.Collections.Frozen;
using SynapticLens.Hl7.Core.Models;
using static SynapticLens.Hl7.Core.IheMessageProfile;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// HL7 v2 / IHE conformance checks, run at import time (decoupled from transmission).
/// Each rule yields <see cref="ValidationResult"/>s; a clean message yields none.
/// </summary>
public class Hl7Validator
{
    #region Non-Public Data Members

    // MSH fields base HL7 v2.5.1 requires regardless of profile. Confirmed against the imported attribute
    // tables: both editions mark exactly these R.
    private static readonly int[] BaseRequiredMsh = [1, 2, 7, 9, 10, 11, 12];

    // IHE ITI TF-2x Appendix C, Table C.2.2-1: the routing fields are R+ (the base standard lists them optional).
    private static readonly int[] ItiRequiredMsh = [3, 4, 5, 6];

    // IHE DEV TF-2 Rev 10.0 Appendix B.1, Table B.1-1: MSH-3 and the acknowledgement fields are R. MSH-4..6 are
    // RE ("required if known") and so are deliberately absent — a message alone cannot show whether an omitted
    // value was unknown, so treating RE as required would report conformant messages as broken.
    private static readonly int[] PcdRequiredMsh = [3, 15, 16];

    // MSH-9, the message type. Its components are owned by other rules — see IsMessageType.
    private const int MshMessageType = 9;

    private const int MshDateTime = 7;

    // MSH-21, where a message names the conformance profiles it claims to follow. Load-bearing rather than
    // descriptive since IDCO landed: it is what tells a PCD-09 message apart from a PCD-01 one, the two sharing
    // an MSH-9. See ApplicableProfiles.
    private const int MessageProfileIdentifierField = ProfileClaims.IdentifierField;

    // The occurrence a finding names when its segment can only appear once. MSH is the whole of that set here:
    // the parser reads the first one as the header, so a second would not be a second occurrence of anything the
    // rules below look at.
    private const int OnlyOccurrence = 1;

    // OBX-5, whose data type the segment table cannot state: HL7 types it "varies" because OBX-2 is what names
    // the type each value carries. Read together with ObxValueType above, never alone.
    private const int ObservationValue = 5;

    // The data type name a conformance profile uses to say "this field's type is stated elsewhere". A profile
    // giving OBX-5 this has deferred to OBX-2 rather than made a claim, which is why the two rules reading
    // OBX-2 may still speak; see ProfileStatesObservationValueType.
    //
    // A set of one, holding the spelling the imported profiles actually use rather than every spelling a
    // profile might use: a name nothing states is a branch no test can reach, so a mistyped one would sit here
    // unnoticed. Widening this on speculation is therefore the hazard, not the safe move —
    // ObservationValueTypeCensusTests fails the build if an import brings a name this does not know, which is
    // the moment to add it and the evidence for doing so.
    private static readonly FrozenSet<string> PlaceholderDatatypes =
        new[] { "var" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // IHE DEV TF-2 Rev 10.0 §3.1.4.1.1 — the [PCD-01] static definition marks these X (not supported), [0..0].
    private static readonly string[] DecUnsupportedSegments = [Hl7Segments.Sft, Hl7Segments.Pd1];

    // MSH values a profile pins, by field number, for every catalogued profile stating its own transactions.
    // Allowed *sets* rather than single literals, because a profile with more than one transaction admits more
    // than one message type: DEC defines [PCD-01] alone, while ACM defines both [PCD-04] Report Alert and
    // [PCD-05] Report Alert Status.
    //
    // MSH-9 is derived rather than wired: every entry pins it to IheProfileInfo.MessageTypes, the same fact the
    // *generator* reads to decide what it may synthesize, so the two cannot disagree. A profile's imported
    // constraints pin MSH-9 too, but they run only for a message the profile matches — a message of any other
    // type finds no profile and meets no constraint, so without this entry it passes. Building the table from the
    // catalogue is what makes a profile impossible to catalogue without its pin. The acknowledgement values vary
    // by profile and by transaction, and are decided in AcknowledgementPinsOf.
    private static readonly FrozenDictionary<string, (int Field, string[] Allowed)[]> MshPinsByProfile =
        IheProfileCatalogue.Known
            .Where(p => p.MessageTypes is { Count: > 0 })
            .ToFrozenDictionary(p => p.Id, p => MshPinsOf(p.Id), StringComparer.Ordinal);

    // ACM's pins for a Report Alert, which leave MSH-16 to the profile's value-set binding: see
    // AcknowledgementPinsOf for why [PCD-04] is the exception.
    private static readonly (int Field, string[] Allowed)[] AcmReportAlertMshValues =
        MshPinsOf(IheProfileCatalogue.PcdAcm, isReportAlert: true);

    // §3.4.4.1.2 — the message type that makes an ACM message a Report Alert, which App B.8.6 constrains
    // further than its sibling transaction.
    private const string ReportAlertMessageType = "ORU^R40^ORU_R40";

    // Table B.1-1 marks these X (not supported), so they must not be valued. The list is the profile's in full;
    // it is filtered by the version actually in use, because MSH-22..25 exist only from v2.6 — see
    // HighestDefinedMshField.
    private static readonly int[] PcdUnsupportedMsh = [8, 14, 20, 22, 23, 24, 25];

    // The applied profiles that pin MSH values, in catalogue order. Fixed per instance, as Standard is, so it is
    // resolved once rather than on every value-set binding IsPinnedByProfileRules is asked about.
    private readonly string[] _mshPinningProfiles;

    /// <summary>
    /// The HL7 tables the base-standard rules read: <see cref="Hl7Definitions.Default"/> unless a test hands in
    /// another set. A rule family is passed these rather than reaching for the default itself, so a validator
    /// built over <see cref="Hl7Definitions.Empty"/> is one where every table-backed rule falls silent.
    /// </summary>
    private readonly Hl7Definitions _tables;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The MSH values a profile stating its own transactions pins: MSH-9 to those transactions, then whatever
    /// acknowledgement values <see cref="AcknowledgementPinsOf"/> records for it.
    /// </summary>
    /// <remarks>
    /// The single home of these field numbers: writing them out at a second site is exactly how MSH-9 came to
    /// disagree with the generator, and the two are still one fact each.
    /// </remarks>
    private static (int Field, string[] Allowed)[] MshPinsOf(string profileId, bool isReportAlert = false)
        =>
        [
            (9, [.. IheProfileCatalogue.Find(profileId)?.MessageTypes ?? []]),
            .. AcknowledgementPinsOf(profileId, isReportAlert),
        ];

    /// <summary>
    /// The acknowledgement values a profile pins by hand — MSH-15, the accept type, and MSH-16, the application
    /// type — or none, where its imported profile states them instead.
    /// </summary>
    /// <remarks>
    /// Acknowledgement policy rather than transaction identity, which is why these are decided per profile while
    /// MSH-9 is derived. App B.1 states them *per transaction*, not per profile: MSH-15 is AL in [PCD-01],
    /// [PCD-04] and [PCD-05] alike, and MSH-16 is NE in [PCD-01] and [PCD-05] only.
    /// <para>
    /// [PCD-04] is the exception, and <paramref name="isReportAlert"/> asks for it. There MSH-16 is how the Alert
    /// Reporter says whether it will accept [PCD-05] reports in return — "set it to other than NE to receive
    /// [PCD-05] transaction … or set it to NE to indicate … that [PCD-05] transactions are not to be sent". Every
    /// HL7 Table 0155 code is a conformant answer there, so pinning one rejected the very value that turns ACM's
    /// round trip on. The profile's own value-set binding still judges the field — a pin *suppresses* that
    /// binding (see <see cref="IsPinnedByProfileRules"/>), so leaving it unpinned is what lets it speak.
    /// </para>
    /// <para>
    /// <b>The rule is App B.1's own list: a profile is pinned here only if it defines a transaction B.1 names.</b>
    /// That is DEC and ACM. Every other PCD profile states its acknowledgement values through its <em>imported</em>
    /// profile — IPEC's MSH_PCD10-15/-16, IDCO's MSH_PCD09-15/-16, PIV's MSH_PCD03-RGV/-RRG, and MEMDMC's, MEMLS's
    /// and PCIM's likewise — so a message of the right type already meets the publisher's own constraints, and a
    /// value restated by hand would be a second copy of a fact the framework text never gave us. PIV shows why the
    /// AL/NE shape must not be assumed: its own reference order carries MSH-16 = AL.
    /// </para>
    /// <para>
    /// The values stay per profile rather than moving to the PCD common layer even though B.1 states them once:
    /// applying <c>pcd-common</c> alone does not pin them today, and quietly starting to would flag messages that
    /// validate clean now. That consolidation is a behavioural change and wants its own increment.
    /// </para>
    /// </remarks>
    private static (int Field, string[] Allowed)[] AcknowledgementPinsOf(string profileId, bool isReportAlert = false)
        => profileId switch
        {
            // ACM's other transaction's pins less MSH-16, which is B.1's own statement of the exception. Written as
            // a subtraction so the values exist once: a Report Alert always matches ACM's imported profile, whose
            // constraint pins MSH-15 itself, so a copy of the value here would be one no message could ever test.
            IheProfileCatalogue.PcdAcm when isReportAlert =>
                [.. AcknowledgementPinsOf(IheProfileCatalogue.PcdAcm).Where(pin => pin.Field != 16)],
            IheProfileCatalogue.PcdDec or IheProfileCatalogue.PcdAcm => [(15, ["AL"]), (16, ["NE"])],
            _ => [],
        };

    /// <summary>
    /// The MSH values one applied profile pins for one message, which for ACM differ between its transactions.
    /// </summary>
    /// <remarks>
    /// A message whose MSH-9 is neither of ACM's transactions gets the pinned shape: it is already reported
    /// against MSH-9, and the narrower reading is the conservative one for a message we cannot place.
    /// </remarks>
    private static (int Field, string[] Allowed)[] MshPinsFor(string profileId, string msgType)
        => string.Equals(profileId, IheProfileCatalogue.PcdAcm, StringComparison.Ordinal)
            && string.Equals(msgType, ReportAlertMessageType, StringComparison.Ordinal)
                ? AcmReportAlertMshValues
                : MshPinsByProfile[profileId];

    /// <summary>
    /// The MSH values each applied profile pins for this message — one set per profile, in catalogue order.
    /// </summary>
    private IEnumerable<(int Field, string[] Allowed)[]> AppliedMshPins(string msgType)
        => _mshPinningProfiles.Select(profileId => MshPinsFor(profileId, msgType));

    /// <summary>
    /// The MSH fields that must be present, as the union of the base standard's set and each applied profile's
    /// additions. A union (rather than a branch) is what makes applying two profiles well defined instead of an
    /// accident of ordering.
    /// </summary>
    private IReadOnlyCollection<int> RequiredMshFields()
    {
        SortedSet<int> required = [.. BaseRequiredMsh];
        if (Standard.Applies(IheProfileCatalogue.ItiCommon))
        {
            required.UnionWith(ItiRequiredMsh);
        }

        if (Standard.Applies(IheProfileCatalogue.PcdCommon))
        {
            required.UnionWith(PcdRequiredMsh);
        }

        return required;
    }

    /// <summary>
    /// The MSH fields the applied profiles declare unsupported, which must therefore be left unvalued. Empty
    /// unless a profile that forbids fields is applied — the base standard forbids none. Filtered by the version,
    /// since a profile can only constrain fields the version it is applied over actually defines.
    /// </summary>
    private IReadOnlyCollection<int> UnsupportedMshFields()
        => Standard.Applies(IheProfileCatalogue.PcdCommon)
            ? [.. PcdUnsupportedMsh.Where(f => f <= HighestDefinedMshField)]
            : [];

    /// <summary>
    /// The highest MSH field number the selected version defines. HL7 v2.5.1 ends at MSH-21 (§2.15.9); v2.6 adds
    /// MSH-22..25 — the sending/receiving responsible organization and network address fields (§2.14.9).
    /// </summary>
    private int HighestDefinedMshField
        => Standard.Version switch
        {
            Hl7Version.V251 => 21,
            Hl7Version.V26 => 25,
            _ => throw new NotSupportedException($"No MSH field count for HL7 version {Standard.Version}."),
        };

    /// <summary>
    /// The embedded conformance profiles this message is judged against — searched across the applied profiles
    /// and what they are built on. Where any exist they are the authority on segment and field <em>usage</em>, so
    /// the rules hand-sourced from the Technical Framework stand down rather than reporting the same defect twice.
    /// </summary>
    /// <remarks>
    /// <b>A message type does not identify a profile on its own, and what happens next depends on whether the
    /// candidates publish a way to be told apart.</b>
    /// <para>
    /// <b>A profile publishing an MSH-21 constraint is one of several alternatives.</b> DEC and IDCO both publish
    /// <c>ORU^R01^ORU_R01</c> and the picker can apply both, but they are different transactions and a message is
    /// one or the other — so its own MSH-21, tested by each candidate's constraint, decides which one governs it.
    /// Taking the first match instead would answer for whichever profile the caller listed first, a plausible
    /// verdict against the wrong authority. Where MSH-21 cannot decide — absent, or admitted by none — the first
    /// is used and <see cref="ValidationRules.ProfileAmbiguous"/> says so, rather than the choice being made
    /// quietly.
    /// </para>
    /// <para>
    /// <b>A profile publishing none claims every message of its type, so all such candidates apply together.</b>
    /// IHE's PIX [ITI-10] and PAM [ITI-30] both define <c>ADT^A31^ADT_A05</c> and neither states an identifier:
    /// no message can say which it follows, so there is no choice to fail, and a target applying both has
    /// claimed both. Reporting ambiguity there would warn about a decision nobody could make and then drop one of
    /// the two claims. This is the same reading the rest of the validator already gives a combined target — each
    /// applied profile's MSH-9 pin runs, and the generator offers the intersection.
    /// </para>
    /// </remarks>
    private IReadOnlyList<IheMessageProfile> ApplicableProfiles(
        ParsedMessage msg, IReadOnlyList<string> msh, List<ValidationResult> results)
    {
        IheMessageProfile[] candidates = [.. AppliedProfilesFor(msg)];
        IheMessageProfile[] identifiable = [.. candidates.Where(p => ProfileClaims.IdentifyingConstraints(p).Length > 0)];
        IheMessageProfile? identified = IdentifiedProfile(identifiable, msg, msh, results);
        IheMessageProfile[] unidentifiable = [.. candidates.Except(identifiable)];

        // The identified profile leads, because the placement-dependent rules read the first profile's walk and
        // those are the rules of profiles that publish identifiers.
        return identified is null ? unidentifiable : [identified, .. unidentifiable];
    }

    /// <summary>
    /// Which of several profiles that publish an MSH-21 constraint governs this message, or null where there are
    /// none to choose from.
    /// </summary>
    private static IheMessageProfile? IdentifiedProfile(
        IheMessageProfile[] identifiable, ParsedMessage msg, IReadOnlyList<string> msh, List<ValidationResult> results)
    {
        if (identifiable.Length <= 1)
        {
            return identifiable.FirstOrDefault();
        }

        IheMessageProfile[] claimed = [.. identifiable.Where(p => ProfileClaims.Claims(p, msg, msh))];
        if (claimed.Length == 1)
        {
            return claimed[0];
        }

        results.Add(new ValidationResult(msg.Index, Severity.Warning, ValidationRules.ProfileAmbiguous,
            Hl7Segments.Msh, OnlyOccurrence, MessageProfileIdentifierField,
            $"The target applies {identifiable.Length} profiles defining {msg.MsgType} "
            + $"({string.Join(", ", identifiable.Select(p => p.ProfileId).Order(StringComparer.Ordinal))}) and "
            + $"MSH-{MessageProfileIdentifierField} identifies none of them, so '{identifiable[0].ProfileId}' "
            + "was assumed."));
        return identifiable[0];
    }

    /// <summary>
    /// Runs the profile walk once for each profile the message is judged against, and reports each defect once.
    /// </summary>
    /// <returns>
    /// The placements the governing profile resolved — the first applicable one, which is the identified profile
    /// wherever there is one — for the rules that need to know
    /// what the walk already reported; see <see cref="ValidateAgainstProfile"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Two profiles stating one requirement are one defect.</b> PIX and PAM both require PID-5, so a message
    /// without a name would otherwise be reported twice for one omission — the trap the compliance rollup has
    /// already paid for once. A finding identical in every field is therefore emitted once.
    /// </para>
    /// <para>
    /// <b>Where more than one profile applies, each finding names the profiles that stated it.</b> The detail
    /// otherwise reads "not supported by the profile" under a target holding two, and a reader cannot tell whose
    /// claim failed — which is the question a combined target makes worth asking. With one profile the detail is
    /// left exactly as it was, so a single-profile verdict does not change shape.
    /// </para>
    /// </remarks>
    private IReadOnlyList<IheSegmentPlacement>? ValidateAgainstProfiles(
        ParsedMessage msg, IReadOnlyList<IheMessageProfile> profiles, int[] occurrences, List<ValidationResult> results)
    {
        if (profiles.Count == 1)
        {
            return ValidateAgainstProfile(msg, profiles[0], occurrences, results);
        }

        IReadOnlyList<IheSegmentPlacement>? governing = null;
        List<(ValidationResult Finding, string ProfileId)> stated = [];
        for (int i = 0; i < profiles.Count; i++)
        {
            List<ValidationResult> own = [];
            IReadOnlyList<IheSegmentPlacement>? placements = ValidateAgainstProfile(msg, profiles[i], occurrences, own);
            governing = i == 0 ? placements : governing;
            stated.AddRange(own.Select(f => (f, profiles[i].ProfileId)));
        }

        results.AddRange(stated
            .GroupBy(s => s.Finding)
            .Select(g => g.Key with
            {
                Detail = $"{g.Key.Detail} (stated by "
                    + $"{string.Join(", ", g.Select(s => s.ProfileId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))})",
            }));
        return governing;
    }

    /// <summary>
    /// Segment and field usage as the published profile states it. Only its position-independent claims are
    /// checked — see <see cref="IheMessageProfiles"/> for why, and for what that deliberately leaves out.
    /// </summary>
    /// <returns>
    /// Where the message matched the published structure, the placement of each segment, indexed by
    /// <see cref="ParsedMessage.OrderedSegments"/>; <c>null</c> where it did not and the name-keyed fallback ran.
    /// Returned rather than discarded because later rules need to know what this one already reported: a content
    /// module tightening a field the profile requires at that position would otherwise report it twice.
    /// <b>Shorter than the message where a local tail was set aside</b> — see <see cref="LocalTailStart"/> — so a
    /// reader indexing it bounds-checks, as <see cref="ProfileAlreadyRequires"/> does.
    /// </returns>
    private IReadOnlyList<IheSegmentPlacement>? ValidateAgainstProfile(
        ParsedMessage msg, IheMessageProfile profile, int[] occurrences, List<ValidationResult> results)
    {
        // A field pinned to a literal value by a stronger rule — the hand-sourced MSH pins, or this profile's own
        // constraints — is checked there, and its value set stands down. Decided here, for this profile and this
        // message, because what is pinned varies with both.
        // Only the constraint half is exercised, by the IPEC rows of
        // AFieldTheProfilesConstraintPinsIsNotAlsoJudgedByItsValueSet. No catalogued profile reaches the hand-pin
        // half on its own: every hand pin meeting a value-set binding is also one of the profile's constraint pins,
        // MSH-9 carries no binding, and a message of a type the profile does not define matches no profile. The
        // hand-pin half is a defence against a future profile whose hand pin has no constraint behind it, so a
        // mutation survivor here is that, not a missing test.
        bool valuePinnedElsewhere(string segment, int field)
            => IsPinnedByProfileRules(segment, field, msg.MsgType) || IsPinnedByProfileConstraints(profile, segment, field);
        // A segment required somewhere its enclosing groups are all required is missing regardless of how the
        // message is grouped, so this claim holds either way and is made before the structure is consulted.
        foreach (string segment in profile.RequiredSegments.Where(s => !msg.Segments.ContainsKey(s)).Order(StringComparer.Ordinal))
        {
            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileSegmentRequired, segment, null, null,
                $"Segment {segment} is required by the {profile.MessageType} profile."));
        }

        string[] ids = [.. msg.OrderedSegments.Select(s => s.Id)];
        int tailStart = LocalTailStart(profile, ids);
        if (profile.TryPlaceSegments(
                ids[..tailStart],
                out IReadOnlyList<IheSegmentPlacement> placements,
                out int unplacedIndex))
        {
            ProfileConformanceRules.ValidateByPosition(
                msg, profile, placements, occurrences, valuePinnedElsewhere, IsMessageTimestamp, results);
            if (tailStart < ids.Length)
            {
                results.Add(new ValidationResult(
                    msg.Index, Severity.Warning, ValidationRules.ProfileLocalSegment, ids[tailStart],
                    occurrences[tailStart], null,
                    $"{ids[tailStart]} is a locally defined segment the {profile.MessageType} profile does not place, "
                    + "so it was not checked against the profile; the segments before it were checked where they sit."));
            }

            return placements;
        }

        // Where a tail was set aside and the rest still failed, unplacedIndex is the index resolving the whole message
        // would have reported: matching is greedy, and a tail segment matches no position, so the attempt stops at
        // the same segment with the tail present or absent.
        // Said rather than merely done. The fallback below checks less than the positional path, so a message
        // that lands here gets a shorter report than one the structure accepted — which read as the cleaner
        // message. What is said depends on what the profile knows about the segment resolution stopped at, and
        // only one of the four cases is a verdict on the message.
        bool located = unplacedIndex >= 0 && unplacedIndex < msg.OrderedSegments.Count;
        string unplaced = located ? msg.OrderedSegments[unplacedIndex].Id : Hl7Segments.Msh;
        results.Add(UnresolvedStructureFinding(
            msg, profile, unplaced, located ? occurrences[unplacedIndex] : null));

        ProfileConformanceRules.ValidateByName(msg, profile, valuePinnedElsewhere, IsMessageTimestamp, results);
        return null;
    }

    /// <summary>
    /// Whether <paramref name="segmentId"/> is locally defined as far as <paramref name="profile"/> is concerned:
    /// Z-prefixed, and not a name its structure uses.
    /// </summary>
    /// <remarks>
    /// Both halves are needed. The prefix alone would excuse IHE PAM's <c>ZBE</c>, which the profile defines and
    /// positions. And the prefix rather than "not a standard segment", deliberately, even though
    /// <see cref="Hl7Definitions"/> could answer the second: this asks whether the segment was <em>meant</em> to be
    /// local, so that the structure standing down is expected. Asking the other question would extend that to a
    /// misspelt id — exactly the case that should still be reported, and which <c>Segment-Unknown</c> reports
    /// separately.
    /// </remarks>
    private static bool IsLocalTo(IheMessageProfile profile, string segmentId)
        => segmentId.StartsWith(Hl7Segments.LocalPrefix, StringComparison.Ordinal)
            && !profile.StructureSegments.Contains(segmentId);

    /// <summary>
    /// Where the run of segments local to <paramref name="profile"/> that ends the message begins — the length of
    /// <paramref name="ids"/> when it ends on anything else.
    /// </summary>
    /// <remarks>
    /// The tail is set aside before placement rather than forgiven after it. HL7 v2.6 §2.11.1 lets a site add
    /// Z-segments to an HL7 message, and appending them is the common form — but no published structure names
    /// one, so left in they make the whole message unplaceable, and every positional claim the profile makes about
    /// the segments it <em>does</em> describe goes unchecked for the sake of one it does not. Placing what precedes
    /// the tail gives those segments exactly the placement they would have with the tail removed, so this is not
    /// the partial assignment <see cref="IheMessageProfile.TryPlaceSegments"/> refuses: nothing the structure
    /// describes is left unplaced.
    /// <para>
    /// Only a <em>trailing</em> run. §2.11.3 lets a Z-segment sit inside a segment group too, and there the
    /// question of which group it belongs to is the one the matcher cannot answer. The first segment is never part
    /// of the tail: a message is not reduced to nothing.
    /// </para>
    /// </remarks>
    private static int LocalTailStart(IheMessageProfile profile, string[] ids)
    {
        int start = ids.Length;
        while (start > 1 && IsLocalTo(profile, ids[start - 1]))
        {
            start--;
        }

        return start;
    }

    /// <summary>
    /// What to report about the segment where resolution stopped, given what the profile says about that name.
    /// </summary>
    /// <remarks>
    /// Four cases, of which only the third is a verdict on the message:
    /// <list type="number">
    /// <item>
    /// <b>Locally defined and unknown to the structure</b> — HL7 reserves the <c>Z</c> prefix, so the message is
    /// conformant and the finding is about coverage. Both conditions are required: an <c>EVN</c> in an
    /// <c>ORU^R01</c> is not locally defined and does not belong there.
    /// </item>
    /// <item>
    /// <b>Unsupported wherever the profile places it</b> — <see cref="ProfileConformanceRules.ValidateByName"/> reports that as
    /// <see cref="ValidationRules.ProfileSegmentNotSupported"/>, an Error, and both facts are true of one
    /// defect. Positional claims supersede rather than stack here for the same reason they do elsewhere.
    /// </item>
    /// <item>
    /// <b>A name the structure does place, appearing where it cannot be accepted</b> — the ordering defect, and
    /// the only Error of the four. See <see cref="ValidationRules.ProfileSegmentOrder"/> for what makes that
    /// promotion safe and what it still does not claim.
    /// </item>
    /// <item>
    /// <b>Anything else</b> — a segment the structure never mentions and that is not locally defined. The
    /// profile is silent about it, so this stays a Warning: an export that under-models a segment is
    /// indistinguishable from a message carrying one it should not.
    /// </item>
    /// </list>
    /// </remarks>
    private static ValidationResult UnresolvedStructureFinding(
        ParsedMessage msg, IheMessageProfile profile, string unplaced, int? occurrence)
    {
        if (IsLocalTo(profile, unplaced))
        {
            return new ValidationResult(
                msg.Index, Severity.Warning, ValidationRules.ProfileLocalSegment, unplaced, occurrence, null,
                $"{unplaced} is a locally defined segment the {profile.MessageType} profile does not place, "
                + "so only the checks that hold wherever a segment sits were run.");
        }

        if (profile.StructureSegments.Contains(unplaced) && !profile.NotSupportedSegments.Contains(unplaced))
        {
            return new ValidationResult(
                msg.Index, Severity.Error, ValidationRules.ProfileSegmentOrder, unplaced, occurrence, null,
                $"The {profile.MessageType} profile places {unplaced} elsewhere in the message, so it cannot "
                + "appear here; only the checks that hold wherever a segment sits were run.");
        }

        return new ValidationResult(
            msg.Index, Severity.Warning, ValidationRules.ProfileStructureUnresolved, unplaced, occurrence, null,
            $"The {profile.MessageType} profile's structure does not place {unplaced} here, so only the "
            + "checks that hold wherever a segment sits were run.");
    }

    /// <summary>
    /// The fields an applied profile states a data type for, and so governs the contents of itself.
    /// </summary>
    /// <remarks>
    /// The profile walk descends into a field it types and judges both what its components must contain
    /// (<see cref="ValidationRules.ProfileFieldRequired"/>) and whether each value has that type's form
    /// (<see cref="ValidationRules.ProfileDataType"/>). A base rule reading HL7's own tables for the same field
    /// would name one defect twice — and would sometimes contradict the narrower claim, since the profile's
    /// definition is the authoritative one for a message claiming that profile.
    /// <para>
    /// Shared by both base rules that read into a field, and stating <em>any</em> data type is the condition
    /// rather than stating a composite one. A profile typing a field as a primitive leaves it with no components
    /// to require, so <see cref="BaseStandardRules.ValidateElementDefinitions"/> would have said nothing there anyway; a profile
    /// typing it at all is exactly what puts its value in <see cref="ValidationRules.ProfileDataType"/>'s hands.
    /// </para>
    /// <para>
    /// Gathered across every applied profile without choosing between them, the same way
    /// <see cref="ProfiledSegmentNames"/> does and for the same reason: the question is whether <em>some</em>
    /// applied profile speaks for the field, and picking a candidate here would report
    /// <see cref="ValidationRules.ProfileAmbiguous"/> a second time.
    /// </para>
    /// <para>
    /// Deliberately conservative, and in a way worth naming: this asks only whether a profile <em>states</em> a
    /// typed usage for the position, not whether the walk would have reached that particular placement. So it
    /// can stand down where the profile would in fact have said nothing. Erring toward silence is the direction
    /// this validator errs, and the alternative — reproducing the walk's placement resolution here — would put
    /// the same logic in two places for the two to drift apart.
    /// </para>
    /// </remarks>
    private IEnumerable<IheMessageProfile> AppliedProfilesFor(ParsedMessage msg)
        => Standard.Profiles
            .SelectMany(p => IheProfileCatalogue.WithRequired(p.ProfileId))
            .Distinct(StringComparer.Ordinal)
            .SelectMany(id => IheMessageProfiles.FindAll(id, msg.MsgType));

    /// <summary>
    /// The segment name each of a profile's definition ids governs, read from its published structure.
    /// </summary>
    /// <remarks>
    /// <b>The two field-usage dictionaries are keyed differently and mixing them up is silent.</b>
    /// <see cref="IheMessageProfile.FieldUsage"/> is keyed by segment <em>name</em>, and only for names mapping
    /// to exactly one definition; <see cref="IheMessageProfile.DefinitionFieldUsage"/> is keyed by
    /// <em>definition id</em> — <c>OBX_PCD</c>, not <c>OBX</c>. Reading the second as though it held names
    /// produces keys no message segment can ever match, so a stand-down built on it simply never fires, and
    /// nothing reports that it did not. The structure is what relates the two.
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
    /// Every field usage the applied profiles state, from both of a profile's usage dictionaries, each with the
    /// profile stating it and the segment name it governs.
    /// </summary>
    private IEnumerable<(IheMessageProfile Profile, string Segment, IheFieldUsage Usage)> StatedFieldUsages(
        ParsedMessage msg)
    {
        foreach (IheMessageProfile profile in AppliedProfilesFor(msg))
        {
            Dictionary<string, string> names = SegmentNamesByDefinition(profile);
            IEnumerable<KeyValuePair<string, IReadOnlyList<IheFieldUsage>>> stated =
                [.. profile.FieldUsage, .. profile.DefinitionFieldUsage];

            foreach ((string key, IReadOnlyList<IheFieldUsage> usages) in stated)
            {
                // A definition id resolves to the segment name it governs; a key that is already a name resolves
                // to itself. Without this the definition-keyed half contributes nothing at all.
                string segment = names.GetValueOrDefault(key, key);
                foreach (IheFieldUsage usage in usages)
                {
                    yield return (profile, segment, usage);
                }
            }
        }
    }

    private IReadOnlySet<(string Segment, int Position)> ProfiledFields(ParsedMessage msg)
    {
        HashSet<(string, int)> governed = [];
        foreach ((IheMessageProfile profile, string segment, IheFieldUsage usage) in StatedFieldUsages(msg))
        {
            if (usage.Datatype is string id && profile.Datatypes.ContainsKey(id))
            {
                // Upper-cased on both sides of this set rather than compared with a case-insensitive comparer,
                // because the key is a tuple: everything else reaching a segment by id here ignores case, and a
                // lower-cased id would otherwise slip the stand-down and be reported twice.
                governed.Add((segment.ToUpperInvariant(), usage.Position));
            }
        }

        return governed;
    }

    /// <summary>
    /// Whether this element is the message timestamp, which <see cref="ValidationRules.TsDataType"/> owns.
    /// </summary>
    /// <remarks>
    /// <b>Two paths reach it and only testing one looks correct.</b> Under v2.6 <c>MSH-7</c> is a bare
    /// <c>DTM</c>, so the field walk judges it; under v2.5.1 it is the composite <c>TS</c>, so the component
    /// walk reaches <c>MSH.7.1</c> instead. The dedicated rule already makes the same claim about the same value
    /// and makes it as an Error, so either path firing would say one thing twice.
    /// </remarks>
    private static bool IsMessageTimestamp(string segment, int position)
        => string.Equals(segment, Hl7Segments.Msh, StringComparison.OrdinalIgnoreCase)
            && position == MshDateTime;

    /// <summary>
    /// Whether a position is <c>MSH-9</c>, whose components other rules already own.
    /// </summary>
    /// <remarks>
    /// The same kind of exemption <see cref="IsMessageTimestamp"/> is, and for the same reason: reporting here
    /// would be a second rule for one defect. <c>MSH-9.3</c> is <see cref="ValidationRules.MshMessageStructure"/>'s
    /// subject, answered from <see cref="Hl7MessageStructures"/> — which is deliberately narrower than Table
    /// 0354 and returns <em>not claimed</em> for a structure nobody sourced, where the table would report it.
    /// <c>MSH-9.2</c>'s vocabulary is extended by every profile that defines a trigger event of its own, so the
    /// base table is the wrong authority: the publishers' own reference messages carry <c>R40</c>, <c>R45</c>,
    /// <c>J66</c> and <c>Z66</c>, none of which HL7 Table 0003 lists and all of which are conformant.
    /// </remarks>
    private static bool IsMessageType(string segment, int position)
        => string.Equals(segment, Hl7Segments.Msh, StringComparison.OrdinalIgnoreCase)
            && position == MshMessageType;

    /// <summary>
    /// Whether an applied profile states a <em>real</em> data type for <c>OBX-5</c>, rather than deferring.
    /// </summary>
    /// <remarks>
    /// The distinction <see cref="ValidationRules.ObxValueForm"/> turns on. Every imported profile types
    /// <c>OBX-5</c> as <c>var</c> — a placeholder with no components, which says "whatever <c>OBX-2</c> names"
    /// rather than making a claim of its own — and <see cref="ValidationRules.ProfileDataType"/> cannot fire on
    /// it, <c>var</c> being outside the judged allow-list by name. Treating that as a stand-down would leave the
    /// value unjudged by everything.
    /// <para>
    /// PCIM's <c>DEV-51</c> and <c>DEV-52</c> are the case on the other side: they give one <c>OBX-5</c>
    /// placement <c>CWE_PCD</c>, a real type the profile means, so the profile is speaking and this rule steps
    /// back. Read through <see cref="IheDatatype.Name"/> rather than the profile's own id, since that id is
    /// profile-specific — <c>CWE_PCD</c> is a <c>CWE</c> — and the placeholders are named the same way.
    /// </para>
    /// <para>
    /// Asked per position rather than per placement, so a profile typing <em>any</em> <c>OBX-5</c> for real
    /// silences all of them. Conservative in the direction this validator already errs, and PCIM is the only
    /// profile where the two differ.
    /// </para>
    /// </remarks>
    private bool ProfileStatesObservationValueType(ParsedMessage msg)
        => StatedFieldUsages(msg).Any(stated =>
            string.Equals(stated.Segment, Hl7Segments.Obx, StringComparison.OrdinalIgnoreCase)
            && stated.Usage.Position == ObservationValue
            && stated.Usage.Datatype is string id
            && stated.Profile.Datatypes.TryGetValue(id, out IheDatatype? datatype)
            && !PlaceholderDatatypes.Contains(datatype.Name));

    /// <summary>
    /// Every segment name the applied profiles' published structures mention, for this message's type.
    /// </summary>
    /// <remarks>
    /// Gathered without choosing between candidates and without reporting: this only asks whether *some* applied
    /// profile contemplates the id. <see cref="ApplicableProfiles"/> chooses between identifiable candidates and
    /// raises <see cref="ValidationRules.ProfileAmbiguous"/> when it cannot, which is the wrong question here and
    /// would report that ambiguity twice.
    /// </remarks>
    private IReadOnlySet<string> ProfiledSegmentNames(ParsedMessage msg)
        => AppliedProfilesFor(msg)
            .SelectMany(profile => profile.StructureSegments)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reports MSH-9.3 when it names a structure other than the one carrying this code and trigger event.
    /// </summary>
    /// <remarks>
    /// Three silences, each deliberate. A message type with no sourced structure is not second-guessed, matching
    /// what the required-segment rule does with an unknown type. An MSH-9 with no third component is not
    /// reported <em>here</em> — this rule's claim is that a structure code disagrees with the event, and a
    /// component that is absent disagrees with nothing. That the standard requires it at all is a different
    /// claim with a different source, the <c>MSG</c> component table, and
    /// <see cref="ValidationRules.ComponentRequired"/> is what reads it. An empty third component is the same non-claim
    /// written differently.
    /// </remarks>
    private void ValidateMessageStructureCode(ParsedMessage msg, List<ValidationResult> results)
    {
        string[] components = msg.MsgType.Split(msg.Encoding.Component);
        if (components.Length < 3 || components[2].Length == 0)
        {
            return;
        }

        string? expected = Hl7MessageStructures.MessageStructure(
            _tables, Standard.Version, Hl7MessageStructures.KeyOf(msg.MsgType, msg.Encoding.Component));
        if (expected is null || string.Equals(components[2], expected, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.MshMessageStructure, Hl7Segments.Msh, OnlyOccurrence, 9,
            $"MSH.9 names message structure '{components[2]}', but {components[0]}{msg.Encoding.Component}{components[1]} "
            + $"is carried by '{expected}'."));
    }

    /// <summary>
    /// Whether an applied profile already pins this field to a literal value, in which case the value set check
    /// would be the weaker of two overlapping rules.
    /// </summary>
    /// <remarks>
    /// Answered for a <em>message</em>, not for a profile: what a profile pins can vary between its transactions
    /// (see <see cref="MshPinsFor"/>), and a field left unpinned in one of them must fall through to its
    /// value-set binding rather than going unchecked.
    /// </remarks>
    private bool IsPinnedByProfileRules(string segment, int field, string msgType)
        => string.Equals(segment, Hl7Segments.Msh, StringComparison.Ordinal)
            && AppliedMshPins(msgType).Any(pinned => pinned.Any(v => v.Field == field));

    /// <summary>
    /// Which occurrence of its own segment id each entry of <see cref="ParsedMessage.OrderedSegments"/> is:
    /// 1-based and in document order, so the third OBX reads 3.
    /// </summary>
    /// <remarks>
    /// Computed once per message and handed to every walk that reports, rather than counted separately inside
    /// each. Two walks cross the ordered segments — the positional profile check and the observation containment
    /// check — and a counter kept privately in each is the version that eventually disagrees, which would put
    /// two findings about one segment under different numbers.
    /// </remarks>
    private static int[] SegmentOccurrences(ParsedMessage msg)
    {
        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        int[] occurrences = new int[msg.OrderedSegments.Count];

        for (int i = 0; i < occurrences.Length; i++)
        {
            seen.TryGetValue(msg.OrderedSegments[i].Id, out int previous);
            occurrences[i] = seen[msg.OrderedSegments[i].Id] = previous + 1;
        }

        return occurrences;
    }

    /// <summary>
    /// Whether a published profile pins this field to a literal value through one of its own constraints, in
    /// which case rules hand-sourced from the framework text and the field's value set are both the weaker claim.
    /// </summary>
    private static bool IsPinnedByProfileConstraints(IheMessageProfile? profile, string segment, int field)
        => profile is not null
            && ListFor(profile.Constraints, segment)
                .Any(c => IheConstraintEvaluator.FieldPosition(c.Assertion) == field);

    /// <summary>
    /// Whether the published profile already requires this field on <em>this occurrence</em> of the segment, in
    /// which case a content module tightening the same field would be the second report of one defect.
    /// </summary>
    /// <remarks>
    /// Keyed on the resolved placement rather than on "a profile covers this message", because what a profile
    /// requires varies by position: DEC and ACM each carry two OBX definitions, and only <c>OBX_PCD</c> — the one
    /// governing an observation group — marks OBX-3 and OBX-4 required. Answering per message would silence the
    /// module wherever a profile applied at all, including the two cases where it is the only rule left: a
    /// structure the matcher could not place (<paramref name="placements"/> is then null) and a message type no
    /// published profile covers.
    /// <para>
    /// Usage is resolved through <see cref="ProfileConformanceRules.ResolveUsage"/>, the same call <see cref="ProfileConformanceRules.ValidateByPosition"/> makes,
    /// so this cannot answer differently from what was actually reported — a conditional usage that resolves to
    /// required must silence the module, and one that resolves otherwise must not. Running it a second time for
    /// these segments is deliberate: it is a few OBX rows inside a waveform group, and deriving the answer from
    /// the same computation is worth more than caching it.
    /// </para>
    /// </remarks>
    private static bool ProfileAlreadyRequires(
        IheMessageProfile? profile, IReadOnlyList<IheSegmentPlacement>? placements, int occurrence,
        string segment, string[] fields, int position, EncodingChars encoding)
    {
        if (profile is null || placements is null || occurrence >= placements.Count)
        {
            return false;
        }

        IheSegmentPlacement placement = placements[occurrence];
        if (!profile.DefinitionFieldUsage.TryGetValue(placement.SegmentRef, out IReadOnlyList<IheFieldUsage>? usage))
        {
            return false;
        }

        return ProfileConformanceRules.ResolveUsage(
                usage, ListFor(profile.DefinitionPredicates, placement.SegmentRef), segment, fields, encoding)
            .Any(f => f.Position == position && string.Equals(f.Usage, RequiredUsage, StringComparison.Ordinal));
    }

    /// <summary>
    /// Reports MSH fields whose value is outside the set a profile permits. An empty field is left to the
    /// required-field rule, so a profile that both requires and pins a field reports one defect rather than two.
    /// A field the published profile pins itself is left to that constraint, for the same reason.
    /// </summary>
    private static void ValidatePinnedMshValues(
        ParsedMessage msg, string[] msh, (int Field, string[] Allowed)[] pinned, IReadOnlyList<IheMessageProfile> profiles,
        List<ValidationResult> results)
    {
        foreach ((int field, string[] allowed) in pinned)
        {
            if (profiles.Any(p => IsPinnedByProfileConstraints(p, Hl7Segments.Msh, field)))
            {
                continue;
            }

            string actual = field < msh.Length ? msh[field] : string.Empty;
            if (string.IsNullOrEmpty(actual) || allowed.Contains(actual, StringComparer.Ordinal))
            {
                continue;
            }

            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.MshFieldValue, Hl7Segments.Msh, OnlyOccurrence, field,
                $"MSH.{field} is '{actual}', but the applied profile requires {string.Join(" or ", allowed.Select(a => $"'{a}'"))}."));
        }
    }

    /// <summary>
    /// Whether the selected version types MSH-7 as the composite TS — <c>&lt;Time (DTM)&gt; ^ &lt;Degree of
    /// Precision (ID)&gt;</c>, v2.5 §2.A.77 — rather than the primitive DTM that v2.6 §2.14.9.7 uses. Under TS a
    /// second component is part of the data type and only the first component carries the timestamp; under DTM a
    /// component separator is itself the defect.
    /// </summary>
    private bool Msh7IsComposite
        => Standard.Version is Hl7Version.V251;

    /// <summary>
    /// Creates a validator reading <paramref name="tables"/> in place of the process's own HL7 tables.
    /// </summary>
    /// <param name="standard">The conformance target, or null for <see cref="Hl7Standard.Default"/>.</param>
    /// <param name="tables">The HL7 tables the base-standard rules read.</param>
    internal Hl7Validator(Hl7Standard? standard, Hl7Definitions tables)
    {
        _tables = tables;
        Standard = standard ?? Hl7Standard.Default;
        _mshPinningProfiles =
        [
            .. IheProfileCatalogue.Known
                .Select(p => p.Id)
                .Where(id => MshPinsByProfile.ContainsKey(id) && Standard.Applies(id)),
        ];
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates a validator for a conformance target. Rules key off <paramref name="standard"/> — today the MSH
    /// required-field set branches on whether the IHE ITI common profile is applied; version- and
    /// profile-specific rules extend from the same seam. Defaults to <see cref="Hl7Standard.Default"/>.
    /// </summary>
    public Hl7Validator(Hl7Standard? standard = null)
        : this(standard, Hl7Definitions.Default)
    {
    }

    /// <summary>
    /// The conformance target these checks are run against.
    /// </summary>
    public Hl7Standard Standard { get; }

    public IReadOnlyList<ValidationResult> Validate(ParsedMessage msg)
    {
        List<ValidationResult> results = [];
        string[]? msh = msg.Segment(Hl7Segments.Msh);

        if (msh is null)
        {
            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.MshRequired, Hl7Segments.Msh, null, null, "Message has no MSH segment."));
            return results;
        }

        // A published conformance profile, where one covers this message, is the authority on segment and field
        // usage; the hand-sourced usage rules below stand down so a defect is reported once, not twice.
        IReadOnlyList<IheMessageProfile> profiles = ApplicableProfiles(msg, msh, results);

        // The rules below that tie a finding to a resolved placement read one profile's walk, and it is the first —
        // the identified profile wherever there is one. They are PCD rules, and PCD profiles all publish an
        // identifier, so at most one of them is ever applicable.
        IheMessageProfile? profile = profiles.Count > 0 ? profiles[0] : null;

        // Which OBX this is, and so on — derived once so the two walks below cannot number one segment two ways.
        int[] occurrences = SegmentOccurrences(msg);

        IReadOnlyList<IheSegmentPlacement>? placements = null;
        if (profile is not null)
        {
            placements = ValidateAgainstProfiles(msg, profiles, occurrences, results);
        }

        // Rule 1: required MSH fields must be present. The base set is widened by whichever profiles are applied —
        // the ITI common layer raises the routing fields MSH-3..6 to R+, the PCD common layer instead requires
        // MSH-3 and the acknowledgement fields MSH-15/16. See RequiredMshFields for why the two differ.
        foreach (int f in profile is null ? RequiredMshFields() : [])
        {
            bool present = f < msh.Length && !string.IsNullOrEmpty(msh[f]);
            if (!present)
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.MshRequired, Hl7Segments.Msh, OnlyOccurrence, f, $"MSH.{f} is missing or empty."));
            }
        }

        // Rule 1b: fields an applied profile marks "not supported" must be left unvalued. This is the inverse of
        // the rule above — presence, not absence, is the defect — and only a profile can introduce it.
        foreach (int f in profile is null ? UnsupportedMshFields() : [])
        {
            if (f < msh.Length && !string.IsNullOrEmpty(msh[f]))
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.MshNotSupported, Hl7Segments.Msh, OnlyOccurrence, f,
                    $"MSH.{f} is not supported by the applied profile and must not be valued."));
            }
        }

        // Rule 2: encoding characters.
        string encodingCharacters = msh.Length > 2 ? msh[2] : string.Empty;
        if (encodingCharacters != "^~\\&")
        {
            results.Add(new ValidationResult(msg.Index, Severity.Warning, ValidationRules.EncodingChars, Hl7Segments.Msh, OnlyOccurrence, 2,
                $"MSH.2 encoding characters '{encodingCharacters}' differ from the recommended '^~\\&'."));
        }

        // Rule 5: MSH-7 must be a valid datetime if present. Which data type that is depends on the version —
        // see Msh7IsComposite. Taking component 1 under TS mirrors what Hl7Parser.Parse already does when it
        // reads the message timestamp; the parser stays version-agnostic and lenient, and conformance is judged
        // here.
        string? msh7 = msh.Length > 7 ? msh[7] : null;
        if (!string.IsNullOrEmpty(msh7))
        {
            string[] components = msh7.Split(msg.Encoding.Component);
            if (!Msh7IsComposite && components.Length > 1)
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.TsDataType, Hl7Segments.Msh, OnlyOccurrence, 7,
                    $"MSH.7 '{msh7}' has components, but HL7 {Standard.VersionWireValue} types it as a plain datetime."));
            }
            else if (Hl7Parser.ParseTs(components[0]) is null)
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.TsDataType, Hl7Segments.Msh, OnlyOccurrence, 7,
                    $"MSH.7 '{msh7}' is not a valid HL7 datetime."));
            }
        }

        // Rule 6: field length — every field, against the maximum its own version's attribute table states.
        BaseStandardRules.ValidateFieldLengths(msg, _tables, Standard.Version, results);

        // Rule 6a: every segment id is one this version defines, or one the Z range reserves for local use. A segment
        // an applied profile's structure names is the profile's to speak for, which is what stands this down for the
        // PRT that PCIM imports from a later edition.
        IReadOnlySet<string> profiledSegments = ProfiledSegmentNames(msg);
        BaseStandardRules.ValidateSegmentIds(msg, _tables, Standard.Version, profiledSegments.Contains, results);

        // Rule 6b: MSH-9.3 must name the structure that carries this code and trigger event. Skipped where a
        // profile pins MSH-9, which states the same fact about the whole field and would report it a second time.
        if (!IsPinnedByProfileRules(Hl7Segments.Msh, 9, msg.MsgType))
        {
            ValidateMessageStructureCode(msg, results);
        }

        // Rule 6c: a field repeats only where its own version's attribute table says it may.
        BaseStandardRules.ValidateFieldRepetitions(msg, _tables, Standard.Version, results);

        // Rules 6d and 6e, in one walk: a valued composite carries every component its own version's data type
        // table requires, and every value has the form of the type that version states for it.
        // Two stand-downs, both decided here: a field an applied profile types is the profile's walk to judge, and
        // the message timestamp is TS-DataType's. Upper-cased on the way in rather than compared with a
        // case-insensitive comparer, because ProfiledFields is keyed by a tuple — and a lower-cased id would
        // otherwise slip the stand-down and be reported twice. MSH-9's components are other rules' to judge too.
        IReadOnlySet<(string Segment, int Position)> profiledFields = ProfiledFields(msg);
        BaseStandardRules.ValidateElementDefinitions(
            msg, _tables, Standard.Version,
            (id, position) => profiledFields.Contains((id.ToUpperInvariant(), position)) || IsMessageTimestamp(id, position),
            IsMessageType, results);

        // Rule 6f: an observation value has the form its own OBX-2 declares. Separate from the walk above
        // because no attribute table types OBX-5 — that is what OBX-2 is for. Skipped where an applied profile
        // types OBX-5 for real rather than deferring to OBX-2, since the profile is then speaking for the value.
        if (!ProfileStatesObservationValueType(msg))
        {
            BaseStandardRules.ValidateObservationValues(msg, _tables, Standard.Version, results);
        }

        // Rule 1c: fields an applied profile pins to a set of permitted values. Distinct from the presence rule
        // above — the field is there, but says the wrong thing, which a presence check cannot catch.
        foreach ((int Field, string[] Allowed)[] pinned in AppliedMshPins(msg.MsgType))
        {
            ValidatePinnedMshValues(msg, msh, pinned, profiles, results);
        }

        if (Standard.Applies(IheProfileCatalogue.PcdDec))
        {
            // Rule 1d: segments DEC's transaction does not support must not appear at all. Superseded by the
            // profile's fuller list when one covers the message.
            foreach (string segment in profile is null ? DecUnsupportedSegments : [])
            {
                if (msg.Segments.ContainsKey(segment))
                {
                    results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.SegmentNotSupported, segment, null, null,
                        $"Segment {segment} is not supported by the applied profile and must not be present."));
                }
            }
        }

        // Rule 7: the observation rules that need document order — the OBX containment tree (App B.8.3), whose
        // sub-ids must be unique *within the scope of an OBR*, plus the per-observation profile and content
        // module rules. Every rule above looks at MSH or mere segment presence; these walk the segments in order.
        if (Standard.Applies(IheProfileCatalogue.PcdCommon))
        {
            // App B.8.6 constrains the result status of a Report Alert only — not of its sibling transaction, Report
            // Alert Status. A profile can define several transactions, so a rule may be narrower than the profile.
            bool isReportAlert = Standard.Applies(IheProfileCatalogue.PcdAcm)
                && string.Equals(msg.MsgType, ReportAlertMessageType, StringComparison.Ordinal);

            PcdObservationRules.Validate(
                msg, occurrences, Standard.AppliesModule(IheContentModuleCatalogue.Wcm), isReportAlert,
                (position, fields, field) => ProfileAlreadyRequires(
                    profile, placements, position, Hl7Segments.Obx, fields, field, msg.Encoding),
                results);
        }

        // Rules 3 & 4: known message type required segments (and presence-before-... is approximated by presence).
        // The map is shared with the generator (Hl7MessageStructures) so what we require is what it emits.
        // Also superseded by the profile, which states required segments for this exact message type.
        // Keyed on CODE^EVENT read with the message's own component separator, never on MSH-9 verbatim: a message
        // naming its structure (ADT^A01^ADT_A01, or the ACK^R01^ACK our own AckBuilder emits) matched nothing and
        // went unchecked, so the more conformant the message the less of it was validated.
        IReadOnlyList<string>? required = profile is null
            ? Hl7MessageStructures.RequiredSegments(Hl7MessageStructures.KeyOf(msg.MsgType, msg.Encoding.Component))
            : null;
        if (required is not null)
        {
            // Counted rather than tested for presence: a structure that names a segment twice — the two patients
            // of a link — is not satisfied by one.
            foreach (IGrouping<string, string> segment in required.GroupBy(s => s, StringComparer.Ordinal))
            {
                int wanted = segment.Count();
                int carried = msg.Segments.GetValueOrDefault(segment.Key)?.Count ?? 0;
                if (carried >= wanted)
                {
                    continue;
                }

                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.RequiredSegment, segment.Key, null, null,
                    wanted == 1
                        ? $"Message type {msg.MsgType} requires a {segment.Key} segment."
                        : $"Message type {msg.MsgType} requires {wanted} {segment.Key} segments but carries {carried}."));
            }
        }

        return results;
    }

    public IReadOnlyList<ValidationResult> Validate(IEnumerable<ParsedMessage> messages)
    {
        List<ValidationResult> all = [];
        foreach (ParsedMessage m in messages)
        {
            all.AddRange(Validate(m));
        }

        return all;
    }

    #endregion
}
