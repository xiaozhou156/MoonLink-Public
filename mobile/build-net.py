#!/usr/bin/env python3
"""Compile the same authenticated client for both mobile platforms."""
from pathlib import Path
import argparse,os,shutil,subprocess,platform,sys,tempfile,json
base=Path(__file__).resolve().parent
link=base.parent/'link'
android={'arm64-v8a':('arm64','aarch64-linux-android'), 'x86_64':('amd64','x86_64-linux-android'), 'armeabi-v7a':('arm','armv7a-linux-androideabi')}
def apple_tool(*args):
    return subprocess.check_output(['xcrun',*args],text=True).strip()
def build(kind,root,ndk=None,fixture=False):
    env=dict(os.environ,CGO_ENABLED='1',GOWORK='off')
    if kind in android:
        arch,triple=android[kind]
        prefix={'Windows':'windows','Linux':'linux','Darwin':'darwin'}[platform.system()]
        exe='clang.exe' if prefix=='windows' else 'clang'
        clang=Path(ndk)/'toolchains/llvm/prebuilt'/(prefix+'-x86_64')/'bin'/exe
        if not clang.exists():raise FileNotFoundError(clang)
        # cgo splits CC into words, use PATH to support spaces in SDK paths.
        env.update(GOOS='android',GOARCH=arch,CC=exe+' --target='+triple+'26',
            PATH=str(clang.parent)+os.pathsep+env['PATH'], CGO_LDFLAGS='-Wl,-z,max-page-size=16384')
        if arch=='arm':env.update(GOARM='7')
        target=root/kind/'libmoonnet.so'
        mode='c-shared'
    else:
        sdk='iphoneos' if kind=='ios' else 'iphonesimulator'
        arch='arm64' if kind!='ios-sim-x64' else 'amd64'
        clang=apple_tool('--sdk',sdk,'--find','clang')
        sdk_path=apple_tool('--sdk',sdk,'--show-sdk-path')
        triple=('arm64' if arch=='arm64' else 'x86_64')+'-apple-ios16.0'+('' if kind=='ios' else '-simulator')
        flags='-isysroot "'+sdk_path+'" -target '+triple
        env.update(GOOS='ios',GOARCH=arch,CC='"'+clang+'"',CGO_CFLAGS=flags,CGO_LDFLAGS=flags)
        mode='c-archive'
        target=root/kind/'libmoonnet.a'
    target.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory() as temp:
        flags=[]
        if fixture:
            original=link/'mobile'/'controller.go'
            patched=Path(temp)/'controller.go'
            text=original.read_text(encoding='utf-8')
            assert text.count('SingleLoopback: true}')==1
            patched.write_text(text.replace('SingleLoopback: true}', 'SingleLoopback: true, LoopbackTest:true, TestPort:53689}'),encoding='utf-8')
            overlay=Path(temp)/'map.json'
            overlay.write_text(json.dumps({'Replace':{str(original):str(patched)}}),encoding='utf-8')
            flags.append('-overlay='+str(overlay))
        if kind in android:
            mod=Path(temp)/'mobile.mod'
            mod.write_text((link/'go.mod').read_text(encoding='utf-8')+'\nreplace github.com/wlynxg/anet => '+json.dumps((base/'android/netiface').as_posix(),ensure_ascii=False)+'\n',encoding='utf-8')
            shutil.copy(link/'go.sum',mod.with_suffix('.sum'))
            flags.append('-modfile='+str(mod))
        subprocess.run(['go','build',*flags,'-buildvcs=false','-trimpath','-buildmode='+mode,'-ldflags=-s -w','-o',str(target),'./cmd/mobile'],cwd=link,env=env,check=True)
    print(kind,target.name,target.stat().st_size,flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('kind',nargs='+',choices=[*android,'ios','ios-sim','ios-sim-x64'])
    ap.add_argument('--out',type=Path,default=base/'out'/'net')
    ap.add_argument('--fixture',action='store_true',help='Use isolated simulator test ports')
    ap.add_argument('--ndk',type=Path,default=Path(os.getenv('ANDROID_NDK_HOME',Path(os.getenv('ANDROID_HOME','.'))/'ndk'/'29.0.14206865')))
    args=ap.parse_args()
    for kind in args.kind:build(kind,args.out.resolve(),args.ndk.resolve(),args.fixture)
