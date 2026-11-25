// Re-creates this repository's open issues in the public repository, for `docs/reference/going-public.md`'s
// setup step 4. GitHub cannot transfer an issue from a private repository to a public one, and this repository is
// deleted after the move, so the copy is the only record those issues keep — and it runs once.
//
// **Two passes, because a number is only known once its issue exists.** An older issue cites a newer one (a
// tracking issue names the fix opened after it), so the first pass creates every issue with a placeholder body
// and records its new number, and the second writes the real title, body and comments with every `#N` rewritten
// through that map. Predicting the numbers instead would hold only while nothing else in the new repository
// takes one, and a pull request or a first CI report shares the same sequence.
//
// **What the rewrite cannot do is refused, never guessed.** A cited issue that is not copied, a decision record,
// a commit or a branch from here names nothing there, and what replaces it — the fact it stood for — is a sentence
// someone has to write. So those pointers are reported, and the person running the copy supplies each
// replacement as an override; the copy refuses to start while any remain.
//
// Pure: GitHub arrives as an interface, so every rule and both passes are unit-tested without a live repository.
// Same arrangement as scheduled-failure.mjs.

import { bareCitations } from './issue-refs.mjs'
import { TRACKING_LABEL } from './scheduled-failure.mjs'

/** What a newly created issue says until the second pass writes its text. */
const PLACEHOLDER_BODY = '_Being copied from the private repository; its text follows._'

/** The task branch kinds `npm run worktree` creates, and Dependabot's. */
const BRANCH = /(?<![\w./-])(?:feat|fix|inv|dependabot)\/[\w./-]*\w/g
const DECISION_RECORD = /\bADR[- ]?\d{1,4}\b|\bdocs\/adr\/\d{4}/g
const COMMIT = /`([0-9a-f]{7,40})`|\b(?:[Aa]t|[Cc]ommit)\s+([0-9a-f]{7,40})\b/g

