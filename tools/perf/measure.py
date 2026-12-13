"""Samaia performance protocol (spec 13.2): runs each scenario against a build and prints a Markdown table.

Usage:  python -I tools/perf/measure.py <Samaia.exe> <long audio file> [warmup_s] [measure_s] [scenario ids, e.g. 1,8a]
Settings are patched in %LOCALAPPDATA%\\Samaia\\samaia.db between runs (the app must not be running), and restored at the end.
Only the standard library is used: CPU and memory come from GetProcessTimes / GetProcessMemoryInfo via ctypes.
"""
import contextlib, ctypes, ctypes.wintypes as wt, json, os, sqlite3, subprocess, sys, time

DB = os.path.expandvars(r"%LOCALAPPDATA%\Samaia\samaia.db")
k32, u32, psapi = ctypes.windll.kernel32, ctypes.windll.user32, ctypes.windll.psapi
PROCESS_QUERY = 0x1000 | 0x0010  # QUERY_LIMITED_INFORMATION | VM_READ


class PMC(ctypes.Structure):
    _fields_ = [("cb", wt.DWORD), ("PageFaultCount", wt.DWORD)] + [(n, ctypes.c_size_t) for n in (
        "PeakWorkingSetSize", "WorkingSetSize", "QuotaPeakPagedPoolUsage", "QuotaPagedPoolUsage",
        "QuotaPeakNonPagedPoolUsage", "QuotaNonPagedPoolUsage", "PagefileUsage", "PeakPagefileUsage", "PrivateUsage")]


def sample(h):
    c, e, kt, ut = (wt.FILETIME() for _ in range(4))
    k32.GetProcessTimes(h, ctypes.byref(c), ctypes.byref(e), ctypes.byref(kt), ctypes.byref(ut))
    cpu = ((kt.dwHighDateTime << 32 | kt.dwLowDateTime) + (ut.dwHighDateTime << 32 | ut.dwLowDateTime)) / 1e7
    pmc = PMC(); pmc.cb = ctypes.sizeof(PMC)
    psapi.GetProcessMemoryInfo(h, ctypes.byref(pmc), pmc.cb)
    return cpu, pmc.PrivateUsage / 1048576, pmc.WorkingSetSize / 1048576


def main_window(pid):
    found = []
    @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def cb(hwnd, _):
        p = wt.DWORD(); u32.GetWindowThreadProcessId(hwnd, ctypes.byref(p))
        if p.value == pid and u32.GetWindowTextLengthW(hwnd) > 0 and u32.IsWindowVisible(hwnd): found.append(hwnd)
        return True
    u32.EnumWindows(cb, 0)
    return found[0] if found else None


@contextlib.contextmanager
def db():
    """Commits and CLOSES: sqlite3's own `with` only commits, and an open handle blocks Samaia's DB recovery."""
    c = sqlite3.connect(DB)
    try:
        with c: yield c
    finally:
        c.close()


def patch(base, **changes):
    s = dict(base); s.update(changes)
    with db() as c:
        c.execute("UPDATE settings SET value=? WHERE key='app'", (json.dumps(s),))


SCENARIOS = [  # name, settings, play?, minimize?
    ("1 Idle, visible (nothing loaded)", {}, False, False),
    ("2 Idle, minimized", {}, False, True),
    ("3 Playback, effects off", dict(StarfieldEnabled=False, CoverBlendEnabled=False, AmbientGlowEnabled=False), True, False),
    ("4 Playback, Starfield only", dict(StarfieldEnabled=True, CoverBlendEnabled=False, AmbientGlowEnabled=False), True, False),
    ("5 Playback, Glow only", dict(StarfieldEnabled=False, CoverBlendEnabled=False, AmbientGlowEnabled=True), True, False),
    ("5b Playback, all effects (default)", {}, True, False),
    ("5c Playback, all effects, Low-power 30 FPS", dict(LowPowerRendering=True), True, False),
    ("5d Playback, minimized", {}, True, True),
    ("8a Mini-player, playing", dict(Mode="Mini"), True, False),
    ("8b Pill, playing", dict(Mode="Pill"), True, False),
]


def run(exe, audio, warmup, measure, only=None):
    with db() as c:
        original = c.execute("SELECT value FROM settings WHERE key='app'").fetchone()[0]
    base = json.loads(original)
    base.update(Mode="Full", AutoResumePlaybackOnStart=False, LowPowerRendering=False, StarfieldEnabled=True,
                CoverBlendEnabled=True, AmbientGlowEnabled=True, LyricsOverlayEnabled=False, MinimizeToTray=False)
    rows = []
    try:
        for name, changes, play, minimize in SCENARIOS:
            if only and name.split()[0] not in only: continue
            patch(base, **changes)
            with db() as c:  # start from an empty queue so "idle" really is idle
                c.execute("DELETE FROM queue_items")
            proc = subprocess.Popen([exe] + ([audio] if play else []))
            time.sleep(3)
            if minimize and (hwnd := main_window(proc.pid)): u32.ShowWindow(hwnd, 6)  # SW_MINIMIZE
            time.sleep(warmup - 3)
            h = k32.OpenProcess(PROCESS_QUERY, False, proc.pid)
            first = prev = sample(h); peak = 0.0; priv, ws = [], []
            for _ in range(measure):
                time.sleep(1)
                cur = sample(h)
                peak = max(peak, (cur[0] - prev[0]) * 100 / os.cpu_count())
                priv.append(cur[1]); ws.append(cur[2]); prev = cur
            avg = (prev[0] - first[0]) * 100 / os.cpu_count() / measure
            k32.CloseHandle(h)
            subprocess.run(["taskkill", "/PID", str(proc.pid)], capture_output=True)  # graceful close (WM_CLOSE)
            try: proc.wait(15)
            except subprocess.TimeoutExpired: proc.kill()
            time.sleep(2)
            rows.append((name, sum(priv) / len(priv), max(priv), sum(ws) / len(ws), avg, peak))
            print(f"{name}: private {rows[-1][1]:.1f} MB, ws {rows[-1][3]:.1f} MB, cpu avg {avg:.2f}% peak {peak:.2f}%", flush=True)
    finally:
        with db() as c:
            c.execute("UPDATE settings SET value=? WHERE key='app'", (original,))
    print("\n| Scenario | Private bytes avg (max) | Working set avg | CPU avg | CPU peak (1 s) |\n|---|---|---|---|---|")
    for n, p, pm, w, a, pk in rows:
        print(f"| {n} | {p:.1f} MB ({pm:.1f}) | {w:.1f} MB | {a:.2f} % | {pk:.2f} % |")


if __name__ == "__main__":
    run(sys.argv[1], sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 15, int(sys.argv[4]) if len(sys.argv) > 4 else 45,
        sys.argv[5].split(",") if len(sys.argv) > 5 else None)
