# Сборка, установка и тестирование (`docs/TESTING_AND_BUILD.md`)

> **Когда читать**: перед сборкой, запуском тестов, установкой DLL в игру или запуском живых сценариев `AI_TEST_LAB`.

---

## 1. Четыре разделённых этапа (безопасный пайплайн)

Обычная сборка **больше НЕ перезаписывает** `DummyWarMod.dll` в папке игры (`DeployToGame=false` по умолчанию в `DummyWarMod.csproj`). Все этапы строго разделены:

| Этап | Команда из `src\` | Команда из папки игры | Что делает | Трогает папку игры / `DummyWar.exe`? |
| :--- | :--- | :--- | :--- | :---: |
| **1. Безопасная проверка (по умолчанию)** | `.\verify.ps1` | `.\run_tests.ps1 -Mode check` | Сборка `Release` (`DeployToGame=false`) + все `228` автономных тестов + отчёт `src\TestReports\latest_check.*` | **НЕТ** |
| **2. Только сборка** | `.\verify.ps1 -Mode build` (или `dotnet build DummyWarMod\DummyWarMod.csproj -c Release`) | `.\run_tests.ps1 -Mode build` | Компиляция `DummyWarMod.dll` в `src\DummyWarMod\bin\Release\netstandard2.1\` | **НЕТ** |
| **3. Только юнит-тесты** | `.\verify.ps1 -Mode unit` (или `dotnet run --project DummyWarMod.Tests\DummyWarMod.Tests.csproj -c Release`) | `.\run_tests.ps1 -Mode unit` | Запуск всех 228 тестов чистой логики, регрессий и 5/30-мин headless-симуляций | **НЕТ** |
| **4. Явная установка мода** | `.\verify.ps1 -Mode deploy` | `.\run_tests.ps1 -Mode deploy` | Проверяет, что `DummyWar.exe` не запущен -> сохраняет `.bak` прошлой DLL -> копирует новую `DummyWarMod.dll` -> сверяет SHA-256 | **Только DLL** (безопасно, с `.bak`) |
| **5. Живой `AI_TEST_LAB`** | `.\verify.ps1 -Mode smoke -Deploy` | `.\run_tests.ps1 -Mode smoke -Deploy` | Сборка + юнит-тесты + (если `-Deploy`) установка DLL + запуск `DummyWar.exe` под замком `src\game.lock` | **ДА** (1 копия игры, без авто-убийства) |

### Прямая MSBuild-команда с явным деплоем (при необходимости)
```powershell
dotnet build DummyWarMod\DummyWarMod.csproj -c Release -p:DeployToGame=true
```

---

## 2. Правила безопасности для живой игры

1. **Никакого принудительного убийства `DummyWar.exe` по умолчанию**:
   - Если `DummyWar.exe` уже запущен (например, играет пользователь) или существует `src\game.lock`, `run_tests.ps1` **безопасно завершится с кодом `2`** и предупреждением — чужой игровой процесс не пострадает.
   - Принудительное завершение старого процесса возможно **только** при явном флаге `-AllowKillExisting` (не использовать без веской причины).
2. **Единый замок `src\game.lock` (8 ГБ ОЗУ)**:
   - При живых прогонах скрипт автоматически создаёт `src\game.lock` и гарантированно удаляет его в `finally`.
   - Запрещено запускать две копии `DummyWar.exe` одновременно.
3. **Синхронизация DLL перед живым тестом**:
   - Если запустить `-Mode smoke` без `-Deploy`, скрипт сравнит SHA-256 собранной DLL и установленной в `BepInEx\plugins\DummyWarMod\DummyWarMod.dll` и явно предупредит, если они различаются.
4. **Откат установленной DLL**:
   - При каждом `-Mode deploy` предыдущая версия сохраняется рядом как `DummyWarMod.dll.bak`.

---

## 3. Примеры запуска живых сценариев `AI_TEST_LAB`

```powershell
# Безопасная локальная проверка (сборка без деплоя + 228 unit-тестов + отчёт):
.\verify.ps1

# Явная установка собранной DLL в игру (с бэкапом и SHA-256 проверкой):
.\verify.ps1 -Mode deploy

# Дымовой прогон (9 headless-сценариев: 10v10, cqb_room, civilians, perfidy, pow_flow, realism_audit, anatomy_audio, v24_audit, v25_audit):
.\verify.ps1 -Mode smoke -Deploy

# Полный прогон всех 20 headless-сценариев:
.\verify.ps1 -Mode full -Deploy -Duration 18 -TimeScale 2.5

# Выборочный сценарий в оконном визуальном режиме со скриншотами:
.\verify.ps1 -Mode custom -Scenario "optics_audit" -Visual -Deploy

# Целевая визуальная проверка Graphics Overhaul (не FPS-замер):
.\verify.ps1 -Mode custom -Scenario "graphics_audit" -Visual -SkipBuild -Duration 8 -TimeScale 1

