# DummyWar — Закрепление областей и границ владения (`AREAS.md`)

> Документ для мультиагентной работы (рой / параллельные ветки). При обычной одиночной разработке достаточно [`AGENTS.md`](AGENTS.md).

**Основной репозиторий**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src` (ветка `night-fixes`)  
**Worktrees работников (по требованию при запуске роя)**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\worktrees\<worker>` (ветки `swarm/<worker>`; вне активного роя `git worktree list` пуст)  
**Папка игры**: `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\DummyWar Alpha 0.0.5 Hotfix1`  
**Версия мода / база**: `v2.5.1` (`169` `.cs` файлов в `DummyWarMod`, `131` юнит-тест в `DummyWarMod.Tests`, Rust-крейт `DummyWarNative`)

## Главные правила мультиагентной работы
1. **Нулевое пересечение файлов**: каждый работник редактирует **ТОЛЬКО** файлы из своей строки таблицы ниже. Правки в чужом файле запрашиваются у его владельца (`@<owner>`).
2. **Бэклог перед кодом**: при работе роя задачи и обоснования фиксируются в `src\BACKLOG.md` (одобренные пользователем `[OK]` идеи из `src\IDEAS.md` переносит координатор).
3. **Безопасная сборка без автодеплоя**: в `DummyWarMod.csproj` параметр **`DeployToGame=false` по умолчанию везде** (и в основном репо, и в worktree). Обычный `dotnet build` и `.\verify.ps1` **НЕ копируют** `DummyWarMod.dll` в папку игры. Для проверки в ветке используйте `.\verify.ps1` (`Mode=check`: сборка + 131 юнит-тест + отчёт `TestReports\latest_check.md`).
4. **Одна логическая задача = один коммит**: при падении сборки или юнит-тестов — откат, сломанный код не передаётся на слияние.
5. **Единый слиятель (`@integrator`)**: в `night-fixes` сливает только `@integrator` после `.\verify.ps1` (`0` предупреждений/ошибок, `131/131` PASS). Установка DLL в игру — отдельным явным шагом `.\verify.ps1 -Mode deploy` (создаёт `.bak` и сверяет SHA-256).
6. **Единый замок живой игры (`game.lock`)**: запускать `DummyWar.exe` разрешено **ТОЛЬКО** `@tester` через `.\verify.ps1 -Mode smoke|full|custom` (автоматически держит `src\game.lock` в `try/finally` и **не убивает** запущенный `DummyWar.exe` без явного `-AllowKillExisting`). На машине **8 ГБ ОЗУ** — строго 1 копия игры.
7. **Остановка по `STOP`**: при появлении `D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src\STOP` каждый работник фиксирует состояние в `FIX_PROGRESS.md` и останавливается.

---

## Матрица областей и владения файлами (100% покрытие: 169 `.cs` + `DummyWarNative` + тесты + доки)

### Группа A — Авторы кода (9 областей, 0 пересечений)

