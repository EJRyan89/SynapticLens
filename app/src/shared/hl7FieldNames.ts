import type { Hl7Version } from '../settings/settingsContext.js'

/**
 * Short, human-readable names for HL7 field positions, which caption the field rows in the message viewer.
 *
 * **Sourcing.** These are **paraphrased short labels written for this app**, cited to the section that defines
 * each segment. They are captions in the app's own voice — sentence case, shorter, and worded for a column
 * header — not the standard's element names. That distinction is the point: `RequirementSource.Hl7V251` records
 * that HL7's no-cost licence permits implementing but not incorporating its material. It is enforced rather
 * than asked for: `hl7FieldNames.test.ts` fails a caption whose interior words are Title Case, which is the
 * shape a pasted attribute-table column has and a written caption does not.
 *
 * **This is not the same data as `Hl7Definitions`.** The backend embeds the standard's own attribute tables
 * (see `standards/README.md` for the licence position on that), which carry the published element names. These
 * captions stay hand-written, so the two are not two copies of one fact: one is reference data the validator
 * reasons over, the other is UI text. Deriving these from those would also render the extraction's artefacts —
 * v2.5.1's `ERR-10` reads `Override Ty ep`, `OBR-48` carries a trailing full stop, and OBR's attribute table
 * keeps its `+` and `*` footnote markers inside the element name.
 *
 * **Coverage is complete for the segments named, and the segments named are a curated set.** `KNOWN_SEGMENTS`
 * holds the segments this toolbox's own message types touch — the twelve it generates and validates, plus the
 * ones the embedded IHE PCD profiles reference, `NTE` foremost among them at 23 non-excluded occurrences across
 * the five profiles. Within a named segment there are no gaps: every position that edition defines is
 * captioned, bar the two kinds that have nothing to caption — **withdrawn** positions (`MSA-5`, in both
 * editions) and **reserved** ones (v2.5.1's `OBX-20`–`22`, held for harmonisation with v2.6). Both exclusions
 * and the completeness itself are gated against the imported resources, so this cannot quietly decay back into
 * a partial subset the way it did before. A segment outside the set gets no captions at all — silence is
 * correct, a guessed name would not be.
 *
 * **Keyed on segment id + field number, never on a formatted path** (`'MSH.4'`): field paths render as dot *or*
 * dash depending on the user's `hl7.fieldPathNotation`, and baking one notation into reference data would tie
 * this table to a display choice it has nothing to do with. `hl7FieldPath.ts` remains the only place a field path
 * is formatted for the UI.
 */

/**
 * The segments this dictionary captions, in chapter order.
 *
 * **Related to the backend's `Hl7Segments` but deliberately not equal to it.** That enum names the segment ids
 * the *engine* addresses; this names the ones the *viewer* can describe. Neither is a subset of the other —
 * `Hl7Segments` has no `NTE`, and this has no `PD1` — so a test pinning them together would be pinning two
 * different questions to one answer.
 */
export const KNOWN_SEGMENTS = [
  'MSH',
  'MSA',
  'SFT',
  'ERR',
  'DSC',
  'UAC',
  'NTE',
  'EVN',
  'PID',
  'PV1',
  'AL1',
  'MRG',
  'ORC',
  'OBR',
  'OBX',
  'CTI',
  'TXA',
  'CTD',
  'QPD',
  'QID',
  'RCP',
] as const

