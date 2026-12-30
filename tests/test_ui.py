import sys, os
from pathlib import Path
base=Path.cwd()

from playwright.sync_api import sync_playwright
errors=[]
with sync_playwright() as p:
 b=p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True)
 q=b.new_page(viewport={'width':1250,'height':820})
 q.on("pageerror",lambda x:errors.append(str(x)))
 q.on("console",lambda x:errors.append(x.text[:150]) if x.type=='error' else None)
 q.set_default_timeout(4200)
 q.goto((base/'MoonLink-preview.html').as_uri())
 F=q.locator
 E=q.evaluate
 def cmd(k,i=None,scope=""):
  x=scope+' [data-cmd="'+k+'"]'+('' if i==None else '[data-id="'+i+'"]')
  F(x).first.click()
 def close():cmd('close',scope='dialog')
 def go(i):cmd('go',i,'nav')
 def shot(name):
  q.wait_for_timeout(230)
  q.screenshot(path=str(base/(name+'.png')))
 try:
  assert F('article.card').count()==3
  assert E('getComputedStyle(document.querySelector(\x22.hero\x22),\x22::after\x22).backgroundImage.length>1000000')
  cmd('apps','home');assert F('.appTile').count()==4
  shot('apps')
  cmd('appMenu','1');cmd('direct','1');close()
  assert F('.hero .primary').inner_text()=='直接启动'
  cmd('quick','home');assert 'Steam Big Picture' in F('dialog').inner_text();shot("connecting");q.wait_for_selector('.hudBar');cmd('dAction','2');shot('session');assert F(".hudStats").is_visible()
  cmd('dAction','1');cmd('dAction','0');cmd('dAction','3');cmd('demoRestore');cmd('dAction','4');cmd('dAction','5');cmd('dAction','5');cmd('demoBar')
  q.keyboard.press('Control+Alt+Shift+s');assert not F('.hudStats').count()
  cmd("dAction","4");cmd("dAction","4");assert not F('#demoView').count()
  cmd('apps','home');cmd('appMenu','1');cmd('hidden','1')
  assert F('.appTile').count()==3
  cmd('hiddenApps');assert F('.appTile').count()==4
  cmd('appMenu','1');cmd('hidden','1');cmd('launch','0');cmd('stopFlow')
  cmd('detail','office');cmd('pair','office','dialog');cmd('doPair');q.wait_for_selector('.pinCode');shot('PIN');cmd('acceptDemoPair');close()
  cmd('detail','home');cmd('quit','home','dialog');cmd('doQuit');q.wait_for_selector('dialog[open]',state='detached')
  cmd('detail','laptop');cmd('wake');F('#mac').fill('00:11:22:33:44:55');cmd('doWake')
  cmd('ping','home');q.wait_for_timeout(700);assert '服务可达' in F('dialog').inner_text();close()
  cmd('view','list');assert F('article.card').count()==4
  cmd('view','grid');cmd('star','lab');go('favorite');assert F('article.card').count()==3
  go('devices');F('#search').fill('Linux');assert F('article.card').count()==1
  F('#search').fill('nothing');cmd('clearquery')
  cmd('add');cmd('manual');F('#ip').fill('bad address');cmd('savehost');assert F('#err').inner_text()
  F('#ip').fill('test.local');F('#label').fill('示例设备');cmd('savehost');cmd('rename');F('#alias').fill('小猫与笔记本');cmd('doRename');assert '小猫与笔记本' in F('dialog').inner_text()
  cmd('hide');cmd('doHide');assert F('article.card').count()==3
  cmd('detail','lab');cmd('hide');cmd('doHide');cmd('add');cmd('pick');cmd('restore','lab');close()
  go('network');go('recent');cmd('again','0');cmd('stopFlow')
  go('settings');cmd('customVideo');F('#cw').fill("3840");F('#ch').fill('2160');F('#cf').fill('120');cmd('saveVideo')
  F('#rateVal').fill('500');F('#rateVal').press('Enter')
  assert E('store.settings.rate===500 && !store.settings.autoRate')
  assert F('#rate').input_value()=='500'
  shot('settings500')
  F('#rateVal').fill('0.5');F('#rateVal').press('Enter');assert F('#rate').input_value()=='0.5'
  F('#rateVal').fill('500');F('#rateVal').press('Enter')
  cmd('toggle','vsync');assert F('[data-id="pacing"]').is_disabled()
  cmd('toggle','vsync');cmd('toggle','pacing');cmd('toggle','yuv')
  F('[data-setting="codec"]').select_option('AV1');F('[data-setting="decoder"]').select_option('hardware')
  cmd('pane','sound');F('[data-setting="sound"]').select_option('7.1-surround');cmd('toggle','audio')
  cmd('pane','keys');cmd('toggle','singlePad');cmd('shortcuts');close()
  cmd('pane','advanced');cmd('prefs');F('[data-pref="language"]').select_option('3');cmd('prefToggle','unlockbitrate');cmd('savePrefs')
  cmd('prefs');assert F('[data-pref="language"]').input_value()=='3';assert F('[data-id="unlockbitrate"]').get_attribute('aria-checked')=='true';close()
  cmd('packet');F('#packet').fill('1200');cmd('savePacket');cmd('toggle','inherit');cmd('pane','video');cmd('useLocal');cmd('pane','advanced')
  cmd('pads',scope='main');cmd('editPad','0');shot('gamepad')
  F('[data-pad="a"]').select_option('b7');cmd('savePad');assert E("store.demoMapping.includes('a:b7')")
  cmd('pads',scope='main');cmd('editPad','0');cmd('resetPad');assert E("store.demoMapping===''")
  cmd('library',scope='main');cmd('discover',scope='dialog');q.wait_for_selector('dialog [data-cmd="discover"]');cmd('detail','home','dialog');cmd('info','home','dialog');shot('hostInfo');close()
  cmd('tryStream',scope='main')
  if not E('rehearsal.abs'):cmd('dAction','1')
  cmd('dAction','5')
  assert F('.hudMini').is_visible()
  before=E('rehearsal.stats')
  cmd('dAction','2');assert E('rehearsal.stats')!=before and F('.hudMini').is_visible()
  q.keyboard.press('Control+Alt+F12');assert F('.hudBar').is_visible()
  q.keyboard.press('Control+Alt+F12');assert F('.hudMini').is_visible()
  cmd('dAction','4');assert E('rehearsal.confirm')
  cmd('demoBar');assert not E('rehearsal.confirm')
  cmd('dAction','4');cmd('dAction','4');assert not F('#demoView').count()
  cmd('hardware',scope='main');assert F('dialog [data-cmd=matchScreen]').count()==1
  shot('hardware');cmd('matchScreen','0',scope='dialog');assert E("store.settings.res==='2560x1440'&&store.settings.fps===120")
  assert E("autoHighRate&&suggest({...store.settings,res:'3840x2160',fps:120,yuv:true})>150")
  assert E("['abc:47989','192.168.1.1','[::1]:50000','::1'].every(validHost)")
  assert E("['!a','1.1.1.256','[::1]:95000','foo:0','a--b.net:xxx'].every(x=>!validHost(x))")
  assert not E("document.querySelector('[data-cmd=original],[data-cmd=stock],[data-cmd=choose]')!==null")
  
  q.reload();go('settings')
  assert E("store.settings.rate===500 && store.settings.packet===1200 && store.settings.audio && store.settings.singlePad && store.settings.codec==='AV1' && !store.settings.inherit")
  cmd('theme');go('devices');shot('dark')
  cmd('theme')
  for w,h in [(2048,1064),(1300,810),(1050,680),(900,600),(810,555),(700,680),(390,820),(320,740)]:
   q.set_viewport_size(dict(width=w,height=h))
   go('devices')
   if w==810:shot('small')
   if w==390:shot('phone')
   def overflow(tab):
    n=E("Math.max(document.body.scrollWidth-innerWidth,$('scroll').scrollWidth-$('scroll').clientWidth,$('rail').scrollHeight-$('rail').clientHeight)")
    if n>2: print('overflow',tab,w,n)
   overflow('devices')
   go('settings')
   for x in ['video','sound','keys','advanced']:
    cmd('pane',x);overflow(x)
   go('network');overflow('network')
  print('Full UI checks complete.',errors)
 except Exception:
  print(errors);shot('error')
  raise
 finally:b.close()
 assert not errors

