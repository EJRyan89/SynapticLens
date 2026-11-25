import { describe, it, expect } from 'vitest'
import { readCheckScript, findGateDrift } from '../../scripts/lib/gate-inventory.mjs'

// The drift this guards against is a check changing status in check.ps1 while the docs still describe the old
// regime. It has happened three times: CONTRIBUTING said the dead-code and duplication jobs were non-blocking
// after both had been gated at zero, the local-ci skill listed a three-group default set, and
// coding-guidelines.md tagged InspectCode, knip and jscpd [advisory] while all three gate.

const script = (body: string) => `
[CmdletBinding()]
param(
  [ValidateSet('backend', 'advisory')]
  [string]$Group,

  [ValidateSet('advisory')]
  [string[]]$Include = @()
)
$groups = if ($Group) { @($Group) }
elseif ($All) { @('backend', 'advisory') }
else { @('backend') + $Include }
${body}
foreach ($g in $groups) {
  switch ($g) {
    'backend' { Invoke-Backend }
    'advisory' { Invoke-Advisory }
  }
}
`

const twoGroups = script(`
function Invoke-Backend {
  Invoke-Step 'build' { dotnet build }
}

function Invoke-Advisory {
  Invoke-Step 'npm ci' { npm ci } -WorkingDirectory $app
  Invoke-Step 'coverage' { npm run test:coverage } -Advisory 'permanent by policy - a report, not a verdict.'
}
`)

const inventory = (rows: string) => ({
  name: 'CONTRIBUTING.md',
  text: `Prose above.\n<!-- gate-inventory:start -->\n| Group | Verdict |\n|---|---|\n${rows}<!-- gate-inventory:end -->\nProse below.`,
})

const bothRows = '| `backend` | **Gating** — default set |\n| `advisory` | Reports; cannot fail |\n'

describe('readCheckScript', () => {
  it('reads the groups, the default set, and which groups can only report', () => {
    const declared = readCheckScript(twoGroups)

    expect(declared.groups).toEqual(['backend', 'advisory'])
    expect(declared.defaults).toEqual(['backend'])
    expect([...declared.reporting]).toEqual(['advisory'])
  })

  it('does not let a provisioning step make a reporting group look gating', () => {
    // Invoke-Advisory installs before it measures, and that install genuinely fails the run — but `npm ci` is
    // not one of the checks the group is *about*, so it cannot be what makes the group gating. Named exemption
    // rather than a rule about step shape, the same arrangement check-workflow-parity.mjs uses.
    expect([...readCheckScript(twoGroups).reporting]).toContain('advisory')
  })

  it('counts a group as gating when any check in it is not advisory', () => {
    const mixed = script(`
function Invoke-Backend {
  Invoke-Step 'build' { dotnet build }
  Invoke-Step 'coverage' { npm run test:coverage } -Advisory 'a report, not a verdict.'
}

function Invoke-Advisory {
  Invoke-Step 'coverage' { npm run test:coverage } -Advisory 'a report, not a verdict.'
}
`)

    expect([...readCheckScript(mixed).reporting]).toEqual(['advisory'])
  })

  it('ignores a comment that merely mentions -Advisory', () => {
    const commented = script(`
function Invoke-Backend {
  # The reason is an argument, so there is no way to spell -Advisory without one.
  Invoke-Step 'build' { dotnet build }
}

function Invoke-Advisory {
  Invoke-Step 'coverage' { npm run test:coverage } -Advisory 'a report, not a verdict.'
}
`)

    expect([...readCheckScript(commented).reporting]).toEqual(['advisory'])
  })
})

describe('findGateDrift', () => {
  it('passes when the inventory states every group with the right verdict', () => {
    expect(findGateDrift({ checkScript: twoGroups, inventoryDoc: inventory(bothRows) })).toEqual([])
  })

  it('fails when the inventory omits a group', () => {
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: inventory('| `backend` | **Gating** — default set |\n'),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('advisory')
  })

  it('fails when the inventory names a group that no longer exists', () => {
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: inventory(`${bothRows}| \`legacy\` | **Gating** — default set |\n`),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('legacy')
  })

  it('fails when a group that can only report is documented as gating', () => {
    // The exact defect: `advisory` reports, and a doc calling it a gate sends people to fix a green thing —
    // or, in the direction this actually failed, calling a gate advisory sends them past a check that blocks.
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: inventory(
        '| `backend` | **Gating** — default set |\n| `advisory` | **Gated at zero** |\n',
      ),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('advisory')
    expect(failures[0]).toContain('reports')
  })

  it('fails when a gating group is documented as reporting', () => {
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: inventory(
        '| `backend` | Reports; cannot fail — default set |\n| `advisory` | Reports; cannot fail |\n',
      ),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('backend')
  })

  it('fails when the documented default set is not the one the script runs', () => {
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: inventory(
        '| `backend` | **Gating** — default set |\n| `advisory` | Reports; cannot fail — default set |\n',
      ),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('default set')
  })

  it('fails when a row states no verdict at all', () => {
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: inventory('| `backend` | **Gating** — default set |\n| `advisory` | ~100s |\n'),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('advisory')
  })

  it('fails when the anchored region is missing entirely', () => {
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: { name: 'CONTRIBUTING.md', text: '| `backend` | **Gating** — default set |' },
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('gate-inventory:start')
  })

  it('requires a routing doc to mention every group, without stating verdicts', () => {
    const complete = {
      name: 'SKILL.md',
      text: '<!-- gate-inventory:start -->\n`-Group backend`, `-Include advisory`\n<!-- gate-inventory:end -->',
    }
    expect(
      findGateDrift({
        checkScript: twoGroups,
        inventoryDoc: inventory(bothRows),
        routingDocs: [complete],
      }),
    ).toEqual([])

    const partial = {
      name: 'SKILL.md',
      text: '<!-- gate-inventory:start -->\n`-Group backend`\n<!-- gate-inventory:end -->',
    }
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: inventory(bothRows),
      routingDocs: [partial],
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('SKILL.md')
  })

  it('checks a narrative doc for a group name that is not real, and asks nothing else of it', () => {
    const silent = { name: 'CLAUDE.md', text: 'Run the checks before committing.' }
    expect(
      findGateDrift({
        checkScript: twoGroups,
        inventoryDoc: inventory(bothRows),
        narrativeDocs: [silent],
      }),
    ).toEqual([])

    const ghost = { name: 'CLAUDE.md', text: 'Run `check.ps1 -Group deadcode` first.' }
    const failures = findGateDrift({
      checkScript: twoGroups,
      inventoryDoc: inventory(bothRows),
      narrativeDocs: [ghost],
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('deadcode')
  })
})