/** Field captions for HL7 v2.5.1, by segment id then 1-based field number. */
export const V251_FIELD_NAMES: Record<string, Record<number, string>> = {
  // Message header — HL7 v2.5.1 ch. 2 §2.15.9. MSH-1 is the field separator itself; see splitSegmentFields.
  MSH: {
    1: 'Field separator',
    2: 'Encoding characters',
    3: 'Sending application',
    4: 'Sending facility',
    5: 'Receiving application',
    6: 'Receiving facility',
    7: 'Message date and time',
    8: 'Security',
    9: 'Message type',
    10: 'Message control ID',
    11: 'Processing ID',
    12: 'Version ID',
    13: 'Sequence number',
    14: 'Continuation pointer',
    15: 'Accept acknowledgement type',
    16: 'Application acknowledgement type',
    17: 'Country code',
    18: 'Character set',
    19: 'Principal language of message',
    20: 'Alternate character set handling scheme',
    21: 'Message profile identifier',
  },

  // Message acknowledgement — ch. 2 §2.15.8. MSA-5 is withdrawn and so has no caption, in either edition.
  MSA: {
    1: 'Acknowledgement code',
    2: 'Message control ID',
    3: 'Text message',
    4: 'Expected sequence number',
    6: 'Error condition',
  },

  // Software segment — ch. 2 §2.15.12. Carried because IHE PCD profiles name it, not because we emit it.
  SFT: {
    1: 'Software vendor organization',
    2: 'Software certified version or release number',
    3: 'Software product name',
    4: 'Software binary ID',
    5: 'Software product information',
    6: 'Software install date',
  },

  // Error — ch. 2 §2.15.5. What an ACK carries when it rejects.
  ERR: {
    1: 'Error code and location',
    2: 'Error location',
    3: 'HL7 error code',
    4: 'Severity',
    5: 'Application error code',
    6: 'Application error parameter',
    7: 'Diagnostic information',
    8: 'User message',
    9: 'Inform person indicator',
    10: 'Override type',
    11: 'Override reason code',
    12: 'Help desk contact point',
  },

  // Continuation pointer — ch. 2 §2.15.4.
  DSC: {
    1: 'Continuation pointer',
    2: 'Continuation style',
  },

  // Notes and comments — ch. 2 §2.15.10. The most-referenced segment across the embedded PCD profiles.
  NTE: {
    1: 'Set ID',
    2: 'Source of comment',
    3: 'Comment',
    4: 'Comment type',
  },

  // Event type — ch. 3 §3.4.1.
  EVN: {
    1: 'Event type code',
    2: 'Recorded date and time',
    3: 'Planned event date and time',
    4: 'Event reason code',
    5: 'Operator ID',
    6: 'Event occurred',
    7: 'Event facility',
  },

  // Patient identification — ch. 3 §3.4.2.
  PID: {
    1: 'Set ID',
    2: 'Legacy patient ID',
    3: 'Patient identifier list',
    4: 'Alternate patient ID',
    5: 'Patient name',
    6: "Mother's maiden name",
    7: 'Date and time of birth',
    8: 'Administrative sex',
    9: 'Patient alias',
    10: 'Race',
    11: 'Patient address',
    12: 'County code',
    13: 'Home phone number',
    14: 'Business phone number',
    15: 'Primary language',
    16: 'Marital status',
    17: 'Religion',
    18: 'Patient account number',
    19: 'Patient social security number',
    20: "Patient driver's licence number",
    21: "Mother's identifier",
    22: 'Ethnic group',
    23: 'Birth place',
    24: 'Multiple birth indicator',
    25: 'Birth order',
    26: 'Citizenship',
    27: 'Veterans military status',
    28: 'Nationality',
    29: 'Patient death date and time',
    30: 'Patient death indicator',
    31: 'Identity unknown indicator',
    32: 'Identity reliability code',
    33: 'Last update date and time',
    34: 'Last update facility',
    35: 'Species code',
    36: 'Breed code',
    37: 'Strain',
    38: 'Production class code',
    39: 'Tribal citizenship',
  },

  // Patient visit — ch. 3 §3.4.3.
  PV1: {
    1: 'Set ID',
    2: 'Patient class',
    3: 'Assigned patient location',
    4: 'Admission type',
    5: 'Preadmit number',
    6: 'Prior patient location',
    7: 'Attending doctor',
    8: 'Referring doctor',
    9: 'Consulting doctor',
    10: 'Hospital service',
    11: 'Temporary location',
    12: 'Preadmit test indicator',
    13: 'Readmission indicator',
    14: 'Admit source',
    15: 'Ambulatory status',
    16: 'VIP indicator',
    17: 'Admitting doctor',
    18: 'Patient type',
    19: 'Visit number',
    20: 'Financial class',
    21: 'Charge price indicator',
    22: 'Courtesy code',
    23: 'Credit rating',
    24: 'Contract code',
    25: 'Contract effective date',
    26: 'Contract amount',
    27: 'Contract period',
    28: 'Interest code',
    29: 'Transfer to bad debt code',
    30: 'Transfer to bad debt date',
    31: 'Bad debt agency code',
    32: 'Bad debt transfer amount',
    33: 'Bad debt recovery amount',
    34: 'Delete account indicator',
    35: 'Delete account date',
    36: 'Discharge disposition',
    37: 'Discharged to location',
    38: 'Diet type',
    39: 'Servicing facility',
    40: 'Bed status',
    41: 'Account status',
    42: 'Pending location',
    43: 'Prior temporary location',
    44: 'Admit date and time',
    45: 'Discharge date and time',
    46: 'Current patient balance',
    47: 'Total charges',
    48: 'Total adjustments',
    49: 'Total payments',
    50: 'Alternate visit ID',
    51: 'Visit indicator',
    52: 'Other healthcare provider',
  },

  // Patient allergy information — ch. 3 §3.4.6.
  AL1: {
    1: 'Set ID',
    2: 'Allergen type code',
    3: 'Allergen code or description',
    4: 'Allergy severity code',
    5: 'Allergy reaction code',
    6: 'Identification date',
  },

  // Merge patient information — ch. 3 §3.4.9.
  MRG: {
    1: 'Prior patient identifier list',
    2: 'Prior alternate patient ID',
    3: 'Prior patient account number',
    4: 'Prior patient ID',
    5: 'Prior visit number',
    6: 'Prior alternate visit ID',
    7: 'Prior patient name',
  },

  // Common order — ch. 4 §4.5.1.
  ORC: {
    1: 'Order control',
    2: 'Placer order number',
    3: 'Filler order number',
    4: 'Placer group number',
    5: 'Order status',
    6: 'Response flag',
    7: 'Quantity and timing',
    8: 'Parent order',
    9: 'Transaction date and time',
    10: 'Entered by',
    11: 'Verified by',
    12: 'Ordering provider',
    13: "Enterer's location",
    14: 'Call back phone number',
    15: 'Order effective date and time',
    16: 'Order control code reason',
    17: 'Entering organization',
    18: 'Entering device',
    19: 'Action by',
    20: 'Advanced beneficiary notice code',
    21: 'Ordering facility name',
    22: 'Ordering facility address',
    23: 'Ordering facility phone number',
    24: 'Ordering provider address',
    25: 'Order status modifier',
    26: 'Advanced beneficiary notice override reason',
    27: "Filler's expected availability date and time",
    28: 'Confidentiality code',
    29: 'Order type',
    30: 'Enterer authorization mode',
    31: 'Parent universal service identifier',
  },

  // Observation request — ch. 4 §4.5.3.
  OBR: {
    1: 'Set ID',
    2: 'Placer order number',
    3: 'Filler order number',
    4: 'Universal service identifier',
    5: 'Priority',
    6: 'Requested date and time',
    7: 'Observation date and time',
    8: 'Observation end date and time',
    9: 'Collection volume',
    10: 'Collector identifier',
    11: 'Specimen action code',
    12: 'Danger code',
    13: 'Relevant clinical information',
    14: 'Specimen received date and time',
    15: 'Specimen source',
    16: 'Ordering provider',
    17: 'Order callback phone number',
    18: 'Placer field 1',
    19: 'Placer field 2',
    20: 'Filler field 1',
    21: 'Filler field 2',
    22: 'Results reported or status changed date and time',
    23: 'Charge to practice',
    24: 'Diagnostic service section ID',
    25: 'Result status',
    26: 'Parent result',
    27: 'Quantity and timing',
    28: 'Result copies to',
    29: 'Parent order',
    30: 'Transportation mode',
    31: 'Reason for study',
    32: 'Principal result interpreter',
    33: 'Assistant result interpreter',
    34: 'Technician',
    35: 'Transcriptionist',
    36: 'Scheduled date and time',
    37: 'Number of sample containers',
    38: 'Transport logistics of collected sample',
    39: "Collector's comment",
    40: 'Transport arrangement responsibility',
    41: 'Transport arranged',
    42: 'Escort required',
    43: 'Planned patient transport comment',
    44: 'Procedure code',
    45: 'Procedure code modifier',
    46: 'Placer supplemental service information',
    47: 'Filler supplemental service information',
    48: 'Medically necessary duplicate procedure reason',
    49: 'Result handling',
    50: 'Parent universal service identifier',
  },

  // Observation or result — ch. 7 §7.4.2. The workhorse segment for device data. OBX-20 to 22 are reserved in
  // this edition for harmonisation with v2.6, which is why they have no captions and 23 onward do.
  OBX: {
    1: 'Set ID',
    2: 'Value type',
    3: 'Observation identifier',
    4: 'Observation sub-ID',
    5: 'Observation value',
    6: 'Units',
    7: 'Reference range',
    8: 'Abnormal flags',
    9: 'Probability',
    10: 'Nature of abnormal test',
    11: 'Observation result status',
    12: 'Effective date of reference range values',
    13: 'User defined access checks',
    14: 'Observation date and time',
    15: "Producer's reference",
    16: 'Responsible observer',
    17: 'Observation method',
    18: 'Equipment instance identifier',
    19: 'Analysis date and time',
    23: 'Performing organization name',
    24: 'Performing organization address',
    25: 'Performing organization medical director',
  },

  // Clinical trial identification — ch. 7 §7.8.4.
  CTI: {
    1: 'Sponsor study ID',
    2: 'Study phase identifier',
    3: 'Study scheduled time point',
  },

  // Transcription document header — ch. 9 §9.6.1.
  TXA: {
    1: 'Set ID',
    2: 'Document type',
    3: 'Document content presentation',
    4: 'Activity date and time',
    5: 'Primary activity provider',
    6: 'Origination date and time',
    7: 'Transcription date and time',
    8: 'Edit date and time',
    9: 'Originator',
    10: 'Assigned document authenticator',
    11: 'Transcriptionist',
    12: 'Unique document number',
    13: 'Parent document number',
    14: 'Placer order number',
    15: 'Filler order number',
    16: 'Unique document file name',
    17: 'Document completion status',
    18: 'Document confidentiality status',
    19: 'Document availability status',
    20: 'Document storage status',
    21: 'Document change reason',
    22: 'Authentication person and time stamp',
    23: 'Distributed copies',
  },

  // Contact data — ch. 11 §11.6.4.
  CTD: {
    1: 'Contact role',
    2: 'Contact name',
    3: 'Contact address',
    4: 'Contact location',
    5: 'Contact communication information',
    6: 'Preferred method of contact',
    7: 'Contact identifiers',
  },

  // Query parameter definition — ch. 5 §5.5.4. QPD-3 is whatever the individual query profile defines.
  QPD: {
    1: 'Message query name',
    2: 'Query tag',
    3: 'User parameters',
  },

  // Query identification — ch. 5 §5.5.3.
  QID: {
    1: 'Query tag',
    2: 'Message query name',
  },

  // Response control parameter — ch. 5 §5.5.6.
  RCP: {
    1: 'Query priority',
    2: 'Quantity limited request',
    3: 'Response modality',
    4: 'Execution and delivery time',
    5: 'Modify indicator',
    6: 'Sort-by field',
    7: 'Segment group inclusion',
  },
}

