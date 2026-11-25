// Claude Code PreToolUse hook: refuses an edit to the hub checkout, and a git command that would move the hub's
// HEAD or write its index or tree. Declared in .claude/settings.json; inert unless this clone opted in with
// `git config synapticlens.hubGuard true`. What it judges, and what it cannot, is in app/scripts/lib/hub-guard.mjs
// and .claude/skills/orchestrate/SKILL.md.
//
// **Always exits 0.** A refusal is the JSON decision on stdout; anything the guard could not judge is a note on
// stderr and an allowed call. Exit 2 would also refuse, but a crash that happened to exit 2 would then block
// every tool — so the one way out of this script that refuses is the one this script writes on purpose.
import { decide } from './lib/hub-guard.mjs'

const chunks = []
for await (const chunk of process.stdin) {
  chunks.push(chunk)
}

let verdict
try {
  verdict = decide(JSON.parse(Buffer.concat(chunks).toString('utf8')))
} catch (error) {
  verdict = { deny: null, notes: [`the hook failed and allowed the call: ${error.message}`] }
}

for (const note of verdict.notes) {
  console.error(`hub guard: ${note}`)
}
if (verdict.deny !== null) {
  console.log(
    JSON.stringify({
      hookSpecificOutput: {
        hookEventName: 'PreToolUse',
        permissionDecision: 'deny',
        permissionDecisionReason: verdict.deny,
      },
    }),
  )
}
