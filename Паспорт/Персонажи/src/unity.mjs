import fs from 'node:fs';
import {strict as assert} from 'node:assert';
import {createHash} from 'node:crypto';
export function exportModel(dir,project,name,{blocks,pal,info,field}){
const root=project+'/Assets/';
const src=fs.readFileSync(root+'Механик 3.asset','utf8');
const lib=fs.readFileSync(root+'MaterialLibrary.asset','utf8');
const folder=dir+'Unity/';
fs.mkdirSync(folder,{recursive:true});
const guid=suffix=>createHash('sha256').update('village.v2.'+name+suffix).digest('hex').slice(0,32);
const meta=guid=>'fileFormatVersion: 2\nguid: '+guid+'\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 11400000\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n';
const gid=guid('colors');
const names=['Air','Skin','Cheek','Highlight','Flush','Crease','Tan','Nose','Lip','Pupil','Iris','Ivory'];
for(const [n,k] of [['Grey',7],['Workwear',7],['Cap',6],['Track',7],['Rubber',7],['Cotton',5],['Button',4]])for(let j=0;j<k;j++)names.push(n+' '+(j+1));
for(let t of info.organs.slice(1)){assert.equal(names.length,t.materialId);names.push('Inside '+t.id)}
assert.equal(names.length,pal.length);
let yaml=lib.slice(0,lib.indexOf('  materials:')).replace('m_Name: MaterialLibrary','m_Name: Palette')+'  materials:\n';
for(let i=0;i<pal.length;i++){
 const [r,g,b]=pal[i].map(c=>(c/255).toFixed(6));
 yaml+='  - id: '+i+'\n    name: '+names[i]+'\n    kind: '+(i===0?0:5)+'\n    color: {r: '+r+', g: '+g+', b: '+b+', a: 1}\n    colorVariation: 0\n    density: '+(i?1:0)+'\n    size: 1\n';
}
fs.writeFileSync(folder+'Palette.asset',yaml+'  rules: []\n');
fs.writeFileSync(folder+'Palette.asset.meta',meta(gid));
const vec=(x,y,z)=>'{x: '+x/16+', y: '+y/16+', z: '+z/16+'}';
const pivots=info.pivot;
function asset(file,list){
 let doc=src.slice(0,src.indexOf('  blocks:')).replace(/m_Name: .+/,'m_Name: '+file).replace(/library: .+/,'library: {fileID: 11400000, guid: '+gid+', type: 2}')+'  blocks:\n';
 let body=list.map(([x,y,z,d,mat,part])=>'  - min: '+vec(x,y,z)+'\n    divisions: '+16/d+'\n    materialId: '+mat+'\n    partId: '+part+'\n').join('');
 let i=0,tail=src.slice(src.indexOf('  parts:'),src.indexOf('--- !u!114 &',src.indexOf('  attachments:'))).replace(/    pivot: .+/g,()=> '    pivot: '+vec(...pivots[++i])).replace(/    mounted: .+/,'    mounted: {fileID: 0}').replace(/    position: .+/,'    position: '+vec(...info.grip)).replace('lastPartId: 0','lastPartId: 14');
 assert.equal(i,14);
 fs.writeFileSync(folder+file+'.asset',doc+body+tail);
}
for (const [label,list] of [[name,blocks],[name+'Inside',blocks.filter(b=>b[6]>1)]]){
 asset(label,list);
 fs.writeFileSync(folder+label+'.asset.meta',meta(guid(label)));
}
const int=x=>{let b=Buffer.alloc(4);b.writeUInt32LE(x);return b};
const chunk=(name,s,c=Buffer.alloc(0))=>Buffer.concat([Buffer.from(name),int(s.length),int(c.length),s,c]);
function vox(filename,only){
 let pts=[];
 for(let i=0;i<field.length;i++)if(field[i]&&(!only||(field[i]&255)>55))pts.push(i%96,95-(Math.floor(i/96)%96),Math.floor(i/9216),field[i]&255);
 let colors=Buffer.alloc(1024);
 pal.slice(1).forEach((a,i)=>colors.set([...a,255],i*4));
 const chunks=Buffer.concat([chunk('SIZE',Buffer.concat([int(96),int(96),int(info.height)])),chunk('XYZI',Buffer.concat([int(pts.length/4),Buffer.from(pts)])),chunk('RGBA',colors)]);
 fs.writeFileSync(dir+filename+'.vox',Buffer.concat([Buffer.from('VOX '),int(150),chunk('MAIN',Buffer.alloc(0),chunks)]));
}
vox(name,false);vox(name+'Inside',true);
}
