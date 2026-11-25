# SynapticLens — IHE HL7 Toolbox

A desktop application for working with HL7 v2.x message streams, built as an Electron + React frontend over a .NET 10 backend. It has four complementary capabilities:

- **Simulator** — replays HL7 message streams *to* a configurable endpoint (TCP / UDP / HTTP, with TLS or HTTPS over TCP and HTTP) with high timing fidelity, preserving original inter-message cadence (or a fixed rate).
- **Receiver** — receives inbound HL7 *from* an endpoint, returns ACKs, and displays a live feed and/or writes a capture file. Multiple receivers run in parallel.
- **Generator** — synthesizes a conformant message set from a spec (type, count, routing, patient, interval), so a source can be produced rather than hand-authored.
- **Validator** — checks a message set (imported file, promoted capture or generated set) against a chosen conformance target: per-message findings, plus a set-level compliance rollup with per-device stream tracking and temporal gap analysis.

Simulator and Receiver are inverses of one capability and are kept in feature parity through shared building blocks; Generator and Validator are the write/read inverses of another. **Transport is pluggable** (TCP/UDP/HTTP) and **role is decoupled from direction** — for TCP, either end can act as client or server.

Which HL7 editions and IHE profiles it validates and generates against is listed in [docs/reference/supported-standards.md](docs/reference/supported-standards.md), which is generated from the code's own catalogues and so cannot drift from them.

> **Status:** all four have workspace tabs. Analysis has no tab of its own and is not meant to get one — `SynapticLens.Hl7.Analyzer` (`POST /api/analysis`) is the same findings rolled up, so the Validator issues both calls against the one target it holds and renders the rollup above the findings.

See [docs/reference/design.md](docs/reference/design.md) for the full design and rationale, [docs/](docs/README.md) for the documentation index, and [CONTRIBUTING.md](CONTRIBUTING.md) for onboarding.

## Architecture

```
SynapticLens.Api (ASP.NET Core host: minimal API + SignalR)
   ├── SynapticLens.Hl7.Simulator   ┐
   ├── SynapticLens.Hl7.Receiver    ├─ independent HL7 domains
   ├── SynapticLens.Hl7.Analyzer    │
   └── SynapticLens.Hl7.Generator   ┘
            │
   SynapticLens.Hl7.Core   (parser · encoder · validator · path · codecs · ACK · message structures)
            │
   SynapticLens.Core       (protocol-agnostic: transport TCP/UDP/HTTP · timing · streaming)

   SynapticLens.Hl7.Worker (out-of-process runner for high-frequency streams)
   app/                    (Electron + React + Tailwind frontend)
```

- `Core` knows nothing about HL7; a future protocol slots in as `SynapticLens.<Proto>.*` reusing it.
- The Electron renderer is a display/command layer; the .NET backend holds all state. The main process spawns the API and discovers its dynamic port from stdout.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) 22+ (built with 24 LTS)

## Build & test

Backend (from the repo root):

```sh
dotnet build SynapticLens.slnx
dotnet test  SynapticLens.slnx
```

Frontend (from `app/`) — a TypeScript (React) app; these are the CI-gated checks:

```sh
npm install
npm run typecheck   # tsc --noEmit (strict)
npm run lint        # ESLint (+ typescript-eslint)
npm run i18n:check  # every t() key resolves against the en catalog
npm test            # Vitest
npm run build       # Vite
```

The OpenAPI contract types are generated from `openapi.json` with `npm run api:types` (→ `app/src/api/schema.d.ts`); regenerate after any backend REST change. Forgetting to is a build failure rather than a silent one — the frontend checks regenerate the file and fail if what is committed differs.

## Run (development)

One command, from the repo root **or** `app/`:

```sh
npm start
```

