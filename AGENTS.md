# DummyWarMod — Инструкции и маршрутизация для AI Coding Agents (`AGENTS.md`)

> Компактная универсальная точка входа (Antigravity, Codex, Claude Code, Cursor, Copilot, OpenCode).  
> **Правило контекста**: НЕ читай всю документацию и исторические логи целиком — открывай профильный документ из таблицы ниже **только когда он нужен для текущей задачи**.

## 1. О проекте
- **Что это**: мод `DummyWarMod` (**v2.5.1**, BepInEx 5.4.23.6 + HarmonyX, C# `netstandard2.1`) + опциональный Rust-модуль `DummyWarNative` (`dummywar_native.dll`) + 228 автономных тестов `.NET 8` (`DummyWarMod.Tests`).
- **Репозиторий (рабочая папка)**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src` (ветка `feat/campaign`).
- **Папка игры**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\DummyWar Alpha 0.0.5 Hotfix1`.
- **Никогда** не работай в старых копиях из `.gemini\antigravity\scratch`.

## 2. Основные команды (из `src\`)
```powershell
# Безопасная проверка (по умолчанию): сборка БЕЗ установки DLL + 228 юнит-тестов + отчёт TestReports\latest_check.md
.\verify.ps1

# Только сборка мода (DeployToGame=false по умолчанию — папку игры НЕ трогает!)
.\verify.ps1 -Mode build
# или: dotnet build DummyWarMod\DummyWarMod.csproj -c Release

# Только автономные юнит-тесты (~13 с, ~65 МБ ОЗУ, без Unity)
.\verify.ps1 -Mode unit
# или: dotnet run --project DummyWarMod.Tests\DummyWarMod.Tests.csproj -c Release

# Явная безопасная установка DLL в игру (отказывается при запущенной игре, делает .bak, сверяет SHA-256)
.\verify.ps1 -Mode deploy

# Живые тесты AI_TEST_LAB (под замком game.lock, НИКОГДА не убивает запущенную игру по умолчанию)
.\verify.ps1 -Mode smoke -Deploy
```

## 3. Куда смотреть по задаче (загружать только по требованию!)

| Задача | Читай этот файл |
| :--- | :--- |
| Понять структуру папок, подсистемы (`Simulation` / `Tactics` / `UI` / `Weapons` / `Rust`) и тесты | [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) |
| Правки Unity-рантайма, Harmony, рефлексии, рендера, 3D-студии, stripped Unity API | [`docs/ENGINE_CONSTRAINTS.md`](docs/ENGINE_CONSTRAINTS.md) |
| Сборка, явный деплой, `run_tests.ps1`, сценарии `AI_TEST_LAB`, добавление юнит-тестов | [`docs/TESTING_AND_BUILD.md`](docs/TESTING_AND_BUILD.md) |
| Горячие клавиши, карты, 10 миссий, 39 стволов, 10 слотов Gunsmith, WAV/3D-ассеты | [`docs/CONTROLS_AND_FEATURES.md`](docs/CONTROLS_AND_FEATURES.md) |
| Мультиагентное распределение файлов (если активен рой / параллельные ветки) | [`AREAS.md`](AREAS.md) |
| История прошлых версий и архитектурных решений (НЕ загружать без нужды!) | [`docs/CHANGELOG.md`](docs/CHANGELOG.md) |

## 4. Жёсткие ограничения и конвенции
1. **Безопасность сборки и игры**:
   - Обычный `dotnet build` НЕ копирует DLL в игру (`DeployToGame=false`); установка — только через `.\verify.ps1 -Mode deploy` или `-p:DeployToGame=true`.
   - На машине **8 ГБ ОЗУ**: строго **одна** копия `DummyWar.exe` одновременно, координация через `src\game.lock`. Не убивай чужой запущенный `DummyWar.exe` без явного разрешения пользователя.
2. **Сохранность файлов**:
   - Не изменяй ванильные файлы игры и `BepInEx\unstripped_corlib\*`.
   - Не мутируй общие `WeaponCatalog` / `RifleKit` / `Material` ассеты — клонируй на экземпляр.
   - Не удаляй резервные копии (`VoiceBackup_Old\`), пользовательские файлы, Git-ветки и историю решений.
3. **Качество кода и Unity Stripped DLLs**:
   - **Кодировка**: все `.cs`, `.md`, `.json`, `.ps1`, `.csproj` строго **UTF-8 без BOM** (в PowerShell 5.1 не используй `Set-Content -Encoding UTF8`).
   - **Чистая логика -> `DummyWarMod/Simulation/`** (0 ссылок на `UnityEngine`) + юнит-тест (`Tests.*.cs` + `Run(...)` в `Program.cs`).
   - **Ноль пустых `catch {}`**: логируй через `ModDiagnostics.LogCaught("Tag", ex)` (проверяется юнит-тестом).
   - **Рефлексия**: только через кеш `Tactics/TacticalReflectionCache.cs` + проверку в `ModDiagnostics.ValidateStartupReflection()`.
   - **Stripped API**: перед использованием нетривиальных Unity API сверяйся с [`docs/ENGINE_CONSTRAINTS.md`](docs/ENGINE_CONSTRAINTS.md).
   - **Обновление документации**: при добавлении систем/фич/хоткеев обновляй соответствующий компактный файл в `src/docs/` и добавляй короткую запись в `src/docs/CHANGELOG.md` (не раздувай `AGENTS.md` и `CONTEXT.md`).
