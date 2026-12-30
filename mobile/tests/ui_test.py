#!/usr/bin/env python3
"""Offline first-run, safety and player navigation checks. No phone or server needed."""
from pathlib import Path
import argparse, sys, tempfile
from playwright.sync_api import sync_playwright
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from bundle import bundle

def test(browser,root,engine):
    page=browser.new_page(viewport={'width':390,'height':844},is_mobile=True,has_touch=True,
                          color_scheme='light',reduced_motion='reduce')
    page.set_default_timeout(4500)
    failures=[]
    page.on('pageerror',lambda err:failures.append(str(err)))
    page.on('request',lambda req:failures.append('external URL') if req.url.startswith(('http:','https:')) else None)
    wrapper="window.sent=[];const port={postMessage:v=>window.sent.push(JSON.parse(v))};"
    if engine=='webkit':
        wrapper+="window.webkit={messageHandlers:{MoonLink:port}}"
    else:
        wrapper+="window.MoonLink=port"
    page.add_init_script(wrapper)
    prod=(root/'phone.html').as_uri()
    page.goto(prod)
    def event(kind,**kwargs):page.evaluate('(e)=>window.mobileReceive(e)',dict(kind=kind,**kwargs))
    def cmd(kind):return page.evaluate('(k)=>sent.filter(e=>e.kind===k).pop()',kind)
    def tap(name):page.locator('[data-act="'+name+'"]:visible').first.tap()
    def fits():
        assert page.evaluate("""()=>['#phone','#page','#nav','#sheet'].every(q=>{
          const e=document.querySelector(q);return !e||e.hidden||e.scrollWidth<=e.clientWidth+1;
        })"""),(engine,page.viewport_size)
    assert cmd('ready')
    assert page.evaluate('typeof simulate')=='undefined'
    event('init',os='iPhone' if engine=='webkit' else 'Android',name='Test <phone>',prefs={'bitrate':9999})
    event('identity',id='abcdef012345'+'a'*52)
    event('unregistered')
    assert page.get_by_text('ABCD-EF01-2345').is_visible()
    tap('join');assert cmd('requestJoin')=={'kind':'requestJoin'}
    event('pending');assert page.get_by_text('等待添加手机').is_visible()
    peer='b'*64
    roster=[dict(id=peer,online=True,ready=True,name='My <em>PC</em>'),
            dict(id='c'*64,online=False,ready=False,name='副机'),
            dict(id='bad-id',online=True,ready=True,name='bad')]
    event('roster',peers=roster)
    assert page.locator('.hero h2').inner_text()=='My <em>PC</em>' and not page.locator('em').count()
    assert page.locator('.device').count()==1
    for w,h in [(320,568),(360,740),(390,844),(844,390),(768,1024)]:
        page.set_viewport_size(dict(width=w,height=h));fits()
        tap('tab:prefs');fits();tap('tab:me');fits();tap('tab:home')
    page.set_viewport_size(dict(width=390,height=844))
    tap('star:'+peer);tap('filter:star')
    assert page.locator('.device').count()==1 and not page.locator('.hero').count()
    tap('filter:all');tap('search');page.locator('#term').fill('副机')
    assert page.locator('.device').count()==1 and not page.locator('.cardbtn').count()
    tap('search');tap('tab:prefs')
    assert page.locator('#rate').input_value()=='15'
    for given,expected in [('0','0.5'),('17.4','17.5'),('501','500')]:
        page.locator('#rate').fill(given)
        page.locator('#rate').dispatch_event('change')
        assert page.locator('#rate').input_value()==expected
    tap('opt:path:1');tap('toggle:stats');tap('opt:trackpad:1')
    assert cmd('save')['prefs']['trackpad']==False
    tap('tab:me');tap('opt:theme:2')
    assert page.locator('html').get_attribute('data-theme')=='dark'
    tap('tab:home');tap('connect:'+peer)
    req=cmd('connect')
    assert req['peer']==peer and req['settings']['bitrate']==500 and req['settings']['path']=='https'
    tap('cancel');assert cmd('stop')
    event('playing',peer=peer)
    assert not page.locator('#sheet').is_visible()
    tap('connect:'+peer);event('asking',peer=peer,sid='a'*32)
    event('error',peer=peer,sid='b'*32,code='changed')
    assert page.locator('#stage').is_visible()
    event('error',peer=peer,sid='a'*32,code='changed')
    assert page.locator('[data-act="renew"]').is_visible() and not cmd('forget')
    tap('dismiss');tap('connect:'+peer)
    event('playing',peer=peer);event('finished',peer=peer)
    assert cmd('save')['prefs']['recent'][0]==peer
    event('offline');assert not page.locator('.hero').count()
    page.goto((root/'preview.html').as_uri())
    page.locator('.hero .primary').tap()
    page.wait_for_selector('#preview:visible')
    page.set_viewport_size(dict(width=760,height=360))
    for item in ['Hide','Show','Touch','Stats','Keys']:tap('demo'+item)
    def check_stats(compact):
        perf=page.locator('#perf')
        bounds=perf.bounding_box()
        strip=page.locator('#strip').bounding_box()
        assert bounds and strip and bounds['y']>=strip['y']+strip['height'],(engine,bounds,strip)
        assert bounds['x']>=0 and bounds['x']+bounds['width']<=page.viewport_size['width']
        assert '18 ms' in perf.inner_text() and 'FPS' in perf.inner_text()
        if compact:
            keys=page.locator('#keys').bounding_box()
            assert keys and bounds['height']<=34 and bounds['y']+bounds['height']+4<=keys['y'],(engine,bounds,keys)
        else:
            assert bounds['height']>=60 and '丢帧' in perf.inner_text()
    for w,h in [(760,360),(568,205),(390,844),(844,390)]:
        page.set_viewport_size(dict(width=w,height=h))
        check_stats(True)
    tap('demoStats');assert not page.locator('#perf').is_visible()
    tap('demoStats');check_stats(True)
    tap('demoHide');check_stats(True)
    tap('demoShow');tap('demoKeys');check_stats(False)
    tap('demoKeys');page.evaluate('previewBack()');check_stats(False)
    tap('demoQuit')
    assert not page.locator('#preview').is_visible()
    assert not failures,failures
    print(engine,'OK | membership, 5 viewports, safe names, settings, session lifecycle, preview HUD and keyboard')
    page.close()

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--chromium',help='Optional path to local Chromium or Edge')
    args=parser.parse_args()
    with tempfile.TemporaryDirectory() as d, sync_playwright() as p:
        root=Path(d)
        (root/'phone.html').write_bytes(bundle())
        (root/'preview.html').write_bytes(bundle(True))
        for engine in ('chromium','webkit'):
            opts={'executable_path':args.chromium} if engine=='chromium' and args.chromium else {}
            browser=getattr(p,engine).launch(**opts)
            try:test(browser,root,engine)
            finally:browser.close()
if __name__=='__main__':main()
