# DummyWarMod — Карта проекта и архитектуры (`docs/ARCHITECTURE.md`)

> **Когда читать**: перед поиском файлов, изменением связей между подсистемами или добавлением новых модулей.  
> **Стек**: C# (`netstandard2.1`, BepInEx 5.4.23.6 + HarmonyX) + нативная Rust-библиотека (`dummywar_native.dll`) + автономные тесты `.NET 8`.  
> **Версия мода**: `2.6.0` (`Plugin.cs`, `PluginGuid = "com.dummywar.ultimatemod"`).

---

## 1. Топология папок

```text
D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\
├── DummyWar Alpha 0.0.5 Hotfix1\     # Исполняемая папка игры (НЕ редактировать ванильные DLL/сцены!)
│   ├── DummyWar.exe                  # Unity 2022.3.22f1 (Mono 6.13 x64, DX11 Built-in RP)
│   ├── CONTEXT.md                    # Компактный индекс-точка входа из папки игры
│   ├── run_tests.ps1                 # Главный раннер сборки, тестов, деплоя и AI_TEST_LAB
│   ├── BepInEx\
│   │   ├── core\                     # BepInEx 5 + 0Harmony.dll
│   │   ├── unstripped_corlib\        # Windows Mono 6.13 unstripped corlib (НЕ менять!)
│   │   ├── config\                   # com.dummywar.ultimatemod.cfg, DummyWarMod_Weapons.json, DummyWarMod_Operator.cfg
│   │   └── plugins\DummyWarMod\      # Установленный мод: DummyWarMod.dll, dummywar_native.dll, Audio/, Assets/, Models/
│   └── TestLabResults\               # Вывод живых прогонов AI_TEST_LAB (report.json, report.md, unity_test.log)
├── src\                              # Основной Git-репозиторий (ветка night-fixes)
│   ├── AGENTS.md                     # Компактная точка входа для всех AI coding agents
│   ├── AREAS.md                      # Карта владения областями (для мультиагентной работы)
│   ├── verify.ps1                    # Удобная обёртка из src\ -> run_tests.ps1
│   ├── docs\                         # Модульная документация (загружать только по задаче)
│   ├── DummyWarMod\                  # Исходники мода (228 .cs файлов)
│   ├── DummyWarMod.Tests\            # Автономные тесты .NET 8 (Program.cs + 32 Tests.*.cs = 220 тестов)
│   ├── DummyWarNative\               # Rust cdylib (src/lib.rs -> dummywar_native.dll)
│   └── TestReports\                  # Генерируемые отчёты локальной проверки (gitignored)
├── qa_screens\                       # Скриншоты визуального аудита (ui_qa_audit)
└── tools\                            # Вспомогательные скрипты (конвертеры, img_to_b64.ps1)
```

---

## 2. Архитектурный принцип: `Simulation/` vs Unity Runtime

Графический пакет `UltraLookMode=4`: [GRAPHICS_OVERHAUL.md](GRAPHICS_OVERHAUL.md). Новые runtime-модули `Tactics/AtmosphericVisualsSystem.cs` и `Weapons/FirstPersonWeaponVisualsSystem.cs` зарегистрированы только в графическом bootstrap; модели — в `Simulation/GraphicsVfxModel.cs`, 228 автономных тестов суммарно. AO кэшируется на 10/20 Гц с постоянным depth, пока активен; crowd-гистерезис 18/16 отключает только AO, не остальные эффекты. Результаты живого FPS/визуального контроля — в `../walkthrough.md`.

Проект разделён на **два чётких слоя**, чтобы 228 тестов выполнялись за ~13 секунд без запуска Unity:

1. **Чистый слой (`DummyWarMod/Simulation/`, 64 `.cs`)**
   - **НОЛЬ** зависимостей от `UnityEngine`, `BepInEx` или `Assembly-CSharp`.
   - Использует собственный `SimMath.cs` (`SimVec3`, `SimMath`, детерминированный `SimRng`).
   - Включён напрямую в `DummyWarMod.Tests.csproj` через `<Compile Include="..\DummyWarMod\Simulation\*.cs" />`.
   - Любую новую математику, балансные формулы, конечные автоматы и правила **всегда выноси сюда** и покрывай юнит-тестами.

