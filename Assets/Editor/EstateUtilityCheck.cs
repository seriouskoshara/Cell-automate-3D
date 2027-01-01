using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
using K=VillagePlan.ServiceKind;

// Режим Play. Переносим окно к постройке, активируем обычный толчок двери,
// дальше идём шагом персонажа без прыжка, телепорта и правки клеток.
[InitializeOnLoad]
public static class EstateUtilityCheck
{
    const string Key="GH.Utility";
    public static void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException();
        EditorApplication.delayCall+=()=>{
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            var c=Object.FindAnyObjectByType<WorldController>();
            c.seed=777;c.randomSeed=false;c.windowRadius=6;c.windowMargin=0;
            c.settlement=SettlementMode.Impact;c.playerDiameterCells=6;
            c.estates=new EstateSettings{enabled=true};c.villageCatalog.controlStreet=true;
            SessionState.SetBool(Key,true);
            EditorApplication.EnterPlaymode();
        };
    }

    static EstateUtilityCheck()
    {
        EditorApplication.playModeStateChanged+=state=>{
            if(state!=PlayModeStateChange.EnteredPlayMode||!SessionState.GetBool(Key,false))return;
            SessionState.SetBool(Key,false);
            var c=Object.FindAnyObjectByType<WorldController>();
            int frame=-1,phase=0;
            K kind=K.Privy;
            Vector3 center=default,inward=default;
            float yaw=0,started=0;
            HingeJoint door=null;
            double begin=EditorApplication.timeSinceStartup;
            void Tick()
            {
                try{
                    if(EditorApplication.timeSinceStartup-begin>160)throw new TimeoutException($"{kind} шаг {phase}");
                    if(Time.frameCount<12||frame==Time.frameCount||c.Window==null)return;
                    frame=Time.frameCount;c.JoinSimulation();
                    if(c.Window.Error!=null)throw c.Window.Error;
                    var player=c.Player;
                    float vs=c.voxelSize;
                    if(phase==0){
                        var village=c.TestVillage;
                        var lot=village.InspectEstate(0).buildings.Find(b=>b.kind==kind);
                        if(lot.rect.width==0)throw new InvalidOperationException("Нет "+kind);
                        var sill=village.LotPoint(0,lot.threshold);
                        inward=village.LotPoint(0,lot.threshold+Vector2Int.up)-sill;
                        center=(Vector3)sill+new Vector3(.5f,1,.5f);
                        yaw=Mathf.Atan2(inward.x,inward.z)*Mathf.Rad2Deg;
                        player.scriptedWalk=true;
                        player.pos=(center-inward*8)*vs;
                        door=null;phase=1;return;
                    }
                    if(phase==1){
                        if(c.Window.Busy)return;
                        var target=center-inward*8;
                        player.pos=target*vs;
                        if(!c.Grid.ContainsXZ((int)center.x-24,(int)center.z-24)||
                            !c.Grid.ContainsXZ((int)center.x+24,(int)center.z+24))return;
                        foreach(var hinge in Object.FindObjectsByType<HingeJoint>()){
                            var delta=hinge.connectedAnchor/vs-center;
                            delta.y=0;
                            if(delta.magnitude<5.5f)door=hinge;
                        }
                        if(!door)return;
                        player.Step(.02f,yaw,vs,0,0,false);
                        if(!BodyManager.Instance.TryOpenNearestDoor())throw new InvalidOperationException("Не открылась "+kind);
                        // Отойти от полотна, как при открывании наружу.
                        started=Time.time;phase=2;return;
                    }
                    if(phase==2){
                        player.Step(.025f,yaw,vs,0,Time.time-started<.35f?-1:0,false);
                        if(Time.time-started>4)throw new InvalidOperationException($"Створка {kind} {door.angle}°");
                        if(Math.Abs(door.angle)>80){phase=3;started=Time.time;}
                        return;
                    }
                    // На последней ступени дожидаемся касания пола под действием тяжести.
                    bool landedArea=kind==K.Cellar&&Vector3.Dot(player.pos/vs-center,inward)>=32;
                    player.Step(.025f,yaw,vs,0,phase==3?(landedArea?0:1):-1,false);
                    var p=player.pos/vs;
                    float depth=Vector3.Dot(p-center,inward);
                    if(Time.time-started>12)throw new InvalidOperationException($"Проход {kind}, этап {phase}, глубина {depth}, ноги {p.y}");
                    if(phase==3&&depth>=(kind==K.Privy?5:32)){
                        if(kind==K.Cellar&&Math.Abs(p.y-center.y+VillagePlan.CellarDepth)>.1f)return;
                        if(kind==K.Cellar){
                            int jars=0;
                            foreach(var item in c.TestVillage.home.shedItems){
                                if(item.bounds.yMin>=VillagePlan.Ground)continue;
                                if(!BodyManager.Instance.FindFurniture(item.origin,out var body)||!body||
                                    !body.GetComponent<Rigidbody>())throw new InvalidOperationException("Нет тела "+item.model.name);
                                if(item.role==BlockModel.HouseRole.Jar)jars++;
                            }
                            if(jars<2)throw new InvalidOperationException("Пустые полки");
                            Debug.Log($"ГХ погреб · банок на полках {jars}");
                        }
                        Debug.Log($"ГХ вход {kind} · ноги {p.y:F1} кл., угол {door.angle:F1}°");
                        phase=4;started=Time.time;
                    }
                    if(phase==4&&depth< -6){
                        if(Math.Abs(p.y-center.y)>.6f)throw new InvalidOperationException("Выход "+p.y);
                        Debug.Log("ГХ выход OK · "+kind);
                        if(kind==K.Privy){kind=K.Cellar;phase=0;return;}
                        EditorApplication.update-=Tick;EditorApplication.Exit(0);
                    }
                }catch(Exception e){Debug.LogException(e);EditorApplication.update-=Tick;EditorApplication.Exit(1);}
            }
            EditorApplication.update+=Tick;
        };
    }
}
