#!/usr/bin/env bash
# SPDX-FileCopyrightText: 2026 MeowSharp Development Team
# SPDX-License-Identifier: Apache-2.0
#
# try-package.sh <directory> <version>: installs the package from the directory
# as a user would, without the repository and without NuGet, and uses it.
set -euo pipefail

# Programs of Windows don't know the paths of Git's shell.
native() { if command -v cygpath > /dev/null; then cygpath -m "$1"; else printf '%s\n' "$1"; fi; }
fail() { echo "FAILED: $*" >&2; exit 1; }

packages=$(native "$(cd "$1" && pwd)")
version=$2
home=$(native "$(mktemp -d)")
sdk=$(dotnet --list-sdks | tail -1 | tr -d '\r' | sed 's/.*\[\(.*\)\]/\1/')
root=$(dirname "$(native "$sdk")")
tool=$home/tools/meowsharp
export NUGET_PACKAGES=$home/packages MEOWSHARP_CHANNEL=try-$$ MEOWSHARP_CACHE=$home/cache DOTNET_ROOT=$root

finish() {
  ! [ -x "$tool" ] || "$tool" stop > /dev/null || true
  sleep 1
  rm -rf "$home" || true
}
trap finish EXIT

cat > "$home/nuget.config" << EOF
<configuration><packageSources><clear /><add key="local" value="$packages" /></packageSources></configuration>
EOF
dotnet tool install MeowSharp --tool-path "$home/tools" --version "$version" --configfile "$home/nuget.config"
[ "$("$tool" --version | tr -d '\r')" = "$version" ] || fail "the tool has another version"

mkdir "$home/app"
echo '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>' > "$home/app/app.csproj"
echo 'class First;' > "$home/app/First.cs"
dotnet restore "$home/app" --configfile "$home/nuget.config"
answer=$(echo '(await FindAsync("First")).Name' | "$tool" run --path "$home/app" | tr -d '\r')
[ "$answer" = First ] || fail "the script answered: $answer"
echo "A script runs."

# The stand-in for an agent is a shell script, which Windows doesn't start.
case $(uname) in MINGW* | MSYS*) exit 0 ;; esac

mkdir -p "$home/bin" "$home/user"
cat > "$home/bin/claude" << 'EOF'
#!/bin/sh
# mcp add --scope user meowsharp --env DOTNET_ROOT=<root> -- <program> mcp
printf '%s\n' "$7" "$9" "${10}" > "$HOME/server"
EOF
chmod +x "$home/bin/claude"
(
  unset CLAUDE_CONFIG_DIR
  export HOME=$home/user PATH=$home/bin:$PATH
  "$tool" install claude
)
[ -f "$home/user/.claude/skills/meowsharp/SKILL.md" ] || fail "the skill isn't there"
{ read -r variable; read -r program; read -r argument; } < "$home/user/server"
hello='{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"try","version":"1"}}}'
answer=$( (echo "$hello"; sleep 3) | env -i HOME="$home/user" "$variable" "$program" "$argument")
grep -q '"serverInfo"' <<< "$answer" || fail "the server of the agent answered: $answer"
echo "An agent's server starts without the variables of a shell."