| Область / роль | Направление | Ветка (при рое) | Закреплённые файлы (эксклюзивное владение) |
| :--- | :--- | :--- | :--- |
| `@tactics-ai` | Тактика ИИ, мораль, подавление, автопилот, техника/дроны/ПТУР, дым/огонь/мины, погода и поддержка | `swarm/tactics-ai` | `Simulation\`: `TacticalCoordinatorModel.cs`, `SquadIntelModel.cs`, `SquadTacticsExtModel.cs`, `SuppressionModel.cs`, `MoraleModel.cs`, `BotPersonalityModel.cs`, `TacticalPingModel.cs`, `TacticalSupportModel.cs`, `AirSupportModel.cs`, `AirdropSupplyModel.cs`, `SmokeConcealmentModel.cs`, `FireSpreadModel.cs`, `MinefieldModel.cs`, `BallisticShieldModel.cs`, `TacticalEquipmentModel.cs`, `VehicleModel.cs`, `VehicleAiModel.cs`, `AtgmModel.cs`, `FpvDroneModel.cs`, `AtmosphereWeatherModel.cs`<br>`Tactics\`: `TacticalTelemetry.cs`, `SquadTacticsExtSystem.cs`, `TacticalPingSystem.cs`, `TacticalSupportSystem.cs`, `AirSupportSystem.cs`, `AirdropSupplySystem.cs`, `SmokeConcealmentSystem.cs`, `FireSpreadSystem.cs`, `TacticalMinefieldSystem.cs`, `BallisticShieldSystem.cs`, `TacticalEquipmentSystem.cs`, `TacticalVehicleSystem.cs`, `AtgmSystem.cs`, `FpvDroneSystem.cs`, `DynamicWeatherAndAcousticsSystem.cs`<br>`Autopilot\AutopilotManager.cs` |
| `@anatomy-gore` | Глубокая анатомия, физиология, выносливость, ткани, деформация, расчленение, рэгдолл/смерти, кровь/декали, медицина и CASEVAC | `swarm/anatomy-gore` | `Simulation\`: `AnatomyModel.cs`, `AnatomyTissueModel.cs`, `AnatomicalStructureModel.cs`, `DeepPhysiologyModel.cs`, `CombatStaminaModel.cs`, `DynamicBloodDamageModel.cs`, `WoundAnimationModel.cs`, `NeckWoundModel.cs`, `PoseArbiterModel.cs`, `DeformationModel.cs`, `DismembermentModel.cs`, `DeathPhysicsModel.cs`, `RagdollPhysicsModel.cs`, `DragAndCrawlModel.cs`, `MedicalModel.cs`<br>`Tactics\`: `AnatomyStructuralSystem.cs`, `DeepAnatomyVisualSystem.cs`, `DeepPhysiologyRuntime.cs`, `CombatStaminaSystem.cs`, `DynamicBloodAndDamageSystem.cs`, `BodyDeformationSystem.cs`, `BlastDismembermentSystem.cs`, `DeathPhysicsPatches.cs`, `RagdollPhysicsOverhaul.cs`, `PhysicalDragAndCrawlSystem.cs`, `Ballistics\AnatomyZoneCollider.cs`, `Ballistics\WallBloodDecalPool.cs` |
| `@weapons-ballistics` | Оружие, баллистика и пробитие, осколки, flinch, гранаты/флешки, подствольник, клин/нагрев, оптика/ПНВ/FLIR, камеры | `swarm/weapons-ballistics` | `Simulation\`: `BallisticsModel.cs`, `AdvancedBallisticsModel.cs`, `WeaponBallisticsDatabase.cs`, `BallisticPenetrationModel.cs`, `BallisticHitReactionModel.cs`, `FragmentationModel.cs`, `GrenadeDisciplineModel.cs`, `LethalityModel.cs`, `WeaponReliabilityModel.cs`, `TacticalWeaponFeelModel.cs`, `UnderbarrelLauncherModel.cs`, `AmmoScavengeModel.cs`, `NightVisionModel.cs`, `BulletAcousticModel.cs`<br>`Weapons\*.cs` (все 16 файлов)<br>`Tactics\`: `Ballistics\BallisticPenetrationPipeline.cs`, `Ballistics\LocalFlinchController.cs`, `BallisticsVfxSystem.cs`, `FragmentationRuntimeSystem.cs`, `NightVisionSystem.cs`<br>`Camera\*.cs` (все 2 файла) |
| `@civilians-pow` | Гражданские, сдача в плен и освобождение, голосовая и боевая озвучка | `swarm/civilians-pow` | `Simulation\`: `CivilianModel.cs`, `PrisonerModel.cs`, `VoiceDirectorModel.cs`, `CombatImmersionModel.cs`<br>`Civilians\*.cs` (все 3 файла)<br>`Audio\*.cs` (все 5 файлов) |
| `@maps-spawn` | Кастомные и внешние карты, 10 миссий, кампания отряда, TestLab-инфраструктура | `swarm/maps-spawn` | `Simulation\`: `MissionModel.cs`, `SquadCampaignModel.cs`<br>`Maps\*.cs` (все 4 файла)<br>`Missions\*.cs` (все 2 файла)<br>`TestLab\*.cs` (все 5 файлов) |
| `@optimization` | FPS/RAM, LOD, governor, GPU instancing, очистка поля боя, оптимизация карт, RenderScale и Rust FFI | `swarm/optimization` | `Simulation\`: `PhysicsAiLodModel.cs`, `PerformanceGovernorModel.cs`, `MapOptModel.cs`, `SpatialGrid.cs`, `SimMath.cs`, `NativeRustBridge.cs`<br>`Optimization\*.cs` (все 11 файлов)<br>`DummyWarNative\Cargo.toml`, `DummyWarNative\src\lib.rs` |
| `@refactor-core` | Ядро тактики (`TacticalCombatManager*`, `TacticalPatches*`), песочница, экипировка/Gunsmith и единый `TacticalTheme` UI | `swarm/refactor-core` | `Simulation\`: `OperatorLoadoutModel.cs`, `RadialInteractionModel.cs`, `TacticalMinimapModel.cs`<br>`Tactics\`: `TacticalCombatManager*.cs` (4 файла), `TacticalPatches*.cs` (5 файлов), `PlayerSandboxController.cs`, `OperatorLoadoutSystem.cs`<br>`UI\*.cs` (все 9 файлов) |
| `@compat` | Совместимость с версией игры, рефлексия, конфиг, точка входа, сборка/тест-скрипты и актуальная документация | `swarm/compat` | `Diagnostics\ModDiagnostics.cs`, `Tactics\TacticalReflectionCache.cs`, `DummyWarMod\ModConfig.cs`, `DummyWarMod\Plugin.cs`, `DummyWarMod\DummyWarMod.csproj`, `AGENTS.md`, `AREAS.md`, `docs\*.md`, `verify.ps1`, `..\DummyWar Alpha 0.0.5 Hotfix1\CONTEXT.md`, `..\DummyWar Alpha 0.0.5 Hotfix1\run_tests.ps1` |
| `@regression` | Хранитель регрессий и автономный набор из 131 юнит-теста | `swarm/regression` | `DummyWarMod.Tests\Program.cs`, `DummyWarMod.Tests\Tests.*.cs` (все 10 файлов), `DummyWarMod.Tests\DummyWarMod.Tests.csproj` |

### Группа B — Интеграция, QA и генерация/критика идей (read-only по игровому коду)

| Роль | Назначение | Артефакты и права |
| :--- | :--- | :--- |
| `@integrator` | Проверяющий и единственный мерджер в `night-fixes` | Основной репо `src`: ревью диффов, `git merge --no-ff`, `.\verify.ps1` (`Mode=check`), явный `.\verify.ps1 -Mode deploy`, откат при сбое, обновление `FIX_PROGRESS.md` |
| `@tester` | Единственный исполнитель живой игры `DummyWar.exe`, контроль FPS/RAM и плейтест | Эксклюзивно использует `src\game.lock` через `.\verify.ps1 -Mode smoke|full|custom`; результаты в `TestReports\`, `..\DummyWar Alpha 0.0.5 Hotfix1\TestLabResults\` и `src\PLAYTEST_REPORT.md` |
| `@ideas-2` | Генератор предложений новых фич (read-only по коду) | Пишет в `src\IDEAS.md` (без дублей `[DONE]`/`[NO]`) и числовые предложения в `src\BALANCE_PROPOSALS.md` |
| `@critic-2` | Критик идей (read-only по коду) | Проверяет предложения в `src\IDEAS.md` на риски, stripped Unity API (`docs/ENGINE_CONSTRAINTS.md`), стоимость для 8 ГБ ОЗУ / Intel UHD |
| `@monitor` | Наблюдатель застоя роя | Отслеживает прогресс на доске и разблокирует застрявших участников |