# Изолированный FP benchmark: 8с warmup с Heat=.72, ночь/дождь/ПНВ, затем 30с метрик:
.\verify.ps1 -Mode custom -Scenario "graphics_fps" -Visual -SkipBuild -Duration 30 -TimeScale 1 -Seed 1337

# AO on/off на замороженном кадре, 10 PNG до метрик, затем 30с движения камеры:
.\verify.ps1 -Mode custom -Scenario "graphics_motion" -Visual -SkipBuild -Duration 30 -TimeScale 1 -Seed 1337

# Полный визуальный аудит всего UI (24 скриншота в qa_screens\, 1280x720 + 1024x600):
.\verify.ps1 -Mode custom -Scenario "ui_qa_audit" -Visual -Deploy -TimeoutSec 180
```

### Полный список сценариев `TestLabConfig`
- **Основные (`AllScenarios`, 20)**: `10v10`, `50v50`, `100v100`, `trenches`, `hills`, `buildings`, `cqb_room`, `trench_lab`, `missions_audit`, `wounded`, `cover`, `civilians`, `perfidy`, `pow_flow`, `realism_audit`, `anatomy_audio`, `v24_audit`, `v25_audit`, `optics_audit`, `stability`.
- **Дымовые (`SmokeScenarios`, 9)**: `10v10`, `cqb_room`, `civilians`, `perfidy`, `pow_flow`, `realism_audit`, `anatomy_audio`, `v24_audit`, `v25_audit`.
- **Сценарий `pow_flow`**: живая сквозная проверка цепочки «потребовать сдачи -> обыскать -> связать руки -> перевязать -> допросить (передача позиций врагов в `SquadIntelModel` и ATAK) -> вести за собой -> отправить в тыл».
- **Дополнительные (`ExtraScenarios`)**: `playtest`, `autopilot`, `playtest_cqb`, `playtest_trench`, `playtest_urban`, `vehicle_audit`, плюс визуальный `ui_qa_audit`.
- Визуальный `vehicle_audit` создаёт по одной машине каждого типа, проверяет модель, двигатель и реакцию на взрыв. `anatomy_audio` выходит из расстановки перед проверкой речи, затем снимает пустое и активное состояние рентгена в двух разрешениях.
- Визуальный `optics_audit` включает К-1 и отдельные кадры `bench_*` в 1280×720 без движения камеры. Для каждой допустимой пары коллиматора и оружия проверяется положение оптической оси. Кадр создаётся один раз для каждой комбинации корпуса и положения глаза. Сравнивайте центр яркой точки с краями чистого проёма, а не с границами всей модели.
- `[FRAME_TIMING]` в журнале Unity содержит число кадров, медиану и p95 в миллисекундах. Сравнивайте одинаковые сценарии, разрешения, длительность, скорость времени и seed.
- **CLI-флаги `DummyWar.exe`**: `--test-lab`, `--headless`, `--scenario=...`, `--seed=...`, `--timescale=0.5..8.0`, `--duration=8..14400`, `--screenshots`, `--output=...`, `--ram-limit-mb=...`.

---

## 4. Отчёты, профилирование спайков `>50 мс` и чистый релизный пакет

- **Локальный отчёт проверки (`check`/`build`/`unit`/`deploy`)**: `src\TestReports\latest_check.md` и `src\TestReports\latest_check.json` (gitignored).
- **Отчёт живого `AI_TEST_LAB` (вне папки игры!)**: `src\TestReports\LiveResults\report.md`, `report.json`, `unity_test.log` + логи мода в `BepInEx\LogOutput.log`. Включает таблицу **Utility AI Diversity** (энтропия Шеннона `%`, `switches/min/bot`, топ-4 намерения), статистику `POW Flow` и лог кадров **`> 50 мс` с причиной** (`[FRAME_SPIKE]`: GC, Dismember, MeshDeform, WavDecode, NavPathBurst и др.).
- **Чистая сборка релизного ZIP-пакета (без `TestLabResults`, `qa_screens`, `.bak`, `.pdb`)**:
  ```powershell
  powershell -ExecutionPolicy Bypass -File ..\tools\build_release_package.ps1
  # Артефакт: D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\Release\DummyWarMod_v2.5.1_Release.zip + RELEASE_MANIFEST.json
  ```
- **Добавление нового юнит-теста**:
  1. Реализуй тестовый метод в подходящем файле `src\DummyWarMod.Tests\Tests.<Topic>.cs`.
  2. Зарегистрируй вызов `Run("Название теста", ...)` в `src\DummyWarMod.Tests\Program.cs`.
  3. Проверь через `.\verify.ps1 -Mode unit`.

---

## 5. Сборка нативного Rust-модуля (`DummyWarNative/`)

Требуется только при правке `src\DummyWarNative\src\lib.rs`:
```powershell
cd D:\Games\DummyWar_Alpha_0.0.5_Hotfix1\src\DummyWarNative
cargo build --release
# Артефакт: target\release\dummywar_native.dll
# Установка в игру (при выключенной игре): .\verify.ps1 -Mode deploy -IncludeNative
```
Если `dummywar_native.dll` не собрана или отсутствует, мод безопасно работает на C#-fallback.
