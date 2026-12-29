"""Runs a command and prints its exit code, wall time, processor time and peak working set (Windows). The processor time moves less with what else the machine does.

usage: measure.py LABEL -- COMMAND...
"""
import ctypes
import subprocess
import sys
import time
from ctypes import wintypes


class Counters(ctypes.Structure):
    _fields_ = [("cb", wintypes.DWORD), ("PageFaultCount", wintypes.DWORD)] + [
        (n, ctypes.c_size_t) for n in ("PeakWorkingSetSize", "WorkingSetSize", "QuotaPeakPagedPoolUsage", "QuotaPagedPoolUsage",
                                       "QuotaPeakNonPagedPoolUsage", "QuotaNonPagedPoolUsage", "PagefileUsage", "PeakPagefileUsage")]


label, command = sys.argv[1], sys.argv[sys.argv.index("--") + 1:]
start = time.monotonic()
process = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
out = process.communicate()[0].decode("utf-8", "replace")
wall = time.monotonic() - start
counters = Counters()
counters.cb = ctypes.sizeof(counters)
get = ctypes.windll.psapi.GetProcessMemoryInfo
get.argtypes = [wintypes.HANDLE, ctypes.POINTER(Counters), wintypes.DWORD]
get(int(process._handle), ctypes.byref(counters), counters.cb)
times = [wintypes.FILETIME() for _ in range(4)]
ctypes.windll.kernel32.GetProcessTimes(wintypes.HANDLE(int(process._handle)), *map(ctypes.byref, times))
cpu = sum((t.dwHighDateTime << 32) + t.dwLowDateTime for t in times[2:]) / 1e7
lines = [l for l in out.strip().splitlines() if l.strip()]
print(f"{label}: exit {process.returncode}, {wall:.1f} s ({cpu:.1f} s of processor), peak {counters.PeakWorkingSetSize / 1e6:.0f} MB")
for line in lines[-3:]:
    print("    " + line[:230].encode("ascii", "replace").decode())
