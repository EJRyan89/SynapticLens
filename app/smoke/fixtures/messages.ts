/**
 * The message set every flow uses, and the identities that carry the round-trip oracle.
 *
 * The repo has no `.hl7` fixtures to borrow, so this authors its own, mirroring the shape the backend tests
 * already use (`tests/SynapticLens.Api.Tests/ImportFromFilePathTests.cs`). `Hl7Parser.ParseFile` normalises line
 * endings and splits at every MSH sitting on a segment boundary, so two MSH-led messages joined by a single CR
 * import as two messages.
 */

/**
 * MSH-10 control ids, one per message — the invariant every pair is checked against.
 *
 * These are deliberately distinctive strings rather than `MSG1`/`MSG2`: a flow asserts by substring over what
 * came off the wire, and a two-character id would risk matching something incidental in the frame.
 */
export const CONTROL_IDS = ['SMOKEA1B2', 'SMOKEC3D4'] as const

export const FIXTURE_FILE_NAME = 'smoke-fixture.hl7'

/**
 * One fixture message carrying `controlId` in MSH-10.
 *
 * Exported so a flow needing *more* than the two seeded ids can mint them — the rotation flow has to send
 * enough traffic to roll several files, and every message still has to be identifiable afterwards.
 */
export const messageWithId = (controlId: string): string => message(controlId)

const message = (controlId: string): string =>
  [
    `MSH|^~\\&|SmokeSim|SmokeFac|SmokeRecv|SmokeRecvFac|20240101120000||ADT^A01|${controlId}|P|2.5`,
    'EVN|A01|20240101120000',
    'PID|1||SMOKEPAT',
    'PV1|1|I',
  ].join('\r')

/** The seeded file's content: one message per control id. */
export const FIXTURE_HL7 = CONTROL_IDS.map(message).join('\r')
