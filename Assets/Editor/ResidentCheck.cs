using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

// Run with a graphics device. Generated reviews go only to Logs.
public static class ResidentCheck
{
    [MenuItem("Tools/Cell Automate 3D/Снимки генератора жителей")]
    public static void Photos()
    {
        var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        var template=AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/Механик 3.asset");
        var census=ResidentRoster.Read(null,777,lib);
        var vasily=census.Single(r=>r.name=="Василий");
        using var portrait=new ResidentPortrait();
        Directory.CreateDirectory("Logs");
        void Page(string name,int width,int h,int count,Action<Texture2D> draw)
        {
            var page=new Texture2D(count*width,h,TextureFormat.RGB24,false);
            try
            {
                draw(page);
                page.Apply();
                File.WriteAllBytes("Logs/"+name+".png",page.EncodeToPNG());
            }
            finally{Object.DestroyImmediate(page);}
        }
        void Add(Texture2D page,int x,int width,ResidentLook l,float yaw,float pitch,bool face=false,
            ResidentModel.View view=ResidentModel.View.Внешность,ResidentMorph morph=default,float frame=0)
        {
            portrait.Set(ResidentModel.Create(l,morph,template,view),frame>0?frame:(l.Height+morph.extra)/16f);
            var shot=portrait.Photo(width,page.height,yaw,pitch,face);
            try
            {
                var pixels=shot.GetPixels32();
                if(pixels.Select(c=>c.GetHashCode()).Distinct().Take(8).Count()<8)
                    throw new InvalidOperationException("Пустой кадр "+l.build);
                page.SetPixels32(x,0,width,page.height,pixels);
            }
            finally{Object.DestroyImmediate(shot);}
        }
        Page("Vasily",380,760,4,page=>
        {
            Add(page,0,380,vasily.look,210,6);
            Add(page,380,380,vasily.look,270,0);
            Add(page,760,380,vasily.look,180,0,false,ResidentModel.View.Срез);
            Add(page,1140,380,vasily.look,204,5,false,ResidentModel.View.Органы);
        });
        Page("Bodies",284,650,6,page=>
        {
            for(int i=0;i<6;i++)
            {
                var person=census.First(r=>(int)r.look.build==i);
                Add(page,i*284,284,person.look,198,5,frame:13.6f);
            }
        });
        Page("Heights",284,640,5,page=>
        {
            var l=vasily.look;
            for(int i=0;i<3;i++)
            {
                l.heightOffset=5*(i-1);
                Add(page,i*284,284,l,190,2,frame:14.5f);
            }
            l.heightOffset=0;
            Add(page,852,284,l,190,2,false,ResidentModel.View.Внешность,ResidentMorph.Preview(l,null,2,0),14.5f);
            Add(page,1136,284,l,190,2,false,ResidentModel.View.Внешность,ResidentMorph.Preview(l,null,0,2),14.5f);
        });
        Page("Faces",460,490,3,page=>
        {
            Add(page,0,460,vasily.look,205,5,true);
            Add(page,460,460,census.First(r=>r.name=="Мария").look,182,5,true);
            Add(page,920,460,census.First(r=>r.name=="Анна").look,208,5,true);
        });
        Debug.Log($"PASS Resident photos · {census.Length} · Василий {vasily.look.build} {vasily.look.Height}/16");
    }
}
