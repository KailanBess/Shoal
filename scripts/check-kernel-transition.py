#!/usr/bin/env python3
"""Qualify only an actual public-preview kernel transaction and verified reboot."""
import json
from pathlib import Path


def marker(path, prefix):
    with path.open(encoding="utf-8") as stream:
        text = stream.read(8 * 1024 * 1024 + 1)
    if len(text) > 8 * 1024 * 1024:
        raise ValueError("Oversized kernel-transition evidence")
    values = [line[len(prefix):] for line in text.splitlines() if line.startswith(prefix)]
    if len(values) != 1:
        raise ValueError("Missing or ambiguous kernel-transition marker")
    return json.loads(values[0])


def verify(before, after, expected):
    if (before.get("beforeRunningKernel") != expected or before.get("kernelTransitionAvailable") is not True
            or not isinstance(before.get("expectedKernel"), str) or before["expectedKernel"] == expected
            or after.get("kernel") != before["expectedKernel"] or after.get("kernelTransitionObserved") is not True
            or not isinstance(before.get("changedPackages"), list) or not before["changedPackages"]
            or after.get("changedPackageCount") != len(before["changedPackages"])):
        raise ValueError("A real signed-package kernel change and matching final reboot are required")
    return {"beforeKernel": expected, "afterKernel": after["kernel"], "changedPackageCount": after["changedPackageCount"],
            "scope": "Actual public-preview Calamares VM after explicit maintenance-package installation, native pacman policy and networkless checked reboot; not unchanged-public-image, power-loss or hardware qualification"}


if __name__ == "__main__":
    root = Path("reports/calamares")
    request = json.loads(Path("config/published-kernel-upgrade.json").read_text())
    before = marker(root / "online-upgrade/serial.log", "SHOAL_CALAMARES_ONLINE_UPGRADE_RESULT=")
    after = marker(root / "online-reboot/serial.log", "SHOAL_CALAMARES_ONLINE_REBOOT_PASSED=")
    value = verify(before, after, request["expectedBeforeKernel"])
    Path("reports/kernel-transition.json").write_text(json.dumps(value, indent=2) + "\n")
    print(json.dumps(value))
