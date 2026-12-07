using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>
/// Ties a child program's life to this one's, so closing the tool cannot leave it running.
/// </summary>
/// <remarks>
/// <b>The problem this solves.</b> The browser-side dev server is a separate program. Asking it
/// politely to stop works when the tool shuts down in an orderly way, and does not work at all
/// when the window is closed with the X button or the process is killed — the two cases most
/// likely to happen. The leftover then holds its address, and the next start fails for a reason
/// that has nothing to do with what you were doing.
///
/// <b>How it is solved.</b> Windows has a purpose-built answer: a <i>job object</i>, a group of
/// processes that the operating system tears down together. Marked "kill on close", the group is
/// destroyed when the last handle to it goes away — and since the only handle is held by this
/// process, that happens when this process dies, however it dies. This is not a promise the tool
/// has to remember to keep; it is enforced underneath us. The same mechanism is what Rust's
/// package manager and most well-behaved process supervisors use on Windows.
///
/// <b>What is deliberately not in the group.</b> Only processes handed to <see cref="TryTrack"/>
/// join it — not this process, and so not everything this process starts. That matters for one
/// case in particular: opening your browser. If this process were itself in the group, a browser
/// window started through it could join too, and closing the tool would then close your browser.
/// Tracking children one at a time costs a line and removes that whole class of accident.
/// </remarks>
public static class ChildProcessGroup
{
    /// <summary>The Windows constant naming which kind of limit is being set.</summary>
    private const int ExtendedLimitInformationClass = 9;

    /// <summary>Tear the group down when the last handle to it closes.</summary>
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    private static readonly Lock Gate = new();

    /// <summary>
    /// The group handle, held for the life of the process on purpose.
    /// </summary>
    /// <remarks>
    /// Never closed and never disposed. Closing it is precisely the event that kills the children,
    /// so letting it go early would stop the dev server the moment this field was collected.
    /// </remarks>
    private static IntPtr _job = IntPtr.Zero;

    private static bool _unavailable;

    /// <summary>
    /// Puts a started child into the group, so it cannot outlive this process.
    /// </summary>
    /// <returns>
    /// True when the child is covered. False means it is not, and <paramref name="reason"/> says
    /// why — a caller should carry on and say so, because an untracked dev server still works and
    /// only risks being left behind.
    /// </returns>
    public static bool TryTrack(Process child, out string reason)
    {
        if (!OperatingSystem.IsWindows())
        {
            reason = "not Windows, so the operating system cannot be asked to enforce this";
            return false;
        }

        try
        {
            return TryTrackOnWindows(child, out reason);
        }
        catch (Exception ex)
        {
            // Interop failing is not a reason to refuse to start. The tool works without this;
            // it just loses the guarantee, which is worth one printed sentence and nothing more.
            reason = ex.Message;
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryTrackOnWindows(Process child, out string reason)
    {
        lock (Gate)
        {
            if (_unavailable)
            {
                reason = "the process group could not be created earlier in this run";
                return false;
            }

            if (_job == IntPtr.Zero && !TryCreateGroup(out reason))
            {
                _unavailable = true;
                return false;
            }

            if (!AssignProcessToJobObject(_job, child.Handle))
            {
                reason = $"Windows refused to add the process to the group " +
                         $"(error {Marshal.GetLastWin32Error()})";
                return false;
            }

            reason = string.Empty;
            return true;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryCreateGroup(out string reason)
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
        {
            reason = $"Windows would not create the process group " +
                     $"(error {Marshal.GetLastWin32Error()})";
            return false;
        }

        var limits = new JobObjectExtendedLimitInformation
        {
            BasicLimitInformation = new JobObjectBasicLimitInformation
            {
                LimitFlags = JobObjectLimitKillOnJobClose,
            },
        };

        var size = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
        var buffer = Marshal.AllocHGlobal(size);

        try
        {
            Marshal.StructureToPtr(limits, buffer, fDeleteOld: false);

            if (!SetInformationJobObject(job, ExtendedLimitInformationClass, buffer, (uint)size))
            {
                reason = $"Windows would not mark the process group to tear down with this one " +
                         $"(error {Marshal.GetLastWin32Error()})";
                return false;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        _job = job;
        reason = string.Empty;
        return true;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        IntPtr job,
        int infoClass,
        IntPtr info,
        uint infoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    // The three structures below mirror the Windows headers exactly, field for field. Their only
    // job is to have the right shape and size; nothing here reads most of them.

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }
}
