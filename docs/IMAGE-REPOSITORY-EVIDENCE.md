# Image transaction repository evidence

Build 49820393429 recorded `qt6-imageformats 6.12.1-2` in its actual ISO
inventory, while its retained builder-host Extra database describes `6.12.1-1`.
The ISO enables Multilib as well, which the original three host database copies
do not cover. Host snapshots cannot establish the target transaction's inputs.
The current source collector refuses unmatched versions and keeps complete audit
approval false; those snapshots must not be relabelled as target evidence.

The new build helper instruments a private copy of the signed installed
`mkarchiso` entry point. An exact cleanup-contract check adds one capture call
before archiso deletes target sync metadata. The installed entry point and the
unchanged upstream baseline path are preserved. Capture failure stops cleanup
and the build; missing final evidence also fails the build.
The exact installed archiso package identity and actual script bytes used for
instrumentation are retained, including if builder dependencies updated earlier.

The capture records the actual target CachyOS, Core, Extra, Multilib and local
repository databases in their configured order, including available signature
files. It binds their hashes/lengths to the exact source commit and the generated
ISO package-list hash. Linked, missing, changing or oversized inputs and reused
output directories are refused. No target cache is retained in the OS image.

Source collection verifies that manifest against its requested source/inventory,
then verifies every database before parsing. A partial or altered target dataset
cannot fall back to host metadata. Historical inputs without a target dataset
remain explicitly labelled `legacy-builder-host-snapshot`, with exact-version
matching and existing incomplete-audit limits.

Validation covers real fixture capture before cleanup, stop-before-delete on
capture failure, missing/linked inputs, source/inventory mismatches, altered
database bytes and legacy distinction. A fresh full builder run is still needed
to validate this hook against the installed archiso version. Retained metadata
does not freeze repositories or complete source/license/vulnerability review.
