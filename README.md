# TreeGauge 1.0.0

**Enterprise Storage Analyzer for Windows** (Local NTFS/ReFS, Corporate SMB/UNC Shares & SharePoint Online).

- **Zero admin privileges required** (`asInvoker`) — standard user execution only.
- **Zero third-party runtime NuGet dependencies** — built solely on Microsoft .NET and native Win32/COM APIs.
- **100 % offline by default** — zero telemetry, zero phone-home, enterprise DLP zero-exfiltration enforcement.
- **Dual build**: `.NET 8` Single-File Self-Contained + ReadyToRun (`win-x64`) and native `.NET Framework 4.8` / auditable standalone PowerShell (`treegauge_1.0.0.ps1`).
- **15 interactive tabs (FR / EN, Light / Dark)**: 3D Chart & Treemap, Details, Extensions, File Age, Owners (Creator & Last Saved By), Top 100, History, 5-Scenario Cost Simulation, Guided 4-Step Safe Archiving & Restore Wizards (SHA-256 verified, `robocopy` + `\\?\` long-path support), Anomalies (5 dedicated sub-tabs including Access Denied report), Parallel SHA-256 Duplicates, `.tgsnap` Snapshot Comparison, Exports & Copilot-ready Word reports, Changelog, and Built-in Help.

## Repository Layout

- `Source/` — C# solution (`TreeGauge.sln`), core engines (`TreeGauge.Core`), WPF client (`TreeGauge.Wpf`), xUnit tests (`TreeGauge.Core.Tests`), and `.NET 8` single-file publish script (`publish_singlefile.ps1`).
- `treegauge_1.0.0.ps1` (+ `.sha256`) — Auditable standalone PowerShell source edition.
- `Net8/Policies/` — Enterprise Group Policy template (`TreeGauge_GPO_Template.reg`), `SHA256SUMS.txt`, and `VERSIONS_HISTORY.md`.
- `Docs/FR/` & `Docs/EN/` — Official bilingual documentation (Architecture ADD, SOC Security Validation Dossier, User Guide).
- `Assets/` — Application icon and splash visual assets.

> Compiled `.exe` binaries (`TreeGauge_1.0.0.exe` for `.NET 8` and `.NET Framework 4.8`) are excluded from Git history and distributed via **GitHub Releases** alongside their `.sha256` checksums.

## Build & Test (.NET 8)

```powershell
dotnet test .\Source\tests\TreeGauge.Core.Tests\TreeGauge.Core.Tests.csproj
.\Source\publish_singlefile.ps1 -Version "1.0.0"
```
