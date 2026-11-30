# AnderUninstaller

> 🌐 **Idioma / Language:** Español | [English](README.en.md)

**AnderUninstaller** es un desinstalador avanzado y suite de limpieza de código abierto para **Windows 10 y Windows 11**, diseñado desde cero en **C# / .NET 8 (WPF + MVVM)** con prioridad absoluta en la **seguridad del sistema**, la **transparencia** y la **reversibilidad**.

![Vista previa de la interfaz de AnderUninstaller](docs/preview-dark.svg)

---

## Características principales

### 1. Desinstalador avanzado (flujo seguro en 4 pasos)
- **Inventario completo**: lee programas instalados en `HKLM` y `HKCU` (vistas de **64 y 32 bits**) y aplicaciones de **Microsoft Store (UWP/MSIX)** vía PowerShell/Appx.
- **Búsqueda, filtros y ordenación**: por nombre, editor, tamaño, fecha de instalación y origen, con vista de lista y detalle.
- **Flujo guiado en 4 pasos**:
  1. Crea un **Punto de Restauración de Windows** (WMI) y una **copia de seguridad `.reg`** de las claves afectadas.
  2. Ejecuta el desinstalador nativo (EXE / MSI `/X` / Store Appx) y espera a que finalice.
  3. **Escaneo de restos en 3 niveles** (`Seguro`, `Moderado`, `Avanzado`): carpetas y archivos remanentes, claves y valores de Registro, accesos directos rotos, servicios de Windows y tareas programadas huérfanas.
  4. **Revisión interactiva** con casillas, nivel de confianza (`High`, `Medium`, `Low`) y vista previa del contenido antes de eliminar únicamente lo marcado por el usuario.
- **Desinstalación forzada**: escanea y limpia programas rotos o eliminados parcialmente mediante nombre o carpeta de instalación.

### 2. Modo Cazador
- Ventana flotante con mira arrastrable sobre cualquier ventana del sistema o acceso directo del escritorio.
- Identifica proceso, ejecutable, carpeta de instalación, programa registrado y entradas de inicio asociadas para **desinstalar**, **detener proceso**, **quitar del inicio** o **abrir carpeta**.

### 3. 8 Herramientas de limpieza integradas
1. **Gestor de inicio automático** (claves `Run` HKCU/HKLM 64/32, carpetas `Startup`, tareas programadas y servicios).
2. **Limpiador de archivos basura** (temporales de usuario, volcados `.dmp`, `.tmp`, `.bak`, `.old`).
3. **Limpiador de navegadores** (Chrome, Edge y Firefox: caché, cookies e historial) — **requiere confirmación explícita obligatoria**.
4. **Limpiador de Microsoft Office** (MRU recientes y archivos temporales/no guardados).
5. **Limpiador de Windows** (`Windows\Temp`, logs CBS, caché de Windows Update y Papelera de reciclaje).
6. **Eliminador de rastros de uso** (documentos recientes, Jump Lists y claves MRU del Explorador).
7. **Eliminador irrecuperable de archivos** (sobrescritura segura en **1, 3 o 7 pasadas** con CSPRNG + ofuscación de nombre).
8. **Herramientas rápidas de Windows** (`services.msc`, `taskschd.msc`, `msconfig`, `taskmgr`, `resmon`, `eventvwr`, `regedit`, `devmgmt`, `diskmgmt`, `cleanmgr`, `msinfo32`, `compmgmt`).

---

## Seguridad por diseño

- **Lista blanca inmutable (`SafetyWhitelistGuard`)**: bloquea de forma estricta cualquier intento de borrar o alterar `C:\Windows`, `System32`, `SysWOW64`, `WinSxS`, carpetas protegidas de Microsoft, raíces de unidad, claves críticas del Registro (`SAM`, `SECURITY`, `Control`, `Windows NT`, `Windows Defender`), servicios esenciales del sistema (`WinDefend`, `RpcSs`, `wuauserv`, etc.) y tareas integradas de `\Microsoft\Windows\`.
- **Modo Simulación (`Dry-Run`)**: permite previsualizar qué elementos se eliminarían sin tocar un solo archivo ni clave de Registro.
- **Centro de Restauración**: copia de seguridad automática de archivos y exportación `.reg` (Registry Editor 5.00) antes de eliminar restos o entradas de inicio, con pantalla dedicada para restaurar.
- **Elevación UAC bajo demanda**: arranca como usuario estándar (`asInvoker`) y solo solicita elevación cuando la operación requiere privilegios administrativos.
- **Cancelación y trazabilidad**: todas las operaciones largas usan `async/await` + `CancellationToken` y registran actividad en `%LOCALAPPDATA%\AnderUninstaller\Logs\` con **Serilog**.

---

## Arquitectura

Consulta el detalle técnico en [docs/architecture.md](docs/architecture.md).

```mermaid
flowchart TD
    App["AnderUninstaller.App (WPF / MVVM / DI)"]
    Infra["AnderUninstaller.Infrastructure (Win32 / Registry / WMI / Serilog)"]
    Core["AnderUninstaller.Core (Dominio puro, >=70% cobertura)"]
    Tests["AnderUninstaller.Tests (xUnit + NSubstitute)"]

    App --> Core
    App --> Infra
    Infra --> Core
    Tests --> Core
```

---

## Compilación y pruebas

### Requisitos
- **Windows 10 / 11 (x64)** para compilar y ejecutar la aplicación WPF completa.
- **.NET 8.0 SDK** (`8.0.100` o superior).

### Comandos

```powershell
# Restaurar y compilar toda la solución (0 warnings permitidos)
dotnet restore AnderUninstaller.sln
dotnet build AnderUninstaller.sln --configuration Release

# Ejecutar pruebas unitarias e integración con cobertura
dotnet test AnderUninstaller.sln --configuration Release --collect:"XPlat Code Coverage"

# Ejecutar la aplicación WPF
dotnet run --project src/AnderUninstaller.App/AnderUninstaller.App.csproj

# Publicar ejecutable autocontenido (single-file win-x64)
dotnet publish src/AnderUninstaller.App/AnderUninstaller.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

### Atajos de teclado
- `F5`: actualizar lista de programas instalados.
- `Ctrl + H`: abrir el Modo Cazador.
- `Ctrl + T`: alternar tema oscuro / claro.
- `Esc`: cancelar la operación en curso.

---

## Contribuir y Licencia

- Guía de contribución: [CONTRIBUTING.md](CONTRIBUTING.md).
- Licencia: [MIT](LICENSE).

## Aviso legal

**AnderUninstaller** es un proyecto completamente independiente y de código abierto. **No está afiliado, respaldado ni relacionado** con ningún producto comercial de desinstalación. El software se proporciona «tal cual» (*AS IS*), sin garantías de ningún tipo conforme a la licencia MIT. Aunque incluye lista blanca de protección, modo simulación (`Dry-Run`), puntos de restauración y copias de seguridad restaurables, el usuario es el responsable final de revisar los elementos seleccionados antes de confirmar cualquier eliminación.
