"""Windows integration: start with Windows, admin rights, other running programs."""
import ctypes
import os
import subprocess
import sys
import tempfile
import time
import winreg
from ctypes import wintypes
from pathlib import Path

from . import APP_ID, APP_NAME, BASE_DIR, DATA_DIR, SCRIPT

RUN_KEY = r"Software\Microsoft\Windows\CurrentVersion\Run"
TASK_NAME = APP_ID                      # scheduled task that starts the app with admin rights
SHOW_FLAG = DATA_DIR / "show_on_start"  # tells an instance started by the task to open its window
_NO_WINDOW = 0x08000000                 # CREATE_NO_WINDOW


def pythonw():
    pyw = Path(sys.executable).with_name("pythonw.exe")
    return pyw if pyw.exists() else Path(sys.executable)


# ---------------- start with Windows (normal rights) ----------------
def startup_command():
    return f'"{pythonw()}" "{SCRIPT}" --minimized'


def get_startup():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY) as k:
            winreg.QueryValueEx(k, APP_ID)
            return True
    except OSError:
        return False


def set_startup(on):
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY, 0, winreg.KEY_SET_VALUE) as k:
        if on:
            winreg.SetValueEx(k, APP_ID, 0, winreg.REG_SZ, startup_command())
        else:
            try:
                winreg.DeleteValue(k, APP_ID)
            except FileNotFoundError:
                pass


# ---------------- admin rights ----------------
# Windows doesn't let a normal program click or type into windows that run as administrator
# (Task Manager, installers, some settings). The fix is to run elevated. To avoid a UAC prompt on
# every start, a scheduled task with "highest privileges" is created once (one prompt) and then
# started whenever the app launches.

def is_elevated():
    try:
        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return False


class SHELLEXECUTEINFOW(ctypes.Structure):
    _fields_ = [("cbSize", wintypes.DWORD), ("fMask", ctypes.c_ulong), ("hwnd", wintypes.HWND),
                ("lpVerb", wintypes.LPCWSTR), ("lpFile", wintypes.LPCWSTR), ("lpParameters", wintypes.LPCWSTR),
                ("lpDirectory", wintypes.LPCWSTR), ("nShow", ctypes.c_int), ("hInstApp", wintypes.HINSTANCE),
                ("lpIDList", ctypes.c_void_p), ("lpClass", wintypes.LPCWSTR), ("hkeyClass", wintypes.HKEY),
                ("dwHotKey", wintypes.DWORD), ("hIconOrMonitor", wintypes.HANDLE), ("hProcess", wintypes.HANDLE)]


def run_elevated(exe, params, wait=True):
    """Run a program with admin rights (UAC prompt). Returns its exit code, or None if declined."""
    info = SHELLEXECUTEINFOW(cbSize=ctypes.sizeof(SHELLEXECUTEINFOW), fMask=0x40,  # NOCLOSEPROCESS
                             lpVerb="runas", lpFile=str(exe), lpParameters=params, nShow=0)
    if not ctypes.windll.shell32.ShellExecuteExW(ctypes.byref(info)):
        return None   # cancelled at the UAC prompt (or not allowed)
    if not wait or not info.hProcess:
        return 0
    k32 = ctypes.windll.kernel32
    k32.WaitForSingleObject(info.hProcess, 60000)
    code = wintypes.DWORD()
    k32.GetExitCodeProcess(info.hProcess, ctypes.byref(code))
    k32.CloseHandle(info.hProcess)
    return code.value


def _schtasks(*args):
    try:
        r = subprocess.run(["schtasks.exe", *args], capture_output=True, creationflags=_NO_WINDOW, timeout=20)
        return r.returncode
    except (OSError, subprocess.SubprocessError):
        return -1


def task_exists():
    return _schtasks("/Query", "/TN", TASK_NAME) == 0


def _xml(s):
    return str(s).replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace('"', "&quot;")


def task_xml():
    user = f"{os.environ.get('USERDOMAIN', '')}\\{os.environ.get('USERNAME', '')}".lstrip("\\")
    # no time limit, runs on battery, normal priority - schtasks' defaults would stop it after 3 days
    return f"""<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Starts {_xml(APP_NAME)} with admin rights so it can control every window.</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{_xml(user)}</UserId></LogonTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>{_xml(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{_xml(pythonw())}</Command>
      <Arguments>"{_xml(SCRIPT)}" --from-task</Arguments>
      <WorkingDirectory>{_xml(BASE_DIR)}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
"""


