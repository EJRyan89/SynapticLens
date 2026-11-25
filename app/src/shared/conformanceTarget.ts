import { useCallback } from 'react'
import { useTranslation } from 'react-i18next'
import type { Hl7StandardSetting } from '../settings/settingsContext.js'

/**
 * A conformance target as the screens name it: the version, then each applied profile's short name — "HL7 v2.6 ·
 * IPEC". Only what was applied, not what that pulls in: a sentence offering "IPEC" should say IPEC, and the picker
 * beside it already shows the layers it brings.
 *
 * Named from the `validation` catalogue by id, the same keys the picker uses, so an offer and the chip it would
 * tick always read alike.
 */
export function useTargetLabel(): (target: Hl7StandardSetting) => string {
  const { t } = useTranslation('validation')
  return useCallback(
    (target: Hl7StandardSetting) =>
      [
        // i18n-keys: versions.v251 versions.v26
        t(`versions.${target.version.toLowerCase()}`),
        // i18n-keys: profiles.iti-common.short profiles.iti-pdq.short profiles.iti-pix.short profiles.iti-pam-identity.short profiles.iti-pam-encounter.short profiles.pcd-common.short profiles.pcd-dec.short profiles.pcd-acm.short profiles.pcd-ipec.short profiles.pcd-idco.short profiles.pcd-piv.short profiles.pcd-memdmc.short profiles.pcd-memls.short profiles.pcd-pcim.short
        ...target.profiles.map((p) => t(`profiles.${p.profileId}.short`)),
      ].join(' · '),
    [t],
  )
}

/**
 * Whether two targets apply the same profiles over the same version, in whatever order they list them.
 *
 * Content modules and revisions are not compared: a claimed target never names them, so counting them would
 * offer a target the operator has already chosen whenever they had also ticked a module.
 */
export function sameTarget(a: Hl7StandardSetting, b: Hl7StandardSetting): boolean {
  const ids = (target: Hl7StandardSetting) =>
    target.profiles
      .map((p) => p.profileId)
      .sort()
      .join('|')
  return a.version === b.version && ids(a) === ids(b)
}
