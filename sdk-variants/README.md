# C# SDK variants

| Category | Source | Candidate NuGet ID | Version |
|---|---|---|---|
| Modern V2.6 | src/SysBot.Base | SysBot.Platform.Sdk | 2.6.0-rc.2 |
| Legacy V2.5.2 RC3 | sdk-variants/legacy-v252/src/SysBot.Base | SysBot.Platform.Sdk.Legacy | 2.5.2-rc.3 |
| ACNH Legacy RC4 | sdk-variants/acnh-rc4/src/SysBot.Base, AcnhLegacy=true | SysBot.Platform.Sdk.AcnhLegacy | 2.5.2-rc.4 |
| RC4 Modern diagnostic | same RC4 source, default ABI | SysBot.Platform.Sdk.Rc4ModernDiagnostic | 2.5.2-rc.3 |

All use the same CLR assembly name SysBot.Base.dll. Choose exactly one flavor per consumer; do not mix dependencies. Modern remains the main solution. RC3 and RC4 have separate source, CLI, test projects, solutions and license; their historical versions.json does not describe the current firmware.

Source snapshots: RC3 ad5481683ad3cdc7ea2c203926916f766688f162; RC4 37caff25f225799eef5082bab04360db91fb5919. No historical firmware/protocol trees imported. Shared firmware is firmware/botbase.

Build:
```bash
dotnet build src/SysBot.Base/SysBot.Base.csproj -c Release
dotnet build sdk-variants/legacy-v252/src/SysBot.Base/SysBot.Base.csproj -c Release
dotnet build sdk-variants/acnh-rc4/src/SysBot.Base/SysBot.Base.csproj -c Release -p:AcnhLegacy=true
```

Variant CI produces separate DLL/dependencies, NuGet, test reports and hashes on Linux and Windows. Package IDs for the RC3 and RC4 diagnostic are overridden at pack time. No registry publication. Original ACNH consumer source/binary replacement and latest unified firmware cross-flavor integration remain separate qualification gates; hardware unverified. Original branches also contain independent non-C# work; retain until reviewed.
