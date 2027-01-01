using System.Collections.Generic;
using UnityEngine;

public partial class BodyManager
{
    // Вне локальной физики удерживаем сам объект, в том числе петлю, содержимое и скорости.
    readonly List<(Body body, Vector3 velocity, Vector3 angular, Vector3 center)> distantBodies = new();

    // У спящей двери отключены коллайдеры. Сохраняются её реальный угол
    // и прямоугольники формы в локальных координатах, включая пробоины.
    internal bool DistantObstacle(Ray ray,float distance)
    {
        foreach(var item in distantBodies)
        {
            var b=item.body;
            var d=item.center-ray.origin;
            float t=Mathf.Clamp(Vector3.Dot(d,ray.direction),0,distance);
            if((d-ray.direction*t).sqrMagnitude>b.radius*b.radius || !b.go)continue;
            var m=b.go.transform.worldToLocalMatrix;
            var dir=m.MultiplyVector(ray.direction);
            var local=new Ray(m.MultiplyPoint3x4(ray.origin),dir);
            float length=distance*dir.magnitude;
            foreach(var part in b.shape)
            {
                var box=part.box;
                if(box && new Bounds(box.center,box.size).IntersectRay(local,out float hit) && hit<=length)return true;
            }
        }
        return false;
    }
    readonly List<ClothSheet> distantCloth = new();

    readonly HashSet<long> postponed = new();
    readonly List<long> resumed = new();
    int checkedWindow = -1;

    // Если опорой служила неизвестная часть конструкции, проверяем её после открытия стыка.
    void ResumeSupport()
    {
        if (checkedWindow==w.WindowVersion || postponed.Count==0) return;
        resumed.Clear();
        foreach (long key in postponed)
        {
            if (supReqs.Count>=64) break;
            VoxelWorld.WorldCoords(key,out int x,out int y,out int z);
            if (!w.ContainsXZ(x,z) || (w.MinX>0 && x==w.MinX) || (w.MaxX<VoxelWorld.MapSide && x==w.MaxX-1) ||
                (w.MinZ>0 && z==w.MinZ) || (w.MaxZ<VoxelWorld.MapSide && z==w.MaxZ-1)) continue;
            resumed.Add(key);
            if (isSol[w.g[w.Idx(x,y,z)]])
                supReqs.Add(new SupReq { cx=x, cy=y, cz=z, radius=0 });
        }
        foreach (long key in resumed) postponed.Remove(key);
        if (supReqs.Count<64) checkedWindow=w.WindowVersion;
    }

    internal bool CanShift(WorldController owner) => wc != owner || crumbleQ.Count == 0;

    bool InsideWindow(Body b)
    {
        // У выключенного объекта PhysX может вернуть нулевую позицию.
        // Transform сохраняет мировое положение и во время выгрузки.
        Vector3 p = (b.go.activeSelf ? b.rb.position : b.go.transform.position) / wc.voxelSize;
        float r = Mathf.Max(b.radius / wc.voxelSize,b.furnitureRadius);
        if (b.hinge != null)
            foreach (var mount in b.hinge.mounts)
                if (!w.ContainsXZ(mount.cell.x, mount.cell.z)) return false;
        return InsideWindow(p,r);
    }

    bool InsideWindow(Vector3 p,float r)
    {
        return (w.MinX==0 || p.x-r>=w.MinX) && (w.MinZ==0 || p.z-r>=w.MinZ) &&
            (w.MaxX==VoxelWorld.MapSide || p.x+r<w.MaxX) && (w.MaxZ==VoxelWorld.MapSide || p.z+r<w.MaxZ);
    }

