"""Build the static site or a self-contained offline folder from the public UIs."""
import argparse
import base64
import hashlib
import re
import shutil
import sys
from pathlib import Path

web = Path(__file__).resolve().parent
root = web.parent
sys.path.insert(0, str(root/'mobile'))
from bundle import bundle

def b64(value):
    return base64.b64encode(value).decode('ascii')

def replace_one(source, key, value):
    if source.count(key) != 1:
        raise RuntimeError('Update the demo adapter for ' + key[:45])
    return source.replace(key, value)

def make_frame(doc, phone, offline, lake):
    # Never pass browser input or settings to a native bridge. Reset on reload.
    if phone:
        assert 'const SAMPLE=true;' in doc
        start = doc.index('function send(data){')
        stop = doc.index('function save()', start)
        doc = doc[:start] + 'function send(data){return simulate(data)}\n' + doc[stop:]
        if not offline:
            doc = replace_one(doc, lake, 'lake.png')
        # The outer page already supplies a phone bezel and scales on rotation.
        doc = replace_one(doc, '</style>', """
        body{display:block}#phone,#phone:has(#preview:not([hidden])){width:100%;height:100%;border-radius:0;box-shadow:none}
        @media(max-width:380px){#strip button,#keys button{padding-inline:7px;min-width:36px}#strip button:first-child{min-width:28px}}
        @media(max-height:340px){#keys{bottom:16px}.watermark{font-size:9px;bottom:2px}}
        </style>""")
    else:
        doc = replace_one(doc,"const native=location.origin==='https://moonlink.invalid' && !!window.chrome?.webview",'const native=false')
        doc = doc.replace('月桥远程的离线体验版','月桥远程的交互演示')
        if offline:
            doc = replace_one(doc, 'url(lake.png)', 'url('+lake+')')
    doc = doc.replace('localStorage.', 'sampleStorage.')
    cache = """const sampleStorage={cache:new Map(),getItem(key){return this.cache.get(key)??null},setItem(key,value){this.cache.set(key,value)}};"""
    doc = replace_one(doc,'<script>',"<script>'use strict';\n"+cache+'\n')
    doc = replace_one(doc,'</script>', '\n'+(web/'bridge.js').read_text('utf8')+'\n</script>')
    js = doc.split('<script>')[1].split('</script>')[0]
    digest = b64(hashlib.sha256(js.encode()).digest())
    policy = ("default-src 'none'; style-src 'unsafe-inline'; script-src 'sha256-"+digest+
              "'; img-src 'self' data: https://xiaozhou156.github.io/MoonLink-Public/lake.png; connect-src 'none'; form-action 'none'; base-uri 'none'; object-src 'none'")
    doc, n = re.subn(r'(<meta http-equiv="Content-Security-Policy" content=")[^"]*(">)',
                     lambda m:m.group(1)+policy+m.group(2), doc)
    assert n==1 and 'localStorage.' not in doc
    return doc

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('out', type=Path, help='A new or empty directory')
    parser.add_argument('--offline',action='store_true',help='Make the two preview HTML files standalone as well')
    args=parser.parse_args()
    out=args.out.resolve()
    out.mkdir(parents=True,exist_ok=True)
    if any(out.iterdir()):
        parser.error('Use an empty folder')
    source=(root/'src/index.html').read_text('utf8')
    lake='data:image/png;base64,'+b64((root/'src/lake.png').read_bytes())
    logo = re.search(r"const logo='(<svg.+?</svg>)'",source).group(1)
    logo = logo.replace('<svg ', '<svg xmlns="http://www.w3.org/2000/svg" ',1)
    (out/'moon.svg').write_bytes(logo.encode())
    for phone,file,doc in [(False, 'desktop.html',source),(True,'mobile.html',bundle(preview=True).decode())]:
        data = make_frame(doc,phone,args.offline,lake)
        (out/file).write_bytes(data.encode())
    for filename in ('index.html','demo.css','demo.js'):
        shutil.copyfile(web/filename,out/filename)
    shutil.copyfile(root/'src/lake.png',out/'lake.png')
    shutil.copyfile(root/'LICENSE',out/'LICENSE.txt')
    if not args.offline:
        (out/'.nojekyll').touch()
    else:
        (out/'使用说明.txt').write_bytes(('月桥远程 · 双端离线演示\r\n\r\n'
            '请完整解压后在浏览器中打开 index.html。通过顶部按钮切换电脑端和手机端。\r\n'
            '也可单独打开 desktop.html 或 mobile.html。所有设备均为模拟设备。\r\n'
            '此包不含 Windows 客户端。无需输入真实设备信息、配置或 PIN。\r\n\r\n'
            '开源项目 https://github.com/xiaozhou156/MoonLink-Public\r\n'
            '在线演示 https://xiaozhou156.github.io/MoonLink-Public/\r\n'
            '许可见 LICENSE.txt\r\n').encode('utf-8-sig'))
    print('Demo written to',out)

if __name__=='__main__':
    main()
