using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Base class integrating our converted textured DWM2 vehicle models directly into
    /// DummyWar's native CombatSandbox.Demo.Vehicle architecture:
    ///   - Bottom "Техника" spawn tab (Alpha &amp; Bravo)
    ///   - Real E boarding prompt &amp; F1/F2/F3..F8 seat switching
    ///   - Real GunMount turret/cradle/gun rotation, recoil, reload &amp; ammo
    ///   - Real GunnerSight optics/TV/thermal zoom &amp; turret indicator
    ///   - Real WheelCollider / tracked driving physics, engine audio, trails &amp; AI crew orders panel
    /// </summary>
    public abstract class NativeCustomVehicleBase : Vehicle
    {
        protected abstract VehicleTypeId TypeId { get; }
        protected abstract string DisplayName { get; }
        protected abstract float HullHalfWidth { get; }
        protected abstract float HullHeight { get; }
        protected abstract float HullHalfLength { get; }
        protected abstract float GroundClearance { get; }

        protected abstract WeaponDef BuildWeaponDef();
        protected abstract Vehicle.Spec BuildSpec(Vector3 turretPivot, Vector3 gunPivot, Vector3 muzzleOffset);
        protected abstract Place[] BuildPlaces(Vector3 turretPivot);

        protected override void Describe()
        {
            ExternalVehicleMeshLoader.VehicleModelBundle bundle = ExternalVehicleMeshLoader.TryLoadBundle(TypeId);
            Vector3 tPivot = (bundle != null && bundle.HasMeta) ? bundle.TurretPivot : new Vector3(0f, 1.5f, 0.0f);
            Vector3 gPivot = (bundle != null && bundle.HasMeta) ? bundle.GunPivot : new Vector3(0f, 0.28f, 1.0f);
            Vector3 muzzle = (bundle != null && bundle.HasMeta) ? bundle.MuzzleOffset : new Vector3(0f, 0f, 2.2f);

            spec = BuildSpec(tPivot, gPivot, muzzle);
            places = BuildPlaces(tPivot);

            WeaponDef wdef = BuildWeaponDef();
            int gunnerSeat = Math.Min(1, places.Length - 1);
            FitDriver();
            VehicleDriveTuning drive = VehicleDriveTuning.For(TypeId);
            gun = new GunMount(this, gunnerSeat, tPivot, wdef)
            {
                MaxTraverse = 180f,
                MinPitch = -10f,
                MaxPitch = TypeId == VehicleTypeId.Tank_T72B3 ? 16f : 32f,
                GunLocal = gPivot,
                Muzzle = muzzle,
                Port = new Vector3(0.25f, 0.05f, 0.1f),
                GripL = new Vector3(-0.22f, -0.15f, -0.35f),
                GripR = new Vector3(0.22f, -0.15f, -0.35f),
                GripsElevate = false,
                SeatTurn = 1f,
                Inertia = drive.TurretInertia,
                Laying = drive.TurretLaying,
                Damping = drive.TurretDamping,
                Casings = TypeId != VehicleTypeId.Tank_T72B3
            };
        }

        // The game divides by SteerInertia: left at zero, steering and wheel torque turn into NaN and nothing moves.
        private void FitDriver()
        {
            VehicleDriveTuning drive = VehicleDriveTuning.For(TypeId);
            spec.SteerInertia = drive.SteerInertia;
            spec.SteerArms = drive.SteerArms;
            spec.MaxSteer = drive.MaxSteer;
            spec.SteerRatio = spec.Tracked ? 1f : 4f;
            spec.SteerAxis = spec.Tracked ? Vector3.up : new Vector3(0f, 0.5f, -0.866f);
            spec.SteerPivot = places[0].Pelvis + new Vector3(0f, 0.20f, 0.37f);
            spec.GripL = spec.SteerPivot + new Vector3(-0.18f, 0f, 0f);
            spec.GripR = spec.SteerPivot + new Vector3(0.18f, 0f, 0f);
            if (!spec.Tracked) return;
            // Tracked hulls pivot about their middle: the rear stations steer against the front ones.
            for (int i = 0; i < spec.Wheels.Length; i++)
                spec.Wheels[i].Steer = spec.Wheels[i].At.z / spec.Wheels[0].At.z;
        }

        protected override void Colliders()
        {
            BoxCollider hull = gameObject.AddComponent<BoxCollider>();
            float bodyH = Mathf.Max(0.8f, HullHeight - GroundClearance);
            hull.center = new Vector3(0f, GroundClearance + bodyH * 0.5f, 0f);
            hull.size = new Vector3(HullHalfWidth * 2f, bodyH, HullHalfLength * 2f);
            colliders.Add(hull);
        }

        protected override void Model(out Transform[] wheelModels, out Transform steering)
        {
            steering = null;
            int wCount = (spec.Wheels != null) ? spec.Wheels.Length : 0;
            wheelModels = new Transform[wCount];

            Transform modelRoot = new GameObject("Model").transform;
            modelRoot.SetParent(transform, false);

            Transform[] wheelTransforms = null;
            ExternalVehicleMeshLoader.VehicleModelBundle bundle = ExternalVehicleMeshLoader.TryLoadBundle(TypeId);
            if (bundle != null && bundle.Hull != null && bundle.Hull.Length > 0)
            {
                // Wheels stay ours (spin/spring/steer in VehicleModelRig); wheelModels stays empty so the
                // game never moves the mesh wheels to physics positions that do not match the model.
                ExternalVehicleMeshLoader.InstantiateHull(bundle, modelRoot, out wheelTransforms);
            }
            else
            {
                GameObject fallback = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fallback.name = "FallbackHull";
                fallback.transform.SetParent(modelRoot, false);
                fallback.transform.localPosition = new Vector3(0f, HullHeight * 0.5f, 0f);
                fallback.transform.localScale = new Vector3(HullHalfWidth * 1.9f, HullHeight * 0.7f, HullHalfLength * 1.9f);
                Collider fc = fallback.GetComponent<Collider>();
                if (fc != null) Destroy(fc);
            }

            if (gun != null)
            {
                gun.Build(modelRoot); // returns the gun, not the turret
                Transform turretTr = gun.Turret;
                if (turretTr != null && bundle != null)
                {
                    if (bundle.Turret != null && bundle.Turret.Length > 0)
                    {
                        ExternalVehicleMeshLoader.InstantiateParts(bundle.Turret, turretTr, "TurretMesh");
                    }
                    else if (TypeId == VehicleTypeId.ArmoredCar_TigrM)
                    {
                        BuildTigrRoofMount(turretTr);
                    }

                    if (gun.Gun != null)
                    {
                        if (bundle.Gun != null && bundle.Gun.Length > 0)
                        {
                            ExternalVehicleMeshLoader.InstantiateGun(bundle, gun.Gun);
                        }
                        else if (TypeId == VehicleTypeId.ArmoredCar_TigrM)
                        {
                            BuildTigrKordBarrel(gun.Gun, bundle.HasMeta ? bundle.MuzzleOffset.z : 1.45f);
                        }
                    }
                }
            }

            if (bundle != null && bundle.Hull != null && bundle.Hull.Length > 0)
                VehicleModelRig.Attach(gameObject, wheelTransforms, bundle, spec.Tracked, this, true);
        }

        // Shared across every Tigr: one detailed mesh per material instead of new primitives and
        // new materials per spawn (the old Paint() calls leaked two materials per vehicle).
        private static Material tigrArmor, kordMetal;

        private static void BuildTigrRoofMount(Transform turretTr)
        {
            if (tigrArmor == null)
            {
                tigrArmor = Paint("TigrRoofArmor", new Color(0.24f, 0.25f, 0.21f), 0.18f, 0.10f);
                tigrArmor.hideFlags = HideFlags.HideAndDontSave;
            }
            AddSharedPart(turretTr, "RoofMount", ExternalVehicleMeshLoader.TigrRoofMountMesh(), tigrArmor);
        }

        private static void BuildTigrKordBarrel(Transform gunTr, float muzzleZ)
        {
            if (kordMetal == null)
            {
                kordMetal = Paint("TigrGunMetal", new Color(0.16f, 0.16f, 0.17f), 0.25f, 0.15f);
                kordMetal.hideFlags = HideFlags.HideAndDontSave;
            }
            AddSharedPart(gunTr, "Kord", ExternalVehicleMeshLoader.KordMesh(muzzleZ), kordMetal);
        }

        private static void AddSharedPart(Transform parent, string name, Mesh mesh, Material material)
        {
            if (mesh == null) return;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        // Door is a point inside the hull by the exit; Stand is how far from it a man gets on and off.
        protected Place MakePlace(SeatRole role, Vector3 pelvis, Vector3 outDir, bool standing = false)
        {
            Vector3 door = outDir.z != 0f
                ? new Vector3(pelvis.x * 0.5f, 1f, outDir.z * (HullHalfLength - 0.5f))
                : new Vector3(outDir.x * (HullHalfWidth - 0.5f), 1f, Mathf.Clamp(pelvis.z, -1.4f, 1.4f));
            return new Place
            {
                Role = role,
                Pelvis = pelvis,
                FootL = pelvis + (standing ? new Vector3(-0.13f, -0.88f, 0.02f) : new Vector3(-0.12f, -0.56f, 0.50f)),
                FootR = pelvis + (standing ? new Vector3(0.13f, -0.88f, 0.02f) : new Vector3(0.12f, -0.56f, 0.50f)),
                HoldL = pelvis + new Vector3(-0.22f, 0.18f, 0.30f),
                HoldR = pelvis + new Vector3(0.22f, 0.18f, 0.30f),
                Side = 0,
                Stand = 1.15f,
                Lean = 5f,
                Standing = standing,
                Door = door,
                Out = outDir
            };
        }

        protected static Wheel[] MakeEightWheels(float radius, float width, float track, float[] zs)
        {
            var list = new List<Wheel>(zs.Length * 2);
            for (int i = 0; i < zs.Length; i++)
            {
                float steer = i == 0 ? 1f : (i == 1 ? 0.55f : 0f);
                list.Add(new Wheel { At = new Vector3(-track, radius, zs[i]), Radius = radius, Width = width, Steer = steer, Driven = true });
                list.Add(new Wheel { At = new Vector3(track, radius, zs[i]), Radius = radius, Width = width, Steer = steer, Driven = true });
            }
            return list.ToArray();
        }
    }

    public sealed class NativeT72B3Vehicle : NativeCustomVehicleBase
    {
        internal const string GunId = "2a46m5_125";

        protected override VehicleTypeId TypeId => VehicleTypeId.Tank_T72B3;
        protected override string DisplayName => "Т-72Б3";
        protected override float HullHalfWidth => 1.75f;
        protected override float HullHeight => 2.25f;
        protected override float HullHalfLength => 3.42f;
        protected override float GroundClearance => 0.42f;

        protected override WeaponDef BuildWeaponDef()
        {
            return new WeaponDef
            {
                Id = GunId,
                Name = "2А46М-5 (125 мм)",
                Caliber = "125mm HE-FS",
                MuzzleVelocity = 520f,
                BulletMass = 2.4f,
                Drag = 0.0008f,
                Rpm = 10f,
                Reload = 4.2f,
                Magazine = 22,
                Auto = false,
                Semi = true,
                Recoil = 2.8f,
                Dispersion = 0.14f,
                Mass = 1200f,
                Zero = 200f,
                TracerEvery = 1,
                Tracer = new Color(1f, 0.72f, 0.25f),
                Sound = GunSound.Sniper,
                Pitch = 0.42f,
                Loudness = 1.0f,
                Flash = 2.4f
            };
        }

        protected override Vehicle.Spec BuildSpec(Vector3 tPivot, Vector3 gPivot, Vector3 muzzle)
        {
            return new Vehicle.Spec
            {
                Name = "Т-72Б3",
                Mass = 22000f,
                CentreOfMass = new Vector3(0f, 0.78f, -0.05f),
                Wheels = MakeEightWheels(0.42f, 0.58f, 1.48f, new[] { 2.3f, 0.8f, -0.8f, -2.3f }),
                Suspension = 0.22f,
                Spring = 180000f,
                Damper = 26000f,
                WheelMass = 240f,
                Grip = 0.80f,
                Tracked = true,
                TrackWidth = 0.58f,
                PivotTorque = 118000f,
                MaxTorque = 26000f,
                ReverseTorque = 14000f,
                Power = 480000f,
                TopSpeed = 16.5f,
                ReverseTop = 4.8f,
                BrakeTorque = 9500f,
                EngineBrake = 1100f,
                MaxSteer = 20f,
                AntiRoll = 90000f,
                Drag = 3.5f,
                ThrottleLag = 1.8f,
                EngineCentre = new Vector3(0f, 1.0f, -1.9f),
                EngineSize = new Vector3(1.8f, 0.9f, 1.8f),
                EngineHealth = 420f,
                Armoured = true,
                ArmourEnergy = 130f,
                Hatches = new[] { tPivot + Vector3.up * 0.8f, new Vector3(0f, 1.45f, 1.9f) },
                EnginePitch = 0.58f,
                EngineLoudness = 0.95f,
                CameraOffset = new Vector3(0f, 3.1f, -9.2f)
            };
        }

        protected override Place[] BuildPlaces(Vector3 tPivot)
        {
            return new[]
            {
                MakePlace(SeatRole.Driver, new Vector3(0f, 1.15f, 1.95f), Vector3.left),
                MakePlace(SeatRole.Gunner, tPivot + new Vector3(-0.48f, 0.25f, 0.10f), Vector3.left),
                MakePlace(SeatRole.Holder, tPivot + new Vector3(0.48f, 0.30f, -0.05f), Vector3.right)
            };
        }
    }

    public sealed class NativeBtr82AVehicle : NativeCustomVehicleBase
    {
        protected override VehicleTypeId TypeId => VehicleTypeId.APC_BTR82A;
        protected override string DisplayName => "БТР-82А";
        protected override float HullHalfWidth => 1.45f;
        protected override float HullHeight => 2.45f;
        protected override float HullHalfLength => 3.82f;
        protected override float GroundClearance => 0.48f;

        protected override WeaponDef BuildWeaponDef()
        {
            return new WeaponDef
            {
                Id = "2a72_30mm",
                Name = "2А72 (30 мм)",
                Caliber = "30x165mm",
                MuzzleVelocity = 760f,
                BulletMass = 0.38f,
                Drag = 0.0010f,
                Rpm = 280f,
                Reload = 4.0f,
                Magazine = 150,
                Auto = true,
                Semi = true,
                Recoil = 0.55f,
                Dispersion = 0.28f,
                Mass = 220f,
                Zero = 150f,
                TracerEvery = 2,
                Tracer = new Color(1f, 0.65f, 0.22f),
                Sound = GunSound.Rifle,
                Pitch = 0.52f,
                Loudness = 0.95f,
                Flash = 1.6f
            };
        }

        protected override Vehicle.Spec BuildSpec(Vector3 tPivot, Vector3 gPivot, Vector3 muzzle)
        {
            return new Vehicle.Spec
            {
                Name = "БТР-82А",
                Mass = 12500f,
                CentreOfMass = new Vector3(0f, 0.85f, -0.10f),
                Wheels = MakeEightWheels(0.56f, 0.34f, 1.24f, new[] { 2.55f, 1.15f, -1.05f, -2.55f }),
                Suspension = 0.26f,
                Spring = 110000f,
                Damper = 16000f,
                WheelMass = 140f,
                Grip = 1.10f,
                Tracked = false,
                MaxTorque = 17500f,
                ReverseTorque = 9000f,
                Power = 260000f,
                TopSpeed = 22.0f,
                ReverseTop = 7.0f,
                BrakeTorque = 5400f,
                EngineBrake = 500f,
                MaxSteer = 28f,
                AntiRoll = 80000f,
                Drag = 2.5f,
                ThrottleLag = 1.4f,
                EngineCentre = new Vector3(0f, 1.1f, -2.6f),
                EngineSize = new Vector3(1.4f, 0.8f, 1.5f),
                EngineHealth = 280f,
                Armoured = true,
                ArmourEnergy = 9f,
                Hatches = new[] { tPivot + Vector3.up * 0.7f, new Vector3(-0.55f, 1.85f, 1.65f) },
                EnginePitch = 0.72f,
                EngineLoudness = 0.88f,
                CameraOffset = new Vector3(0f, 3.0f, -9.0f)
            };
        }

        protected override Place[] BuildPlaces(Vector3 tPivot)
        {
            return new[]
            {
                MakePlace(SeatRole.Driver, new Vector3(-0.52f, 1.25f, 1.85f), Vector3.left),
                MakePlace(SeatRole.Gunner, tPivot + new Vector3(0f, 0.22f, 0f), Vector3.right),
                MakePlace(SeatRole.Holder, new Vector3(0.52f, 1.25f, 1.85f), Vector3.right),
                MakePlace(SeatRole.Holder, new Vector3(-0.68f, 1.25f, -0.35f), Vector3.left),
                MakePlace(SeatRole.Holder, new Vector3(0.68f, 1.25f, -0.35f), Vector3.right),
                MakePlace(SeatRole.Holder, new Vector3(-0.68f, 1.25f, -1.25f), Vector3.left),
                MakePlace(SeatRole.Holder, new Vector3(0.68f, 1.25f, -1.25f), Vector3.right)
            };
        }
    }

    public sealed class NativeBmp2MVehicle : NativeCustomVehicleBase
    {
        protected override VehicleTypeId TypeId => VehicleTypeId.IFV_BMP2M;
        protected override string DisplayName => "БМП-2М";
        protected override float HullHalfWidth => 1.58f;
        protected override float HullHeight => 2.28f;
        protected override float HullHalfLength => 3.36f;
        protected override float GroundClearance => 0.40f;

        protected override WeaponDef BuildWeaponDef()
        {
            return new WeaponDef
            {
                Id = "2a42_30mm",
                Name = "2А42 (30 мм)",
                Caliber = "30x165mm",
                MuzzleVelocity = 780f,
                BulletMass = 0.38f,
                Drag = 0.0010f,
                Rpm = 330f,
                Reload = 3.8f,
                Magazine = 180,
                Auto = true,
                Semi = true,
                Recoil = 0.50f,
                Dispersion = 0.26f,
                Mass = 220f,
                Zero = 150f,
                TracerEvery = 2,
                Tracer = new Color(1f, 0.68f, 0.22f),
                Sound = GunSound.Rifle,
                Pitch = 0.54f,
                Loudness = 0.96f,
                Flash = 1.6f
            };
        }

        protected override Vehicle.Spec BuildSpec(Vector3 tPivot, Vector3 gPivot, Vector3 muzzle)
        {
            return new Vehicle.Spec
            {
                Name = "БМП-2М",
                Mass = 14300f,
                CentreOfMass = new Vector3(0f, 0.72f, -0.05f),
                Wheels = MakeEightWheels(0.38f, 0.38f, 1.32f, new[] { 2.2f, 0.75f, -0.75f, -2.2f }),
                Suspension = 0.22f,
                Spring = 135000f,
                Damper = 20000f,
                WheelMass = 175f,
                Grip = 0.80f,
                Tracked = true,
                TrackWidth = 0.38f,
                PivotTorque = 66000f,
                MaxTorque = 15000f,
                ReverseTorque = 7500f,
                Power = 300000f,
                TopSpeed = 18.0f,
                ReverseTop = 5.5f,
                BrakeTorque = 6200f,
                EngineBrake = 750f,
                MaxSteer = 22f,
                AntiRoll = 70000f,
                Drag = 3.2f,
                ThrottleLag = 1.6f,
                EngineCentre = new Vector3(0.45f, 1.0f, 1.75f),
                EngineSize = new Vector3(1.1f, 0.8f, 1.6f),
                EngineHealth = 300f,
                Armoured = true,
                ArmourEnergy = 14f,
                Hatches = new[] { tPivot + Vector3.up * 0.7f, new Vector3(-0.6f, 1.55f, 1.65f) },
                EnginePitch = 0.65f,
                EngineLoudness = 0.90f,
                CameraOffset = new Vector3(0f, 2.9f, -8.8f)
            };
        }

        protected override Place[] BuildPlaces(Vector3 tPivot)
        {
            return new[]
            {
                MakePlace(SeatRole.Driver, new Vector3(-0.55f, 1.15f, 1.65f), Vector3.left),
                MakePlace(SeatRole.Gunner, tPivot + new Vector3(0f, 0.25f, 0f), Vector3.right),
                MakePlace(SeatRole.Holder, new Vector3(-0.65f, 1.15f, -1.85f), Vector3.back),
                MakePlace(SeatRole.Holder, new Vector3(0.65f, 1.15f, -1.85f), Vector3.back),
                MakePlace(SeatRole.Holder, new Vector3(-0.65f, 1.15f, -2.55f), Vector3.back),
                MakePlace(SeatRole.Holder, new Vector3(0.65f, 1.15f, -2.55f), Vector3.back)
            };
        }
    }

    public sealed class NativeTigrMVehicle : NativeCustomVehicleBase
    {
        protected override VehicleTypeId TypeId => VehicleTypeId.ArmoredCar_TigrM;
        protected override string DisplayName => "ГАЗ Тигр-М";
        protected override float HullHalfWidth => 1.24f;
        protected override float HullHeight => 2.28f;
        protected override float HullHalfLength => 2.85f;
        protected override float GroundClearance => 0.42f;

        protected override WeaponDef BuildWeaponDef()
        {
            return new WeaponDef
            {
                Id = "kord_127",
                Name = "Корд (12.7 мм)",
                Caliber = "12.7x108mm",
                MuzzleVelocity = 820f,
                BulletMass = 0.048f,
                Drag = 0.0012f,
                Rpm = 560f,
                Reload = 3.2f,
                Magazine = 100,
                Auto = true,
                Semi = true,
                Recoil = 0.28f,
                Dispersion = 0.30f,
                Mass = 32f,
                Zero = 150f,
                TracerEvery = 3,
                Tracer = new Color(1f, 0.78f, 0.28f),
                Sound = GunSound.Rifle,
                Pitch = 0.68f,
                Loudness = 0.90f,
                Flash = 1.2f
            };
        }

        protected override Vehicle.Spec BuildSpec(Vector3 tPivot, Vector3 gPivot, Vector3 muzzle)
        {
            return new Vehicle.Spec
            {
                Name = "ГАЗ Тигр-М",
                Mass = 6800f,
                CentreOfMass = new Vector3(0f, 0.85f, 0.0f),
                Wheels = FourWheels(0.52f, 0.32f, 1.05f, 1.78f, -1.72f),
                Suspension = 0.28f,
                Spring = 72000f,
                Damper = 10500f,
                WheelMass = 95f,
                Grip = 1.22f,
                Tracked = false,
                MaxTorque = 12500f,
                ReverseTorque = 6000f,
                Power = 185000f,
                TopSpeed = 27.0f,
                ReverseTop = 8.5f,
                BrakeTorque = 5800f,
                EngineBrake = 350f,
                MaxSteer = 32f,
                AntiRoll = 40000f,
                Drag = 1.8f,
                ThrottleLag = 1.1f,
                EngineCentre = new Vector3(0f, 1.15f, 1.75f),
                EngineSize = new Vector3(1.1f, 0.75f, 1.2f),
                EngineHealth = 220f,
                Armoured = true,
                ArmourEnergy = 6f,
                Hatches = new[] { tPivot + Vector3.up * 0.45f },
                EnginePitch = 0.86f,
                EngineLoudness = 0.80f,
                CameraOffset = new Vector3(0f, 2.7f, -7.8f)
            };
        }

        protected override Place[] BuildPlaces(Vector3 tPivot)
        {
            return new[]
            {
                MakePlace(SeatRole.Driver, new Vector3(-0.52f, 1.22f, 0.45f), Vector3.left),
                MakePlace(SeatRole.Gunner, tPivot + new Vector3(0f, -0.45f, -0.05f), Vector3.right, standing: true),
                MakePlace(SeatRole.Holder, new Vector3(0.52f, 1.22f, 0.45f), Vector3.right),
                MakePlace(SeatRole.Holder, new Vector3(-0.55f, 1.22f, -1.05f), Vector3.left),
                MakePlace(SeatRole.Holder, new Vector3(0.55f, 1.22f, -1.05f), Vector3.right)
            };
        }
    }

    /// <summary>
    /// Registers T-72B3, BTR-82A, BMP-2M, and GAZ Tigr-M directly inside SandboxEditor's
    /// native bottom "Техника" tab and resolves their spawning, icons, and placement half-sizes.
    /// </summary>
    internal static class NativeCustomVehiclePatches
    {
        private static bool itemsInjected;

        private static readonly System.Reflection.FieldInfo fVehicleItems =
            AccessTools.Field(typeof(SandboxEditor), "VehicleItems");
        private static readonly System.Reflection.MethodInfo mVehicleCreate =
            AccessTools.Method(typeof(Vehicle), "Create", new[] { typeof(Type), typeof(Vector3), typeof(Quaternion), typeof(int) });

        public static void EnsureRegisteredInEditor()
        {
            ExternalVehicleMeshLoader.BeginWarmup();
            if (itemsInjected) return;
            try
            {
                if (fVehicleItems == null) return;
                SandboxEditor.Item[] existing = fVehicleItems.GetValue(null) as SandboxEditor.Item[];
                if (existing == null) return;
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] != null && existing[i].Vehicle == "t72b3")
                    {
                        itemsInjected = true;
                        return;
                    }
                }

                var list = new List<SandboxEditor.Item>(existing);
                list.Add(MakeItem("Т-72Б3", "shield", "btr", "t72b3", "танк, 125 мм"));
                list.Add(MakeItem("БТР-82А", "shield", "btr", "btr82a", "водитель и стрелок, 30 мм"));
                list.Add(MakeItem("БМП-2М", "shield", "m113", "bmp2m", "водитель и стрелок, 30 мм"));
                list.Add(MakeItem("ГАЗ Тигр-М", "wheel", "buggy", "tigrm", "водитель и стрелок, 12.7 мм"));

                fVehicleItems.SetValue(null, list.ToArray());
                itemsInjected = true;
                Plugin.Log?.LogInfo("[NativeVehicles] Registered T-72B3, BTR-82A, BMP-2M, GAZ Tigr-M in native SandboxEditor.VehicleItems");
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("NativeCustomVehicles.Register", ex);
            }
        }

        private static SandboxEditor.Item MakeItem(string name, string icon, string thumb, string vehicleId, string sub)
        {
            return new SandboxEditor.Item
            {
                Name = name,
                Icon = icon,
                Thumb = thumb,
                Kind = SandboxEditor.Kind.Vehicle,
                Vehicle = vehicleId,
                Sub = sub
            };
        }

        [HarmonyPatch(typeof(SandboxEditor), "Live")]
        private static class Patch_SandboxEditor_Live
        {
            private static bool Prefix(SandboxEditor.Entry e, bool flash)
            {
                if (e == null || e.Kind != SandboxEditor.Kind.Vehicle || string.IsNullOrEmpty(e.Vehicle))
                    return true;

                Type vehType = ResolveCustomVehicleType(e.Vehicle);
                if (vehType == null || mVehicleCreate == null) return true;

                try
                {
                    if (e.Car != null) UnityEngine.Object.Destroy(e.Car.gameObject);
                    Vehicle v = mVehicleCreate.Invoke(null, new object[] { vehType, e.At, Quaternion.Euler(0f, e.Yaw, 0f), e.Team }) as Vehicle;
                    e.Car = v;
                    if (!VehicleNav.Ready) VehicleNav.Build();
                    return false;
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("NativeCustomVehicles.LiveSpawn", ex);
                    return true;
                }
            }
        }

        [HarmonyPatch(typeof(Vehicle), "HalfSize")]
        private static class Patch_Vehicle_HalfSize
        {
            private static void Postfix(Type kind, ref Vector3 __result)
            {
                if (kind == typeof(NativeT72B3Vehicle)) __result = new Vector3(1.8f, 1.25f, 3.5f);
                else if (kind == typeof(NativeBtr82AVehicle)) __result = new Vector3(1.5f, 1.3f, 3.9f);
                else if (kind == typeof(NativeBmp2MVehicle)) __result = new Vector3(1.6f, 1.2f, 3.4f);
                else if (kind == typeof(NativeTigrMVehicle)) __result = new Vector3(1.3f, 1.2f, 2.9f);
            }
        }

        [HarmonyPatch(typeof(SandboxEditor), "EntryIcon")]
        private static class Patch_SandboxEditor_EntryIcon
        {
            private static void Postfix(SandboxEditor.Entry e, ref string __result)
            {
                if (e == null || e.Kind != SandboxEditor.Kind.Vehicle) return;
                if (e.Vehicle == "t72b3" || e.Vehicle == "btr82a" || e.Vehicle == "bmp2m" || e.Vehicle == "tigrm")
                {
                    if (string.IsNullOrEmpty(__result))
                        __result = e.Vehicle == "tigrm" ? "wheel" : "shield";
                }
            }
        }

        [HarmonyPatch(typeof(SandboxEditor), "BackToSetup")]
        private static class Patch_SandboxEditor_BackToSetup
        {
            private static void Postfix()
            {
                EnsureRegisteredInEditor();
            }
        }

        internal static Vehicle Spawn(string vehicleId, Vector3 at, Quaternion rotation, int team)
        {
            Type type = ResolveCustomVehicleType(vehicleId);
            return type == null || mVehicleCreate == null ? null
                : mVehicleCreate.Invoke(null, new object[] { type, at, rotation, team }) as Vehicle;
        }

        public static Type ResolveCustomVehicleType(string vehicleId)
        {
            switch (vehicleId)
            {
                case "t72b3": return typeof(NativeT72B3Vehicle);
                case "btr82a": return typeof(NativeBtr82AVehicle);
                case "bmp2m": return typeof(NativeBmp2MVehicle);
                case "tigrm": return typeof(NativeTigrMVehicle);
                default: return null;
            }
        }
    }
}
