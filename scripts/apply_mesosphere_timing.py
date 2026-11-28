#!/usr/bin/env python3
"""Generate opt-in source overlay against an exact clean Atmosphere checkout."""
import argparse
import hashlib
import json
import subprocess
from pathlib import Path

PIN="3e8915011e1de89f595462d929c1cc3294470896"
ROOT=Path("libraries/libmesosphere")
INC=ROOT/"include/mesosphere"
SRC=ROOT/"source"
FLAG="DHL_KERNEL_TIMING"
CONFIG="#include <mesosphere/dhl_build_profile.hpp>"
HERE=Path(__file__).resolve().parent
RESEARCH=HERE.parent/"benchmarks/native/debug_lifecycle"

def replace(text, old, new, count=1):
    if text.count(old)!=count:raise ValueError(f"anchor count {text.count(old)} != {count}: {old}")
    return text.replace(old,new)
def guarded(on, off=""):
    return "#if defined("+FLAG+")\n"+on+"\n"+("#else\n"+off+"\n" if off else "")+"#endif"
def line(text, old, on):
    return replace(text,old,guarded(on,old))
def in_region(text, begin,end,fn):
    i=text.index(begin);j=text.index(end,i+len(begin))
    return text[:i]+fn(text[i:j])+text[j:]
def header(text):
    # Forward declaration does not pull in kernel headers or change disabled ABI.
    return replace(text,"namespace ams::kern {",CONFIG+"\n\nnamespace ams::kern {\n"+guarded("    namespace dhl_probe { struct Profile; }"))
def cpp(text):
    return replace(text,"#include <mesosphere.hpp>","#include <mesosphere.hpp>\n"+CONFIG+"\n"+guarded("#include <mesosphere/dhl_probe.hpp>"))
def signature(text,old):
    return line(text,old,old.replace(");",", dhl_probe::Profile *profile = nullptr);") if old.endswith(");") else old.replace(") {",", dhl_probe::Profile *profile) {"))
def call_line(text,old,expr,stage,bytes_="0",kind="ResultCall"):
    return line(text,old,old.replace(expr,f"dhl_probe::{kind}(profile, dhl_probe::Stage::{stage}, {bytes_}, [&]() {{ return {expr}; }})"))
def debug_read(t):
    t=signature(t,"    Result KDebugBase::ReadMemory(KProcessAddress buffer, KProcessAddress address, size_t size) {")
    old="        KScopedLightLock lk(m_lock);"
    t=replace(t,old,guarded("        dhl_probe::LockTimer dhl_lock(profile, dhl_probe::Stage::DebugLock);")+"\n"+old+"\n"+guarded("        dhl_lock.Stop();"))
    old="        KProcess * const process = this->GetProcessUnsafe();"
    t=replace(t,old,old+"\n"+guarded("        if (profile) {\n            profile->matched = process->GetProgramId() == 0x430000000000D110ULL;\n            if (!profile->matched) profile = nullptr;\n        }"))
    old="            R_TRY(target_pt.QueryInfo(std::addressof(info), std::addressof(pi), cur_address));"
    t=call_line(t,old,"target_pt.QueryInfo(std::addressof(info), std::addressof(pi), cur_address)","QueryInfo")
    old="                R_TRY(target_pt.ReadDebugMemory(GetVoidPointer(buffer), cur_address, cur_size, this->IsForceDebugProd()));"
    t=line(t,old,old.replace("this->IsForceDebugProd())","this->IsForceDebugProd(), profile)"))
    # IO path is excluded from research: never publish a mixed request.
    old="                R_TRY(target_pt.ReadDebugIoMemory(GetVoidPointer(buffer), cur_address, cur_size, info.GetState()));"
    t=replace(t,old,guarded("                if (profile) profile->timing.invalid = true;")+"\n"+old)
    return t
def page_read(t):
    t=signature(t,"    Result KPageTableBase::ReadDebugMemory(void *buffer, KProcessAddress address, size_t size, bool force_debug_prod) {")
    old="        KScopedLightLock lk(m_general_lock);"
    t=replace(t,old,guarded("        dhl_probe::LockTimer dhl_page_lock(profile, dhl_probe::Stage::PageLock);")+"\n"+old+"\n"+guarded("        dhl_page_lock.Stop();"))
    expr="this->CheckMemoryStateContiguous(address, size, KMemoryState_None, KMemoryState_None, KMemoryPermission_NotMapped | KMemoryPermission_UserRead, KMemoryPermission_UserRead, KMemoryAttribute_None, KMemoryAttribute_None)"
    t=call_line(t,"        const bool can_read = R_SUCCEEDED("+expr+");",expr,"StateCheck")
    expr="this->CanReadWriteDebugMemory(address, size, force_debug_prod)"
    t=call_line(t,"            R_UNLESS("+expr+", svc::ResultInvalidCurrentMemory());",expr,"StateCheck",kind="BoolCall")
    for old,expr in [
        ("        bool traverse_valid = impl.BeginTraversal(std::addressof(next_entry), std::addressof(context), address);","impl.BeginTraversal(std::addressof(next_entry), std::addressof(context), address)"),
        ("            traverse_valid = impl.ContinueTraversal(std::addressof(next_entry), std::addressof(context));","impl.ContinueTraversal(std::addressof(next_entry), std::addressof(context))")]:
        t=call_line(t,old,expr,"Traversal",kind="BoolCall")
    for size in ("copy_size","cur_size"):
        expr=f"cpu::FlushDataCache(copy_src, {size})"
        t=call_line(t,"                MESOSPHERE_R_ABORT_UNLESS("+expr+");",expr,"ReadCache",size)
        expr=f"UserspaceAccess::CopyMemoryToUser{'Aligned32Bit' if size=='copy_size' else ''}(buffer, copy_src, {size})"
        t=call_line(t,"                R_UNLESS("+expr+", svc::ResultInvalidPointer());",expr,"ReadCopy",size,"BoolCall")
    return t