2. **Слой интеграции Unity (`Tactics/`, `Weapons/`, `UI/`, `Optimization/`, `Audio/`, `Maps/`, `Missions/`, `Civilians/`, `Camera/`, `Autopilot/`, `Diagnostics/`, `TestLab/`)**
   - Подключается к игре через `Plugin.cs` (`Harmony.PatchAll` + `runtimeHost` с `MonoBehaviour`-системами).
   - **В headless-режиме** (`TestLabConfig.IsHeadless`) `Plugin.cs` пропускает чисто графические/UI-компоненты (`RenderScaleSystem`, `WeaponModSystem`, `WeaponCameraController`, `AutopilotManager`, `ModUI`, `OperatorLoadoutUI`, `ContextualRadialMenu`, `SupersonicCrackSystem`).
   - **Никогда не мутируй** общие ванильные `WeaponCatalog` / `RifleKit` / `Material` ассеты — клонируй на экземпляр.

---

## 3. Карта подсистем (`DummyWarMod/`, 228 `.cs` файлов)

| Папка | Кол-во | Назначение | Ключевые точки входа |
| :--- | :---: | :--- | :--- |
| Корень | 2 | Точка входа BepInEx, регистрация всех систем и конфиг | `Plugin.cs`, `ModConfig.cs` |
| `Diagnostics/` | 1 | Троттлинг-лог исключений (`LogCaught`) и стартовая проверка всех привязок рефлексии | `ModDiagnostics.cs` |
| `Simulation/` | 90 | Чистая логика без Unity (Utility AI и эволюция характера, субъективная картина мира `SoldierBeliefModel` (`AlertLevel`/`BeliefState`), планы отряда, баллистика, 27-органная анатомия, ATLS-физиология, медицина, пленные, гражданские, миссии, техника, дроны, ПТРК, мины, дым, 6-средная акустика/шаги/калибры `TacticalAudioModel`, бюджеты графики/VFX `GraphicsVfxModel`, стамина, миникарта, кампании, Gunsmith-статы, бюджеты предпрогрева, конфиг Быстрого боя, Rust FFI-обёртка) | `SimMath.cs`, `BotPersonalityModel.cs`, `SoldierBeliefModel.cs`, `TacticalCoordinatorModel.cs`, `VoiceDirectorModel.cs`, `TacticalAudioModel.cs`, `GraphicsVfxModel.cs`, `FrameWarmupModel.cs`, `QuickBattleConfigModel.cs`, `NativeRustBridge.cs` |
| `Tactics/` | 56 | Боевой рантайм: ядро координации, Harmony-патчи, терминальная баллистика (`Tactics/Ballistics/`), деформация/расчленение/кровь, физиология, рэгдолл, техника, ПТРК, FPV, авиация, мины, дым, щит, ПНВ, пинги, спавн своего бойца, единый zero-GC координатор боевых VFX (`BattlefieldVfxSystem`: GPU-instanced воронки гари, круги капель дождя, пул вспышек, многофазные взрывы) | `TacticalCombatManager*.cs` (4 partial), `TacticalPatches*.cs` (5 partial), `TacticalReflectionCache.cs`, `TacticalTelemetry.cs`, `BattlefieldVfxSystem.cs`, `BodyDeformationSystem.cs`, `BlastDismembermentSystem.cs`, `DeepPhysiologyRuntime.cs`, `OperatorLoadoutSystem.cs`, `PlayerSandboxController.cs`, `TacticalVehicleSystem.cs` |
| `Tactics/Ballistics/` | (в 56) | Модульная физическая анатомия (`AnatomyLayer = 29`), пробитие/collateral, локальный flinch, 5-слойный пул крови/декалей | `AnatomyZoneCollider.cs`, `BallisticPenetrationPipeline.cs`, `LocalFlinchController.cs`, `WallBloodDecalPool.cs` |
| `Weapons/` | 19 | 39+ видов оружия (`16` ванильных + кастомные), `.dwmesh`/`.obj` загрузчики, 10 категорий обвесов, FLIR/ПНВ-оптика, ГП-25, флешки «Заря-2» на пулах, подбор/патроны, нагрев/клины | `CustomWeaponRegistry.cs`, `CustomWeaponMeshBuilder.cs`, `ExternalWeaponMeshLoader.cs`, `AttachmentDefinitions.cs`, `AttachmentMeshFactory.cs`, `WeaponModSystem.cs`, `WeaponLoadoutStore.cs`, `WeaponDropPickupSystem.cs`, `ThermalScopeEffect.cs`, `FlashbangSystem.cs`, `UnderbarrelLauncherSystem.cs` |
| `UI/` | 18 | Единая дизайн-система, полноэкранная 3D-оружейная Gunsmith и 5-вкладочный хаб бойца, конструктор Быстрого боя, радиальное меню (4 `partial`-файла), памятка и CQB-тренировка игрока, миникарта, `[P]`/`[O]` меню и очистка главного меню/паузы | `TacticalTheme.cs`, `QuickBattleConstructorUI.cs`, `OperatorPreviewStudio.cs`, `OperatorLoadoutUI*.cs` (3 partial), `ContextualRadialMenu*.cs` (4 partial), `TacticalFieldGuideUI.cs`, `ModUI.cs`, `MainMenuCleanupPatches.cs`, `TacticalMinimapSystem.cs` |
| `Optimization/` | 12 | 3D Render Scale при чётком UI, предпрогрев пулов и PBR/декалей по кадрам (`FrameWarmupSystem`), `UltraLookMode = 3` (Quarter-Res Micro-Bloom + Crisp без лишнего depth-препасса), оптимизатор карт и `AmbientMode.Skybox` освещения (День/Сумерки/Ночь), PhysX/AI LOD, очистка поля боя, адаптивный FPS-губернатор, вкладка «Оптимизация+», безопасные утилиты камеры | `RenderScaleSystem.cs`, `FrameWarmupSystem.cs`, `MapOptimizer.cs`, `OptimizationManager.cs`, `OptimizationPatches.cs`, `SettingsTabInjector.cs`, `BattlefieldCleanupSystem.cs`, `PerformanceGovernorSystem.cs`, `ModCameraUtil.cs`, `FrameTransformCache.cs`, `InstancedBatchRenderer.cs`, `ParallelRaycastBatch.cs` |
| `Maps/` | 7 | Процедурные арены (`TestRoom`, `TrenchRedoubt`, `AssaultHouse`, `HighwayCheckpoint`, `UrbanCrossroads`, `WarehouseDepot`), 128×128 процедурные PBR текстуры + `_BumpMap` normal maps + намокание + GPU-instanced Contact AO (`TestRoomBuilder.WorldUv.cs`), внешний загрузчик карт | `TestRoomBuilder.cs`, `TestRoomBuilder.WorldUv.cs`, `TestRoomBuilder.MapProps.cs`, `TestRoomBuilder.MissionMaps.cs`, `ExternalMapLoader.cs` |
| `Missions/` | 2 | Контроллер 10+ тактических миссий с целями (7 типов целей, фаза расстановки, C4, заложники, HVT, CASEVAC) и кампания отряда (правила в `Simulation/CampaignModel.cs`, экран в `UI/ModUI.Campaign.cs`) | `MissionDirector.cs`, `SquadCampaignSystem.cs` |
| `Audio/` | 7 | Загрузчик WAV с измерением RMS (`WavLoader`), 3D-режиссёр голосов (185+ клипов, true-LRU 96 МБ), RMS-калиброванная озвучка 24 стволов + 4 класса глушителей + 4-фазная перезарядка (`WeaponAudioManager`), 6-средная пространственная акустика + хвосты + эхо стен + 10-материальные попадания + гильзы + 3-слойные взрывы + приоритетный bus-лимитер (`TacticalAcousticsEngine`), многоповерхностные шаги/снаряжение/дождь/слух ИИ (`FootstepAudioSystem`), калиберный пролёт пуль и рикошеты (`SupersonicCrackSystem`), иммерсия (`CombatImmersionSystem`) | `WavLoader.cs`, `VoiceSoundManager.cs`, `WeaponAudioManager.cs`, `TacticalAcousticsEngine.cs`, `FootstepAudioSystem.cs`, `SupersonicCrackSystem.cs`, `CombatImmersionSystem.cs` |
| `Civilians/` | 3 | Гражданские (`Man`/`Woman`/`Child`/`Elderly`), 6 характеров, 10 состояний ИИ, процедурные модели | `CivilianManager.cs`, `CivilianAgent.cs`, `CivilianVisualBuilder.cs` |
| `Camera/` | 2 | Камера от автомата (`Gun Cam` на `V`/`Alt+V`) и режиссёрская камера | `WeaponCameraController.cs`, `DirectorCameraSystem.cs` |
| `Autopilot/` | 1 | Тактический автопилот-бот игрока (`L`) | `AutopilotManager.cs` |
| `TestLab/` | 8 | CLI-парсер `AI_TEST_LAB`, Win32 RAM/CPU метрики, чистый C# PNG-кодер, детерминированный `seed`, 19+5+`ui_qa_audit` сценариев | `TestLabConfig.cs`, `TestLabRunner.cs`, `TestLabPatches.cs`, `NativeMetrics.cs`, `PngWriter.cs` |

