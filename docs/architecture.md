# Arquitectura de AnderUninstaller

AnderUninstaller sigue **Clean Architecture + MVVM** en **.NET 8** para aislar completamente la lógica crítica de escaneo, lista blanca y copias de seguridad de los detalles de Windows y de la interfaz WPF.

## Capas de la solución

```mermaid
flowchart LR
    App["AnderUninstaller.App<br/>WPF + MVVM + DI + i18n"]
    Infra["AnderUninstaller.Infrastructure<br/>Win32 / Registry / WMI / PowerShell / Serilog"]
    Core["AnderUninstaller.Core<br/>Dominio puro (net8.0)"]
    Tests["AnderUninstaller.Tests<br/>xUnit + NSubstitute + Coverlet"]

    App --> Core
    App --> Infra
    Infra --> Core
    Tests --> Core
```

### 1. `AnderUninstaller.Core` (`net8.0`)
- Sin dependencias de WPF ni de APIs nativas de Windows.
- Contiene los modelos de dominio, abstracciones (`IRegistryProvider`, `IFileSystemProvider`, `IProcessProvider`, `ISystemRestoreProvider`, `IServiceControllerProvider`, `IScheduledTaskProvider`, `IStoreAppProvider`, `IUacElevationService`) y todos los motores principales:
  - `SafetyWhitelistGuard`: barrera inmutable contra borrado de rutas/claves/servicios/tareas críticas de Windows.
  - `UninstallRegistryParser`: lectura de HKLM/HKCU (64 y 32 bits) y normalización de `UninstallString` / `MsiExec`.
  - `LeftoverScanner`: motor heurístico en 3 niveles (`Safe`, `Moderate`, `Advanced`) con puntuación de confianza (`High`, `Medium`, `Low`).
  - `RegFileSerializer` y `BackupManager`: exportación `.reg` (Registry Editor 5.00), cuarentena de archivos y restauración atómica.
  - `UninstallOrchestrator`: flujo en 4 pasos, desinstalación forzada y modo `Dry-Run`.
  - `HunterResolver`: correlación de proceso/ventana/acceso directo con programas instalados y entradas de inicio.
  - `SecureFileShredder` y los 8 módulos de limpieza (`Cleaners/`).

### 2. `AnderUninstaller.Infrastructure` (`net8.0-windows`)
- Implementaciones concretas sobre Windows 10/11:
  - Registro dual (`RegistryView.Registry64` y `RegistryView.Registry32`).
  - Sistema de archivos con protección contra bucles en reparse points, parser binario gestionado de `.lnk` (MS-SHLLINK) y vaciado seguro de Papelera (`SHEmptyRecycleBinW`).
  - Modo Cazador con Win32 P/Invoke (`WindowFromPoint`, `GetAncestor`, `GetWindowThreadProcessId`, `QueryFullProcessImageNameW`).
  - Punto de restauración mediante WMI (`root\default:SystemRestore`).
  - Gestión de servicios (`ServiceController` + `sc.exe`), tareas programadas (`Get-ScheduledTask` / `schtasks.exe`) y apps UWP/MSIX (`Get-AppxPackage` / `Remove-AppxPackage` con validación estricta de identificadores).
  - Logging rotativo diario con **Serilog** en `%LOCALAPPDATA%\AnderUninstaller\Logs\`.

### 3. `AnderUninstaller.App` (`net8.0-windows`, WPF)
- MVVM con `CommunityToolkit.Mvvm` e inyección de dependencias con `Microsoft.Extensions.DependencyInjection`.
- Temas claro y oscuro intercambiables en tiempo real, internacionalización ES/EN (`.resx`), atajos de teclado y elevación UAC bajo demanda (`asInvoker` por defecto).

### 4. `AnderUninstaller.Tests` (`net8.0`)
- Pruebas unitarias con `InMemoryRegistryProvider` e `InMemoryFileSystemProvider` + pruebas de integración en disco temporal aislado, manteniendo una cobertura mínima >= 70% en `Core`.
