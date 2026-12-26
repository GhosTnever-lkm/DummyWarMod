# Graphics Overhaul — проверенный walkthrough (2026-12-26)

## Готово

Все пять разделов подключены: чистые evaluators и освещение; quarter-res R8 SSAO/Micro-Bloom и One-Shot sky reflections; объёмные фонари/HDR ЛЦУ/пыль/угольки/ореол; player-only микронормаль/накал/дымок, периферийный визор, Gen-3 маска/зерно и тяжёлые воздушные следы; bootstrap, прогрев, две панели UI и тесты. Девять `[Hotkeys]` сохранены. Параметры и владение ресурсами: [docs/GRAPHICS_OVERHAUL.md](docs/GRAPHICS_OVERHAUL.md).

До работы: **220** тестов. После разделов 1–5: 223/224/225/226/227; после temporal/crowd проверок — **228/228 PASS**, сборка 0 warnings / 0 errors. Логи `TestReports/graphics_section1.log` … `graphics_section5.log`, `graphics_final_cache.log`.

Финальный DLL установлен и проверен собственными CQB×2, 10v10×2, FP on/off×2, moving-camera QA и **smoke 9/9**. Это не результаты предыдущего кандидата. Заключительный safe-check после документации (`TestReports/graphics_final_verified.log`): 228/228 PASS, built SHA равен installed SHA ниже; DLL-код после живого блока не менялся.

## DLL, настройки и методика

- Старый установленный DLL: `91FF2B3E3C61FB61E85E32C9ABC19249DABD6FF111793A455E25D65D5DAA2784`.
- **Финальный установленный DLL**: `42FDB45441270B6EFE0B86EACA4C5E28998A9461EE3DA97F37E0103124D7906C`.
- Intel UHD / i3-1315U / 8 GB, Unity 2022.3.22f1, DX11. Фактически **3D 1024×480, UI/backbuffer 1280×600**, Scale3D=.8. Номинальные 960×540 Visual-раннера переопределены сохранённым fullscreen; это не тест 960×540 и не Full HD.
- Seed=1337, TimeScale=1, 30с измерений, исходные ShadowMode=0/LightingMode=0. До: старый DLL, mode3. После: финальный DLL, mode4 и три новых тумблера=true. CQB/10v10 — обзорные сценарии штатного TestLab с HUD редактора; боевая симуляция идёт, живые/погибшие фиксируются в report.json. FP проверен отдельно.
- Между тяжёлыми запусками пауза **60с**; 10v10 old/new и FP on/off чередуются. Не запускались две игры, чужие процессы не завершались.
- ACPI температура недоступна (Access denied). В integrity.json есть до/после ProcessorFrequency=1050 и PercentProcessorPerformance; nominalClock=1200 не является измерением turbo. Это граничные пробы, а не температурный/частотный trace всего боя.

Артефакты всех итераций сохранены в `TestReports/GraphicsOverhaul/`; далее папки указаны относительно этого каталога. Каждый запуск имеет report.json/md, BepInEx.log, unity_test.log, runner.log, screenshots и integrity.json. Полный свод всех итераций: `benchmark_ledger.json`.

## CQB: финальный DLL против исходного

| DLL / папка | FPS avg | 1% low | median ms | p95 ms |
|---|---:|---:|---:|---:|
| old — before_cqb_room_20261226_013628 | 52.5 | 28.9 | 17.49 | 24.23 |
| old — before_cqb_room_20261226_015422 | 53.1 | 31.4 | 17.77 | 23.25 |
| **final — after_cqb_room_release1_20261226_041011** | **51.3** | **33.8** | **18.72** | **21.95** |
| **final — after_cqb_room_release2_20261226_041619** | **50.4** | **34.5** | **19.06** | **22.49** |

Худшая разница относительно лучшего old: **−2.7 FPS**, в бюджете ≤4. Среднее время финальных кадров 19.50/19.83мс. AO отображалась 1577/1581 и 1550/1556 кадров камеры (**>99.6%**); 278/277 пересчётов. Счётчики AO включают подготовку/жизнь камеры, не только окно FPS.

## 10v10: свежие чередующиеся old/new

