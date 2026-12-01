#!/usr/bin/python3
"""Prepare the reviewed offline Calamares profile; disk selection stays in its UI."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile


def replace_once(text, pattern, replacement):
    value, count = re.subn(pattern, replacement, text, flags=re.MULTILINE)
    if count != 1:
        raise ValueError("Installer configuration layout changed; review is required")
    return value


def prepare_configuration(source, target, lock, version):
    if not re.fullmatch(r"\d+\.\d+\.\d+-preview\.\d+", version):
        raise ValueError("Invalid image version")
    if lock.get("schemaVersion") != 1 or len(lock.get("files", {})) != 9:
        raise ValueError("Invalid audited installer lock")
    # Refuse changed upstream templates before starting a destructive UI. The
    # reference is the actual previously audited ISO, not a moving Git branch.
    for name, expected in lock["files"].items():
        if name.startswith("/") or ".." in Path(name).parts or not re.fullmatch(r"[a-f0-9]{64}", expected):
            raise ValueError("Invalid locked configuration path")
        file = source / name
        if not file.is_file() or file.stat().st_size > 256 * 1024 or hashlib.sha256(file.read_bytes()).hexdigest() != expected:
            raise ValueError("Audited installer input differs: " + name)
    if target.exists() or target.is_symlink():
        raise ValueError("Requires a new private installer configuration")
    shutil.copytree(source / "usr/share/calamares", target, symlinks=False)
    shutil.copytree(source / "etc/calamares", target, dirs_exist_ok=True, symlinks=False)
    settings = (source / "usr/share/calamares/settings_offline.conf").read_text()
    for required in ("  - unpackfs\n", "  - packages@offline\n", "  - umount\n"):
        if settings.count(required) != 1:
            raise ValueError("Unrecognized offline job sequence")
    settings = replace_once(settings, r"^instances:$", "instances:\n- id: shoal-prepare\n  module: shellprocess\n  config: shellprocess-shoal-prepare.conf\n\n- id: shoal-finish\n  module: shellprocess\n  config: shellprocess-shoal-finish.conf\n")
    settings = settings.replace("  - unpackfs\n", "  - unpackfs\n  - shellprocess@shoal-prepare\n")
    # Avoid upstream package-removal/bootloader-download cleanup. The image's
    # packages are retained; only explicit live-session configuration is removed.
    settings = replace_once(settings, r"^  - shellprocess@before\n", "")
    settings = replace_once(settings, r"^  - shellprocess\n", "")
    settings = settings.replace("  - umount\n", "  - shellprocess@shoal-finish\n  - umount\n")
    settings = replace_once(settings, r"^branding: cachyos$", "branding: shoal")
    (target / "settings.conf").write_text(settings)
    modules = target / "modules"
    for phase in ("prepare", "finish"):
        (modules / ("shellprocess-shoal-" + phase + ".conf")).write_text(
            "---\ndontChroot: false\ntimeout: 1200\nscript:\n  - command: /usr/lib/shoal-installer/finalize " + phase + "\n")
    boot = (modules / "bootloader.conf").read_text()
    # The shipped module treats a present-but-empty storage key as a missing
    # chooser selection and silently skips installation. Absence selects the
    # fixed efiBootLoader configuration in this offline profile.
    boot = replace_once(boot, r'^efiBootLoaderVar:.*\n', '')
    boot = replace_once(boot, r'^efiBootLoader:.*$', 'efiBootLoader: "systemd-boot"')
    boot = replace_once(boot, r'^efiBootloaderId:.*$', 'efiBootloaderId: "shoal"')
    (modules / "bootloader.conf").write_text(boot)
    partition = (modules / "partition.conf").read_text()
    partition = replace_once(partition, r'^availableFileSystemTypes:.*$', 'availableFileSystemTypes: ["btrfs"]')
    # The offline profile has no bootloader chooser, so these conflicting online
    # overrides have no role. Retain the reviewed /boot EFI + Btrfs defaults.
    partition = replace_once(partition, r'^bootloaderOverrides:[\s\S]*\Z', '')
    (modules / "partition.conf").write_text(partition)
    locale = (modules / "locale.conf").read_text()
    locale = replace_once(locale, r'^([ \t]*)style:[ \t]*"json".*$', r'\1style: "none"')
    (modules / "locale.conf").write_text(locale)
    users = (modules / "users.conf").read_text()
    users = replace_once(users, r'^([ \t]+)forbidden_names:[ \t]*$', r'\1forbidden_names:\n\1  - liveuser')
    users = replace_once(users, r'^setRootPassword:[ \t]*true$', 'setRootPassword: false')
    users = replace_once(users, r'^doReusePassword:[ \t]*true$', 'doReusePassword: false')
    (modules / "users.conf").write_text(users)
    (modules / "welcome.conf").write_text('---\nshowSupportUrl: true\nshowKnownIssuesUrl: true\nrequirements:\n  requiredStorage: 28\n  requiredRam: 2\n  check: [storage, ram, power, root, screen]\n  required: [storage, ram, root]\ngeoip:\n  style: none\n')
    branding = target / "branding/shoal"
    branding.mkdir(parents=True)
    shutil.copyfile(source / "usr/share/pixmaps/aquarium.ico", branding / "aquarium.ico")
    (branding / "branding.desc").write_text('---\ncomponentName: shoal\nwelcomeStyleCalamares: false\nwindowSize: 980px,600px\nwindowPlacement: center\nsidebar: widget\nnavigation: widget\nstrings:\n  productName: "Shoal OS"\n  shortProductName: "Shoal"\n  version: "' + version + '"\n  shortVersion: "' + version + '"\n  bootloaderEntryName: "Shoal"\n  productUrl: "https://github.com/KailanBess/Shoal"\n  supportUrl: "https://github.com/KailanBess/Shoal/issues"\n  knownIssuesUrl: "https://github.com/KailanBess/Shoal/blob/main/docs/INSTALLATION.md"\nimages:\n  productLogo: aquarium.ico\n  productIcon: aquarium.ico\n  productWelcome: aquarium.ico\nstyle:\n  SidebarBackground: "#102630"\n  SidebarText: "#e6f4f6"\n  SidebarTextCurrent: "#102630"\n  SidebarBackgroundCurrent: "#75d9d2"\n')
    # Calamares requires a slideshow key even for a static installation page.
    # An original local image needs no QML engine or downloaded presentation.
    with (branding / "branding.desc").open("a") as descriptor:
        descriptor.write('slideshow: ["aquarium.ico"]\nuploadServer:\n  type: none\n')
    # Completion uses these fields directly rather than composing productName.
    description = branding / "branding.desc"
    text = description.read_text()
    text = replace_once(text, r'^  shortProductName: "Shoal"$',
                        '  shortProductName: "Shoal"\n  versionedName: "Shoal OS ' + version + '"\n  shortVersionedName: "Shoal ' + version + '"')
    description.write_text(text)
    return target


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--authorized", action="store_true")
    arguments = parser.parse_args()
    if not Path("/run/archiso/bootmnt").is_dir() or not Path("/sys/firmware/efi").is_dir():
        raise ValueError("Use the Shoal UEFI live environment for offline installation")
    if not arguments.authorized and os.geteuid() != 0:
        # Normal product authorization in a visible terminal. No hidden password
        # entry, unattended disk selection or parent chat approval is involved.
        return subprocess.run(["/usr/bin/konsole", "--hold", "-e", "/usr/bin/sudo",
                               "--preserve-env=DISPLAY,XAUTHORITY", "/usr/bin/shoal-installer", "--authorized"], check=False).returncode
    if os.geteuid() != 0:
        raise ValueError("Administrator authorization is required")
    data = Path("/usr/share/shoal-installer")
    lock = json.loads((data / "installer-upstream.json").read_text())
    required = json.loads((data / "required-packages.json").read_text())["packages"]
    if not isinstance(required, list) or len(required) != 9 or any(not isinstance(name, str) or not re.fullmatch(r"[a-z][a-z0-9-]{0,63}", name) for name in required) or len(set(required)) != 9:
        raise ValueError("Invalid required package inventory")
    subprocess.run(["/usr/bin/pacman", "--config", "/etc/aquarium/pacman-query.conf", "--query", *required], check=True)
    version = json.loads(Path("/etc/shoal-release").read_text())["version"]
    with tempfile.TemporaryDirectory(prefix="shoal-installer-", dir="/run") as directory:
        profile = prepare_configuration(Path("/"), Path(directory) / "profile", lock, version)
        environment = {"PATH": "/usr/bin", "HOME": "/root", "LANG": os.environ.get("LANG", "C.UTF-8"),
                       "QT_QPA_PLATFORM": "xcb", "CALAMARES_SKIP_GEOIP": "1"}
        for name in ("DISPLAY", "XAUTHORITY"):
            if name in os.environ:
                environment[name] = os.environ[name]
        return subprocess.run(["/usr/bin/dbus-launch", "/usr/bin/calamares", "--config", str(profile)],
                              env=environment, check=False).returncode


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        import sys
        print("Shoal offline installer did not start: " + str(error), file=sys.stderr)
        raise SystemExit(1)
