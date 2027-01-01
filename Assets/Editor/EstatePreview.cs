using System;
using UnityEditor;
using System.Linq;
using UnityEngine;

internal static class EstatePreview
{
    internal static void Thumbnail(HousePlan h,Rect rect,bool selected)
    {
        float s=Math.Min((rect.width-4)/h.estate.width,56f/h.estate.depth);
        float x=rect.center.x-s*h.X,y=rect.y+4;
        foreach(var room in h.estate.rooms){
            if(room.floor!=0)continue;
            var b=room.rect;
            EditorGUI.DrawRect(new Rect(x+b.x*s,y+b.y*s,b.width*s,b.height*s),selected?
                new Color(.88f,.58f,.24f):room.cold?new Color(.37f,.47f,.51f):new Color(.43f,.65f,.54f));
        }
    }

    // Ортографическая проекция тех же клеток и моделей, что получит WorldColumn.
    // Буфер глубины позволяет осматривать постройку без сцены и видеокарты.
    internal static Texture2D Draw(VillagePlan village,int address,int mode,bool routes,float angle)
    {
        var h=village.houses[address];var p=h.estate;
        bool iso=mode>=4, yard=mode==0;
        var land=village.InspectEstate(address);
        int origin=yard?26-land.front.Min():0;
        int width=yard?land.width+32:iso?680:p.width*5+24;
        int height=yard?origin+land.front.Max()+land.depth+Math.Max(0,land.skew)+15:iso?620:p.depth*5+24;
        var pixels=new Color32[width*height];var depth=new float[pixels.Length];
        Array.Fill(depth,float.MinValue);
        Array.Fill(pixels,yard?new Color32(143,161,111,255):new Color32(41,49,49,255));
        const int scale=5;
        void Paint(int x,int y,float z,Color32 tint,int size=1){
            for(int j=y;j<y+size;j++)for(int i=x;i<x+size;i++){
                if((uint)i>=width||(uint)j>=height)continue;
                int index=i+j*width;
                if(depth[index]<=z){depth[index]=z;pixels[index]=tint;}
            }
        }
        void Box(RectInt r,Finish color,float order=0){
            for(int z=0;z<r.height;z++)for(int x=0;x<r.width;x++){
                bool edge=x==0||z==0||x==r.width-1||z==r.height-1;
                Paint(16+r.x+x,origin+r.y+z,order,VillagePalette.Color(edge?Finish.Umber:color));
            }
        }
        if(yard){
            for(int i=0;i<land.width;i++){
                int near=origin+land.front[i],far=land.depth+i*land.skew/land.width;
                for(int j=near-25;j<near-10;j++)Paint(i+16,j,0,VillagePalette.Color(Finish.Dust));
                if(Math.Abs(i-land.gate)>6)Paint(i+16,near,1,VillagePalette.Color(Finish.Walnut),2);
                Paint(i+16,near+far,1,VillagePalette.Color(Finish.Walnut),2);
                if(i==0||i==land.width-1)for(int j=0;j<=far;j++)Paint(i+16,j+near,1,VillagePalette.Color(Finish.Walnut));
                if(i>57&&i<58+p.rows*6&&i%6<3)for(int j=188;j<far-9;j++)
                    Paint(i+16,near+j,0,VillagePalette.Color(Finish.Log));
            }
            if(routes)foreach(var (a,b) in land.paths){
                int n=Math.Max(1,Mathf.CeilToInt((a-b).magnitude));
                for(int j=0;j<=n;j++){
                    var t=Vector2Int.RoundToInt(Vector2.Lerp(a,b,(float)j/n));
                    Paint(14+t.x,origin-2+t.y,1,VillagePalette.Color(Finish.Cream),5);
                }
            }
            Box(land.home,h.HasRoof?Finish.Oxide:Finish.Ash,2);
            if(h.condition!=HousePlan.Condition.Vacant){
                Box(land.shed,Finish.Slate,2);Box(land.bath,Finish.Zinc,2);
                Box(land.wood,Finish.Oak,2);Box(new RectInt(land.well.x-8,land.well.y-8,17,17),Finish.GlassBlue,2);
            }
            foreach(var b in land.buildings){
                bool privy=b.kind==VillagePlan.ServiceKind.Privy,cellar=b.kind==VillagePlan.ServiceKind.Cellar;
                Box(b.rect,privy?Finish.Ochre:cellar?Finish.Pine:Finish.Sage,2);
                if(!privy&&!cellar)continue;
                int x=16+b.threshold.x,y=origin+b.rect.y;
                for(int off=-4;off<=4;off++)Paint(x+off,y,3,VillagePalette.Color(Finish.Cream),2);
                if(cellar){
                    for(int i=1;i<30;i++)Paint(x,y+i,3,VillagePalette.Color(Finish.Log),2);
                }else{
                    for(int i=-3;i<=3;i++)for(int j=-3;j<=3;j++)
                        if(Math.Abs(i)+Math.Abs(j)<=3)Paint(x+i,y+9+j,3,VillagePalette.Color(Finish.Walnut));
                }
            }
            foreach(var pen in land.pens)Box(pen.bounds,Finish.Hay,2);
        }
        else{
            float sin=Mathf.Sin(angle*Mathf.Deg2Rad),cos=Mathf.Cos(angle*Mathf.Deg2Rad);
            int lo=mode==2&&p.Double?EstatePlan.Storey:0;
            int hi=mode is 1 or 2 or 5?lo+17:h.Layers;
            void Voxel(int x,int y,int z,Color32 tint){
                if(y<lo||y>=hi)return;
                if(!iso)Paint(12+(x+h.X)*scale,12+(z+h.Z)*scale,y,tint,scale);
                else{
                    float a=cos*x+sin*z,b=cos*z-sin*x;
                    int u=width/2+(int)(a*4.25f),v=height/2+(int)((b*.60f+(y-28)*.8f)*4.25f);
                    Paint(u,v,.6f*y-.8f*b,tint,6);
                }
            }
            for(int z=-h.Z;z<=h.Z;z++)
            for(int x=-h.X;x<=h.X;x++)
            for(int y=hi-1;y>=lo;y--){
                byte id=h.At(x,y,z);
                if(id==0)continue;
                int code=h.Coating(x,y,z,id);
                int paint=code<0?-code:0;
                for(int i=0;paint==0&&i<4;i++)paint=(code>>(i*6))&63;
                var tint=VillagePalette.Color(paint>0?(Finish)paint:y==0?Finish.Boards:Finish.Umber);
                if(!iso&&mode is 1 or 2&&y==hi-1)tint=new Color32(62,49,39,255);
                if(y+1<hi&&h.At(x,y+1,z)!=0)tint=MapColors.Tint(tint,-22);
                Voxel(x,y,z,tint);
                if(!iso)break;
            }
            if(iso||mode==3){
                for(int z=-h.Z-11;z<=h.Z+11;z++)
                for(int x=-h.X-1;x<=h.X+1;x++){
                    if(Math.Abs(x)<h.X&&Math.Abs(z)<h.Z)continue;
                    var point=h.World(x,0,z);
                    if(h.Porch(point.x,point.z,out int roof)){
                        Voxel(x,0,z,VillagePalette.Color(Finish.Oak));
                        if(roof>0){
                            Voxel(x,roof-1,z,VillagePalette.Color(Finish.Cream));
                            Voxel(x,roof,z,VillagePalette.Color(Finish.Pine));
                        }
                    }
                    if(h.WindowLedge(point.x,point.z,out int crown)){
                        Voxel(x,8,z,VillagePalette.Color(Finish.Cream));
                        for(int y=22;y<=crown;y++)Voxel(x,y,z,VillagePalette.Color(Finish.Cream));
                    }
                }
            }
            foreach(var it in h.items)foreach(var block in it.model.blocks){
                var v=Vector3Int.RoundToInt(block.min);
                var a=h.Local(it.World(v));
                var tint=it.paint?[v.x,v.y,v.z]??(Finish)block.houseFinish;
                Voxel(a.x,a.y,a.z,VillagePalette.Color(tint==Finish.Raw?Finish.Oak:tint));
            }
            if(routes&&mode is 1 or 2)foreach(var r in p.rooms)if(r.floor*EstatePlan.Storey==lo)
                Paint(9+r.target.x*scale,9+r.target.y*scale,90,VillagePalette.Color(Finish.Signal),10);
        }
        var image=new Texture2D(width,height,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Point};
        image.SetPixels32(pixels);image.Apply();return image;
    }
}
