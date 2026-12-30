"""Verify the prepared dream videos and optionally stage them in a dedicated Unity project."""
import argparse
import hashlib
import json
import shutil
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MEDIA = ROOT / "localization" / "Video"
NAMES = {"Dream_Intro", "Dream_1_FossilLife", "Dream_2_HomeJudgement", "Dream_3_EscapeMartyr"}


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def select(manifest):
    selected, all_inputs = {}, set()
    for row in manifest["clips"]:
        name = row["name"]
        if name not in NAMES or name in selected:
            raise ValueError(f"Unknown or duplicate clip: {name}")
        record = row["source"]
        if record["file"] != f"{name}.webm":
            raise ValueError(f"Unexpected media path: {record['file']}")
        path = MEDIA / record["file"]
        if path.stat().st_size != record["bytes"] or digest(path) != record["sha256"]:
            raise ValueError(f"Source mismatch: {path}")
        all_inputs.add(path)
        selected[name] = (path, record["sha256"])
    if set(selected) != NAMES or set(MEDIA.rglob("*.webm")) != all_inputs:
        raise ValueError("Missing or unexpected local WebM")
    return selected


def stage(root, selected):
    version_file = root / "ProjectSettings" / "ProjectVersion.txt"
    if not version_file.is_file() or "m_EditorVersion: 2022.3.62f3" not in version_file.read_text().splitlines():
        raise ValueError("Pass a dedicated Unity 2022.3.62f3 editor project, not the installed game.")
    assets = root / "Assets"
    if not assets.is_dir():
        raise ValueError("Missing Unity Assets directory.")
    dest = assets / "Video"
    plan = {dest / f"{name}.webm": (src, sha) for name, (src, sha) in selected.items()}
    if dest.exists() and set(dest.rglob("*.webm")) - plan.keys():
        raise ValueError(f"Unexpected existing WebM under {dest}. Use a clean staging project.")
    builder = ROOT / "tools" / "BuildRTLCVideoBundle.cs"
    plan[assets / "Editor" / builder.name] = (builder, digest(builder))
    # Preflight everything before any copies. Never overwrite an existing asset.
    for target, (_, sha) in plan.items():
        if target.exists() and (not target.is_file() or digest(target) != sha):
            raise ValueError(f"Refusing to overwrite: {target}. Use a clean staging project.")
    for target, (source, sha) in plan.items():
        if not target.is_file():
            target.parent.mkdir(parents=True, exist_ok=True)
            with source.open("rb") as src, target.open("xb") as out:
                shutil.copyfileobj(src, out)
        if digest(target) != sha:
            raise ValueError(f"Staging verification failed: {target}")
    print(f"Unity staging OK: {dest} (4 verified clips and editor script)")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stage", type=Path, help="already-created, dedicated Unity 2022.3.62f3 project")
    parser.add_argument("--check-rc1", action="store_true", help="check the archived RC1 ZIP and its full video bundle")
    args = parser.parse_args()
    manifest = json.loads((MEDIA / "manifest.json").read_text(encoding="utf-8"))
    selected = select(manifest)
    for name, (src, sha) in selected.items():
        print(f"{name}: {src.relative_to(MEDIA).as_posix()} {sha}")
    print("Canonical four source clips OK")
    if args.check_rc1:
        archive = ROOT / manifest["release_zip"]
        if digest(archive) != manifest["release_zip_sha256"]:
            raise ValueError("Archive differs from the verified RC1")
        with zipfile.ZipFile(archive) as handle:
            with handle.open(manifest["bundle_in_zip"]) as src:
                value = hashlib.file_digest(src, "sha256").hexdigest()
        if value != manifest["bundle_sha256"]:
            raise ValueError("Video bundle differs from the verified RC1")
        print(f"RC1 ZIP and embedded video bundle OK: {value}")
    if args.stage:
        stage(args.stage.resolve(), selected)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, KeyError, zipfile.BadZipFile) as exc:
        sys.exit(f"ERROR: {exc}")
