#!/usr/bin/env python3
"""Validate and finalize the unsigned device template locally, without editing code."""
import argparse, hashlib, os, plistlib, re, stat, struct, tempfile, zipfile
from pathlib import Path, PurePosixPath
from bundle import bundle, base

APP = 'Payload/MoonLink.app/'
PROFILE = APP+'MoonLink.network'
PLACEHOLDER = b'ML_PROFILE_PENDING'
FRAMEWORK = APP+'Frameworks/SDL3.framework/'
TEMPLATE_SHA256 = '1dd03aa9728fe244fcf0f820d87676c919758ba876f4fba6d5090dd8acdc5a59'
NATIVE_SHA256 = '2f3c79bd975b8439114cbd28f28c36a65736c262f3bec5d5d0e68f5fef0f5712'

def require(ok, message):
    if not ok:
        raise ValueError(message)

def check_reusable_template(path):
    # Only reuse this release's own unsigned template for local UI changes.
    require(hashlib.sha256(path.read_bytes()).hexdigest()==TEMPLATE_SHA256,'Unknown cached template')
    require(native_digest()==NATIVE_SHA256,'Native inputs changed. Build a new template with Xcode.')

def native_digest():
    files=['link/go.mod','link/go.sum','mobile/build-net.py','mobile/build-ios.sh','mobile/prepare_ios.py','mobile/prepare_android.py']
    files.extend(p.relative_to(base.parent).as_posix() for p in (base/'ios').rglob('*') if p.is_file())
    files.extend(p.relative_to(base.parent).as_posix() for p in (base.parent/'link').rglob('*')
                 if p.suffix in ('.go','.c','.h') and p.is_file() and not p.name.endswith('_test.go'))
    h=hashlib.sha256()
    for name in sorted(files):
        data=(base.parent/name).read_bytes()
        if name.endswith(('.py','.sh','.inc','.mod','.sum','.go','.c','.h')):
            data=data.replace(b'\r\n',b'\n')
        h.update(name.encode()+bytes([0])+hashlib.sha256(data).digest())
    return h.hexdigest()

def device_binary(blob, filetype=2):
    magic,cpu,sub,kind,ncmds,size,flags,reserved=struct.unpack_from('<8I',blob)
    require((magic,cpu,kind)==(0xfeedfacf,0x100000c,filetype),'Expected a thin arm64 image')
    pos=32
    require(pos+size<=len(blob),'Invalid Mach-O header')
    versions=[]
    for _ in range(ncmds):
        cmd,n=struct.unpack_from('<II',blob,pos)
        require(n>=8 and pos+n<=32+size,'Invalid load command')
        require(cmd!=0x1d,'Expected an unsigned image')
        if cmd==0x32: # LC_BUILD_VERSION
            platform,minos,sdk=struct.unpack_from('<III',blob,pos+8)
            require(platform==2,'Not an iPhoneOS device product')
            versions.append((minos,sdk))
        pos+=n
    require(len(versions)==1 and pos==32+size,'Missing iPhoneOS build version')
    return versions[0]

def os_version(encoded):
    return f'{encoded>>16}.{(encoded>>8)&255}'+(f'.{encoded&255}' if encoded&255 else '')

def install_plist(z):
    # Respect the highest deployment target of all bundled executable images.
    # This sets the install gate on the unsigned app without changing any code.
    info=plistlib.loads(z.read(APP+'Info.plist'))
    sdl=plistlib.loads(z.read(FRAMEWORK+'Info.plist'))
    require(sdl.get('CFBundleExecutable')=='SDL3' and sdl.get('DTPlatformName')=='iphoneos','Wrong SDL product')
    require((z.getinfo(FRAMEWORK+'SDL3').external_attr>>16)&0o111,'SDL3 is not executable')
    lib_min,_=device_binary(z.read(FRAMEWORK+'SDL3'),6)
    main_min,_=device_binary(z.read(APP+'MoonLink'))
    require(sdl.get('MinimumOSVersion')==os_version(lib_min),'SDL deployment target mismatch')
    info['MinimumOSVersion']=os_version(max(lib_min,main_min))
    return info

