#!/usr/bin/env bash
set -euo pipefail
variant=${1:?variant required}
output=${2:?output required}
run_id=${3:-local}
case "$variant" in
  legacy) fast=0; merge=0 ;;
  fast-core) fast=1; merge=0 ;;
  merge) fast=1; merge=1 ;;
  *) exit 2 ;;
esac
root=$(cd "$(dirname "$0")/.." && pwd)
cd "$root"
commit=$(git rev-parse HEAD)
[[ -z "$(git status --porcelain --untracked-files=no)" ]] || { echo 'Tracked worktree must be clean'; exit 2; }
make -C firmware/botbase clean
make -C firmware/botbase LEGACY_FAST_READS="$fast" LEGACY_MERGE_READS="$merge"
python3 scripts/package_firmware.py --target platform --variant "$variant" --output "$output" --commit "$commit" --run-id "$run_id"
(cd "$output" && sha256sum -c SHA256SUMS)
