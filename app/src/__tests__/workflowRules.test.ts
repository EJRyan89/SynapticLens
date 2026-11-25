import { describe, it, expect } from 'vitest'
import {
  findSigningJobsRunningProjectCode,
  findUncachedToolchains,
  findWorkflowLevelWrites,
  readWorkflow,
} from '../../scripts/lib/workflow-rules.mjs'

// A toolchain that restores no cache still passes every run, only slower, so nothing but this rule notices. The
// fixtures are synthetic and the expectations independent literals, so nothing here reads the real workflows and
// a test cannot agree with a mistake by sharing its source.

const SHA = '0123456789abcdef0123456789abcdef01234567'

/** One job named `build` whose steps are the given lines, already indented as the reader expects. */
const workflow = (...steps: string[]) =>
  ['jobs:', '  build:', '    timeout-minutes: 10', '    steps:', ...steps].join('\n')

const problems = (...steps: string[]) =>
  findUncachedToolchains(readWorkflow(workflow(...steps), 'ci.yml'), 'ci.yml')

const DOTNET = `      - uses: actions/setup-dotnet@${SHA} # v6.0.0`
const NODE = `      - uses: actions/setup-node@${SHA} # v7.1.0`

describe('findUncachedToolchains', () => {
  it("accepts setup-dotnet with the action's own cache", () => {
    expect(
      problems(
        DOTNET,
        '        with:',
        '          global-json-file: global.json',
        '          cache: true',
        "          cache-dependency-path: '**/packages.lock.json'",
      ),
    ).toEqual([])
  })

  it('accepts cache: true carrying a trailing comment', () => {
    expect(problems(DOTNET, '        with:', '          cache: true # the lock files')).toEqual([])
  })

  it('refuses setup-dotnet with no cache, naming the file and the job', () => {
    expect(problems(DOTNET, '        with:', '          global-json-file: global.json')).toEqual([
      'ci.yml  job build runs actions/setup-dotnet without cache: true',
    ])
  })

  it('refuses setup-dotnet with the cache turned off', () => {
    expect(problems(DOTNET, '        with:', '          cache: false')).toEqual([
      'ci.yml  job build runs actions/setup-dotnet without cache: true',
    ])
  })

  it('refuses a hand-written NuGet cache step in place of the action cache', () => {
    expect(
      problems(
        DOTNET,
        '        with:',
        '          global-json-file: global.json',
        '      - name: Cache NuGet packages',
        `        uses: actions/cache@${SHA} # v6.1.0`,
        '        with:',
        '          path: ~/.nuget/packages',
        "          key: nuget-${{ runner.os }}-${{ hashFiles('**/*.csproj') }}",
      ),
    ).toEqual(['ci.yml  job build runs actions/setup-dotnet without cache: true'])
  })

  describe('in a job that can restore nothing', () => {
    // The diff-scoped mutation run skips when no line of the mutated project changed, so nothing restores, and
    // setup-dotnet's post step then fails the job on any cache miss.
    const SKIPPING_RUN = '      - run: ./scripts/check.ps1 -Group mutation -Since ${{ github.sha }}'
    const NUGET_CACHE = [
      `      - uses: actions/cache@${SHA} # v6.1.0`,
      '        with:',
      '          path: ~/.nuget/packages',
      "          key: nuget-mutation-${{ runner.os }}-${{ hashFiles('**/packages.lock.json') }}",
    ]

    it('accepts setup-dotnet without its cache beside a NuGet cache step keyed on the lock files', () => {
      expect(
        problems(
          DOTNET,
          '        with:',
          '          global-json-file: global.json',
          ...NUGET_CACHE,
          SKIPPING_RUN,
        ),
      ).toEqual([])
    })

    it("refuses setup-dotnet's own cache, which fails the job in its post step", () => {
      expect(
        problems(DOTNET, '        with:', '          cache: true', ...NUGET_CACHE, SKIPPING_RUN),
      ).toEqual([
        'ci.yml  job build can restore nothing, so actions/setup-dotnet with cache: true fails it in the post step',
      ])
    })

    it('finds the skipping run when the step is named first', () => {
      expect(
        problems(
          DOTNET,
          '        with:',
          '          cache: true',
          ...NUGET_CACHE,
          '      - name: Mutate the changed lines',
          '        if: always()',
          '        run: ./scripts/check.ps1 -Group mutation -Since ${{ github.sha }}',
        ),
      ).toEqual([
        'ci.yml  job build can restore nothing, so actions/setup-dotnet with cache: true fails it in the post step',
      ])
    })

    it('refuses a job with no NuGet cache at all', () => {
      expect(
        problems(DOTNET, '        with:', '          global-json-file: global.json', SKIPPING_RUN),
      ).toEqual([
        "ci.yml  job build can restore nothing and has no actions/cache step on ~/.nuget/packages keyed on hashFiles('**/packages.lock.json')",
      ])
    })

    it('refuses a NuGet cache step whose key leaves out the lock files', () => {
      expect(
        problems(
          DOTNET,
          '        with:',
          '          global-json-file: global.json',
          `      - uses: actions/cache@${SHA} # v6.1.0`,
          '        with:',
          '          path: ~/.nuget/packages',
          "          key: nuget-${{ runner.os }}-${{ hashFiles('**/*.csproj') }}",
          SKIPPING_RUN,
        ),
      ).toEqual([
        "ci.yml  job build can restore nothing and has no actions/cache step on ~/.nuget/packages keyed on hashFiles('**/packages.lock.json')",
      ])
    })

    it('treats the toolchain probe as a run that restores', () => {
      expect(
        problems(
          DOTNET,
          '        with:',
          '          cache: true',
          '      - run: ./scripts/check.ps1 -Group mutation -ToolProbe',
        ),
      ).toEqual([])
    })
  })

  it('accepts setup-node declaring a cache', () => {
    expect(problems(NODE, '        with:', '          cache: npm')).toEqual([])
  })

  it('refuses setup-node with no cache', () => {
    expect(problems(NODE, '        with:', '          node-version-file: app/.nvmrc')).toEqual([
      'ci.yml  job build runs actions/setup-node without cache',
    ])
  })

  it('says nothing about a job that provisions neither toolchain', () => {
    expect(problems('      - run: echo hi')).toEqual([])
  })
})

