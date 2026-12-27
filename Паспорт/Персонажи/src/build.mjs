import fs from 'node:fs';
import {examples,wardrobe,receive,message} from './plan.mjs';
import {buildModel} from './pack.mjs';
import {exportModel} from './unity.mjs';
const main=process.argv[2];
const config=process.argv[3]?JSON.parse(fs.readFileSync(process.argv[3])):null;
const looks=wardrobe(config?.seed??777,config?.people??examples);
const models=looks.map(look=>[look.build,look,config?.levels?.[look.id]??{}]);
if(!config){
 for(const [i,l] of looks.entries()){
  const base={...l,from:{},eyes:'level',jaw:'round',nose:'straight',ears:'regular',beard:'none',
   hair:'crop',hairTone:'ash',hat:'bare',upper:'tee',lower:'work',topTone:'slate',bottomTone:'coal'};
  models.push(['Base'+base.build,base,{}]);
 }
 for(const [key,levels] of [['Chest',{'example.endurance':2}],['Run',{Haste:2}]])models.push([key,looks[1],levels]);
}
for(const [key,look,levels] of models) {
  const name=config?'R'+look.id:key;
  const dir='output/'+name+'/';
  fs.mkdirSync(dir,{recursive:true});
  const event=message(look.id,1,levels,config?.rules);
  const state=receive(look.id,null,event);
  const model=buildModel(look,state.values);
  const {field,region,dim,pal,blocks,info}=model;
  for(const [file,data] of Object.entries({field:Buffer.from(field.buffer),zones:region,dim,pal:Buffer.from(pal.flat())}))
    fs.writeFileSync(dir+file+'.dat',data);
  for(const [file,data] of Object.entries({blocks,anatomy:info,palette:pal,event}))
    fs.writeFileSync(dir+file+'.json',JSON.stringify(data,null,file==='blocks'?0:2));
  if(main)exportModel(dir,main,name,model);
  console.log(name,blocks.length,JSON.stringify(info.bounds),info.organs.map(o=>o.volume).join(' '));
}
