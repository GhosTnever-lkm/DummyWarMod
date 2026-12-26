# Hit presentation (`feat/hits`)

This pass changes physics/presentation, **not damage, anatomy, armour durability,
penetration, weapon statistics or balance**. It extends the existing penetration,
local-flinch and material-VFX paths rather than registering another update system.

## Body and armour

- The existing terminal pipeline now transfers the **vector** `m (v_in - v_out)`
  to the struck segment, including sideways reaction from an exit or ricochet.
  Stops, exits and legacy armour ricochets share that path.
- `AddForceAtPosition` supplies the physical angular impulse. The extra artificial
  angular impulse is removed on this path, including corpses; centre hits do not
  invent spin. Calibre/mass/speed are taken from the actual round, not a name list.
- The existing living reflex remains separate: bounded by the existing region
  angles and armour/backface response. Small momentum reduces the visual kick;
  zero momentum produces no kick. Dead bodies receive no living reflex.
- Refreshing a fixed-array flinch slot updates its cap, stiffness and damping,
  without changing its reference posture. Existing 48/32 slot limits stay.

## Surfaces and vehicles

- Body colliders keep the existing blood/body effects, without masonry dust.
- Unnamed vehicle hulls fall back to metal VFX; explicitly classified glass,
  wood and sheet metal retain their material. This fallback is visual only.
- Brick has warm dust/chips, plaster has pale dust and fewer chips, concrete
  remains grey. Thin panels have fewer sparks and no heavy-armour flare.
- The same vanilla pooled particle systems, clods, sparks and flares are reused.
  No mesh, material, renderer, light, texture, GameObject or per-frame list is added.
- Counts never exceed the old near burst. At >24 m and >55 m they decrease;
  distant lifetimes shorten. The existing governor particle scale is now honoured.
  Camera distance, per-second safety ceiling and headless guard remain.
- The bounded material cache stores collider identity to reject reused instance IDs,
  and is preallocated to its 1024-entry ceiling.

## Offline proof and limits

Seven new standalone tests cover vector conservation, invalid inputs, calibre/region
reflex, armour, material budgets, flesh/vehicle ownership and this worktree's runtime
wiring. Run from the worktree:

```powershell
dotnet run --project DummyWarMod.Tests\DummyWarMod.Tests.csproj -c Release
dotnet build DummyWarMod\DummyWarMod.csproj -c Release -p:DeployToGame=false
```

Acquire the shared `..\models_build.lock` before each build/test while parallel
streams are active. Ordinary builds never deploy.

Additional persistent triangles / renderers / draw calls: **0 / 0 / 0** by source
audit. Existing total draw calls and frame-time percentiles require a live Unity run.
Particle count is a count of emission requests, not a GPU draw-call measurement.
Offline schematic pictures are not Unity screenshots. Actual animation, collider
routing, shader appearance, stripped-API behaviour and no-FPS-loss on Intel UHD
must still be checked live in `cqb_room`, `10v10` and smoke after permission.
