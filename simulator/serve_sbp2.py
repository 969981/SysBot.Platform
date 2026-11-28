"""Loopback-only TCP adapter for the C SBP/2 synthetic backend (POSIX executable)."""
import argparse
import socket
import struct
import subprocess

def exact(stream,n):
    result=bytearray()
    while len(result)<n:
        part=stream.read(n-len(result))
        if not part: raise EOFError("Incomplete frame")
        result.extend(part)
    return bytes(result)

def serve_peer(peer, executable, epoch):
    peer.settimeout(10)
    with subprocess.Popen([str(executable),str(epoch)],stdin=subprocess.PIPE,stdout=subprocess.PIPE) as proc:
        try:
            with peer.makefile("rb") as reader:
                while True:
                    try: header=exact(reader,32)
                    except EOFError: break
                    length=struct.unpack_from("<I",header,16)[0]
                    if length>21128: break
                    body=exact(reader,length)
                    proc.stdin.write(header+body);proc.stdin.flush()
                    reply=exact(proc.stdout,32)
                    size=struct.unpack_from("<I",reply,16)[0]
                    if size>2097152: raise ValueError("Simulator response cap")
                    peer.sendall(reply+exact(proc.stdout,size))
                    if struct.unpack_from("<H",reply,14)[0]==4: break
        finally:
            proc.stdin.close()
            try: proc.wait(timeout=2)
            except subprocess.TimeoutExpired: proc.kill();proc.wait()

def main():
    p=argparse.ArgumentParser();p.add_argument("executable");p.add_argument("--port",type=int,default=6001)
    args=p.parse_args()
    with socket.socket() as listener:
        listener.bind(("127.0.0.1",args.port));listener.listen(4)
        print("Synthetic SBP/2 on 127.0.0.1:"+str(listener.getsockname()[1]),flush=True)
        epoch=0
        while epoch<0xffffffff:
            peer,_=listener.accept();epoch+=1
            with peer:
                try:serve_peer(peer,args.executable,epoch)
                except (EOFError,OSError,ValueError):pass

if __name__=="__main__":main()
