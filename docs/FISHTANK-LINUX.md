# FishTank Linux

Native, unprivileged security companion for Shoal. This is a Linux edition, with the original FishTank icon and identity. The [Windows 0.20.0 reference](https://github.com/KailanBess/FishTank/tree/ad2d92319c19ac6d142b12849b1476fe0f457bfa) and icon SHA-256 are retained in `packages/fishtank/REFERENCE.json`. The independent Windows app and its data are unchanged.

## Capability mapping

| Windows reference | Native Linux behavior |
| --- | --- |
| Protection/readiness dashboard | Observed memory/storage, process privilege, firewall/SSH unit states and system checkpoint context. Unknown, denied and malformed evidence remain unknown; no aggregate protected/safe score. |
| Windows Defender scan control | Explicit ClamAV check of a selected regular file, capped at 32 MiB. The engine scans a private copy of the selected bytes; cancel stops only FishTank's child process. Missing definitions/errors do not become a clean result. No removal or quarantine flags are used. |
| Permissions review and access history | Descriptor-observed UID/GID/mode and SHA-256 for a chosen file, capped at 8 MiB. Windows camera/microphone history and Windows policy controls are not inferred on Linux. |
| Authenticated recovery | New passphrase-protected copies of selected JSON records and authenticated verification/restore to a **new** JSON file. The original bytes, Unicode and unknown fields are preserved. Source profiles and existing destinations are never overwritten. |
| Windows credential vault, app lock and MFA | Windows DPAPI/credential/MFA records are not migrated or treated as Linux authentication. Linux account permissions govern the session; each recovery operation requires its independent passphrase. |
| Support reports | Explicit new local JSON export of health evidence; no usernames, selected paths, credentials, recovery plaintext or hardware identifiers are collected for export. No upload occurs. |
| Windows updates/security settings | Remain platform-specific. System updates/checkpoints use the separate administrator terminal/pacman path; FishTank's GUI refuses root. No security setting changes from opening or refreshing it. |

Alt+1 through Alt+6 select Overview, Permissions, File scan, Recovery, Support and Settings. `fishtank --recovery LOCAL_BACKUP` opens the recovery page without decrypting it; Ctrl+Shift+V invokes its explicit authenticate/verify action. Encrypted backup associations do not change an existing default app automatically.

## Recovery format and boundaries

The versioned `FTLNX001` envelope uses the .NET [AES-GCM authenticated-encryption API](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.aesgcm.decrypt?view=net-10.0), with a fresh 16-byte salt, 12-byte nonce and 16-byte authentication tag. A 32-byte key is derived using PBKDF2-HMAC-SHA256 at 600,000 iterations; this work factor follows [OWASP's PBKDF2 guidance](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html). This is not a FIPS-validation or full security-audit claim.

The entire fixed header is authenticated. Header/version/work-factor/length bounds are checked before expensive derivation or allocation. The encrypted body includes the original basename, byte count, creation time, SHA-256 and exact JSON bytes. Authentication and JSON/hash validation precede any restore publication. New backups require at least 12 passphrase characters; losing that passphrase loses recovery access. Passphrases are not persisted or passed to an external command. Owned key/plaintext buffers are cleared; this does not promise that managed strings or the desktop environment provide memory protection.

On Linux, final file opens use `O_NOFOLLOW`, `O_NONBLOCK` and descriptor `statx` type/size checks; paths with linked parents/final links are refused. Recovery output is created privately with mode 0600 and atomic publication that refuses existing targets. Backup/restore does not automatically import records, replace a live profile, migrate Windows-protected secrets or back up game libraries/system snapshots. Filesystem/source changes remain point-in-time observations.

[ClamAV scanning behavior](https://docs.clamav.net/manual/Usage/Scanning.html) depends on the installed engine and signature database. Shoal's generated-signature test verifies the integration, not threat coverage or official database freshness. Administrators maintain definitions separately; “no detections reported” is deliberately limited to that engine check.

The engine is configured for 32 MiB per member, 64 MiB total, 1,000 files, 16 recursive levels and 60 seconds of scan time. Engine limit alerts produce an incomplete/unknown result, including when the engine uses its heuristic detection exit code. A bounded ZIP metadata preflight independently refuses oversized declared members/totals, excess entries and encrypted/split/ZIP64 or malformed layouts before expansion. This is necessary because the tested engine returned no detections for a generated oversized ZIP member despite the alert setting. The 33 MiB ZIP regression must remain incomplete; a separate harmless generated signature verifies the actual engine. These checks do not establish complete inspection of every nested archive format or guarantee threat coverage.

## Verification

Generated-data checks cover exact Unicode/unknown-field recovery, wrong passphrase, salt/nonce/header/tag/cipher tampering, unknown/truncated data, malformed JSON, cancellation before publication, random independent envelopes and overwrite refusal. Linux adds private file modes, linked/special-file refusal and a real installed ClamAV engine with a harmless generated signature. The native UI job renders all six routes and attempts actual wrong/correct recovery authentication, retaining screenshots for review. No personal files or credentials are used.

Source/UI checks are separate from the exact ISO's installed-app, controller, accessibility, physical-device and operational security acceptance. The new package must still pass the next image's launch and installed-persistence checks before those milestones are claimed.

Initial Linux qualification: [native checks and UI](https://github.com/KailanBess/Shoal/actions/runs/46521911543) passed at source `a5281ce5a8335b3350b93b594819d926bf0f6f47`: 32 generated-data Linux checks including actual ClamAV detection, descriptor/special-file and private-output checks. Artifact `15428635353` ZIP SHA-256 `d00aa31441b02302c83d2f74a5b1cd085ff95628c278efa6b82df4841e62d23e` was independently downloaded/hash-checked. Reviewed native frames show wrong-passphrase refusal, correct-passphrase authentication with exact original record/hash, all six routes and 680×520 scrolling. These are isolated generated profiles, not installed-ISO or broad antivirus/security certification.