def verify(path,profile,refresh_ui=False):
    if refresh_ui:
        require(profile==PLACEHOLDER,'Only the empty template may be reused')
        check_reusable_template(path)
    with zipfile.ZipFile(path) as z:
        names=z.namelist()
        require(len(names)==len(set(names)) and len(names)<5000,'Duplicate or excessive entries')
        require(sum(it.file_size for it in z.infolist())<400*1024**2,'Unexpected IPA size')
        for it in z.infolist():
            name=it.filename
            require((name=='Payload/' or name.startswith(APP)) and '..' not in PurePosixPath(name).parts
                and '\\' not in name and not stat.S_ISLNK(it.external_attr>>16),'Unexpected IPA path')
            require(not any(x in name for x in ('_CodeSignature','embedded.mobileprovision','.p12','.keychain','iPhone.storyboardc','iPad.storyboardc')),
                    'Unexpected signing data or old UI')
        require(z.testzip() is None,'Damaged IPA')
        plist=plistlib.loads(z.read(APP+'Info.plist'))
        expected={'CFBundleDisplayName':'月桥远程','CFBundleIdentifier':'io.moonlink.personal',
            'CFBundlePackageType':'APPL','CFBundleExecutable':'MoonLink','CFBundleVersion':'701',
            'CFBundleShortVersionString':'0.7.1','DTPlatformName':'iphoneos'}
        for k,v in expected.items():
            require(plist.get(k)==v,'Wrong value of '+k)
        require('UIMainStoryboardFile' not in plist and 1 in plist['UIDeviceFamily'],'Invalid scene configuration')
        require(plist['UIApplicationSceneManifest']['UISceneConfigurations']['UIWindowSceneSessionRoleApplication'][0]['UISceneDelegateClassName']=='SceneDelegate','Missing scene')
        exe=APP+plist['CFBundleExecutable']
        require((z.getinfo(exe).external_attr>>16)&0o111,'Missing executable bit')
        binary=z.read(exe)
        minimum,sdk=device_binary(binary)
        install=install_plist(z)
        require(minimum==0x100000 and install['MinimumOSVersion']=='17.0','Unexpected binary targets')
        require(plist['MinimumOSVersion']==(os_version(minimum) if profile==PLACEHOLDER else install['MinimumOSVersion']),
                'Unexpected app deployment target')
        require(all(x in binary for x in [b'MLHome',b'moonToolbar',b'MoonLink.Device.v1',b'MoonLink-']),'Missing MoonLink integration')
        if not refresh_ui:require(z.read(APP+'moon.html')==bundle(),'Phone UI mismatch')
        require(z.read(PROFILE)==profile,'Network profile mismatch')
        require(APP+'Assets.car' in names,'Missing asset catalog')
        print(f"iPhoneOS arm64, iOS {install['MinimumOSVersion']}+, SDK {sdk >> 16}.{sdk >> 8 & 255}, {len(names)} entries, no provisioning profile")

def main():
    p=argparse.ArgumentParser()
    p.add_argument('template',type=Path)
    p.add_argument('--profile',type=Path)
    p.add_argument('--out',type=Path)
    p.add_argument('--refresh-ui',action='store_true',help='Reuse the original unsigned 0.7.1 template for compatible UI-only edits')
    args=p.parse_args()
    verify(args.template,PLACEHOLDER,args.refresh_ui)
    if not (args.profile or args.out):return
    if not args.profile or not args.out:p.error('Provide both --profile and --out')
    require(args.out.resolve() not in [args.template.resolve(),args.profile.resolve()],'Use a separate output')
    profile=args.profile.read_text(encoding='utf-8-sig').strip()
    require(re.fullmatch(r'moonlink(?:\+https)?://[0-9.]{7,15}:[0-9]{1,5}#[A-Za-z0-9_-]{180,1420}',profile),'Invalid network profile')
    data=profile.encode('ascii')
    args.out.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(dir=args.out.parent) as tmp:
        out=Path(tmp)/'MoonLink.ipa'
        with zipfile.ZipFile(args.template) as source,zipfile.ZipFile(out,'w',allowZip64=False) as dest:
            info=plistlib.dumps(install_plist(source),fmt=plistlib.FMT_BINARY,sort_keys=False)
            for entry in source.infolist():
                payload=data if entry.filename==PROFILE else source.read(entry)
                if entry.filename==APP+'Info.plist':payload=info
                if args.refresh_ui and entry.filename==APP+'moon.html':payload=bundle()
                dest.writestr(entry,payload)
        verify(out,data)
        os.replace(out,args.out)
    print('Unsigned IPA SHA256',hashlib.sha256(args.out.read_bytes()).hexdigest())

if __name__=='__main__':main()