| Порядок / папка | FPS avg | 1% low | median ms | p95 ms |
|---|---:|---:|---:|---:|
| old1 — before_10v10_release_old1_20261226_041214 | 45.9 | 28.6 | 21.05 | 26.22 |
| **new1 — after_10v10_release_new1_20261226_041416** | **47.3** | **30.0** | **19.93** | **25.80** |
| old2 — before_10v10_release_old2_20261226_041822 | 47.2 | 31.6 | 20.12 | 25.97 |
| **new2 — after_10v10_release_new2_20261226_042025** | **47.2** | **30.9** | **19.72** | **26.82** |

Парные различия +1.4/0.0 FPS не объявляются доказанным ускорением. Даже относительно ранее измеренного лучшего cooled-old **50.1** (before_10v10_crowd_old2_20261226_033705) минимум final47.2 даёт **−2.9 FPS**, в бюджете. Все ошибки/исключения — 0.

**Важно: AO в 20-бойцовом 10v10 выключена** (4 стартовых отображения из 1455/1457, 3 пересчёта). Micro-Bloom и остальные эффекты продолжают работать. Это согласованная адаптация SSAO, а не обещание постоянной AO в массовом бою.

## Отдельный first-person и движение камеры

Один final DLL, seed1337, 2v2, настоящий HK416, Heat удерживается .72; ночь/дождь/фонарь/лазер/ПНВ, 8с warmup, затем 30с метрик. Off отключает три новых тумблера; mode4 одинаков в обеих группах.

| Папка | FPS avg | 1% low | median ms | p95 ms |
|---|---:|---:|---:|---:|
| after_graphics_fps_release_on1_20261226_042516 | 59.2 | 55.5 | 16.67 | 16.85 |
| after_graphics_fps_release_off1_20261226_042725 | 59.0 | 57.3 | 16.67 | 16.82 |
| after_graphics_fps_release_on2_20261226_042934 | 58.7 | 57.5 | 16.67 | 16.86 |
| after_graphics_fps_release_off2_20261226_043142 | 58.9 | 57.5 | 16.67 | 16.81 |
| after_graphics_motion_release_motion_20261226_043350 | 59.2 | 57.4 | 16.67 | 16.87 |

Цена тумблеров в паре от −0.2 до +0.2 FPS в пределах шума этого **60-FPS-capped** теста; это не доказательство нулевой стоимости в любой сцене. В motion AO 2824/2827 кадров, 574 пересчёта; screenshots снимаются до метрик. Просмотрены frozen-camera AO on/off и 10 кадров поворота камеры: явных шлейфов/скачков экспозиции в этой последовательности нет. Без reprojection история всё ещё может отставать до 50мс в движении / 100мс стоя; произвольный быстрый pan не объявляется идеальным.

## Smoke и реальные кадры

`smoke_cqb_room_release_final_20261226_043610`: **9/9 PASS**, 0 errors / 0 exceptions: 10v10, cqb_room, civilians, perfidy, pow_flow, realism_audit, anatomy_audio, v24_audit, v25_audit. Duration18, TimeScale2.5, headless; smoke-FPS не смешивается с DX11-бенчмарком.

`after_graphics_audit_final_release_20261226_040810`: PASS; **22 clones / 22 normals / 22 emission-capable, originalMaterialsRestored=True**. Реально просмотрены сумеречный first-person, ночной дождевой визор, конус сбоку, Gen-3 маска/зерно и обзорные CQB/10v10. Соосные cone on/off равны пиксельно; сбоку остаётся мягкая дымка (max RGB delta11/9/6), настоящий световой SpotLight не убран.

В папках соответствующих запусков лежат оригинальные PNG и JPEG. Для просмотра переданы `after_cqb_room_final.jpg`, `after_10v10_final.jpg`, `after_first_person_dusk.jpg`, `after_night_rain_visor.jpg`, `after_volume_side.jpg`, `after_nvg.jpg`, `after_ssao_on_off.jpg` (верх AO on, низ off), `after_motion_sheet_final.jpg` (слева направо, сверху вниз). Исходные before-кадры сохранены отдельно.

## Изменения относительно плана и ограничения