/**
 * Positions HL7 v2.6 adds or rewords on top of v2.5.1, by segment.
 *
 * The v2.5.1 captions are **reused where the element is unchanged, and overridden where it is not**. This merges
 * over the table above, so an entry here either adds a position v2.6 introduces or replaces a caption v2.6
 * rewords.
 *
 * The earlier version of this file claimed every element name was identical between the editions. That is
 * **false**, and importing both standards is what settled it: across the segments here, most differences are
 * typography (a curly apostrophe, an en-dash, a trailing full stop) and do not reach a paraphrased caption, but
 * two change the meaning — OBX-12 drops "Values", and OBX-15 goes from the producer's *reference* to the
 * producer's *ID*. Captioning those two with v2.6's wording under both targets would have a v2.5.1 message name
 * a field the standard does not.
 */
const V26_ADDED_FIELD_NAMES: Record<string, Record<number, string>> = {
  // ch. 2 §2.14.9 — v2.6 extends MSH from 21 fields to 25.
  MSH: {
    22: 'Sending responsible organization',
    23: 'Receiving responsible organization',
    24: 'Sending network address',
    25: 'Receiving network address',
  },

  // ch. 2 §2.14.8 — v2.6 extends MSA from 6 fields to 8. MSA-5 stays withdrawn and uncaptioned: v2.6 does not
  // reinstate it, as the imported attribute tables confirm.
  MSA: {
    7: 'Message waiting number',
    8: 'Message waiting priority',
  },

  // ch. 2 §2.14.13 — a segment v2.6 introduces outright, so it appears in no v2.5.1 table.
  UAC: {
    1: 'User authentication credential type code',
    2: 'User authentication credential',
  },

  // ch. 2 §2.14.10 — v2.6 extends NTE from 4 fields to 8.
  NTE: {
    5: 'Entered by',
    6: 'Entered date and time',
    7: 'Effective start date',
    8: 'Expiration date',
  },

  // ch. 7 §7.4.2 — v2.6 names the three positions v2.5.1 reserves, and rewords two it inherits.
  OBX: {
    12: 'Effective date of reference range',
    15: "Producer's ID",
    20: 'Observation site',
    21: 'Observation instance identifier',
    22: 'Mood code',
  },
}

