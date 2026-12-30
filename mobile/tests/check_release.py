#!/usr/bin/env python3
"""Check mobile release archives against the PC profile without printing its contents."""
from pathlib import Path
import argparse, hashlib, sys, zipfile, struct
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from bundle import bundle
from finish_ipa import require, verify, APP
from prepare_android import ABIS

def elf(b,abi):
    require(b[:4]==b'\x7fELF' and b[5]==1,'Not a little endian ELF')
    machine=struct.unpack_from('<H',b,18)[0]
    require(machine=={'arm64-v8a':183,'x86_64':62,'armeabi-v7a':40}[abi],'Wrong ABI')
    if abi=='armeabi-v7a':
        require(b[4]==1,'Expected ELF32')
        return
    require(b[4]==2,'Expected ELF64')
    offset=struct.unpack_from('<Q',b,32)[0]
    size,count=struct.unpack_from('<HH',b,54)
    loads=0
    for i in range(count):
        pos=offset+i*size
        if struct.unpack_from('<I',b,pos)[0]==1:
            loads+=1
            require(struct.unpack_from('<Q',b,pos+48)[0]>=16384,'Unaligned 64-bit load segment')
    require(loads>0,'No load segments')

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('--apk',required=True,type=Path)
    ap.add_argument('--ipa',required=True,type=Path)
    ap.add_argument('--windows',required=True,type=Path,help='Companion portable Windows ZIP')
    args=ap.parse_args()
    with zipfile.ZipFile(args.windows) as pc:
        configs=[f for f in pc.namelist() if Path(f).name=='MoonLink.network']
        require(len(configs)==1,'Expected one public PC profile')
        profile=pc.read(configs[0]).strip()
        require(profile.startswith(b'moonlink+https://'),'Use the companion HTTPS profile')
    verify(args.ipa,profile)
    with zipfile.ZipFile(args.apk) as z,zipfile.ZipFile(args.ipa) as ipa:
        names=z.namelist()
        require(len(names)==len(set(names)) and z.testzip() is None,'Invalid APK')
        require(z.read('assets/moon.html')==bundle()==ipa.read(APP+'moon.html'),'Wrong UI')
        require(b'function simulate(' not in bundle(),'Demo code in release')
        require(z.read('assets/MoonLink.network')==profile,'APK profile mismatch')
        for n in names+ipa.namelist():
            require(not n.lower().endswith(('.dpapi','.p12','.pem','.keystore','test.json','identity.dat','server.json','moonlink.json')),'Unexpected local files')
        for abi in ABIS:
            prefix='lib/'+abi+'/'
            for name in ('libmoonnet.so','libmoonlight-core.so'):
                require(prefix+name in names,'Missing '+prefix+name)
        for name in names:
            if name.endswith('.so'):
                abi=name.split('/')[1]
                require(abi in ABIS,'Unknown ABI')
                elf(z.read(name),abi)
    print('Mobile clients match the companion PC profile, UI and CPU targets.')
    for p in (args.apk,args.ipa):
        print(hashlib.sha256(p.read_bytes()).hexdigest(),p.name)
if __name__=='__main__':main()
