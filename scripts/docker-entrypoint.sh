#!/usr/bin/env bash
set -euo pipefail
target=${1:-help}
if [[ $# -gt 0 ]]; then shift; fi
if [[ "$target" == help ]]; then
  cat <<'EOF'
Firmware image targets: legacy-tcp, legacy-koi, platform, latest-tcp, latest-koi
SDK image targets: sdk, dll, nuget, cli, cli-win-x64, docs, test, cli-run
Mount a committed repository at /source (read-only) and an output directory at /out.
cli-run accepts CLI arguments; default is profiles. Firmware runs on Switch, not Linux.
EOF
  exit 0
fi
case "$target" in
  legacy-tcp|legacy-koi|platform|latest-tcp|latest-koi) required=firmware ;;
  sdk|dll|nuget|cli|cli-win-x64|docs|test|cli-run) required=sdk ;;
  *) echo "Unknown target: $target" >&2; exit 2 ;;
esac
[[ "${SYSBOT_TOOLCHAIN:-}" == "$required" ]] || { echo "Use $required image" >&2; exit 2; }
if [[ "$target" != cli-run && $# -ne 0 ]]; then echo "Unexpected arguments" >&2; exit 2; fi
export GIT_OPTIONAL_LOCKS=0
git config --global --add safe.directory /source
# Local upload-pack validates the underlying repository path separately.
git config --global --add safe.directory /source/.git
commit=$(git -C /source rev-parse --verify HEAD)
# Use committed files and exact Git history; never package dirty worktree content.
work=$(mktemp -d)
stage=''
trap 'rm -rf "$work"; if [[ -n "$stage" ]]; then rm -rf "$stage"; fi' EXIT
git clone --quiet --no-local --no-checkout /source "$work/repo"
cd "$work/repo"
git checkout --quiet --detach "$commit"
[[ "$(git rev-parse HEAD)" == "$commit" ]]
if [[ "$target" == cli-run ]]; then
  if [[ $# -eq 0 ]]; then set -- profiles; fi
  dotnet run --project src/SysBot.Cli/SysBot.Cli.csproj -c Release -- "$@"
  exit 0
fi
mkdir -p /out
dest="/out/$target"
[[ ! -e "$dest" ]] || { echo "Output already exists: $dest; choose a new output directory" >&2; exit 2; }
stage=$(mktemp -d "/out/.$target.XXXXXX")
out="$stage/result"
mkdir "$out"
sdk_version=$(python3 -c 'import json; print(json.load(open("versions.json"))["sdk"])')
cli_version=$(python3 -c 'import json; print(json.load(open("versions.json"))["cli"])')
pack_sdk() {
  dotnet pack src/SysBot.Base/SysBot.Base.csproj -c Release -o "$1" "-p:PackageVersion=$sdk_version" "-p:RepositoryCommit=$commit" -p:ContinuousIntegrationBuild=true
}
pack_cli() {
  dotnet pack src/SysBot.Cli/SysBot.Cli.csproj -c Release -o "$1" "-p:PackageVersion=$cli_version" "-p:RepositoryCommit=$commit" -p:ContinuousIntegrationBuild=true
}
extract_dll() {
  mkdir -p "$2"
  python3 - "$1" "$2" <<'PY'
import pathlib, sys, zipfile
with zipfile.ZipFile(sys.argv[1]) as z:
    data = z.read("lib/net10.0/SysBot.Base.dll")
    if not data.startswith(b"MZ"):
        raise ValueError("Invalid SDK assembly")
    pathlib.Path(sys.argv[2], "SysBot.Base.dll").write_bytes(data)
PY
  # Copy runtime dependencies without replacing the package-derived assembly.
  dotnet publish src/SysBot.Base/SysBot.Base.csproj -c Release --no-build --no-restore -o "$work/sdk-runtime" "-p:PackageVersion=$sdk_version" "-p:RepositoryCommit=$commit" -p:ContinuousIntegrationBuild=true
  if ! cmp "$work/sdk-runtime/SysBot.Base.dll" "$2/SysBot.Base.dll"; then
    echo "SDK package and library publish assemblies differ" >&2
    return 1
  fi
  # A class-library publish may omit NuGet runtime dependencies. Publish an
  # executable consumer of the exact local package to resolve its runtime
  # assets (including transitive dependencies) using the normal SDK rules.
  # pack_sdk has already restored these dependencies into this container.
  local consumer="$work/SdkRuntimeConsumer"
  local runtime="$work/sdk-consumer-runtime"
  dotnet new console --name SdkRuntimeConsumer -o "$consumer" --framework net10.0 --no-restore
  dotnet add "$consumer/SdkRuntimeConsumer.csproj" package SysBot.Platform.Sdk --version "$sdk_version" --no-restore
  dotnet restore "$consumer/SdkRuntimeConsumer.csproj" --source "$work/packages"
  dotnet publish "$consumer/SdkRuntimeConsumer.csproj" -c Release --no-restore --self-contained false -p:UseAppHost=false -o "$runtime"
  if ! cmp "$runtime/SysBot.Base.dll" "$2/SysBot.Base.dll"; then
    echo "SDK package and local package consumer assemblies differ" >&2
    return 1
  fi
  # LibUsbDotNet 2.2.75 uses the original LibUsbDotNet.LibUsbDotNet assembly name.
  for dependency in NLog.dll LibUsbDotNet.LibUsbDotNet.dll; do
    if [[ ! -s "$runtime/$dependency" ]]; then
      echo "Missing SDK runtime dependency: $dependency" >&2
      find "$runtime" -maxdepth 3 -type f -print >&2
      return 1
    fi
  done
  # Preserve library publish metadata, but never replace the package-derived
  # assembly or leak the temporary executable consumer into the DLL bundle.
  local asset
  for asset in "$work/sdk-runtime"/*; do
    [[ "${asset##*/}" == SysBot.Base.dll ]] && continue
    cp -a "$asset" "$2/"
  done
  for asset in "$runtime"/*; do
    case "${asset##*/}" in
      SdkRuntimeConsumer|SdkRuntimeConsumer.*|SysBot.Base.dll) continue ;;
    esac
    cp -a "$asset" "$2/"
  done
  cmp "$runtime/SysBot.Base.dll" "$2/SysBot.Base.dll"
  for dependency in NLog.dll LibUsbDotNet.LibUsbDotNet.dll; do
    cmp "$runtime/$dependency" "$2/$dependency"
    echo "Verified SDK runtime dependency: $dependency"
  done
}
echo "Building local target: $target (commit $commit)"
case "$target" in
  legacy-tcp|legacy-koi|platform|latest-tcp|latest-koi)
    case "$target" in
      legacy-tcp) src=firmware/upstream/sys-botbase ;;
      legacy-koi) src=firmware/upstream/usb-botbase ;;
      platform) src=firmware/botbase ;;
      latest-tcp) src=firmware/upstream-latest/sys-botbase ;;
      latest-koi) src=firmware/upstream-latest/usb-botbase ;;
    esac
    make -C "$src"
    rmdir "$out"
    python3 scripts/package_firmware.py --target "$target" --output "$out" --commit "$commit"
    (cd "$out" && sha256sum -c SHA256SUMS)
    ;;
  sdk|dll|nuget)
    mkdir -p "$work/packages"
    pack_sdk "$work/packages"
    if [[ "$target" != nuget ]]; then
      extract_dll "$work/packages/SysBot.Platform.Sdk.$sdk_version.nupkg" "$out/dll"
    fi
    if [[ "$target" != dll ]]; then
      pack_cli "$work/packages"
      mkdir "$out/nuget"
      cp "$work/packages/"*.nupkg "$out/nuget/"
      dotnet new console -o "$work/sdk-consumer" --framework net10.0
      dotnet add "$work/sdk-consumer" package SysBot.Platform.Sdk --version "$sdk_version" --source "$work/packages"
      printf '%s\n' 'using SysBot.Base; Console.WriteLine(new BotbaseCapabilities(BotbaseProfile.PlatformTcp1).IsPlatform);' > "$work/sdk-consumer/Program.cs"
      dotnet run --project "$work/sdk-consumer" --no-restore
      dotnet tool install SysBot.Platform.Cli --tool-path "$work/tools" --version "$cli_version" --add-source "$work/packages"
      python3 scripts/test_cli_smoke.py "$work/tools/sysbot"
    fi

    git archive --format=zip --output="$out/sdk-source.zip" HEAD src tests protocol/sbp2-header-vectors.tsv protocol/sbp2-payload-vectors.tsv LICENSE README.md versions.json SysBot.Platform.slnx
    cp LICENSE versions.json "$out/"
    ;;
  cli|cli-win-x64)
    args=()
    if [[ "$target" == cli-win-x64 ]]; then args=(-r win-x64); fi
    dotnet publish src/SysBot.Cli/SysBot.Cli.csproj -c Release --self-contained false "${args[@]}" -o "$out/app" "-p:RepositoryCommit=$commit" -p:ContinuousIntegrationBuild=true
    cp LICENSE "$out/"
    ;;
  docs)
    python3 scripts/validate_protocol.py
    python3 scripts/generate_sbp2_registry.py --check
    python3 scripts/generate_protocol_docs.py
    python3 scripts/generate_protocol_docs.py --check
    cp -a docs "$out/"
    cp -a protocol "$out/"
    cp README.md UPSTREAM.md LICENSE "$out/"
    mkdir "$out/api"
    # Legacy undocumented members do not have XML comments; this is an XML comment export, not full API coverage.
    dotnet build src/SysBot.Base/SysBot.Base.csproj -c Release -p:GenerateDocumentationFile=true -p:NoWarn=1591
    cp src/SysBot.Base/bin/Release/net10.0/SysBot.Base.xml "$out/api/"
    ;;
  test)
    dotnet restore SysBot.Platform.slnx
    dotnet build SysBot.Platform.slnx -c Release --no-restore
    dotnet test SysBot.Platform.slnx -c Release --no-build --logger trx --results-directory "$out"
    python3 scripts/validate_protocol.py
    python3 scripts/generate_sbp2_registry.py --check
    python3 scripts/generate_protocol_docs.py --check
    python3 -m unittest discover -s scripts -p test_package_firmware.py -v
    python3 -m unittest discover -s scripts -p test_release_gate.py -v
    ;;
esac
# Preserve the existing firmware package checksum contract unchanged.
if [[ "$required" == sdk ]]; then
  python3 - "$out" "$target" "$commit" "$sdk_version" "$cli_version" <<'PY'
import json, pathlib, subprocess, sys
out, target, commit, sdk, cli = sys.argv[1:]
p = pathlib.Path(out)
(p / "manifest.json").write_text(json.dumps({
    "target": target, "commit": commit, "sdk_version": sdk, "cli_version": cli,
    "dotnet_sdk": subprocess.check_output(["dotnet", "--version"], text=True).strip(),
    "hardware_verified": False, "release": False,
}, indent=2) + "\n")
PY
  (cd "$out" && find . -type f ! -name SHA256SUMS -print0 | sort -z | xargs -0 -r sha256sum > SHA256SUMS && sha256sum -c SHA256SUMS)
fi
# The final directory is only made visible after the complete target succeeds.
mv -T -n "$out" "$dest"
[[ ! -e "$out" ]] || { echo "Output appeared concurrently: $dest" >&2; exit 1; }
echo "Published local build: $dest (commit $commit)"
