# Ограничения движка, рефлексия и безопасность (`docs/ENGINE_CONSTRAINTS.md`)

> **Когда читать**: перед любыми правками Unity-рантайма (`Tactics/`, `UI/`, `Weapons/`, `Optimization/`, `Maps/`, `Audio/`, `TestLab/`), Harmony-патчами, шейдерами, рендером или работой с рефлексией.

---

## 1. Среда исполнения и профиль железа

- **Игра**: *DummyWar Alpha 0.0.5 Hotfix1* (Smilling Snaill Studios)
- **Движок**: Unity `2022.3.22f1` (Mono 6.13 x64, `MonoBleedingEdge`, DirectX 11, Built-in Render Pipeline, **ColorSpace = Linear**)
- **Загрузчик**: `BepInEx 5.4.23.6` (Windows x64: `winhttp.dll`, `doorstop_config.ini`, `BepInEx\core\*`)
- **Unstripped corlib**: `doorstop_config.ini` задаёт `dll_search_path_override = BepInEx\unstripped_corlib`. Внутри лежат Windows-совместимые Mono 6.13 DLL Unity 2022.3.22 (`kernel32=True`, `System.Native=False`). **Никогда не заменяй их Linux-сборками или версиями от Unity 2020!**
- **Целевая машина**: Intel Core i3-1315U, Intel UHD Graphics, **8 ГБ ОЗУ**.
  - **СТРОГО ОДНА** копия `DummyWar.exe` одновременно — всегда используй замок `src\game.lock` при живых прогонах.
  - Избегай per-frame аллокаций в `Update`/`FixedUpdate`/`OnGUI`; используй пулы, `NonAlloc`-вызовы и кеши.

---

## 2. Вырезанные модули и API Unity (Managed Code Stripping!)

`DummyWar_Data\Managed\UnityEngine.*.dll` и `mscorlib.dll` сильно обрезаны. **Вызов вырезанного метода приведёт к `MissingMethodException` / `TypeLoadException` в рантайме (часто не ловится при сборке, если не проверен регрессионными тестами!).**

### Отсутствующие модули
- Нет `UnityEngine.ScreenCaptureModule.dll` и `UnityEngine.ImageConversionModule.dll` -> для захвата PNG используй `TestLab\PngWriter.cs` (`Texture2D.ReadPixels` + `GetPixels32` + `DeflateStream`).

### Запрещённые API -> проверенные безопасные замены

| Запрещено (вырезано) | Безопасная замена в DummyWarMod |
| :--- | :--- |
| `Mathf.Deg2Rad`, `Mathf.Rad2Deg`, `Mathf.PI` | Константы `0.0174532925f`, `57.2957795f`, `3.14159265f` |
| `Transform.root` | Цикл `while (t.parent != null) t = t.parent;` |
| `ParticleSystem.isPlaying` | Вызывать `ps.Play(true)` / `ps.Stop(...)` напрямую |
| `NavMesh.AllAreas` | Литерал `-1` |
| `Application.logMessageReceived` | `BepInEx.Logging.Logger.Listeners` + Harmony на `Debug.LogError/LogException` |
| `UnityEngine.Random.InitState` | Harmony-подмена `UnityEngine.Random` через `TestLabConfig.SeededRng` |
| `WaitForFixedUpdate()` | Ожидание смены `Time.fixedTime` в корутине |
| `AudioSource.PlayDelayed` / `Pause` / `UnPause` / `bypassListenerEffects` / `reverbZoneMix` / `bypassReverbZones` / `bypassEffects` | Собственный таймер `PendingPlayAt` в `Update` (`TacticalAcousticsEngine`); на паузе/меню — `Stop()` + освобождение слота |
| `AudioReverbFilter`, `AudioReverbPreset`, `AudioReverbZone`, `AudioEchoFilter`, `AudioHighPassFilter`, `OnAudioFilterRead` | Вырезаны из `UnityEngine.AudioModule.dll`! Используй `TacticalAcousticsEngine` (мульти-отводные хвосты 6 сред + лучевое эхо стен + приоритетный bus-лимитер на пуле `AudioSource` + `AudioLowPassFilter`) |
| `AudioLowPassFilter.get_cutoffFrequency` | Хранить последнее заданное значение в поле |
| `Material.GetVector` | Пересчитывать вектор и вызывать `SetVector` |
| `RenderTexture.format` (геттер) | Создавать `new RenderTexture(w, h, depth, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)` |
| `Camera.get_allowMSAA` / `WorldToViewportPoint` (в частных кейсах) | Не читать `allowMSAA`; в 3D-студии используется чистая проекция через `InverseTransformPoint` |
| `Mesh.GetUVs(int, List<Vector2/3>)` | Перегрузка `Mesh.GetUVs(int, List<Vector4>)` |
| `GetComponentInChildren<T>(bool)` (некоторые перегрузки в UI) | `GetComponentInChildren<T>()` или `GetComponentsInChildren<T>(true)` |
| `ScrollRect.Visibility` | `ScrollRect.ScrollbarVisibility` |
| `QualitySettings.globalTextureMipmapLimit`, `antiAliasing`, `anisotropicFiltering`, `softParticles`, `shadows`, `shadowResolution` | Доступны: `pixelLightCount`, `shadowCascades`, `shadowDistance`, `lodBias`, `vSyncCount`, `Light.shadows` |
| `RenderSettings.set_fogDensity`, `set_fogStartDistance`, `set_fogEndDistance`, `set_fogMode`, `get_skybox`, `set_sun` | Безопасны: `fog`, `fogColor`, `ambientMode`, `ambientIntensity`, `ambientLight`, `set_skybox` |
| `GUILayout.*`, `GUIStyle.wordWrap/hover/active` | `UnityEngine.UI` (`TacticalTheme` / `UIKit`) или чистый `GUI.DrawTexture`/`GUI.Label` через `TacticalTheme.DrawHudPanel/Chip/Bar` |
| `Resources.UnloadUnusedAssets`, `MonoBehaviour.StopAllCoroutines`, `Physics.defaultSolverIterations`, `SystemInfo.graphicsDeviceType` | Не вызывать; для PhysX использовать `Rigidbody.solverIterations` / `solverVelocityIterations` |

