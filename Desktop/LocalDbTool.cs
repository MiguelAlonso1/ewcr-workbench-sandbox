using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Workbench;

/// <summary>
/// Runs SqlLocalDB.exe ("info" or "start" only) OUTSIDE the MSIX package container, so the instance it reads or starts is the
/// real per-user LocalDB instance that unpackaged apps and the sqllocaldb command line also see.
///
/// Packaged: a full-trust desktop app's child processes inherit the package's virtualized registry/file view and run
/// inside the container. CreateProcess accepts PROC_THREAD_ATTRIBUTE_DESKTOP_APP_POLICY; the flag
/// PROCESS_CREATION_DESKTOP_APP_BREAKAWAY_ENABLE_PROCESS_TREE (0x01) applies to the CHILDREN of the process being created, not
/// to that process itself. So the created process is cmd.exe (an inbox tool with no state of its own) with the flag set, and cmd
/// starts SqlLocalDB.exe, which therefore runs outside the container, as does the sqlservr.exe that SqlLocalDB.exe launches.
/// cmd /c returns the exit code of SqlLocalDB.exe and passes the redirected stdout/stderr handles through unchanged.
/// The Core resolver uses this class through ILocalDbTool.
/// </summary>
public sealed class LocalDbTool : ILocalDbTool
{
    static readonly Regex InstanceName = new(@"^[A-Za-z0-9_.\- ]{1,128}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    const int TimeoutSeconds = 30;
    const int MaxOutputChars = 64 * 1024;
    const int AppModelErrorNoPackage = 15700;

    readonly Lazy<string?> toolPath = new(Locate);

    public bool Available => OperatingSystem.IsWindows() && toolPath.Value is not null;

    public async Task<LocalDbToolResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
    {
        Validate(arguments);
        if (!OperatingSystem.IsWindows() || toolPath.Value is not { } exe)
            throw new InvalidOperationException("SqlLocalDB.exe is not installed.");
        token.ThrowIfCancellationRequested();
        var instance = arguments[1];
        var verb = arguments[0];
        return HasPackageIdentity()
            ? await Task.Run(() => RunOutsidePackage(exe, verb, instance, token), CancellationToken.None).ConfigureAwait(false)
            : await RunPlainAsync(exe, verb, instance, token).ConfigureAwait(false);
    }

    static void Validate(IReadOnlyList<string> arguments)
    {
        if (arguments is null || arguments.Count != 2)
            throw new ArgumentException("Expected exactly: info|start <instance>.", nameof(arguments));
        if (arguments[0] is not ("info" or "start"))
            throw new ArgumentException("Only 'info' and 'start' are allowed.", nameof(arguments));
        if (!InstanceName.IsMatch(arguments[1]))
            throw new ArgumentException("Invalid LocalDB instance name.", nameof(arguments));
    }

    // ---- unpackaged (portable / dev) ----

    static async Task<LocalDbToolResult> RunPlainAsync(string exe, string verb, string instance, CancellationToken token)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add(verb);
        psi.ArgumentList.Add(instance);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("SqlLocalDB.exe did not start.");
        process.StandardInput.Close();
        var stdout = Cap(process.StandardOutput.ReadToEndAsync());
        var stderr = Cap(process.StandardError.ReadToEndAsync());
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Only the SqlLocalDB.exe process we started; never its sqlservr.exe.
            try { process.Kill(entireProcessTree: false); } catch (InvalidOperationException) { }
            if (token.IsCancellationRequested) throw;
            throw new TimeoutException($"SqlLocalDB.exe did not finish within {TimeoutSeconds} s.");
        }
        return new LocalDbToolResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }

    static async Task<string> Cap(Task<string> read)
    {
        var text = await read.ConfigureAwait(false);
        return text.Length > MaxOutputChars ? text[..MaxOutputChars] : text;
    }

    // ---- packaged: CreateProcessW with DESKTOP_APP_POLICY ----

    static LocalDbToolResult RunOutsidePackage(string exe, string verb, string instance, CancellationToken token)
    {
        if (exe.IndexOfAny(['"', '%', '^', '\r', '\n']) >= 0)
            throw new InvalidOperationException("SqlLocalDB.exe path contains characters that cannot be passed safely through cmd.exe.");
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var cmd = Path.Combine(system, "cmd.exe");
        // /s strips exactly the outer quote pair. verb is whitelisted; instance matches [A-Za-z0-9_.\- ]; both are quoted.
        var commandLine = new StringBuilder($"\"{cmd}\" /d /s /c \"\"{exe}\" {verb} \"{instance}\"\"");

        SafeFileHandle? outRead = null, outWrite = null, errRead = null, errWrite = null, nul = null;
        IntPtr attrList = IntPtr.Zero, handleArray = IntPtr.Zero, policy = IntPtr.Zero;
        var attrListInitialized = false;
        var pi = new Native.PROCESS_INFORMATION();
        try
        {
            var sa = new Native.SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<Native.SECURITY_ATTRIBUTES>(), bInheritHandle = true };
            if (!Native.CreatePipe(out outRead, out outWrite, ref sa, 0)) throw Fail("CreatePipe");
            if (!Native.CreatePipe(out errRead, out errWrite, ref sa, 0)) throw Fail("CreatePipe");
            // The parent's read ends must not be inherited.
            if (!Native.SetHandleInformation(outRead, Native.HANDLE_FLAG_INHERIT, 0)) throw Fail("SetHandleInformation");
            if (!Native.SetHandleInformation(errRead, Native.HANDLE_FLAG_INHERIT, 0)) throw Fail("SetHandleInformation");
            nul = Native.CreateFileW("NUL", Native.GENERIC_READ, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, ref sa, Native.OPEN_EXISTING, 0, IntPtr.Zero);
            if (nul.IsInvalid) throw Fail("CreateFile(NUL)");

            // Attribute list: handle list (only these three handles are inherited) + desktop app policy.
            var size = IntPtr.Zero;
            Native.InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref size); // fails by design, returns the needed size
            attrList = Marshal.AllocHGlobal(size);
            if (!Native.InitializeProcThreadAttributeList(attrList, 2, 0, ref size)) throw Fail("InitializeProcThreadAttributeList");
            attrListInitialized = true;

            handleArray = Marshal.AllocHGlobal(IntPtr.Size * 3);
            Marshal.WriteIntPtr(handleArray, 0, nul.DangerousGetHandle());
            Marshal.WriteIntPtr(handleArray, IntPtr.Size, outWrite.DangerousGetHandle());
            Marshal.WriteIntPtr(handleArray, IntPtr.Size * 2, errWrite.DangerousGetHandle());
            if (!Native.UpdateProcThreadAttribute(attrList, 0, Native.PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handleArray, (IntPtr)(IntPtr.Size * 3), IntPtr.Zero, IntPtr.Zero))
                throw Fail("UpdateProcThreadAttribute(HANDLE_LIST)");

            policy = Marshal.AllocHGlobal(sizeof(uint));
            Marshal.WriteInt32(policy, (int)Native.PROCESS_CREATION_DESKTOP_APP_BREAKAWAY_ENABLE_PROCESS_TREE);
            if (!Native.UpdateProcThreadAttribute(attrList, 0, Native.PROC_THREAD_ATTRIBUTE_DESKTOP_APP_POLICY, policy, (IntPtr)sizeof(uint), IntPtr.Zero, IntPtr.Zero))
                throw Fail("UpdateProcThreadAttribute(DESKTOP_APP_POLICY)");

            var si = new Native.STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf<Native.STARTUPINFOEX>();
            si.StartupInfo.dwFlags = Native.STARTF_USESTDHANDLES;
            si.StartupInfo.hStdInput = nul.DangerousGetHandle();
            si.StartupInfo.hStdOutput = outWrite.DangerousGetHandle();
            si.StartupInfo.hStdError = errWrite.DangerousGetHandle();
            si.lpAttributeList = attrList;

            if (!Native.CreateProcessW(cmd, commandLine, IntPtr.Zero, IntPtr.Zero, true,
                    Native.EXTENDED_STARTUPINFO_PRESENT | Native.CREATE_NO_WINDOW | Native.CREATE_UNICODE_ENVIRONMENT,
                    IntPtr.Zero, system, ref si, out pi))
                throw Fail("CreateProcess");

            // Close our copies of the child's ends so reads see EOF when it exits.
            outWrite.Dispose(); errWrite.Dispose(); nul.Dispose();

            using var processHandle = new SafeWaitHandle(pi.hProcess, ownsHandle: false);
            using var stdoutStream = new FileStream(outRead, FileAccess.Read, 4096, false);
            using var stderrStream = new FileStream(errRead, FileAccess.Read, 4096, false);
            var stdout = Task.Run(() => ReadAll(stdoutStream));
            var stderr = Task.Run(() => ReadAll(stderrStream));

            var deadline = Environment.TickCount64 + TimeoutSeconds * 1000L;
            var finished = false;
            while (!finished)
            {
                if (token.IsCancellationRequested || Environment.TickCount64 >= deadline)
                {
                    // Only the cmd.exe we created (never sqlservr.exe).
                    Native.TerminateProcess(pi.hProcess, 1);
                    Native.WaitForSingleObject(pi.hProcess, 5000);
                    // The pipe writers may still be held by an orphaned SqlLocalDB.exe; do not wait for EOF indefinitely.
                    outRead.Dispose(); errRead.Dispose();
                    if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                    throw new TimeoutException($"SqlLocalDB.exe did not finish within {TimeoutSeconds} s.");
                }
                finished = Native.WaitForSingleObject(pi.hProcess, 100) == Native.WAIT_OBJECT_0;
            }
            if (!Native.GetExitCodeProcess(pi.hProcess, out var exitCode)) throw Fail("GetExitCodeProcess");
            Task.WaitAll([stdout, stderr], TimeSpan.FromSeconds(5));
            return new LocalDbToolResult((int)exitCode, stdout.IsCompletedSuccessfully ? stdout.Result : "", stderr.IsCompletedSuccessfully ? stderr.Result : "");
        }
        finally
        {
            if (pi.hProcess != IntPtr.Zero) Native.CloseHandle(pi.hProcess);
            if (pi.hThread != IntPtr.Zero) Native.CloseHandle(pi.hThread);
            if (attrListInitialized) Native.DeleteProcThreadAttributeList(attrList);
            if (attrList != IntPtr.Zero) Marshal.FreeHGlobal(attrList);
            if (handleArray != IntPtr.Zero) Marshal.FreeHGlobal(handleArray);
            if (policy != IntPtr.Zero) Marshal.FreeHGlobal(policy);
            outRead?.Dispose(); outWrite?.Dispose(); errRead?.Dispose(); errWrite?.Dispose(); nul?.Dispose();
        }
    }

    static string ReadAll(Stream stream)
    {
        try
        {
            using var reader = new StreamReader(stream, Encoding.Default, false, 4096, leaveOpen: true);
            var text = reader.ReadToEnd();
            return text.Length > MaxOutputChars ? text[..MaxOutputChars] : text;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { return ""; }
    }

    static Win32Exception Fail(string api) => new(Marshal.GetLastWin32Error(), $"{api} failed");

    // ---- package identity ----

    /// <summary>True when running with MSIX package identity.</summary>
    internal static bool HasPackageIdentity()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            uint length = 0;
            return Native.GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
        }
        catch (EntryPointNotFoundException) { return false; }
    }

    /// <summary>
    /// Read-only: path of the package's private (virtualized) copy of the LocalDB registration folder, if an earlier build left one.
    /// Diagnostics reports it with guidance; this code never modifies or deletes it. Null when unpackaged or absent.
    /// </summary>
    public static string? FindStaleVirtualizedCopy()
    {
        if (!OperatingSystem.IsWindows() || !HasPackageIdentity()) return null;
        try
        {
            uint length = 0;
            Native.GetCurrentPackageFamilyName(ref length, null);
            if (length == 0) return null;
            var family = new StringBuilder((int)length);
            if (Native.GetCurrentPackageFamilyName(ref length, family) != 0) return null;
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var path = Path.Combine(local, "Packages", family.ToString(), "LocalCache", "Local", "Microsoft", "Microsoft SQL Server Local DB");
            return Directory.Exists(path) ? path : null;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or IOException or UnauthorizedAccessException) { return null; }
    }

    // ---- locating SqlLocalDB.exe ----

    public static string? Locate()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = SafeCombine(dir.Trim().Trim('"'), "SqlLocalDB.exe");
                if (candidate is not null && File.Exists(candidate)) return candidate;
            }
            return FromRegistry() ?? FromProgramFiles();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    static string? SafeCombine(string dir, string file)
    {
        try { return dir.Length == 0 ? null : Path.Combine(dir, file); }
        catch (ArgumentException) { return null; }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static string? FromRegistry()
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var versions = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions");
        if (versions is null) return null;
        var ordered = versions.GetSubKeyNames()
            .Select(name => (Name: name, Ok: Version.TryParse(name, out var v), Version: v))
            .Where(x => x.Ok)
            .OrderByDescending(x => x.Version);
        foreach (var entry in ordered)
        {
            using var key = versions.OpenSubKey(entry.Name);
            if (key?.GetValue("InstanceAPIPath") is not string api || api.Length == 0) continue;
            // ...\Microsoft SQL Server\<ver>\LocalDB\Binn\SqlUserInstance.dll -> ...\Microsoft SQL Server\<ver>\Tools\Binn\SqlLocalDB.exe
            var binn = Path.GetDirectoryName(api);                    // ...\LocalDB\Binn
            var versionRoot = binn is null ? null : Path.GetDirectoryName(Path.GetDirectoryName(binn)); // ...\<ver>
            if (versionRoot is null) continue;
            var exe = Path.Combine(versionRoot, "Tools", "Binn", "SqlLocalDB.exe");
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    static string? FromProgramFiles()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft SQL Server");
        if (!Directory.Exists(root)) return null;
        return Directory.EnumerateDirectories(root)
            .Select(dir => (Dir: dir, Ok: int.TryParse(Path.GetFileName(dir), out var n), N: n))
            .Where(x => x.Ok)
            .OrderByDescending(x => x.N)
            .Select(x => Path.Combine(x.Dir, "Tools", "Binn", "SqlLocalDB.exe"))
            .FirstOrDefault(File.Exists);
    }

    // ---- P/Invoke ----

    static class Native
    {
        public const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000, CREATE_NO_WINDOW = 0x08000000, CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        public const uint STARTF_USESTDHANDLES = 0x00000100, HANDLE_FLAG_INHERIT = 1;
        public const uint GENERIC_READ = 0x80000000, FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, WAIT_OBJECT_0 = 0;
        public static readonly IntPtr PROC_THREAD_ATTRIBUTE_HANDLE_LIST = (IntPtr)0x00020002;
        public static readonly IntPtr PROC_THREAD_ATTRIBUTE_DESKTOP_APP_POLICY = (IntPtr)0x00020012;
        public const uint PROCESS_CREATION_DESKTOP_APP_BREAKAWAY_ENABLE_PROCESS_TREE = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        public struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute;
            public uint dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, ref SECURITY_ATTRIBUTES attributes, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, ref SECURITY_ATTRIBUTES attributes, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returnSize);

        [DllImport("kernel32.dll")]
        public static extern void DeleteProcThreadAttributeList(IntPtr list);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, IntPtr environment, string directory, ref STARTUPINFOEX startup, out PROCESS_INFORMATION info);

        [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool GetExitCodeProcess(IntPtr process, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetCurrentPackageFullName(ref uint length, StringBuilder? name);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetCurrentPackageFamilyName(ref uint length, StringBuilder? name);
    }
}
