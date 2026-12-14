# Shoal security boundaries

Shoal is a development preview. A passed test qualifies its recorded scenario and source revision; it does not certify the OS or every third-party application as secure.

## Privileges and recovery

The seven graphical apps run as the desktop account. System package changes use normal administrator authentication and pacman signature policy. The narrow system/recovery helpers validate the installed Btrfs/EFI layout, checkpoint identities and explicit restore confirmation. They preserve a failed root and recovery journal instead of guessing at rollback after interrupted writes. Home data and game saves need their own backups. Native offline restore was tested in a disposable VM. A separately patched public-preview VM passed a `7.3.5` to `7.3.7` kernel transition; this is not power-loss, across-version rollback or physical-device qualification.

The installed maintenance hook uses native `kernel-install` to prepare and verify both supported kernels before retiring only stale BLS entries belonging to that installation. It requires protected paths, a completed installer receipt and the mounted EFI partition. Firmware key enrollment and reboot are not requested. Shoal's upgrade wrapper additionally checks current boot entries after package success: native pacman can return zero despite a failed post-hook. A failed separate check records `boot-verification-failed` and returns 74. An absent supported installation/helper is explicitly unavailable, not a boot-readiness claim. The old unchanged public image lacks these fixes; see the exact [patched-preview transition receipt](docs/evidence/patched-preview-kernel-transition-review.json).

The offline EFI archive limit counts every exposed tar member, including the optional root directory. Duplicate roots and directory payloads are refused; they cannot bypass the member count by being skipped before accounting. This later guard is included in `shoal-system 0.1.0pre3-5`; existing image bytes retain their earlier helper. A bounded archive and a retained journal are not a power-loss or automatic-rollback guarantee.

FishTank record recovery uses an authenticated AES-GCM envelope and PBKDF2-HMAC-SHA256 with independent salt/nonce values. Authentication precedes publication to a new private file. Wrong passwords, malformed headers, tampering, linked/special files, existing destinations and cancellations have generated-data regression checks. This does not protect an unlocked session from another process running as the same user.

## Untrusted files and network content

File and record operations enforce size/type/path limits, preserve unknown fields, refuse linked paths and avoid overwriting existing export destinations. These are checked operations, not an operating-system sandbox; concurrent hostile filesystem changes and compromised native parsers are outside that assurance.

New File Organizer comparison JSON exports, which include selected paths, are created privately on Linux before writing content. Their temporary and published inode uses owner-only read/write permissions subject to the process umask. Existing exports are not retroactively changed, and native Windows ACL inheritance is retained. Updated integration package revisions are required because the comparison service is in a shared embedded library; earlier ISO bytes do not contain this change.

FishTank scans a private copy of up to 32 MiB. Archive expansion, file count, recursion and scan time are bounded. An engine limit is an incomplete/unknown result. Definitions are maintained separately; no detections is not a guarantee of safety.

ZIP preflight requires the directory, local headers and streaming descriptors to agree before delegating stored/deflated members to the engine. Unsupported/conflicting layouts, encrypted/ZIP64 extras, and overlapping or unindexed local records remain incomplete. This metadata check does not independently decompress data or cover every container format. FishTank package `0.1.0pre3-3` includes this later hardening; previously built images retain their earlier scanner bytes.

FishNet starts mpv without user configuration, scripts or downloader plugins, and disables implicit references and neighboring-file loading. Subtitles must be selected explicitly. The regression suite uses a disguised local playlist and a loopback listener to check that its hidden URL is not requested. Native media/PDF/image decoders remain unprivileged processes with resource limits where implemented, not a full filesystem/network sandbox. Keep the distribution's codec and parser packages updated.

Protected-PDF operations use a shared deadline for stdin/stdout/stderr and cancel pending pipe reads before cleanup. FishNet `0.1.0pre1-3` additionally stops the owned process tree when its parent remains running; pipe cancellation can return promptly even if an already exited parent left an inherited stderr holder. This is not full orphan containment. Already cancelled requests do not start a backend. Previously built images retain their earlier PDF cleanup code.

## Dependency and release checks

The read-only `Native dependency security audit` workflow restores Linux dependencies for every native project and the exact pinned FishBowl source. All restore warnings, including advisory-service failures, fail the check. Known NuGet advisories at every severity and in transitive dependencies fail the audit. Its report records the check time; it does not audit distribution packages, firmware, drivers, the live service state, or every line of dependency source. New advisories can appear after a successful run.

`Retained image native advisory inventory` separately records a bounded Arch tracker snapshot and native libalpm version comparisons against an exact, hash-checked image inventory. The reviewed security candidate has 1,038 packages: 171 package names produce 607 package/advisory comparisons across 606 tracker groups, of which 557 have installed versions at or after the recorded fixed bound. Fifty records have no fixed bound and require upstream review. The other 867 package names have no exact tracker match; CachyOS variants and bundled/custom dependencies need additional mapping and patch review. These counts describe coverage, not confirmed vulnerability counts or an all-clear. The report always keeps complete-audit and release-approval claims false; the final-image summary is in `docs/evidence/kernel-maintenance-review.json`, with exact input and artifact hashes.

GitHub Actions use fixed action commits and read-only permissions by default. Publication uses separate reviewed requests and scoped write jobs. Existing public ISO bytes do not acquire later source fixes; a new built and verified image is required to deliver them.

## Open release qualifications

Physical PC/controller/graphics/audio/network behavior, Secure Boot/signing, disk encryption, interrupted upgrades, kernel rollback across versions, full app feature parity, source/license closure and complete native advisory applicability/patch review are not established by the current preview. Keep these gates open until exact-image evidence exists. Do not call the preview production-ready or fully audited while they remain open.