This builds the backend if needed, starts the Vite dev server, and launches Electron pointed at it (quitting both when the window closes). The Electron main process spawns the apphost `src/SynapticLens.Api/bin/Debug/net10.0/SynapticLens.Api.exe` (falling back to `dotnet <dll>` if it isn't built), reads its `SYNAPTICLENS_LISTENING <port>` line, and exposes the port to the renderer.

`npm run dev` (Vite only, renderer in a browser) and `npm run electron` remain available for running the pieces individually. For debugging, `npm run start:debug` is the same launch with Electron's main-process inspector on `:9229` — see [CONTRIBUTING.md](CONTRIBUTING.md) → *Running & debugging* for the attach flow. (The app runs in Electron, not a plain browser — the renderer depends on the `window.synapticLens` preload bridge.)

Running the API standalone (it prints its port to stdout):

```sh
dotnet run --project src/SynapticLens.Api
```

## Packaging

One command packages the app for the platform it runs on (publishes the API + Worker self-contained into `publish/api`, builds the renderer, and runs electron-builder): the installer on Windows, an ad-hoc-signed `SynapticLens.app` on an Apple Silicon Mac, and an unpacked directory with no installer on Linux. There is no cross-building, so the Windows installer comes from a Windows machine. From the repo root **or** `app/`:

```sh
npm run package
```

> The repo root has a small `package.json` whose scripts (`dev`, `build`, `test`, `dist`, `package`, `icon`) just delegate into `app/`, so the common commands work from either directory. (`npm install` at the root also installs the app's dependencies.)

On Windows the installer lands at `app/release/SynapticLens Setup <version>.exe` and the unpacked app in `app/release/win-unpacked/`; [`docs/reference/commands.md`](docs/reference/commands.md) (*Packaging*) has what each platform produces and where. The packaging logic lives in [scripts/package.ps1](scripts/package.ps1) (the source of truth; takes an optional `-Configuration`, and a `-Runtime` that defaults to the host's and has to match it). It needs PowerShell 7 (`pwsh`), new enough to support `$PSNativeCommandUseErrorActionPreference` — 7.4 and later, or 7.3 with that experimental feature enabled. The script checks on startup and says so rather than running without the guard that stops it at a failed publish or install.

> The build is not signed with a trusted code-signing certificate, so Windows SmartScreen will warn on first run.

The app icon is generated from [app/build/icon.svg](app/build/icon.svg) (the source of truth). After editing the SVG, regenerate the `.ico`/`.png` with `npm run icon` (from `app/`).

## Repository layout

```
src/      .NET projects (Core, Hl7.Core, Hl7.Simulator, Hl7.Receiver, Hl7.Analyzer, Hl7.Generator, Hl7.Worker, Api)
tests/    xUnit test projects (one per library) + shared HL7 fixtures
app/      Electron + React + Tailwind frontend
docs/     guidelines/ (how we work) + reference/ (design.md, spec-conformance.md, generated matrix) — see docs/README.md
```

## Scope notes

- HL7 **v2.x** only (no v3/CDA/FHIR). The Receiver is a test/capture endpoint, not a clinical repository.
- Captures persist only to user-chosen files; analysis is per-session (no database).

## AI agent support

[`CLAUDE.md`](CLAUDE.md) is the canonical repository guidance. Claude Code reads it directly; Codex reads the
same file through [`.codex/config.toml`](.codex/config.toml), so the two runtimes do not maintain competing
instruction copies.

Guidance that belongs to one tree lives in a nested `CLAUDE.md` beside it — [`src/`](src/CLAUDE.md) for the
backend libraries, [`app/src/`](app/src/CLAUDE.md) for the renderer, [`app/electron/`](app/electron/CLAUDE.md) for
the main process — which keeps the root to what spans more
than one. **The two runtimes reach those differently**: Claude Code loads one automatically on touching its
tree, while Codex loads a single project document and never sees them, so the root names every branch and a
session working there opens it. That table is gated, below.

The canonical workflows live in [`.claude/skills`](.claude/skills). Lightweight discovery adapters under
[`.agents/skills`](.agents/skills) expose those same skills to Codex and point back to the Claude files for all
instructions and supporting resources. Invoke a skill as `/name` in Claude Code or `$name` in Codex. The
`docs:check` gate validates that Codex can load every byte of `CLAUDE.md`, that the configured limit does not
exceed Codex's own 32 KiB default — so an unconfigured session still reads the whole file, and room is made by
moving a section into a branch rather than by raising the number — that every nested `CLAUDE.md` is named in
the root's table and every name in it exists, that no root instruction file shadows the fallback, and that the
skill trees retain one-to-one adapter coverage, matching discovery metadata, and canonical pointers.

## Support

SynapticLens is free and open source, and stays that way. If it's been useful to you, a coffee is welcome — [ko-fi.com/ejryan89](https://ko-fi.com/ejryan89).

## License

MIT — see [LICENSE](LICENSE). The grant covers this project's own work, not the third-party data it bundles,
which `LICENSE` lists: the tables extracted from the HL7 v2.5.1 and v2.6 standards (HL7's copyright, which this
project holds no licence to grant), the IHE-published profiles (Apache-2.0), and the NIST-published exports.
[standards/README.md](standards/README.md) states the basis for each.
