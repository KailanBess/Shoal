#!/usr/bin/env python3
"""Inventory package metadata and preserve notices extracted from the actual ISO."""
import argparse
import hashlib
import json
from pathlib import Path


def inventory(root, destination):
    root, destination = Path(root), Path(destination)
    packages = []
    for desc in sorted((root / "var/lib/pacman/local").glob("*/desc")):
        if desc.is_symlink() or not desc.resolve().is_relative_to(root.resolve()):
            raise ValueError("Linked package metadata")
        fields = {}
        current = None
        for line in desc.read_text(encoding="utf-8").splitlines():
            if line.startswith("%") and line.endswith("%"):
                current = line.strip("%")
                fields[current] = []
            elif line and current:
                fields[current].append(line)
        if len(fields.get("NAME", [])) != 1 or len(fields.get("VERSION", [])) != 1:
            raise ValueError("Incomplete package metadata")
        packages.append({"name": fields["NAME"][0], "version": fields["VERSION"][0],
                         "licenses": fields.get("LICENSE", []), "upstream": fields.get("URL", []),
                         "packageBase": fields.get("BASE", fields["NAME"])[0],
                         "metadataSha256": hashlib.sha256(desc.read_bytes()).hexdigest()})
    if not packages:
        raise ValueError("No installed package records extracted")
    notices = []
    for path in sorted((root / "usr/share/licenses").rglob("*")):
        if path.is_file() and not path.is_symlink():
            notices.append({"path": path.relative_to(root).as_posix(), "bytes": path.stat().st_size,
                            "sha256": hashlib.sha256(path.read_bytes()).hexdigest()})
    result = {"schemaVersion": 1, "source": "actual-ISO-local-pacman-database-and-license-directory",
              "completeCorrespondingSourceAudit": False, "packages": packages, "notices": notices}
    destination.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("extractedRoot")
    parser.add_argument("destination")
    args = parser.parse_args()
    result = inventory(args.extractedRoot, args.destination)
    print("Inventoried %d packages and %d retained notice files" % (len(result["packages"]), len(result["notices"])))
