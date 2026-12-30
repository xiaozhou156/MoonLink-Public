"""Exercise the real Windows bridge using an unpaired loopback-only test fixture.
Run only in a private test build directory with no existing host records.
No host certificates are accepted. No remote network address is used as a host.
"""
from pathlib import Path
import sys,os,threading,time,subprocess as sp,json,ctypes
from ctypes import wintypes
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
root=Path(sys.argv[1]).resolve()
ini=root/'Moonlight/Moonlight Game Streaming Project/Moonlight.ini'
assert (root/'CheckUI.exe').is_file()
previous=ini.read_bytes() if ini.is_file() else None
if previous and b'[hosts]' in previous:raise RuntimeError('Use a clean test directory')
class Host(BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def do_GET(self):
        if self.path.split('?')[0]=='/serverinfo':
            xml=b'<root status_code="200"><hostname>Test PC</hostname><uniqueid>15628951-c1e2-4649-a864-b6ee7ca5eee3</uniqueid><mac>00:00:00:00:00:00</mac><PairStatus>0</PairStatus><ServerCodecModeSupport>1</ServerCodecModeSupport><appversion>7.1.431.0</appversion><GfeVersion>3.23.0.74</GfeVersion><state>SUNSHINE_SERVER_FREE</state><currentgame>0</currentgame></root>'
        else:
            if self.path.startswith('/pair'):time.sleep(3)
            xml=b'<root status_code="400" status_message="Fixture closed"/>'
        try:
            self.send_response(200)
            self.send_header("Content-Type","application/xml")
            self.send_header("Content-Length",str(len(xml)))
            self.end_headers()
            self.wfile.write(xml)
        except (BrokenPipeError,ConnectionResetError,ConnectionAbortedError):pass
server=ThreadingHTTPServer(('127.0.0.1',0),Host)
threading.Thread(target=server.serve_forever,daemon=True).start()
win=ctypes.windll.user32
visible=set()
callback=ctypes.WINFUNCTYPE(wintypes.BOOL,wintypes.HWND,wintypes.LPARAM)
@callback
def enum(hwnd,userdata):
    if win.IsWindowVisible(hwnd):
        pid=wintypes.DWORD()
        win.GetWindowThreadProcessId(hwnd,ctypes.byref(pid))
        if pid.value in children:visible.add(pid.value)
    return True
def subprocesses(parent):
    class PROC(ctypes.Structure):
        _fields_=[('size',wintypes.DWORD),('usage',wintypes.DWORD),('pid',wintypes.DWORD),('heap',ctypes.c_size_t),('mod',wintypes.DWORD),('threads',wintypes.DWORD),('ppid',wintypes.DWORD),('pri',wintypes.LONG),('flags',wintypes.DWORD),('name',wintypes.WCHAR*260)]
    dll=ctypes.windll.kernel32
    dll.CreateToolhelp32Snapshot.restype=wintypes.HANDLE
    h=wintypes.HANDLE(dll.CreateToolhelp32Snapshot(2,0))
    p=PROC();p.size=ctypes.sizeof(PROC)
    ok=dll.Process32FirstW(h,ctypes.byref(p))
    ids=set()
    while ok:
        if p.ppid==parent and p.name.lower()=='moonlinkcore.exe':ids.add(p.pid)
        ok=dll.Process32NextW(h,ctypes.byref(p))
    dll.CloseHandle(h)
    return ids
try:
    ini.parent.mkdir(exist_ok=True)
    ini.write_text('[General]\nmdns=false\ndetectnetblocking=false\n',encoding='utf8')
    info=sp.STARTUPINFO();info.dwFlags|=sp.STARTF_USESHOWWINDOW;info.wShowWindow=0
    baseline=time.time()
    with sp.Popen([str(root/'CheckUI.exe')],cwd=root,env=dict(os.environ,MOONLINK_TEST_PORT=str(server.server_port)),startupinfo=info) as process:
        seen=set()
        while process.poll() is None:
            children=subprocesses(process.pid);seen.update(children)
            if children:win.EnumWindows(enum,0)
            if time.time()-baseline>54:
                process.terminate()
                raise TimeoutError("UI fixture timeout")
            time.sleep(.025)
        print('Test client exit',process.returncode,'sampled core children',len(seen),'visible core windows',len(visible))
    for n in ['error.txt','channel-test.json']:
        path=root/n
        if path.exists() and path.stat().st_mtime>=baseline-0.1:
            print(path.read_text('utf-8-sig')[:550])
            if n=='error.txt':raise RuntimeError('UI failure')
    assert not visible and seen
    assert (root/'channel-test.json').stat().st_mtime>baseline-.1
    result=json.loads((root/'channel-test.json').read_text('utf-8-sig'))
    assert result["pinCleared"] and result["inlineError"] and 'pin' in result["stages"] and 'cancelled' in result["stages"] and result['stages'].count('ended')==2
    print('PASS inline pair, cancellation, unpaired error, no legacy window')
finally:
    server.shutdown()
    if previous:ini.write_bytes(previous)
    else:ini.unlink(missing_ok=True)

