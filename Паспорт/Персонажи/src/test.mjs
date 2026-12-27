import fs from 'node:fs';
import assert from 'node:assert/strict';
import {examples,wardrobe,receive,message,slots,exampleBindings} from './plan.mjs';
import {buildModel,layer} from './pack.mjs';
import {split,anchor} from './split.mjs';

const list=wardrobe(777,examples);
assert.deepEqual(list,wardrobe(777,[...examples].reverse()).reverse());
assert.equal(list[2].nose,list[3].nose);
assert.equal(list[4].nose,list[3].nose);
const altered=structuredClone(examples);
altered[3].lock.hair='part';
altered[3].lock.hairTone='brown';
const family=wardrobe(777,altered);
for(let i of [2,4]) assert.deepEqual(family[i],list[i]);
assert.throws(()=>wardrobe(10,[{id:2,parents:[3]},{id:3,parents:[2]}]));
const m=message(7,3,{Haste:2}), saved=receive(7,null,m);
assert.equal(receive(7,saved,m),saved);
assert.equal(receive(7,saved,message(7,1,{})),saved);
assert.throws(()=>receive(2,null,m));
assert.throws(()=>receive(7,saved,message(7,3,{})));
assert.throws(()=>receive(7,saved,{...m,revision:4,changes:[]}));
assert.throws(()=>receive(7,saved,{...m,revision:4,changes:m.changes.concat(m.changes)}));
assert.throws(()=>receive(7,saved,{...m,version:11}));
assert.throws(()=>message(7,1,{},[{target:'oops',source:'unknown',perLevel:1}]));
assert.deepEqual(saved.dirty,['legs.girth','legs.length']);
assert.equal(receive(7,saved,message(7,4,{})).values['legs.girth'],0);
assert.deepEqual(message(7,3,{Haste:2},[...exampleBindings].reverse()),m);
assert.equal(message(7,4,{Haste:2},[...exampleBindings,{source:'Haste',target:'legs.girth',perLevel:10}]).changes[2].permille,200);
const json=(id,k)=>JSON.parse(fs.readFileSync('output/'+id+'/'+k+'.json'));
function check(field,region,blocks,info,name){
 const {bounds,height,organs}=info;
 assert.equal(bounds[0][1],0);assert.equal(bounds[1][1],height);
 const mask=new Uint8Array(field.length),parts=new Set();
 const offsets=[-1,1,-96,96,-layer,layer];
 for(let i=0;i<field.length;i++) if(field[i]){
   if(region[i])for(let off of offsets)assert(field[i+off],name+' protruding organ');
   if(mask[i])continue;
   const p=field[i]>>8;
   assert(!parts.has(p),name+' detached part '+p);
   parts.add(p);mask[i]=1;
   let q=[i];
   for(let j=0;j<q.length;j++)for(let d of offsets){
      let k=q[j]+d;
      if(!mask[k]&&field[k]>>8===p){mask[k]=1;q.push(k)}
   }
 }
 assert.equal(parts.size,14);
 const raw=new Uint16Array(field.length), sums=organs.map(()=>0);
 for(const [x,y,z,r,mat,p,t] of blocks){
   assert([1,2,4,8,16].includes(r));
   sums[t]+=r**3;
   for(let u=0;u<r;u++)for(let j=0;j<r;j++)for(let k=0;k<r;k++){
     const i=x+48+u+(z+48+j)*96+(y+k)*layer;
     assert.equal(raw[i],0);raw[i]=(p<<8)+mat;assert.equal(region[i],t);
   }
 }
 assert.deepEqual(field,raw);
 assert.deepEqual(sums,organs.map(o=>o.volume));assert(sums.every(v=>v>0));
}
for(const id of ['M1','M2','M3','F1','F2','F3','BaseM1','BaseM2','BaseM3','BaseF1','BaseF2','BaseF3','Chest','Run']){
 const info=json(id,'anatomy'), blocks=json(id,'blocks');
 const data=fs.readFileSync('output/'+id+'/field.dat');
 const region=fs.readFileSync('output/'+id+'/zones.dat');
 check(new Uint16Array(data.buffer,data.byteOffset,data.length/2),region,blocks,info,id);
 if(id.length===2||id==='Run'){
   const base=id==='Run'?'M2':'Base'+id;
   const other=fs.readFileSync('output/'+base+'/zones.dat');
   const dy=info.height-json(base,'anatomy').height;
   for(let i=0;i<other.length;i++){
     let a=other[i],b=region[i+dy*layer];
     if((a>=3&&a<=9)||(b>=3&&b<=9))assert.equal(a,b,id+' organ moved at '+i);
   }
 }
 console.log(id,info.height,blocks.length,'OK');
}
for(const look of list){
 const {field,region,blocks,info}=buildModel(look,receive(8,null,message(8,2,{'example.endurance':2,Haste:2})).values);
 check(field,region,blocks,info,look.build+' combined');
 const base=json(look.build,'anatomy');
 assert(info.height>base.height);
 for(const lung of [4,5])assert(info.organs[lung].volume>base.organs[lung].volume);
 console.log('Combined',look.build,JSON.stringify(info.bounds));
}
const blocks=json('M2','blocks'),{bounds,organs}=json('M2','anatomy');
const point=anchor(blocks,'lung.left');
let cases=0;
for(let a=0;a<3;a++)for(let plane=bounds[0][a];plane<=bounds[1][a];plane++){
 const sides=split(blocks,a,plane),sums=organs.map(()=>0);
 let hits=0;
 for(const [side,cubes] of sides.entries())for(const b of cubes){
   assert(side?b[a]>=plane:b[a]+b[3]<=plane);
   sums[b[6]]+=b[3]**3;
   if(b[6]===4&&point.every((x,j)=>x>=b[j]&&x<b[j]+b[3]))hits++;
 }
 assert.equal(hits,1);assert.deepEqual(sums,organs.map(o=>o.volume));cases++;
}
console.log(cases,'cuts OK');