def create_admin_task():
    """Create the task (one UAC prompt). True on success, None if the prompt was declined."""
    path = Path(tempfile.gettempdir()) / f"{APP_ID}-task.xml"
    path.write_text(task_xml(), encoding="utf-16")
    try:
        code = run_elevated("schtasks.exe", f'/Create /TN "{TASK_NAME}" /XML "{path}" /F')
    finally:
        try:
            path.unlink()
        except OSError:
            pass
    if code is None:
        return None
    return code == 0 and task_exists()


def delete_admin_task():
    if not task_exists():
        return True
    if is_elevated():
        return _schtasks("/Delete", "/TN", TASK_NAME, "/F") == 0
    code = run_elevated("schtasks.exe", f'/Delete /TN "{TASK_NAME}" /F')
    if code is None:
        return None
    return not task_exists()


def start_admin_task(show=True):
    """Start the app through the task (admin rights, no prompt). True if it was started."""
    if show:
        request_show()
    return _schtasks("/Run", "/TN", TASK_NAME) == 0


def request_show():
    try:
        DATA_DIR.mkdir(parents=True, exist_ok=True)
        SHOW_FLAG.write_text(str(time.time()), encoding="utf-8")
    except OSError:
        pass


def take_show_request():
    """True if a launcher asked (within the last minute) for the window to open."""
    try:
        t = float(SHOW_FLAG.read_text(encoding="utf-8"))
        SHOW_FLAG.unlink()
        return time.time() - t < 60
    except (OSError, ValueError):
        return False


def process_is_elevated(pid):
    """True / False for another process, None if it can't be told."""
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    adv = ctypes.WinDLL("advapi32", use_last_error=True)
    k32.OpenProcess.restype = wintypes.HANDLE
    h = k32.OpenProcess(0x1000, False, pid)   # PROCESS_QUERY_LIMITED_INFORMATION
    if not h:
        return None
    try:
        tok = wintypes.HANDLE()
        if not adv.OpenProcessToken(wintypes.HANDLE(h), 0x0008, ctypes.byref(tok)):   # TOKEN_QUERY
            return ctypes.get_last_error() == 5   # access denied: it runs with higher rights than us
        try:
            val, size = wintypes.DWORD(), wintypes.DWORD()
            if adv.GetTokenInformation(tok, 20, ctypes.byref(val), 4, ctypes.byref(size)):   # TokenElevation
                return bool(val.value)
            return None
        finally:
            k32.CloseHandle(tok)
    finally:
        k32.CloseHandle(wintypes.HANDLE(h))


# ---------------- other programs ----------------
class PROCESSENTRY32W(ctypes.Structure):
    _fields_ = [("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD), ("th32ProcessID", wintypes.DWORD),
                ("th32DefaultHeapID", ctypes.c_size_t), ("th32ModuleID", wintypes.DWORD),
                ("cntThreads", wintypes.DWORD), ("th32ParentProcessID", wintypes.DWORD),
                ("pcPriClassBase", ctypes.c_long), ("dwFlags", wintypes.DWORD), ("szExeFile", ctypes.c_wchar * 260)]


def running_exes():
    """Lower-case names of all running programs."""
    k32 = ctypes.windll.kernel32
    k32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    snap = k32.CreateToolhelp32Snapshot(0x2, 0)   # TH32CS_SNAPPROCESS
    names = set()
    if not snap or snap == wintypes.HANDLE(-1).value:
        return names
    try:
        e = PROCESSENTRY32W(dwSize=ctypes.sizeof(PROCESSENTRY32W))
        ok = k32.Process32FirstW(wintypes.HANDLE(snap), ctypes.byref(e))
        while ok:
            names.add(e.szExeFile.lower())
            ok = k32.Process32NextW(wintypes.HANDLE(snap), ctypes.byref(e))
    finally:
        k32.CloseHandle(wintypes.HANDLE(snap))
    return names


def steam_running(names=None):
    """Steam can turn the controller into a mouse too, which doubles every movement and click."""
    return "steam.exe" in (names if names is not None else running_exes())