describe('findWorkflowLevelWrites', () => {
  // A workflow-level write reaches every job, so it behaves exactly like the narrowed grant until a second job
  // exists — nothing but this rule tells the two apart.
  const writes = (...permissionLines: string[]) =>
    findWorkflowLevelWrites(
      readWorkflow(
        [
          ...permissionLines,
          'jobs:',
          '  release:',
          '    timeout-minutes: 10',
          '    permissions:',
          '      contents: write',
          '      id-token: write',
          '    steps:',
          '      - run: echo hi',
        ].join('\n'),
        'release.yml',
      ),
      'release.yml',
    )

  it('accepts read-only workflow permissions with the writes on the job', () => {
    expect(writes('permissions:', '  contents: read')).toEqual([])
  })

  it('refuses a write at workflow level, naming the file and the scope', () => {
    expect(writes('permissions:', '  contents: read', '  id-token: write # sign')).toEqual([
      'release.yml  grants id-token: write to every job; declare it on the job that uses it',
    ])
  })

  it('refuses the write-all shorthand', () => {
    expect(writes('permissions: write-all')).toEqual([
      'release.yml  grants permissions: write-all to every job',
    ])
  })

  it('accepts the read-all and empty shorthands', () => {
    expect(writes('permissions: read-all')).toEqual([])
    expect(writes('permissions: {}')).toEqual([])
  })
})