/**
 * Field captions for HL7 v2.6: the v2.5.1 set plus the positions v2.6 adds or rewords.
 *
 * **Keyed on the union of both tables, not on v2.5.1's keys.** A segment v2.6 introduces outright — `UAC` — has
 * no v2.5.1 entry to merge onto, and iterating only the base table would drop it silently, captioning nothing
 * while every well-formedness check still passed.
 */
export const V26_FIELD_NAMES: Record<string, Record<number, string>> = Object.fromEntries(
  [...new Set([...Object.keys(V251_FIELD_NAMES), ...Object.keys(V26_ADDED_FIELD_NAMES)])].map(
    (segment) => [segment, { ...V251_FIELD_NAMES[segment], ...V26_ADDED_FIELD_NAMES[segment] }],
  ),
)

/**
 * Deliberately `Partial`: a version appears only once its captions have been sourced, so a version added to
 * `Hl7Version` without a dictionary yields no captions rather than borrowing another version's.
 */
const BY_VERSION: Partial<Record<Hl7Version, Record<string, Record<number, string>>>> = {
  V251: V251_FIELD_NAMES,
  V26: V26_FIELD_NAMES,
}

/**
 * The caption for a field position, or `undefined` when this version's dictionary does not cover it (a version
 * with no sourced dictionary, an unknown or site-defined segment, or a withdrawn or reserved position).
 * Callers show nothing when it is undefined — an uncaptioned field is correct, a guessed caption would not be.
 */
export function fieldName(version: Hl7Version, segment: string, field: number): string | undefined {
  return BY_VERSION[version]?.[segment.toUpperCase()]?.[field]
}
