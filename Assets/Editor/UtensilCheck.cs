using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
using Role=BlockModel.HouseRole;

// Временная раскладка на свободных полосах по сторонам дома в пакетном Play Mode.
[InitializeOnLoad]
public static class UtensilCheck
{
    const string Key="GH.UtensilCheck";
    public static void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException();
        EditorApplication.delayCall+=()=>{
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            var c=Object.FindAnyObjectByType<WorldController>();
            c.seed=777;c.randomSeed=false;c.settlement=SettlementMode.House;
            c.estates=new EstateSettings{architecture=EstateType.Hut};
            c.sx=c.sz=320;c.sy=96;c.houseTurns=0;
            SessionState.SetBool(Key,true);
            EditorApplication.EnterPlaymode();
        };
    }

    static UtensilCheck()
    {
        EditorApplication.playModeStateChanged+=state=>{
            if(state!=PlayModeStateChange.EnteredPlayMode||!SessionState.GetBool(Key,false))return;
            SessionState.SetBool(Key,false);
            var c=Object.FindAnyObjectByType<WorldController>();
            int frame=-1,phase=0,count=0;
            double begin=EditorApplication.timeSinceStartup;
            Rigidbody table=null,cup=null,bucket=null;
            Vector3 atRest=default,beforeKick=default;
            float started=0;
            void Require(bool ok,string msg){if(!ok)throw new InvalidOperationException(msg);}
            void Tick()
            {
                try{
                    if(EditorApplication.timeSinceStartup-begin>90)throw new TimeoutException("Утварь "+phase);
                    if(frame==Time.frameCount||Time.frameCount<10)return;
                    frame=Time.frameCount;c.JoinSimulation();
                    float vs=c.voxelSize;
                    if(phase==0){
                        var h=c.TestHouse;
                        var placed=h.items.Select(i=>i.origin).ToHashSet();
                        var models=HouseFurniture.Utensils();
                        var known=new HashSet<(Role,int)>();
                        int x=9,z=7,row=0;
                        foreach(var m in models.OrderByDescending(m=>HousePlan.Dimensions(m).z)){
                            Require(known.Add((m.houseRole,m.houseVariant)),"Повтор варианта "+m.name);
                            var size=HousePlan.Dimensions(m);
                            if(x+size.x>c.sx-9){z+=row+3;x=9;row=0;}
                            if(z<160&&z+size.z>82){z=230;x=9;row=0;}
                            Require(z+size.z<=c.sz-7,"Расширьте полигон · "+m.name);
                            var p=new Vector3Int(x,h.center.y+1,z);
                            x+=size.x+3;row=Math.Max(row,size.z);
                            if(m.houseRole==Role.Bucket)p=new Vector3Int(12,h.center.y+1,120+20*m.houseVariant);
                            h.shedItems.Add(new HousePlan.Item(HousePlan.Room.Store,m,p,0,new BoundsInt(p,size),
                                FurnitureFinish.Build(m)));
                            count++;
                        }
                        Require(count>0,"Набор не найден");
                        var manager=BodyManager.Instance;
                        manager.InstallFurniture(c,new[]{h},placed);
                        manager.InstallFurniture(c,new[]{h},placed);
                        var bodies=Object.FindObjectsByType<Rigidbody>();
                        Rigidbody Find(HousePlan.Item item){
                            var near=bodies.Where(r=>Vector3.Distance(r.position/vs,item.bounds.center)<.6f).ToArray();
                            Require(near.Length==1,$"{item.model.name} · тел {near.Length}");
                            var body=near[0];
                            Require(!body.isKinematic&&body.useGravity&&body.GetComponent<BoxCollider>(),item.model.name+" · физика");
                            float mass=item.model.furnishing.mass;
                            if(mass>0)Require(Math.Abs(body.mass-mass)<.01f,$"{item.model.name} · {body.mass} кг");
                            return body;
                        }
                        foreach(var it in h.shedItems){
                            var r=Find(it);
                            if(it.role==Role.Bucket)bucket=r;
                        }
                        var sample=h.items.First(i=>i.room==HousePlan.Room.Kitchen&&i.model.furnishing.support==BlockModel.Furnishing.Support.Surface);
                        var support=h.items.First(i=>i.role==Role.Table&&i.room==sample.room&&
                            i.bounds.yMax==sample.bounds.yMin&&i.bounds.Contains(sample.bounds.min-Vector3Int.up));
                        cup=Find(sample);table=Find(support);
                        Require(cup!=table&&bucket,"Независимые тела");
                        atRest=cup.position;beforeKick=bucket.position;
                        Debug.Log($"ГХ утварь · {count} моделей, {known.Select(k=>k.Item1).Distinct().Count()} ролей, у каждой своё тело и масса. На столе {cup.name}");
                        phase=1;started=Time.time;return;
                    }
                    if(phase==1&&Time.time-started>.65f){
                        Require(Mathf.Abs(cup.position.y-atRest.y)<vs*.4f,"Провал сквозь стол");
                        // Сдвинуть стол на свободную площадку, не меняя положение посуды.
                        table.position=new Vector3(30,table.position.y/vs,200)*vs;
                        cup.WakeUp();
                        bucket.AddForce(Vector3.right*3+Vector3.up*2,ForceMode.Impulse);
                        phase=2;started=Time.time;
                    }
                    if(phase==2&&Time.time-started>1.3f){
                        float fall=(atRest.y-cup.position.y)/vs,travel=(beforeKick-bucket.position).magnitude/vs;
                        Require(fall>4&&cup.position.y/vs>=c.TestHouse.center.y+1,"Падение посуды "+fall);
                        Require(travel>1,"Ведро не сдвинулось "+travel);
                        Debug.Log($"ГХ утварь OK · падение на {fall:F1} кл., сдвиг ведра {travel:F1} кл.");
                        EditorApplication.update-=Tick;EditorApplication.Exit(0);
                    }
                }catch(Exception e){Debug.LogException(e);EditorApplication.update-=Tick;EditorApplication.Exit(1);}
            }
            EditorApplication.update+=Tick;
        };
    }
}
