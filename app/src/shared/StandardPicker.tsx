import { useEffect, useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Api } from '../api/http.js'
import type { components } from '../api/schema'
import type { Hl7Version, Hl7StandardSetting } from '../settings/settingsContext.js'
import { useFailureText } from './failureText.js'
import { reportError } from './reportError.js'
import { Checkbox, SegmentedControl, type SegmentedOption } from './ui/index.js'

type CataloguedProfile = components['schemas']['CataloguedProfile']
type ProfileCatalogue = components['schemas']['ProfileCatalogueResponse']

const HL7_VERSIONS: readonly Hl7Version[] = ['V251', 'V26']

/** Whether a profile can be applied over a version — the same rule `Hl7Standard.TargetWarnings` applies. */
function hostableOver(profile: CataloguedProfile, version: Hl7Version): boolean {
  // A layer that constrains no transaction of its own claims no version and is applicable over any of them, so
  // the comparison is made only where the profile actually states one.
  return !profile.definedOverVersion || profile.definedOverVersion === version
}

/**
 * Every profile pulled in by an applied one, transitively — the client-side mirror of `IheProfileCatalogue.WithRequired`.
 *
 * A profile that is both applied and required by another stays in this set on purpose: unticking it would not
 * remove it, because its dependant still brings it, so the chip has to say so rather than offer an action that
 * silently does nothing.
 */
function impliedBy(applied: readonly string[], byId: Map<string, CataloguedProfile>): Set<string> {
  const implied = new Set<string>()

  const visit = (id: string) => {
    for (const required of byId.get(id)?.requires ?? []) {
      if (implied.has(required)) continue
      implied.add(required)
      visit(required)
    }
  }

  applied.forEach(visit)
  return implied
}

/**
 * Pick a conformance target: a base HL7 version plus the IHE profiles (and their content modules) applied over it.
 *
 * Controlled, and deliberately unaware of where its value is stored. It was written as part of the HL7 settings
 * tab, where the target is an app-wide *preference*; the Generator and Validator need the same control as a
 * per-run *choice*, seeded from that preference but overridden for one action — which is the Validator's entire
 * purpose ("clean under the base version; now show me it under DEC").
 *
 * **The vocabulary is served, not mirrored.** `GET /api/hl7/profiles` supplies the profiles, what each one
 * implies, and the HL7 version each is defined over. Three things follow that the previous flat checkbox list
 * could not do: a profile pulled in by another shows as applied rather than as unticked (ticking DEC has always
 * applied the PCD common layer server-side); a profile cannot be paired with a version it is not defined over;
 * and a content module appears under a host profile instead of sitting permanently disabled.
 *
 * Prose lives in the `validation` namespace rather than `settings`, because a conformance target is a validation
 * concept that the settings tab happens to be one place to set. The server sends none of it — a profile is named
 * from the catalogue here, keyed by id, so the names can be read in another language. Transaction numbers and
 * TF revisions come the other way, from the server, because they are canonical identifiers rather than prose.
 */
