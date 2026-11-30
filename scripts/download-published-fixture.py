#!/usr/bin/env python3
"""Download the already verified preview.2 fixture without workflow ZIP extraction."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import re
import time
from urllib.request import urlopen


def validate_receipt(record):
    if record.get("verification") != "passed" or record.get("tag") != "v0.1.0-preview.2":
        raise ValueError("Expected the reviewed public preview.2 receipt")
    if record.get("imageSha256") != "3b250dfc96d337f2c85abdf419f2bf7e7251c5ad777f5991f93ab221c2114be8":
        raise ValueError("Unrecognized exact fixture image")
    parts = record.get("parts")
    if not isinstance(parts, list) or len(parts) != 4:
        raise ValueError("Expected four reviewed image parts")
    image = "shoal-2026.11.30-x86_64.iso"
    for index, part in enumerate(parts, 1):
        if part.get("name") != image + ".part%02d" % index or not re.fullmatch(r"[a-f0-9]{64}", part.get("sha256", "")):
            raise ValueError("Unsafe part identity")
        if type(part.get("bytes")) is not int or not 0 < part["bytes"] <= 1073741824:
            raise ValueError("Invalid part size")
    if sum(part["bytes"] for part in parts) != 3668344832:
        raise ValueError("Unexpected fixture size")
    return image


def download_part(part, output):
    destination = output / part["name"]
    url = "https://github.com/KailanBess/Shoal/releases/download/v0.1.0-preview.2/" + part["name"]
    digest = hashlib.sha256()
    count = 0
    started = time.monotonic()
    # New private output only: failures leave evidence and never overwrite inputs.
    with destination.open("xb") as file, urlopen(url, timeout=60) as response:
        while chunk := response.read(1024 * 1024):
            count += len(chunk)
            if count > part["bytes"] or time.monotonic() - started > 900:
                raise ValueError("Oversized or overdue public fixture download")
            digest.update(chunk)
            file.write(chunk)
    if count != part["bytes"] or digest.hexdigest() != part["sha256"]:
        raise ValueError("Public fixture part failed byte/hash verification")
    print("Verified " + part["name"], flush=True)


def main():
    project = Path(__file__).resolve().parent.parent
    record = json.loads((project / "docs/evidence/preview2-public-download.json").read_text())
    image = validate_receipt(record)
    output = project / "out"
    if output.exists() or output.is_symlink():
        raise ValueError("Refusing existing output directory")
    output.mkdir(mode=0o700)
    with ThreadPoolExecutor(max_workers=4) as executor:
        list(executor.map(lambda part: download_part(part, output), record["parts"]))
    combined = hashlib.sha256()
    with (output / image).open("xb") as target:
        for part in record["parts"]:
            with (output / part["name"]).open("rb") as source:
                while chunk := source.read(1024 * 1024):
                    target.write(chunk)
                    combined.update(chunk)
    if combined.hexdigest() != record["imageSha256"]:
        raise ValueError("Reconstructed public fixture image differs")
    (output / "SHA256SUMS").write_text(record["imageSha256"] + "  " + image + "\n")
    print("Verified complete public fixture image " + record["imageSha256"], flush=True)


if __name__ == "__main__":
    main()
