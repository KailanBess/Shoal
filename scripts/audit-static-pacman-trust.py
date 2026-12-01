#!/usr/bin/env python3
"""Inspect only public trust files in a retained image; never reads private keys."""
import base64
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import urllib.parse

PUBLIC = [
    "etc/pacman.d/gnupg/pubring.gpg", "etc/pacman.d/gnupg/pubring.kbx", "etc/pacman.d/gnupg/trustdb.gpg",
    "usr/share/pacman/keyrings/archlinux.gpg", "usr/share/pacman/keyrings/archlinux-trusted",
    "usr/share/pacman/keyrings/archlinux-revoked", "usr/share/pacman/keyrings/cachyos.gpg",
    "usr/share/pacman/keyrings/cachyos-trusted", "usr/share/pacman/keyrings/cachyos-revoked",
]
METADATA = ["etc/pacman.d/gnupg", "etc/systemd/system/etc-pacman.d-gnupg.mount",
            "etc/systemd/system/multi-user.target.wants/pacman-init.service", "usr/lib/systemd/system/pacman-init.service"]


def run(arguments, **options):
    return subprocess.run(arguments, capture_output=True, check=False, timeout=120, **options)


def observed_file(image, name):
    output = run(["unsquashfs", "-ll", "-no-progress", str(image), name]).stdout.decode("utf-8", "replace")
    expected = "squashfs-root/" + name
    lines = [line for line in output.splitlines() if expected in line and line.split(expected, 1)[1] in ("",) or expected + " -> " in line]
    line = next((line for line in lines if line and line[0] in "-dl"), "")
    return {"path": name, "present": bool(line), "type": {"-": "regular", "d": "directory", "l": "symlink"}.get(line[:1], "absent")}


def public_status(result):
    statuses = []
    for line in result.stdout.decode("utf-8", "replace").splitlines():
        if not line.startswith("[GNUPG:] "):
            continue
        fields = line[9:].split()
        if not fields:
            continue
        code = fields[0]
        if code == "VALIDSIG" and len(fields) > 1 and re.fullmatch(r"[A-Fa-f0-9]{40,64}", fields[1]):
            statuses.append({"status": code, "fingerprint": fields[1].upper()})
        elif code in ("NO_PUBKEY", "ERRSIG", "GOODSIG", "BADSIG"):
            statuses.append({"status": code, **({"keyId": fields[1]} if len(fields) > 1 and re.fullmatch(r"[A-Fa-f0-9]{8,64}", fields[1]) else {})})
        elif code.startswith("TRUST_"):
            statuses.append({"status": code})
    return {"exitCode": result.returncode, "publicStatus": statuses}


def fingerprints(home, keyrings=None):
    arguments = ["gpg", "--no-options", "--homedir", str(home), "--batch", "--no-tty", "--no-auto-key-retrieve"]
    if keyrings:
        result = run([*arguments, "--with-colons", "--fingerprint", "--show-keys", *map(str, keyrings)])
    else:
        result = run([*arguments, "--with-colons", "--fingerprint", "--list-keys"])
    values = []
    primary = False
    for line in result.stdout.decode("utf-8", "replace").splitlines():
        fields = line.split(":")
        if fields[0] == "pub":
            primary = True
        elif fields[0] == "sub":
            primary = False
        elif fields[0] == "fpr" and len(fields) > 9 and re.fullmatch(r"[A-Fa-f0-9]{40,64}", fields[9]):
            if primary:
                values.append(fields[9].upper())
            primary = False
    return {"exitCode": result.returncode, "primaryFingerprints": values}


def parse_desc(text):
    fields = {}
    key = None
    for line in text.splitlines():
        if line.startswith("%") and line.endswith("%"):
            key = line.strip("%")
            fields[key] = []
        elif line and key:
            fields[key].append(line)
    return fields


