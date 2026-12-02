Source retention across rebuilt images
=====================================

An updated image requires a new reviewed plan, fresh image evidence, and a new
collection run. The previous manifest is never relabeled. No new image identity
or inventory is presumed by this implementation.

The optional plan `rebindFrom` object names the exact prior collectionRun,
buildRun, buildSource, inventorySha256 and manifestSha256. It cannot be combined
with the same-image `reuseCollectionRun` supplement option. The read-only
workflow validates both image runs and downloads both retained image evidence
artifacts plus the immutable prior source artifact.

The helper checks all original bundle bytes and the hashed prior mapping. Both
package inventories are reconstructed independently from actual ISO inventory
files and retained authoritative repository descriptors. It checks the retained
image's repository precedence, and uses the first matching name/version record
in CachyOS/core/extra order. Lower priority repositories can contain a different
build with the same version. Every reused group must have identical package
names, bases, versions, repository descriptors including binary SHA256, and
identical historical recipe/source declarations. Changes fail closed for review;
this path does not fetch new recipes or sources.

Original bundles remain byte-identical, with their historical evidence intact.
A separate small bundle retains the new image inventory, repository databases,
repository configuration and comparison receipt. The new mapping and manifest
bind the new image and collection run, retaining explicit prior provenance and
comparison hashes. Unresolved entries are preserved and full corresponding
source audit remains false. This is bounded source reuse, not a claim that every
package in the image or nested dependency has complete retained source.
