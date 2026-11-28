#!/usr/bin/env python3
"""Exercise the production C TCP loop with synthetic read-only responses."""
import argparse
import concurrent.futures
import json
import os
import socket
import subprocess
import time
from pathlib import Path

def payload(address,n):
    return bytes(((address>>(8*(i%8)))+i*31+7)&255 for i in range(n)).hex().upper().encode()+b"\n"

def command(address,n):
    return f"peekMain 0x{address:016X} {n}\r\n".encode()

def connect(port):
    s=socket.create_connection(("127.0.0.1",port),timeout=10)
    s.setsockopt(socket.IPPROTO_TCP,socket.TCP_NODELAY,1)
    return s

def query(port,address):
    with connect(port) as s,s.makefile("rb") as reader:
        s.sendall(command(address,16))
        assert reader.readline()==payload(address,16)

def closed(s):
    try:
        assert s.recv(1)==b"", "connection should close"
    except ConnectionResetError:
        pass

def faults(port):
    # An incomplete line must not prevent an unrelated peer from finishing.
    with connect(port) as slow:
        slow.sendall(b"peekMain 0x")
        start=time.monotonic()
        query(port,0x123456789abc)
        elapsed=time.monotonic()-start
        assert elapsed<4, "partial client blocked peer"
        closed(slow)  # real five-second no-progress timeout
    # Malformed and over-limit frames are rejected without a response.
    for bad in (b"peekMain\x00bad\n",b"X"*22016+b"\n"):
        with connect(port) as s:
            s.sendall(bad)
            closed(s)
        query(port,0x123456789abd)
    # Reconnect after incomplete EOF; old tail must not leak.
    for i in range(32):
        with connect(port) as s:
            s.sendall(b"peekMain 0x")
        query(port,0x900000000000+i)
    # Fill all 16 slots with valid connected clients, then reject an extra.
    clients=[]
    try:
        for i in range(16):
            s=connect(port);clients.append(s)
            s.sendall(command(0x200000000000+i,8))
            with s.makefile("rb") as f: assert f.readline()==payload(0x200000000000+i,8)
        with connect(port) as extra:
            closed(extra)
    finally:
        for s in clients:s.close()
    query(port,0x998877665544)
    return {"partial_peer_ms":elapsed*1000,"partial_timeout":True,"malformed":True,"oversize":True,"reconnects":32,"capacity":16}

def worker(port,client,count,batch):
    # Deterministic unique address per worker and command; mixed LF/CRLF,
    # split writes and pipelined bursts. No command can be counted before
    # its exact response is consumed.
    start=time.monotonic()
    with connect(port) as s,s.makefile("rb") as reader:
        for first in range(0,count,batch):
            expected=[];frames=[]
            for j in range(first,min(first+batch,count)):
                addr=((client+1)<<48)|j
                n=4096 if j%997==0 else 256 if j%17==0 else 8
                frame=command(addr,n)
                if j%2:frame=frame.replace(b"\r\n",b"\n")
                frames.append(frame);expected.append(payload(addr,n))
            wire=b"".join(frames)
            if first%1024==0:
                s.sendall(wire[:7]);s.sendall(wire[7:])
            else:s.sendall(wire)
            for item in expected:
                assert reader.readline()==item, f"client {client} response mismatch"
    return {"client":client,"verified":count,"elapsed_seconds":time.monotonic()-start}

def main():
    p=argparse.ArgumentParser()
    p.add_argument("service");p.add_argument("--commands",type=int,default=1000000)
    p.add_argument("--clients",type=int,default=8);p.add_argument("--output",type=Path,required=True)
    a=p.parse_args()
    assert 1<=a.clients<=16 and a.commands>=a.clients
    with subprocess.Popen([a.service,"stress-fast","1"],stdout=subprocess.PIPE,text=True) as proc:
        try:
            line=proc.stdout.readline()
            assert line.startswith("PORT "),line
            port=int(line.split()[1])
            f=faults(port)
            start=time.monotonic()
            counts=[a.commands//a.clients+(i<a.commands%a.clients) for i in range(a.clients)]
            with concurrent.futures.ThreadPoolExecutor(max_workers=a.clients) as pool:
                jobs=[pool.submit(worker,port,i,n,32) for i,n in enumerate(counts)]
                rows=[j.result() for j in jobs]
            elapsed=time.monotonic()-start
            query(port,0x123456789abc)
            assert proc.poll() is None and sum(x["verified"] for x in rows)==a.commands
            report={"schema":1,"environment":"host_production_legacy_tcp_loop_synthetic_memory",
                    "hardware_verified":False,"mode":"wifi-event-fast","commands_verified":a.commands,
                    "clients":a.clients,"elapsed_seconds":elapsed,"commands_per_second":a.commands/elapsed,
                    "workers":rows,"faults":f,"post_stress_probe":True}
            a.output.write_text(json.dumps(report,indent=2)+"\n")
            print(json.dumps(report,indent=2))
        finally:
            proc.kill();proc.wait()
if __name__=="__main__":main()
