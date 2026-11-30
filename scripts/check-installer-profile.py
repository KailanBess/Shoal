#!/usr/bin/env python3
"""Validate the actual installed Calamares templates without starting its UI."""
import importlib.util
import json
from pathlib import Path
import sys

project = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("shoal_installer", project / "desktop/shoal-installer.py")
installer = importlib.util.module_from_spec(spec)
spec.loader.exec_module(installer)
if len(sys.argv) != 3:
    raise SystemExit("Usage: check-installer-profile.py BUILT_ROOT NEW_REPORT_PROFILE")
source = Path(sys.argv[1]).resolve(strict=True)
target = Path(sys.argv[2]).absolute()
if not source.is_relative_to(project / "build") or not target.resolve().is_relative_to(project / "build/reports"):
    raise ValueError("Requires this checkout's built root and new report directory")
for parent in [target, *target.parents]:
    if parent == project:
        break
    if parent.is_symlink():
        raise ValueError("Linked profile output parent")
lock = json.loads((project / "config/installer-upstream.json").read_text())
version = json.loads((project / "config/preview.json").read_text())["version"]
installer.prepare_configuration(source, target, lock, version)
print("Actual image installer templates validated; UI/disk installation remains separate acceptance.")