---

## 4. Нативный Rust-модуль (`DummyWarNative/`)

- **Исходник**: `src/DummyWarNative/src/lib.rs`, конфиг `Cargo.toml` (`cdylib`, `opt-level = 3`, `lto = "fat"`).
- **C#-обёртка**: `DummyWarMod/Simulation/NativeRustBridge.cs` (автоматический fallback на C#, если `dummywar_native.dll` недоступна).
- **Ядра**: SIMD-деформация мешей, трансзвуковая баллистика и ветер, многопоточная оценка угроз, пакетные проверки окклюзии дыма, мин и физиологии.

---

## 5. Тестовый проект (`DummyWarMod.Tests/`, 220 тестов)

- **`Program.cs`** — движок запуска и полный реестр `Run(...)`.
- **Тематические файлы** (32 файла `Tests.*.cs`; ключевые ниже):
  - `Tests.GraphicsVfxOverhaul.cs` — `GraphicsVfxModel` (Zero-Loss бюджет VFX, 4 профиля цветокоррекции + `UpscaleCrispBoost`, намокание под дождём, пороховые газы ДТК/глушителя, многофазные взрывы), `MapOptModel.CombineLightingWithWeather`, `FrameWarmupModel` и статические гварды вырезанных Unity API / `HideFlags` / `FlashbangSystem`
  - `Tests.BeliefAndAudioV26.cs` — `SoldierBeliefModel` (`AlertLevel` + `BeliefState` + поиск/сброс), перебалансировка Utility AI и гистерезиса, честная громкость после `Clamp01` (PCM makeup-gain `VSS < AKM < SCAR-H < AWM < M82`) и контроль единой версии `2.6.0`
  - `Tests.AudioOverhaulV3.cs` — Tactical Audio v3: 6 сред и лучевое эхо стен, калибровка RMS (`VSS` vs `.50 BMG`), burst-ducking, приоритетный bus-лимитер при 50 ботах, 11 поверхностей и 5 походок шагов + снаряжение + дождь + слух ИИ, калиберный пролёт пуль, 10 материалов попаданий, гильзы, 3-слойные взрывы (0% тиннитуса) и защита от вырезанных Audio API
  - `Tests.RadialPowVoiceV2.cs` — радиальное меню `Y` v2 (LOS-скоринг, 7 контекстов, стр. 1/2, RU/EN, дверь, пинг, флик, hold-confirm), диалог сдачи и ценность пленного (допрос/связывание/перевязка/`PowAction`), расширение озвучки (16 категорий, 3-уровневая эскалация, цепочка банков, ±7% тон, ленивая загрузка)
  - `Tests.AiVoiceWarmupQuickBattle.cs` — Utility AI/Softmax, гистерезис намерений, эволюция характера и навыки, планы отряда/перекаты/задержка приказов, рация «Свой/Враг» и 5 боевых реплик, бюджеты предпрогрева, Конструктор быстрого боя и JSON-пресеты
  - `Tests.BallisticsTactics.cs` — баллистика, пробитие, координация, сетка, LOD
  - `Tests.BonesIntel.cs` — переломы костей, разведданные отряда, наведение
  - `Tests.EquipmentQa.cs` — Gunsmith, `OperatorLoadoutModel`, `TacticalTheme`, QA-волны 1–4, проверка отсутствия пустых `catch` и гвардов HUD
  - `Tests.Campaign.cs` — кампания: состав, связь боёв, судьбы бойцов, влияние опыта
  - `Tests.GameplayModels.cs` — техника, авиация, ПТРК, FPV, огонь, мины, дым, ПНВ, ГП-25, щит, миникарта, стамина, пинги, кампании, Rust FFI
  - `Tests.HeadlessSim.cs` — 5-минутные бои (10v10/50v50/100v100), симметрия Alpha/Bravo по 12 сидам, 30-минутный endurance-прогон
  - `Tests.MedicalPrisoners.cs` — медицина, сортировка, CASEVAC, базовые правила пленных
  - `Tests.PrisonersDeathPhysics.cs` — многостадийная сдача, ложная сдача, физика смерти и расчленения
  - `Tests.Realism.cs` — летальность калибров, анатомия 27 органов, деформация, озвучка, гражданские, гранатная дисциплина
  - `Tests.Regression.cs` — регрессионный щит (`REG-*`), проверка путей исходников и stripped API
  - `Tests.SuppressionMorale.cs` — подавление и мораль

> **Важно**: часть тестов в `Tests.EquipmentQa.cs` и `Tests.Regression.cs` сканирует исходники `DummyWarMod/**/*.cs` статически (проверяет отсутствие пустых `catch {}`, stripped Unity API, `OperatorLoadoutUI.IsOpen` в IMGUI HUD, наличие `DummyWarMod.csproj`). При переименовании/переносе файлов проверяй `Tests.EquipmentQa.cs` и `Tests.Regression.cs`.
