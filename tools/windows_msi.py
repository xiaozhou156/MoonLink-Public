"""Read MSI metadata and embedded cabinets without starting installation."""
import ctypes as c
from pathlib import Path
msi=c.WinDLL("msi")
def check(code):
    if code: raise RuntimeError("Windows Installer error "+str(code))
def end(handle):
    msi.MsiCloseHandle(handle)
def read(row,index):
    size=c.c_uint(8192)
    buf=c.create_unicode_buffer(size.value)
    check(msi.MsiRecordGetStringW(row,index,buf,c.byref(size)))
    return buf.value
class Installer:
    def __init__(self,path):
        self.db=c.c_uint()
        check(msi.MsiOpenDatabaseW(str(Path(path).resolve()),None,c.byref(self.db)))
    def close(self):
        end(self.db)
    def get(self,query,count):
        view=c.c_uint()
        check(msi.MsiDatabaseOpenViewW(self.db,query,c.byref(view)))
        try:
            check(msi.MsiViewExecute(view,0))
            while True:
                row=c.c_uint()
                result=msi.MsiViewFetch(view,c.byref(row))
                if result==259: break
                check(result)
                try:
                    yield [read(row,i+1) for i in range(count)] if count else row
                finally:end(row)
        finally:end(view)
    def extract(self,filename,path):
        if not filename.replace('.','').replace('_','').isalnum():raise ValueError('Unexpected cabinet name')
        for row in self.get("SELECT Data FROM _Streams WHERE Name = '"+filename+"'",0):
            with open(path,"xb") as f:
                block=c.create_string_buffer(65536)
                while True:
                    n=c.c_uint(65536)
                    check(msi.MsiRecordReadStream(row,1,block,c.byref(n)))
                    if not n.value:break
                    f.write(block.raw[:n.value])
        if not Path(path).is_file():raise ValueError('Missing embedded data')
