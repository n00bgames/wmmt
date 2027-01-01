// Multi-resolution, 32-bit Windows icon. The four bars match the dashboard mark.
import {writeFileSync} from 'node:fs';
const sizes=[16,20,24,32,40,48,64,96,128,256];
const header=Buffer.alloc(6+16*sizes.length);
header.writeUInt16LE(1,2);
header.writeUInt16LE(sizes.length,4);
const parts=[header];
let offset=header.length;
function rounded(x,y,x0,y0,x1,y1,r) {
  return Math.hypot(Math.max(x0+r-x,0,x-x1+r),Math.max(y0+r-y,0,y-y1+r))<=r;
}
for(const [i,n] of sizes.entries()){
  const stride=Math.ceil(n/32)*4, pixels=n*n*4;
  const bytes=Buffer.alloc(40+pixels+stride*n);
  [40,n,n*2].forEach((v,j)=>bytes.writeUInt32LE(v,4*j));
  bytes.writeUInt16LE(1,12);
  bytes.writeUInt16LE(32,14);
  bytes.writeUInt32LE(pixels,20);
  for(let row=0;row<n;row++)for(let col=0;col<n;col++){
    let inside=0,bars=0;
    for(let v=0;v<4;v++)for(let u=0;u<4;u++){
      const x=(col+(u+.5)/4)*32/n, y=(n-1-row+(v+.5)/4)*32/n;
      if(!rounded(x,y,.2,.2,31.8,31.8,6))continue;
      inside++;
      const left=n===16?2:3, width=n===16?4:5;
      const idx=Math.floor((x-left)/(n===16?8:7));
      const start=left+idx*(n===16?8:7);
      if(idx>=0 && idx<4 && rounded(x,y,start,[17,9,14,5][idx],start+width,26,.72))bars++;
    }
    const a=40+4*(row*n+col);
    const mix=inside?bars/inside:0;
    [21,18,16].forEach((b,k)=>bytes[a+k]=Math.round(b+mix*([77,184,232][k]-b)));
    bytes[a+3]=Math.round(255*inside/16);
    if(!inside)bytes[40+pixels+row*stride+(col>>3)]|=128>>(col%8);
  }
  const d=6+16*i;
  header[d]=header[d+1]=n%256;
  header.writeUInt16LE(1,d+4);
  header.writeUInt16LE(32,d+6);
  header.writeUInt32LE(bytes.length,d+8);
  header.writeUInt32LE(offset,d+12);
  offset+=bytes.length;
  parts.push(bytes);
}
writeFileSync(new URL('./WMMT.ico',import.meta.url),Buffer.concat(parts));
