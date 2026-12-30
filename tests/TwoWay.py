"""Exchange only local test events between two disposable window builds.
The generated PIN is transient and is never printed or written to a file.
"""
from pathlib import Path
import subprocess as sp,sys,time,threading,queue,re
base=Path(sys.argv[1]).resolve()
class Side:
    def __init__(self,name):
        self.name=name
        folder=base/name
        self.child=sp.Popen([str(folder/'TwoWindows.exe')],cwd=folder,stdin=sp.PIPE,stdout=sp.PIPE,creationflags=sp.CREATE_NO_WINDOW)
        self.q=queue.Queue()
        threading.Thread(target=self.consume,daemon=True).start()
    def consume(self):
        for line in self.child.stdout:
            self.q.put(line.strip())
        self.q.put(None)
    def take(self,phase):
        s=self.q.get(timeout=140)
        if s is None:raise RuntimeError(self.name+' stopped while awaiting '+phase)
        if phase=='PIN':
            assert re.fullmatch(rb'\d{4}',s)
            return s
        if s!=phase.encode():raise RuntimeError('Unexpected transition while awaiting '+phase)
        print(self.name.upper(),phase,flush=True)
    def send(self,s):
        self.child.stdin.write(s+b'\n')
        self.child.stdin.flush()
    def finish(self):
        if self.child.poll() is None:
            self.child.stdin.close()
            try:self.child.wait(timeout=15)
            except sp.TimeoutExpired:self.child.terminate()
def connect(host,client):
    host.send(b'serve')
    host.take('serving')
    client.send(b'connect')
    host.send(client.take('PIN'))
    host.take('granted')
    client.take('paired')
    client.take('connected')
    host.take('visible')
    time.sleep(3)
    client.send(b'end')
    host.send(b'disconnect')
    client.take('ended')
    host.take('stopped')
    print('PASS',client.name,'controlled',host.name,'and disconnected',flush=True)
a=Side('a')
b=Side('b')
try:
    connect(a,b)
    connect(b,a)
    for side in (a,b):
        side.take('complete')
        side.send(b'close')
        assert side.child.wait(timeout=25)==0
    print('PASS two profiles, two native windows, two approvals, both directions and both stop paths')
finally:
    for side in (a,b):side.finish()
