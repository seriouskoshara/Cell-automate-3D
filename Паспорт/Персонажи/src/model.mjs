// Мастер-сетка в относительных координатах М2. Окончательный размер задаёт fit().
export function sculpt(look,body) {
const female=look.build[0]==='F', {upper,lower,beard,hat}=look;
const torsoGain=body['torso.girth']*.001;
const legGain=body['legs.girth']*.001;
const jacket=upper==='jacket', check=upper==='check';
const skirt=lower==='skirt';
const pants=lower==='track';
const hairStyle=look.hair;
const pal=[[0,0,0]];
function swatch(str){
 return str.split(' ').map(hex=>pal.push(hex.match(/../g).map(a=>parseInt(a,16)))-1);
}
const [skin,cheek,light,rosy,crease,shade,pink,lips,eye,iris,white]=swatch('c08161 d3936d e3a77c b66d53 92503c 6b4132 c5755a 814037 241b18 4a514b cbb4a0');
const hair=swatch('34302b 4a423b 62594d 7f7666 9b9180 b7ac97 d2c5ad');
const cloth=swatch('222831 303846 414e5d 505d6b 606c78 747f88 8a9093');
const cover=swatch('372f28 483c32 5c4d40 6b5b4b 806e5a 99866c');
const pant=swatch('1d212b 252c39 303848 3a4351 49515e 626876 969694');
const boot=swatch('1c1c1b 252422 302f2c 3c3a35 50463b 645641 7c694d');
const tee=swatch('89785e b6a386 c1b59d d6c9ac e4d9bd');
const iron=swatch('684629 9c7345 bd9258 e4b776');
const size=96,H=192,S=size*size;
function dye(indices,colors){
 colors.split(' ').forEach((hex,i)=>pal[indices[i]]=hex.match(/../g).map(a=>parseInt(a,16)));
}
dye(hair,{
  grey:'34302b 4a423b 62594d 7f7666 9b9180 b7ac97 d2c5ad',
  brown:'201917 30241e 403126 513e2e 634737 745b41 8d6951',
  honey:'432f22 674e33 855f3e 926f49 a48259 bc9569 d4ac73',
  ash:'393330 524940 6a5e54 776c5b 968478 a39784 bcb5a7'
}[look.hairTone]);
dye(cloth,{
  blue:'222831 303846 414e5d 505d6b 606c78 747f88 8a9093',
  moss:'29332b 3a463a 4f5d47 63785c 819074 a9af92 d5cfb2',
  russet:'432621 54332a 774536 904c42 a86152 c49772 e8d1ad',
  slate:'2c292b 3c3a40 494954 5d5c6e 787285 918f9b b2a4a6',
  sand:'4d4334 75644c 9a8465 bda785 cebb9e dccaad ebd6ba'
}[look.topTone]);
dye(pant,{
  indigo:'1d212b 252c39 303848 3a4351 49515e 626876 969694',
  brown:'2d231e 463428 59463b 64564c 745e4c 856f5e a78e74',
  coal:'161616 232425 31302f 3a3b3a 4b4c49 525554 818483',
  pea:'252722 353929 424b37 4c573e 566548 68765e 919681'
}[look.bottomTone]);
function plaid(x,y,z) {
 const a=(Math.abs(x+48)+Math.abs(z+48))%12,b=(y+1)%12;
 return a===1||b===0?cloth[5]:a<4&&b<4?cloth[0]:a<4||b<4?cloth[2]:cloth[3];
}
const vol=new Uint16Array(H*S);
const ix=(x,y,z)=>x+48+(z+48)*96+y*S;
const rnd=(x,y,z=9)=>{let a=Math.imul(x,16127)^Math.imul(y,972143)^Math.imul(z,516367);a=Math.imul(a^(a>>>13),112477);return ((a^(a>>>16))&65535)/65536};
const {abs:A,round:R,max:M,min:m,cos:C,sin:F,sqrt:sq,pow:P}=Math;
const sat=x=>M(0,m(1,x)), lerp=(a,b,t)=>a+(b-a)*t;
function curve(a,y){for(let i=2;i<a.length;i+=2)if(a[i]>=y)return lerp(a[i-1],a[i+1],sat((y-a[i-2])/(a[i]-a[i-2])));return a[a.length-1]}
function tint(p,i,x,y,z,f=.13){let d=rnd(x,y,z);return p[M(0,m(p.length-1,R(i)+(d<f?-1:d>1-f?1:0)))]}
let part=0;
function put(x,y,z,c){if(y<0||y>=192||A(x)>=48||A(z)>=48)throw Error([x,y,z]);vol[ix(x,y,z)]=c?c+256*part:0}
function box(x,X,y,Y,z,Z,c){for(let j=y;j<=Y;j++)for(let k=z;k<=Z;k++)for(let i=x;i<=X;i++)put(i,j,k,c)}
function pair(x,X,y,Y,z,Z,c){box(x,X,y,Y,z,Z,c);box(-X-1,-x-1,y,Y,z,Z,c)}
function slice(y,cx,cz,w,d,p,cb){
 for(let x=Math.floor(cx-w);x<cx+w;x++){
  const u=(x+.5-cx)/w;if(A(u)>=1)continue;
  const r=d*P(1-P(A(u),p),1/p),b=R(cz-r),a=R(cz+r)-1;
  for(let z=b;z<=a;z++){let color=typeof cb==='number'?cb:cb(x,z,u,a,b); if(color) put(x,y,z,color)}
 }
}
function oval(x,y,z,w,h,d,c,p=2){
 for(let j=M(0,Math.floor(y-h));j<=m(191,Math.ceil(y+h));j++){
  let t=A((j+.5-y)/h);if(t>=1)continue;let f=P(1-P(t,p),1/p);
  slice(j,x,z,f*w,f*d,p,c)
 }
}
function disk(x,y,z,w,h,c){for(let j=-h;j<=h;j++)for(let i=-w;i<=w;i++)if(i*i/(w*w)+j*j/(h*h)<1.22)put(x+i,y+j,z,c)}
// Feet, soles, shafts and folded track pants. +Y up, +Z forward.
for(const s of [-1,1]){
 const leg= s===-1?0:1, off=leg?-2:2;
 for(let y=0;y<40;y++){
  part=(y<12?8:6)+leg;
  let w=curve([0,5.6,1,6.6,4,6.6,8,6,12,5.15,20,6.15,28,7.05,35,7.5,36,7.9,38,7.9,39,7.1],y);
  let d=curve([0,14.2,1,15,4,15,6,13.8,9,10,14,7,23,7.2,35,7.7,36,8.2,38,8.2,39,7],y);
  let cz=off+curve([0,7.8,5,7.8,9,3.8,14,.2,25,0,39,.7],y);
  let fold=(y>7&&y<19)? .45*F(y*1.7):0;
  const gain=1+legGain*sat((y-9)/15);
  slice(y,12*s,cz,(w+fold)*gain,(d+fold)*gain,2.12,(x,z,u,a,b)=>{
   let mud=rnd(x,y,z),k=y<=1?0:y===2?3:y===36?1:y>=37?3:2;
   if(y<=1&&z<off+3&&z>off-2)return 0;
   if(y<8 && mud<.16*(8-y)/5)k=5;
   if(y>7&&y<18&&fold<-.2)k=1;
   if(A(u)>.85&&A(z-off)<1.5&&y>13)k=3;
   return tint(boot,k,x,y,z,.04);
  });
 }
 for(let y=38;y<=100;y++){
  part=(y<52?6:1)+leg;
  const cx=s*curve([38,12,52,11,80,10,100,10],y);
  const cz=curve([38,.7+off,53,2+off,75,off*.5,92,-1,100,-1],y);
  const w=curve([38,5.7,40,7,42,8.7,46,8.1,50,8.5,56,8.4,71,9.7,84,11,100,10.8],y);
  const d=curve([38,6.8,43,9.5,50,9.2,58,9.7,80,11.8,90,13.6,100,13],y);
  const fold=(y<57?1:.36)*(.73*F(y*1.13+leg)+.35*F(.63*y+1));
  const gain=1+legGain*(1-sat((y-78)/22));
  slice(y,cx,cz,(w+fold)*gain,(d+fold*.83)*gain*1.13,2.05,(x,z,u,a,b)=>{
   let seam=R(cz-1.6+1.6*F(y*.07+s)),k=2;
   if(pants && u*s>.72 && (z===seam||z===seam+1))return pant[6];
   if(pants && u*s>.72 && z===seam+2)k=1;
   if(y<57&&F(y*.94+.5*u+leg)<-.56)k=1;
   if(y>56&&y<77&&A(u-.36*s)<.09&&z>=a-1)k=3;
   if(s===1&&y>47&&y<56&&A(u)<.48&&z===a)k=4;
   if(A(u)<.53&&y>77&&F(.52*y+s*u*2.7)<-.81)k=1;
   return tint(pant,k,x,y,z,.045);
  });
 }
}
part=14;
oval(0,94,-2,female?23:21,16,16.9,pant[2],2.06);
if(skirt)for(let y=44;y<99;y++){
 const w=curve([44,26,70,25,90,23,98,20],y),cz=curve([44,2,70,-1,90,-2,98,-1],y);
 slice(y,0,cz,w,18.3+1.1*F(y*.13),2.3,(x,z,u,a,b)=>{
   if(z<a-2&&z>b+2&&A(u)<.92)return 0;
   part=y>=87?14:x<0?1:2;
   let t=F(x*.78+y*.013)+.3*F(y*.12);
   return y<46?pant[5]:t<-.65?pant[1]:t>.81?pant[4]:pant[2]
 });
}
part=14;
const torsoW=y=>curve(female?[85,23,91,23.5,104,20,115,18,134,21,142,20,148,17,151,13,154,7]:[85,20,91,21.8,104,22.9,115,22,134,23.3,141,23.4,148,20,151,14.4,154,8],y);
const torsoZ=y=>curve([85,-1.7,95,-.2,108,1.3,117,.8,129,-1,138,-1.9,148,-1,154,2],y);
const torsoD=y=>curve(female?[85,17,96,18.3,108,16.3,117,16,128,18.8,135,18.5,143,15.8,150,10,155,7]:[85,16.2,96,18.7,105,20,112,20.4,122,19,132,19.5,139,18.6,146,15.4,152,9,155,7],y);
function button(x,y,z){
  disk(x,y,z,1,1,iron[0]);disk(x,y,z+1,1,1,iron[2]);put(x,y,z+1,iron[0]);put(x,y+1,z+1,iron[3]);
}
for(let y=86;y<=153;y++){
 const gain=1+torsoGain*sat((y-84)/14)*sat((154-y)/12);
 let w=torsoW(y)*gain,cz=torsoZ(y),d=torsoD(y)*gain;
 if(!jacket){
    slice(y,0,cz,w+.48*F(.53*y),d,2.04,(x,z,u,a,b)=>{
       let q=A(x+.5);
       if(y>145&&z>cz&&q<(y-145)*1.32)return y>149?shade:skin;
       if(check&&z>=a-1&&q<1.6)return y%10<2?tee[3]:cloth[1];
       if(check&&z>=a-1&&q<8&&y>137+q*.5)return cloth[4];
       if(check)return plaid(x,y,z);
       return tint(cloth,y<88||y===143&&q<7?2:y>140?4:3,x,y,z,.045);
    });
    continue;
 }
 const slit=curve([86,3,100,1,111,1,126,4,142,8.2,153,6.4],y);
 slice(y,0,cz,w+.44*F(.49*y),d,2.02,(x,z,u,a,b)=>{
   let q=A(x+.5),i=3;
   if(z>cz&&q<slit+.5){
    if(y<95)return z>=a-2?boot[2]:pant[2];
    if(y>141+.12*q*q)return y<144?skin:shade;
    return tint(tee,y===141?4:y<98?1:3,x,y,z,.06);
   }
   if(z===b&&A(u)<.055)i=2;
   if(y===88||y===89||y===137&&z<=b+1)i=2;
   if(y>=143)i=4;
   return tint(cloth,i,x,y,z,.064);
 });
 for(let x=-R(w)+1;x<R(w);x++){
  const q=A(x+.5),u=q/w;
  if(u>=.99)continue;
  const z=R(cz+d*P(1-P(u,2.02),1/2.02))-1;
  const t=q-slit;
  if(t<0)continue;
  let jacket=t<2?2:1;
  const edge=F(u*13+y*.15)+.5*F(y*.54+u*6);
  if(edge>.49&&y<130)jacket++;
  if(t<1||(t>=1&&t<2&&y>111))jacket++;
  let k=t<1?5:t<2?2:edge<-.9&&y<127?2:y>143?4:3;
  if(y===86||y===87)k=5;
  if(y>126 && y<151 && t<curve([126,1,136,6,141,3,144,6,150,3],y)){
    jacket+=2;k=t<1.6?5:t>4?2:4;
  }
  for(let dz=0;dz<=jacket;dz++)put(x,y,z+dz,tint(cloth,k,x,y,z+dz,.1));
  if(x===-R(slit)-2 && [93,105,117,129].includes(y))button(x,y,z+jacket+1);
  if(x>7&&x<=16&&y>=119&&y<=132){
    let h=y===131||y===132?5:3;
    if(y>119||x>8&&x<16)box(x,x,y,y,z+1,z+h,y===130?cloth[2]:y===132?cloth[5]:cloth[4]);
  }
  if(y>=94&&y<111&&q>=11&&q<=18){
    let edge=y===110||q<12||q>=17;
    box(x,x,y,y,z+1,z+3,y===109?cloth[1]:edge?cloth[4]:cloth[3]);
  }
 }
}
oval(0,153,3,female?6.6:8,12.5,8.6,skin);
if(jacket)
for(let y=144;y<155;y++){
 for(let x=-9;x<=8;x++){
  const q=A(x+.5);
  if(q>6&&q<9)box(x,x,y,y,-3,10,cloth[3]);
  if(q<8&&y>147)box(x,x,y,y,-6,-3,cloth[y===154?4:3]);
 }
}
// Hands hang asymmetrically, cuffs, rolled sleeves.
for(const s of [-1,1]){
 const id=s>0?1:0, dif=s>0?1:0;
 for(let y=88;y<=151;y++){
  part=(y>=117?3:10)+id;
  let x=s*curve([88,28,99,29,116,29.3,130,27,139,24,148,19,151,16],y);
  let z=curve([88,7+dif*2,95,5,114,-1.7,122,-1.7,143,.2,148,.8],y);
  let w=curve([88,3.6,96,4.4,105,5.6,110,6.1,111,7.8,116,7.65,120,7.3,132,8.7,139,8.1,143,7.5,147,5.9,149,4.4,151,1.8],y);
  if(female)x*=.92;
  x+=s*torsoGain*19*sat((y-90)/22);
  if(!jacket&&!check&&y>110&&y<127)w-=1.3;
  let d=w*(y<=110?1.19:1.36);
  if(y>=111&&y<117)w+=.7;
  if(y>=118&&y<134){d+=.62*F(y*.93);w+=.47*F(y*.91)}
  slice(y,x,z,w,d,2.18,(i,j,u,a,b)=>{
    if(y>116&&A(i+.5)<17.9+torsoGain*19&&vol[ix(i,y,j)]>>8===14)return 0;
    if(y<=(upper==='tee'?126:110))return (y>108?crease:(A(u)>.75&&y<100&&j>z?cheek:skin));
    if(check)return plaid(i,y,j);
    let k=y===111||y===117?1:y<=116?5:y>141?4:3;
    if(upper==='tee')k=y<130?2:y>141?4:3;
    if(y>117&&y<135&&F(y*.9+u*1.7)<-.77)k=2;
    if(y>117&&A(j-R(z))===0&&s*u>.7)k=4;
    return tint(cloth,k,i,y,j,.085);
  });
 }
 part=12+id;
 const x=s*(female?26:28),z=8+dif*2;
 oval(x,85,z,3.9,6.7,5.5,skin,2.4);
 oval(x-s*2,83,z+4,2.2,4.4,2.6,cheek);
 oval(x-s*3,80,z+4,1.8,2.3,1.9,skin);
 for(let i=0;i<4;i++){
  const len=[5,6,6,5][i],fz=R(z-3.5+i*2.4);
  oval(x+s,81-len*.38,fz,1.7,len*.64,1.33,i===0?rosy:skin,2.5);
  oval(x,81-len,fz,1.6,1.8,1.35,i===0?crease:rosy,2.35);
  box(x+s*2,x+s*2,81,82,fz,fz,cheek);
 }
}

// Portrait. Anatomical landmarks keep their locations when grid resolution changes.
part=5;
for(let y=157;y<=189;y++){
 const jaw=look.jaw==='square'?1.5:look.jaw==='taper'?-1.25:0;
 const w=curve([157,4,160,6.6,163,8.5,169,10.3,175,10.1,181,10.5,186,8.5,189,4],y)+jaw*sat((170-y)/6);
 const d=curve([157,4.7,161,9,168,12,177,12.7,182,12,187,9,189,5],y);
 const cz=curve([157,10.5,164,9.3,172,8.55,177,8.8,189,7],y);
 const back=R(cz-d);
 slice(y,0,cz,w,d,2.24,(x,z,u,a,b)=>{
   let q=A(x+.5);
   if(y<168&&z>=a-1)return beard==='full'||beard==='trim'?shade:skin;
   if(z===a&&y>=179&&y<181&&q<5)return rosy;
   return y<172?skin:cheek;
 });
 for(let x=-10;x<10;x++){
   const raw=A(x+.5),q=raw-((y>=173&&y<=177)?(look.eyes==='close'?-1:look.eyes==='wide'?1:0):0);
   if(raw>=w)continue;
   let a=R(cz+d*P(1-P(raw/w,2.24),1/2.24))-1;
   const inset=(y===174||y===175)&&q>1.5&&q<7.5;
   if(inset)box(x,x,y,y,a-1,a,0);
   if(y===174&&q>2&&q<7){
     put(x,y,a-1,q>3&&q<5?eye:q<=3?shade:white);
     put(x,y+1,a-1,q>3&&q<5?iris:crease);
   }
   if(y===173&&q>2&&q<7){
     put(x,y,a,crease); put(x,y,a+1,rosy);
   }
   if(!female&&y===172&&q>3&&q<7)put(x,y,a,crease);
   if(y>=168&&y<=172&&q>3&&q<9){
     let cheekbone=(y===170||y===171)?2:1;
     box(x,x,y,y,a,a+cheekbone-1,y===169?rosy:y===171?cheek:skin);
   }
   if(y===176&&q>1&&q<8){
     box(x,x,y,y,a-1,a+(female?1:2),q<7?hair[1]:hair[2]);
   }
   if(!female&&y===177&&q>1&&q<7)box(x,x,y,y,a,a+2,hair[q<4?3:2]);
   if(y===178&&q>1&&q<3)put(x,y,a,rosy);
   if(!female&&y>=166&&y<169&&q>2&&q<4)put(x,y,a,crease);
 }
}
for(let y=168;y<=177;y++){
 const p=R(curve([168,24,169,26,170,26,171,25,172,24,174,22,177,21],y)
 + (look.nose==='short'?-2:look.nose==='hook'&&y<174?1:look.nose==='straight'?-.9:0));
 const w=y<=171&&look.nose==='broad'?2:1;
 box(-w,w-1,y,y,19,p,skin);
 box(-1,0,y,y,p,p,y===168?rosy:y<172?pink:cheek);
}
if(look.nose==='hook')box(-1,0,167,168,21,25,rosy);
if(look.nose==='broad')pair(2,2,168,169,20,23,rosy);
pair(1,2,168,168,22,23,shade);
for(const s of [-1,1]){
 const ear=look.ears==='small'?-1:look.ears==='out'?1.6:0;
 oval(10*s,171,9,2.7+ear,4.5+ear,2.6,skin,2.1);
 oval((11.3+ear)*s,170,9,1.5,2,1.6,rosy);
 oval(s*(12.4+ear),171,9,.9,2.2,1.4,crease);
 for(let y=157;y<=180;y++){
    let w=curve([157,6,162,9,168,11,175,11.8,180,11],y);
    const cz=curve([157,2,165,.5,177,.4,180,1.4],y);
    for(let i=0;i<8;i++){
      const a=i/7*1.76,xx=R(s*C(a)*(w+.7*F(y*.52+i)));
      const zz=R(cz+6.6-F(a)*10);
      let bottom=R(161+3*F(a*1.2+i*.74)+2*rnd(i,s));
      bottom+=hairStyle==='crop'?9:hairStyle==='bob'?-5:hairStyle==='bun'?3:0;
      if(y<bottom)continue;
      let c=tint(hair,2+F(i*4+y*.24)+.75*(i%2),xx,y,zz,.2);
      oval(xx,y+.4,zz,1.8,1.4,2.3,c);
    }
    if(y>=(female?172:166)&&y<180){
       const x=R(s*(w-.82)),z=y>=175?13:12;
       oval(x,y+.4,z,1.65,1.2,2,tint(hair,y>=175?2:4,x,y,z,.24));
    }
 }
}
if(hairStyle==='bun')oval(0,178,-6,6.5,6.5,5.5,hair[3],2.2);
if(hairStyle==='bob')for(let s of [-1,1]) {
 oval(s*11,168,4,3.8,15.2,9.3,hair[3]);
 for(let j=0;j<4;j++)oval(s*(12+j*.5),166+j,3+j*2,1.4,14-j,1.8,hair[2+j%3]);
}
// Mouth and chin independent of facial hair.
oval(0,161,13,5,4,6,skin,2.1);
box(-3,2,162,162,17,19,lips);
box(-3,2,163,163,18,19,female?rosy:shade);
if(beard==='full'||beard==='trim'){
// Tangled clumps of beard taper to separated curls below the chin.
for(let y=153;y<=170;y++){
 if(beard==='trim'&&y<157)continue;
 let len=curve([153,2.5,155,5.3,158,7.8,162,9.5,166,10.2,170,10.6],y);
 for(let x=-11;x<=10;x++){
  const q=A(x+.5),w=len+.6*F(y*1.2+x);
  if(q>w)continue;
  const u=q/len;
  let upper=163+.45*q;
  if(q>7)upper+=2;
  if(y>upper)continue;
  if(y>=161&&y<=164&&q<=4)continue;
  const wave=.9*F(x*1.59+y*.45)+.59*F(y*1.8+x*.74);
  let z=R((beard==='trim'?20:23)-8*P(u,2.5)+wave+(159-y)*.16);
  let start=R(13+3*(1-u)-3*u*u);
  const c=tint(hair,3.8-.9*F(x*1.52+y*.5)+.6*F(y*1.71)-.6*u,x,y,z,.24);
  if(y===153&&rnd(x,y)<.4)continue;
  box(x,x,y,y,start,z,c);
  if(wave>.76)put(x,y,z+1,hair[5]);
 }
}
box(-4,3,160,163,17,21,hair[2]);
box(-3,2,162,162,21,22,lips);
box(-3,2,163,163,21,22,eye);
}
if(beard!=='none')for(let x=-7;x<7;x++){
 const q=A(x+.5);
 let y=R(166-.08*q*q);
 let z=R(24-.09*q*q);
 let c=tint(hair,3.2+1.2*F(q),x,y,z);
 box(x,x,y-1,y+1,18,z,c);
 put(x,y+1,z,hair[4]);
 if(q>5)put(x,y-2,z,hair[3]);
}
if(beard==='full'){
box(-2,1,160,161,21,23,hair[3]);
for(let x=-5;x<5;x++) {let v=R(23.5+F(2.1*x));box(x,x,157,160,16,v,hair[3+(x%2===0?1:0)]);}
pair(1,2,162,162,22,22,hair[2]);
}
if(hat==='bare') {
 for(let j=178;j<192;j++){
   const f=sq(1-P((j+.5-181)/11,2));
   slice(j,0,7,11.65*f,13.7*f,2.05,(x,z,u,a,b)=>j<181&&z>13&&A(u)<.78?0:tint(hair,2.9+F(.9*x)*.55,x,j,z,.23));
 }
 if(hairStyle==='part'||hairStyle==='bob'){
   for(let j=0;j<7;j++) oval(j*2.7-8,181+(j%3),17-j*.15,2.8,3+j%2,3.4,hair[2+j%3]);
 }
} else if(hat==='scarf') {
 for(let j=175;j<192;j++){
   const f=sq(1-P((j+.5-181)/11,2));
   slice(j,0,5,13.9*f,16.3*f,2.04,(x,z,u,a,b)=>z>11&&j<181-A(x)*.28?0:A(u)>.81?tee[2]:tee[3]);
 }
 for(let s of [-1,1])oval(s*11,170,4,3.7,13,10.8,tee[3]);
 oval(0,162,-4,11,8,7,tee[2]);
 oval(2,156,-8,4,7,4,tee[3]);
} else {
// Faded flat cap with a separate visor and pieced crown.
for(let y=180;y<=191;y++){
 const w=curve([180,10,181,11.3,182,11.5,183,12.7,185,13,187,12,189,9.5,190,7.2,191,3],y);
 const d=curve([180,11,181,12.8,183,14,185,15,187,13.4,189,11,190,8,191,3],y);
 const cz=curve([180,7.4,184,9.4,187,8.2,191,6.4],y);
 slice(y,0,cz,w,d,2.1,(x,z,u,a,b)=>{
  const seam=(A(x)===0&&z>5)||A(A(x)*.94-A(z-7))<.45;
  let k=y<182?1:(y===182?2:seam?2:3);
  return tint(cover,k,x,y,z,.16);
 });
}
for(let x=-11;x<=10;x++){
 let q=A(x+.5),y=R(181.8-.013*q*q),end=R(27-q*q*.064);
 box(x,x,y,y,16,end,cover[1]);
 box(x,x,y+1,y+1,15,end-1,cover[3]);
}

}
function sample(d){
 const h=H/d,w=size/d,V=new Uint16Array(h*w*w);
 for(let y=0;y<h;y++)for(let z=0;z<w;z++)for(let x=0;x<w;x++){
  let id=x+w*z+w*w*y;
  if(d===1){V[id]=vol[id];continue}
  let freq=new Map(),best=0,n=0,count=0;
  for(let i=0;i<d;i++)for(let j=0;j<d;j++)for(let k=0;k<d;k++){
   let c=vol[ix(x*d+i-48,y*d+k,z*d+j-48)];
   if(!c)continue;
   count++;let f=(freq.get(c)||0)+1;freq.set(c,f);
   if(f>n){n=f;best=c}
  }
  if(count>=d*d*d*.4)V[id]=best;
 }
 // Discard isolated one-voxel fragments outside the main silhouette.
 const queue=new Int32Array(V.length),seen=new Uint8Array(V.length);
 let largest=[];
 for(let i=0;i<V.length;i++)if(V[i]&&!seen[i]){
   queue[0]=i; seen[i]=1;let end=1;
   for(let j=0;j<end;j++)for(let offset of [1,-1,w,-w,w*w,-w*w]){
    const p=queue[j]+offset;
    if(V[p]&&!seen[p]){seen[p]=1;queue[end++]=p}
   }
   if(end>largest.length)largest=queue.slice(0,end);
 }
 seen.fill(0);for(let i of largest)seen[i]=1;
 for(let i=0;i<V.length;i++)if(!seen[i])V[i]=0;
 return V;
}

 return {sample, pal};
}
