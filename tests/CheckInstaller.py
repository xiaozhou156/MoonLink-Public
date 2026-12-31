"""Audit our MSI without installing it. Inspect UI, launch conditions and ALL shipped file bytes."""
from pathlib import Path
import ctypes as c,os,subprocess as sp,tempfile,sys,hashlib
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"tools"))
from windows_msi import Installer,msi,check,end
setup=Path(sys.argv[1]).resolve()
dist=Path(sys.argv[2]).resolve()
package=Installer(setup)
query=package.get
props=dict(query("SELECT * FROM Property",2))
tables={x for x, in query("SELECT Name FROM _Tables",1)}
assert props["ProductName"]=="月桥远程" and props["ProductVersion"]=="0.6.0"
assert not props.get("ALLUSERS")
assert "ServiceInstall" not in tables and "ServiceControl" not in tables
if "CustomAction" in tables:
    actions=list(query("SELECT Action,Type FROM CustomAction",2))
    # Allow WiX's standard property-only UI actions. No EXE or DLL custom actions.
    assert all(int(kind)&63 in (19,35,51) for _,kind in actions),actions
assert {"DesktopMoonLink","OpenMoonLink"}=={item for item, in query("SELECT Shortcut FROM Shortcut",1)}
dialogs={d for d, in query("SELECT Dialog FROM Dialog",1)}
assert {"WelcomeMoon","ProgressDlg","ExitDialog"}<=dialogs
controls=dict(query("SELECT Control,Text FROM Control WHERE Dialog_='WelcomeMoon'",2))
assert '内含 Moonlight' in controls['Note'] and '安装月桥' in controls['Install']
assert all(part in controls['Note'] for part in ('通用版不预设网络','首次连接时请核对设备并确认授权','退出月桥'))
assert '个人网络' not in controls['Note'] and '无需在连接时确认' not in controls['Note']
assert 'WIXUI_EXITDIALOGOPTIONALTEXT' in props
print("PASS Chinese UI, desktop and Start shortcuts, per-user scope, no service installation")
directories={k:(parent,name.split('|')[-1]) for k,parent,name in query("SELECT * FROM Directory",3)}
components=dict(query("SELECT Component,Directory_ FROM Component",2))
def folder(k):
    if k=='INSTALLDIR':return Path()
    parent,name=directories[k]
    return folder(parent)/name
def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()
with tempfile.TemporaryDirectory(dir=setup.parent) as temp:
    temp=Path(temp)
    for name, in query('SELECT Cabinet FROM Media',1):
        assert name.startswith('#')
        cabinet=temp/name[1:]
        assert cabinet.parent==temp
        package.extract(name[1:],cabinet)
        sp.run([str(Path(os.environ['SystemRoot'])/'System32'/'expand.exe'),str(cabinet),'-F:*',str(temp)],check=True,stdout=sp.DEVNULL)
    files={}
    for key,cid,name in query("SELECT File,Component_,FileName FROM File",3):
        path=(temp/key).resolve()
        rel=folder(components[cid])/name.split('|')[-1]
        assert path.parent==temp and not rel.is_absolute() and '..' not in rel.parts
        assert rel not in files
        files[rel]=digest(path)
    assert files=={p.relative_to(dist):digest(p) for p in dist.rglob('*') if p.is_file()}
    print("PASS installer cabinet matches the complete release",len(files),"files")
package.close()
session=c.c_uint()
msi.MsiSetInternalUI(2,None)
check(msi.MsiOpenPackageExW(str(setup),1,c.byref(session)))
def prop(name):
    size=c.c_uint(2048)
    buf=c.create_unicode_buffer(2048)
    check(msi.MsiGetPropertyW(session,name,buf,c.byref(size)))
    return buf.value
try:
    for action in ('AppSearch','LaunchConditions','CostInitialize','FileCost','CostFinalize'):
        check(msi.MsiDoActionW(session,action))
    print('PASS startup requirements with reported OS build',prop('OSBUILD'))
    assert Path(prop('INSTALLDIR')).resolve()==Path(os.environ['LOCALAPPDATA'])/'MoonLink'/'Application',prop('INSTALLDIR')
    print('PASS installation directory for current user')
finally:end(session)
