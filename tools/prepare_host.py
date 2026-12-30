"""Read MSI tables and cabinet without installing anything."""
from pathlib import Path
import os,subprocess as sp,hashlib,sys,tempfile,zipfile
base=Path(sys.argv[2]).resolve().parent
base.mkdir(parents=True,exist_ok=True)
archive=Path(sys.argv[1]).resolve()
if hashlib.sha256(archive.read_bytes()).hexdigest()!='1d7fed8beecd5889dc7ff14cf9f42d6d38f37c3066c13c6c2a5f4e91847e0ccf':raise ValueError('Incorrect Sunshine Windows v2026.914.233613 MSI digest')
from windows_msi import Installer
package=Installer(archive)
get=package.get
dirs={k:(parent,name.split('|')[-1]) for k,parent,name in get('SELECT * FROM Directory',3)}
def folder(k):
 if k=='INSTALL_ROOT':return Path()
 parent,name=dirs[k]
 return folder(parent)/name
components=dict(get('SELECT Component,Directory_ FROM Component',2))

with tempfile.TemporaryDirectory(dir=base) as temp:
 staging=Path(temp)
 cab=staging/'media1.cab'
 package.extract('media1.cab',cab)
 sp.run([str(Path(os.environ['SystemRoot'])/'System32'/'expand.exe'),str(cab),'-F:*',str(staging)],check=True,stdout=sp.DEVNULL)
 selected={}
 for label,comp,name in get("SELECT File,Component_,FileName FROM File",3):
  rel=(folder(components[comp])/name.split('|')[-1]).as_posix()
  if rel not in ('sunshine.exe','zlib1.dll','assets/box.png','assets/desktop.png','assets/desktop-alt.png','assets/steam.png','assets/apps.json') and not rel.startswith('assets/shaders/'):continue
  if not (staging/label).resolve().is_relative_to(staging) or '..' in Path(rel).parts or Path(rel).is_absolute():raise ValueError('Unexpected MSI path')
  selected[rel]=staging/label
 package.close()
 if not {'sunshine.exe','assets/apps.json','zlib1.dll'}<=selected.keys() or len(selected)<20:raise ValueError('Missing Sunshine runtime')
 with zipfile.ZipFile(sys.argv[2],'w') as z:
  for rel,f in sorted(selected.items()):
   info=zipfile.ZipInfo(rel,date_time=(2026,9,15,0,0,0))
   z.writestr(info,f.read_bytes(),compress_type=zipfile.ZIP_DEFLATED,compresslevel=7)
 print('Verified Sunshine MSI. Embedded',len(selected),'files into the host component.')
