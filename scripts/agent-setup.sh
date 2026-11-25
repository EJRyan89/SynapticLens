#!/usr/bin/env bash
# Provisions a Linux agent container with the toolchain scripts/check.ps1's default gating set needs: pwsh, the
# .NET SDK global.json pins, the Node major app/.nvmrc names, and app/node_modules. CI's gating jobs run on
# ubuntu-latest, so a container provisioned by this runs what CI runs; what it cannot reach is stated in
# docs/reference/commands.md, "Agent environments".
#
# **One script, a one-line wrapper per agent runtime.** Claude Code runs it from a SessionStart hook in
# .claude/settings.json, Copilot from .github/workflows/copilot-setup-steps.yml, and Codex from its environment's
# setup script. check-ai-config.mjs fails when a tracked wrapper stops calling it.
#
# Idempotent: every step checks before it installs, so a wrapper can run it on every session start and a
# second wrapper in the same environment finds nothing left to do. A step that fails does not stop the others,
# and the summary at the end names what is missing, which checks that costs, and — for a refused download —
# the host an environment's network policy has to allow.
#
# Always invoked as `bash scripts/agent-setup.sh`, so it never depends on the executable bit surviving a
# Windows checkout.
set -uo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
log="${TMPDIR:-/tmp}/synapticlens-agent-setup.log"
: >"$log"

tools_dir="$HOME/.local/share/synapticlens"
dotnet_dir="$HOME/.dotnet"

ready=()
missing=()
path_dirs=()

# Puts a directory ahead of everything already on PATH, here and — through persist_environment — for the agent.
use_dir() {
  local dir
  for dir in "${path_dirs[@]}"; do
    [ "$dir" = "$1" ] && return
  done
  export PATH="$1:$PATH"
  path_dirs=("$1" "${path_dirs[@]}")
}

as_root() {
  if [ "$(id -u)" -eq 0 ]; then
    "$@"
  elif command -v sudo >/dev/null 2>&1; then
    sudo "$@"
  else
    echo "needs root, and sudo is not available: $*" >>"$log"
    return 1
  fi
}

# A failed download prints its host and what came back, and nothing more. An egress proxy refusing a host outside
# its allowlist answers 403 — but so does it for a host that does not exist, so the callers suggest the network
# settings conditionally rather than naming a cause this cannot tell apart.
fetch() {
  local url="$1" dest="$2" host status rc
  host="${url#*://}"
  host="${host%%/*}"
  status="$(curl -sSL --retry 2 -o "$dest" -w '%{http_code}' "$url" 2>>"$log")"
  rc=$?
  if [ "$rc" -eq 0 ] && [ "${status:0:1}" = "2" ]; then
    return 0
  fi
  if [ "$status" = "000" ]; then
    echo "$host (curl exit $rc)"
  else
    echo "$host (HTTP $status)"
  fi
  return 1
}

# ---------------------------------------------------------------------------------------------------------------
# pwsh — every check.ps1 group runs under it.
# ---------------------------------------------------------------------------------------------------------------
provision_pwsh() {
  if command -v pwsh >/dev/null 2>&1; then
    ready+=("pwsh $(pwsh -NoProfile -Command '$PSVersionTable.PSVersion.ToString()' 2>/dev/null)")
    return
  fi

  # Read in a subshell, so the file's own variables (NAME, VERSION, ...) stay out of this script's scope.
  local id version_id
  id="$( (. /etc/os-release && echo "${ID:-}") 2>/dev/null)"
  version_id="$( (. /etc/os-release && echo "${VERSION_ID:-}") 2>/dev/null)"
  if [ "$id" != "ubuntu" ] && [ "$id" != "debian" ]; then
    missing+=("pwsh: not installed, and this script installs it only on Ubuntu or Debian (found '${id:-unknown}'). Every check.ps1 group needs it.")
    return
  fi

  local deb host
  deb="$(mktemp --suffix=.deb)"
  if ! host="$(fetch "https://packages.microsoft.com/config/$id/$version_id/packages-microsoft-prod.deb" "$deb")"; then
    missing+=("pwsh: could not download Microsoft's package feed from $host. If the environment restricts network access, allow packages.microsoft.com. Every check.ps1 group needs pwsh.")
    rm -f "$deb"
    return
  fi

  # Refreshing only Microsoft's list keeps an unreachable third-party source elsewhere on the machine from
  # failing an install that never needed it.
  if as_root dpkg -i "$deb" >>"$log" 2>&1 &&
    as_root apt-get update -o Dir::Etc::sourcelist=sources.list.d/microsoft-prod.list \
      -o Dir::Etc::sourceparts=- -o APT::Get::List-Cleanup=0 >>"$log" 2>&1 &&
    as_root env DEBIAN_FRONTEND=noninteractive apt-get install -y powershell >>"$log" 2>&1 &&
    command -v pwsh >/dev/null 2>&1; then
    ready+=("pwsh $(pwsh -NoProfile -Command '$PSVersionTable.PSVersion.ToString()' 2>/dev/null) (installed)")
  else
    missing+=("pwsh: the install failed; see $log. Every check.ps1 group needs it.")
  fi
  rm -f "$deb"
}

