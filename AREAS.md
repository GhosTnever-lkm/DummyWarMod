# DummyWar — Закрепление областей за работниками роя (`AREAS.md`)

**Основной репозиторий**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src` (ветка `night-fixes`, база `5d9456a`)  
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

## Матрица областей и владения файлами (13 активных работников + `monitor`)

### Группа A — Авторы кода (9 работников, каждый в своём `git worktree` / ветке `swarm/<name>`)

| Работник | Область (вкл. переданные обязанности) | Ветка / Worktree | Закреплённые файлы (эксклюзивное владение) |
| :--- | :--- | :--- | :--- |
| `@tactics-ai` | Тактика ИИ, мораль, подавление, автопилот и телеметрия | `swarm/tactics-ai` | `Simulation\TacticalCoordinatorModel.cs`, `Simulation\SquadIntelModel.cs`, `Simulation\SuppressionModel.cs`, `Simulation\MoraleModel.cs`, `Simulation\BotPersonalityModel.cs`, `Simulation\PuppetNavFilter.cs`, `Autopilot\AutopilotManager.cs`, `Tactics\TacticalTelemetry.cs` |
| `@anatomy-gore` | Глубокая анатомия, ткани, ранения, деформация, 7-слойное расчленение, физика смертей, декали/лужи/следы крови, медицина/CASEVAC | `swarm/anatomy-gore` | `Simulation\AnatomyModel.cs`, `Simulation\AnatomyTissueModel.cs`, `Simulation\WoundAnimationModel.cs`, `Simulation\NeckWoundModel.cs`, `Simulation\PoseArbiterModel.cs`, `Simulation\DeformationModel.cs`, `Simulation\DismembermentModel.cs`, `Simulation\DeathPhysicsModel.cs`, `Simulation\MedicalModel.cs`, `Tactics\BodyDeformationSystem.cs`, `Tactics\BlastDismembermentSystem.cs`, `Tactics\DeathPhysicsPatches.cs`, `Tactics\Ballistics\AnatomyZoneCollider.cs`, `Tactics\Ballistics\WallBloodDecalPool.cs` |
| `@weapons-ballistics` | Оружие, физический пробивной пайплайн, локальный flinch, гранаты/флешки, трассеры, GunCam, нагрев/клин, трофейные патроны, оптика/ПНВ/FLIR | `swarm/weapons-ballistics` | `Simulation\BallisticsModel.cs`, `Simulation\BallisticPenetrationModel.cs`, `Simulation\BallisticHitReactionModel.cs`, `Simulation\GrenadeDisciplineModel.cs`, `Simulation\LethalityModel.cs`, `Simulation\WeaponReliabilityModel.cs`, `Simulation\AmmoScavengeModel.cs`, `Weapons\AttachmentDefinitions.cs`, `Weapons\AttachmentMeshFactory.cs`, `Weapons\CustomWeaponMeshBuilder.cs`, `Weapons\CustomWeaponRegistry.cs`, `Weapons\FlashbangSystem.cs`, `Weapons\ObjMeshLoader.cs`, `Weapons\TacticalModules.cs`, `Weapons\ThermalScopeEffect.cs`, `Weapons\WeaponDropPickupSystem.cs`, `Weapons\WeaponLoadoutStore.cs`, `Weapons\WeaponModSystem.cs`, `Tactics\Ballistics\BallisticPenetrationPipeline.cs`, `Tactics\Ballistics\LocalFlinchController.cs`, `Tactics\BallisticsVfxSystem.cs`, `Camera\WeaponCameraController.cs` |
| `@civilians-pow` | Гражданские, многостадийная сдача в плен и освобождение, озвучка (приоритеты, обрывы, 3D-затухание, звуки оружия) | `swarm/civilians-pow` | `Simulation\CivilianModel.cs`, `Simulation\PrisonerModel.cs`, `Simulation\VoiceDirectorModel.cs`, `Civilians\CivilianAgent.cs`, `Civilians\CivilianManager.cs`, `Civilians\CivilianVisualBuilder.cs`, `Audio\VoiceSoundManager.cs`, `Audio\WeaponAudioManager.cs`, `Audio\WavLoader.cs` |
| `@maps-spawn` | Кастомные карты (6 карт, вкл. 4 миссионные), миссии (`MissionDirector` / `MissionModel`), спавн и TestLab-инфраструктура | `swarm/maps-spawn` | `Maps\TestRoomBuilder.cs`, `Maps\TestRoomBuilder.MapProps.cs`, `Maps\TestRoomBuilder.MissionMaps.cs`, `Missions\MissionDirector.cs`, `Simulation\MissionModel.cs`, `TestLab\TestLabConfig.cs`, `TestLab\TestLabPatches.cs`, `TestLab\TestLabRunner.cs`, `TestLab\NativeMetrics.cs`, `TestLab\PngWriter.cs` |
| `@optimization` | Оптимизация FPS/RAM, LOD, очистка поля боя, оптимизатор карт, освещение Сумерки/Ночь, RenderScale | `swarm/optimization` | `Simulation\PhysicsAiLodModel.cs`, `Simulation\MapOptModel.cs`, `Simulation\SpatialGrid.cs`, `Simulation\SimMath.cs`, `Optimization\BattlefieldCleanupSystem.cs`, `Optimization\MapOptimizer.cs`, `Optimization\OptimizationManager.cs`, `Optimization\OptimizationPatches.cs`, `Optimization\RenderScaleSystem.cs`, `Optimization\SettingsTabInjector.cs` |
| `@refactor-core` | Ядро тактики (`TacticalCombatManager*`, `TacticalPatches*`), контроллер песочницы, UI и очистка меню | `swarm/refactor-core` | `Tactics\TacticalCombatManager.cs`, `Tactics\TacticalCombatManager.AnatomyWounds.cs`, `Tactics\TacticalCombatManager.Prisoners.cs`, `Tactics\TacticalCombatManager.SquadCoord.cs`, `Tactics\TacticalPatches.cs`, `Tactics\TacticalPatches.Ballistics.cs`, `Tactics\TacticalPatches.Medical.cs`, `Tactics\TacticalPatches.Navigation.cs`, `Tactics\TacticalPatches.Prisoners.cs`, `Tactics\PlayerSandboxController.cs`, `UI\ModUI.cs`, `UI\MainMenuCleanupPatches.cs` |
| `@compat` | Совместимость и рефлексия (436+ привязок), конфиги, `Plugin.cs`, `CONTEXT.md` | `swarm/compat` | `Diagnostics\ModDiagnostics.cs`, `Tactics\TacticalReflectionCache.cs`, `DummyWarMod\ModConfig.cs`, `DummyWarMod\Plugin.cs`, `DummyWar Alpha 0.0.5 Hotfix1\CONTEXT.md` |
| `@regression` | Хранитель регрессий (юнит-тесты и щит от возврата багов) | `swarm/regression` | `DummyWarMod.Tests\Program.cs`, `DummyWarMod.Tests\Tests.*.cs`, `DummyWarMod.Tests\DummyWarMod.Tests.csproj` |

### Группа B — Интеграция, QA и генерация/критика идей (4 работника + `monitor`)

| Работник | Роль | Доступ / Артефакты |
| :--- | :--- | :--- |
| `@integrator` | Проверяющий и единственный мерджер в `night-fixes` | Основной репо `src` (`night-fixes`): ревью диффов `swarm/*`, `git merge --no-ff`, сборка в папку игры, `run_tests.ps1 -Mode unit`, откат при сбое, лог `FIX_PROGRESS.md` |
| `@tester` | Единственный исполнитель живой игры `DummyWar.exe`, контроль FPS/RAM и плейтест | Эксклюзивно владеет `src\game.lock`: `run_tests.ps1` (`smoke`, `missions_audit`, `50v50`, `100v100`, сценарии), ведёт `NightAudit\PERF_LOG.md` и `src\PLAYTEST_REPORT.md` |
| `@ideas-2` | Рекомендатель новых фич и улучшений (read-only по коду) | Предлагает новые идеи в `src\IDEAS.md` (без дублей `[DONE]`/`[NO]`) и числовой баланс в `src\BALANCE_PROPOSALS.md` |
| `@critic-2` | Критик идей (read-only по коду) | Разбирает свежие идеи в `src\IDEAS.md` на риски, цену на 8 ГБ ОЗУ / Intel UHD, stripped Unity API и пересечения до пометки `[OK]` |
| `@monitor` | Наблюдатель застоя роя | Следит за активностью на доске и пинает застрявшего участника |
