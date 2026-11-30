#!/usr/bin/env python3
"""Split a verified development ISO into bounded, independently hashed assets."""
import argparse
import hashlib
import json
from pathlib import Path

PART_BYTES = 1024 * 1024 * 1024


def digest(path):
    with path.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def prepare(image, checksum_file, destination, part_bytes=PART_BYTES):
    image, checksum_file, destination = map(Path, (image, checksum_file, destination))
    if image.is_symlink() or not image.is_file() or image.suffix != ".iso":
        raise ValueError("Expected a regular ISO")
    if not 1 <= part_bytes < 2 * 1024 ** 3:
        raise ValueError("Part size must be below the GitHub asset limit")
    records = checksum_file.read_text(encoding="utf-8").splitlines()
    expected = [line.split()[0] for line in records if len(line.split()) == 2 and line.split()[1].lstrip("*") == image.name]
    actual = digest(image)
    if len(expected) != 1 or expected[0] != actual:
        raise ValueError("Original ISO checksum missing or mismatched")
    if destination.exists() or destination.is_symlink():
        raise ValueError("Refusing an existing download directory")
    for parent in destination.absolute().parents:
        if parent.is_symlink():
            raise ValueError("Refusing a linked parent")
    destination.mkdir(parents=True)
    parts = []
    with image.open("rb") as source:
        index = 1
        while True:
            chunk = source.read(min(part_bytes, 1024 * 1024))
            if not chunk:
                break
            name = image.name + ".part%02d" % index
            count = 0
            hasher = hashlib.sha256()
            with (destination / name).open("xb") as target:
                while chunk:
                    target.write(chunk)
                    hasher.update(chunk)
                    count += len(chunk)
                    if count == part_bytes:
                        break
                    chunk = source.read(min(part_bytes - count, 1024 * 1024))
            parts.append({"name": name, "bytes": count, "sha256": hasher.hexdigest()})
            index += 1
    manifest = {"schemaVersion": 1, "image": image.name, "bytes": image.stat().st_size,
                "sha256": actual, "parts": parts}
    (destination / "download.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    (destination / "SHA256SUMS").write_text("".join(p["sha256"] + "  " + p["name"] + "\n" for p in parts), encoding="ascii")
    (destination / "ISO-SHA256SUMS").write_text(actual + "  " + image.name + "\n", encoding="ascii")
    return manifest


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image")
    parser.add_argument("checksums")
    parser.add_argument("destination")
    args = parser.parse_args()
    print(json.dumps(prepare(args.image, args.checksums, args.destination), indent=2))
