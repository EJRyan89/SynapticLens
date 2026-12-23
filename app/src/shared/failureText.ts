import { useCallback } from 'react'
import { useTranslation } from 'react-i18next'
import type { components } from '../api/schema'
import { toMessage } from './toMessage.js'
import { isBackendUnreachable } from '../api/unreachable.js'

/**
 * A failure the API can name.
 *
 * `NonNullable` because the generated union carries `| null`: the contract declares `RefusalProblem.kind` as
 * optional, and the .NET schema exporter folds that nullability into the *enum's own* schema rather than into
 * the property (`Hl7Version` has been the same shape since it landed). Stripping it here is what lets the
 * catalogue below be keyed by the real vocabulary — a `Record` that had to carry a `null` key would gate
 * nothing.
 */
export type FailureKind = NonNullable<components['schemas']['FailureKind']>

/**
 * Why a stream or a receiver last failed, as its descriptor carries it: the same `kind`, `params` and `detail` a
 * problem body carries, held on the row rather than answering a request.
 */
export type FailureReason = components['schemas']['FailureReason']

/**
 * Which failures this app has a sentence of its own for.
 *
 * **This record is the gate.** It is keyed by the generated union, so a kind added to the backend fails
 * `npm run typecheck` here until someone decides what to say about it — which is the whole point of naming
 * failures rather than shipping the server's English. Nothing else in the chain could catch that: the backend's
 * own vocabulary test sees both C# halves and neither catalogue.
 *
 * `false` means **the server's sentence is still the best there is**, not that the kind is unhandled. The
 * generator's seventeen are all `false`: they carry no parameters yet, and their sentences name segment ids,
 * profiles and the shapes a target admits, so a translated sentence without those parameters would say less
 * than the English one it replaced. They turn `true` when the parameters land, with no contract change —
 * see `GenerationRefusalKinds` for why that is staged.
 */
const TRANSLATED: Record<FailureKind, boolean> = {
  UnknownWorkspace: true,
  UnknownStream: true,
  UnknownTemplate: true,
  UnknownSource: true,
  UnknownReceiver: true,
  NoMessageAtIndex: true,
  ScheduleRequired: true,
  BlockingTimingWarnings: true,
  TransportRequired: true,
  StreamNotStopped: true,
  StreamNotRunning: true,
  ReceiverNotStopped: true,
  ImportContentRequired: true,
  GenerationSpecRequired: true,
  NothingToPromote: true,
  // No form sets a capacity yet, and the server's sentence names the numbers; translated when the field lands.
  CaptureCapacityInvalid: false,
  MessageNoLongerHeld: false,
  LibraryDirRequired: true,
  LibraryDirNotFound: true,
  LibrarySourceRequired: true,
  LibraryFileNameRequired: true,
  UnknownMessageType: false,
  MessageTypeNotAdmitted: false,
  LocalSegmentIdMalformed: false,
  LocalSegmentListedTwice: false,
  LocalSegmentDefinedByProfile: false,
  NoStructureForOptionalSegment: false,
  OptionalSegmentListedTwice: false,
  OptionalSegmentAlreadyCarried: false,
  OptionalSegmentNotSupported: false,
  OptionalSegmentNotPlaced: false,
  OptionalSegmentPlacedSeveralWays: false,
  OptionalSegmentNotFillable: false,
  OptionalSegmentCombinationNotAdmitted: false,
  InstancesListedTwice: false,
  InstanceCountInvalid: false,
  InstancesOfUncarriedSegment: false,
  InstancesNotAdmitted: false,
  ConnectFailed: true,
  HostRequired: true,
  HostNotBindable: true,
  ServerCertificateUnavailable: true,
  BindTimedOut: true,
  MessageTooLarge: true,
  EncryptionUnsupported: true,
  PeerClosed: true,
}

/** The kinds this app composes its own sentence for, for a test to range over. */
export const TRANSLATED_KINDS = Object.keys(TRANSLATED).filter(
  (kind) => TRANSLATED[kind as FailureKind],
) as FailureKind[]

/** The kinds that still show the server's sentence, for a test to range over. */
export const UNTRANSLATED_KINDS = Object.keys(TRANSLATED).filter(
  (kind) => !TRANSLATED[kind as FailureKind],
) as FailureKind[]

type NamedFailure = { kind: FailureKind; params: Record<string, string> }

