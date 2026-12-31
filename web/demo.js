'use strict';
const $ = selector => document.querySelector(selector);
const root = document.documentElement;
const defaultMode = matchMedia('(max-width: 760px), (pointer: coarse) and (max-height: 540px)').matches ? 'mobile' : 'desktop';
const hosted = location.protocol === 'https:';
const publicURL = 'https://xiaozhou156.github.io/MoonLink-Public/';
let mode, current, streaming = false, wide = false, noteTimer, loadTimer, ready = false;

function toast(text) {
  clearTimeout(noteTimer);
  $('#toast').textContent = text;
  $('#toast').classList.add('visible');
  noteTimer = setTimeout(() => $('#toast').classList.remove('visible'), 2400);
}

function layout() {
  const mobile = mode === 'mobile';
  root.classList.toggle('wide', mobile && wide);
  root.classList.toggle('streaming', streaming);
  $('#rotate span').textContent = wide ? '竖屏' : '横屏';
  $('#tip').textContent = streaming ?
    (mobile ? '试试触控板、键盘和性能统计' : '在顶部查看性能统计或断开连接') :
    (mobile ? '点「进入桌面」试试触控操作' : '点「进入桌面」体验串流工具栏');
}

function load(modeName) {
  mode = modeName;
  streaming = wide = ready = false;
  root.dataset.mode = mode;
  document.title = (mode === 'mobile' ? '手机端' : '电脑端') + '在线演示 · 月桥远程 MoonLink';
  document.querySelectorAll('nav button').forEach(button =>
    button.setAttribute('aria-pressed', String(button.dataset.mode === mode)));
  layout();
  if (current) current.remove();
  clearTimeout(loadTimer);
  $('#loader').hidden = false;
  $('#loader').textContent = '正在载入演示…';
  current = document.createElement('iframe');
  current.title = mode === 'mobile' ? '月桥手机端模拟设备' : '月桥电脑端模拟设备';
  current.setAttribute('sandbox', 'allow-scripts');
  current.setAttribute('referrerpolicy', 'no-referrer');
  current.src = mode === 'mobile' ? 'mobile.html' : 'desktop.html';
  $('#screen').append(current);
  loadTimer = setTimeout(() => {
    if (!ready) $('#loader').textContent = '暂时未能加载，请点「重置」重试';
  }, 18000);
}

window.addEventListener('message', event => {
  if (!current || event.source !== current.contentWindow || event.data?.app !== 'moonlink-sample') return;
  if (event.data.state === 'ready') {
    ready = true;
    clearTimeout(loadTimer);
    $('#loader').hidden = true;
    current.classList.add('ready');
  } else if (event.data.state === 'play' || event.data.state === 'stop') {
    streaming = event.data.state === 'play';
    if (mode === 'mobile') wide = streaming;
    layout();
  } else if (event.data.state === 'esc' && root.classList.contains('focus')) {
    leaveFocus();
  }
});

function route() {
  const next = ['#desktop','#mobile'].includes(location.hash) ? location.hash.slice(1) : defaultMode;
  if (mode !== next) load(next);
}
window.addEventListener('hashchange', route);
document.querySelectorAll('nav button').forEach(button => button.onclick = () => {
  location.hash = button.dataset.mode;
  route();
});
$('#reset').onclick = () => { load(mode); toast('已恢复演示初始状态'); };
$('#rotate').onclick = () => { wide = !wide; layout(); };
document.querySelectorAll('[data-scene]').forEach(button => button.onclick = () => {
  if (!ready) return toast('演示载入后即可操作');
  current.contentWindow.postMessage({scene:button.dataset.scene}, '*');
});

const steps = {
  desktop:[
    '选「书房游戏主机」的「进入桌面」，或从「游戏与应用」选择要打开的程序。',
    '用画面顶部的操作栏查看性能统计。点「断开」并确认，回到设备页。',
    '在左侧「串流设置」调整分辨率、帧率和码率，再试一次连接。'
  ],
  mobile:[
    '点「书房工作站」的「进入桌面」。在手机上可以把屏幕转成横向。',
    '在画面上滑动来移动指针。用顶部工具栏切换触控方式，打开键盘或查看性能。',
    '点「断开」回到设备页。底部的「串流」可以调画质，「我的」可以换主题。'
  ]
};
$('#help').onclick = () => {
  $('#help-title').textContent = (mode === 'mobile' ? '手机端' : '电脑端') + '体验指南';
  $('#steps').replaceChildren(...steps[mode].map((copy, i) => {
    const line = document.createElement('div');
    const number = document.createElement('b'), description = document.createElement('p');
    number.textContent = i+1;
    description.textContent = copy;
    line.append(number,description);
    return line;
  }));
  $('#how').showModal();
};
document.querySelectorAll('[data-close]').forEach(button => button.onclick = () => button.closest('dialog').close());
document.querySelectorAll('dialog').forEach(dialog => dialog.addEventListener('click',e => {
  if (e.target !== dialog) return;
  const rect = dialog.getBoundingClientRect();
  if (e.clientX < rect.left || e.clientX > rect.right || e.clientY < rect.top || e.clientY > rect.bottom) dialog.close();
}));
$('#copy').onclick = async () => {
  const url = (hosted ? location.href.split('#')[0].split('?')[0] : publicURL) + '#' + mode;
  try {
    await navigator.clipboard.writeText(url);
    toast('已复制当前演示链接');
  } catch {
    const field = $('#link input');
    field.value = url;
    $('#link').showModal();
    field.focus(); field.select();
  }
};
function focusStyle(on) {
  root.classList.toggle('focus',on);
  $('#zoom use').setAttribute('href', on ? '#shrink' : '#expand');
  $('#zoom').title = on ? '退出全屏' : '全屏体验';
  $('#zoom').setAttribute('aria-label',$('#zoom').title);
}
function leaveFocus() {
  focusStyle(false);
  if (document.fullscreenElement) document.exitFullscreen().catch(()=>{});
}
$('#zoom').onclick = async () => {
  if (root.classList.contains('focus')) return leaveFocus();
  focusStyle(true);
  // Browsers without the Fullscreen API still get an edge-to-edge view.
  if (document.fullscreenEnabled) {
    try { await root.requestFullscreen(); } catch {}
  }
};
document.addEventListener('fullscreenchange',()=>{ if (!document.fullscreenElement) focusStyle(false); });
document.addEventListener('keydown',e=>{ if(e.key === 'Escape' && root.classList.contains('focus')) leaveFocus(); });
route();
