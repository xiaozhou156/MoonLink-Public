import sys
from pathlib import Path
base=Path.cwd()

from playwright.sync_api import sync_playwright
with sync_playwright() as p:
 b=p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True)
 page=b.new_page(viewport=dict(width=2048,height=1060))
 page.on('pageerror',lambda e:print('ERROR',e))
 page.goto((base/'MoonLink-preview.html').as_uri())
 page.locator('nav [data-id="settings"]').click()
 page.evaluate("document.querySelector('#scroll').scrollTop=240")
 page.wait_for_timeout(400)
 print(page.evaluate("""async()=>{
 let sw=document.querySelector('.switch[data-id="hdr"]'),scroll=document.querySelector('#scroll'),y=scroll.scrollTop,track=document.querySelector('#rate'),samples=[],initial=sw.ariaChecked;
 sw.click();let start=performance.now()
 while(performance.now()-start<210){
 await new Promise(requestAnimationFrame)
 samples.push(getComputedStyle(sw,'::after').transform)
 }
 let t=performance.now()
 for(let i=0;i<51;i++)sw.click()
 let time=performance.now()-t
 let container=document.querySelector('#main'),h=container.scrollHeight
 for(let n of [500,150,150.5,0.5,500]){track.value=n;track.dispatchEvent(new Event('input',{bubbles:true}));track.dispatchEvent(new Event('change',{bubbles:true}))}
 return {reduced:matchMedia('(prefers-reduced-motion:reduce)').matches,css:getComputedStyle(sw,'::after').transition,values:samples.slice(0,8),samples:new Set(samples).size,sameButton:sw.isConnected,sameSlider:track.isConnected,scrollChange:scroll.scrollTop-y,heightChange:container.scrollHeight-h,reverted:sw.ariaChecked===initial,ms51:time,rate:store.settings.rate}
}"""))
 page.wait_for_timeout(250)
 page.reload()
 page.locator('nav [data-id="settings"]').click()
 print('reload',page.locator('#rateVal').input_value())
 b.close()