def debug_write(t):
    t=signature(t,"    Result KDebugBase::WriteMemory(KProcessAddress buffer, KProcessAddress address, size_t size) {")
    old="        KScopedLightLock lk(m_lock);"
    t=replace(t,old,guarded("        dhl_probe::LockTimer dhl_lock(profile, dhl_probe::Stage::DebugLock);")+"\n"+old+"\n"+guarded("        dhl_lock.Stop();"))
    old="        KProcess * const process = this->GetProcessUnsafe();"
    t=replace(t,old,old+"\n"+guarded("        if (profile) {\n            profile->matched = process->GetProgramId() == 0x430000000000D110ULL;\n            if (!profile->matched) profile = nullptr;\n        }"))
    old="            R_TRY(target_pt.QueryInfo(std::addressof(info), std::addressof(pi), cur_address));"
    t=call_line(t,old,"target_pt.QueryInfo(std::addressof(info), std::addressof(pi), cur_address)","QueryInfo")
    old="                R_TRY(target_pt.WriteDebugMemory(cur_address, GetVoidPointer(buffer), cur_size));"
    t=line(t,old,old.replace("cur_size)","cur_size, profile)"))
    old="                R_TRY(target_pt.WriteDebugIoMemory(cur_address, GetVoidPointer(buffer), cur_size, info.GetState()));"
    return replace(t,old,guarded("                if (profile) profile->timing.invalid = true;")+"\n"+old)

def page_write(t):
    t=signature(t,"    Result KPageTableBase::WriteDebugMemory(KProcessAddress address, const void *buffer, size_t size) {")
    old="        KScopedLightLock lk(m_general_lock);"
    t=replace(t,old,guarded("        dhl_probe::LockTimer dhl_page_lock(profile, dhl_probe::Stage::PageLock);")+"\n"+old+"\n"+guarded("        dhl_page_lock.Stop();"))
    expr="this->CheckMemoryStateContiguous(address, size, KMemoryState_None, KMemoryState_None, KMemoryPermission_NotMapped | KMemoryPermission_UserReadWrite, KMemoryPermission_UserReadWrite, KMemoryAttribute_None, KMemoryAttribute_None)"
    t=call_line(t,"        const bool can_write = R_SUCCEEDED("+expr+");",expr,"StateCheck")
    expr="this->CanReadWriteDebugMemory(address, size, false)"
    t=call_line(t,"            R_UNLESS("+expr+", svc::ResultInvalidCurrentMemory());",expr,"StateCheck",kind="BoolCall")
    for old,expr in [
        ("        bool traverse_valid = impl.BeginTraversal(std::addressof(next_entry), std::addressof(context), address);","impl.BeginTraversal(std::addressof(next_entry), std::addressof(context), address)"),
        ("            traverse_valid = impl.ContinueTraversal(std::addressof(next_entry), std::addressof(context));","impl.ContinueTraversal(std::addressof(next_entry), std::addressof(context))")]:
        t=call_line(t,old,expr,"Traversal",kind="BoolCall")
    for size in ("copy_size","cur_size"):
        expr=f"UserspaceAccess::CopyMemoryFromUser{'Aligned32Bit' if size=='copy_size' else ''}(GetVoidPointer(GetLinearMappedVirtualAddress(cur_addr)), buffer, {size})"
        t=call_line(t,"                R_UNLESS("+expr+", svc::ResultInvalidCurrentMemory());",expr,"WriteCopy",size,"BoolCall")
        expr=f"cpu::StoreDataCache(GetVoidPointer(GetLinearMappedVirtualAddress(cur_addr)), {size})"
        t=call_line(t,"                MESOSPHERE_R_ABORT_UNLESS("+expr+");",expr,"WriteCache",size)
    old="        cpu::InvalidateEntireInstructionCache();"
    return line(t,old,"        {\n            if (profile) {\n                ::dhl::Scope scope(profile->timing, dhl_probe::Stage::ICache);\n                cpu::InvalidateEntireInstructionCache();\n                scope.complete();\n            } else {\n                cpu::InvalidateEntireInstructionCache();\n            }\n        }")

