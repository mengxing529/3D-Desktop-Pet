// Offline stage-two player. Page-local input only.
{
const rig=__RIG__, jointCount=rig.parent.length, attr=doc.meshes[0].primitives[0].attributes;
const read=(id,type=Float32Array)=>view(doc.accessors[id].bufferView,type);
for(const [i,id,type,format] of [[3,attr.JOINTS_0,Uint8Array,gl.UNSIGNED_BYTE],[4,attr.WEIGHTS_0,Float32Array,gl.FLOAT]]){
 bind(gl.ARRAY_BUFFER,read(id,type));gl.enableVertexAttribArray(i);
 gl.vertexAttribPointer(i,4,format,false,0,0)
}
const boneLoc=uniform('skin[0]'),active=uniform('animated'),device=uniform('device');
gl.uniform1i(active,1);
const matrices=new Float32Array(jointCount*16);
const clips=doc.animations.map(clip=>clip.samplers.map(s=>read(s.output)));
const clamp=(x,lo,hi)=>Math.max(lo,Math.min(hi,x));
function blend(a,b,t){
 const r=a.slice();
 for(let i=0;i<3;i++)r[i]+=t*(b[i]-a[i]);
 for(let i=3;i<r.length;i+=4){
  let dot=0;
  for(let j=i;j<i+4;j++)dot+=a[j]*b[j];
  for(let j=i;j<i+4;j++)r[j]=(1-t)*a[j]+(dot<0?-t:t)*b[j];
  const len=Math.hypot(r[i],r[i+1],r[i+2],r[i+3]);
  for(let j=i;j<i+4;j++)r[j]/=len
 }
 return r
}
function sample(tracks,t){
 const frame=t*30%(tracks[0].length/3-1),a=Math.floor(frame);
 const at=k=>tracks.flatMap((tr,j)=>Array.from(tr.subarray(k*(j?4:3),(k+1)*(j?4:3))));
 return blend(at(a),at(a+1),frame-a)
}
function pose(v){
 // Column-major world transform, pre-multiplied by each joint's inverse bind.
 for(let i=0;i<jointCount;i++){
  const j=i*4+3,x=v[j],y=v[j+1],z=v[j+2],w=v[j+3],p=rig.parent[i]*16,o=i*16;
  const r=[1-2*(y*y+z*z),2*(x*y+z*w),2*(x*z-y*w),
           2*(x*y-z*w),1-2*(x*x+z*z),2*(y*z+x*w),
           2*(x*z+y*w),2*(y*z-x*w),1-2*(x*x+y*y)];
  const [a,b,c]=rig.joints[i],m=matrices;
  for(let k=0;k<3;k++){
   const u=i?m[p+k]:+(k===0),l=i?m[p+4+k]:+(k===1),h=i?m[p+8+k]:+(k===2);
   for(let n=0;n<3;n++)m[o+n*4+k]=u*r[n*3]+l*r[n*3+1]+h*r[n*3+2];
   const centre=i?m[p+12+k]+u*a+l*b+h*c:v[k];
   m[o+12+k]=centre-a*m[o+k]-b*m[o+4+k]-c*m[o+8+k]
  }
  m[o+15]=1
 }
 gl.uniformMatrix4fv(boneLoc,false,matrices)
}
const style=document.createElement('style');
style.textContent=`
#actions{position:absolute;top:4vh;left:50%;transform:translateX(-50%);display:flex;gap:3px;padding:5px;background:#0b1524d9;border:1px solid #476079;border-radius:14px;white-space:nowrap}
#actions button{font-weight:550}#feedback{position:absolute;top:45%;right:4vw;pointer-events:none;text-align:right}
#feedback strong{display:block;font-size:22px;color:#80edff;margin-bottom:7px}
#feedback span{color:#c7ddec}#feedback div{font-size:13px;color:#94acc7;margin-top:10px}
#pulse{position:absolute;pointer-events:none;min-width:36px;text-align:center;padding:8px;border-radius:24px;font-weight:600;background:linear-gradient(145deg,#acffff,#24dfff 48%,#398dff);color:#082946;box-shadow:0 0 18px #4ddcffab}
@media(max-width:900px){header,aside{display:none}#actions{top:1vh}#feedback{top:12%;font-size:12px}#feedback div{display:none}}
`;
document.head.append(style);
document.querySelector('header small').textContent='动作检视  /  27 个关节';
document.querySelector('h1').textContent='娜美';
document.body.insertAdjacentHTML('beforeend','<section id="actions"><button>待机</button><button>行走</button><button>键鼠演示</button><button>实时互动</button><button id="pause">暂停</button></section><section id="feedback"><strong></strong><span></span><div></div></section>');
const buttons=[...document.querySelectorAll('#actions button')], feedback=document.querySelector('#feedback');
const pulse=document.createElement('div');
pulse.id='pulse';pulse.hidden=true;document.body.append(pulse);
function flash(text,[x,z]){
 const u=Math.cos(yaw)*x+Math.sin(yaw)*z;
 const v=110*Math.cos(pitch)-(z*Math.cos(yaw)-x*Math.sin(yaw))*Math.sin(pitch);
 const size=scale*fit()*innerHeight/2000;
 pulse.hidden=false;pulse.textContent=text;
 pulse.style.left=((1+dx)*innerWidth/2+size*u)+'px';
 pulse.style.top=((.94-dy)*innerHeight/2-size*v)+'px';
 for(const a of pulse.getAnimations())a.cancel();
 pulse.animate([{opacity:0,transform:'translate(-50%,-60%) scale(.5)'},{opacity:1,offset:.16,transform:'translate(-50%,-110%)'},{opacity:0,transform:'translate(-50%,-280%) scale(1.15)'}],{duration:740,fill:'forwards'})
}
const codes=[
 'Backquote Digit1 Digit2 Digit3 Digit4 Digit5 Digit6 Digit7 Digit8 Digit9 Digit0 Minus Equal Backspace',
 'Tab KeyQ KeyW KeyE KeyR KeyT KeyY KeyU KeyI KeyO KeyP BracketLeft BracketRight Backslash',
 'CapsLock KeyA KeyS KeyD KeyF KeyG KeyH KeyJ KeyK KeyL Semicolon Quote Enter Delete',
 'ShiftLeft KeyZ KeyX KeyC KeyV KeyB KeyN KeyM Comma Period Slash ShiftRight ArrowUp End',
 'ControlLeft MetaLeft AltLeft Space Space Space Space Space Space Space AltRight ArrowLeft ArrowDown ArrowRight'
].map(row=>row.split(' '));
const keys=new Map();
codes.forEach((row,j)=>row.forEach((name,i)=>keys.set(name,[184-16*i,222-16*j])));
keys.set('Space',[88,158]);
let mode=2,time=0,paused=false,prev=0,current,from,start=0;
let key=[72,190],mouse=[-154,186],targetMouse=mouse,downAt=-1,button=0,clickAt=-1,label='',buttonLabel='',pressed=0;
function focusWork(){
 reset();pitch=.27;scale=1.65;dy=-.57
}
function select(i){
 from=current;start=performance.now();mode=i;time=0;paused=false;prev=0;
 buttons.forEach((b,j)=>b.setAttribute('aria-pressed',j===i));
 buttons[4].textContent='暂停';
 if(i>1)focusWork();else reset(i===1?58:0);
 feedback.hidden=i<2;
 feedback.lastChild.textContent=i===3?'在本页按键或移动鼠标，拖动可旋转':'选择「实时互动」试用键鼠';
 label='';buttonLabel='';downAt=clickAt=-1;button=0;pulse.hidden=true
}
buttons.slice(0,4).forEach((b,i)=>b.onclick=()=>{select(i);b.blur()});
buttons[4].onclick=()=>{paused=!paused;buttons[4].textContent=paused?'继续':'暂停';buttons[4].blur()};
window.addEventListener('keydown',e=>{
 if(mode!==3||paused||e.ctrlKey||e.metaKey||e.altKey||e.target.tagName==='BUTTON')return;
 if(keys.has(e.code)&&e.code!=='Tab')e.preventDefault();
 if(e.repeat&&time-downAt<.125)return;
 key=keys.get(e.code)||[184,222];label=e.code.replace(/^(Key|Digit)/,'');downAt=time;
 flash(label,key)
});
canvas.addEventListener('pointermove',e=>{
 if(mode!==3||paused||grab&&e.buttons===1)return;
 targetMouse=[-154+60*(e.clientX/innerWidth-.5),215-52*e.clientY/innerHeight]
});
canvas.addEventListener('pointerdown',e=>{
 if(mode!==3||paused||![0,2].includes(e.button))return;
 button=e.button===0?1:2;buttonLabel=button===1?'左键':'右键';clickAt=time;
 flash(buttonLabel,mouse)
});
canvas.addEventListener('contextmenu',e=>{if(mode===3)e.preventDefault()});
function grid(data,x,z,k,width){
 const u=clamp(x/16,0,width-1.00001),v=clamp((z-158)/16,0,3.99999);
 const a=Math.floor(u),b=Math.floor(v),i=(k*5+b)*width+a;
 const row=j=>blend(data[j],data[j+1],u-a);
 return blend(row(i),row(i+width),v-b)
}
function live(dt){
 const age=time-downAt;
 pressed=clamp(Math.min((age-.045)/.045,(.21-age)/.09),0,1);
 const [x,z]=key;
 const k=blend(grid(rig.key,x+24,z,0,14),grid(rig.key,x+24,z,1,14),pressed);
 mouse=mouse.map((u,i)=>u+(targetMouse[i]-u)*(1-Math.exp(-dt*20)));
 if(time-clickAt>.18)button=0;
 const h=grid(rig.mouse,mouse[0]+184,mouse[1],button,5);
 for(let i=3+3*4;i<3+11*4;i++)k[i]=h[i];
 return current?blend(current,k,1-Math.exp(-dt*36)):k
}
// A single dynamic vertex buffer for the keyboard, keycaps and mouse.
const vao=gl.createVertexArray(),buffer=gl.createBuffer();
gl.bindVertexArray(vao);gl.bindBuffer(gl.ARRAY_BUFFER,buffer);
[0,2,5].forEach((id,i)=>{gl.enableVertexAttribArray(id);gl.vertexAttribPointer(id,3,gl.FLOAT,false,36,i*12)});
gl.bindVertexArray(null);
const vertices=new Float32Array(50000);
let count=0;
function vertex(x,y,z,n,c){
 vertices[count++]=x*.001;vertices[count++]=y*.001;vertices[count++]=z*.001;
 vertices.set(n,count);count+=3;vertices.set(c,count);count+=3
}
function box(x,y,z,w,h,d,c){
 const quad=(a,b,u,v,n)=>{for(const t of [a,b,u,u,v,a])vertex(x+t[0]*w,y+t[1]*h,z+t[2]*d,n,c)};
 quad([-1,1,-1],[1,1,-1],[1,1,1],[-1,1,1],[0,1,0]);
 quad([-1,-1,-1],[1,-1,-1],[1,-1,1],[-1,-1,1],[0,-1,0]);
 for(const s of [-1,1]){
  quad([-1,1,s],[1,1,s],[1,-1,s],[-1,-1,s],[0,0,s]);
  quad([s,1,-1],[s,1,1],[s,-1,1],[s,-1,-1],[s,0,0])
 }
}
const ice=[.80,.9,1],mint=[.06,.97,1],navy=[.13,.20,.31],blue=[.29,.54,.75];
function shell(x,z){
 const point=(a,b,c)=>{
  const u=Math.cos(a)*Math.cos(b),v=Math.sin(a),w=Math.cos(a)*Math.sin(b);
  vertex(x+25*u,103+23*v,z+35*w,[u,v,w],c)
 };
 for(let i=-2;i<8;i++)for(let j=0;j<24;j++){
  const a=i*Math.PI/16,b=j*Math.PI/12,l=Math.PI/16,h=Math.PI/12;
  const c=j<12&&button===(j<6?1:2)?mint:i===-1?blue:i<0?navy:ice;
  point(a,b,c);point(a+l,b,c);point(a,b+h,c);
  point(a+l,b,c);point(a+l,b+h,c);point(a,b+h,c)
 }
 box(x,124,z+11,2.4,2,6,navy)
}
drawDesk=()=>{
 if(mode<2)return;
 count=0;
 box(80,96,190,115,5,43,navy);box(80,101,190,114,1,42,blue);
 for(let i=0;i<5;i++)for(let j=0;j<14;j++){
  if(i===4&&j>3&&j<10)continue;
  const space=i===4&&j===3,x=space?88:184-j*16,z=222-i*16;
  const hit=Math.abs(x-key[0])<(space?56:8.1)&&Math.abs(z-key[1])<=8.1;
  box(x,106-(hit?3*pressed:0),z,space?54:6.8,4,6.8,hit&&pressed>.1?mint:i===4||j===0||j===13?blue:ice)
 }
 shell(...mouse);
 gl.uniform1i(active,0);gl.uniform1i(device,1);
 gl.bindVertexArray(vao);gl.bindBuffer(gl.ARRAY_BUFFER,buffer);
 gl.bufferData(gl.ARRAY_BUFFER,vertices.subarray(0,count),gl.DYNAMIC_DRAW);
 gl.drawArrays(gl.TRIANGLES,0,count/9);gl.bindVertexArray(null);
 gl.uniform1i(active,1);gl.uniform1i(device,0)
};
function frame(now){
 requestAnimationFrame(frame);
 const dt=prev?Math.min(.09,(now-prev)/1000):0;prev=now;
 if(!ready||paused)return;
 time+=dt;
 let target=mode===3?live(dt):sample(clips[mode],time);
 if(mode===2){
  const a=Math.PI*time/2,t=time%4/4;
  const which=Math.floor(t*10+.5)%10;
  key=rig.demo[which];
  mouse=[-154+27*Math.cos(3*a),186+20*Math.sin(2*a)];
  pressed=(.5+.5*Math.cos(10*a))**3;button=t>.30&&t<.36?1:t>.70&&t<.76?2:0
 }
 if(mode>=2){
  const title=mode===3?label||'试按 A 或 L':'键鼠演示';
  const msg=button?(button===1?'鼠标左键':'鼠标右键'):mode===3&&time-clickAt<.7?buttonLabel:'鼠标跟随';
  if(feedback.firstChild.textContent!==title)feedback.firstChild.textContent=title;
  if(feedback.children[1].textContent!==msg)feedback.children[1].textContent=msg
 }
 const t=clamp((now-start)/380,0,1);
 current=from&&t<1?blend(from,target,t*t*(3-2*t)):target;
 pose(current);draw()
}
select(2);requestAnimationFrame(frame);
}
