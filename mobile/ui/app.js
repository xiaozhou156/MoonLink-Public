const $=s=>document.querySelector(s),page=$('#page'),nav=$('#nav'),sheet=$('#sheet'),veil=$('#veil');
const defaults={resolution:1080,fps:60,bitrate:15,codec:'auto',path:'auto',trackpad:true,stats:false,hostSound:false,theme:'system',stars:[],recent:[],aliases:{}};
const deviceID=/^[0-9a-f]{64}$/;
const paths={direct:'局域网直连',p2p:'P2P 直连',turn:'高速中转',https:'加密中转',checking:'正在选路'};
const errors={
  denied:'这台电脑未接受连接，请检查设备是否仍在月桥网络中，或更新电脑端。',
  notReady:'电脑在线，但串流服务暂不可用。请检查电脑端的串流主机状态。',
  busy:'这台电脑正在串流，稍后可以再试。',
  timeout:'等待连接超时，请检查网络和电脑的在线状态。',
  failed:'无法建立串流通道，可以在串流设置中切换为加密中转再试。',
  pairing:'未能完成设备验证。请确认电脑端已更新至月桥 0.6.0 或更高版本。',
  changed:'电脑的串流证书已更换。请确认你刚重新安装过这台电脑的串流服务，再选择重新验证。',
  desktop:'电脑没有可用的桌面。请检查电脑端串流服务和显示器。',
  appBusy:'电脑正在运行其他串流应用，请先在电脑上结束该会话。',
  stream:'播放未能开始。可先尝试 720p、30 帧和 H.264 编码。',
  closed:'连接已结束。电脑可能进入休眠，或当前网络发生了变化。',
  offline:'手机与月桥网络的连接中断，正在重新连接。',
  device:'无法读取手机的设备身份，请解锁后重试。',
  config:'没有可用的月桥网络配置，请使用与你的电脑配套的安装包。',
  memberLimit:'网络中的设备数已达到上限，请先在管理电脑移除不用的设备。',
  saveFailed:'未能保存入网申请，稍后再试。',
  duplicate:'设备身份已在其他位置使用。请核对手机身份。'
};
let pref={...defaults},tab='home',filter='all',searching=false,term='',modal='',selected='',os='手机',name='',id='',version='0.7.1',status='starting',peers=[],attempt=null,toastTimer=0;
const scheme=window.matchMedia('(prefers-color-scheme:dark)');
const currentTheme=()=>pref.theme==='system'?(scheme.matches?'dark':'light'):pref.theme;
const label=d=>(d&&pref.aliases[d.id])||(d&&d.name)||'我的电脑';
const online=d=>!!(d&&d.online&&d.ready);
const deviceState=d=>!d||!d.online?'离线':d.ready?'可连接':'串流未就绪';
const keyShort=k=>k?k.slice(0,12).toUpperCase().match(/.{1,4}/g).join('-'):'获取中…';
const dot=(v,w=false)=>'<i class="dot '+(v?'good':w?'warm':'')+'"></i>';
const getDevice=k=>peers.find(d=>d.id===k);
const settings=()=>({resolution:pref.resolution,fps:pref.fps,bitrate:pref.bitrate,codec:pref.codec,path:pref.path,trackpad:pref.trackpad,hostSound:pref.hostSound,stats:pref.stats});
function send(data){
  if(SAMPLE)return simulate(data);
  const body=JSON.stringify(data);
  if(window.MoonLink&&typeof window.MoonLink.postMessage==='function')window.MoonLink.postMessage(body);
  else if(window.webkit&&window.webkit.messageHandlers&&window.webkit.messageHandlers.MoonLink)window.webkit.messageHandlers.MoonLink.postMessage(body);
}
function save(){send({kind:'save',prefs:pref})}
function theme(){
  document.documentElement.dataset.theme=currentTheme();
  $('meta[name=theme-color]').content=currentTheme()==='dark'?'#1c1d1f':'#f4f6f9';
  send({kind:'theme',dark:currentTheme()==='dark'});
}
if(scheme.addEventListener)scheme.addEventListener('change',theme);else scheme.addListener(theme);
function toast(msg){
  const t=$('#toast');t.textContent=msg;t.className='visible';clearTimeout(toastTimer);
  toastTimer=setTimeout(()=>t.className='',2600);
}
function monitor(d,n=0){return '<span class="monitor '+(!online(d)?'off':n%2?'alt':'')+'"><i></i><b></b></span>'}
function favorite(d){return !!d&&pref.stars.includes(d.id)}
function rank(d){return (online(d)?0:d.online?10000:20000)+(pref.recent.includes(d.id)?pref.recent.indexOf(d.id):500)+(favorite(d)?0:100)}
function ranked(){return peers.slice().sort((a,b)=>rank(a)-rank(b)||label(a).localeCompare(label(b),'zh-Hans-CN'))}
function network(){
  const t={roster:'已联网',offline:'重连中',pending:'待加入',unregistered:'未入网',rejected:'未入网',starting:'连接中',device:'身份异常',config:'配置异常',duplicate:'身份冲突'}[status]||'未连接';
  return '<button class="netbtn" data-act="network">'+dot(status==='roster',status==='pending')+'月桥网络 · '+t+'</button>';
}
function header(){
  if(tab==='home')return '<div class="header"><div class="brand">'+logo()+'月桥远程'+(SAMPLE?'<span class="previewtag">预览</span>':'')+'</div><div class="row">'+network()+btn('add','add','添加设备','icon',24)+'</div></div>';
  return '<div class="header"><h1>'+(tab==='prefs'?'串流设置':'我的')+'</h1>'+(tab==='prefs'?'<button class="link" data-act="reset">恢复默认</button>':btn('about','info','关于月桥'))+'</div>';
}
function action(a,title,kind='primary full'){return '<button class="'+kind+'" data-act="'+a+'">'+title+'</button>'}
function step(n,title,body){return '<div class="steps"><b>'+n+'</b><div><strong>'+title+'</strong><p>'+body+'</p></div></div>'}
function row(a,icon,title,value='',subtitle=''){
 return '<button class="item" data-act="'+a+'">'+ic(icon,20)+'<div class="flex">'+title+(subtitle?'<p>'+subtitle+'</p>':'')+'</div>'+(value?'<span class="value cut">'+value+'</span>':'')+ic('right',16)+'</button>';
}
function hero(d){
  const starred=favorite(d),usable=online(d),recent=pref.recent.includes(d.id);
  return '<article class="hero"><div class="between"><span class="tag">'+ic(recent?'clock':starred?'star':'pc',16)+(recent?'最近连接':starred?'我的收藏':'我的电脑')+'</span><div class="row"><button class="icon" data-act="star:'+d.id+'" aria-label="'+(starred?'取消收藏':'收藏')+'">'+ic('star',20,starred?'#ffda7a':'none')+'</button>'+btn('detail:'+d.id,'more','设备详情','icon',22)+'</div></div>'+
    '<h2 class="cut">'+esc(label(d))+'</h2><div class="stat">'+dot(usable,d.online)+deviceState(d)+'<span class="line"></span>Windows'+(usable?'<span class="line"></span>'+ic('signal',14)+(pref.path==='https'?'加密中转':'自动选路'):'')+'</div>'+
    '<div class="herobottom">'+action((usable?'connect:':'detail:')+d.id,usable?'进入桌面'+ic('arrow',18):'查看详情','primary')+action('quality',ic('tune',15)+pref.resolution+'p · '+pref.fps+' 帧','heroq')+'</div></article>';
}
function device(d,n){
 return '<article class="device"><button class="lead" data-act="detail:'+d.id+'">'+monitor(d,n)+'<span class="flex"><span class="txt cut">'+esc(label(d))+'</span><span class="stat">'+dot(online(d),d.online)+deviceState(d)+(favorite(d)?ic('star',13,'currentColor'):'')+'</span></span></button>'+
    (online(d)?action('connect:'+d.id,'连接','cardbtn'):'' )+btn('detail:'+d.id,'more','更多操作','icon',18)+'</article>';
}
function blank(icon,title,body='',button=''){return '<div class="card blank">'+ic(icon,32)+'<h3>'+title+'</h3>'+(body?'<p>'+body+'</p>':'')+button+'</div>'}
function welcome(){
  const wait=status==='pending',join=['pending','unregistered','rejected'].includes(status);
  if(!join)return '<div class="card blank">'+(status==='starting'||status==='offline'?'<div class="pulse"></div>':ic('info',32))+'<h3>'+(status==='starting'?'正在连接月桥网络':status==='offline'?'正在重新连接':'无法连接')+'</h3><p>'+esc(errors[status]||'正在同步你的电脑列表')+'</p>'+(status==='starting'?'':action('retry','重新连接','mutebtn'))+'</div>';
  return '<div class="card join">'+(wait?ic('clock',29):ic('net',29))+'<h2>'+(wait?'等待添加手机':status==='rejected'?'尚未加入网络':'把手机加入月桥')+'</h2><p>'+(wait?'在管理电脑的「全部设备」中核对这台手机的标识，点「添加为我的设备」。添加后这里会自动更新。':'首次加入时，用管理电脑确认一次。之后直接点电脑卡片就能进入桌面。')+'</p><div class="identity"><span class="small cut">'+esc(name||os)+' · 设备标识</span><b>'+esc(keyShort(id))+'</b></div>'+(wait?action('retry','刷新状态','mutebtn full'):action('join',status==='rejected'?'重新申请加入':'申请加入我的网络'))+'</div>'+
   '<div class="card">'+row('rename','phone','手机名称',esc(name||os))+row('how','help','怎样添加这台手机？')+'</div>';
}
function deviceList(){
  let devices=ranked(),current=devices[0];
  if(filter==='star')devices=devices.filter(favorite);
  if(filter==='recent')devices=pref.recent.map(getDevice).filter(Boolean);
  if(searching)devices=devices.filter(d=>(label(d)+' '+d.name).toLowerCase().includes(term.trim().toLowerCase()));
  if(filter==='all'&&!searching&&current)devices=devices.slice(1);
  if(!devices.length){
    if(searching)return blank('search','没有找到设备','试试搜索电脑名称或备注');
    if(filter==='star')return blank('star','还没有收藏','轻点电脑卡片上的星标即可收藏');
    if(filter==='recent')return blank('clock','暂无连接记录');
    if(peers.length)return '<div class="card">'+row('add','add','添加另一台电脑')+'</div>';
    return blank('pc','还没有电脑','在电脑上安装月桥远程，并加入同一个网络。',action('add','添加电脑','mutebtn'));
  }
  return devices.map(device).join('');
}
function home(){
  if(status!=='roster')return welcome();
  const first=ranked()[0],count=peers.filter(online).length;
  return (first&&!searching&&filter==='all'?hero(first):'')+
   '<div class="sec"><h2>我的设备<small>'+count+' / '+peers.length+' 可用</small></h2><div class="row">'+btn('search',searching?'close':'search',searching?'关闭搜索':'搜索设备','icon',20)+btn('retry','refresh','刷新设备','icon',19)+'</div></div>'+
   (searching?'<input type="search" id="term" maxlength="42" placeholder="搜索设备" value="'+esc(term)+'" aria-label="搜索设备">':'')+
   '<div class="chips">'+[['all','全部'],['star','收藏'],['recent','最近连接']].map(([k,v])=>action('filter:'+k,v,k===filter?'sel':'')).join('')+'</div><div id="list">'+deviceList()+'</div>'+
   action('guide',ic('mouse',16)+'触控操作指南','guide');
}
const opts={
  resolution:[[720,'720p'],[1080,'1080p'],[1440,'2K'],[2160,'4K']],
  fps:[[30,'30'],[60,'60'],[90,'90'],[120,'120']],
  codec:[['auto','自动'],['h264','H.264'],['hevc','HEVC'],['av1','AV1']],
  path:[['auto','直连优先'],['https','加密中转']],
  theme:[['system','跟随系统'],['light','浅色'],['dark','深色']],
  trackpad:[[true,'触控板'],[false,'直接触摸']]
};
function choice(key,title){
  return '<div class="field"><div class="between"><strong>'+title+'</strong></div><div class="choices" role="group" aria-label="'+title+'">'+opts[key].map(([v,t],i)=>'<button class="'+(v===pref[key]?'sel':'')+'" aria-pressed="'+(v===pref[key])+'" data-act="opt:'+key+':'+i+'">'+t+'</button>').join('')+'</div></div>';
}
function toggle(key,title,help=''){
  return '<button class="item" role="switch" data-act="toggle:'+key+'" aria-checked="'+pref[key]+'"><div class="flex">'+title+(help?'<p>'+help+'</p>':'')+'</div><span class="switch"></span></button>';
}
const pct=()=>((pref.bitrate-.5)/499.5*100).toFixed(2)+'%';
function quality(){
 return choice('resolution','分辨率')+choice('fps','帧率 · FPS')+
  '<div class="field"><div class="between"><strong>视频码率</strong><label class="row small"><input type="number" id="rate" aria-label="视频码率" inputmode="decimal" min="0.5" max="500" step="0.5" value="'+pref.bitrate+'">Mbps</label></div><input type="range" id="range" aria-label="调整视频码率" min=".5" max="500" step=".5" value="'+pref.bitrate+'" style="--amount:'+pct()+'"><div class="between small"><span>0.5</span>'+action('suggest','使用推荐值','link')+'<span>500</span></div></div>';
}
function prefs(){
  return '<p class="hint">自动保存，下一次连接时生效</p><div class="card">'+quality()+choice('codec','视频编码')+'</div><p class="hint">最高可设置 500 Mbps。高帧率和高码率需要手机解码器、电脑和网络同时支持。</p>'+
  '<div class="sec"><h2>网络</h2></div><div class="card">'+choice('path','连接方式')+'</div><p class="hint">优先尝试 P2P 直连，失败时通过你的服务器加密中转。通过 HTTPS 中转连接时使用 720p、30 帧，码率最高 2 Mbps。</p>'+
  '<div class="sec"><h2>操作与声音</h2></div><div class="card">'+choice('trackpad','默认鼠标模式')+toggle('stats','显示性能统计','串流中也可以随时切换')+toggle('hostSound','电脑同时播放声音','关闭后仅在手机上播放')+'</div>'+
  '<div class="card">'+row('guide','mouse','触控操作指南')+'</div>';
}
function account(){
 return '<div class="card me"><span class="mark">'+ic('phone',32)+'</span><div class="flex"><h2 class="cut">'+esc(name||os)+'</h2><span class="stat">'+dot(status==='roster')+esc(os)+' · 控制端</span></div>'+btn('rename','edit','修改名称','icon',19)+'</div>'+
  '<div class="card">'+row('network','net','月桥网络',status==='roster'?'已连接':status==='pending'?'待加入':'未连接')+row('id','lock','设备标识',esc(keyShort(id)))+row('clear','clock','清空最近连接')+'</div>'+
  '<div class="card">'+choice('theme','外观')+row('guide','mouse','触控操作指南')+row('how','help','设备与连接帮助')+row('about','info','关于月桥','v'+esc(version))+'</div><p class="hint">仅连接你自己的电脑。如手机丢失，在管理电脑的月桥网络中移除此设备。</p>';
}
function render(reset=false){
  const active=document.activeElement;
  const focus=active&&active.id==='term';
  const previous=page.scrollTop;
  page.innerHTML='<div class="inner">'+header()+(tab==='home'?home():tab==='prefs'?prefs():account())+'</div>';
  nav.innerHTML=[['home','devices','设备'],['prefs','tune','串流'],['me','user','我的']].map(([k,i,t])=>'<button data-act="tab:'+k+'" class="'+(k===tab?'sel':'')+'" '+(k===tab?'aria-current="page"':'')+'><span>'+ic(i,23)+'</span>'+t+'</button>').join('');
  page.scrollTop=reset?0:previous;
  if((focus||reset&&searching)&&$('#term'))$('#term').focus({preventScroll:true});
}
function dismiss(){
  sheet.hidden=veil.hidden=true;sheet.innerHTML='';modal='';page.removeAttribute('inert');nav.removeAttribute('inert');
}
function show(key,title,content,closable=true){
  modal=key;
  sheet.innerHTML='<div class="handle"></div><div class="between shead"><h2 class="cut">'+esc(title)+'</h2>'+(closable?btn('dismiss','close','关闭','icon',18):'')+'</div>'+content;
  sheet.setAttribute('aria-label',title);sheet.hidden=veil.hidden=false;sheet.scrollTop=0;
  page.setAttribute('inert','');nav.setAttribute('inert','');
}
function detail(d){
  if(!d){dismiss();return}
  selected=d.id;
  show('detail',label(d),'<div class="row" style="margin:19px 0 15px">'+monitor(d)+'<div class="flex"><div class="cut">'+esc(d.name)+'</div><div class="stat">'+dot(online(d),d.online)+deviceState(d)+' · '+esc(keyShort(d.id))+'</div></div></div>'+
   row('star:'+d.id,'star',favorite(d)?'取消收藏':'收藏电脑')+row('alias','edit','设置备注',esc(pref.aliases[d.id]||'未设置'))+
   row('quality','tune','串流画质',pref.resolution+'p · '+pref.fps+' 帧')+
   (online(d)?action('connect:'+d.id,'进入桌面'):'<p style="margin-top:14px">'+(d.online?'请确认目标是 Windows 电脑并且串流主机服务已启动。手机只作为控制端。':'这台设备目前不在线，请确认电脑已开机并连接月桥网络。')+'</p>'+action('retry','重新检查','mutebtn full')));
}
function showQuality(){
  show('quality','串流画质','<div class="quality">'+quality()+'</div>'+action('dismiss','完成'));
}
function explain(k){
 switch(k){
 case 'add':
 case 'how':
  show(k,k==='add'?'添加设备':'加入你的月桥网络',
    step(1,'打开电脑上的月桥远程','安装与你的手机配套的月桥 Windows 版，建议使用 0.6.0 或更高版本。')+
    step(2,'新设备首次加入','在新设备上点「申请加入」，在管理电脑的「全部设备」里核对设备标识，点「添加为我的设备」。')+
    step(3,'点一次进入桌面','同一网络中的设备会自动出现。电脑显示「可连接」后，手机可直接进入桌面，不需要输入配对码。')+
    action('dismiss','知道了'));break;
 case 'guide':
  show(k,'触控操作指南',
   step(1,'移动和点击','触控板模式下，单指滑动移动鼠标，轻点左键。直接触摸模式下，轻点屏幕上对应的位置。')+
   step(2,'右键与滚动','触控板模式下，双指轻点为右键，双指上下滑动滚动页面。')+
   step(3,'文字输入','轻点顶部「键盘」打开手机输入法。再点一次可收起。')+
   step(4,'随时退出','顶部工具条可切换鼠标模式、查看性能或断开连接。收起后点顶端的小横条重新展开。')+action('dismiss','知道了'));break;
 case 'network':
  show(k,'月桥网络','<div class="item"><span>本机</span><span class="value cut">'+esc(name||os)+'</span></div><div class="item"><span>网络状态</span>'+network()+'</div><div class="item"><span>连接策略</span><span class="value">'+(pref.path==='https'?'加密中转':'直连优先，失败转中转')+'</span></div><p style="margin-top:16px">只有已加入个人网络的设备才能发起连接。移除设备后，该设备将不能继续访问。</p>'+action('retry','刷新网络','mutebtn full'));break;
 case 'about':
  show(k,'关于月桥','<div class="center"><div class="mark">'+logo()+'</div><h3>月桥远程 '+esc(version)+'</h3><p>'+esc(os)+' · 个人网络版</p></div><p>使用 MoonLink、Moonlight、moonlight-common-c、Pion ICE 与 quic-go。串流组件遵循 GNU GPL v3，源码和第三方声明随发行版提供。</p>'+action('dismiss','完成','mutebtn full'));break;
 case 'id':
  show(k,'设备标识','<p>核对这里的前 12 位，确认管理电脑添加的是这台手机。</p><div class="identity"><b>'+esc(id||'正在获取')+'</b></div>'+action('dismiss','完成'));break;
 case 'rename':
 case 'alias':{
  const alias=k==='alias',d=getDevice(selected);
  show(k,alias?'给电脑设置备注':'修改手机名称','<input maxlength="32" id="edit" type="text" aria-label="设备名称" autocorrect="off" value="'+esc(alias?pref.aliases[selected]||'':name)+'" placeholder="'+esc(alias&&d?d.name:os)+'"><p style="margin:9px 0 3px">'+(alias?'备注仅在这台手机上显示。清空后恢复电脑名。':'其他设备会看到这个名称，保存后将重新联网。')+'</p>'+action('commit','保存'));
  $('#edit').focus();break;}
 case 'reset':
 case 'clear':
  show(k,k==='clear'?'清空最近连接？':'恢复默认串流设置？','<p>'+(k==='clear'?'只删除本机最近连接记录，保留收藏和设备身份。':'画质、声音、网络和操作方式将恢复默认。')+'</p>'+action('confirm','确认'));break;
 }
}

