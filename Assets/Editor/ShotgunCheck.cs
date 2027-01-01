using UnityEditor;
using UnityEngine;
using System;

[InitializeOnLoad]
public static class ShotgunCheck
{
    const string Key = "ShotgunCheck.Batch";
    static ShotgunCheck()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            string suite=SessionState.GetString(Key,"");
            if(suite.Length==0)return;
            SessionState.EraseString(Key);
            try
            {
                if(suite==nameof(Batch))
                {
                    Smoke();
                    Debug.Log("SHOTGUN PASS");
                }
                else
                {
                    var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
                    if(suite==nameof(GraphUI))LootBenchView.CheckGraph(lib);
                    else RemasterTests.Run(lib,Enum.Parse<RemasterTests.Suite>(suite));
                }
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        };
    }

    static void StartChecks(string suite)
    {
        if (!Application.isBatchMode) throw new InvalidOperationException();
        SessionState.SetString(Key,suite);
        EditorApplication.EnterPlaymode();
    }
    public static void Batch()=>StartChecks(nameof(Batch));
    public static void GraphUI()=>StartChecks(nameof(GraphUI));
    public static void Remaster()=>StartChecks(nameof(RemasterTests.Suite.All));
    public static void Programs()=>StartChecks(nameof(RemasterTests.Suite.Programs));
    public static void Contact()=>StartChecks(nameof(RemasterTests.Suite.Contact));
    public static void Targets()=>StartChecks(nameof(RemasterTests.Suite.Targets));
    public static void Breach()=>StartChecks(nameof(RemasterTests.Suite.Breach));

    static void Smoke()
    {
        ShotgunTests.Run();
        var source = AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/Механик 1.asset");
        var weapon = AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/ТОЗ-БМ.asset");
        var original = source.rig.MainPoint(source).mounted;
        var equipped = WeaponMount.Equip(source, weapon);
        if (!equipped || source.rig.MainPoint(source).mounted != original) throw new Exception("Equipment copy");
        var actor = new GameObject("Mount check").AddComponent<BlockModelActor>();
        actor.model = equipped;
        actor.cellSize = 1;
        actor.fitPlayer = true;
        actor.Rebuild();
        actor.PrepareRig(.2f,Vector3.zero,true,true,0,null);
        actor.Apply();
        var mount = new WeaponMount(actor);
        mount.SetVisible(false);
        if (mount.Left.gameObject.activeInHierarchy || !actor.WeaponHidden) throw new Exception("Build mode");
        mount.SetVisible(true);
        if (!mount.Left.gameObject.activeInHierarchy || actor.WeaponHidden) throw new Exception("Fire mode");
        var fallback = WeaponMount.Equip(source,null);
        if (fallback.rig.MainPoint(fallback).mounted || source.rig.MainPoint(source).mounted != original)
            throw new Exception("Duplicate preview gun");
        UnityEngine.Object.Destroy(fallback);
        if (!mount.Ready || Mathf.Abs(Vector3.Distance(mount.Left.position,mount.Right.position) -
            .75f * actor.ModelUnit * weapon.mountedScale) > .001f) throw new Exception("Muzzle spacing");
        var tip = mount.Left.position;
        mount.Hinge(32);
        if (mount.Left.position.y >= tip.y) throw new Exception("Barrel hinge");
        mount.Hinge(0);
        if (Vector3.Distance(tip,mount.Left.position) > .001f) throw new Exception("Barrel reset");
        CheckReload(actor,mount);
        var rig = equipped.rig;
        var pose = new System.Collections.Generic.Dictionary<int,Vector3>();
        var host = rig.MainPoint(equipped);
        host.Resolve(out var grip);
        var butt = weapon.attachments.Find(p => p.key == "butt");
        var fore = rig.SupportPoint(weapon);
        for (int pitch = -75; pitch <= 75; pitch += 5)
        foreach (float recoil in new[] { 0f, 1f })
        {
            pose.Clear();
            rig.Evaluate(equipped,pose,new BlockRig.Input { aim = 1, pitch = pitch, recoil = recoil });
            var gunPose = host.Mount(equipped.JointPose(host.partId,pose),grip);
            var wrist = equipped.GetPart(rig.leftArm.end);
            var hand = equipped.JointPose(wrist.id,pose).MultiplyPoint3x4(wrist.pivot);
            float gap = Vector3.Distance(hand,gunPose.MultiplyPoint3x4(fore.position));
            if (gap > .01f || Vector3.Angle(gunPose.rotation * Vector3.forward,
                Quaternion.Euler(-pitch-recoil*rig.kick,0,0)*Vector3.forward) > .1f)
                throw new Exception($"Weapon grip at {pitch}, recoil {recoil}: gap {gap}");
            var gunInChest = equipped.JointPose(rig.spine,pose).inverse *
                gunPose;
            var heel = gunInChest.MultiplyPoint3x4(butt.position);
            if (heel.z < 1.4f || heel.x < 2)
                throw new Exception($"Stock inside torso at {pitch}: {heel}");
            // A separating plane proves clearance for the entire gun, including the stock corners.
            var normal = gunInChest.MultiplyVector(Vector3.right);
            float chestEdge = float.NegativeInfinity;
            foreach (var block in equipped.blocks)
            {
                if (block.partId != rig.spine) continue;
                var corner = block.min + block.Size * new Vector3(normal.x > 0 ? 1 : 0,
                    normal.y > 0 ? 1 : 0, normal.z > 0 ? 1 : 0);
                chestEdge = Mathf.Max(chestEdge,Vector3.Dot(normal,corner));
            }
            foreach (var block in weapon.blocks)
                if (Vector3.Dot(normal,gunInChest.MultiplyPoint3x4(block.min)) <= chestEdge)
                    throw new Exception($"No torso clearance at {pitch}, recoil {recoil}");
        }
        UnityEngine.Object.Destroy(actor.gameObject);
        UnityEngine.Object.Destroy(equipped);
        var shader = Shader.Find("Hidden/ShotVoxel");
        if (!shader || ShaderUtil.ShaderHasError(shader)) throw new Exception("ShotVoxel");
        shader=Shader.Find("Hidden/ShotHalo");
        if(!shader || ShaderUtil.ShaderHasError(shader)) throw new Exception("ShotHalo");
        shader=Shader.Find("Hidden/ShotStreak");
        if(!shader || ShaderUtil.ShaderHasError(shader)) throw new Exception("ShotStreak");
        shader=Resources.Load<Shader>("AimCone");
        if(!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader)) throw new Exception("AimCone");
        CheckParticles();
        var lib = AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        var reg = new MaterialRegistry();
        reg.Build(lib,30);
        CheckEffects(lib, reg);
    }

    static void CheckReload(BlockModelActor actor, WeaponMount mount)
    {
        int released=0, grabbed=0;
        var rig=actor.model.rig;
        actor.Marker+=marker=>{
            if(marker==rig.releaseEvent) released++;
            if(marker==rig.grabEvent) grabbed++;
        };
        actor.SetLocomotion(actor.model.walkClip);
        actor.PlayUpper(actor.model.shotClip);
        mount.SyncReload(0);
        if (actor.CurrentClip!=actor.model.shotClip) throw new Exception("Потеря отдачи");
        mount.SyncReload(.4f);
        actor.Advance(.1f);
        var open=mount.Left.position;
        actor.Advance(2);
        if (released!=1 || grabbed!=0 || !actor.Running ||
            Vector3.Distance(mount.Left.position,open)>.001f)
            throw new Exception("Клип опередил таймер перезарядки");
        mount.SyncReload(.62f);
        actor.Advance(.1f);
        if (Vector3.Angle(mount.Left.forward,mount.Handle.forward)<31)
            throw new Exception("Закрыто при вставке патрона");
        mount.SyncReload(1);
        actor.SetLocomotion(actor.model.walkClip);
        actor.Advance(.02f);
        if (released!=1 || grabbed!=1 || actor.CurrentClip!=actor.model.walkClip ||
            Vector3.Angle(mount.Left.forward,mount.Handle.forward)>.1f)
            throw new Exception("Возврат рук и шага после перезарядки");
    }

    public static void CheckParticles()
    {
        var lib = AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        var reg = new MaterialRegistry();
        reg.Build(lib,30);
        var w = new VoxelWorld(32,32,32);
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);
        var fp = new FreeParticles(w,ops,reg,64);
        fp.SetLibrary(lib);
        var projectiles = new Projectiles(w,reg,fp,ops,lib);
        var gun = new Shotgun(lib, reg);
        gun.blocks[0] = BarrelBlock.Water;
        int cell = w.Idx(15,10,10);
        ops.Create(cell,(byte)lib.materials.FindIndex(m => m.name == "Stone"));
        var r = gun.Build(0).round;
        projectiles.Spawn(new Vector3(3,10.5f,10.5f),Vector3.right*r.speed,Vector3.zero,r);
        projectiles.Step(.05f);
        projectiles.Step(.05f);
        if (projectiles.Count != 0 || w.g[cell] != 0 || ops.createdMass < 1 ||
            w.g[w.Idx(4,10,10)] != 0 || fp.InFlightMass() < 1)
            throw new Exception($"Impact {w.g[cell]}, trail {w.g[w.Idx(4,10,10)]}, mass {ops.createdMass}");
        fp.Clear();
        byte stone = (byte)lib.materials.FindIndex(m => m.name == "Stone");
        gun.blocks[0] = GunMaterial.Trail(stone);
        var rock = gun.Build(0).round;
        projectiles.Spawn(new Vector3(3,14.5f,10.5f),Vector3.right*rock.speed,Vector3.zero,rock);
        projectiles.Step(.05f);
        fp.maxAge = 0;
        fp.Step(.02f);
        if (fp.count == 0 || w.g[w.Idx(4,14,10)] != 0) throw new Exception("Stone trail in air");
        for (int j = 0; j < 30; j++) fp.Step(.05f);
        if (fp.count != 0 || w.g[w.Idx(4,0,10)] != stone) throw new Exception("Stone landing");
        fp.removalPercent = 100;
        float destroyed = ops.destroyedMass;
        if (!fp.TryAddTrail(new Vector3(2,5,2), (byte)lib.materials.FindIndex(m => m.name == "Water")))
            throw new Exception("Water spawn");
        for (int j = 0; j < 30; j++) fp.Step(.05f);
        if (fp.count != 0 || w.g[w.Idx(2,0,2)] != 0 || ops.destroyedMass != destroyed + 1)
            throw new Exception("Destroy on landing");
        fp.removalPercent = 50;
        int kept = 0;
        var randomState = UnityEngine.Random.state;
        UnityEngine.Random.InitState(42);
        for (int j = 0; j < 32; j++)
            fp.TryAddTrail(new Vector3(j + .5f, 3, 5), stone);
        for (int j = 0; j < 30; j++) fp.Step(.05f);
        UnityEngine.Random.state = randomState;
        for (int j = 0; j < 32; j++) if (w.g[w.Idx(j,0,5)] == stone) kept++;
        if (kept == 0 || kept == 32 || fp.count != 0 || fp.lostCount != 0)
            throw new Exception($"Partial removal: {kept}");
        projectiles.Clear();
        int near = w.Idx(6,20,10);
        ops.Create(near,(byte)lib.materials.FindIndex(m => m.name == "Stone"));
        projectiles.Spawn(new Vector3(3,20.5f,10.5f),Vector3.right*r.speed,Vector3.zero,r,Vector3.right*5);
        if (w.g[near] != 0 || projectiles.Count != 0) throw new Exception("Close impact");
        gun.blocks[0] = BarrelBlock.Empty;
        gun.programs[0] = new[]{GunCard.Water,GunCard.Timer,GunCard.Deposit};
        r = gun.Build(0).round;
        float before = ops.createdMass;
        projectiles.Spawn(new Vector3(3,25,10),Vector3.right*30,Vector3.zero,r);
        for (int i = 0; i < 7; i++) projectiles.Step(.05f);
        if (projectiles.Count != 0 || ops.createdMass != before + 1) throw new Exception("Timer");
        projectiles.Dispose();
        fp.Clear();
        fp.detailBudget = 8;
        byte water = checked((byte)lib.materials.FindIndex(m => m.name == "Water"));
        for (int j = 0; j < 20; j++) fp.TryAddTrail(new Vector3(8, 24, 8), water);
        fp.Render(.25f);
        if (fp.DetailCount != (lib.materials[water].fragmentExtras == 0 ? 0 : 8) || fp.count != 20 || fp.InFlightMass() != 20)
            throw new Exception("Decorative particles changed budget or physical mass");
        fp.animateFragments = false;
        fp.Step(.02f);
        if (fp.DetailCount != 0 || fp.InFlightMass() != 20) throw new Exception("Disable particle details");
        fp.Clear();
        fp.Dispose();
    }

    static void CheckEffects(MaterialLibrary lib, MaterialRegistry reg)
    {
        byte Id(string name) => checked((byte)lib.materials.FindIndex(m => m.name == name));
        var w = new VoxelWorld(32,32,32);
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);
        var projectiles = new Projectiles(w, reg, null, ops, lib);
        var gun = new Shotgun(lib, reg);
        gun.effects[0] = Id("Fire");
        gun.programs[0][0] = GunMaterial.Body(Id("Oil"));
        gun.blocks[0] = gun.blocks[1] = BarrelBlock.Split;
        var fan = gun.Build(0);
        // Разные дорожки позволяют считать клетки огня без наложений.
        for (int i = 0; i < fan.Count; i++)
            projectiles.Spawn(new Vector3(3,10,2+i), Vector3.right*45, Vector3.zero, fan.round);
        if (projectiles.Count <= 0 || projectiles.Count >= 16) throw new Exception("Independent ignition");
        for (int i = 0; i < 10; i++) projectiles.Step(.05f);
        byte fire = Id("Fire");
        if (projectiles.Count != 0 || Array.FindAll(w.g, m => m == fire).Length != 16)
            throw new Exception("Oil combustion");
        int cell = w.Idx(7,20,10);
        ops.Create(cell, Id("Wood"));
        gun.programs[0][0] = GunCard.Stone;
        projectiles.Spawn(new Vector3(3,20.5f,10), Vector3.right*120, Vector3.zero, gun.Build(0).round);
        projectiles.Step(.05f);
        if (projectiles.Count != 0 || w.g[cell] != Id("BurningWood") || w.state[cell] < 60 || w.state[cell] > 150)
            throw new Exception("Stone + Fire impact");
        projectiles.Dispose();
    }
}
