# Contribuir a AnderUninstaller / Contributing to AnderUninstaller

¡Gracias por tu interés en contribuir a **AnderUninstaller**!

## Reglas fundamentales

1. **Código 100% original**: no copies código, recursos, iconos ni textos de ningún otro software propietario o de terceros.
2. **Seguridad primero**: toda operación destructiva debe pasar obligatoriamente por `ISafetyWhitelistGuard`, admitir modo `Dry-Run`, generar copia de seguridad restaurable cuando aplique y pedir confirmación explícita del usuario.
3. **Cero warnings**: el repositorio compila con `TreatWarningsAsErrors=true`, `Nullable=enable` y analizadores `.NET` activados.
4. **Cobertura mínima**: cualquier cambio en `AnderUninstaller.Core` debe mantener la cobertura de líneas **>= 70%** (objetivo >= 80%).

## Flujo de trabajo

1. Haz un fork y crea una rama desde `main`: `git checkout -b feat/mi-mejora`.
2. Usa **Conventional Commits**:
   - `feat(core): ...`, `feat(app): ...`, `feat(infra): ...`
   - `fix(...): ...`
   - `test(...): ...`
   - `docs: ...`
   - `ci: ...`
3. Verifica antes de abrir el PR:
   ```bash
   dotnet build AnderUninstaller.sln --configuration Release
   dotnet test AnderUninstaller.sln --configuration Release --collect:"XPlat Code Coverage"
   ```
4. Abre un Pull Request describiendo el cambio, los tests añadidos y el impacto en seguridad.
