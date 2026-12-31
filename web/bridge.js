// Only exchange view state and preset scene names with the surrounding demo.
;(() => {
  if (window.parent === window) return;
  const notify = state => window.parent.postMessage({app:'moonlink-sample',state},'*');
  const phone = document.getElementById('phone');
  let playing = false;
  const observe = () => {
    const screen = document.getElementById(phone ? 'preview' : 'demoView');
    const active = !!screen && !screen.hidden;
    if (active !== playing) {
      playing = active;
      notify(active ? 'play' : 'stop');
    }
  };
  new MutationObserver(observe).observe(document.body, {attributeFilter:['hidden'],subtree:true,childList:true});
  window.addEventListener('keydown',e=>{if(e.key==='Escape' && !playing) notify('esc')});
  if (phone) window.addEventListener('message', e => {
    if (e.source !== window.parent || playing || !SAMPLE) return;
    const name = e.data?.scene;
    if (!['stream','quality','guide'].includes(name)) return;
    if (modal) cancel();
    if (name === 'guide') explain('guide');
    if (name === 'quality') document.querySelector('[data-act="tab:prefs"]').click();
    if (name === 'stream') connect(samplePeers[0].id);
  });
  requestAnimationFrame(() => requestAnimationFrame(() => notify('ready')));
})();