# ---------------------------------------------------------------------------------------------------------------
# .NET — the SDK global.json pins, resolved the way CI's setup-dotnet resolves it.
# ---------------------------------------------------------------------------------------------------------------
dotnet_satisfies_global_json() {
  command -v dotnet >/dev/null 2>&1 && (cd "$repo" && dotnet --version) >/dev/null 2>&1
}

provision_dotnet() {
  # An SDK this script installed earlier in the same container is reused before anything is downloaded.
  if [ -x "$dotnet_dir/dotnet" ]; then
    use_dir "$dotnet_dir"
    export DOTNET_ROOT="$dotnet_dir"
  fi

  # `dotnet --version` run from the repository root fails unless an installed SDK satisfies global.json's
  # version and roll-forward policy — so it is the same question CI's setup-dotnet answers, asked the same way.
  if dotnet_satisfies_global_json; then
    ready+=(".NET SDK $(cd "$repo" && dotnet --version)")
    return
  fi

  local installer host
  installer="$(mktemp --suffix=.sh)"
  # dot.net redirects the installer to builds.dotnet.microsoft.com, which also serves the SDK itself.
  if ! host="$(fetch "https://dot.net/v1/dotnet-install.sh" "$installer")"; then
    missing+=(".NET SDK: could not download the installer from $host. If the environment restricts network access, allow dot.net and builds.dotnet.microsoft.com. The backend, deadcode and mutation groups need it.")
    rm -f "$installer"
    return
  fi

  if bash "$installer" --jsonfile "$repo/global.json" --install-dir "$dotnet_dir" --no-path >>"$log" 2>&1; then
    use_dir "$dotnet_dir"
    export DOTNET_ROOT="$dotnet_dir"
  fi
  rm -f "$installer"

  if dotnet_satisfies_global_json; then
    ready+=(".NET SDK $(cd "$repo" && dotnet --version) (installed)")
  else
    missing+=(".NET SDK: the install did not produce an SDK global.json accepts; see $log. The backend, deadcode and mutation groups need it.")
  fi
}

# ---------------------------------------------------------------------------------------------------------------
# Node — the major app/.nvmrc names, which is what CI's setup-node installs.
# ---------------------------------------------------------------------------------------------------------------
node_major() {
  command -v node >/dev/null 2>&1 && node -p 'process.versions.node.split(".")[0]' 2>/dev/null
}

