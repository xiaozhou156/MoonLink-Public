// Only the offline preview bundle includes demo devices and the simulated desktop.
const demoQuery=new URLSearchParams(location.search);
const samplePeers=[
 {id:'a'.repeat(64),name:'书房工作站',online:true,ready:true},
 {id:'b'.repeat(64),name:'游戏电脑',online:true,ready:true},
 {id:'c'.repeat(64),name:'随身笔记本',online:false,ready:false}
];
let demoStatus=demoQuery.get('status')||'roster',demoToken=0,demoPrefs={},demoName='我的手机',demoStats=false,demoTouch=true;
try{demoPrefs=JSON.parse(localStorage.getItem('mlsample')||'{}')||{}}catch(_){}
function simulate(o){
  const evt=window.mobileReceive;
  switch(o.kind){
  case 'ready':
    const prefs=Object.assign({recent:[samplePeers[0].id],stars:[samplePeers[0].id]},demoPrefs);
    if(demoQuery.has('theme'))prefs.theme=demoQuery.get('theme');
    evt({kind:'init',name:demoName,os:'手机预览',prefs});evt({kind:'identity',id:'91db07e419fb'+'0'.repeat(52)});
    evt({kind:demoStatus,peers:samplePeers});break;
  case 'rename':demoName=o.name;break;
  case 'save':demoPrefs=o.prefs;try{localStorage.setItem('mlsample',JSON.stringify(demoPrefs))}catch(_){}break;
  case 'retry':evt({kind:demoStatus,peers:samplePeers});break;
  case 'requestJoin':
    demoStatus='pending';evt({kind:'pending'});
    setTimeout(()=>{demoStatus='roster';evt({kind:'roster',peers:samplePeers})},1800);break;
  case 'stop':demoToken++;break;
  case 'connect':{
    const t=++demoToken;
    ['asking','checking','up','launching','playing'].forEach((kind,i)=>setTimeout(()=>{
      if(t!==demoToken||!attempt)return;
      evt({kind,peer:o.peer,route:pref.path==='auto'?'p2p':'https'});
      if(kind==='playing')demoStream();
    },i*220));break;
  }}
}
function demoStream(){
  const p=$('#preview');
  demoStats=pref.stats;demoTouch=pref.trackpad;
  p.hidden=false;
  p.innerHTML='<div class="desk"><div class="screenbg"></div><div class="apps"><span>'+ic('pc',30)+'此电脑</span><span>'+logo()+'月桥远程</span></div><div class="task"><span class="win"></span>'+logo()+ic('pc',19)+ic('game',21)+'</div><span class="cursor">'+ic('cursor',22)+'</span></div><div id="strip"></div><div id="perf"></div><div id="keys" hidden></div><span class="watermark">操作预览 · 非实机画面</span>';
  demoBar();
  const d=$('.desk'),c=$('.cursor');let coord=null;
  d.onpointerdown=e=>{coord=[e.clientX,e.clientY];d.setPointerCapture(e.pointerId);if(!demoTouch)d.onpointermove(e)};
  d.onpointerup=d.onpointercancel=()=>coord=null;
  d.onpointermove=e=>{
    if(!coord)return;const r=d.getBoundingClientRect();
    const x=demoTouch?c.offsetLeft+e.clientX-coord[0]:e.clientX-r.x,y=demoTouch?c.offsetTop+e.clientY-coord[1]:e.clientY-r.y;
    c.style.left=Math.max(0,Math.min(r.width-10,x))+'px';c.style.top=Math.max(0,Math.min(r.height-10,y))+'px';coord=[e.clientX,e.clientY];
  };
}
function demoBar(){
 const b=(k,i,t,cls='')=>'<button data-act="demo'+k+'" class="'+cls+'">'+ic(i,18)+t+'</button>';
 $('#strip').innerHTML=b('Hide','down','')+b('Keys','key','键盘')+b('Touch','mouse',demoTouch?'触控板':'触摸')+b('Stats','stats','性能',demoStats?'active':'')+b('Quit','quit','断开','exit');
 const route=pref.path==='https'?'加密中转':'P2P 直连',fps=pref.path==='https'?30:pref.fps;
 const height=pref.path==='https'?720:pref.resolution;
 const codec={h264:'H.264',av1:'AV1'}[pref.codec]||'HEVC';
 $('#perf').hidden=!demoStats;
 $('#perf').innerHTML='<span>'+route+'  ·  18 ms</span><span>'+height*16/9+' × '+height+'   '+codec+'   '+fps+'.0 FPS</span><span>解码 3.2 ms   丢帧 0.0%</span><span class="brief">18 ms  ·  '+fps+'.0 FPS</span>';
}
function previewAction(a){
 switch(a){
 case 'demoHide':$('#strip').innerHTML=btn('demoShow','down','展开工具栏','icon',19);break;
 case 'demoShow':demoBar();break;
 case 'demoKeys':{
  const k=$('#keys');k.hidden=!k.hidden;
  k.innerHTML=['Esc','Ctrl','Alt','Win','Tab','Enter','⌫'].map(t=>action('demoInput',t,'')).join('');break;}
 case 'demoStats':demoStats=!demoStats;demoBar();break;
 case 'demoTouch':demoTouch=!demoTouch;demoBar();break;
 case 'demoInput':toast('预览不会向电脑发送按键');break;
 case 'demoQuit':window.mobileReceive({kind:'finished'});break;
 }
}
function previewBack(){if(!$('#keys').hidden)$('#keys').hidden=true;else previewAction('demoQuit');return true}
function endPreview(){$('#preview').hidden=true;$('#preview').innerHTML=''}
