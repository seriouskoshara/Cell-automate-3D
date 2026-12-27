import fs from 'node:fs';
import {deflateSync,crc32} from 'node:zlib';
const [base,w,h,...src]=process.argv.slice(2), n=+w*3,H=+h;
const files=src.map(f=>fs.readFileSync(f));
const buf=Buffer.alloc((n*files.length+1)*H);
for(let y=0;y<H;y++)files.forEach((v,i)=>v.copy(buf,y*(n*files.length+1)+1+n*i,y*n,y*n+n));
function int(x){const b=Buffer.alloc(4);b.writeUInt32BE(x);return b}
function chunk(t,...d){const body=Buffer.concat([Buffer.from(t),...d]);return Buffer.concat([int(body.length-4),body,int(crc32(body))])}
fs.writeFileSync(base+'.png',Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',int(+w*files.length),int(H),Buffer.from([8,2,0,0,0])),chunk('IDAT',deflateSync(buf)),chunk('IEND')]));