def generate(root,profile="disabled"):
    if profile not in ("disabled","enabled"):
        raise ValueError("unknown build profile")
    if subprocess.check_output(["git","-C",str(root),"rev-parse","HEAD"],text=True).strip()!=PIN:
        raise ValueError("wrong upstream pin")
    if subprocess.check_output(["git","-C",str(root),"status","--porcelain"],text=True).strip():
        raise ValueError("checkout must be clean")
    files={}
    def update(path,fn):
        original=(root/path).read_text()
        result=fn(original)
        if result==original:raise ValueError(f"empty change {path}")
        files[path]=result
    update(INC/"kern_k_debug_base.hpp",lambda t:signature(signature(header(t),"            Result ReadMemory(KProcessAddress buffer, KProcessAddress address, size_t size);"),"            Result WriteMemory(KProcessAddress buffer, KProcessAddress address, size_t size);"))
    update(INC/"kern_k_page_table_base.hpp",lambda t:signature(signature(header(t),"            Result ReadDebugMemory(void *buffer, KProcessAddress address, size_t size, bool force_debug_prod);"),"            Result WriteDebugMemory(KProcessAddress address, const void *buffer, size_t size);"))
    def wrapper(t):
        # This header lives in the nested ARM64 namespace, unlike KPageTableBase.
        anchor="namespace ams::kern::arch::arm64 {"
        t=replace(t,anchor,CONFIG+"\n"+guarded("namespace ams::kern::dhl_probe { struct Profile; }")+"\n"+anchor)
        old="            Result ReadDebugMemory(void *buffer, KProcessAddress address, size_t size, bool force_debug_prod) {"
        t=line(t,old,old.replace(") {",", dhl_probe::Profile *profile = nullptr) {"))
        old="                R_RETURN(m_page_table.ReadDebugMemory(buffer, address, size, force_debug_prod));"
        t=line(t,old,old.replace("force_debug_prod)","force_debug_prod, profile)"))
        old="            Result WriteDebugMemory(KProcessAddress address, const void *buffer, size_t size) {"
        t=line(t,old,old.replace(") {",", dhl_probe::Profile *profile = nullptr) {"))
        old="                R_RETURN(m_page_table.WriteDebugMemory(address, buffer, size));"
        return line(t,old,old.replace("size)","size, profile)"))
    update(INC/"arch/arm64/kern_k_process_page_table.hpp",wrapper)
    update(SRC/"kern_k_debug_base.cpp",lambda t:in_region(in_region(cpp(t),"    Result KDebugBase::ReadMemory(","    Result KDebugBase::WriteMemory(",debug_read),"    Result KDebugBase::WriteMemory(","    Result KDebugBase::GetRunningThreadInfo(",debug_write))
    update(SRC/"kern_k_page_table_base.cpp",lambda t:in_region(in_region(cpp(t),"    Result KPageTableBase::ReadDebugMemory(","    Result KPageTableBase::WriteDebugMemory(",page_read),"    Result KPageTableBase::WriteDebugMemory(","    Result KPageTableBase::ReadIoMemoryImpl(",page_write))
    def svc(t):
        old="            R_TRY(debug->ReadMemory(buffer, address, size));"
        on="""            dhl_probe::Profile profile(GetCurrentProcess().GetProgramId() == 0x430000000000D111ULL);
            bool dhl_success = false;
            ON_SCOPE_EXIT { profile.Finish(dhl_success); };
            R_TRY(debug->ReadMemory(buffer, address, size, profile.timing.enabled ? &profile : nullptr));
            dhl_success = true;"""
        t=line(cpp(t),old,on)
        old="            R_TRY(debug->WriteMemory(buffer, address, size));"
        return line(t,old,on.replace("ReadMemory","WriteMemory").replace("0x430000000000D111ULL);","0x430000000000D111ULL, true);"))
    update(SRC/"svc/kern_svc_debug.cpp",svc)
    for dst,src in (("dhl_kernel_timing_core.hpp","kernel_timing_core.hpp"),("dhl_kernel_timing_collector.hpp","kernel_timing_collector.hpp"),("dhl_probe.hpp","mesosphere_probe.hpp")):
        files[INC/dst]=(RESEARCH/src).read_text().replace('"kernel_timing_core.hpp"','<mesosphere/dhl_kernel_timing_core.hpp>')
    # The generated header is authoritative, independent of recursive make variables.
    files[INC/"dhl_build_profile.hpp"]=(
        "// SPDX-License-Identifier: GPL-2.0-only\n#pragma once\n"
        "#if defined(DHL_KERNEL_TIMING)\n#error Select DHL profile via overlay generator, not compiler flags\n#endif\n"
        +("#define DHL_KERNEL_TIMING 1\n" if profile=="enabled" else "// DHL timing disabled by default.\n")
    )
    # All source anchors must succeed before any file is written.
    for path,content in files.items():(root/path).write_text(content)
    return {str(path):hashlib.sha256(content.encode()).hexdigest() for path,content in files.items()}

if __name__=="__main__":
    p=argparse.ArgumentParser();p.add_argument("checkout",type=Path)
    p.add_argument("--profile",choices=("disabled","enabled"),default="disabled");a=p.parse_args()
    print(json.dumps({"upstream":PIN,"default_enabled":False,"profile":a.profile,"changed_files":generate(a.checkout,a.profile)},indent=2))
