// Run from the project root. Unity reads the baked tables directly without Node.
import fs from 'node:fs';
import {gzipSync} from 'node:zlib';
import {buildModel} from './pack.mjs';
import {slots,channels} from './plan.mjs';
import {sculpt} from './model.mjs';
const dir='Assets/Resources/Residents/';
const defaults=Object.fromEntries(Object.entries(slots).map(([k,a])=>[k,a[0]]));
const neutral=Object.fromEntries(channels.map(k=>[k,0]));
const geometry=['lower','upper','jaw','eyes','nose','ears','hair','beard','hat'];
const tints=[['hairTone',12,7],['topTone',19,7],['bottomTone',32,7]];
for(const build of ['M1','M2','M3','F1','F2','F3']){
 const look={...defaults,build},base=buildModel(look,neutral);
 const chunks=[];
 const int=n=>{const b=Buffer.alloc(4);b.writeInt32LE(n);chunks.push(b)};
 const list=data=>{int(data.length);chunks.push(Buffer.from(data.flat()))};
 int(1);int(base.info.height);
 for(const p of [...base.info.pivot.slice(1),base.info.grip])for(const a of p)int(a);
 list([...base.pal,[153,90,77]]);
 for(const [key,first,count] of tints){
   int(first);int(slots[key].length);
   for(const v of slots[key])list(sculpt({...look,[key]:v},neutral).pal.slice(first,first+count));
 }
 // Runs carry a flat lattice address, a length, and a 16-bit part/material pair.
 function runs(field,original){
   const data=[];
   for(let i=0;i<field.length;){
     if(field[i]===(original?.[i]??0)){i++;continue}
     const start=i,value=field[i++];
     while(i<field.length&&i-start<65535&&field[i]===value&&field[i]!==original?.[i])i++;
     data.push(start,((i-start)<<16)|value);
   }
   int(data.length/2);const b=Buffer.alloc(data.length*4);
   data.forEach((v,i)=>b.writeInt32LE(v,4*i));chunks.push(b);
 }
 runs(base.field);
 int(geometry.length);
 for(const key of geometry){
   int(slots[key].length);
   for(const variant of slots[key].slice(1)){
     const next=buildModel({...look,[key]:variant},neutral);
     // A change of appearance must leave organs in place.
     for(let i=0;i<next.field.length;i++)
       if(base.region[i]>=2||next.region[i]>=2)next.field[i]=base.field[i];
     runs(next.field,base.field);
   }
 }
 const z=gzipSync(Buffer.concat(chunks),{level:9,mtime:0});
 fs.writeFileSync(dir+build+'.bytes',z);
 console.log(build,z.length);
}
