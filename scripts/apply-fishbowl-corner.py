#!/usr/bin/env python3
"""Apply reviewed native corner sources only to the exact pinned FishBowl checkout."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import xml.etree.ElementTree as ET


def apply(source, project, references=None):
    source, project = Path(source).resolve(strict=True), Path(project).resolve(strict=True)
    if not any(source.is_relative_to(project / folder) for folder in (".cache", "build")):
        raise ValueError("Apply only to this checkout's isolated cache or build source")
    references = project if references is None else Path(references).resolve(strict=True)
    if references != project and not any(references.is_relative_to(project / folder) for folder in (".cache", "build")):
        raise ValueError("Shared build sources must remain inside this isolated checkout")
    config = json.loads((project / "config/fishbowl-corner-overlay.json").read_text(encoding="utf-8"))
    commit = subprocess.run(["git", "-c", "safe.directory=" + str(source), "-C", str(source), "rev-parse", "HEAD"],
                            check=True, capture_output=True, text=True).stdout.strip()
    if commit != config["baseCommit"]:
        raise ValueError("Native corner overlay requires the exact reviewed FishBowl source")
    for name, expected in config["inputs"].items():
        path = source / name
        # The pinned upstream source is LF text. Git's Windows archive/checkout
        # can materialize CRLF; accept only that exact line-ending conversion.
        if path.is_symlink() or hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).hexdigest() != expected:
            raise ValueError("FishBowl overlay input differs: " + name)
    main = source / "FishBowl.Avalonia/MainWindow.cs"
    text = main.read_text(encoding="utf-8")
    anchors = {"            ConfigureProfiles();": "            ConfigureProfiles();\n            ConfigureCornerLauncher();",
               '                MenuAction("FishBowl settings...", "settings", ShowSettings),':
               '                MenuAction("FishBowl settings...", "settings", ShowSettings),\n                MenuAction("Corner launcher and character...", "image", ShowCornerSettings),'}
    for old, new in anchors.items():
        if text.count(old) != 1:
            raise ValueError("FishBowl overlay anchor is not unique")
        text = text.replace(old, new)
    definition = source / "FishBowl.Avalonia/FishBowl.Avalonia.csproj"
    document = ET.fromstring(definition.read_text(encoding="utf-8"))
    group = ET.SubElement(document, "PropertyGroup")
    ET.SubElement(group, "ImplicitUsings").text = "enable"
    ET.SubElement(group, "NoWarn").text = "$(NoWarn);CS8632"
    group = ET.SubElement(document, "ItemGroup")
    for path, tag in [(references / "src/FishBowl.Corner.Core/FishBowl.Corner.Core.csproj", "ProjectReference"),
                      (references / "src/Shared.Avalonia/CornerLauncher.cs", "Compile")]:
        attributes = {"Include": os.path.relpath(path, definition.parent).replace(os.sep, "/")}
        if tag == "Compile":
            attributes["Link"] = "CornerLauncher.cs"
        ET.SubElement(group, tag, attributes)
    partial = source / "FishBowl.Avalonia/MainWindow.Corner.cs"
    if partial.exists():
        raise ValueError("Refusing an existing FishBowl corner adapter")
    # No downloaded source or patch runs as a script. Only fixed reviewed text
    # and explicit project entries are installed after both input hashes agree.
    main.write_text(text, encoding="utf-8", newline="\n")
    ET.indent(document)
    definition.write_text(ET.tostring(document, encoding="unicode") + "\n", encoding="utf-8")
    shutil.copyfile(project / "patches/fishbowl/MainWindow.Corner.cs", partial)
    receipt = {"baseCommit": commit, "overlay": "Shoal native corner adapter", "files": {}}
    for path in (main, definition, partial):
        receipt["files"][path.relative_to(source).as_posix()] = hashlib.sha256(path.read_bytes()).hexdigest()
    (source / "SHOAL-CORNER-OVERLAY.json").write_text(json.dumps(receipt, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source")
    parser.add_argument("project")
    parser.add_argument("--references")
    arguments = parser.parse_args()
    apply(arguments.source, arguments.project, arguments.references)
