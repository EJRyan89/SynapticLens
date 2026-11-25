import { useEffect, useState } from 'react'
import { Api } from '../api/http.js'
import { reportError } from '../shared/reportError.js'
import type { Hl7StandardSetting } from '../settings/settingsContext.js'
import type { components } from '../api/schema'
import type { RepeatableSegment } from './generationSpec.js'

type TargetWarning = components['schemas']['TargetWarning']

/**
 * What the Generator may offer under a target: the message types it can synthesize, the one chosen, and the
 * standard optional segments that type publishes a position for — each served rather than mirrored, and each
 * pruned when a new answer no longer admits it.
 *
 * Held together because they are one chain: the type list depends on the target, the offer on the target and the
 * type, and the ticks on the offer. Split apart, a caller could clear one link without the next.
 */
export function useGenerationOffer(standard: Hl7StandardSetting) {
  const [types, setTypes] = useState<string[]>([])
  // Why the list is what it is. Empty types have two causes that look identical — a target with nothing to
  // synthesize, and one this build cannot honour — so the reason travels with the list; and a request that
  // never answered is its own state rather than a third empty list, because "could not ask" and "nothing to
  // offer" are different facts and the reassuring one must not stand in for the other.
  const [typeWarnings, setTypeWarnings] = useState<TargetWarning[]>([])
  const [typesUnavailable, setTypesUnavailable] = useState(false)
  // What the failed request threw, kept for the render to name: a 500 from the endpoint and a backend that is not
  // there are different failures, and only the cause can tell them apart. Held raw rather than as a sentence so
  // the words follow the reader's language — the same shape a landing section's `cause` has.
  const [typesCause, setTypesCause] = useState<unknown>(null)
  const [msgType, setMsgType] = useState('')
  // The standard optional segments on offer, and the subset ticked. Same three-state shape as the type list
  // above, for the same reason: an offer that came back empty and one that never came back are different
  // facts, so "could not ask" is its own flag rather than a second empty list.
  const [offered, setOffered] = useState<string[]>([])
  const [offerUnavailable, setOfferUnavailable] = useState(false)
  const [offerCause, setOfferCause] = useState<unknown>(null)
  const [optionalSegs, setOptionalSegs] = useState<string[]>([])
  // The segments the message can carry more of, and the counts asked for. They arrive on the same answer as the
  // offer and are pruned the same way, because a count is only meaningful for the target and type it was typed
  // against — a count surviving a change of type would re-arm itself on a segment the user never looked at.
  const [repeatable, setRepeatable] = useState<RepeatableSegment[]>([])
  const [instanceCounts, setInstanceCounts] = useState<Record<string, number>>({})

  // Served rather than hardcoded: the backend distinguishes types it can *check* from types it can *synthesize*
  // (an ACK is the first but not the second), and a list written here would be free to disagree.
  //
  // Re-fetched whenever the target changes, because the answer depends on it — a profile pins MSH-9 to its own
  // transactions. Offering the full list regardless is how this tab first shipped, and under DEC ten of the
  // eleven types on offer generated a message the panel beside them then reported as invalid.
  useEffect(() => {
    let live = true
    Api.generatableTypes(standard)
      .then((answer) => {
        if (!live) return
        setTypes(answer.types)
        setTypeWarnings(answer.targetWarnings)
        setTypesUnavailable(false)
        setTypesCause(null)
        // A selection the new target no longer admits must not survive: it would sit in a dropdown that no
        // longer lists it and generate a message this target rejects.
        setMsgType((current) =>
          current && answer.types.includes(current) ? current : (answer.types[0] ?? ''),
        )
      })
      .catch((err: unknown) => {
        if (!live) return
        reportError('loading the generatable message types failed', err)
        setTypes([])
        setTypeWarnings([])
        setTypesUnavailable(true)
        setTypesCause(err)
      })
    return () => {
      live = false
    }
  }, [standard])

  // Which standard optional segments are on offer narrows by the target *and* the message type — a profile
  // publishes a position per structure — so this is keyed to both. The four conditions behind the answer live
  // in `Hl7MessageGenerator.OptionalSegmentsFor`; a list written here would be free to disagree with the
  // backend that then refuses what it offered.
  useEffect(() => {
    // Before the type list has resolved there is no type to ask about, and the backend's answer for an unknown
    // one is an empty offer — indistinguishable from a real one, so don't ask. What that state *shows* is
    // derived below rather than written back here: clearing it from an effect body is a cascading render for a
    // fact already in hand, which is what `react-hooks/set-state-in-effect` is about.
    if (!msgType) return
    let live = true
    Api.optionalSegments(msgType, standard)
      .then((answer) => {
        if (!live) return
        setOffered(answer.segments)
        setOfferUnavailable(false)
        setOfferCause(null)
        // A tick the new offer no longer admits must not survive: it would ride into the spec behind no chip
        // and earn a 400 naming a segment the user can no longer see.
        setOptionalSegs((cur) => cur.filter((id) => answer.segments.includes(id)))
        setRepeatable(answer.repeatable)
        setInstanceCounts((cur) =>
          Object.fromEntries(
            Object.entries(cur).filter(([id]) => answer.repeatable.some((r) => r.segment === id)),
          ),
        )
        // `answer.targetWarnings` is deliberately dropped. They are the same warnings the type list already
        // renders for the same target, and a second copy would be two identical lists on one screen — the
        // reason <TargetWarnings> has exactly one render site.
      })
      .catch((err: unknown) => {
        if (!live) return
        reportError('loading the optional segments on offer failed', err)
        setOffered([])
        setOfferUnavailable(true)
        setOfferCause(err)
        // Nothing is known about the offer now, so nothing may claim to be in it.
        setOptionalSegs([])
        setRepeatable([])
        setInstanceCounts({})
      })
    return () => {
      live = false
    }
  }, [standard, msgType])

  const toggleOptionalSeg = (id: string) =>
    setOptionalSegs((cur) => (cur.includes(id) ? cur.filter((x) => x !== id) : [...cur, id]))

  // An emptied box drops its entry rather than holding a null: absent is the one instance the message carries.
  const setInstanceCount = (id: string, count: number | null) =>
    setInstanceCounts((cur) =>
      count === null
        ? Object.fromEntries(Object.entries(cur).filter(([segment]) => segment !== id))
        : { ...cur, [id]: count },
    )

  // With no message type chosen, neither the offer nor a failure to fetch one says anything — both belong to a
  // type. Derived so that state is never stale rather than cleared, and so a selection made before the type was
  // dropped cannot reach the spec: `buildGenerationSpec` filters through this offer, and the effect prunes it
  // against the next real answer.
  return {
    types,
    typeWarnings,
    typesUnavailable,
    typesCause,
    msgType,
    setMsgType,
    offered: msgType ? offered : [],
    offerFailed: msgType ? offerUnavailable : false,
    offerCause: msgType ? offerCause : null,
    optionalSegs,
    toggleOptionalSeg,
    repeatable: msgType ? repeatable : [],
    instanceCounts,
    setInstanceCount,
  }
}
