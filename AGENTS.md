# DummyWar: карта проекта для ИИ

Мод для DummyWar (BepInEx + Harmony, C# netstandard2.1) и нативный Rust-модуль.

## Где что
- `DummyWarMod/Simulation/` - чистая логика без UnityEngine, покрыта тестами
- `DummyWarMod/Tactics/` - рантайм боя, анатомии и техники в Unity
- `DummyWarMod/Weapons|Maps|UI|Audio|Civilians|Optimization|TestLab/` - по названию
- `DummyWarMod/Plugin.cs` - точка входа, `ModConfig.cs` - настройки
- `DummyWarMod.Tests/` - `Program.cs` (запуск и список тестов), `Tests.*.cs` (тела по темам)
- `DummyWarNative/` - Rust (dummywar_native.dll)
- `AREAS.md` - правила и владельцы файлов при работе роя агентов

## Команды (из src)
- Тесты: `dotnet run --project DummyWarMod.Tests\DummyWarMod.Tests.csproj -c Release`
- Сборка: `dotnet build DummyWarMod\DummyWarMod.csproj -c Release` (копирует DLL в папку игры)

## Правила
- Работать в этой папке, а не в копиях из `.gemini\antigravity\scratch`
- Новый тест: тело в подходящий `Tests.*.cs`, вызов `Run(...)` в `Program.cs`
- Некоторые тесты читают исходники мода по путям: при переносе файлов обновлять тесты