using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using UnityEngine;
using Block=BlockModel.Block;

// Value-only snapshots for worker checkpoints and exchange events. Keep exact
// coordinates (animal models need not have their origin on the human lattice).
internal static class GrowthSnapshot
{
    internal static int packCount,unpackCount;
    internal static byte[] Pack(GrowthBody body,bool includeLoss=true)
    {
        System.Threading.Interlocked.Increment(ref packCount);
        using var buffer=new MemoryStream();
        using(var stream=new DeflateStream(buffer,System.IO.Compression.CompressionLevel.Fastest,true))
        using(var w=new BinaryWriter(stream))
        {
            void Point(Vector3 p){w.Write(p.x);w.Write(p.y);w.Write(p.z);}
            void Blocks(List<Block> list)
            {
                w.Write(list.Count);
                foreach(var b in list)
                {
                    Point(b.min);w.Write((ushort)b.partId);w.Write((byte)b.divisions);w.Write((ushort)b.materialId);
                    w.Write((byte)(b.slope.x+1+3*(b.slope.y+1)+9*(b.slope.z+1)));
                    w.Write(b.clothPin);w.Write(b.houseFinish);
                }
            }
            w.Write(GrowthCatalog.Version);w.Write(body.human);w.Write(body.scale);
            w.Write(body.baseVolume);w.Write(body.next);w.Write(body.fingers);Point(body.grip);
            w.Write(body.nodes.Count);
            foreach(var n in body.nodes.Values)
            {
                w.Write(n.id);w.Write(n.parent);w.Write(n.side);w.Write((int)n.kind);w.Write(n.coating);
                w.Write(n.title??"");w.Write(n.program??"");
                Point(n.pivot);Point(n.low);Point(n.high);Point(n.axis);
                w.Write(n.control);w.Write(n.injury);w.Write(n.force);w.Write(n.armor);
                w.Write(n.capacity);w.Write(n.fill);
                w.Write(n.present);w.Write(n.mature);w.Write(n.foot);w.Write(n.hand);
                w.Write(n.eye);w.Write(n.mouth);w.Write(n.borrowed);
            }
            Blocks(body.blocks);
            w.Write(includeLoss?body.lost.Count:0);
            if(includeLoss)foreach(var p in body.lost){w.Write(p.Key);Blocks(p.Value);}
            // Optional extension. Existing version 4 snapshots end after lost.
            w.Write((byte)2);Point(body.tissueScale);w.Write(body.baseMass);
        }
        return buffer.ToArray();
    }

    internal static GrowthBody Unpack(byte[] bytes,BodyMaterials materials=null)
    {
        System.Threading.Interlocked.Increment(ref unpackCount);
        using var stream=new DeflateStream(new MemoryStream(bytes),CompressionMode.Decompress);
        using var r=new BinaryReader(stream);
        Vector3 Point()=>new(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        int Count(int max)
        {
            int k=r.ReadInt32();
            if(k<0 || k>max)throw new InvalidDataException("Неверная длина снимка");
            return k;
        }
        int remaining=4000000;
        List<Block> Blocks()
        {
            int count=Count(remaining);remaining-=count;
            var list=new List<Block>(count);
            for(int i=0;i<count;i++)
            {
                var b=new Block{min=Point(),partId=r.ReadUInt16(),divisions=r.ReadByte(),materialId=r.ReadUInt16()};
                if(b.divisions is not (1 or 2 or 4 or 8 or 16))throw new InvalidDataException("Масштаб ткани");
                int s=r.ReadByte();b.slope=new Vector3Int(s%3-1,s/3%3-1,s/9-1);
                b.clothPin=r.ReadBoolean();b.houseFinish=r.ReadByte();list.Add(b);
            }
            return list;
        }
        if(r.ReadInt32()!=GrowthCatalog.Version)throw new InvalidDataException("Версия снимка");
        var body=new GrowthBody{human=r.ReadBoolean(),scale=r.ReadSingle(),baseVolume=r.ReadInt64(),
            next=Count(512),fingers=Count(8),grip=Point()};
        int total=Count(body.next);
        for(int i=0;i<total;i++)
        {
            var n=new GrowthBody.Node{id=Count(body.next-1),parent=Count(body.next-1),side=r.ReadInt32(),
                kind=(GrowthKind)r.ReadInt32(),coating=r.ReadInt32(),title=r.ReadString(),program=r.ReadString(),
                pivot=Point(),low=Point(),high=Point(),axis=Point(),control=r.ReadSingle(),
                injury=r.ReadSingle(),force=r.ReadSingle(),armor=r.ReadSingle(),capacity=r.ReadSingle(),fill=r.ReadSingle(),
                present=r.ReadBoolean(),mature=r.ReadBoolean(),foot=r.ReadBoolean(),hand=r.ReadBoolean(),
                eye=r.ReadBoolean(),mouth=r.ReadBoolean(),borrowed=r.ReadBoolean()};
            if(n.program=="")n.program=null;
            body.nodes.Add(n.id,n);
        }
        body.blocks=Blocks();
        int lost=Count(total);
        for(int i=0;i<lost;i++)body.lost.Add(Count(body.next-1),Blocks());
        int extension=stream.ReadByte();
        if(extension is 1 or 2)
        {
            body.tissueScale=Point();
            for(int i=0;i<3;i++)if(!(body.tissueScale[i]>=0 && body.tissueScale[i]<=3))
                throw new InvalidDataException("Параметры телосложения");
        }
        else if(extension!=-1)throw new InvalidDataException("Расширение снимка");
        body.materials=materials??BodyMaterials.Default;
        // У старых снимков известен только начальный объём.
        body.baseMass=extension==2?r.ReadInt64():checked(body.baseVolume*1000);
        if(body.baseMass<=0)throw new InvalidDataException("Исходная масса тела");
        body.Measure();GrowthSeries.Validate(body);
        return body;
    }
}
