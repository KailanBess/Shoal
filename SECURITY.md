# Shoal security boundaries

Shoal is a development preview. A passed test qualifies its recorded scenario and source revision; it does not certify the OS or every third-party application as secure.

## Privileges and recovery

The seven graphical apps run as the desktop account. System package changes use normal administrator authentication and pacman signature policy. The narrow system/recovery helpers validate the installed Btrfs/EFI layout, checkpoint identities and explicit restore confirmation. They preserve a failed root and recovery journal instead of guessing at rollback after interrupted writes. Home data and game saves need their own backups. The tested offline restore used a disposable VM; power loss during package writes and actual kernel transitions remain separate gates.

FishTank record recovery uses an authenticated AES-GCM envelope and PBKDF2-HMAC-SHA256 with independent salt/nonce values. Authentication precedes publication to a new private file. Wrong passwords, malformed headers, tampering, linked/special files, existing destinations and cancellations have generated-data regression checks. This does not protect an unlocked session from another process running as the same user.

## Untrusted files and network content

File and record operations enforce size/type/path limits, preserve unknown fields, refuse linked paths and avoid overwriting existing export destinations. These are checked operations, not an operating-system sandbox; concurrent hostile filesystem changes and compromised native parsers are outside that assurance.

FishTank scans a private copy of up to 32 MiB. Archive expansion, file count, recursion and scan time are bounded. An engine limit is an incomplete/unknown result. Definitions are maintained separately; no detections is not a guarantee of safety.

FishNet starts mpv without user configuration, scripts or downloader plugins, and disables implicit references and neighboring-file loading. Subtitles must be selected explicitly. The regression suite uses a disguised local playlist and a loopback listener to check that its hidden URL is not requested. Native media/PDF/image decoders remain unprivileged processes with resource limits where implemented, not a full filesystem/network sandbox. Keep the distribution's codec and parser packages updated.

## Dependency and release checks

The read-only `Native dependency security audit` workflow restores Linux dependencies for every native project and the exact pinned FishBowl source. All restore warnings, including advisory-service failures, fail the check. Known NuGet advisories at every severity and in transitive dependencies fail the audit. Its report records the check time; it does not audit distribution packages, firmware, drivers, the live service state, or every line of dependency source. New advisories can appear after a successful run.

GitHub Actions use fixed action commits and read-only permissions by default. Publication uses separate reviewed requests and scoped write jobs. Existing public ISO bytes do not acquire later source fixes; a new built and verified image is required to deliver them.

## Open release qualifications

Physical PC/controller/graphics/audio/network behavior, Secure Boot/signing, disk encryption, interrupted upgrades, kernel transitions, full app feature parity, source/license closure and a complete native-package vulnerability inventory are not established by the current preview. Keep these gates open until exact-image evidence exists. Do not call the preview production-ready or fully audited while they remain open.
