#!/usr/bin/env python3
"""Retain exact custom package bytes, checksums and source metadata for review."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess


def package_metadata(path):
    content = subprocess.run(["/usr/bin/bsdtar", "-xOf", str(path), ".PKGINFO"],
                             capture_output=True, text=True, check=True, timeout=30).stdout
    if len(content) > 128 * 1024:
        raise ValueError("Oversized package metadata")
    result = {}
    for line in content.splitlines():
        if line.startswith("#") or " = " not in line:
            continue
        key, value = line.split(" = ", 1)
        if key in ("pkgname", "pkgver", "arch"):
            if key in result:
                raise ValueError("Duplicate package identity")
            result[key] = value
    if not re.fullmatch(r"[a-z0-9][a-z0-9@._+-]{0,199}", result.get("pkgname", "")) or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.:+~-]{0,127}", result.get("pkgver", "")) or result.get("arch") not in ("any", "x86_64"):
        raise ValueError("Unsupported package identity")
    return result


def retain(source, target, expected, commit, version, metadata=package_metadata):
    if not re.fullmatch(r"[a-f0-9]{40}", commit) or not re.fullmatch(r"\d+\.\d+\.\d+-preview\.\d+", version):
        raise ValueError("Exact Shoal source/version is required")
    if target.exists() or target.is_symlink():
        raise ValueError("Requires a new package output directory")
    records, total = [], 0
    for path in sorted(source.glob("*.pkg.tar.zst")):
        if path.is_symlink() or not path.is_file() or not re.fullmatch(r"[A-Za-z0-9_.+@:-]+\.pkg\.tar\.zst", path.name):
            raise ValueError("Expected regular named package archives")
        size = path.stat().st_size
        total += size
        if size > 512 * 1024**2 or total > 2 * 1024**3:
            raise ValueError("Package retention exceeds supported artifact bounds")
        identity = metadata(path)
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        records.append({"name": identity["pkgname"], "version": identity["pkgver"], "architecture": identity["arch"],
                        "file": path.name, "bytes": size, "sha256": digest, "signature": "not-provided-development-package"})
    observed = [r["name"] for r in records]
    if len(set(observed)) != len(observed) or set(observed) != set(expected):
        raise ValueError("Actual package identities do not match the complete expected suite/helper set")
    target.mkdir(parents=True)
    for record in records:
        destination = target / record["file"]
        with (source / record["file"]).open("rb") as input_stream, destination.open("xb") as output:
            shutil.copyfileobj(input_stream, output)
        with destination.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != record["sha256"]:
                raise ValueError("Copied package checksum mismatch")
    manifest = {"schemaVersion": 1, "version": version, "sourceRepository": "https://github.com/KailanBess/Shoal",
                "sourceCommit": commit, "packages": records, "customRepository": "not-configured-no-update-channel-claim"}
    (target / "PACKAGES.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    (target / "PACKAGE-SHA256SUMS").write_text("".join(r["sha256"] + "  " + r["file"] + "\n" for r in records), encoding="ascii")
    return manifest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source")
    parser.add_argument("target")
    parser.add_argument("commit")
    arguments = parser.parse_args()
    project = Path(__file__).resolve().parents[1]
    source, target = Path(arguments.source).absolute(), Path(arguments.target).absolute()
    if source.resolve() != project / "build/packages" or target.resolve() != project / "out/packages":
        raise ValueError("Use this checkout's built packages and new output package directory")
    for path in [source, target, *source.parents, *target.parents]:
        if path.is_symlink():
            raise ValueError("Linked package output paths are refused")
    required = json.loads((project / "config/installed-required-packages.json").read_text())["packages"]
    version = json.loads((project / "config/preview.json").read_text())["version"]
    manifest = retain(source, target, [*required, "aquarium-utilities-runtime-shoal", "shoal-calamares"], arguments.commit, version)
    print("Retained " + str(len(manifest["packages"])) + " exact development packages; no signed custom repository is implied.")


if __name__ == "__main__":
    main()