def main():
    project = Path(__file__).resolve().parents[1]
    request = json.loads((project / "config/trust-audit-request.json").read_text())
    if request.get("schemaVersion") != 1 or not isinstance(request.get("buildRun"), int) or not re.fullmatch(r"[a-f0-9]{40}", request.get("buildSource", "")):
        raise ValueError("Invalid fixed audit request")
    root = project / "build/trust-audit"
    reports = project / "reports/trust-audit"
    if root.exists() or reports.exists():
        raise ValueError("Requires new audit directories")
    root.mkdir(parents=True)
    reports.mkdir(parents=True)
    output = {"schemaVersion": 1, **request, "scope": "Static final ISO public-key files and signed input only; no installed target was modified or claimed tested.",
              "privateKeyContentRead": False, "privateKeyContentRetained": False, "result": "incomplete"}
    try:
        images = list((project / "out").glob("*.iso"))
        if len(images) != 1 or images[0].is_symlink():
            raise ValueError("Expected one regular retained ISO")
        subprocess.run(["xorriso", "-osirrox", "on", "-indev", str(images[0]), "-extract", "/arch/x86_64/airootfs.sfs", str(root / "airootfs.sfs")], check=True, capture_output=True, timeout=180)
        image = root / "airootfs.sfs"
        # Read only the public bootloader implementation actually shipped in
        # this retained SquashFS. No module is imported or executed.
        module = "usr/lib/calamares/modules/bootloader"
        listing = run(["unsquashfs", "-ll", "-no-progress", str(image), module])
        prefix = "squashfs-root/" + module + "/"
        members = []
        for line in listing.stdout.decode("utf-8", "replace").splitlines():
            if prefix not in line or not line.startswith("-"):
                continue
            name = module + "/" + line.split(prefix, 1)[1]
            if not re.fullmatch(r"usr/lib/calamares/modules/bootloader/[A-Za-z0-9_.+-]+", name):
                raise ValueError("Unexpected bootloader source member")
            if name.endswith((".py", ".conf")):
                members.append(name)
        if module + "/main.py" not in members or len(members) > 50:
            raise ValueError("Missing or excessive shipped bootloader source")
        bootloader = reports / "bootloader"
        bootloader.mkdir()
        output["bootloaderPublicSources"] = []
        for name in sorted(members):
            value = run(["unsquashfs", "-cat", str(image), name])
            if value.returncode or len(value.stdout) > 2 * 1024 * 1024:
                raise ValueError("Cannot read bounded bootloader source")
            (bootloader / Path(name).name).write_bytes(value.stdout)
            output["bootloaderPublicSources"].append({"path": name, "bytes": len(value.stdout), "sha256": hashlib.sha256(value.stdout).hexdigest()})
        identity = "var/lib/pacman/local/calamares-3.4.2-6/desc"
        value = run(["unsquashfs", "-cat", str(image), identity])
        if value.returncode or len(value.stdout) > 128 * 1024:
            raise ValueError("Missing exact installed Calamares identity")
        (bootloader / "installed-package-desc.txt").write_bytes(value.stdout)
        output["calamaresInstalledIdentity"] = {"path": identity, "sha256": hashlib.sha256(value.stdout).hexdigest(), "fields": parse_desc(value.stdout.decode())}
        output["filesystemMetadata"] = [observed_file(image, name) for name in METADATA]
        output["publicFiles"] = []
        public_root = root / "public-files"
        public_root.mkdir()
        for name in PUBLIC:
            info = observed_file(image, name)
            output["publicFiles"].append(info)
            if info["type"] != "regular":
                continue
            value = run(["unsquashfs", "-cat", str(image), name])
            if value.returncode != 0 or len(value.stdout) > 16 * 1024 * 1024:
                raise ValueError("Cannot read bounded whitelisted public file")
            destination = public_root / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(value.stdout)
            info.update({"bytes": len(value.stdout), "sha256": hashlib.sha256(value.stdout).hexdigest()})
        actual_home = root / "static-public-only-home"
        packaged_home = root / "packaged-public-only-home"
        actual_home.mkdir(mode=0o700)
        packaged_home.mkdir(mode=0o700)
        for name in ("pubring.gpg", "pubring.kbx", "trustdb.gpg"):
            file = public_root / "etc/pacman.d/gnupg" / name
            if file.is_file():
                shutil.copyfile(file, actual_home / name)
        output["staticPublicKeyring"] = fingerprints(actual_home)
        keyrings = [file for file in (public_root / "usr/share/pacman/keyrings").glob("*.gpg") if file.name in ("archlinux.gpg", "cachyos.gpg")]
        output["packagedPublicKeyrings"] = fingerprints(packaged_home, keyrings)
        database = project / "evidence/build/reports/repository-databases/cachyos.db"
        descriptions = run(["tar", "-xOf", str(database)])
        if descriptions.returncode != 0:
            raise ValueError("Cannot read retained repository metadata")
        records = [parse_desc(text) for text in re.split(r"(?=^%FILENAME%$)", descriptions.stdout.decode(), flags=re.MULTILINE) if text]
        record = next(record for record in records if record.get("NAME") == ["cachyos-keyring"])
        filename = record["FILENAME"][0]
        if not re.fullmatch(r"[A-Za-z0-9_.:+-]+\.pkg\.tar\.zst", filename):
            raise ValueError("Unexpected package identity")
        url = "https://mirror.cachyos.org/repo/x86_64/cachyos/" + urllib.parse.quote(filename, safe="")
        package = root / "signed-package.pkg.tar.zst"
        if package.exists():
            raise ValueError("Requires a new signed fixture path")
        downloaded = run(["curl", "--fail", "--location", "--silent", "--show-error", "--max-time", "90", "--output", str(package), url])
        if downloaded.returncode != 0 or not package.is_file() or package.stat().st_size > 16 * 1024 * 1024:
            raise ValueError("Cannot retrieve bounded public signed fixture")
        digest = hashlib.sha256(package.read_bytes()).hexdigest()
        if digest != record["SHA256SUM"][0]:
            raise ValueError("Downloaded package differs from retained signed input metadata")
        signature = root / "signed-package.sig"
        signature.write_bytes(base64.b64decode(record["PGPSIG"][0], validate=True))
        # Vendor .gpg inputs may be ASCII-armored; gpgv expects packet/keybox
        # keyrings. Import PUBLIC material in a fresh scratch home, then export
        # only public packets. This neither creates a local signing key nor
        # changes ownertrust in the original image/installed target.
        import_home = root / "fixture-public-import-home"
        import_home.mkdir(mode=0o700)
        vendor = [file for file in keyrings if file.name == "cachyos.gpg"]
        imported = run(["gpg", "--no-options", "--homedir", str(import_home), "--batch", "--import", *map(str, vendor)])
        if imported.returncode != 0:
            raise ValueError("Cannot parse shipped CachyOS public verification material")
        exported = run(["gpg", "--no-options", "--homedir", str(import_home), "--batch", "--export"])
        if exported.returncode != 0 or not exported.stdout or len(exported.stdout) > 16 * 1024 * 1024:
            raise ValueError("Cannot canonicalize bounded public verification packets")
        canonical = root / "fixture-public-keyring.gpg"
        canonical.write_bytes(exported.stdout)
        output["fixtureCanonicalPublicKeyring"] = fingerprints(import_home)
        arguments = ["gpgv", "--homedir", str(import_home), "--status-fd", "1", "--keyring", str(canonical)]
        packaged = public_status(run([*arguments, str(signature), str(package)]))
        actual = public_status(run(["gpg", "--no-options", "--homedir", str(actual_home), "--batch", "--no-tty", "--no-auto-key-retrieve", "--no-auto-key-import", "--status-fd", "1", "--verify", str(signature), str(package)]))
        tampered = root / "tampered-package.pkg.tar.zst"
        altered = bytearray(package.read_bytes())
        altered[-1] ^= 1
        tampered.write_bytes(altered)
        tampered_result = public_status(run([*arguments, str(signature), str(tampered)]))
        unsigned_result = public_status(run([*arguments, str(package)]))
        output["signedPackage"] = {"name": record["NAME"][0], "version": record["VERSION"][0], "sha256": digest,
                                   "packagedPublicKeyVerification": packaged, "staticPublicTrustVerification": actual,
                                   "tamperedPayloadVerification": tampered_result, "noDetachedSignatureVerification": unsigned_result,
                                   "fixtureScope": "GPG cryptographic/public-trust observations only; this is not an assertion of successful libalpm installation or populated installed ownertrust."}
        if packaged["exitCode"] != 0 or not any(status["status"] == "VALIDSIG" for status in packaged["publicStatus"]):
            raise ValueError("Packaged public keys did not establish the signed fixture's authenticity")
        if tampered_result["exitCode"] == 0 or unsigned_result["exitCode"] == 0:
            raise ValueError("Signature negative fixture was unexpectedly accepted")
        output["result"] = "observed-public-trust-and-signed-input"
    finally:
        (reports / "audit.json").write_text(json.dumps(output, indent=2) + "\n")
    print(json.dumps({"result": output["result"], "staticPrimaryKeys": len(output["staticPublicKeyring"]["primaryFingerprints"]),
                      "packagedPrimaryKeys": len(output["packagedPublicKeyrings"]["primaryFingerprints"]), "signedFixture": output["signedPackage"]}, indent=2))


if __name__ == "__main__":
    main()
