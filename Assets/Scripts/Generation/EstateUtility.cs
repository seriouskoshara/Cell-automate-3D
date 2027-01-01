using System;
using System.Collections.Generic;
using UnityEngine;
using K=VillagePlan.ServiceKind;
using C=HousePlan.Condition;

internal sealed partial class VillagePlan
{
    internal const int YardDoorHalf=4,YardDoorHeight=17,CellarDepth=20;
    internal const int ShelfZ=30,LowerShelf=6-CellarDepth,ShelfPitch=6;
    internal readonly List<(Vector3Int anchor,Vector3Int across,BlockModel door)> utilityDoors=new();

    internal static int CellarFloor(int z)=>-Math.Clamp(z-8,0,CellarDepth);
    internal Vector3Int LotPoint(int lot,Vector2Int point)=>YardPoint(plots[lot],point);

    sealed partial class Plot
    {
        internal void FitYardDoors(VillagePlan village,HouseCatalog catalog)
        {
            if(house.condition>=C.Ruin)return;
            // Положительный поворот вокруг Y всегда выводит полотно во двор.
            var along=lane.vertical?Vector3Int.forward:Vector3Int.right;
            var across=along*(lane.vertical?-side:side);
            foreach(var b in buildings){
                if(b.kind is not (K.Cellar or K.Privy))continue;
                if(house.condition==C.Abandoned&&pick(661+(int)b.kind,3)==0)continue;
                var center=YardPoint(this,b.threshold)+Vector3Int.up;
                village.utilityDoors.Add((center-across*(YardDoorHalf+1),across,
                    b.kind==K.Privy?catalog.privyDoor:catalog.cellarDoor));
            }
        }

        // Свес по клетке кругом. За дверью остаётся площадка глубиной десять
        // клеток. Очко и выгреб уже персонажа, встать ногами в яму нельзя.
        void Privy(ServiceLot lot,int x,int z,ref YardColumn c,VillagePlan v)
        {
            int dx=Math.Abs(x-lot.rect.width/2);
            if(z>=11&&z<=16&&dx<=4){
                bool lining=z==11||z==16||dx==4;
                c.Put(-10,v.rock,Finish.PaverDark);
                c.Stack(-9,-1,lining?v.wood:(byte)0,Finish.Walnut);
            }
            if(house.condition>=C.Ruin)return;
            bool gable=(house.seed&8)!=0;
            int board=dx==6?z:x;
            bool painted=house.condition==C.InUse&&(house.seed&3)==0;
            var siding=painted?(board%4==0?Finish.Pine:Finish.Teal):
                board%3==0?Finish.Umber:(house.seed&1)==0?Finish.Ash:Finish.Oak;
            int roof=gable?23-dx/2:23-z/5;
            if(z>=1&&z<=16&&dx<=6){
                bool hole=dx<=1&&z is 13 or 14;
                c.Put(0,hole?(byte)0:v.wood,Finish.Boards);
                if(dx==6||z==1||z==16){
                    int first=z==1&&dx<=YardDoorHalf?YardDoorHeight+1:1;
                    c.Stack(first,roof-1,v.wood,siding);
                    if(z==1&&dx<=5)c.Stack(first,YardDoorHeight+1,v.wood,Finish.Umber);
                    if(dx==6&&z>=6&&z<=9)c.Put(15,0);
                    if(z==16&&dx<4&&v.steel!=0)c.Put(3,v.steel,Finish.Ridge);
                }else if(z>=12){
                    if(z==12||z==15||dx==5)c.Stack(1,3,v.wood,Finish.Oak);
                    if(!hole)c.Put(4,v.wood,Finish.Boards);
                }
            }
            c.Put(roof-1,v.wood,siding);
            c.Put(roof,gable?v.rock:v.steel,(house.seed&16)==0?Finish.Slate:Finish.Zinc);
            if(x==11&&z==15){
                c.Stack(1,roof+4,v.steel,Finish.Ridge);
                c.Put(roof+5,v.wood,Finish.Umber);
            }
        }

