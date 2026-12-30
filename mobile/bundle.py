#!/usr/bin/env python3
"""Bundle a local-only phone UI. Sample mode and its fake media are opt-in."""
import argparse,base64,hashlib
from pathlib import Path
base=Path(__file__).resolve().parent
ui=base/'ui'
def read(file):
    return (ui/file).read_text(encoding='utf-8')
def encode(b):
    return base64.b64encode(b).decode('ascii')
def bundle(preview=False):
    css=read('style.css')
    js="'use strict';\nconst SAMPLE="+('true' if preview else 'false')+';\n'+read('icons.js')
    if preview:
        css+='\n'+read('preview.css')
        js+='\n'+read('preview.js')
    js+='\n'+read('app.js')
    lake=encode((base.parent/'src'/'lake.png').read_bytes())
    css=css.replace('var(--lake)','url("data:image/png;base64,'+lake+'")')
    return (read('index.html').replace('{{CSS}}',css).replace('{{SCRIPT}}',js)
        .replace('{{HASH}}',encode(hashlib.sha256(js.encode()).digest()))).encode('utf-8')
if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('--preview',action='store_true')
    p.add_argument('out',type=Path)
    o=p.parse_args()
    o.out.parent.mkdir(exist_ok=True,parents=True)
    o.out.write_bytes(bundle(o.preview))
