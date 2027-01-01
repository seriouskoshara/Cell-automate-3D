using UnityEngine;

// A trial owns its temporary rig. Neither ammunition nor mounted objects are
// shared with the actor in the paused session.
internal static class GrowthWeaponTrial
{
    internal static bool Attempt(BlockModel source,BlockModel weapon,GrowthBody body,GrowthMotor motor,
        int rounds,out string result)
    {
        result=motor.reason;
        if(!motor.canFire)return false;
        if(!weapon || !source || !body.human){result="Нет совместимого ружья";return false;}
        bool loading=rounds==0;
        if(loading && motor.supportQuality<.42f){result="Для перезарядки нужна вторая кисть";return false;}
        var copy=body.Materialize(source);
        var go=new GameObject("Проверка хвата"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            var point=copy.rig.MainPoint(copy);
            if(point==null){result="Нет точки крепления";return false;}
            point.partId=motor.hand;point.mounted=weapon;point.socketKey="handle";point.socketName="Рукоять";
            point.position=motor.hand==13?body.grip:body.nodes[motor.hand].bounds.center;
            var actor=go.AddComponent<BlockModelActor>();
            actor.model=copy;actor.cellSize=.25f;actor.fitPlayer=false;
            actor.growthMotor=motor;actor.growthBody=body;
            actor.Rebuild();
            var mount=new WeaponMount(actor);
            if(!mount.Ready){result="Недоступны стволы или рукоять";return false;}
            mount.SetVisible(true);
            if(loading)mount.SyncReload(Shotgun.InsertAt);
            actor.Apply();
            if(!mount.FitGrowth(Vector3.forward,loading)){result=motor.reason;return false;}
            if(!loading)
            {
                var muzzle=mount.Muzzle(2-rounds);
                var contact=new GrowthContact(actor,body);
                float best=2;
                if(contact.Raycast(new Ray(muzzle,Vector3.forward),ref best,out _))
                {result="Ткань на линии выстрела";return false;}
            }
            result=loading?"Патронник доступен • 2 патрона":$"Спуск • #{motor.hand} • осталось {rounds-1}";
            return true;
        }
        finally
        {
            go.SetActive(false);ResidentModel.Free(go);ResidentModel.Release(copy);
        }
    }
}
