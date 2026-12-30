"""Check the offline host demo, consent actions, and state changes. No real peers."""
from pathlib import Path
from playwright.sync_api import sync_playwright
base=Path.cwd()
errors=[]
with sync_playwright() as playwright:
    browser=playwright.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True)
    q=browser.new_page(viewport={'width':1300,'height':960})
    q.on("pageerror",lambda x:errors.append(str(x)))
    q.on("console",lambda x:errors.append(x.text[:120]) if x.type=='error' else None)
    q.set_default_timeout(3500)
    q.goto((base/'MoonLink-preview.html').as_uri()+'#host')
    q.wait_for_selector('#hostPending .hostClient')
    f=q.locator
    ev=q.evaluate
    def do(cmd,ident='',scope=''):
        f(scope+' [data-cmd="'+cmd+'"]'+('[data-id="'+ident+'"]' if ident else '')).first.click()
    def shot(s):
        q.wait_for_timeout(230)
        q.screenshot(path=str(base/('Host-'+s+'.png')))
    assert ev('demo && sharing.stage==="on" && sharing.requests.length===1')
    assert ev("clientMessage('Pairing request cancelled by operator (Error 400)','pair').includes('拒绝')")
    assert ev("clientMessage('来自电脑的密码不匹配。请再试一次。','pair').includes('PIN')")
    assert ev("clientMessage('Connection timed out','pair').includes('超时')")
    shot('light')
    do('theme')
    shot('dark')
    assert ev("getComputedStyle(document.querySelector('[data-id=hostInput]'),'::after').transform.includes('19, 0')")
    assert ev("$('scroll').scrollHeight<=$('scroll').clientHeight")
    for width,height in [(810,555),(1060,680),(1560,930),(1240,850)]:
        q.set_viewport_size({'width':width,'height':height})
        assert ev('document.body.scrollWidth<=innerWidth && $("scroll").scrollWidth<=$("scroll").clientWidth')
        assert ev('$("rail").scrollHeight<=$("rail").clientHeight+1'),(width,ev('[$("rail").scrollHeight,$("rail").clientHeight]'))
        if width==810:shot('compact')
    do('hostReview')
    shot('pin')
    f('#incomingCode').fill('abc1')
    do('hostAccept')
    assert f('#hostError').inner_text()
    f('#incomingCode').fill('6520')
    do('hostAccept')
    assert '2874' in f('#hostError').inner_text()
    f('#incomingCode').fill('2874')
    f('#incomingName').fill('<test & 安全>')
    ev('setHost({...sharing,active:true},true)')
    assert f('#incomingCode').input_value()=='2874'
    assert not f('#hostClients test').count()
    f('#incomingCode').press('Enter')
    assert not f('dialog').is_visible()
    assert f('#hostClients .hostClient').count()==2
    assert '<test & 安全>' in f('#hostClients').inner_text()
    assert not f('#hostClients test').count()
    assert '正在共享' in f('.hostPill').inner_text()
    shot('active')
    ev('setHost({...sharing,active:false},true)')
    do('hostDisable')
    assert '已暂停' in f('#hostClients').inner_text()
    do('hostEnable')
    assert '已暂停' not in f('#hostClients').inner_text()
    do('hostRemove')
    do('hostConfirmRemove')
    assert f('#hostClients .hostClient').count()==1
    do('hostSimulate')
    do('hostReject',scope='dialog')
    assert not f('#hostPending .hostClient').count()
    do('hostSwitch','allowHost')
    assert ev('sharing.stage==="off"')
    do('hostSwitch','hostInput')
    do('hostSwitch','hostSound')
    assert ev('!hostPrefs().input && !hostPrefs().sound')
    do('hostSwitch','allowHost')
    assert ev('sharing.stage==="on"&&!sharing.input&&!sharing.sound')
    assert f('[data-id=hostInput]').is_disabled()
    do('hostSwitch','allowHost')
    ev('net.ready=false;render()')
    do('hostSwitch','allowHost')
    assert f('#mt').inner_text()=='连接 Tailscale'
    do('close',scope='dialog')
    do('go','devices','nav')
    assert f('article').count()==3
    assert not errors,errors
    print('PASS host UI, widths, pending requests, options, view-only mode, approval and revocation')
    browser.close()