function progress(title,text){
  if(!attempt)return;
  if(modal==='wait'){
    $('#stage').textContent=title;$('#stageNote').textContent=text;return;
  }
  show('wait',attempt.name,'<div class="center"><div class="pulse"></div><h3 id="stage">'+esc(title)+'</h3><p id="stageNote">'+esc(text)+'</p></div>'+action('cancel','取消连接','mutebtn full'),false);
}
function connect(k){
  if(attempt)return;
  const d=getDevice(k);
  if(!online(d)){detail(d);return}
  selected=k;
  attempt={peer:k,name:label(d),timer:setTimeout(()=>fail('timeout'),95000)};
  progress('正在连接电脑','正在确认电脑的在线状态');
  send({kind:'connect',peer:k,settings:settings()});
}
function finish(){
 if(!attempt)return;
 clearTimeout(attempt.timer);attempt=null;
 if(modal==='wait')dismiss();
 if(SAMPLE)endPreview();
}
function cancel(){
 if(attempt){finish();send({kind:'stop'});render()}
 else dismiss();
}
function fail(reason){
  const wasPlaying=attempt&&attempt.playing;
  const was=attempt&&attempt.peer;
  finish();
  if(was){selected=was;send({kind:'stop'})}
  show('error',wasPlaying?'连接已断开':'未能连接','<p>'+esc(errors[reason]||errors.failed)+'</p><div class="between bottom">'+action('dismiss','关闭','mutebtn full')+(was?action(reason==='changed'?'renew':'reconnect',reason==='changed'?'重新验证':'重新连接'):'')+'</div>');
}
function hydrate(p){
 if(!p||typeof p!=='object')return;
 for(const k of Object.keys(opts))if(opts[k].some(v=>v[0]===p[k]))pref[k]=p[k];
 for(const k of ['stats','hostSound'])if(typeof p[k]==='boolean')pref[k]=p[k];
 for(const k of ['stars','recent'])if(Array.isArray(p[k]))pref[k]=p[k].filter(k=>deviceID.test(k)).slice(0,64);
 if(p.aliases&&typeof p.aliases==='object'){
  for(const k of Object.keys(p.aliases))if(deviceID.test(k)&&typeof p.aliases[k]==='string')pref.aliases[k]=p.aliases[k].slice(0,32);
 }
 if(typeof p.bitrate==='number'&&p.bitrate>=.5&&p.bitrate<=500)pref.bitrate=Math.round(p.bitrate*2)/2;
}
window.mobileReceive=function(e){
 if(!e||typeof e.kind!=='string')return;
 if(e.kind==='init'){
  os=e.os||os;version=e.version||version;name=e.name||name;hydrate(e.prefs);theme();render();return;
 }
 if(e.kind==='identity'){
  id=e.id;name=e.name||name;render();return;
 }
 if(e.kind==='roster'){
  const before=status;status='roster';id=e.id||id;
  const next=(e.peers||[]).filter(d=>deviceID.test(d.id));
  if(before===status&&JSON.stringify(next)===JSON.stringify(peers))return;
  peers=next;render();
  if(modal==='detail')detail(getDevice(selected));
  if(before==='pending'){dismiss();toast('手机已加入月桥网络')}
  return;
 }
 if(['unregistered','pending','offline','starting','rejected','duplicate','device','config'].includes(e.kind)){
  if(attempt)fail(e.kind==='offline'?'offline':'closed');
  if(status===e.kind)return;
  status=e.kind;id=e.id||id;peers=[];if(modal==='detail')dismiss();render();return;
 }
 if(e.kind==='saveFailed'||e.kind==='memberLimit'){toast(errors[e.kind]);return}
 if(e.kind==='info'){toast(e.message||'已更新');return}
 if(!attempt||e.peer&&e.peer!==attempt.peer||e.sid&&attempt.sid&&attempt.sid!==e.sid)return;
 if(e.sid)attempt.sid=e.sid;
 switch(e.kind){
 case 'asking':progress('正在连接电脑','确认设备身份');break;
 case 'checking':progress('正在建立加密通道',pref.path==='https'?'正在连接你的中转服务器':'优先尝试 P2P 直连');break;
 case 'up':attempt.route=e.route;progress('通道已建立',paths[e.route]||'正在连接串流服务');break;
 case 'pairing':progress('正在验证设备','已通过月桥网络认证，自动完成首次配对');break;
 case 'launching':progress('正在打开桌面',(paths[attempt.route]||'已连接')+(attempt.route==='https'?' · 已调整为低带宽画质':''));break;
 case 'playing':
  clearTimeout(attempt.timer);attempt.playing=true;dismiss();
  pref.recent=[attempt.peer,...pref.recent.filter(k=>k!==attempt.peer)].slice(0,12);save();render();break;
 case 'finished':finish();render();toast('已断开，电脑继续运行');break;
 case 'error':fail(e.code);break;
 case 'path':attempt.route=e.route;break;
 default:if(errors[e.kind])fail(e.kind);
 }
};
function setRate(v,changing=false){
  if(!Number.isFinite(v))v=pref.bitrate;
  pref.bitrate=Math.min(500,Math.max(.5,Math.round(v*2)/2));
  if($('#range')){
    if(!changing)$('#range').value=pref.bitrate;
    $('#range').style.setProperty('--amount',pct());$('#rate').value=pref.bitrate;
  }
  if(!changing)save();
}
function back(){
 if(SAMPLE&&!$('#preview').hidden)return previewBack();
 if(modal){cancel();return true}
 if(searching){searching=false;term='';render(true);return true}
 if(tab!=='home'||filter!=='all'){tab='home';filter='all';render(true);return true}
 return false;
}
window.mobileBack=back;
document.addEventListener('input',e=>{
 const t=e.target;
 if(t.id==='range')setRate(Number(t.value),true);
 if(t.id==='term'){term=t.value;$('#list').innerHTML=deviceList()}
});
document.addEventListener('change',e=>{
 if(e.target.id==='rate'||e.target.id==='range')setRate(e.target.valueAsNumber);
});
document.addEventListener('keydown',e=>{
 if(e.key==='Escape')back();
 if(e.key==='Enter'&&e.target.id==='edit'&&!e.isComposing)handle('commit');
 if(e.key==='Enter'&&e.target.id==='rate')e.target.blur();
});
document.addEventListener('click',e=>{
 if(e.target===veil){if(modal!=='wait')dismiss();return}
 const t=e.target.closest('[data-act]');if(t&&!t.disabled)handle(t.dataset.act,t);
});
function handle(key,target){
 const [a,v,n]=key.split(':');
 switch(a){
 case 'tab':tab=v;searching=false;term='';render(true);break;
 case 'filter':filter=v;render();break;
 case 'search':searching=!searching;term='';render(true);break;
 case 'join':send({kind:'requestJoin'});if(target)target.disabled=true;setTimeout(()=>{if(target)target.disabled=false},2800);break;
 case 'retry':dismiss();if(attempt)return;send({kind:'retry'});toast('正在刷新');break;
 case 'dismiss':dismiss();render();break;
 case 'detail':detail(getDevice(v));break;
 case 'connect':connect(v);break;
 case 'cancel':cancel();break;
 case 'reconnect':dismiss();connect(selected);break;
 case 'renew':show('renew','重新验证这台电脑？','<p>仅在确认你重新安装了电脑端服务后继续。将清除本机保存的这台电脑的串流证书，并在下一次连接时重新配对。</p>'+action('forget','确认重新验证'));break;
 case 'forget':dismiss();send({kind:'forget',peer:selected});connect(selected);break;
 case 'commit':{
  const text=$('#edit').value.trim();
  if(modal==='alias'){
   if(text)pref.aliases[selected]=text;else delete pref.aliases[selected];
   save();dismiss();render();break;
  }
  if(!text)return toast('请输入手机名称');
  name=text;dismiss();send({kind:'rename',name:text});render();break;
 }
 case 'star':{
  if(!getDevice(v))return;
  if(pref.stars.includes(v)){pref.stars=pref.stars.filter(k=>k!==v);toast('已取消收藏')}
  else{pref.stars=[v,...pref.stars].slice(0,64);toast('已收藏')}
  save();render();if(modal==='detail')dismiss();break;
 }
 case 'quality':showQuality();break;
 case 'opt':{
  pref[v]=opts[v][Number(n)][0];save();if(v==='theme')theme();
  const group=target.parentElement;
  Array.from(group.children).forEach((el,i)=>{el.classList.toggle('sel',i===Number(n));el.setAttribute('aria-pressed',String(i===Number(n)))});
  break;
 }
 case 'suggest':setRate(Math.ceil(({720:5,1080:15,1440:26,2160:55})[pref.resolution]*pref.fps/60));break;
 case 'toggle':pref[v]=!pref[v];target.setAttribute('aria-checked',String(pref[v]));save();break;
 case 'confirm':if(modal==='clear')pref.recent=[];else pref={...pref,...defaults,stars:pref.stars,recent:pref.recent,aliases:pref.aliases,theme:pref.theme};save();dismiss();render();toast('已完成');break;
 default:if(SAMPLE&&a.startsWith('demo'))previewAction(a);else explain(a);
 }
}
theme();render();send({kind:'ready'});
