#!/usr/bin/env python3
"""Retain notices/metadata from hash-verified restored NuGet archives."""
import argparse
import base64
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import shutil
import xml.etree.ElementTree as ET
import zipfile


def collect(cache, destination, permission):
    cache, destination, permission = map(Path, (cache, destination, permission))
    hashes = sorted(cache.glob("*/*/*.nupkg.sha512"))
    if not hashes or destination.exists() or destination.is_symlink():
        raise ValueError("Expected restored packages and a new notice directory")
    for parent in destination.absolute().parents:
        if parent.is_symlink():
            raise ValueError("Linked notice output")
    records = []
    for checksum in hashes:
        archive = checksum.with_suffix("")
        if checksum.is_symlink() or archive.is_symlink() or not archive.is_file():
            raise ValueError("Missing or linked NuGet archive")
        expected = base64.b64decode(checksum.read_text(encoding="ascii").strip(), validate=True)
        with archive.open("rb") as stream:
            actual = hashlib.file_digest(stream, "sha512").digest()
        if len(expected) != 64 or actual != expected:
            raise ValueError("NuGet content hash mismatch: " + archive.name)
        package_name, version = checksum.parent.parent.name, checksum.parent.name
        if not all(re.fullmatch(r"[a-zA-Z0-9_.+-]+", value) for value in (package_name, version)):
            raise ValueError("Invalid package identity")
        package_output = destination / package_name / version
        package_output.mkdir(parents=True)
        with zipfile.ZipFile(archive) as package:
            specs = [item for item in package.infolist() if item.filename.endswith(".nuspec") and "/" not in item.filename]
            if len(specs) != 1 or specs[0].file_size > 2 * 1024 * 1024:
                raise ValueError("Missing package metadata")
            spec_bytes = package.read(specs[0])
            (package_output / "package.nuspec").write_bytes(spec_bytes)
            metadata = next((child for child in ET.fromstring(spec_bytes) if child.tag.rsplit("}", 1)[-1] == "metadata"), None)
            if metadata is None:
                raise ValueError("Missing metadata root")
            fields = {child.tag.rsplit("}", 1)[-1]: child for child in metadata}
            license_node = fields.get("license")
            record = {"package": package_name, "version": version, "sha512": base64.b64encode(actual).decode("ascii"),
                      "authors": fields["authors"].text if "authors" in fields else "",
                      "copyright": fields["copyright"].text if "copyright" in fields else "",
                      "license": {"type": license_node.get("type", ""), "value": license_node.text} if license_node is not None else None,
                      "repository": dict(fields["repository"].attrib) if "repository" in fields else {}, "noticeFiles": []}
            declared = license_node.text if license_node is not None and license_node.get("type") == "file" else None
            for item in package.infolist():
                name = PurePosixPath(item.filename)
                selected = re.match(r"(?i)^(license|licence|copying|copyright|notice|third[-_]?party.*notice)", name.name)
                if item.is_dir() or not (selected or item.filename == declared):
                    continue
                if name.is_absolute() or ".." in name.parts or ":" in item.filename or "\\" in item.filename or item.file_size > 2 * 1024 * 1024 or (item.external_attr >> 16) & 0o170000 == 0o120000:
                    raise ValueError("Unsafe package notice entry")
                content = package.read(item)
                target = package_output.joinpath(*name.parts)
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(content)
                record["noticeFiles"].append({"path": name.as_posix(), "sha256": hashlib.sha256(content).hexdigest()})
            if declared and declared not in [entry["path"] for entry in record["noticeFiles"]]:
                raise ValueError("Declared package license file missing")
            records.append(record)
    shutil.copyfile(permission, destination / "MIT-permission.txt")
    (destination / "packages.json").write_text(json.dumps({"scope": "all-restored-packages-including-build-and-other-platform-dependencies", "packages": records}, indent=2) + "\n", encoding="utf-8")
    return records


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cache")
    parser.add_argument("destination")
    parser.add_argument("permission")
    args = parser.parse_args()
    print("Retained notices and attribution for %d exact restored packages" % len(collect(args.cache, args.destination, args.permission)))
