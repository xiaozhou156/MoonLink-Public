"""Only test two explicitly isolated window builds with synthetic identities."""
import sys,threading,queue,time
from pathlib import Path
import subprocess as sp
base=Path(sys.argv[1]).resolve()
class Side:
    def __init__(self,name):
        self.name=name
        cwd=base/name
        self.p=sp.Popen([str(cwd/'MeshWindow.exe')],cwd=cwd,stdin=sp.PIPE,stdout=sp.PIPE,creationflags=sp.CREATE_NO_WINDOW)
        self.out=queue.Queue()
        threading.Thread(target=self.consume,daemon=True).start()
    def consume(self):
        for line in self.p.stdout:self.out.put(line.decode('utf8').strip())
        self.out.put(None)
    def send(self,cmd):
        self.p.stdin.write((cmd+'\n').encode());self.p.stdin.flush()
    def wait(self,wanted):
        v=self.out.get(timeout=100)
        assert v==wanted,(self.name,wanted,v)
        print(self.name,v,flush=True)
    def do(self,cmd,want=None):
        self.send(cmd);self.wait(want or cmd)
    def finish(self):
        if self.p.poll() is None:
            self.p.stdin.close()
            try:self.p.wait(timeout=8)
            except sp.TimeoutExpired:self.p.terminate()
personal='--personal' in sys.argv
def play(host,client,mode='want',known=False,via_tray=False,via_notice=False):
    client.do(mode,'connecting')
    if not known and not personal:host.do('accept')
    client.send('playing');host.send('visible')
    client.wait('playing');host.wait('visible')
    time.sleep(2.5)
    if via_notice:
        host.do('noticeStop');client.do('dropped')
    else:
        client.do('tray' if via_tray else 'end','ended')
    host.do('idle')
def start_hub():
    return sp.Popen([str(base/'moonlink-hub.exe'),'-config',str(base/'test.json'),'-bind','127.0.0.1','serve'],cwd=base,stdout=sp.DEVNULL,stderr=sp.DEVNULL,creationflags=sp.CREATE_NO_WINDOW)
def stop_hub(proc):
    if proc.poll() is None:proc.terminate()
    proc.wait(timeout=8)
hub=start_hub()
a,b=Side('a'),Side('b')
try:
    a.wait('ready');b.wait('ready')
    if personal:
        a.do('personal');a.do('prefs')
        a.do('block');b.do('want','connecting');b.do('denied')
        a.send('close');assert a.p.wait(timeout=15)==0
        (base/'a'/'restart-test').write_text('paused',encoding='ascii')
        a=Side('a');a.wait('reopened-paused')
        b.do('want','connecting');b.do('denied')
        a.do('unblock')
        play(a,b,via_notice=True)
        play(a,b,'via',via_tray=True)
        stop_hub(hub);a.do('offline');b.do('offline')
        hub=start_hub();a.do('personal')
        a.do('block');b.do('want','connecting');b.do('denied');a.do('unblock')
        for side in ['a','b']:(base/side/'fixture-block-ice').touch()
        try:play(a,b)
        finally:
            for side in ['a','b']:(base/side/'fixture-block-ice').unlink()
        a.do('hold');b.do('release');b.do('personal')
        play(b,a,'want')
        a.do('removeMember');b.do('removed')
        a.do('release');a.do('switchProfile')
        for s in (a,b):
            s.send('close');assert s.p.wait(timeout=15)==0
        print('PASS personal network: no approval or PIN UI in either direction, pause before/after pairing, restart, resume, local stop, tray exit, P2P, HTTPS, fallback, hub restart, removal, input options and profile isolation')
        sys.exit(0)
    a.do('auto');b.do('disabled')
    stop_hub(hub);a.do('offline');b.do('offline')
    hub=start_hub()
    a.do('auto');b.do('disabled')
    b.do('want','connecting');a.do('deny');b.do('denied')
    play(a,b,via_tray=True)
    a.do('pause');b.do('want','connecting');b.do('denied')
    a.do('resume');play(a,b,'via',True)
    for side in ['a','b']:(base/side/'fixture-block-ice').touch()
    try:play(a,b,'want',True)
    finally:
        for side in ['a','b']:(base/side/'fixture-block-ice').unlink()
    a.do('revoke');play(a,b)
    a.do('stop','stopped');a.do('disabled')
    b.do('serve','serving')
    play(b,a,'via')
    b.do('stop','stopped')
    for s in (a,b):
        s.send('close');assert s.p.wait(timeout=15)==0
    # Exercise fresh app processes with the same disposable local profile.
    for preference in ('off','on'):
        (base/'a'/'restart-test').write_text(preference,encoding='ascii')
        a=Side('a');a.wait('reopened-'+preference)
        if preference=='off':
            a.do('disabled');a.do('serve','serving')
        else:
            a.do('stop','stopped');a.do('disabled')
        a.send('close');assert a.p.wait(timeout=15)==0
    print('PASS two isolated windows, default hosting, opt-out, app relaunch on/off, hub restart, tray exit, admission, denial, no PIN UI, direct video, HTTPS, automatic fallback, HUD route, pause, revoke, reverse and shutdown')
finally:
    a.finish();b.finish();stop_hub(hub)
