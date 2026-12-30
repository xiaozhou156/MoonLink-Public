import os,json,sys,subprocess as sp
from pathlib import Path
core=Path(sys.argv[1]).resolve()/'Moonlight'
ini=core/'Moonlight Game Streaming Project/Moonlight.ini'
if ini.exists() or not (core.parent/'CheckUI.exe').is_file():raise RuntimeError('Use a blank disposable verification build only')
guid='6f999999-7bc4-497f-8835-577777778888'
def run(*args,**params):
 env=dict(os.environ,MOONLINK_HOST_ID=guid,**params)
 p=sp.run([str(core/'MoonLinkCore.exe'),*args],cwd=core,env=env,capture_output=True,timeout=15,creationflags=sp.CREATE_NO_WINDOW)
 out=p.stdout.decode('utf8','replace')
 assert p.returncode==0,(p.returncode,args,out[:400])
 return json.loads(out)
try:
 ini.parent.mkdir(exist_ok=True)
 assert run("library")["unlock"] is False and not ini.exists()
 for value in (True,False,True):
  ini.write_text("[General]\nmdns=false\nunlockbitrate="+str(value).lower()+"\n",encoding="utf-8")
  data=run("library")
  assert data["unlock"] is value and data["auto"] is False
 print("PASS native automatic bitrate preference off / on and no implicit write")
 ini.write_text(r'''[General]
mdns=false
[hosts]
size=1
1\hostname=Example
1\uuid=6f999999-7bc4-497f-8835-577777778888
1\manualaddress=127.0.0.1
1\manualport=64915
1\apps\size=2
1\apps\1\name=Desktop
1\apps\1\id=11
1\apps\2\name=Project
1\apps\2\id=12
''',encoding="utf8")
 def host():return run("library")["hosts"][0]
 assert host()["apps"]==2 and host()['address']=='127.0.0.1:64915'
 run('rename',MOONLINK_NAME="测试工作站")
 assert host()['name']=="测试工作站"
 for op in ['hide','show','direct','clear','direct','hide']:
  run('appPref',MOONLINK_APP_ID='12',MOONLINK_APP_ACTION=op)
  data=host()
  assert (data['direct']=='Project')==(op=='direct'),data
  assert ('Project' in data['hidden'])==(op=='hide'),data
 print('PASS native host info, rename, UTF-8, hidden, direct launch, clear, hide resets direct')
 padid='05000000111100002222000000000000'
 run('map',MOONLINK_PAD=padid,MOONLINK_MAPPING='a:b0,b:b1,leftx:a0,lefty:a1~')
 assert padid.encode() in ini.read_bytes()
 run('unmap',MOONLINK_PAD=padid)
 assert padid.encode() not in ini.read_bytes()
 print('PASS native gamepad mapping save / reset')
 run('forget')
 assert len(run('library')['hosts'])==0
 print('PASS native forget and reload')
finally:
 ini.unlink(missing_ok=True)


