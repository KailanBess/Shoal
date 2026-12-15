# Managed build toolchain

Image attempt [49569879801](https://github.com/KailanBess/Shoal/actions/runs/49569879801)
at source `8dd81a454cfecb750f0af4e5cfb5280e3b38f579` stopped at the actual
FishBowl tests: their `net10.0` test host required Microsoft.NETCore.App 10,
but the disposable builder's unversioned SDK transaction supplied only runtime
11.0.1. No ISO was produced. The installer compilation and its native filesystem
regression had already passed in that attempt.

The builder now requests Arch's versioned `dotnet-sdk-10.0` package in its full,
signature-checked system upgrade. All five managed package recipes declare the
same build dependency. `global.json` selects stable SDK 10 with feature/patch
updates permitted within that major version. The preflight checks both the
selected SDK and an installed .NET 10 test runtime before compiling the installer
or apps, and retains `build/reports/managed-toolchain.json`. Source CI also runs
the real preflight after installing .NET 10. Regression checks reject SDK 11,
missing runtime 10, and prerelease SDKs; runtime 11 may coexist with runtime 10.

The application payloads publish self-contained .NET 10 binaries. They do not
need an additional system .NET runtime package. Their native cryptography shim
does need a compatible OpenSSL library: the retained FishNet payload from image
`791d6de3ff290e8205acf94e435c73b03b2b1d8eb36e0ab274be7851c88f20a3`
contains `libSystem.Security.Cryptography.Native.OpenSsl.so` with a `libssl.so.3`
lookup and no OpenSSL 4 lookup. Managed payload recipes therefore explicitly
depend on `openssl-3`, instead of relying on an incidental compatibility package
in a rolling distribution. Package releases increase for all eight managed
application/runtime packages.

This fixes build selection and dependency declarations. A completed replacement
image still needs independent package, installer, recovery, online upgrade,
resource and inventory qualification. The earlier image's ext4 installation
failure remains disqualifying. Public release and hardware/encryption/signing
qualification remain open.