---

## 3. Ловушки ванильной игры и рендера

1. **`ArenaTarget.IDriver`**: если `Target.Driver != null`, `ArenaTarget.FixedUpdate()` делает ранний `return` и **отключает прямохождение/баланс рэгдолла**. Кастомные агенты (`CivilianAgent` и др.) обязаны держать `Target.Driver = null` и писать `Target.Orders` в `FixedUpdate()`.
2. **Плоская иерархия `RagdollBody`**: все 15 частей (`Pelvis`, `Chest`, `Head`, `Thighs`, `Shins`, `Feet`, `UpperArms`, `Forearms`, `Hands`) — прямые сиблинги, а не вложенное дерево костей.
3. **`ReconstructionDemo.ShotFired`**: экземплярное событие, а не статическое — подписывайся/патчи `CombatBrain.HearShot`.
4. **Не мутировать общие ассеты**: `WeaponCatalog.All`, `RifleKit`, материалы и меши делятся между всеми бойцами. Всегда клонируй на экземпляр и освобождай в `OnDestroy()`.
5. **Linear ColorSpace + RenderTexture**:
   - Для 3D-студий/камер в RT всегда используй `RenderTextureReadWrite.sRGB`.
   - `RenderSettings.ambientLight` в `Linear` намного ярче в sRGB; в изолированной студии (`StudioLayer = 30`) используй `StudioCameraLightingHook` (`OnPreRender`/`OnPostRender`) и отключай `_METALLICGLOSSMAP` / ограничивай `_Metallic <= 0.14f` на клонах, иначе металл без ReflectionProbe уходит в чёрный.
   - Для примитивов в 3D-студии используй кешированные `Resources.GetBuiltinResource<Mesh>("Cube.fbx" / "Cylinder.fbx" / "Sphere.fbx" / "Capsule.fbx")` вместо `GameObject.CreatePrimitive` (быстрее и надёжнее без создания/удаления коллайдеров).
6. **Слои физики и изоляция**:
   - `AnatomyLayer = 29`: дочерние `isTrigger = true` зоны органов/сосудов/костей, полная изоляция коллизий `Physics.IgnoreLayerCollision(29, 0..31, true)`.
   - `StudioLayer = 30`: изолированная 3D-студия `OperatorPreviewStudio` на `y = -450`, полностью выключается при закрытом редакторе (`0` GPU/CPU в бою).
7. **Сквозная баллистика и `MeshCollider`**: односторонние меши не ловят backface-лучи — точка выхода считается аналитически по OBB/сфере/капсуле или встречным frontface-лучом `-outDir`.
8. **Модульный `RenderScaleSystem`**: никогда не меняй `mainCam.targetTexture` внутри `OnPreCull` (в DX11 это даёт чёрный экран) — рендер идёт через пару `driverCam`/`restorerCam` + `ScreenSpaceOverlay Canvas`.

---

## 4. Дисциплина рефлексии и обработки ошибок

- **Ноль пустых `catch {}`**: проверяется статическим юнит-тестом (`Tests.EquipmentQa.cs`). Все перехваты логируй через `ModDiagnostics.LogCaught("Context.Method", ex)`.
- **Кешируй всю рефлексию**: никаких `AccessTools.Field`/`Method` или `GetType().GetField()` в `Update`/`FixedUpdate` — добавляй привязки в `Tactics/TacticalReflectionCache.cs` (`FieldRefAccess` / открытые делегаты) и регистрируй их в `Diagnostics/ModDiagnostics.cs` (`ValidateStartupReflection`, разделение `Critical` vs `Optional`).
- **Кодировка**: все `.cs`, `.md`, `.json`, `.ps1`, `.csproj` сохранять строго в **UTF-8 без BOM**.
- **Гварды HUD и ввода**:
  - Все IMGUI `OnGUI()` обязаны начинаться с проверки `Event.current.type == EventType.Repaint` и скрываться при `GameMenu.Blocking || ModUI.IsAnyWindowOpen || OperatorLoadoutUI.IsOpen`.
  - Клавиатурный ввод обязан проверять `!SandboxEditor.Typing` и корректно потреблять `Escape` через `ModUI.ConsumeEscapeThisFrame()`.