function escapeRegExp(text) {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

/** Any URL into `repo`, ending where the URL does and not at the punctuation after it. */
function repoUrls(repo) {
  return new RegExp(`https?://github\\.com/${escapeRegExp(repo)}(?![\\w.-])[^\\s)>\\]"'\`]*`, 'gi')
}

/** A link to one of `repo`'s issues or pull requests, capturing the number. */
function itemLinks(repo) {
  return new RegExp(
    `https?://github\\.com/${escapeRegExp(repo)}/(?:issues|pull)/(\\d+)(?!\\d)`,
    'gi',
  )
}

/**
 * The open issues to copy, oldest first: pull requests and scheduled-failure reports are left out, the second
 * because the reporter in the new repository opens its own.
 */
export function selectIssues(issues) {
  return issues
    .filter((issue) => !issue.isPullRequest && !issue.labels.includes(TRACKING_LABEL))
    .sort((a, b) => a.createdAt.localeCompare(b.createdAt) || a.number - b.number)
}

/**
 * Every pointer in `text` that would name nothing — or something else — in the new repository, in the order they
 * appear, as `{ kind, text }`.
 *
 * A `#N` counts only up to `highestNumber`, the newest issue or pull request here, because a higher number names
 * nothing in either repository; below the two-digit floor `bareCitations` keeps, it is ordinary content.
 */
export function findPointers(text, { copied, highestNumber, sourceRepo }) {
  const found = []
  for (const citation of bareCitations(text)) {
    if (citation.number <= highestNumber && !copied.has(citation.number)) {
      found.push({ at: citation.at, kind: 'not-copied', text: citation.text })
    }
  }
  for (const m of text.matchAll(DECISION_RECORD))
    found.push({ at: m.index, kind: 'decision-record', text: m[0] })
  for (const m of text.matchAll(COMMIT)) {
    const hash = m[1] ?? m[2]
    // A hash has both: a run of digits is a number, and a run of letters is a word such as `deadbeef`.
    if (/[a-f]/.test(hash) && /\d/.test(hash))
      found.push({ at: m.index, kind: 'commit', text: hash })
  }
  for (const m of text.matchAll(BRANCH)) found.push({ at: m.index, kind: 'branch', text: m[0] })
  for (const m of text.matchAll(repoUrls(sourceRepo))) {
    const url = m[0].replace(/[.,;:]+$/, '')
    const item = /\/(?:issues|pull)\/(\d+)(?!\d)/.exec(url)
    if (!item || !copied.has(Number(item[1]))) found.push({ at: m.index, kind: 'link', text: url })
  }
  return found.sort((a, b) => a.at - b.at).map(({ kind, text: t }) => ({ kind, text: t }))
}

/**
 * `text` with every copied issue's number replaced by its number in the target, as `#N` and as a link — in code
 * as well as prose, because a number in a code block still names the wrong issue there.
 *
 * `map` takes an old number to the new one; any value works, which is how a dry run shows `#<new:N>`. Each number
 * is replaced once, in one pass, so a new number that is also some old one is not rewritten a second time.
 */
export function rewriteText(text, map, sourceRepo, targetRepo) {
  const linked = text.replace(itemLinks(sourceRepo), (whole, number) =>
    map.has(Number(number))
      ? `https://github.com/${targetRepo}/issues/${map.get(Number(number))}`
      : whole,
  )
  let out = ''
  let from = 0
  for (const citation of bareCitations(linked)) {
    if (!map.has(citation.number)) continue
    out += `${linked.slice(from, citation.at)}#${map.get(citation.number)}`
    from = citation.at + citation.text.length
  }
  return out + linked.slice(from)
}

function day(timestamp) {
  return timestamp.slice(0, 10)
}

/**
 * The copied issue's body: a line saying where it came from, then the original.
 *
 * One account posts the whole copy, so this line is the only record of who opened it. The login is written
 * without `@`, which would notify that account of every issue copied.
 */
export function renderIssue({ author, createdAt, body }) {
  const who = author ?? 'a deleted account'
  const header = `_Copied from the private repository, where ${who} opened it on ${day(createdAt)}._`
  return body ? `${header}\n\n${body}` : header
}

/** A copied comment: a line naming who wrote it and when, without `@`, then the original. */
export function renderComment({ author, createdAt, body }) {
  const who = author ?? 'A deleted account'
  return `_${who} commented on ${day(createdAt)}._\n\n${body}`
}

/** `text` with every occurrence of `find` replaced, and how many there were. */
function replaceAll(text, find, replace) {
  const parts = text.split(find)
  return { text: parts.join(replace), count: parts.length - 1 }
}

/**
 * The selected issues with their overrides applied, and every problem that stops the copy: an unresolved
 * pointer, an override that matches nothing, or one for an issue that is not being copied.
 *
 * An override that matches nothing is a problem rather than a no-op, because the issue it was written for has
 * changed since, and the pointer it was meant to resolve may be back in another form.
 */
export function prepareCopy({ issues, highestNumber, sourceRepo, overrides = {} }) {
  const selected = selectIssues(issues)
  const copied = new Set(selected.map((issue) => issue.number))
  const problems = []

  for (const key of Object.keys(overrides)) {
    if (!copied.has(Number(key)))
      problems.push(`${key}: override for an issue that is not being copied`)
  }

  const prepared = selected.map((issue) => {
    let { title, body } = issue
    let comments = issue.comments.map((comment) => ({ ...comment }))
    for (const { find, replace } of overrides[String(issue.number)] ?? []) {
      const t = replaceAll(title, find, replace)
      const b = replaceAll(body, find, replace)
      const c = comments.map((comment) => replaceAll(comment.body, find, replace))
      title = t.text
      body = b.text
      comments = comments.map((comment, i) => ({ ...comment, body: c[i].text }))
      if (t.count + b.count + c.reduce((sum, r) => sum + r.count, 0) === 0) {
        problems.push(`${issue.number}: override matches nothing: ${find}`)
      }
    }

    const places = [
      ['title', title],
      ['body', body],
      ...comments.map((comment, i) => [`comment ${i + 1}`, comment.body]),
    ]
    for (const [where, text] of places) {
      for (const pointer of findPointers(text, { copied, highestNumber, sourceRepo })) {
        problems.push(`${issue.number} ${where}: ${pointer.kind} ${pointer.text}`)
      }
    }
    return { ...issue, title, body, comments }
  })

  return { issues: prepared, problems }
}

/** What the copy would post for each issue, with every new number shown as `<new:N>`; nothing is written. */
export function previewCopy(prepared, sourceRepo) {
  const map = new Map(prepared.issues.map((issue) => [issue.number, `<new:${issue.number}>`]))
  const rewrite = (text) => rewriteText(text, map, sourceRepo, '<target>')
  return prepared.issues.map((issue) => ({
    number: issue.number,
    title: rewrite(issue.title),
    labels: issue.labels,
    body: rewrite(renderIssue(issue)),
    comments: issue.comments.map((comment) => rewrite(renderComment(comment))),
  }))
}

/**
 * Copies the prepared issues to `target`, resuming from `state`.
 *
 * **Every check that can refuse runs before the first write**: an unresolved pointer, and a label the target
 * does not have — creating one would otherwise fail halfway, with half the issues already public.
 *
 * **`state` is saved after every write**, so a run that stops is resumed by running it again: an issue already
 * created is not created twice, and a comment already posted is not posted twice. What it cannot cover is a
 * write GitHub completed whose response never arrived; that one issue is checked by hand.
 */
export async function copyIssues({ prepared, target, state, saveState, sourceRepo, targetRepo }) {
  if (prepared.problems.length > 0) {
    throw new Error(`Unresolved before copying:\n  ${prepared.problems.join('\n  ')}`)
  }
  const needed = [...new Set(prepared.issues.flatMap((issue) => issue.labels))]
  const existing = new Set(await target.listLabels())
  const missing = needed.filter((label) => !existing.has(label))
  if (missing.length > 0)
    throw new Error(`Labels missing from ${targetRepo}: ${missing.join(', ')}`)

  for (const issue of prepared.issues) {
    if (state.issues[issue.number]) continue
    const number = await target.createIssue({
      title: issue.title,
      body: PLACEHOLDER_BODY,
      labels: issue.labels,
    })
    state.issues[issue.number] = { number, bodySet: false, commentsPosted: 0 }
    saveState(state)
  }

  const map = new Map(
    prepared.issues.map((issue) => [issue.number, state.issues[issue.number].number]),
  )
  const rewrite = (text) => rewriteText(text, map, sourceRepo, targetRepo)

  for (const issue of prepared.issues) {
    const entry = state.issues[issue.number]
    if (!entry.bodySet) {
      await target.updateIssue(entry.number, {
        title: rewrite(issue.title),
        body: rewrite(renderIssue(issue)),
      })
      entry.bodySet = true
      saveState(state)
    }
    for (let i = entry.commentsPosted; i < issue.comments.length; i++) {
      await target.createComment(entry.number, rewrite(renderComment(issue.comments[i])))
      entry.commentsPosted = i + 1
      saveState(state)
    }
  }
}
