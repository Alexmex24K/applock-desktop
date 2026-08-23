using System;
using System.Runtime.InteropServices;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;

namespace AppLock.Core.SystemIntegration;

/// <summary>
/// Starts a process that does not belong to this process's tree.
///
/// <para>
/// The watchdog used to be an ordinary child, and that made it useless against the most obvious way
/// of stopping AppLock: "End task" in Task Manager terminates the whole tree, so the guard died in
/// the same click as the thing it was guarding. Measured, not assumed - ending the tree left the
/// hidden window recoverable and nothing came back to hide it again.
/// </para>
///
/// <para>
/// The fix is the documented one. <c>CreateProcess</c> accepts an attribute that names a different
/// parent, so the watchdog is created as a child of the shell instead. Anything that walks down from
/// AppLock no longer finds it, and it lives long enough to notice AppLock is gone and start it back
/// up. It is still an ordinary, visible process called AppLock.exe: whoever wants it gone can end it
/// too, which is exactly the honesty the threat model in docs/05 asks for.
/// </para>
/// </summary>
public static class DetachedProcess
{
    private const string Category = "Guardian";

    /// <summary>
    /// Starts <paramref name="executable"/> parented to <paramref name="parentProcessId"/>.
    /// </summary>
    /// <returns>The new process id, or 0 if it could not be started detached.</returns>
    public static int Start(string executable, string arguments, int parentProcessId, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        var parent = OpenProcess(ProcessCreateProcess, false, parentProcessId);
        if (parent == IntPtr.Zero)
        {
            logger.Warn(Category,
                $"Cannot use process {parentProcessId} as the watchdog's parent; falling back to a child.");
            return 0;
        }

        var attributeList = IntPtr.Zero;
        var parentHandle = Marshal.AllocHGlobal(IntPtr.Size);

        try
        {
            var size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);

            attributeList = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attributeList, 1, 0, ref size))
                return Failed(logger, "could not prepare the attribute list");

            Marshal.WriteIntPtr(parentHandle, parent);

            if (!UpdateProcThreadAttribute(attributeList, 0, ProcThreadAttributeParentProcess,
                    parentHandle, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
            {
                return Failed(logger, "could not set the parent attribute");
            }

            var startupInfo = new StartupInfoEx();
            startupInfo.StartupInfo.cb = Marshal.SizeOf<StartupInfoEx>();
            startupInfo.AttributeList = attributeList;

            // The command line has to include the executable as argv[0]; quoted, because Program
            // Files has a space in it and CreateProcess will otherwise guess wrong.
            var commandLine = $"\"{executable}\" {arguments}";

            var created = CreateProcess(
                null, commandLine, IntPtr.Zero, IntPtr.Zero, false,
                ExtendedStartupInfoPresent | CreateNoWindow,
                IntPtr.Zero, null, ref startupInfo, out var information);

            if (!created)
                return Failed(logger, $"CreateProcess failed with {Marshal.GetLastWin32Error()}");

            CloseHandle(information.Process);
            CloseHandle(information.Thread);

            logger.Info(Category,
                $"Watchdog started detached (pid {information.ProcessId}, parented to {parentProcessId}).");

            return information.ProcessId;
        }
        finally
        {
            if (attributeList != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attributeList);
                Marshal.FreeHGlobal(attributeList);
            }

            Marshal.FreeHGlobal(parentHandle);
            CloseHandle(parent);
        }
    }

    /// <summary>
    /// A process to hang the watchdog off. The shell is the natural choice: it outlives everything
    /// the user does in their session, and it is already the parent of most of what they run.
    /// </summary>
    public static int FindShellProcessId()
    {
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero)
            return 0;

        _ = GetWindowThreadProcessId(shell, out var pid);
        return (int)pid;
    }

    private static int Failed(ILogger logger, string what)
    {
        logger.Warn(Category, $"Watchdog could not be detached: {what}. Falling back to a child.");
        return 0;
    }

    // --- interop -------------------------------------------------------------

    private const uint ProcessCreateProcess = 0x0080;
    private const int ProcThreadAttributeParentProcess = 0x00020000;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateNoWindow = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int cb;
        public IntPtr Reserved;
        public IntPtr Desktop;
        public IntPtr Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2;
        public IntPtr Reserved3, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(
        string? applicationName, string commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, bool inheritHandles, uint creationFlags,
        IntPtr environment, string? currentDirectory,
        ref StartupInfoEx startupInfo, out ProcessInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(
        IntPtr attributeList, int attributeCount, int flags, ref IntPtr size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(
        IntPtr attributeList, uint flags, IntPtr attribute, IntPtr value,
        IntPtr size, IntPtr previousValue, IntPtr returnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr attributeList);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