        // Погребица стоит на отдельном пятне. Дверь на уровне двора, затем
        // площадка, крутой закрытый сход и расширение в земляную камеру.
        // Перекрытие опускается с задержкой на длину тела идущего человека.
        void Cellar(ServiceLot lot,int x,int z,ref YardColumn c,VillagePlan v)
        {
            int dx=Math.Abs(x-lot.rect.width/2);
            bool fallen=house.condition>=C.Ruin;
            bool flood=house.condition==C.Abandoned&&house.estate?.cause==EstatePlan.Loss.Flood;
            bool chamber=z>=29;
            int wall=chamber?11:6;
            int floor=CellarFloor(z);
            int beam=Math.Clamp(35-z,0,19);
            int mound=Math.Max(0,Math.Min(Math.Min(z-2,48-z),Math.Min(12-dx,5)));
            var turf=(x+z)%5==0?Finish.Moss:Finish.Meadow;
            if(fallen){
                c.Stack(1,mound,v.dirt,turf);
                if(z<=14&&dx<=6&&(dx==6||z==1))c.Stack(1,2+(x+z)%4,v.wood,Finish.Ash);
                if(z>=5&&z<=13&&dx<=4)c.Put(mound+1,(x+z)%3==0?v.rock:v.wood,Finish.Dust);
                return;
            }
            if(dx<=wall&&z>=1&&z<=47){
                bool solid=dx==wall||z==47||z==29&&dx>=6;
                c.Put(floor,floor==0||!chamber?v.wood:v.rock,chamber?Finish.PaverDark:Finish.Boards);
                int ceiling=chamber?0:beam;
                // Лоб над последними ступенями оставляет просвет до нижней площадки.
                if(chamber&&dx<=5)ceiling=beam;
                if(solid||z==1&&dx>YardDoorHalf){
                    if(chamber)c.Stack(floor+1,ceiling-1,v.rock,Finish.Paver);
                    else for(int y=floor+1;y<ceiling;y++)
                        c.Put(y,v.wood,z==1&&dx==5?Finish.Umber:y%3==0?Finish.Walnut:Finish.Log);
                }
                else{
                    c.Stack(floor+1,ceiling-1,0);
                    if(flood&&floor< -15)c.Stack(floor+1,-15,v.water);
                }
                // Две полки на стойках у боковой стены. На них ставим
                // отдельные тела банок, не встраивая их в колонку.
                if(x>=2&&x<=5&&z>=ShelfZ&&z<=ShelfZ+6){
                    if(x==2&&(z==ShelfZ||z==ShelfZ+6))c.Stack(floor+1,LowerShelf+ShelfPitch,v.wood,Finish.Walnut);
                    c.Put(LowerShelf,v.wood,Finish.Oak);c.Put(LowerShelf+ShelfPitch,v.wood,Finish.Oak);
                }
                if(z==1)c.Stack(YardDoorHeight+1,ceiling-1,v.wood,Finish.Umber);
                c.Put(ceiling,v.wood,Finish.Boards);
                if(chamber&&ceiling==0)c.Stack(1,mound,v.dirt,turf);
            }else if(mound>0)c.Stack(1,mound,v.dirt,turf);
            if(dx<=7&&z<=35){
                int ridge=beam+1+(7-dx)/2;
                if(z>=1&&dx<=6){
                    c.Stack(beam,ridge-1,v.wood,Finish.Log);
                    if(z>28&&dx==6)c.Stack(1,beam,v.wood,Finish.Walnut);
                }
                c.Put(ridge-1,v.wood,Finish.Log);
                c.Put(ridge,(house.seed&16)==0?v.rock:v.wood,(house.seed&16)==0?Finish.Slate:Finish.Walnut);
            }
            // Над перекрытием видна только задернованная насыпь и отдушина.
            if(mound>0&&(dx>7||z>35||beam+1+(7-dx)/2<mound)){
                int start=dx<=7&&z<=35?beam+2+(7-dx)/2:1;
                c.Stack(start,mound,v.dirt,turf);
            }
            if(x==19&&z==40){c.Stack(0,9,v.steel,Finish.Ridge);c.Put(10,v.wood,Finish.Umber);}
        }
    }
}
