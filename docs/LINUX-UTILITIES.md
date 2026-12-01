# Native Linux utility editions

Reference: Aquarium Windows source `ebdf5057ce7e12beea768c3f54e5f854674c5f9a` (0.16.0), utilities under `tools/`. Reef handles file organization, Sonar handles device records, and Current launches workspaces. The existing aquatic form/list/action layout is retained. The native UI adapter is Avalonia 11.3.22, matching the existing Aquarium/FishBowl Linux framework. The source stays in Shoal; Windows applications are unchanged.

## Capability ledger

| Utility/reference capability | Linux implementation | Evidence and qualification |
| --- | --- | --- |
| Device records, serials, receipt references, warranty and maintenance dates/reminders | Native list/editor, explicit save/delete, receipt picker, optional ISO date fields, minute reminder refresh | Portable record/validation checks; actual Linux UI and installed persistence acceptance required |
| Workspace save/open/remove | Native named groups with explicit executable picker, exact argument arrays, preview/confirmation, per-app start results | No shell expansion; missing/non-executable/linked targets refused. Start is not proof of successful app readiness |
| Capture/restore desktop window layouts | Linux equivalent stores app groups; Wayland owns window placement and arbitrary coordinates are unavailable | Platform-limited, visibly explained. No false layout-restoration claim |
| Folder tabs, filters, bookmarks and text preview | Eight explicit folder tabs, immediate bounded listings, separate bookmark records, read-only UTF-8 preview up to 1 MiB | Links/special files displayed without following; partial listing and unavailable metadata remain explicit |
| Rename/move review, session undo and recovery | Prefix/move preview with hashes; apply requires confirmation; verified same-directory temporary copy, no-overwrite publication, source recheck, progress journal; inverse plan for last complete operation | Generated-file tests cover collisions, changed sources, cancellation, partial operations and undo. Linux checks exercise actual cross-filesystem copying |
| Exact duplicate comparison/new JSON export | Portable `FileComparison.cs` retained from the reference above, public service adapter and Linux special-file checks added | Original bounded length/SHA-256 algorithm and partial-coverage states retained; no automatic deletion |
| Windows profile migration | Separate versioned Linux profile files; no implicit Windows import | Planned reviewed mapping/import, especially executable and receipt paths. Existing Windows records are never overwritten |

All three programs are independent of a running Aquarium hub or account. A split pacman package shares one runtime while preserving independent desktop launchers and package identities. `aquarium-utilities-runtime-shoal` owns the binaries; system package management owns upgrades, never a ZIP updater. Full suite acceptance still requires the package integration, actual live/installed launch and persistence evidence; source availability alone does not establish built-in delivery.

## Record boundaries

Profiles use `$XDG_DATA_HOME/AquariumDeviceInventory`, `AquariumWorkspaceLauncher` and `AquariumFileOrganizer` (default `~/.local/share/…`). An explicitly relative XDG path is refused. Each version-1 record document requires `Version` and `Records`, has an 8 MiB read/write bound, an independent writer lease, atomic same-directory publication and external-change detection. Unknown envelope/record fields survive edits. Corrupt/unsupported records stop affected startup and remain on disk. Receipt references point to external files; receipts are not copied or silently included in backups. No automatic profile migration occurs.

File Organizer selections and destinations cannot be inside its own profile/program directories. Sources are regular files, with linked ancestors refused and Linux file types checked using [statx](https://man.archlinux.org/man/statx.2.en). Move review supports 1,000 paths, 256 MiB per file and 4 GiB per plan. Copies are verified and directories synchronized before the original is removed. Cancellation after destination publication can leave two copies, which recovery records explain. Failure never triggers automatic recovery or deletion of an existing destination. File contents, ownership, ACLs, extended attributes and filesystem snapshots need separate backups/qualification; copy-based moves retain permissions and modification time, not every filesystem metadata feature. Path checks are not a kernel security sandbox against non-cooperating filesystem writers.

Recovery journals contain paths, hashes and progress, not file contents. Inspect both locations after interruption. A completed move may precede its recorded completion if recording fails. Session undo is available after a wholly completed operation; partial-operation recovery stays an explicit manual review. Durable journal/publication handling is not a claim of power-loss qualification on arbitrary filesystems.

The dedicated utilities workflow runs the generated-record/filesystem suite on Linux, compiles the native UI, validates desktop files and launches all three real windows under Xvfb using isolated profiles. It retains initial/scrolled frames and logs for review. Physical displays, screen readers, controller focus, installed-system persistence and abrupt power-loss acceptance remain separate.
