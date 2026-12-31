"""Run with Playwright against a generated folder, locally or on GitHub Pages."""
import argparse
from pathlib import Path
from playwright.sync_api import sync_playwright

def check(browser, base):
    errors = []
    def open_page(width, height, touch=False, hashpart=''):
        p = browser.new_page(viewport=dict(width=width,height=height),is_mobile=touch,has_touch=touch,
            offline=base.startswith('file:') and browser.browser_type.name=='chromium',reduced_motion='reduce')
        p.on('pageerror', lambda ex: errors.append(str(ex)))
        p.on('console',lambda msg:errors.append(msg.text[:135]) if msg.type=='error' else None)
        def request(r):
            path = r.url
            if (not path.startswith((base,'data:','about:')) or r.method != 'GET'):
                errors.append('Unexpected request: '+path[:110])
        p.on('request',request)
        p.set_default_timeout(9200)
        p.goto(base+('index.html' if base.startswith('file:') else '')+hashpart,wait_until='domcontentloaded',timeout=35000)
        p.wait_for_selector('iframe.ready',timeout=20000)
        return p
    p=open_page(1366,820)
    f=p.frame_locator('iframe')
    def cmd(name):return f.locator('[data-act="'+name+'"]:visible').first
    assert p.locator('html').get_attribute('data-mode')=='desktop'
    p.wait_for_load_state('load')
    f.locator('.hero [data-cmd="quick"]').click()
    f.locator('[data-cmd="dAction"][data-id="2"]').click()
    assert f.locator('.hudStats').is_visible()
    f.locator('[data-cmd=demoEnd]').click()
    p.locator('#help').click()
    assert p.locator('#how').is_visible()
    p.locator('#how .primary').click()
    p.locator('nav [data-mode=mobile]').click()
    p.wait_for_selector('iframe.ready')
    f.locator('.hero .primary').wait_for()
    p.locator('[data-scene=quality]').click()
    f.locator('#rate').wait_for()
    p.locator('[data-scene=guide]').click()
    f.locator('#sheet').wait_for()
    p.locator('[data-scene=stream]').click()
    p.wait_for_selector('html.wide.streaming')
    cmd('demoStats').click()
    cmd('demoKeys').click()
    assert f.locator('#perf').is_visible() and f.locator('#keys').is_visible()
    p.locator('#rotate').click()
    assert p.locator('iframe').bounding_box()['width']<=420
    cmd('demoQuit').click()
    p.wait_for_selector('html:not(.streaming)')
    p.locator('#reset').click()
    f.locator('.hero .primary').wait_for()
    assert p.locator('html').get_attribute('data-mode')=='mobile'
    p.locator('#zoom').click()
    p.wait_for_selector('html.focus',state='attached')
    p.locator('#zoom').click()
    p.wait_for_selector('html:not(.focus)',state='attached')
    p.close()
    print('Desktop and mobile scenes, settings, stream, controls, help, reset and fullscreen passed.',flush=True)

    p=open_page(390,844,True)
    f=p.frame_locator('iframe')
    assert p.locator('html').get_attribute('data-mode')=='mobile'
    f.locator('.hero .primary').tap()
    p.wait_for_selector('html.streaming')
    for w,h in [(390,844),(844,390),(568,320)]:
        p.set_viewport_size(dict(width=w,height=h))
        for action in ['demoTouch','demoKeys','demoStats']:
            cmd(action).tap()
        for node in ['#strip','#keys','#perf']:
            area = f.locator(node).bounding_box()
            if area:
                assert area['x']>=-1 and area['x']+area['width']<=w+1, (node,w,h,area)
        if w==844:assert not p.locator('header').is_visible()
    cmd('demoQuit').tap()
    p.wait_for_selector('html:not(.streaming)')
    p.set_viewport_size(dict(width=360,height=780))
    p.locator('nav [data-mode=desktop]').tap()
    f.locator('.hero [data-cmd="quick"]').wait_for()
    assert p.evaluate('document.documentElement.scrollWidth <= innerWidth')
    p.close()
    print('Touch, simulated rotation, disconnect, and desktop mode on a phone passed.',flush=True)
    for w,h,mode in [(1440,900,'mobile'),(320,640,'desktop')]:
        p=open_page(w,h,w<540,'#'+mode)
        assert p.locator('html').get_attribute('data-mode')==mode
        assert p.evaluate('document.documentElement.scrollWidth <= innerWidth')
        p.close()
    assert not errors,errors
    print('Deep links and request checks passed.',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('site',help='Directory containing index.html or a URL ending in /')
    ap.add_argument('--engine',choices=['chromium','webkit'],default='chromium')
    ap.add_argument('--browser',help='Optional path to a browser executable')
    args=ap.parse_args()
    base=args.site if args.site.startswith(('https://','http://')) else Path(args.site).resolve().as_uri()+'/'
    if not base.endswith('/'):ap.error('site URL must end with /')
    with sync_playwright() as pw:
        browser=getattr(pw,args.engine).launch(executable_path=args.browser,headless=True)
        check(browser,base)
        browser.close()
