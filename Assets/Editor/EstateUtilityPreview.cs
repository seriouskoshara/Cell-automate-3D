using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using K=VillagePlan.ServiceKind;

// Строим оба вида из реальных колонок двора, добавляем створку и запасы.
// Координаты развёрнуты порогом к зрителю независимо от стороны улицы.
public sealed class EstateUtilityPreview : EditorWindow
{
    Texture2D view;
    string heading;
    void OnDisable(){if(view)DestroyImmediate(view);}
    void OnGUI(){
        if(!view){EditorGUILayout.LabelField("Выберите постройку на вкладке «Двор».");return;}
        GUILayout.Label(heading,EditorStyles.boldLabel);
        GUI.DrawTexture(new Rect(0,24,position.width,position.height-24),view,ScaleMode.ScaleToFit);
    }
    internal static void Open(VillagePlan village,int address,VillagePlan.ServiceLot lot)
    {
        var window=GetWindow<EstateUtilityPreview>("Надворные постройки");
        window.minSize=new Vector2(640,350);
        window.OnDisable();
        window.heading=$"Участок № {address}   ·   {lot.title}   ·   Фасад и продольный разрез";
        window.view=Draw(village,address,lot);
        window.Repaint();
    }

    static Texture2D Draw(VillagePlan village,int address,VillagePlan.ServiceLot lot)
    {
        var h=village.houses[address];
        var lib=village.home.door.library;
        var generator=new ColumnGenerator(village.home.seed,256,new GenSettings(),lib,village);
        var col=new WorldColumn(16);
        col.Reset(-1,-1);
        var r=lot.rect;
        bool cellar=lot.kind==K.Cellar;
        const int half=590,height=590;
        var pixels=new Color32[half*2*height];
        Array.Fill(pixels,new Color32(237,228,209,255));
        var cells=new Dictionary<Vector3Int,Color32>();
        int bottom=cellar?-22:-11;
        for(int z=-4;z<r.height+2;z++)for(int x=-2;x<r.width+2;x++){
            var world=village.LotPoint(address,new Vector2Int(x+r.x,z+r.y));
            if(col.x!=world.x>>4||col.z!=world.z>>4){
                col.Reset(world.x>>4,world.z>>4);generator.Fill(col);
            }
            int at=(world.z&15)*16+(world.x&15);
            for(int y=bottom;y<=29;y++){
                int id=col.ids[at+((world.y+y)<<8)];
                if(id==0)continue;
                int code=village.FinishAt(world.x,world.y+y,world.z,(byte)id);
                var finish=code<0?(Finish)(-code):lib.materials[id].name switch{
                    "Wood"=>Finish.Log,"Dirt" when y==0=>z<1&&Math.Abs(x-r.width/2)<4?Finish.Dust:Finish.Olive,
                    "Dirt"=>y< -3?Finish.Umber:Finish.Oak,"Stone"=>Finish.Ash,"Water"=>Finish.GlassBlue,
                    "Steel"=>Finish.CastIron,_=>Finish.Sage};
                cells[new Vector3Int(x-r.width/2,y,z)]=VillagePalette.Color(finish);
            }
        }
        var front=village.LotPoint(address,lot.threshold)+Vector3Int.up;
        foreach(var door in village.utilityDoors){
            if(door.anchor+door.across*(VillagePlan.YardDoorHalf+1)!=front)continue;
            foreach(var b in door.door.blocks){
                var p=Vector3Int.RoundToInt(b.min);
                cells[new Vector3Int(p.x-VillagePlan.YardDoorHalf,p.y+1,1)]=VillagePalette.Color((Finish)b.houseFinish);
            }
        }
        var origin=village.LotPoint(address,r.min);
        var along=village.LotPoint(address,r.min+Vector2Int.right)-origin;
        var inward=village.LotPoint(address,r.min+Vector2Int.up)-origin;
        foreach(var item in h.shedItems)foreach(var b in item.model.blocks){
            var block=Vector3Int.RoundToInt(b.min);
            var p=item.World(block)-origin;
            int x=p.x*along.x+p.z*along.z,z=p.x*inward.x+p.z*inward.z;
            if(x<0||x>=r.width||z<0||z>=r.height)continue;
            cells[new Vector3Int(x-r.width/2,p.y,z)]=VillagePalette.Color(item.paint?[block.x,block.y,block.z]??Finish.Walnut);
        }
        for(int pass=0;pass<2;pass++){
            bool cut=pass==1;
            var part=cells.Where(kv=>cut?kv.Key.x<=0:kv.Key.y>=-1).ToDictionary(kv=>kv.Key,kv=>kv.Value);
            float scale=cellar?9.25f:14.4f;
            float sin=cut?.91f:.63f,cos=Mathf.Sqrt(1-sin*sin);
            float lift=cut?.29f:.49f;
            Vector2 X=new(cos*scale,-sin*scale*lift),Z=new(sin*scale,cos*scale*lift),
                Y=new(0,scale*Mathf.Sqrt(1-lift*lift));
            var center=new Vector2(half*(pass+.5f),height*.5f)-X*(cut?-r.width*.25f:.5f)-
                Y*(cut?(cellar?1:7):12)-Z*(r.height*.5f-1);
            void Face(Vector2 pt,Vector2 u,Vector2 v,Color color,float light)
            {
                float inv=1/(u.x*v.y-u.y*v.x);
                var min=Vector2Int.FloorToInt(pt+Vector2.Min(u,Vector2.zero)+Vector2.Min(v,Vector2.zero));
                var max=Vector2Int.CeilToInt(pt+Vector2.Max(u,Vector2.zero)+Vector2.Max(v,Vector2.zero));
                for(int j=Math.Max(0,min.y);j<Math.Min(max.y,height);j++)
                for(int i=Math.Max(pass*half,min.x);i<Math.Min(max.x,(pass+1)*half);i++){
                    float a=i+.5f-pt.x,b=j+.5f-pt.y;
                    float l=(a*v.y-b*v.x)*inv,t=(b*u.x-a*u.y)*inv;
                    if(l<-.001f||l>1.001f||t<-.001f||t>1.001f)continue;
                    Color c=color*(light+.04f*t);c.a=1;pixels[i+j*half*2]=c;
                }
            }
            foreach(var entry in part.OrderBy(kv=>kv.Key.x+kv.Key.y-kv.Key.z)){
                var p=entry.Key;
                var point=center+X*p.x+Y*p.y+Z*p.z;
                Color color=entry.Value;
                // Затемняем внутренние поверхности, чтобы читались прорезь двери,
                // нижние ступени и глубина ямы. Свежая плоскость среза остаётся светлой.
                if((!cut||p.x!=0)&&p.z>1&&Math.Abs(p.x)<(cellar&&p.z>=29?11:6)){
                    int roof=cellar?Math.Clamp(35-p.z,0,19):19;
                    if(p.y<roof){
                        float light=cut?.78f:.38f;
                        if(!cellar&&p.y<0)light=.43f;
                        color*=light;
                    }
                }
                if(!part.ContainsKey(p+Vector3Int.right))Face(point+X,Z,Y,color,.74f);
                if(!part.ContainsKey(p+Vector3Int.back))Face(point,X,Y,color,.93f);
                if(!part.ContainsKey(p+Vector3Int.up))Face(point+Y,X,Z,color,1.08f);
            }
        }
        var tex=new Texture2D(half*2,height,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
        tex.SetPixels32(pixels);tex.Apply();return tex;
    }

    public static void Sheet()
    {
        var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var village=new VillagePlan(catalog,lib,777,false,55,6,null,new VillageCatalog{controlStreet=true},new EstateSettings());
        foreach(var kind in new[]{K.Privy,K.Cellar}){
            var b=village.InspectEstate(0).buildings.First(x=>x.kind==kind);
            var tex=Draw(village,0,b);
            File.WriteAllBytes("Library/"+kind+".png",tex.EncodeToPNG());
            DestroyImmediate(tex);
        }
    }
}
