using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

// One read-only kit per sex/build. No Unity objects are created for inactive people.
internal sealed class ResidentKit
{
    readonly struct Stamp
    {
        readonly int[] runs;
        public Stamp(BinaryReader reader)
        {
            runs=new int[reader.ReadInt32()*2];
            for(int i=0;i<runs.Length;i++) runs[i]=reader.ReadInt32();
        }
        public void Apply(ushort[] field)
        {
            for(int i=0;i<runs.Length;i+=2)
            {
                int start=runs[i], data=runs[i+1], end=start+(int)((uint)data>>16);
                for(int j=start;j<end;j++)field[j]=(ushort)data;
            }
        }
    }

    static readonly ResidentKit[] kits=new ResidentKit[6];
    public static ResidentKit For(ResidentLook look)
    {
        int i=(int)look.build;
        return kits[i]??=new ResidentKit((look.Woman?"F":"M")+(i%3+1),look.BaseHeight);
    }

    readonly Stamp basis;
    readonly Stamp[][] layers;
    readonly Color32[] palette;
    readonly int[] first=new int[3];
    readonly Color32[][][] dyes=new Color32[3][][];
    public readonly Vector3Int[] pivots=new Vector3Int[16];
    static Color32[] Colors(BinaryReader r)
    {
        var colors=new Color32[r.ReadInt32()];
        for(int i=0;i<colors.Length;i++)colors[i]=new Color32(r.ReadByte(),r.ReadByte(),r.ReadByte(),255);
        return colors;
    }

    ResidentKit(string id,int height)
    {
        var resource=Resources.Load<TextAsset>("Residents/"+id);
        if(!resource)throw new FileNotFoundException("Отсутствует основа "+id);
        using var stream=new MemoryStream(resource.bytes);
        using var data=new GZipStream(stream,CompressionMode.Decompress);
        using var r=new BinaryReader(data);
        if(r.ReadInt32()!=1 || r.ReadInt32()!=height)throw new InvalidDataException(id);
        for(int i=1;i<=15;i++)pivots[i]=new Vector3Int(r.ReadInt32(),r.ReadInt32(),r.ReadInt32());
        palette=Colors(r);
        for(int i=0;i<3;i++)
        {
            first[i]=r.ReadInt32();
            dyes[i]=new Color32[r.ReadInt32()][];
            for(int j=0;j<dyes[i].Length;j++)dyes[i][j]=Colors(r);
        }
        basis=new Stamp(r);
        layers=new Stamp[r.ReadInt32()][];
        for(int i=0;i<layers.Length;i++)
        {
            layers[i]=new Stamp[r.ReadInt32()];
            for(int j=1;j<layers[i].Length;j++)layers[i][j]=new Stamp(r);
        }
    }

    public void Head(ResidentLook l,ushort[] field)
    {
        Array.Clear(field,0,field.Length);
        basis.Apply(field);
        void Apply(int slot,int style)
        {
            if(style!=0)layers[slot][style].Apply(field);
        }
        Apply(2,(int)l.jaw);
        Apply(3,(int)l.eyes); Apply(4,(int)l.nose); Apply(5,(int)l.ears);
        Apply(6,(int)l.hair); Apply(7,(int)l.beard); Apply(8,(int)l.hat);
    }

    static string Name(int i) => i switch {
        0=>"Воздух", <9=>"Кожа", <12=>"Глаза", <19=>"Волосы", <26=>"Верх",
        <32=>"Головной убор", <39=>"Низ", <46=>"Обувь", <51=>"Хлопок", <55=>"Пуговица",
        55=>"Мягкие ткани",56=>"Кости",57=>"Мозг",58=>"Левое лёгкое",59=>"Правое лёгкое",
        60=>"Сердце",61=>"Печень",62=>"Желудок",63=>"Кишечник",64=>"Позвоночник",65=>"Таз",_=>"Новая ткань"
    };

    internal Color32[] SurfaceColors(ResidentLook look)
    {
        var colors=(Color32[])palette.Clone();
        colors[55]=new Color32(149,85,81,255); // Contrast with blue work clothes in section view.
        void Dye(int i,int variant)=>dyes[i][variant].CopyTo(colors,first[i]);
        Dye(0,(int)look.tone);Dye(1,(int)look.upper);Dye(2,(int)look.lower);
        return colors;
    }

    public MaterialLibrary Palette(ResidentLook look)
    {
        var library=ScriptableObject.CreateInstance<MaterialLibrary>();
        library.name="Палитра жителя";
        var colors=SurfaceColors(look);
        for(int i=0;i<colors.Length;i++)
            library.materials.Add(new MatDef {id=i,color=colors[i],name=Name(i)+" "+i,
                colorVariation=0,kind=i==0?MatKind.Empty:MatKind.Solid});
        GrowthBody.AddTissues(library,true);
        return library;
    }
}
