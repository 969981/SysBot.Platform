#!/usr/bin/env python3
"""Sync public upstream HEADs into isolated tracking snapshots, never build upstream code."""
import json
import os
import pathlib
import shutil
import subprocess
import tempfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
TARGET = ROOT / "firmware" / "upstream-latest"
SOURCES = (
    ("sys-botbase", "olliz0r/sys-botbase", "master", "ae13548c587b75abf54f32032ad8d52f51eda05e"),
    ("usb-botbase", "Koi-3088/usb-botbase", "master", "73a0e75f3537b3280e464ce811c8804121a7db5c"),
)


def git(*args, cwd=ROOT):
    return subprocess.check_output(["git", *args], cwd=cwd)


def entries(raw):
    for entry in raw.split(b"\0"):
        if not entry:
            continue
        meta, name = entry.split(b"\t", 1)
        yield meta.decode("ascii").split(), name.decode("utf-8")


def snapshot(name, repository, branch, baseline, work):
    clone = work / (name + ".git")
    subprocess.run(["git", "clone", "--bare", "--depth=1", "--single-branch",
                    "--branch", branch, "https://github.com/" + repository + ".git",
                    str(clone)], check=True)
    sha = git("rev-parse", "HEAD", cwd=clone).decode().strip()
    tree = git("rev-parse", "HEAD^{tree}", cwd=clone).decode().strip()
    dest = work / name
    dest.mkdir()
    expected = {}
    for (mode, kind, blob), filename in entries(git("ls-tree", "-r", "-z", sha, cwd=clone)):
        parts = filename.split("/")
        if any(p in ("", ".", "..") or p.lower() == ".git" for p in parts):
            raise ValueError(f"Unsafe upstream path: {filename!r}")
        if kind != "blob" or mode not in ("100644", "100755"):
            raise ValueError(f"Unsupported upstream entry (review required): {mode} {filename}")
        p = dest.joinpath(*parts)
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_bytes(git("cat-file", "blob", blob, cwd=clone))
        p.chmod(0o755 if mode == "100755" else 0o644)
        expected[filename] = (mode, blob)
    if not any(pathlib.PurePosixPath(p).name.lower().startswith(("license", "copying"))
               for p in expected):
        raise ValueError(f"Missing upstream license: {repository}")
    return dest, expected, {
        "repository": repository, "branch": branch, "commit": sha,
        "tree": tree, "pinned_baseline": baseline, "files": len(expected),
        "matches_baseline": sha == baseline,
    }


def main():
    if git("status", "--porcelain").strip():
        raise RuntimeError("Expected a clean checkout")
    with tempfile.TemporaryDirectory(prefix="botbase-upstream-") as tmp:
        work = pathlib.Path(tmp)
        # Fetch and validate both before touching the checkout.
        prepared = [(name, *snapshot(name, repo, branch, baseline, work))
                    for name, repo, branch, baseline in SOURCES]
        TARGET.mkdir(parents=True, exist_ok=True)
        manifest = {"schema": 1, "sources": {}}
        expected_index = {}
        for name, dest, expected, meta in prepared:
            target = TARGET / name
            if target.exists():
                shutil.rmtree(target)
            shutil.copytree(dest, target)
            manifest["sources"][name] = meta
            prefix = f"firmware/upstream-latest/{name}/"
            expected_index.update({prefix + p: v for p, v in expected.items()})
        path = TARGET / "manifest.json"
        path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
        git("add", "-f", "--", "firmware/upstream-latest")
        # Verify every staged upstream blob and executable bit against the actual upstream Git tree.
        staged = {}
        for (mode, blob, stage), filename in entries(git("ls-files", "--stage", "-z", "--", "firmware/upstream-latest")):
            if filename == "firmware/upstream-latest/manifest.json":
                continue
            if stage != "0":
                raise RuntimeError("Unexpected unmerged index")
            staged[filename] = (mode, blob)
        if staged != expected_index:
            raise RuntimeError("Staged snapshot differs from upstream tree; refusing commit")
        changed = git("diff", "--cached", "--name-only", "-z").split(b"\0")
        if any(p and not p.startswith(b"firmware/upstream-latest/") for p in changed):
            raise RuntimeError("Unexpected staged change outside tracking directory")
        summary = os.environ.get("GITHUB_STEP_SUMMARY")
        lines = ["## Upstream botbase snapshots", "", "| Repository | Commit | Pinned baseline | Files |",
                 "| --- | --- | --- | ---: |"]
        for meta in manifest["sources"].values():
            repo = meta["repository"]
            sha = meta["commit"]
            lines.append(f"| {repo} | [`{sha[:12]}`](https://github.com/{repo}/commit/{sha}) | "
                         f"{'unchanged' if meta['matches_baseline'] else 'new upstream head'} | {meta['files']} |")
        print("\n".join(lines))
        if summary:
            with open(summary, "a", encoding="utf-8") as out:
                out.write("\n".join(lines) + "\n")


if __name__ == "__main__":
    main()