/**
 * The `kind` and `params` a value carries, when it names a failure this catalogue knows.
 *
 * Narrow rather than cast: what arrives is a response body or a listing, so nothing but the shape on the wire says
 * the members are there. A kind the catalogue does not know — an older renderer against a newer API — reads as
 * no kind at all and falls through to the sentence, which is the behaviour that existed before any of this.
 */
function named(data: unknown): NamedFailure | null {
  if (typeof data !== 'object' || data === null) return null

  const { kind, params } = data as { kind?: unknown; params?: unknown }
  if (typeof kind !== 'string' || !(kind in TRANSLATED)) return null

  return {
    kind: kind as FailureKind,
    params: typeof params === 'object' && params !== null ? (params as Record<string, string>) : {},
  }
}

/**
 * The catalogue's sentence for a named failure, or null when this app has none of its own for it.
 *
 * The one place a failure's kind becomes a key, so both hooks below read the same catalogue the same way — a
 * failed request and a failed stream cannot be named differently.
 */
function useCatalogueSentence() {
  const { t } = useTranslation('validation')

  // i18n-keys: failures.UnknownWorkspace failures.UnknownStream failures.UnknownTemplate
  // i18n-keys: failures.UnknownSource failures.UnknownReceiver failures.NoMessageAtIndex
  // i18n-keys: failures.ScheduleRequired failures.BlockingTimingWarnings failures.TransportRequired
  // i18n-keys: failures.StreamNotStopped failures.StreamNotRunning failures.ReceiverNotStopped
  // i18n-keys: failures.ImportContentRequired failures.GenerationSpecRequired
  // i18n-keys: failures.NothingToPromote failures.LibraryDirRequired failures.LibrarySourceRequired
  // i18n-keys: failures.LibraryDirNotFound failures.LibraryFileNameRequired
  // i18n-keys: failures.ConnectFailed failures.HostRequired failures.HostNotBindable
  // i18n-keys: failures.ServerCertificateUnavailable failures.BindTimedOut failures.MessageTooLarge
  // i18n-keys: failures.EncryptionUnsupported failures.PeerClosed
  return useCallback(
    (failure: NamedFailure | null): string | null =>
      failure && TRANSLATED[failure.kind] ? t(`failures.${failure.kind}`, failure.params) : null,
    [t],
  )
}

/**
 * Turn a failed request into a sentence, in the reader's language where this app has one.
 *
 * In order: the catalogue's sentence for the failure's `kind`, then whatever `toMessage` can find — the
 * server's `detail`, then the caller's translated fallback. So naming a failure never costs the ability to
 * report one, and a kind with no entry behaves exactly as everything did before kinds existed.
 *
 * A hook rather than a plain function for the reason `useTargetWarningText` gives: the composition needs
 * `useTranslation`, and threading `t` through every caller would move the coupling somewhere less obvious.
 */
export function useFailureText() {
  const sentence = useCatalogueSentence()

  // Memoized because both callers put the result straight into a `useCallback` dependency array: a fresh
  // closure per render would make their handlers change identity every render, which is the `memo` with
  // unstable props trap in `docs/guidelines/code-review.md` arriving through a hook instead of a prop.
  const { t } = useTranslation('validation')
  return useCallback(
    (error: unknown, fallback: string): string => {
      // Before anything a response could say: there is no response. The status banner says why the backend is
      // gone; this is the panel's own line agreeing with it, in the reader's language rather than axios's.
      if (isBackendUnreachable(error)) return t('failures.backendUnreachable')
      const data = (error as { response?: { data?: unknown } } | null | undefined)?.response?.data
      return sentence(named(data)) ?? toMessage(error, fallback)
    },
    [sentence, t],
  )
}

/**
 * Turn why a stream or a receiver failed into a sentence, in the reader's language where this app has one.
 *
 * The catalogue's sentence for the reason's `kind`, else its `detail` as written. A reason with no kind is text
 * the operating system supplied — a refused connection, an address in use — which is already in the reader's
 * language, so showing it as written is the right answer rather than a gap.
 *
 * Both rows use this, the Simulator's and the Receiver's, so the two halves of the pair cannot word one failure
 * differently.
 */
export function useFailureReasonText() {
  const sentence = useCatalogueSentence()

  return useCallback(
    (failure: FailureReason): string => sentence(named(failure)) ?? failure.detail,
    [sentence],
  )
}