export default function StandardPicker({
  value,
  onChange,
}: {
  value: Hl7StandardSetting
  onChange: (next: Hl7StandardSetting) => void
}) {
  const { t } = useTranslation('validation')
  const failureText = useFailureText()
  const [catalogue, setCatalogue] = useState<ProfileCatalogue | null>(null)
  const [unavailable, setUnavailable] = useState(false)
  // What the failed request threw, so the line in the chips' place names the failure — a backend that is not
  // there and one that answered with a 500 are different things to go and fix.
  const [cause, setCause] = useState<unknown>(null)
  // Which chip the pointer or keyboard is on, so one detail line can explain an acronym without a row of prose
  // beside every chip. Null falls back to the effective target, which is the more useful thing to show at rest.
  const [describing, setDescribing] = useState<string | null>(null)

  // Fetched per mount rather than behind a module-level cache. The response is static for the process lifetime,
  // so a cache is tempting — but it would be state outliving a test, which is the mock-leakage trap the review
  // guide names, and it would need a reset hatch existing only for the suite. The call is a small GET against
  // localhost, and at most one picker is mounted per workspace tab.
  useEffect(() => {
    let live = true
    Api.profileCatalogue()
      .then((served) => {
        if (!live) return
        setCatalogue(served)
        setUnavailable(false)
        setCause(null)
      })
      .catch((err: unknown) => {
        if (!live) return
        reportError('loading the profile catalogue failed', err)
        setUnavailable(true)
        setCause(err)
      })
    return () => {
      live = false
    }
  }, [])

  const profiles = useMemo(() => catalogue?.profiles ?? [], [catalogue])
  const byId = useMemo(() => new Map(profiles.map((p) => [p.id, p])), [profiles])

  const appliedIds = value.profiles.map((p) => p.profileId)
  const applied = new Set(appliedIds)
  const implied = impliedBy(appliedIds, byId)

  // i18n-keys: versions.v251 versions.v26
  const versionOptions: SegmentedOption<Hl7Version>[] = HL7_VERSIONS.map((version) => ({
    value: version,
    label: t(`versions.${version.toLowerCase()}`),
    testId: `hl7-version-${version}`,
  }))

  /**
   * Switching version drops the profiles the new one cannot host, rather than leaving them applied to be
   * reported as unhonourable after the run. Same rule the Generator applies to a message type its new target no
   * longer admits. An id the catalogue does not know is kept — nothing here can judge it, and the server says so.
   */
  const changeVersion = (version: Hl7Version) => {
    // Clearing the described chip is not tidiness. A focused input that becomes `disabled` in the same render
    // never emits `blur`, so the chip this switch just blocked would go on explaining itself under a control the
    // user has already moved away from. Observed in Chromium, not reasoned about.
    setDescribing(null)
    onChange({
      version,
      profiles: value.profiles.filter((p) => {
        const info = byId.get(p.profileId)
        return !info || hostableOver(info, version)
      }),
    })
  }

  const toggleProfile = (id: string) =>
    onChange({
      ...value,
      profiles: applied.has(id)
        ? value.profiles.filter((p) => p.profileId !== id)
        : [...value.profiles, { profileId: id }],
    })

  // i18n-keys: profiles.iti-common.short profiles.pcd-common.short profiles.pcd-dec.short
  // i18n-keys: profiles.pcd-acm.short profiles.pcd-ipec.short profiles.pcd-idco.short
  // i18n-keys: profiles.pcd-piv.short profiles.pcd-memdmc.short profiles.pcd-memls.short
  // i18n-keys: profiles.pcd-pcim.short profiles.iti-pdq.short profiles.iti-pix.short
  // i18n-keys: profiles.iti-pam-identity.short profiles.iti-pam-encounter.short
  // i18n-keys: profiles.iti-common.name profiles.pcd-common.name profiles.pcd-dec.name
  // i18n-keys: profiles.pcd-acm.name profiles.pcd-ipec.name profiles.pcd-idco.name
  // i18n-keys: profiles.pcd-piv.name profiles.pcd-memdmc.name profiles.pcd-memls.name
  // i18n-keys: profiles.pcd-pcim.name profiles.iti-pdq.name profiles.iti-pix.name
  // i18n-keys: profiles.iti-pam-identity.name profiles.iti-pam-encounter.name
  const shortOf = (id: string) => t(`profiles.${id}.short`)
  const nameOf = (id: string) => t(`profiles.${id}.name`)

  /** The name, transactions and sourced revision of one profile, for the detail line and the chip's tooltip. */
  const detailOf = (profile: CataloguedProfile) =>
    [nameOf(profile.id), profile.transactions.join(', '), profile.tfRevision]
      .filter(Boolean)
      .join(' · ')

  /**
   * What the chip's tooltip says: why it cannot be applied, or why it is already on, or what it is.
   *
   * The two constraints come first because they are the ones that answer a question the user is otherwise left
   * to guess — a chip that will not tick, and a chip that ticked itself.
   */
  const reasonFor = (profile: CataloguedProfile, locked: boolean) => {
    const over = profile.definedOverVersion
    // i18n-keys: versions.v251 versions.v26
    if (over && over !== value.version) {
      return t('target.notDefinedOverVersion', { version: t(`versions.${over.toLowerCase()}`) })
    }
    if (locked) {
      return t('target.implied', {
        profile: appliedIds
          .filter((id) => byId.get(id)?.requires.includes(profile.id))
          .map(shortOf)
          .join(', '),
      })
    }
    return detailOf(profile)
  }

  const chipFor = (profile: CataloguedProfile) => {
    const locked = implied.has(profile.id)
    const blocked = !hostableOver(profile, value.version)
    const reason = reasonFor(profile, locked)

    return (
      <Checkbox
        key={profile.id}
        variant="chip"
        label={shortOf(profile.id)}
        title={reason}
        checked={applied.has(profile.id) || locked}
        disabled={blocked || locked}
        data-testid={`profile-${profile.id}`}
        onChange={() => toggleProfile(profile.id)}
        onMouseEnter={() => setDescribing(profile.id)}
        onMouseLeave={() => setDescribing(null)}
        onFocus={() => setDescribing(profile.id)}
        onBlur={() => setDescribing(null)}
      />
    )
  }

  const layers = profiles.filter((p) => p.transactions.length === 0)
  const transactions = profiles.filter((p) => p.transactions.length > 0)

  // Content modules constrain content *within* a profile, so each is offered only once one of its host profiles
  // is applied — before, they sat permanently disabled behind a tooltip nobody hovers.
  // i18n-keys: modules.wcm.short modules.wcm.name
  const modules = (catalogue?.contentModules ?? []).map((module) => ({
    ...module,
    hosts: value.profiles.filter((p) => module.appliesWithin.includes(p.profileId)),
  }))
  const offeredModules = modules.filter((m) => m.hosts.length > 0)

  const effective = profiles.filter((p) => applied.has(p.id) || implied.has(p.id))
  const summary = [
    t(`versions.${value.version.toLowerCase()}`),
    ...effective.map((p) => shortOf(p.id)),
  ].join(' · ')

  const described = describing ? byId.get(describing) : undefined

  return (
    <div className="space-y-3">
      <SegmentedControl
        label={t('hl7Version')}
        options={versionOptions}
        value={value.version}
        onChange={changeVersion}
      />

      {unavailable ? (
        <p className="text-xs text-warn">{failureText(cause, t('target.unavailable'))}</p>
      ) : (
        <>
          {layers.length > 0 && (
            <div className="space-y-1">
              <div className="text-xs text-muted">{t('target.commonLayers')}</div>
              <div className="flex flex-wrap gap-1">{layers.map(chipFor)}</div>
            </div>
          )}

          {transactions.length > 0 && (
            <div className="space-y-1">
              <div className="text-xs text-muted">{t('target.transactions')}</div>
              <div className="flex flex-wrap gap-1">{transactions.map(chipFor)}</div>
            </div>
          )}

          {offeredModules.length > 0 && (
            <div className="space-y-1">
              <div className="text-xs text-muted">{t('target.contentModules')}</div>
              <div className="flex flex-wrap gap-1">
                {offeredModules.map((module) => {
                  const enabled = module.hosts.some((p) => p.contentModules?.includes(module.id))
                  return (
                    <Checkbox
                      key={module.id}
                      variant="chip"
                      label={t(`modules.${module.id}.short`)}
                      title={t(`modules.${module.id}.name`)}
                      checked={enabled}
                      data-testid={`module-${module.id}`}
                      onChange={() =>
                        onChange({
                          ...value,
                          profiles: value.profiles.map((p) =>
                            module.appliesWithin.includes(p.profileId)
                              ? {
                                  ...p,
                                  contentModules: enabled
                                    ? (p.contentModules ?? []).filter((m) => m !== module.id)
                                    : [...(p.contentModules ?? []), module.id],
                                }
                              : p,
                          ),
                        })
                      }
                    />
                  )
                })}
              </div>
            </div>
          )}

          {/* One line, two jobs: what a chip means while the pointer or keyboard is on it, and what the whole
              target amounts to at rest. Both are needed — acronyms are opaque on their own, and a list of ticked
              chips does not say what was ultimately applied once implication is taken into account.

              It says exactly what the chip's own tooltip says, through the same function. A chip that will not
              tick is the case that matters: describing it while withholding the reason it is refused would put
              the answer only in a tooltip, which a keyboard user never sees. */}
          {/* **The height is fixed, and that is load-bearing rather than tidy.** This line swaps between a short
              summary and a much longer per-chip description, and at this column width the long form wraps to
              three lines. Letting it reflow moves everything below it — including the Validate button the panel
              ends with — at the instant the pointer leaves a chip, which is exactly when someone is travelling
              towards that button. It cost a smoke failure that read as a dead button: Playwright hit-tested the
              button, the mouse left the chip, the line collapsed, and the click landed where the button had
              been. Three lines is the longest entry the catalogue can produce here. */}
          <p
            className="h-12 overflow-hidden border-t border-edge pt-2 text-xs text-muted"
            data-testid="target-summary"
          >
            {described ? reasonFor(described, implied.has(described.id)) : summary}
          </p>
        </>
      )}
    </div>
  )
}