describe('findSigningJobsRunningProjectCode', () => {
  // A job granted id-token: write hands every step the means to mint an OIDC token, so a dependency's install
  // script in that job could sign provenance for bytes the workflow never built. Nothing fails when the grant
  // sits beside the build; only this rule tells a job that holds it from one that may.
  const job = (permissionLines: string[], ...steps: string[]) =>
    findSigningJobsRunningProjectCode(
      readWorkflow(
        [
          'permissions:',
          '  contents: read',
          'jobs:',
          '  publish:',
          '    timeout-minutes: 10',
          ...permissionLines,
          '    steps:',
          ...steps,
        ].join('\n'),
        'release.yml',
      ),
      'release.yml',
    )

  const WRITES = [
    '    permissions:',
    '      contents: write # create the release',
    '      id-token: write',
    '      attestations: write',
  ]
  const DOWNLOAD = [
    `      - uses: actions/download-artifact@${SHA} # v8.0.2`,
    '        with:',
    '          name: installer',
  ]

  it('accepts a job that holds the writes and only downloads, attests and publishes', () => {
    expect(
      job(
        WRITES,
        ...DOWNLOAD,
        `      - uses: actions/attest@${SHA} # v4.2.2`,
        '      - name: Publish',
        '        run: |',
        "          $exe = Get-ChildItem installer -Filter '*Setup*.exe'",
        '          gh release create $env:GITHUB_REF_NAME $exe.FullName',
      ),
    ).toEqual([])
  })

  it('accepts a job that runs project code with nothing but read access', () => {
    expect(
      job(
        ['    permissions:', '      contents: read'],
        `      - uses: actions/checkout@${SHA} # v7.0.1`,
        '      - run: ./scripts/check.ps1',
      ),
    ).toEqual([])
  })

  it('refuses a checkout in a job holding id-token: write, naming the file, job, scope and step', () => {
    expect(
      job(
        ['    permissions:', '      id-token: write'],
        `      - uses: actions/checkout@${SHA} # v7.0.1`,
      ),
    ).toEqual([
      `release.yml  job publish holds id-token: write and runs project code (actions/checkout@${SHA}); attest and publish from a job that runs none`,
    ])
  })

  it('names every write scope the job holds', () => {
    expect(job(WRITES, '      - run: npm ci')).toEqual([
      'release.yml  job publish holds contents: write, id-token: write, attestations: write and runs project code (npm ci); attest and publish from a job that runs none',
    ])
  })

  it('refuses the write-all shorthand on the job', () => {
    expect(
      job(['    permissions: write-all'], '      - run: dotnet test SynapticLens.slnx'),
    ).toEqual([
      'release.yml  job publish holds write-all and runs project code (dotnet test SynapticLens.slnx); attest and publish from a job that runs none',
    ])
  })

  it('reads past the first line of a block run', () => {
    expect(
      job(
        WRITES.slice(0, 2),
        '      - name: Verify',
        '        shell: pwsh',
        '        run: |',
        "          Write-Host 'verifying'",
        '          ./scripts/check.ps1 -Group smoke',
      ),
    ).toEqual([
      "release.yml  job publish holds contents: write and runs project code (Write-Host 'verifying' ./scripts/check.ps1 -Group smoke); attest and publish from a job that runs none",
    ])
  })

  it.each([
    [`      - uses: actions/setup-node@${SHA} # v7.1.0`],
    [`      - uses: actions/setup-dotnet@${SHA} # v6.0.0`],
    ['      - uses: ./.github/actions/build'],
    ['      - run: node app/scripts/report.mjs'],
    ['      - run: npx electron-builder'],
    ['      - run: pwsh -File scripts/package.ps1'],
  ])('counts %s as project code', (step) => {
    expect(job(['    permissions:', '      attestations: write'], step)).toHaveLength(1)
  })

  it('leaves a write that cannot sign or publish to the rules of the job that needs it', () => {
    expect(
      job(
        ['    permissions:', '      pull-requests: write', '      issues: write'],
        `      - uses: actions/checkout@${SHA} # v7.0.1`,
        '      - run: node app/scripts/post-mutation-survivors.mjs',
      ),
    ).toEqual([])
  })
})

describe('readWorkflow', () => {
  it('reads workflow-level permissions without taking a job-level block for them', () => {
    const wf = readWorkflow(
      [
        'permissions:',
        '  contents: read # default',
        'jobs:',
        '  build:',
        '    permissions:',
        '      attestations: write',
        '    steps:',
        '      - run: echo hi',
      ].join('\n'),
      'ci.yml',
    )
    expect(wf.hasPermissions).toBe(true)
    expect(wf.permissions).toEqual({ contents: 'read' })
    expect(wf.jobs.build.permissions).toEqual({ attestations: 'write' })
  })

  it('reads a block run whole and keeps env values out of with', () => {
    const wf = readWorkflow(
      [
        'jobs:',
        '  build:',
        '    steps:',
        `      - uses: actions/attest@${SHA} # v4.2.2`,
        '        with:',
        '          subject-path: |',
        '            installer/*.exe',
        '      - name: Publish',
        '        env:',
        '          GH_TOKEN: x',
        '        run: |',
        '          one',
        '',
        '          # a comment inside the script',
        '          two',
      ].join('\n'),
      'release.yml',
    )
    expect(wf.jobs.build.steps).toEqual([
      { uses: `actions/attest@${SHA} # v4.2.2`, run: '', with: { 'subject-path': '|' } },
      { uses: '', run: '|\none\ntwo', with: {} },
    ])
  })

  it('throws on content under jobs: before any job is named', () => {
    expect(() => readWorkflow(['jobs:', '    timeout-minutes: 5'].join('\n'), 'ci.yml')).toThrow(
      'ci.yml:2 content under jobs: before any job was named',
    )
  })
})
