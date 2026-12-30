from pathlib import Path
import sys
here=Path(__file__).resolve().parent

from playwright.sync_api import sync_playwright
with sync_playwright() as p:
 b=p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True)
 root=here.parent/'src'
 for ratio in [1,1.25,1.5,1.75,2]:
  q=b.new_page(viewport={'width':1280,'height':800},device_scale_factor=ratio)
  q.on('pageerror',lambda e:print('error',e))
  q.set_default_timeout(3000)
  q.add_init_script("""window.receipt=null;window.operations=[];window.chrome.webview={addEventListener:(name,f)=>receipt=f,postMessage:m=>queueMicrotask(()=>{if(m.cmd==='window'){operations.push(m.op);return}receipt({data:{key:m.key,result:m.cmd==='status'?{engine:true,peers:[],ready:true}:{hosts:[],auto:false}}})})};""")
  q.route('https://moonlink.invalid/**',lambda r:r.fulfill(path=str(root/('lake.png' if 'lake.png' in r.request.url else 'index.html'))))
  q.goto('https://moonlink.invalid/')
  q.wait_for_selector('.win .exit')
  for w,h in [(810,555),(1200,765),(1710,960)]:
   q.set_viewport_size({'width':w,'height':h})
   for theme in ['light','dark']:
    q.evaluate("theme=>document.documentElement.dataset.theme=theme",theme)
    checks=q.evaluate("""()=>{const r=document.getElementById('bar').getBoundingClientRect(),c=[...document.querySelectorAll('.win button')];return c.map((e,i)=>{const d=e.getBoundingClientRect();return d.height===r.height&&d.top===r.top&&d.bottom===r.bottom&&(i!==2||Math.abs(innerWidth-d.right)<1)&&[1,14,d.width-1].every(x=>[1,d.height/2,d.height-1].every(y=>document.elementFromPoint(x+d.left,y+d.top).closest('button')===e))})}""")
    assert checks==[True,True,True],(ratio,w,theme,checks)
   q.locator('.win .exit').hover(position={'x':1,'y':2})
   q.wait_for_timeout(140)
   assert q.locator('.win .exit').evaluate("x=>getComputedStyle(x).backgroundColor")=='rgb(196, 43, 28)'
   if ratio==1.25 and w==1200:q.locator('.win').screenshot(path=str(Path.cwd()/'titlebar-focus.png'))
  q.locator('.win .max').click(position={'x':12,'y':2})
  q.evaluate('receipt({data:{maximized:true}})')
  assert q.locator('.win .max .restoreIcon').is_visible()
  assert not q.locator('.win .max .maximizeIcon').is_visible()
  q.locator('.win .exit').click(position={'x':12,'y':49})
  assert q.evaluate("operations.includes('max')&&operations.includes('exit')")
  print('PASS caption and hover',ratio)
  q.close()
 b.close()

