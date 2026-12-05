using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using Padvane.Core;

namespace Padvane.App;

/// <summary>
/// Windows doesn't let a normal program click or type into windows that run as administrator (Task Manager,
/// installers, some settings). The fix is to run with admin rights. To avoid a Windows prompt at every start,
/// a scheduled task with "highest privileges" is made once (one prompt) and started whenever the app launches.
/// </summary>
internal static class AdminRights
{
    const string TaskName = "Padvane";
    static string ShowFlag => Path.Combine(Paths.DataDir, "show_on_start");

    public static bool Elevated => Environment.IsPrivilegedProcess;

    /// <summary>
    /// Admin mode is only allowed for a copy installed in Program Files. The task starts this exe with admin rights
    /// at every sign-in, so the exe must sit where normal programs can't replace it - otherwise any program could
    /// swap it and get admin rights for free. Development builds are exempt.
    /// </summary>
    public static bool SafeLocation
    {
        get
        {
            if (Packaged.IsPackaged)
                return false;   // Store apps can't run with admin rights
#if DEBUG
            return true;
#else
            string dir = Path.GetFullPath(AppContext.BaseDirectory);
            return new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(Environment.GetFolderPath)
                .Where(p => p.Length > 0)
                .Any(p => dir.StartsWith(Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
#endif
        }
    }

    static int Schtasks(params string[] args)
    {
        var psi = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi);
            if (p is null)
                return -1;
            p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            return p.WaitForExit(20000) ? p.ExitCode : -1;
        }
        catch (Win32Exception)
        {
            return -1;
        }
    }

    public static bool TaskExists() => Schtasks("/Query", "/TN", TaskName) == 0;

    /// <summary>
    /// The admin task exists and starts this very exe. A task left by a copy elsewhere (an old folder, a
    /// development build) doesn't count: starting it would run that other copy with admin rights.
    /// </summary>
    public static bool TaskStartsThisExe()
    {
        if (Environment.ProcessPath is not { } exe)
            return false;
        var psi = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "/Query", "/TN", TaskName, "/XML" })
            psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi);
            if (p is null)
                return false;
            var xml = p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(20000) || p.ExitCode != 0)
                return false;
            var command = System.Xml.Linq.XDocument.Parse(xml.Result).Descendants().FirstOrDefault(e => e.Name.LocalName == "Command")?.Value;
            return command is not null && string.Equals(Path.GetFullPath(command.Trim('"')), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is Win32Exception or System.Xml.XmlException or ArgumentException or IOException)
        {
            return false;
        }
    }

    /// <summary>Runs a program with admin rights (Windows asks first). Its exit code, or null if the person said no.</summary>
    static int? RunElevated(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            if (p is null)
                return 0;
            return p.WaitForExit(60000) ? p.ExitCode : -1;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)   // the Windows prompt was cancelled
        {
            return null;
        }
        catch (Win32Exception)
        {
            return -1;
        }
    }

    static string Xml(string s) => SecurityElement.Escape(s) ?? "";

    static string TaskXml()
    {
        string user = WindowsIdentity.GetCurrent().Name;
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("unknown program path");
        // no time limit, runs on battery, normal priority: the defaults of schtasks would stop it after 3 days
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Starts Padvane with admin rights so it can control every window.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{Xml(user)}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{Xml(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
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
                  <Command>{Xml(exe)}</Command>
                  <Arguments>--from-task</Arguments>
                  <WorkingDirectory>{Xml(AppContext.BaseDirectory)}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    /// <summary>Makes the task (one Windows prompt). True when it worked, null if the prompt was declined.</summary>
    public static bool? CreateTask()
    {
        if (!SafeLocation)
        {
            Log.Info("admin task refused: not installed in Program Files");
            return false;
        }
        string path = Path.Combine(Path.GetTempPath(), $"Padvane-task-{Environment.ProcessId}.xml");
        try
        {
            File.WriteAllText(path, TaskXml(), Encoding.Unicode);
            int? code = RunElevated("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{path}\" /F");
            return code is null ? null : code == 0 && TaskExists();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Info($"couldn't prepare the admin task: {e.Message}");
            return false;
        }
        finally
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public static bool? DeleteTask()
    {
        if (!TaskExists())
            return true;
        if (Elevated)
            return Schtasks("/Delete", "/TN", TaskName, "/F") == 0;
        int? code = RunElevated("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F");
        return code is null ? null : !TaskExists();
    }

    /// <summary>Starts the app through the task: admin rights, no prompt. True if it started.</summary>
    public static bool StartTask(bool show)
    {
        if (show)
            RequestShow();
        return Schtasks("/Run", "/TN", TaskName) == 0;
    }

    /// <summary>Starts a copy without admin rights, even from a copy that has them (Explorer starts it for us).</summary>
    public static void StartNormal()
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Environment.ProcessPath}\"") { UseShellExecute = false })?.Dispose(); }
        catch (Win32Exception e) { Log.Info($"couldn't restart: {e.Message}"); }
    }

    static void RequestShow()
    {
        try
        {
            Directory.CreateDirectory(Paths.DataDir);
            File.WriteAllText(ShowFlag, DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>True if a launcher asked, within the last minute, for the window to open.</summary>
    public static bool TakeShowRequest()
    {
        try
        {
            if (!File.Exists(ShowFlag))
                return false;
            bool fresh = long.TryParse(File.ReadAllText(ShowFlag), out long t) && DateTime.UtcNow.Ticks - t < TimeSpan.TicksPerMinute;
            File.Delete(ShowFlag);
            return fresh;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
