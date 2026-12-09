# DummyWar — Закрепление областей за работниками роя (`AREAS.md`)

**Основной репозиторий**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src` (ветка `night-fixes`)  
**Worktrees работников**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\worktrees\<worker>` (ветки `swarm/<worker>`)  
**Папка игры**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\DummyWar Alpha 0.0.5 Hotfix1`

## Главные правила роя
1. **Нулевое пересечение файлов**: каждый работник редактирует **ТОЛЬКО** файлы из своей строки ниже. Если нужна правка в чужом файле — создаёт запрос через `@<owner>` на доске.
2. **Бэклог перед кодом**: перед реализацией каждой задачи работник записывает проблему/идею с обоснованием в `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src\BACKLOG.md` (кроме одобренных идей из `IDEAS.md`, которые переносит `@coordinator`).
3. **Изолированные ветки и worktree**: сборка `dotnet build` в worktree автоматически НЕ копирует `DummyWarMod.dll` в папку игры (`IsGitWorktree=true` -> `DeployToGame=false`). Работники гоняют только сборку и `dotnet run --project DummyWarMod.Tests\DummyWarMod.Tests.csproj -c Release`.
4. **Одна проблема = один коммит**: перед передачей `@integrator` коммитить строго по одной логической задаче; при падении тестов — немедленный откат (`git reset` / `git revert`).
5. **Единый слиятель (`@integrator`)**: в `night-fixes` сливает **ТОЛЬКО** `@integrator` после сборки в основном репо (`DeployToGame=true`) и `.\run_tests.ps1 -Mode unit` без ошибок.
6. **Единый замок живой игры (`game.lock`)**: запускать `DummyWar.exe` разрешено **ТОЛЬКО** `@tester` через `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src\game.lock` (8 ГБ ОЗУ, две копии игры строго запрещены!). `@perf-watch` и `@playtester` заказывают живые прогоны у `@tester`.
7. **Остановка по `STOP`**: при появлении `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src\STOP` каждый работник дописывает статус в `FIX_PROGRESS.md` и останавливается.

---

## Матрица областей и владения файлами (21 активный работник + `monitor`)

### Группа A — Авторы кода (15 работников, каждый в своём `git worktree` / ветке `swarm/<name>`)

| Работник | Область | Ветка / Worktree | Закреплённые файлы (эксклюзивное владение) |
| :--- | :--- | :--- | :--- |
| `@tactics-ai` | Тактика ИИ и модели поведения | `swarm/tactics-ai` | `Simulation\TacticalCoordinatorModel.cs`, `Simulation\SquadIntelModel.cs`, `Simulation\SuppressionModel.cs`, `Simulation\MoraleModel.cs`, `Simulation\BotPersonalityModel.cs`, `Simulation\PuppetNavFilter.cs` |
| `@ai-runtime` | Автопилот и телеметрия | `swarm/ai-runtime` | `Autopilot\AutopilotManager.cs`, `Tactics\TacticalTelemetry.cs` |
| `@anatomy-gore` | Анатомия, ранения, деформация, расчленение, физика смертей | `swarm/anatomy-gore` | `Simulation\AnatomyModel.cs`, `Simulation\WoundAnimationModel.cs`, `Simulation\NeckWoundModel.cs`, `Simulation\PoseArbiterModel.cs`, `Simulation\DeformationModel.cs`, `Simulation\DismembermentModel.cs`, `Simulation\DeathPhysicsModel.cs`, `Tactics\BodyDeformationSystem.cs`, `Tactics\BlastDismembermentSystem.cs`, `Tactics\DeathPhysicsPatches.cs` |
| `@medical` | Медицина и эвакуация (CASEVAC) | `swarm/medical` | `Simulation\MedicalModel.cs` |
| `@weapons-ballistics` | Оружие, баллистика, гранаты, трассеры, попадания, камера ствола | `swarm/weapons-ballistics` | `Simulation\BallisticsModel.cs`, `Simulation\GrenadeDisciplineModel.cs`, `Weapons\CustomWeaponMeshBuilder.cs`, `Weapons\CustomWeaponRegistry.cs`, `Weapons\WeaponDropPickupSystem.cs`, `Weapons\WeaponLoadoutStore.cs`, `Weapons\WeaponModSystem.cs`, `Weapons\TacticalModules.cs`, `Tactics\BallisticsVfxSystem.cs`, `Camera\WeaponCameraController.cs` |
| `@optics` | Прицелы, оптика, тепловизор/ПНВ и 3D-обвесы | `swarm/optics` | `Weapons\AttachmentDefinitions.cs`, `Weapons\AttachmentMeshFactory.cs`, `Weapons\ObjMeshLoader.cs`, `Weapons\ThermalScopeEffect.cs` |
| `@audio` | Озвучка: приоритеты, обрывы, 3D-затухание, звуки оружия | `swarm/audio` | `Simulation\VoiceDirectorModel.cs`, `Audio\VoiceSoundManager.cs`, `Audio\WeaponAudioManager.cs`, `Audio\WavLoader.cs` |
| `@civilians-pow` | Гражданские и модель плена | `swarm/civilians-pow` | `Simulation\CivilianModel.cs`, `Simulation\PrisonerModel.cs`, `Civilians\CivilianAgent.cs`, `Civilians\CivilianManager.cs`, `Civilians\CivilianVisualBuilder.cs` |
| `@maps-spawn` | Кастомные карты, спавн и TestLab-инфраструктура | `swarm/maps-spawn` | `Maps\TestRoomBuilder.cs`, `TestLab\TestLabConfig.cs`, `TestLab\TestLabPatches.cs`, `TestLab\TestLabRunner.cs`, `TestLab\NativeMetrics.cs`, `TestLab\PngWriter.cs` |
| `@optimization` | Оптимизация FPS/RAM, LOD, оптимизатор карт, RenderScale | `swarm/optimization` | `Simulation\PhysicsAiLodModel.cs`, `Simulation\MapOptModel.cs`, `Simulation\SpatialGrid.cs`, `Simulation\SimMath.cs`, `Optimization\MapOptimizer.cs`, `Optimization\OptimizationManager.cs`, `Optimization\OptimizationPatches.cs`, `Optimization\RenderScaleSystem.cs`, `Optimization\SettingsTabInjector.cs` |
| `@balance` | Баланс летальности и числовые пороги | `swarm/balance` | `Simulation\LethalityModel.cs`, раздел расчётов в `BALANCE_PROPOSALS.md` |
| `@refactor-core` | Рефакторинг больших файлов ядра и UI/песочница | `swarm/refactor-core` | `Tactics\TacticalCombatManager.cs` (+ новые partial-файлы), `Tactics\TacticalPatches.cs` (+ новые partial-файлы), `Tactics\PlayerSandboxController.cs`, `UI\ModUI.cs` |
| `@docs-cfg` | Документация, конфиги и точка входа | `swarm/docs-cfg` | `DummyWarMod\ModConfig.cs`, `DummyWarMod\Plugin.cs`, `DummyWar Alpha 0.0.5 Hotfix1\CONTEXT.md` |
| `@compat` | Совместимость с версиями игры и рефлексия (222+ привязок) | `swarm/compat` | `Diagnostics\ModDiagnostics.cs`, `Tactics\TacticalReflectionCache.cs` |
| `@regression` | Хранитель регрессий (юнит-тесты и щит от возврата багов) | `swarm/regression` | `DummyWarMod.Tests\Program.cs`, `DummyWarMod.Tests\DummyWarMod.Tests.csproj` |

### Группа B — Интеграция, живое тестирование, контроль качества и стратегия (6 работников)

| Работник | Роль | Доступ / Артефакты |
| :--- | :--- | :--- |
| `@integrator` | Проверяющий и единственный мерджер в `night-fixes` | Основной репо `src` (`night-fixes`): ревью диффов `swarm/*`, `git merge --no-ff`, сборка в папку игры, `run_tests.ps1 -Mode unit`, откат при сбое |
| `@tester` | Единственный исполнитель живой игры `DummyWar.exe` | Эксклюзивно владеет `src\game.lock`: запускает `run_tests.ps1 -Mode smoke/full/custom` и отдаёт отчёты `@perf-watch`, `@playtester`, `@integrator` |
| `@perf-watch` | Контролёр FPS и RAM до/после каждого слияния | `NightAudit\PERF_LOG.md`; заказывает замеры `100v100` и `smoke` у `@tester`, сигналит при падении FPS / росте RAM |
| `@playtester` | Симулированный игрок (автопилот и геймплейный аудит) | `src\PLAYTEST_REPORT.md`; заказывает сценарии у `@tester`, анализирует `report.md` / `LogOutput.log`, пишет человеческий отчёт (где скучно / легко / сложно) |
| `@ideas` | Рекомендатель (код НЕ меняет, коммитов НЕ делает) | `src\IDEAS.md` (новые идеи), `src\BALANCE_PROPOSALS.md` (баланс-пороги); раз в 20 мин постит топ-5 идей на доску; ждёт `[OK]` от пользователя, не повторяет `[NO]` |
| `@critic` | Критик идей (код НЕ меняет) | Дописывает секции критики в `src\IDEAS.md` (риски, стоимость, дублирование) до того, как пользователь поставит `[OK]` |
