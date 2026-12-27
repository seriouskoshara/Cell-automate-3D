import {sculpt} from './model.mjs';
export const width=96, layer=width*width;
export const labels=['surface','tissue','bone','brain','lung.left','lung.right','heart','liver','stomach','gut','spine','pelvis'];
const hues=[0x000000,0x596275,0xe3ce9c,0xaf91d0,0x52aab9,0x52aab9,0xec6c4a,0xd3984f,0x86b378,0xb69172,0xe3ce9c,0xe3ce9c];
const step=[1,-1,96,-96,layer,-layer],at=(x,y,z)=>x+z*96+y*layer;
const clamp=t=>Math.max(0,Math.min(1,t));
export function buildModel(look,body) {
 const female=look.build[0]==='F', size=Number(look.build[1])-1;
 const baseHeight=[176,192,208][size], scale=baseHeight/192;
 // Preserve the alignment of the upper body on the 1/8 grid during leg growth.
 const extension=2*Math.round(40*scale*body['legs.length']*.001);
 const height=baseHeight+extension;
 if(height>240||height<160||body['legs.length']<0||body['legs.girth']<0||body['legs.girth']>400||
   body['torso.girth']<0||body['torso.girth']>150||body['lungs.volume']<0||body['lungs.volume']>600)
    throw Error('Размер вне проверенного диапазона демонстрационной сетки');
 const {sample,pal}=sculpt(look,body);
 const src=sample(1);
 const start=pal.length-1;
 for(const c of hues.slice(1))pal.push([c>>16,(c>>8)&255,c&255]);
 const H=Math.ceil(height/16)*16,S=layer;
 const V=new Uint16Array(H*S), region=new Uint8Array(V.length), dim=new Uint8Array(V.length);
 const points=[];
 const toY=y=>y*scale+extension*clamp((y-12)/80);
 const fromY=v=>v<12*scale?v/scale:v>=toY(92)?(v-extension)/scale:12+(v-12*scale)/(scale+extension/80);
 function transform(y){
   const head=clamp((y-149)/10);
   const ratio=[.83,1,1.164][size];
   const leg=clamp((92-y)/14);
   const sx=ratio+(1-ratio)*(.71*head+.18*leg);
   const sz=1+(ratio-1)*(.9-.65*head-.12*leg);
   const z=-2*head;
   return {sx,sz,z};
 }
 function pose(x,y,z) {
   const t=transform(y);
   if(y>=80&&Math.abs(x)>19){
      if(female)x*=.92;
      x+=Math.sign(x)*body['torso.girth']*.019*clamp((y-90)/22);
   }
   return [Math.round(x*t.sx),Math.round(toY(y)),Math.round(z*t.sz+t.z)];
 }
 const pivot=[null,[-10,89,1],[10,89,-1],[-23,140,0],[23,140,0],[0,157,6],[-11,52,4],[11,52,0],[-12,12,2],[12,12,-2],[-29,117,-2],[29,117,-2],[-28,88,7],[28,88,9],[0,89,0]].map(p=>p&&pose(...p));
 const grip=pose(28,85,10);
 for(let v=0;v<height;v++){
   const y=fromY(v+.5), t=transform(y);
   points.push(t);
   for(let z=0;z<96;z++){
     const l=Math.floor((z-47.5-t.z)/t.sz+48);
     if(l<0||l>=96)continue;
     const offset=at(0,Math.floor(y),l);
     for(let x=0;x<96;x++){
       const k=Math.floor((x-47.5)/t.sx+48);
       if(k>=0&&k<96)V[at(x,v,z)]=src[offset+k];
     }
   }
 }
 const cube=(x,y,z,r,func)=>{for(let v=0;v<r;v++)for(let d=0;d<r;d++)for(let u=0;u<r;u++)func(at(x+u,y+v,z+d))};
 // Keep contours of the head, hands, collar, buttons, trouser stripe and waist seam.
 for(let y=0;y<height-1;y+=2)for(let z=0;z<96;z+=2)for(let x=0;x<96;x+=2){
    let protect=y>=toY(150),count=0,q=0,max=0;
    if(protect)continue;
    const hist={},votes={}; let owner=0;
    cube(x,y,z,2,j=>{
      let value=V[j],mat=value&255,p=value>>8;
      if(!value)return;
      count++;
      votes[p]=(votes[p]||0)+1;
      if(votes[p]>(votes[owner]||0))owner=p;
      if(p===5||p===12||p===13||mat>=51||mat===38||p===14&&z>=56&&Math.abs(x-48)<10&&y>toY(111))protect=true;
      hist[value]=(hist[value]||0)+1;
      if(hist[value]>max){max=hist[value];q=value}
    });
    if(!protect&&count){
      if((q>>8)!==owner){
        max=0;
        cube(x,y,z,2,j=>{let v=V[j]; if((v>>8)===owner&&hist[v]>max){max=hist[v];q=v}});
      }
      cube(x,y,z,2,j=>V[j]=count>=4?q:0);
    }
 }
 // Keep the main connected volume per part. Small islands follow a touching part.
 const seen=new Uint8Array(V.length), primary=new Map(), fragments=[];
 for(let i=0;i<V.length;i++){
   const owner=V[i]>>8;
   if(!owner||seen[i])continue;
   let queue=[i]; seen[i]=1;
   for(let j=0;j<queue.length;j++)for(let d of step){
     const k=queue[j]+d;
     if(!seen[k]&&(V[k]>>8)===owner){seen[k]=1;queue.push(k)}
   }
   const old=primary.get(owner);
   if(!old||queue.length>old.length){if(old)fragments.push(old);primary.set(owner,queue)}
   else fragments.push(queue);
 }
 for(const q of fragments)for(const j of q)seen[j]=0;
 for(const q of fragments){
   let next=0;
   for(let i of q)for(let k of step)if(seen[i+k])next=V[i+k]>>8;
   for(const i of q){V[i]=next?(next<<8)+(V[i]&255):0;seen[i]=next?1:0}
 }
 const depth=new Uint8Array(V.length);
 for(let i=0;i<V.length;i++)depth[i]=V[i]?3:0;
 for(let d=1;d<=2;d++)for(let i=0;i<V.length;i++)if(depth[i]>d){
  for(let k of step)if(!depth[i+k]||depth[i+k]<d){depth[i]=d;break}
 }
function anatomy(x,y,z,p){
 const a=Math.abs(x);
 const air=Math.cbrt(1+.001*body['lungs.volume']);
 const ell=(X,Y,Z,w,h,d)=>((x-X)/w)**2+((y-Y)/h)**2+((z-Z)/d)**2<=1;
 if(p===5){
   if(ell(0,177,6.8,8,7.8,9.1))return 3;
   if(y>168&&ell(0,177,6.8,9,9,10.8))return 2;
   if(y<170&&Math.hypot(x,z-Math.min(6,(y-141)*.74-8))<3.2)return 10;
 }else if(p===14){
   let back=y>140?Math.min(6,(y-141)*.74-8):-8;
   if(y>=95&&Math.hypot(x,z-back)<3.2)return 10;
   if(ell(0,92,-2,16,8,9)||a>=7&&a<=13&&y>=79&&y<=91&&Math.abs(z)<5)return 11;
   if(ell(-2.2,126,8,5.1,7.4,4.7))return 6;
   if(ell(6.6,115,5,10,5.2,7))return 7;
   if(ell(-7.3,114,4.7,6,5.2,5.5))return 8;
   if(ell(8.9,133,1,7.3*air,12.7*air,10.6*air))return 5;
   if(ell(-8.9,133,1,7.3*air,12.7*air,10.6*air))return 4;
   if(ell(.4,105,4,13.2,5.8,8.5))return 9;
 }else if(p===1||p===2||p===6||p===7){
   if(Math.hypot(a-(y>70?10:11),z-(x<0?2:-1))<2.8)return 2;
 }else if(p===3||p===4||p===10||p===11){
   const u=y>=116?Math.max(23,29-(y-116)*.225):29;
   if(Math.hypot(a-(u*(female?.92:1)+body['torso.girth']*.019*Math.min(1,Math.max(0,(y-90)/22))),z-(y<115?(116-y)*.31-2:0))<2.3)return 2;
 }else if(p===8||p===9){if(a>=9&&a<=15&&z>=-1&&z<14&&y>=4&&y<=11)return 2}
 else if((p===12||p===13)&&y>=83&&a>=(female?24:26)&&a<=(female?28:30))return 2;
 return 1;
}

 function zone(x,y,z,p){
   const t=points[Math.floor(y)];
   return anatomy((x-48)/t.sx,fromY(y),(z-48-t.z)/t.sz,p);
 }
 for(let y=0;y<height-1;y+=2)for(let z=0;z<96;z+=2)for(let x=0;x<96;x+=2){
   let idx=at(x,y,z),p=V[idx]>>8,ok=!!p;
   if(!p)continue;
   cube(x,y,z,2,i=>{if(depth[i]<3||(V[i]>>8)!==p)ok=false});
   if(!ok)continue;
   let t=zone(x+1,y+1,z+1,p);
   cube(x,y,z,2,i=>{V[i]=(p<<8)+start+t;region[i]=t});
 }
 for(let i=0;i<V.length;i++){
   if(!V[i]||depth[i]<3||region[i])continue;
   const x=i%96+.5,y=Math.floor(i/S)+.5,z=Math.floor(i/96)%96+.5;
   const p=V[i]>>8;
   let t=zone(x,y,z,p);
   if(t===10||t===2||t===11){region[i]=t;V[i]=(p<<8)+start+t}
 }
let blocks=[],loads=[0,0,0,0,0],dens=[0,0,0,0,0];
function merge(x,y,z,r){
 let i=at(x,y,z),v=V[i],same=true;
 for(let a=0;a<r&&same;a++)for(let b=0;b<r&&same;b++)for(let c=0;c<r;c++)if(V[i+a*S+b*96+c]!==v){same=false;break}
 if(!same){
  for(let u of [0,r/2])for(let w of [0,r/2])for(let b of [0,r/2])merge(x+u,y+w,z+b,r/2);
 }else if(v){
  let j=Math.log2(r);loads[j]++;dens[j]+=r*r*r;
  cube(x,y,z,r,k=>{dim[k]=r});
  blocks.push([x-48,y,z-48,r,v&255,v>>8,region[i]]);
 }
}
for(let y=0;y<H;y+=16)for(let z=0;z<96;z+=16)for(let x=0;x<96;x+=16)merge(x,y,z,16);
let bounds=[[99,99,99],[-99,-99,-99]];

 const organs=labels.map((id,k)=>({id,materialId:k?start+k:null,volume:0,parts:[],center:[0,0,0]}));
 for(const [x,y,z,r,mat,p,t] of blocks){
    let o=organs[t]; o.volume+=r**3;
    if(!o.parts.includes(p))o.parts.push(p);
    [x,y,z].forEach((a,i)=>{bounds[0][i]=Math.min(bounds[0][i],a);bounds[1][i]=Math.max(bounds[1][i],a+r);o.center[i]+=(a+r*.5)*r**3});
 }
 for(let o of organs){o.center=o.center.map(a=>+(a/o.volume/16).toFixed(4));o.parts.sort((a,b)=>a-b)}
 return {field:V,region,dim,pal,blocks,info:{look,body,height,grid:16,pivot,grip,bounds,cubes:loads,volumes:dens,organs}};
}
