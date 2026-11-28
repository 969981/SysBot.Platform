#!/usr/bin/env python3
"""Static, pinned Mesosphere instrumentation-point inventory; no kernel modification."""
import hashlib
import json
import re
import subprocess
import sys
from pathlib import Path

PIN = "3e8915011e1de89f595462d929c1cc3294470896"
ROOT = "libraries/libmesosphere/"
DEBUG = ROOT + "source/kern_k_debug_base.cpp"
PAGE = ROOT + "source/kern_k_page_table_base.cpp"
ASM = ROOT + "source/arch/arm64/kern_userspace_memory_access_asm.s"
CPU = ROOT + "source/arch/arm64/kern_cpu.cpp"
SVC = ROOT + "source/svc/kern_svc_debug.cpp"
LOCK = ROOT + "source/kern_k_light_lock.cpp"
TIMER = ROOT + "include/mesosphere/arch/arm64/kern_k_hardware_timer.hpp"

# Use scoped function regions to avoid confusing unrelated cache/lock calls.
POINTS = [
    ("svc_read", SVC, "Result ReadDebugProcessMemory(", "Result WriteDebugProcessMemory(", "debug->ReadMemory(", 1),
    ("svc_write", SVC, "Result WriteDebugProcessMemory(", "Result SetHardwareBreakPoint(", "debug->WriteMemory(", 1),
    ("debug_read_lock", DEBUG, "Result KDebugBase::ReadMemory(", "Result KDebugBase::WriteMemory(", "KScopedLightLock lk(m_lock);", 1),
    ("debug_read_query", DEBUG, "Result KDebugBase::ReadMemory(", "Result KDebugBase::WriteMemory(", "target_pt.QueryInfo(", 1),
    ("debug_read_pages", DEBUG, "Result KDebugBase::ReadMemory(", "Result KDebugBase::WriteMemory(", "target_pt.ReadDebugMemory(", 1),
    ("debug_write_lock", DEBUG, "Result KDebugBase::WriteMemory(", None, "KScopedLightLock lk(m_lock);", 1),
    ("attach_exclusive", DEBUG, "Result KDebugBase::Attach(", None, "R_UNLESS(!target->IsAttachedToDebugger(), svc::ResultBusy());", 1),
    ("page_read_lock", PAGE, "Result KPageTableBase::ReadDebugMemory(", "Result KPageTableBase::WriteDebugMemory(", "KScopedLightLock lk(m_general_lock);", 1),
    ("page_read_check", PAGE, "Result KPageTableBase::ReadDebugMemory(", "Result KPageTableBase::WriteDebugMemory(", "CheckMemoryStateContiguous(", 1),
    ("page_read_traversal_start", PAGE, "Result KPageTableBase::ReadDebugMemory(", "Result KPageTableBase::WriteDebugMemory(", "impl.BeginTraversal(", 1),
    ("page_read_traversal_next", PAGE, "Result KPageTableBase::ReadDebugMemory(", "Result KPageTableBase::WriteDebugMemory(", "impl.ContinueTraversal(", 1),
    ("page_read_cache", PAGE, "Result KPageTableBase::ReadDebugMemory(", "Result KPageTableBase::WriteDebugMemory(", "cpu::FlushDataCache(", 2),
    ("page_read_copy_aligned", PAGE, "Result KPageTableBase::ReadDebugMemory(", "Result KPageTableBase::WriteDebugMemory(", "UserspaceAccess::CopyMemoryToUserAligned32Bit(", 1),
    ("page_read_copy_tail", PAGE, "Result KPageTableBase::ReadDebugMemory(", "Result KPageTableBase::WriteDebugMemory(", "UserspaceAccess::CopyMemoryToUser(", 1),
    ("page_write_lock", PAGE, "Result KPageTableBase::WriteDebugMemory(", None, "KScopedLightLock lk(m_general_lock);", 1),
    ("page_write_cache", PAGE, "Result KPageTableBase::WriteDebugMemory(", None, "cpu::StoreDataCache(", 2),
    ("page_write_copy_aligned", PAGE, "Result KPageTableBase::WriteDebugMemory(", None, "UserspaceAccess::CopyMemoryFromUserAligned32Bit(", 1),
    ("page_write_copy_tail", PAGE, "Result KPageTableBase::WriteDebugMemory(", None, "UserspaceAccess::CopyMemoryFromUser(", 1),
    ("page_write_icache", PAGE, "Result KPageTableBase::WriteDebugMemory(", None, "cpu::InvalidateEntireInstructionCache();", 1),
    ("cache_flush_loop", ASM, "/* ams::kern::arch::arm64::UserspaceAccess::Impl::FlushDataCache(", None, "dc      civac, x0", 1),
    ("cache_store_loop", ASM, "/* ams::kern::arch::arm64::UserspaceAccess::Impl::StoreDataCache(", "/* ams::kern::arch::arm64::UserspaceAccess::Impl::FlushDataCache(", "dc      cvac, x0", 1),
    ("flush_barrier", CPU, "ALWAYS_INLINE Result FlushDataCacheRange(", None, "DataSynchronizationBarrier();", 1),
    ("lock_wait", LOCK, "bool KLightLock::LockSlowPath(", "void KLightLock::UnlockSlowPath(", "cur_thread->BeginWait(", 1),
    ("kernel_tick", TIMER, "static s64 GetTick()", None, "return GetCount();", 1),
]

def region(text, start, end):
    i = text.index(start)
    if end:
        j = text.index(end, i + len(start))
    else:
        # Function ends at a closing brace of the same indentation; assembly uses ret.
        line_start = text.rfind("\n", 0, i) + 1
        indent = re.match(r" *", text[line_start:]).group()
        if start.startswith("/*"):
            m = re.search(r"(?m)^/\* ams::", text[i+len(start):])
            j = i+len(start)+m.start() if m else len(text)
        else:
            m = re.search(r"(?m)^"+re.escape(indent)+r"\}", text[i:])
            if not m:
                raise ValueError(f"Cannot identify end of {start}")
            j = i+m.end()
    return i, text[i:j]

def main():
    root = Path(sys.argv[1])
    head = subprocess.check_output(["git","-C",str(root),"rev-parse","HEAD"], text=True).strip()
    if head != PIN:
        raise ValueError("Atmosphere commit mismatch")
    files = {}
    points = []
    for name, path, start, end, needle, count in POINTS:
        raw = (root/path).read_bytes()
        files[path] = hashlib.sha256(raw).hexdigest()
        text = raw.decode()
        offset, body = region(text,start,end)
        matches = list(re.finditer(re.escape(needle),body))
        if len(matches) != count:
            raise ValueError(f"{name}: expected {count} anchors, got {len(matches)}")
        points.append({"id":name,"path":path,"lines":[text.count("\n",0,offset+m.start())+1 for m in matches]})
    print(json.dumps({"schema":"mesosphere-static-audit-v1","commit":PIN,"hardware_verified":False,
                      "measured_ticks":None,"files_sha256":files,"points":points},indent=2))
if __name__ == "__main__":
    main()
