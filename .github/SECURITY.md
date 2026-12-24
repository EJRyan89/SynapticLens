# Security policy

## Supported versions

A fix lands on `main` and ships in the next release. Only `main` and the latest release are supported, so check
whether the issue reproduces on one of them before reporting it.

## Reporting a vulnerability

Use this repository's **Security** tab → **Report a vulnerability**
([direct link](https://github.com/EJRyan89/SynapticLens/security/advisories/new)) to report a suspected
vulnerability privately. Do not open a public issue, and do not disclose the details anywhere public.

Include enough to reproduce and assess it:

- the affected release or commit;
- the operating system and the relevant tool versions;
- the smallest reproduction, with the transport, role and conformance target involved;
- what you expected and what happened;
- the impact and the preconditions an attacker needs; and
- any mitigation you suggest.

**Use synthetic HL7 messages only.** Never attach real patient data, and leave out credentials, tokens,
private keys, personal configuration and the contents of private repositories. The Generator
produces a message set that can stand in for a real one.

The maintainer assesses the report, coordinates the fix and its disclosure, and credits reporters who want
attribution. No response or remediation deadline is guaranteed.

## Security-sensitive areas

Report privately anything that crosses one of these boundaries:

- **The local API.** Every request carries a per-launch token, and that token is its only real control —
  loopback keeps the network out but not a browser on the same machine. A request that succeeds without it, a
  way to read it, or a cross-origin page reaching the API is a vulnerability.
- **Untrusted network input.** A Receiver accepts HL7 from whoever can reach its endpoint over TCP, UDP or
  HTTP. Input that crashes or hangs the process, exhausts its memory, or reaches a file write outside the
  location the user chose is in scope.
- **TLS.** A connection configured as encrypted that runs in plaintext, or a certificate check that passes when
  it should fail.
- **The Electron shell.** Renderer content reaching Node, the file system or the preload bridge beyond what the
  bridge exposes.
- **Disclosure.** Message content, tokens or paths written to logs, captures, generated files, archives or
  diagnostics where the user did not ask for them.

A defect with no security impact, and a feature request, go through ordinary issues.