    bool InsideWindow(ClothSheet sheet)
    {
        var sim = sheet.simulation;
        if (sim.IsCable) return CableInWindow(sheet);
        if (sheet.Fixture && sheet.sleeping)
        {
            // Пока полотно спит, крайние клетки и крепления неизменны.
            // WakeCloth сбрасывает версию при контакте, разрыве и потере опоры.
            if (sheet.windowVersion==w.WindowVersion) return sheet.inWindow;
            if (sheet.windowVersion<0)
            {
                var min=new Vector2Int(int.MaxValue,int.MaxValue);
                var max=new Vector2Int(int.MinValue,int.MinValue);
                void Include(Vector3Int p)
                {
                    min.x=Mathf.Min(min.x,p.x); min.y=Mathf.Min(min.y,p.z);
                    max.x=Mathf.Max(max.x,p.x); max.y=Mathf.Max(max.y,p.z);
                }
                for(int i=0;i<sim.Count;i++)
                {
                    if(sim.Torn(i)) continue;
                    Include(Vector3Int.FloorToInt(sim.Position(i)/wc.voxelSize));
                    if(sim.IsPinned(i)) Include(sheet.anchors[i]);
                }
                sheet.sleepMin=min;
                sheet.sleepMax=max;
            }
            sheet.windowVersion=w.WindowVersion;
            sheet.inWindow=sheet.sleepMin.x>sheet.sleepMax.x ||
                (w.ContainsXZ(sheet.sleepMin.x,sheet.sleepMin.y) && w.ContainsXZ(sheet.sleepMax.x,sheet.sleepMax.y));
            return sheet.inWindow;
        }
        for (int i=0;i<sim.Count;i++)
        {
            if (sim.Torn(i)) continue;
            var p=Vector3Int.FloorToInt(sim.Position(i)/wc.voxelSize);
            if (!w.ContainsXZ(p.x,p.z)) return false;
            if (sim.IsPinned(i) && !w.ContainsXZ(sheet.anchors[i].x,sheet.anchors[i].z)) return false;
        }
        sheet.inWindow=true;
        return true;
    }

    void SleepDistant()
    {
        for (int i=bodies.Count-1;i>=0;i--)
        {
            var b=bodies[i];
            if (!b.go || InsideWindow(b)) continue;
            distantBodies.Add((b,b.rb.linearVelocity,b.rb.angularVelocity,b.go.transform.position));
            b.go.SetActive(false);
            bodies.RemoveAt(i);
        }
        for (int i=clothSheets.Count-1;i>=0;i--)
        {
            var sheet=clothSheets[i];
            SyncRigidCloth(sheet);
            if (!sheet.go || InsideWindow(sheet)) continue;
            // Нетронутую сетку или штору дешевле собрать заново. Повреждённая хранится как любая ткань.
            if (sheet.unloadIntact!=null)
            {
                sheet.unloadIntact();
                DestroySheet(sheet);
            }
            else
            {
                if(sheet.falling)sheet.storedSpeed=sheet.rigidBody.linearVelocity;
                distantCloth.Add(sheet);
                sheet.go.SetActive(false);
            }
            netsDirty |= sheet.net;
            clothSheets.RemoveAt(i);
        }
    }

    internal void WindowChanged(WorldController owner)
    {
        if (wc!=owner || w==null) return;
        SleepDistant();
        for (int i=distantBodies.Count-1;i>=0;i--)
        {
            var record=distantBodies[i];
            var b=record.body;
            if (b.go && !InsideWindow(b)) continue;
            distantBodies.RemoveAt(i);
            if (!b.go) continue;
            b.go.SetActive(true);
            // PhysX при активации принимает текущий поворот за начало отсчёта петли.
            var hinge=b.hinge;
            if (hinge!=null && hinge.joint)
            {
                float angle=hinge.Angle(b.go.transform.rotation);
                SetHingeReference(b,angle);
            }
            b.rb.linearVelocity=record.velocity;
            b.rb.angularVelocity=record.angular;
            b.footprintValid=false;
            System.Array.Fill(b.last,-1);
            bodies.Add(b);
        }
        for (int i=distantCloth.Count-1;i>=0;i--)
        {
            var sheet=distantCloth[i];
            if (sheet.go && !InsideWindow(sheet)) continue;
            distantCloth.RemoveAt(i);
            if (!sheet.go) continue;
            sheet.go.SetActive(true);
            if(sheet.falling)sheet.rigidBody.linearVelocity=sheet.storedSpeed;
            clothSheets.Add(sheet);
            netsDirty |= sheet.net;
        }
        CollectFootprint();
        BuildCellMap();
        BuildStamps();
    }

    void ClearDistant()
    {
        foreach (var record in distantBodies) if (record.body.go) Destroy(record.body.go);
        foreach (var sheet in distantCloth) DestroySheet(sheet);
        distantBodies.Clear();
        distantCloth.Clear();
    }

    internal void ResetWindowBodies(WorldController owner)
    {
        if (wc!=owner) return;
        ClearBodies();
        ClearCloth();
        ClearCellMap();
        bodyDmg.Clear();
        ClearCrumble();
        supReqs.Clear();
        postponed.Clear();
        SupportEvents.Clear();
        foreach (var chunk in terrain.Values) chunk.size=0;
    }
}
