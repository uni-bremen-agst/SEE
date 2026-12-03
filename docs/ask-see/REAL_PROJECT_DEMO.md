# Ask SEE on a real project: three candidates

Each candidate is a small, real open-source C# project with a documented bug that shows
only for some inputs. Each one is checked out at the commit **before** the fix, so the
bug is still there. I installed nothing and cloned nothing; I only read the projects'
public GitHub pages.

All three are libraries. To run one you add a tiny console program that calls the buggy
method. The agent can then use `probe_run` or `debug_start` on that program.

| # | Project | Bug (input → wrong result) | Size | Fit for SEE |
|---|---------|----------------------------|------|-------------|
| 1 | [TheAlgorithms/C-Sharp](https://github.com/TheAlgorithms/C-Sharp) (GPL-3.0) | `VigenereEncoder.Encode(text, "")`: an empty key makes `AppendKey` loop forever. Fixed in PR 127. | Many small files; one folder is enough | **Best**: tiny code path, shows a hang and the probe limits |
| 2 | [omar/ByteSize](https://github.com/omar/ByteSize) (MIT) | `ByteSize.FromBits(long.MaxValue).Bits` is `-9223372036854775808`. A rounding error in `double` overflows the `long` cast. Issue 37, fixed in 6425b779a3. | One main file | Good: a value bug you can watch in variables |
| 3 | [Humanizr/Humanizer](https://github.com/Humanizr/Humanizer) | `"S".Singularize()` throws `IndexOutOfRangeException` in `Vocabulary.MatchUpperCase` because the replacement is empty. Issue 1154, fixed in PR 1178. | Large (about 16 MB repository) | Realistic, but the city is big and the build needs more |

Pre-fix commits:

- 1: `37de9575e567f3fcfc25fd50ac2b280c98fb248e` (parent of the fix `7fb8ae8357`)
- 2: `ca4ef02dc5f2ade28af00b904e891c24d5dca280` (parent of the fix `6425b779a3`)
- 3: `4fe70a5822d15b628b302a2a3741d0aeb113f482` (main-line parent of the merge `637413950a`)

## What you need to install (once)

1. **Git** (you already have it).
2. **.NET 8 SDK**. This PC has only the .NET runtime, so `dotnet build` does not work yet:
   `winget install Microsoft.DotNet.SDK.8`. Check it with `dotnet --list-sdks`.
3. **OmniSharp** (only if SEE should build the city itself from the code through its
   language server). Get the `omnisharp-win-x64-net6.0.zip` release from
   https://github.com/OmniSharp/omnisharp-roslyn/releases, unpack it, and put the folder on
   `PATH` so that `omnisharp` starts. SEE's LSP import calls `omnisharp`
   (see `Assets/SEE/Tools/LSP/LSPServer.cs`).
4. netcoredbg is already in `C:\SEE\Adapters\netcoredbg`. If it is missing, SEE now offers
   to install it (feature 3).

Docker is optional. It is only needed for `probe_run` with `runner: "docker"` and the image
`mcr.microsoft.com/dotnet/sdk:8.0`, which you must pull yourself with
`docker pull mcr.microsoft.com/dotnet/sdk:8.0`, because probe_run never pulls.

## Steps for candidate 1 (recommended)

```powershell
git clone https://github.com/TheAlgorithms/C-Sharp C:\SEE\real-demo\vigenere
git -C C:\SEE\real-demo\vigenere checkout 37de9575e567f3fcfc25fd50ac2b280c98fb248e
cd C:\SEE\real-demo\vigenere
dotnet new console -o Demo -f net8.0
dotnet add Demo reference Algorithms\Algorithms.csproj
```

Replace `Demo\Program.cs` with:

```csharp
using System;
using Algorithms.Encoders;

var encoder = new VigenereEncoder();
foreach (var key in new[] { "LEMON", "A", "" })
{
    Console.WriteLine($"key '{key}' -> {encoder.Encode("ATTACKATDAWN", key)}");
}
```

Then:

```powershell
dotnet build Demo -c Debug
dotnet Demo\bin\Debug\net8.0\Demo.dll
```

The program prints two lines and then hangs on the empty key (Ctrl+C to stop).

With the .NET 8 SDK (8.0.428), the 2019 projects build with 0 warnings, StyleCop included.

**Load it in SEE:** I used a GXL file rather than the LSP import, because the LSP import
needs OmniSharp and has not been tried with SEE here. A small Roslyn tool (kept in
`C:\SEE\real-demo\gxlgen`) generates `C:\SEE\real-demo\Vigenere.gxl` for `Demo` and
`Algorithms\Encoders`: namespaces, classes, methods with line ranges and metrics, and call
edges. Regenerate it after code changes:

```powershell
dotnet run --project C:\SEE\real-demo\gxlgen -- C:\SEE\real-demo\vigenere C:\SEE\real-demo\Vigenere.gxl Vigenere Demo Algorithms/Encoders
```

`C:\SEE\real-demo\Vigenere.cfg` is `C:\SEE\debug-demo\DebugDemo.cfg` with its three paths
changed: the config itself, the project folder `C:/SEE/real-demo/vigenere`, and the GXL.
Load it like DebugDemo.cfg. The steps and the demo question are in [TEST_PLAN.md](TEST_PLAN.md),
part D.

## Candidates 2 and 3, short version

**ByteSize**

1. Clone it and check out `ca4ef02dc5f2ade28af00b904e891c24d5dca280`.
2. Delete `global.json` in the clone. It pins SDK 2.1.500, which you will not have.
3. Create a net8.0 console next to `src\ByteSizeLib` with a project reference to it.
   If the reference build tries `net45`, build with `-p:TargetFrameworks=netstandard2.0`.
4. `Program.cs`: `Console.WriteLine(ByteSize.FromBits(long.MaxValue).Bits);` and a few smaller
   values, for example `1L << 52`, `1L << 60`, `long.MaxValue - 1`.
5. Probe `Bits = (long)Math.Ceiling(ByteSize * BitsInByte);` in the `ByteSize(double)`
   constructor with the expressions `ByteSize` and `ByteSize * BitsInByte`.

**Humanizer**

1. Clone it (large) and check out `4fe70a5822d15b628b302a2a3741d0aeb113f482`.
2. The library targets netstandard1.0, netstandard2.0 and net6.0 with `LangVersion preview`.
   Build only `net6.0` (`-p:TargetFrameworks=net6.0`). This may need the .NET 6 targeting
   pack, which the .NET 8 SDK downloads on restore.
3. `Program.cs`: `Console.WriteLine("Ss".Singularize()); Console.WriteLine("S".Singularize());`.
4. Load only `src\Humanizer\Inflections` as the source path to keep the city small.