1. **По решению Азиза менялся только SSAO**: crowd55/50 →18/16, cached10/20Гц вместо пересчёта каждый кадр; depth остаётся каждый активный кадр, composite каждый кадр. EmergencyLow сразу, EMA28.5мс/.75с и возврат22.5мс/3с сохранены. При cut история сбрасывается.
2. Stripped Unity: Legacy Additive отсутствует → Particles/Standard Surface с One/One и RGB+alpha falloff; Mesh.SetColors вместо colors32 setter; RawImage вместо вырезанного GUI.DrawTextureWithTexCoords; необязательные boxProjection/near/far probe не используются. Требуемые sky-only128/IndividualFaces/ViaScripting работают.
3. Конус имеет view-angle fade до нуля вдоль оси, полон сбоку: исправление требования «без плоских кругов», не вырезание эффекта.
4. CombatSandbox/Rifle finish не имеет normal/emission properties: только временный player clone использует Standard. Общие color/gloss/metallic сохранены, но процедурный camo/wear временно заменён стандартным PBR. Оригинальные shared assets и ссылки возвращаются полностью.
5. Другие эффекты ради FPS не сокращались. Отдельный shader/runtime audit не заменял просмотра кадров. Результаты относятся к указанному разрешению, seed, длительности и ноутбуку.

## Неудачные итерации сохранены, а не спрятаны

- Первая full-AO сборка 2D7E: CQB15.4, отсутствующий additive shader; после compatibility1B6D CQB43.1 / 10v10 36.3 — бюджет не выполнен.
- Config-only на одном 1B6D: mode2+on55.4, mode4+off46.2, mode2+off55.2, повтор mode4+off46.1. Это указало на SSAO, но не измеряло весь first-person.
- Исходный old10v10 **11.8 FPS** был выбросом: не объявлен «трёхкратным приростом». Повтор old42.3, позже cooled48.0–50.1; все папки/логи сохранены.
- Cached/refresh-only-depth E8B8: CQB54.3 / **22.2** /55.5; версия отброшена в пользу постоянного depth. Азиз сообщил, что ноутбук стоял неудачно и грелся, затем переставил: это правдоподобная, но не доказанная причина выброса22.2. Датчика температуры нет.
- Stable-depth1633: CQB51.2/50.4 прошёл, но 10v10 new39.4/39.0 против old49.8/49.0 провалил бюджет; mode3+all-on46.8 изолировал AO. После этого согласованно введён crowd18/16.
- Кандидат94F34F17 прошёл бюджет и собственный smoke, но соосный конус давал многоугольный диск; он не выдан за final. Исправление view fade и общий FieldRef-cache QA вошли в финальный42FDB454, который прошёл собственный полный блок выше.

## Побайтовое восстановление и сохранность работы

После каждого запуска, включая неудачные, wrapper восстанавливает все три cfg через finally и проверяет SHA-256:

| Файл | Оригинальный и итоговый SHA-256 |
|---|---|
| com.dummywar.ultimatemod.cfg | 28BEDE67A85CD286CEBD4E5EE2D2C51728078BDDE9DFCC189249B0060C94F7FE |
| BepInEx.cfg | 8443D78F427027C263511CF66EEC454DDF96DEE397D042B4F8E00673D3653719 |
| DummyWarMod_Operator.cfg | 9872C4AA5401A7F080E347400D933AFBFA98ED2E62583A2F32FA012BB53BCD36 |

**В сохранённом cfg остаётся исходный mode3**, намеренно: требование byte-identical важнее принудительной миграции. Чтобы использовать новый пакет в обычной игре, выбрать Пресет1 «Баланс» (mode4 + три тумблера), либо включить вручную. Старый DLL и src/config backup в `backups/2026-12-26_before_graphics` не менялись.

Локальное сохранение Git выполняется последним шагом на feat/campaign без push, через отдельный index: сначала исходная работа из backup, затем graphics. Проверка ключей/крупных бинарников/логов и manifests — `TestReports/GraphicsOverhaul/commit_audit.json`, итоговые хеши коммитов и равенство рабочих/backup-байтов — `commit_result.json`. `qa_screens/mass_39_weapon_audit.txt` оставляется незакоммиченным и не удаляется как generated log; игнорируемые bin/obj/TestReports/game.lock не добавляются, .gitignore не меняется.