provision_node() {
  local want
  want="$(tr -d ' \r\n' <"$repo/app/.nvmrc")"
  want="${want#v}"
  want="${want%%.*}"

  local dir="$tools_dir/node-v$want"
  if [ -x "$dir/bin/node" ]; then
    use_dir "$dir/bin"
  fi
  if [ "$(node_major)" = "$want" ]; then
    ready+=("Node $(node --version)")
    return
  fi

  local arch
  case "$(uname -m)" in
    x86_64) arch=x64 ;;
    aarch64 | arm64) arch=arm64 ;;
    *) arch="" ;;
  esac

  # The release is checked against the SHASUMS256.txt published beside it, so a truncated or substituted
  # download is refused rather than unpacked onto PATH.
  local sums tarball host="" name expected
  sums="$(mktemp)"
  tarball="$(mktemp --suffix=.tar.xz)"
  if [ -z "$arch" ]; then
    echo "no Node release for $(uname -m)" >>"$log"
  elif host="$(fetch "https://nodejs.org/dist/latest-v$want.x/SHASUMS256.txt" "$sums")"; then
    name="$(grep -o "node-v[0-9.]*-linux-$arch\.tar\.xz" "$sums" | head -n 1)"
    expected="$(awk -v n="$name" '$2 == n { print $1 }' "$sums")"
    if [ -n "$name" ] && host="$(fetch "https://nodejs.org/dist/latest-v$want.x/$name" "$tarball")"; then
      if [ "$(sha256sum "$tarball" | cut -d ' ' -f 1)" = "$expected" ]; then
        rm -rf "$dir" && mkdir -p "$dir" && tar -xJf "$tarball" -C "$dir" --strip-components=1 && use_dir "$dir/bin"
      else
        echo "$name did not match its published checksum" >>"$log"
      fi
    fi
  fi
  rm -f "$sums" "$tarball"

  if [ "$(node_major)" = "$want" ]; then
    ready+=("Node $(node --version) (installed)")
  elif command -v node >/dev/null 2>&1; then
    # Still usable — package.json's engines floor is lower than CI's pin — so this is reported, not missing.
    ready+=("Node $(node --version), not the v$want CI uses${host:+: could not download from $host}")
  else
    missing+=("Node: not installed${host:+, and could not download from $host}. Every npm-based check needs it.")
  fi
}

# ---------------------------------------------------------------------------------------------------------------
# app/node_modules — installed only when absent, the same condition check.ps1's docs group uses, so a working
# tree's modules are never wiped by a session starting.
# ---------------------------------------------------------------------------------------------------------------
provision_node_modules() {
  if [ -d "$repo/app/node_modules" ]; then
    ready+=("app/node_modules (present)")
    return
  fi
  if ! command -v npm >/dev/null 2>&1; then
    missing+=("app/node_modules: npm is not available.")
    return
  fi
  if (cd "$repo/app" && npm ci --no-audit --no-fund) >>"$log" 2>&1; then
    ready+=("app/node_modules (npm ci)")
  else
    missing+=("app/node_modules: npm ci failed; see $log. The frontend, docs, duplication and deadcode groups need it.")
  fi
}

# ---------------------------------------------------------------------------------------------------------------
# Hands the directories this script put on PATH to the agent. Each runtime carries environment across from its
# setup phase differently, and one that does not carry it at all gets the line in ~/.bashrc.
# ---------------------------------------------------------------------------------------------------------------
persist_environment() {
  [ "${#path_dirs[@]}" -eq 0 ] && return

  local joined
  joined="$(
    IFS=:
    echo "${path_dirs[*]}"
  )"
  local exports="export PATH=\"$joined:\$PATH\""
  [ -n "${DOTNET_ROOT:-}" ] && exports="$exports; export DOTNET_ROOT=\"$DOTNET_ROOT\""

  if [ -n "${CLAUDE_ENV_FILE:-}" ]; then
    echo "$exports" >>"$CLAUDE_ENV_FILE"
  elif [ -n "${GITHUB_PATH:-}" ]; then
    local dir
    for dir in "${path_dirs[@]}"; do
      echo "$dir" >>"$GITHUB_PATH"
    done
    [ -n "${DOTNET_ROOT:-}" ] && [ -n "${GITHUB_ENV:-}" ] && echo "DOTNET_ROOT=$DOTNET_ROOT" >>"$GITHUB_ENV"
  else
    local marker="# synapticlens agent-setup"
    local rc="$HOME/.bashrc"
    touch "$rc"
    # Replaces the line an earlier run wrote rather than stacking another beside it.
    { grep -v "$marker\$" "$rc" || true; } >"$rc.tmp" && mv "$rc.tmp" "$rc"
    echo "$exports $marker" >>"$rc"
  fi
}

provision_pwsh
provision_dotnet
provision_node
provision_node_modules
persist_environment

echo "SynapticLens agent setup:"
for item in "${ready[@]}"; do
  echo "  ready    $item"
done
for item in "${missing[@]}"; do
  echo "  MISSING  $item"
done

if [ "${#missing[@]}" -gt 0 ]; then
  echo "Checks that need a missing tool cannot run in this session; say so rather than reporting them green."
  exit 1
fi
