namespace SynapticLens.Conformance.Tests.Common;

/// <summary>
/// The authority a conformance requirement traces to: the standards document, the precise citation within it,
/// and — where the document is publicly readable — a URL. A requirement that rests on our own behaviour rather
/// than an external mandate says so explicitly via <see cref="InternalDesign"/>, so the catalogue can never
/// dress a design decision as standards conformance. That distinction is the whole point of the field: "we
/// chose this" and "the standard requires this" are different claims and must not look alike.
/// </summary>
/// <remarks>
/// <b>Which suite a guarantee belongs in</b>, decided once so it is not re-argued per change. Ask in order:
/// <list type="number">
/// <item>
/// <b>Does an external document state the fact?</b> Then it is a conformance requirement, sourced to that
/// document — <em>even where the severity or the reporting style is ours</em>. "HL7 defines these codes; we
/// warn rather than reject" is still a requirement about an external fact, and tagging it
/// <see cref="InternalDesign"/> is the same misrepresentation as the reverse, running the other way.
/// </item>
/// <item>
/// <b>Is it what a conformance certifier would test?</b> Message structure, vocabulary, acknowledgement
/// semantics, framing on the wire — these stay, even where our own policy fills a gap the standard leaves
/// open. The nomenclature pairings are the type case: the framework requires the terms and says nothing about
/// which unit belongs with which metric, but the subject matter is squarely vocabulary conformance.
/// </item>
/// <item>
/// <b>Otherwise it is a contract with our own consumers, or a quality of our own engine</b> — our rule ids,
/// our warning codes, replay fidelity, statistical analysis. Nobody outside this repo mandates them, so they
/// belong in a unit suite. Keeping them here inflates the evidence behind a compliance claim with things no
/// standard asked for.
/// </item>
/// </list>
/// </remarks>
public sealed record RequirementSource(string Authority, string Citation, string? Url)
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Authority name for a requirement that is our design decision, not an external standard.
    /// </summary>
    public const string InternalAuthority = "SynapticLens design";

    /// <summary>
    /// The known authorities. A requirement citing anything outside this set fails the suite rule, so a
    /// plausible-looking but invented reference (a wrong version, a fictional appendix) cannot slip in.
    /// </summary>
    public static readonly IReadOnlySet<string> KnownAuthorities =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "IHE ITI TF-2",
            "IHE ITI TF-2x",
            "IHE DEV TF-2",
            "IHE PCD WCM Supplement",
            "NIST DEV/PCD test tool",
            "IHE HL7 v2 conformance profile",
            "HL7 v2.5",
            "HL7 v2.5.1",
            "HL7 v2.6",
            "HL7 MLLP R1",
            InternalAuthority,
        };

    /// <summary>
    /// Not an external requirement — a SynapticLens design decision, and a candidate for a unit suite.
    /// </summary>
    public static readonly RequirementSource InternalDesign =
        new(InternalAuthority, "internal design decision — not an external mandate", null);

    /// <summary>
    /// IHE IT Infrastructure Technical Framework, Volume 2x, Appendix C. Public HTML, no registration.
    /// </summary>
    public static RequirementSource Ihe(string citation)
        => new("IHE ITI TF-2x", citation, "https://profiles.ihe.net/ITI/TF/Volume2/ch-C.html");

    /// <summary>
    /// The HL7 v2 conformance profiles IHE publishes as Gazelle test content, which IHE's own validator judges
    /// Connectathon messages with. Public git repository, no registration; Apache-2.0 per file.
    /// </summary>
    /// <remarks>
    /// A separate authority from <see cref="IheIti"/> deliberately: the Technical Framework is the prose an
    /// integrator quotes, and these are machine-readable artefacts that occasionally say something the prose does
    /// not — or contradict their own sample messages. A requirement sourced here claims what the profile states,
    /// and nothing about the framework text.
    /// </remarks>
    /// <param name="citation">The actor, transaction and message whose profile states the requirement.</param>
    public static RequirementSource IheGazelle(string citation)
        => new("IHE HL7 v2 conformance profile", citation,
            "https://gitlab.inria.fr/gazelle/test-content/gazelle-hl7v2-validator-resources");

    /// <summary>
    /// IHE IT Infrastructure Technical Framework, Volume 2 (Transactions), cited at one transaction's page. Published
    /// as HTML since Revision 17; public, no registration.
    /// </summary>
    /// <param name="citation">The revision and the sections within the transaction.</param>
    /// <param name="page">The transaction's page under Volume 2, e.g. <c>ITI-21.html</c>.</param>
    public static RequirementSource IheIti(string citation, string page)
        => new("IHE ITI TF-2", citation, $"https://profiles.ihe.net/ITI/TF/Volume2/{page}");

    /// <summary>
    /// IHE Devices Technical Framework, Volume 2 (Transactions), Revision 10.0 Final Text 2024-11-04. Public PDF,
    /// no registration.
    /// </summary>
    /// <remarks>
    /// Supersedes PCD TF Rev 9.0 (Final Text 2019-12-12) — Patient Care Devices is now a Program of the Devices
    /// domain. A <c>Pcd</c> factory pointing at Rev 9.0 stood beside this one while the two coexisted, on the
    /// rule that a requirement moved here only once its own text had been re-read. Every one now has, so that
    /// factory is **deleted rather than left unused**: with no way to name Rev 9.0, no requirement can drift back
    /// to citing it, which is a stronger guarantee than a test and costs nothing to maintain.
    /// </remarks>
    public static RequirementSource Dev(string citation)
        => new("IHE DEV TF-2", citation, "https://www.ihe.net/uploadedFiles/Documents/DEV/IHE_DEV_TF_Vol2.pdf");

    /// <summary>
    /// The NIST DEV/PCD test tool's published conformance artefacts — profiles, value set bindings and
    /// constraints — which this build imports and validates against. Public, no registration.
    /// </summary>
    /// <remarks>
    /// A separate authority from the Technical Framework, not a flavour of it. These are machine-readable
    /// artefacts with their own release identity: each carries a <c>revision</c> of its own (every one embedded
    /// here reads "PCD Revision 10.0 2025") and a provenance file recording the SHA-256 it was imported from.
    /// Eleven requirements were filed under the framework while citing these, which pointed a reader at a PDF
    /// that does not contain the constraint they name.
    /// </remarks>
    public static RequirementSource Nist(string citation)
        => new("NIST DEV/PCD test tool", citation, "https://ihe-pcd.nist.gov/pcdtool/#/doc");

    /// <summary>
    /// The IHE PCD Waveform Content Module supplement, Revision 1.3 (Trial Implementation). Public PDF, no
    /// registration.
    /// </summary>
    /// <remarks>
    /// Also its own authority: the Technical Framework defers to this supplement rather than incorporating it,
    /// which is why the module still carries a Trial Implementation revision of its own
    /// (<c>IheContentModuleCatalogue</c>) while the profiles hosting it cite a Final Text one.
    /// </remarks>
    public static RequirementSource Wcm(string citation)
        => new(
            "IHE PCD WCM Supplement",
            citation,
            "https://www.ihe.net/uploadedFiles/Documents/PCD/IHE_PCD_Suppl_WCM.pdf");

    /// <summary>
    /// HL7 v2.5 base standard. Free under a no-cost licence that requires registration and forbids
    /// redistribution, so we cite the section and paraphrase — never paste the text. <paramref name="url"/> is
    /// supplied only for sections available on a public mirror (Chapter 2); it is null otherwise.
    /// </summary>
    public static RequirementSource Hl7V25(string citation, string? url = null)
        => new("HL7 v2.5", citation, url);

    /// <summary>
    /// HL7 v2.5.1 base standard — the errata edition of v2.5, and a separate published document. Same licence
    /// position as <see cref="Hl7V25"/>: cite and paraphrase, never paste.
    /// </summary>
    /// <remarks>
    /// <paramref name="url"/> defaults to null and there is no mirror to supply: the public mirror the other two
    /// use covers v2.5's Chapter 2 only. That is also why the Chapter 2 requirements **stay** on
    /// <see cref="Hl7V25"/> rather than moving here — they were read in that edition, against a document a
    /// stakeholder can open, and re-citing them would claim a verification nobody performed.
    /// <para>
    /// Used where the fact was read in the v2.5.1 document specifically. The message-structure map is the case:
    /// five of its eleven entries could not be sourced at all until that edition was obtained, and a
    /// <see cref="RequirementSource"/> names one authority, so the requirement cites one edition for all eleven
    /// rather than splitting one rule across two rows of the traceability matrix. The six older entries were
    /// re-verified there at unchanged section numbers before the citation moved.
    /// </para>
    /// </remarks>
    public static RequirementSource Hl7V251(string citation, string? url = null)
        => new("HL7 v2.5.1", citation, url);

    /// <summary>
    /// HL7 v2.6 base standard. Same licence position as <see cref="Hl7V25"/> — cite and paraphrase, never paste —
    /// and the same public mirror covers Chapter 2, so <paramref name="url"/> is supplied for those sections only.
    /// </summary>
    public static RequirementSource Hl7V26(string citation, string? url = null)
        => new("HL7 v2.6", citation, url);

    /// <summary>
    /// HL7 Transport Specification: MLLP, Release 1. Public PDF on the HL7 document centre.
    /// </summary>
    public static RequirementSource Mllp(string citation)
        => new(
            "HL7 MLLP R1",
            citation,
            "https://www.hl7.org/documentcenter/public/wg/inm/mllp_transport_specification.PDF");

    /// <summary>
    /// Whether this cites an outside standard (as opposed to declaring an internal design decision).
    /// </summary>
    public bool IsExternal
        => Authority != InternalAuthority;

    #endregion
}
