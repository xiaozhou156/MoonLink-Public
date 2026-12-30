"""Emit only the approved user-facing runtime. Refuse reused app folders."""
from pathlib import Path
from xml.etree import ElementTree as E
import hashlib,sys,uuid,re
source=Path(sys.argv[1]).resolve(strict=True)
target=Path(sys.argv[2]).resolve()
target.mkdir(exist_ok=True,parents=True)
ns=uuid.UUID("cdf38ca4-8ad5-49fe-9109-021dd60d6052")
def include():
    return E.Element('Include',{'xmlns':'http://schemas.microsoft.com/wix/2006/wi'})
def tag(value):
    return hashlib.sha256(value.encode()).hexdigest()[:24]
files=include()
refs=include()
count=0
def process(folder,parent,ident):
    global count
    key=folder.relative_to(source).as_posix()
    uid='C'+tag(key)
    component=E.SubElement(parent,'Component',Id=uid,Guid=str(uuid.uuid5(ns,key)).upper(),Win64='yes')
    E.SubElement(refs,'ComponentRef',Id=uid)
    E.SubElement(component,'RegistryValue',Root='HKCU',Key=r'Software\MoonLink\Setup',Name=uid,Type='integer',Value='1',KeyPath='yes')
    E.SubElement(component,'RemoveFolder',Id='Remove'+uid,Directory=ident,On='uninstall')
    for p in sorted(folder.iterdir()):
        if p.is_symlink() or getattr(p.stat(),'st_file_attributes',0)&1024:
            raise ValueError('No reparse points in a release')
        relative=p.relative_to(source).as_posix()
        code=tag(relative)
        if p.is_dir():
            if relative not in ['Moonlight','Licenses','Moonlight/iconengines','Moonlight/imageformats','Moonlight/networkinformation','Moonlight/platforms','Moonlight/tls']:
                raise ValueError('Unexpected folder: '+relative)
            process(p,E.SubElement(parent,'Directory',Id='D'+code,Name=p.name),'D'+code)
        else:
            if p.suffix.lower()=='.network':raise ValueError('Network profile forbidden')
            if p.suffix.lower() not in ('.dll','.exe','.dat','.txt','.md') or (p.suffix=='.exe' and relative not in ('MoonLink.exe','MoonLinkNet.exe','Moonlight/MoonLinkCore.exe')) or (p.suffix=='.dat' and relative!='Moonlight/portable.dat'):
                raise ValueError('Unexpected release item: '+relative)
            E.SubElement(component,'File',Id='F'+code,Name=p.name,Source=str(p),Checksum='yes' if p.suffix in ('.dll','.exe') else 'no')
            count+=1
    if not component.findall('File'):raise ValueError('Empty directory: '+key)
process(source,files,'INSTALLDIR')
for path in ('MoonLink.exe','MoonLinkNet.exe','Moonlight/portable.dat','Moonlight/MoonLinkCore.exe','Licenses/Sunshine.txt','WebView2Loader.dll'):
    if not (source/path).is_file():raise ValueError('Missing '+path)
if (source/'MoonLink.exe').stat().st_size<25000000:raise ValueError('Missing embedded Sunshine archive')
for tree,filename in [(files,'Files.wxi'),(refs,'Components.wxi')]:
    E.indent(tree)
    E.ElementTree(tree).write(target/filename,encoding='utf-8',xml_declaration=True)
print(f'Approved {count} files for a per-user installation')
