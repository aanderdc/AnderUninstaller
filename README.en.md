# AnderUninstaller

> 🌐 **Language / Idioma:** [Español](README.md) | English

**AnderUninstaller** is a clean-room, open-source advanced uninstaller and system maintenance suite for **Windows 10 and Windows 11**, built from scratch in **C# / .NET 8 (WPF + MVVM)** with a strict focus on **system safety**, **transparency**, and **reversibility**.

![AnderUninstaller Dark Mode UI Preview](docs/preview-dark.svg)

---

## Key Features

### 1. Advanced Uninstaller (Safe 4-Step Workflow)
- **Full software inventory**: reads installed desktop programs from 64-bit & 32-bit `HKLM` / `HKCU` Uninstall keys plus **Microsoft Store (UWP/MSIX)** packages via PowerShell/Appx.
- **Search, filtering & sorting**: filter by Desktop/Store source, sort by name, size, install date, or publisher with a side-by-side detail inspector.
- **Guided 4-step workflow**:
  1. Creates a **Windows System Restore Point** (WMI) and exports affected registry keys to a restorable **`.reg` backup**.
  2. Executes the native uninstaller (EXE / MSI `/X` / Store Appx) and waits for completion.
  3. **3-level leftover scan** (`Safe`, `Moderate`, `Advanced`): residual files/folders, registry keys/values, broken shortcuts, orphaned Windows services, and orphaned scheduled tasks.
  4. **Interactive review** with checkboxes, confidence level badges (`High`, `Medium`, `Low`), and content preview. Removes only items explicitly checked by the user.
- **Forced Uninstall**: scans and removes remnants of broken or partially removed software by name or install directory.

### 2. Hunter Mode
- Topmost floating crosshair overlay draggable onto any window or desktop shortcut.
- Resolves the owning process, executable, install folder, registered program, and autorun entries to **uninstall**, **terminate process**, **disable autorun**, or **open folder**.

### 3. 8 Built-In Cleaning Tools
1. **Autorun Manager** (`HKCU`/`HKLM` 64/32 `Run` keys, `Startup` folders, scheduled tasks, and auto-start services).
2. **Junk Files Cleaner** (user temp, `.dmp` crash dumps, `.tmp`, `.bak`, `.old`).
3. **Browser Cleaner** (Chrome, Edge, Firefox: cache, cookies, history) — **enforces mandatory explicit user confirmation**.
4. **Microsoft Office Cleaner** (recent file MRUs and temporary/unsaved files).
5. **Windows Cleaner** (`Windows\Temp`, CBS logs, Windows Update download cache, Recycle Bin).
6. **Usage Trace Cleaner** (Recent documents, Jump Lists, Explorer MRU keys).
7. **Irrecoverable File Shredder** (**1, 3, or 7 overwrite passes** with CSPRNG + filename obfuscation).
8. **Windows Quick Tools** (`services.msc`, `taskschd.msc`, `msconfig`, `taskmgr`, `resmon`, `eventvwr`, `regedit`, `devmgmt`, `diskmgmt`, `cleanmgr`, `msinfo32`, `compmgmt`).

---

## Safety by Design

- **Immutable Whitelist (`SafetyWhitelistGuard`)**: blocks deletion or modification of `C:\Windows`, `System32`, `SysWOW64`, `WinSxS`, Microsoft system directories, drive roots, critical registry branches (`SAM`, `SECURITY`, `Control`, `Windows NT`, `Windows Defender`), essential services (`WinDefend`, `RpcSs`, `wuauserv`, etc.), and built-in `\Microsoft\Windows\` tasks.
- **Dry-Run Simulation Mode**: previews all planned actions without modifying files, registry keys, services, or tasks.
- **Restore Center**: creates timestamped snapshots with `.reg` exports and file backups before cleanup, with a dedicated UI to inspect and restore.
- **On-Demand UAC Elevation**: starts as standard user (`asInvoker`) and requests elevation only when required.
- **Cancellation & Logging**: all long-running operations support `async/await` + `CancellationToken` and log locally via **Serilog** to `%LOCALAPPDATA%\AnderUninstaller\Logs\`.

---

## Architecture

See [docs/architecture.md](docs/architecture.md) for detailed design notes.

```mermaid
flowchart TD
    App["AnderUninstaller.App (WPF / MVVM / DI)"]
    Infra["AnderUninstaller.Infrastructure (Win32 / Registry / WMI / Serilog)"]
    Core["AnderUninstaller.Core (Pure Domain, >=70% coverage)"]
    Tests["AnderUninstaller.Tests (xUnit + NSubstitute)"]

    App --> Core
    App --> Infra
    Infra --> Core
    Tests --> Core
```

---

## Building & Testing

### Prerequisites
- **Windows 10 / 11 (x64)** to build and run the full WPF desktop app.
- **.NET 8.0 SDK** (`8.0.100` or later).

### Commands

```powershell
# Restore and build entire solution (TreatWarningsAsErrors enabled)
dotnet restore AnderUninstaller.sln
dotnet build AnderUninstaller.sln --configuration Release

# Run unit & integration tests with code coverage
dotnet test AnderUninstaller.sln --configuration Release --collect:"XPlat Code Coverage"

# Run the WPF desktop application
dotnet run --project src/AnderUninstaller.App/AnderUninstaller.App.csproj

# Publish self-contained single-file win-x64 executable
dotnet publish src/AnderUninstaller.App/AnderUninstaller.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

### Keyboard Shortcuts
- `F5`: refresh installed programs list.
- `Ctrl + H`: launch Hunter Mode overlay.
- `Ctrl + T`: toggle Dark / Light theme.
- `Esc`: cancel active operation.

---

## Contributing & License

- Contribution guidelines: [CONTRIBUTING.md](CONTRIBUTING.md).
- License: [MIT](LICENSE).

## Legal Disclaimer

**AnderUninstaller** is a completely independent open-source project. It is **not affiliated with, endorsed by, or derived from** any commercial uninstaller product. The software is provided "AS IS" without warranty of any kind under the MIT License. Despite built-in whitelist guards, Dry-Run mode, System Restore integration, and restorable backups, users remain responsible for reviewing selected items prior to confirming any destructive operation.
