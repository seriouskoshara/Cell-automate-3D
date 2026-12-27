#include <algorithm>
#include <cmath>
#include <cstdint>
#include <vector>
#include <string>
#include <cstdio>
#include <cstdlib>
#include <thread>
#include <atomic>
using namespace std;
struct Vec {
 double x,y,z;
 double &operator[](int i){return i==0?x:i==1?y:z;}
 Vec operator+(Vec q)const{return {x+q.x,y+q.y,z+q.z};}
 Vec operator-(Vec q)const{return {x-q.x,y-q.y,z-q.z};}
 Vec operator*(double s)const{return {x*s,y*s,z*s};}
 Vec mul(Vec q)const{return{x*q.x,y*q.y,z*q.z};}
 double dot(Vec q)const{return x*q.x+y*q.y+z*q.z;}
 Vec unit()const{return *this*(1/sqrt(dot(*this)));}
};
const int W=96,H=240,S=W*W,N=S*H;
unsigned short vox[N];unsigned char dim[N],zones[N],colors[256][3];
bool inside(int x,int y,int z){return unsigned(x)<W && unsigned(y)<H && unsigned(z)<W;}
int idx(int x,int y,int z){return x+W*z+S*y;}
double sat(double x){return min(1.,max(0.,x));}
thread_local uint32_t seed;
double rnd(){seed^=seed<<13;seed^=seed>>17;seed^=seed<<5;return double(seed&0xffffff)/16777216;}
double fract(double x){return x-floor(x);}
struct Hit{int i,a;double d;};
int stride[3]={1,S,W};
struct Ray{
 Vec d,delta;
 int sign[3];
 Ray(Vec v):d(v){
 for(int i=0;i<3;i++){if(abs(d[i])<1e-8)d[i]=1e-8;delta[i]=abs(1./d[i]);sign[i]=d[i]>0?1:-1;}}
 Hit trace(Vec p,int mode=0,double limit=600)const{
 double t=-9999,q=limit;int ax=0;
 for(int i=0;i<3;i++){
  double k=(sign[i]>0?-p[i]:(i==1?H:96)-p[i])*sign[i]*((Vec&)delta)[i],end=k+((Vec&)delta)[i]*(i==1?H:96);
  if(k>t){t=k;ax=i;}
  q=min(q,end);
 }
 t=max(t,0.); if(t>=q)return {-1,0,999};
 Vec base=p+d*(t+1e-6);
 int x=int(base.x),y=int(base.y),z=int(base.z);
 int ix=idx(x,y,z);
 double tx=t+delta.x*(sign[0]>0?x+1-base.x:base.x-x);
 double ty=t+delta.y*(sign[1]>0?y+1-base.y:base.y-y);
 double tz=t+delta.z*(sign[2]>0?z+1-base.z:base.z-z);
 while(t<q-1e-5){
  if(vox[ix]&&(mode==0||zones[ix]>=2))return {ix,ax,t};
  if(tx<ty&&tx<tz){ax=0;t=tx;tx+=delta.x;ix+=sign[0];}
  else if(ty<tz){ax=1;t=ty;ty+=delta.y;ix+=sign[1]*S;}
  else{ax=2;t=tz;tz+=delta.z;ix+=sign[2]*W;}
 }
 return {-1,0,999};
 }
};
Vec key=Vec{-.57,.92,.72}.unit(),rim=Vec{.64,.58,-.8}.unit();
Vec illumination(int ix,int n,int mode){
 int x=ix%96,y=ix/S,z=(ix%S)/96,a=n/2,u=(a+1)%3,v=(a+2)%3;
 int s=(n%2)?1:-1;
 Vec normal{};normal[a]=s;
 Vec center=Vec{x+.5,y+.5,z+.5}+normal*.5001;
 double ao=0,light=0,back=0;
 double nl=max(normal.dot(key),0.),nb=max(normal.dot(rim),0.);
 int samples=20;
 for(int k=0;k<samples;k++){
  Vec start=center; start[u]+=rnd()-.5;start[v]+=rnd()-.5;
  Vec dir{};double r=sqrt((k+rnd())/samples),angle=(k*2.39996323+rnd()*.8);
  dir[u]=cos(angle)*r;dir[v]=sin(angle)*r;dir[a]=s*sqrt(1-r*r);
  Hit h=Ray(dir).trace(start,mode,12);
  ao+=h.i<0?1:1-1/(1+.24*h.d);
  Vec disk={rnd()-.5,rnd()-.5,rnd()-.5};
  if(nl>0&&Ray(key+disk*.32).trace(start,mode,78).i<0)light+=nl;
  if(nb>0&&Ray(rim+disk*.31).trace(start,mode,60).i<0)back+=nb;
 }
 ao/=samples;light/=samples;back/=samples;
 double sky=.56+.14*normal.y+.026*normal.z;
 Vec diffuse=Vec{.98,.97,1.04}*(sky*(.36+.64*ao))+Vec{1.15,.975,.79}*sqrt(light)*.69+Vec{.89,.99,1.13}*sqrt(back)*.82;
 if(mode)diffuse=diffuse*.74+Vec{.25,.25,.25};
 auto col=colors[vox[ix]&255];Vec pigment{double(col[0]),double(col[1]),double(col[2])};
 return diffuse.mul(pigment)+Vec{6,5,4}*(ao+.5);
}
struct Cache{
 vector<Vec> values; vector<int> ind;
 Cache(int mode):ind(N*6,-1){
  for(int i=0;i<N;i++)if(vox[i]&&(!mode||zones[i]>=2)){
   for(int f=0;f<6;f++){
    int j=i+stride[f/2]*(f%2?1:-1);
    if(j>=0&&j<N&&vox[j]&&(!mode||zones[j]>=2))continue;
    seed=i*17821+f*30412+1;
    ind[6*i+f]=values.size(); values.push_back(illumination(i,f,mode));
   }
  }
 }
};
Cache *caches[2];
Vec shade(Hit h,Ray&ray,Vec start,int mode,double pix){
 int axis=h.a,sg=-ray.sign[axis],f=axis*2+(sg>0),k=caches[mode]->ind[h.i*6+f];
 if(k<0)return {55,47,44};
 Vec col=caches[mode]->values[k];
 Vec p=start+ray.d*h.d;
 int d=dim[h.i]; Vec c=p*(1./d);
 int u=(axis+1)%3,v=(axis+2)%3;
 double r=fract(c[u]),s=fract(c[v]);
 double a=min(r,1-r)*d,b=min(s,1-s)*d;
 double q=min(a,b),bevel=min(.18,.091*d);
 double edge=sat(1-q/bevel);
 double w=(a<b?u:v)==1?1:.55;
 double highlight=((a<b?r:s)>.5?1:-.65)*w;
 col=col*(1.-edge*.24+.18*edge*highlight)+Vec{16,14,12}*(max(0.,highlight)*edge);
 if(mode)col=col*(1.+.13*edge);
 return col;
}
void readfile(const char*path,void*data,size_t sz){
 FILE* f=fopen(path,"rb");if(!f)exit(2);fread(data,1,sz,f);fclose(f);
}
int main(int argc,char**argv){
 readfile("field.dat",vox,sizeof(vox));readfile("dim.dat",dim,sizeof(dim));readfile("zones.dat",zones,sizeof(zones));readfile("pal.dat",colors,sizeof(colors));
 int width=atoi(argv[2]),height=atoi(argv[3]),samples=atoi(argv[4]);
 double yaw=atof(argv[5])*M_PI/180,tilt=atof(argv[6])*M_PI/180;
 double y0=atof(argv[7]),z0=atof(argv[8]),unit=atof(argv[9])/height;
 int mode=atoi(argv[10]);
 if(mode)for(int i=0;i<N;i++)if(zones[i]==2&&vox[i]>>8==5)zones[i]=1;
 caches[0]=new Cache(0);if(mode)caches[1]=new Cache(1);
 Vec toEye={sin(yaw)*cos(tilt),sin(tilt),cos(yaw)*cos(tilt)},X={cos(yaw),0,-sin(yaw)},Y={-sin(yaw)*sin(tilt),cos(tilt),-cos(yaw)*sin(tilt)},mid={48,y0,48+z0};
 Ray ray(toEye*(-1));
 vector<unsigned char> data(3*width*height);
 atomic<int> row=0;
 auto render=[&](){
 for(int py=row++;py<height;py=row++){
 for(int px=0;px<width;px++){
   seed=px*12319+py*93023+1;
   Vec result={};
   for(int j=0;j<samples;j++)for(int l=0;l<samples;l++){
    double x=(px+(l+.5)/samples)-width*.5,y=height*.5-(py+(j+.5)/samples);
    Vec start=mid+X*(x*unit)+Y*(y*unit)+toEye*260;
    double v=py/double(height),u=px/double(width),r=sqrt((u-.47)*(u-.47)*.44+(v-.41)*(v-.41));
    Vec bg=mode?Vec{30,36,43}+Vec{22,22,22}*(1-r):Vec{99,84,69}+Vec{55,54,51}*(v*v)-Vec{50,41,33}*r;
    Hit hit=ray.trace(start);
    if(hit.i>=0){
     Vec base=shade(hit,ray,start,0,unit);
     if(!mode)bg=base;
     else{
      Hit anatomy=ray.trace(start,1);
      if(anatomy.i<0)bg=bg*.45+Vec{43,52,61}+base*.21;
      else bg=shade(anatomy,ray,start,1,unit);
     }
    }else if(!mode&&y0<130&&tilt>.001){
     Vec foot=start+ray.d*(start.y/toEye.y);double dx=foot.x-48,dz=foot.z-48;
     double dist=hypot(dx,dz);
     if(dist<200){
      double contact=exp(-pow((abs(dx)-12)*.11,2)-pow((dz-6)*.055,2));
      double shadow=exp(-pow((dx-10)*.023,2)-pow((dz+6)*.032,2));
      double cast=0;
      if(dist<130){Vec jitter={rnd()-.5,rnd()-.5,rnd()-.5};if(Ray(key+jitter*.37).trace(foot+Vec{0,.01,0}).i>=0)cast=.48;}
      bg=bg*((1-.68*contact)*(1-.26*shadow)*(1-cast*sat(1-dist/120.)));
     }
    }
    result=result+bg;
   }
   for(int i=0;i<3;i++)data[(px+width*py)*3+i]=min(255.,max(0.,result[i]/(samples*samples)+.5));
 }
 }
 };
 vector<thread> pool;for(int i=0;i<6;i++)pool.emplace_back(render);
 for(auto&t:pool)t.join();
 FILE*out=fopen(argv[1],"wb");fwrite(data.data(),1,data.size(),out);fclose(out);
}
