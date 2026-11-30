# FishNet Linux build and library replacement

Build the exact retained Shoal source using .NET SDK 10:

```
dotnet run --project tests/FishNet.Linux.Checks -c Release
dotnet publish src/FishNet.Linux -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=false -o publish
```

Use the listed native system dependencies from PKGBUILD. Run `publish/FishNet.Linux` as an ordinary desktop user. XDG_DATA_HOME/FISHNET_DATA_ROOT selects records independently of program files. Do not modify an active user profile to test a replacement; use an isolated empty profile.

TagLibSharp 2.3.0 is an unmodified NuGet dependency under LGPL-2.1-only. Its assembly remains a separate replaceable `TagLibSharp.dll`/`TaglibSharp.dll` in the published directory; no library bytes are statically embedded in the app. The LGPL text and a matching upstream release source archive are retained here and under `third-party-source/`. Upstream tag `TaglibSharp-2.3.0.0` identifies commit `b5ae84f2e84087bf160bb0471420200dd2b5d809`; archive SHA-256 `2e54eb7382991caeafd2ac414ca5ab6ca2a4d2b5fe9bba4d8abff3fc1b308195`. The NuGet package does not embed a source commit, so matching upstream release/version is recorded separately from the restored package SHA-512; no byte-reproducible provenance is asserted.

Build a compatible replacement from that source using its own project instructions, place its assembly beside a rebuilt FishNet in a private writable output directory, and run the generated-media checks. No additional signature/publisher pin prevents replacement. Keep all required notices and source materials when redistributing. System package management owns installed program updates; local test builds must not overwrite package-owned programs.
