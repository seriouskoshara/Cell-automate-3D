// Переносимый контракт. Значения — суммарные прибавки в тысячных от исходного размера.
export const channels = ['torso.girth','lungs.volume','legs.girth','legs.length'];
export const exampleBindings = [
  {source:'example.endurance', target:'torso.girth', perLevel:70},
  {source:'example.endurance', target:'lungs.volume', perLevel:220},
  {source:'Haste', target:'legs.girth', perLevel:90},
  {source:'Haste', target:'legs.length', perLevel:80}
];
export function message(actorId, revision, levels, rules=exampleBindings) {
  const values = channels.map(()=>0);
  for (const {source,target,perLevel} of rules) {
    const n=Object.hasOwn(levels,source)?levels[source]:0;
    const i=channels.indexOf(target);
    if(i<0 || !Number.isSafeInteger(n) || n<0 || !Number.isSafeInteger(perLevel))
      throw Error('Ошибка привязки '+source+' / '+target);
    values[i]+=n*perLevel;
  }
  return {version:1,actorId,revision,changes:channels.map((target,i)=>({target,permille:values[i]}))};
}
export function receive(actorId,prev,msg) {
  if(msg.version!==1 || msg.actorId!==actorId || !Number.isSafeInteger(msg.revision) || msg.revision<0)
    throw Error('Неверный адрес, версия или номер сообщения');
  if(prev && prev.actorId!==actorId) throw Error('Состояние другого тела');
  if(prev && msg.revision<prev.revision) return prev;
  const values={};
  for(const {target,permille} of msg.changes) {
    if(!channels.includes(target) || Object.hasOwn(values,target) ||
      !Number.isSafeInteger(permille) || permille<=-1000) throw Error('Некорректный канал '+target);
    values[target]=permille;
  }
  if(channels.some(key=>!Object.hasOwn(values,key))) throw Error('Неполный снимок');
  const dirty=channels.filter(k=>values[k] !== (prev?.values[k]??0));
  if(prev && prev.revision===msg.revision) {
    if(dirty.length)throw Error('Разные данные одной ревизии');
    return prev;
  }
  return {actorId,revision:msg.revision,values,dirty};
}

// Идентификаторы вариантов хранятся на жителе независимо от тела и его мутаций.
export const slots = {
  eyes:['close','level','wide'], nose:['short','straight','broad','hook'],
  ears:['small','regular','out'], jaw:['taper','round','square'],
  beard:['none','moustache','trim','full'], hair:['crop','part','bun','bob'],
  hairTone:['brown','honey','ash','grey'], hat:['bare','cap','scarf'],
  upper:['tee','check','jacket'], lower:['work','track','skirt'],
  topTone:['blue','moss','russet','slate','sand'], bottomTone:['indigo','brown','coal','pea']
};
export const familyKeys=['eyes','nose','ears','jaw'];
function pickId(key,limit) {
  let n=2166136261;
  for(let i=0;i<key.length;i++)n=Math.imul(n^key.charCodeAt(i),16777619);
  return (n>>>0)%limit;
}
export function wardrobe(seed,people) {
  const byId=new Map(people.map(p=>[p.id,p])), done=new Map(), seen=new Set();
  if(byId.size!==people.length) throw Error('Повтор ID');
  function choose(id) {
    if(done.has(id))return done.get(id);
    if(seen.has(id))throw Error('Цикл родства');
    seen.add(id);
    const p=byId.get(id);
    const parents=[...new Set(p.parents??[])].filter(k=>byId.has(k)).sort((a,b)=>a-b).map(choose);
    const take=(key,list)=>list[pickId(seed+'/'+id+'/'+key,list.length)];
    const build=p.build??(p.woman?'F':'M')+(1+((id%3)+3)%3);
    if(!/^[MF][123]$/.test(build))throw Error('Неизвестная основа');
    const outfit={id,build,from:{}};
    for(const [key,items] of Object.entries(slots))outfit[key]=take(key,items);
    // Семейный признак идёт через поколения, второй приходит от другого родителя.
    if(parents.length) {
      const first=parents[0], second=parents[1]??first;
      const key=first.signature;
      const next=second.signature!==key?second.signature:take('feature',familyKeys.filter(k=>k!==key));
      for(const [k,q] of [[key,first],[next,second]]) {
        outfit[k]=q[k]; outfit.from[k]=q.id;
      }
    }
    outfit.signature=parents[0]?.signature??take('signature',familyKeys);
    const female=build[0]==='F';
    if(female)outfit.beard='none';
    else {outfit.lower=take('pants',['work','track']); outfit.hair=take('cut',['part','crop']);}
    outfit.hat=take('hatStyle',female?['bare','scarf']:['bare','cap']);
    outfit.hairTone=take('pigment',p.age>=60?['ash','grey']:['brown','honey','ash']);
    if(p.role==='role.mechanic'||p.role==='role.hunter')outfit.upper='jacket';
    for(const [key,value] of Object.entries(p.lock??{})) {
      if(!Object.hasOwn(slots,key)||!slots[key].includes(value))throw Error('Нет варианта '+key+' / '+value);
      outfit[key]=value;
      if(familyKeys.includes(key))delete outfit.from[key];
    }
    seen.delete(id); done.set(id,outfit);
    return outfit;
  }
  return people.map(p=>choose(p.id));
}
export const examples = [
  {id:3,name:'Егор',build:'M1',age:61,lock:{nose:'hook',upper:'check',lower:'work',beard:'moustache',hair:'part',hairTone:'ash',hat:'bare',topTone:'russet',bottomTone:'brown'}},
  {id:8,name:'Василий',build:'M2',age:64,lock:{eyes:'level',nose:'broad',ears:'regular',jaw:'round',upper:'jacket',lower:'track',topTone:'blue',bottomTone:'indigo',hair:'part',hairTone:'grey',beard:'full',hat:'cap'}},
  {id:5,name:'Пётр',build:'M3',age:57,parents:[1],lock:{upper:'tee',lower:'track',beard:'trim',hair:'crop',hairTone:'brown',hat:'bare',topTone:'sand',bottomTone:'coal'}},
  {id:1,name:'Мария',build:'F1',age:82,lock:{upper:'check',lower:'skirt',topTone:'blue',bottomTone:'indigo',hair:'bun',hat:'scarf',hairTone:'grey',nose:'straight',ears:'out'}},
  {id:11,name:'Анна',build:'F2',age:51,parents:[1],lock:{upper:'check',lower:'work',topTone:'moss',bottomTone:'coal',hair:'bob',hairTone:'honey',hat:'bare'}},
  {id:15,name:'Людмила',build:'F3',age:54,lock:{upper:'tee',lower:'skirt',topTone:'russet',bottomTone:'pea',hair:'bun',hairTone:'brown',hat:'bare'}}
];
