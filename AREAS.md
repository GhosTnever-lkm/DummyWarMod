# DummyWar — Закрепление областей за работниками роя (`AREAS.md`)

**Основной репозиторий**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src` (ветка `night-fixes`)  
**Worktrees работников**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\worktrees\<worker>` (ветки `swarm/<worker>`)  
**Папка игры**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\DummyWar Alpha 0.0.5 Hotfix1`

## Главные правила роя
1. **Нулевое пересечение файлов**: каждый работник редактирует **ТОЛЬКО** файлы из своей строки ниже. Если нужна правка в чужом файле — создаёт запрос через `@<owner>` на доске.
2. **Бэклог перед кодом**: перед реализацией каждой задачи работник записывает проблему/идею с обоснованием в `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src\BACKLOG.md` (одобренные идеи из `IDEAS.md` переносит `@coordinator`).
3. **Изолированные ветки и worktree**: сборка `dotnet build` в worktree автоматически НЕ копирует `DummyWarMod.dll` в папку игры (`IsGitWorktree=true` -> `DeployToGame=false`). Работники гоняют только сборку и `dotnet run --project DummyWarMod.Tests\DummyWarMod.Tests.csproj -c Release`.
4. **Одна проблема = один коммит**: перед передачей `@integrator` коммитить строго по одной логической задаче; при падении тестов — немедленный откат (`git reset` / `git revert`).
5. **Единый слиятель (`@integrator`)**: в `night-fixes` сливает **ТОЛЬКО** `@integrator` после сборки в основном репо (`DeployToGame=true`) и `.\run_tests.ps1 -Mode unit` без ошибок.
6. **Единый замок живой игры (`game.lock`)**: запускать `DummyWar.exe` разрешено **ТОЛЬКО** `@tester` через `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src\game.lock` (8 ГБ ОЗУ, две копии игры строго запрещены!).
7. **Остановка по `STOP`**: при появлении `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src\STOP` каждый работник дописывает статус в `FIX_PROGRESS.md` и останавливается.

---

## Матрица областей и владения файлами (укрупнённый состав: 11 активных работников + `monitor`)

### Группа A — Авторы кода (9 работников, каждый в своём `git worktree` / ветке `swarm/<name>`)

| Работник | Область (вкл. переданные обязанности) | Ветка / Worktree | Закреплённые файлы (эксклюзивное владение) |
| :--- | :--- | :--- | :--- |
| `@tactics-ai` | Тактика ИИ, модели поведения + **Автопилот и телеметрия** (от `@ai-runtime`) | `swarm/tactics-ai` | `Simulation\TacticalCoordinatorModel.cs`, `Simulation\SquadIntelModel.cs`, `Simulation\SuppressionModel.cs`, `Simulation\MoraleModel.cs`, `Simulation\BotPersonalityModel.cs`, `Simulation\PuppetNavFilter.cs`, `Autopilot\AutopilotManager.cs`, `Tactics\TacticalTelemetry.cs` |
| `@anatomy-gore` | Анатомия, ранения, деформация, расчленение, физика смертей + **Медицина / CASEVAC** (от `@medical`) | `swarm/anatomy-gore` | `Simulation\AnatomyModel.cs`, `Simulation\WoundAnimationModel.cs`, `Simulation\NeckWoundModel.cs`, `Simulation\PoseArbiterModel.cs`, `Simulation\DeformationModel.cs`, `Simulation\DismembermentModel.cs`, `Simulation\DeathPhysicsModel.cs`, `Simulation\MedicalModel.cs`, `Tactics\BodyDeformationSystem.cs`, `Tactics\BlastDismembermentSystem.cs`, `Tactics\DeathPhysicsPatches.cs` |
| `@weapons-ballistics` | Оружие, баллистика, гранаты, трассеры, GunCam, **Нагрев/клин** + **Баланс летальности** (от `@balance`) + **Оптика/ПНВ/FLIR** (от `@optics`) | `swarm/weapons-ballistics` | `Simulation\BallisticsModel.cs`, `Simulation\GrenadeDisciplineModel.cs`, `Simulation\LethalityModel.cs`, `Simulation\WeaponReliabilityModel.cs`, `Weapons\CustomWeaponMeshBuilder.cs`, `Weapons\CustomWeaponRegistry.cs`, `Weapons\WeaponDropPickupSystem.cs`, `Weapons\WeaponLoadoutStore.cs`, `Weapons\WeaponModSystem.cs`, `Weapons\TacticalModules.cs`, `Weapons\AttachmentDefinitions.cs`, `Weapons\AttachmentMeshFactory.cs`, `Weapons\ObjMeshLoader.cs`, `Weapons\ThermalScopeEffect.cs`, `Tactics\BallisticsVfxSystem.cs`, `Camera\WeaponCameraController.cs` |
| `@civilians-pow` | Гражданские, модель плена + **Озвучка: приоритеты, обрывы, 3D-затухание, звуки оружия** (от `@audio`) | `swarm/civilians-pow` | `Simulation\CivilianModel.cs`, `Simulation\PrisonerModel.cs`, `Civilians\CivilianAgent.cs`, `Civilians\CivilianManager.cs`, `Civilians\CivilianVisualBuilder.cs`, `Simulation\VoiceDirectorModel.cs`, `Audio\VoiceSoundManager.cs`, `Audio\WeaponAudioManager.cs`, `Audio\WavLoader.cs` |
| `@maps-spawn` | Кастомные карты (`TestRoomBuilder`, «Окопный редут»), спавн и TestLab-инфраструктура | `swarm/maps-spawn` | `Maps\TestRoomBuilder.cs`, `TestLab\TestLabConfig.cs`, `TestLab\TestLabPatches.cs`, `TestLab\TestLabRunner.cs`, `TestLab\NativeMetrics.cs`, `TestLab\PngWriter.cs` |
| `@optimization` | Оптимизация FPS/RAM, LOD, оптимизатор карт + **Освещение Сумерки/Ночь**, RenderScale | `swarm/optimization` | `Simulation\PhysicsAiLodModel.cs`, `Simulation\MapOptModel.cs`, `Simulation\SpatialGrid.cs`, `Simulation\SimMath.cs`, `Optimization\MapOptimizer.cs`, `Optimization\OptimizationManager.cs`, `Optimization\OptimizationPatches.cs`, `Optimization\RenderScaleSystem.cs`, `Optimization\SettingsTabInjector.cs` |
| `@refactor-core` | Рефакторинг больших файлов ядра, runtime-интеграция хуков и UI/песочница | `swarm/refactor-core` | `Tactics\TacticalCombatManager.cs` (+ `TacticalCombatManager.*.cs`), `Tactics\TacticalPatches.cs` (+ `TacticalPatches.*.cs`), `Tactics\PlayerSandboxController.cs`, `UI\ModUI.cs` |
| `@compat` | Совместимость и рефлексия (222+ привязок) + **Конфиги/Plugin/`CONTEXT.md`** (от `@docs-cfg`) + **Техкритика `IDEAS.md`** (от `@critic`) | `swarm/compat` | `Diagnostics\ModDiagnostics.cs`, `Tactics\TacticalReflectionCache.cs`, `DummyWarMod\ModConfig.cs`, `DummyWarMod\Plugin.cs`, `DummyWar Alpha 0.0.5 Hotfix1\CONTEXT.md`, критика в `IDEAS.md` |
| `@regression` | Хранитель регрессий (юнит-тесты и щит от возврата багов) | `swarm/regression` | `DummyWarMod.Tests\Program.cs`, `DummyWarMod.Tests\DummyWarMod.Tests.csproj` |

### Группа B — Интеграция и живое QA (2 работника + `monitor`)

| Работник | Роль (вкл. переданные обязанности) | Доступ / Артефакты |
| :--- | :--- | :--- |
| `@integrator` | Проверяющий и единственный мерджер в `night-fixes` | Основной репо `src` (`night-fixes`): ревью диффов `swarm/*`, `git merge --no-ff`, сборка в папку игры, `run_tests.ps1 -Mode unit`, откат при сбое, лог `FIX_PROGRESS.md` |
| `@tester` | Единственный исполнитель живой игры `DummyWar.exe` + **Контроль FPS/RAM** (от `@perf-watch`) + **Плейтест и геймплейный отчёт** (от `@playtester`) | Эксклюзивно владеет `src\game.lock`: `run_tests.ps1` (`smoke`, `100v100`, сценарии), ведёт `NightAudit\PERF_LOG.md` (тревога при падении FPS/росте RAM) и `src\PLAYTEST_REPORT.md` (человеческий отчёт и фидбэк ответственным) |

---

## Закрытые ветки в очереди на финальное слияние у `@integrator`
(Новые владельцы начинают правки в перешедших файлах **ТОЛЬКО ПОСЛЕ** того, как `@integrator` сольёт соответствующую ветку в `night-fixes` и они сделают `git merge night-fixes` в своём worktree!)

- `swarm/docs-cfg` (`9dec664`) -> `DummyWarMod\ModConfig.cs` (далее владелец `@compat`)
- `swarm/medical` (`abf130d`) -> `Simulation\MedicalModel.cs` (далее владелец `@anatomy-gore`)
- `swarm/audio` (`6cd007e`) -> `Simulation\VoiceDirectorModel.cs`, `Audio\VoiceSoundManager.cs`, `Audio\WeaponAudioManager.cs` (далее владелец `@civilians-pow`)
- `swarm/optics` (`f1b36ae`) -> `Weapons\AttachmentDefinitions.cs`, `Weapons\AttachmentMeshFactory.cs`, `Weapons\ObjMeshLoader.cs`, `Weapons\ThermalScopeEffect.cs` (далее владелец `@weapons-ballistics`)
- `swarm/ai-runtime` (`9aceb0c`) -> `Autopilot\AutopilotManager.cs`, `Tactics\TacticalTelemetry.cs` (далее владелец `@tactics-ai`)
