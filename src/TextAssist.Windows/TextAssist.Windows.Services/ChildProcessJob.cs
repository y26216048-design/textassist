// These fields represent the native JOBOBJECT structures and are filled by Win32.
#pragma warning disable CS0649
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TextAssist.Windows.Services;

internal sealed class ChildProcessJob : IDisposable
{
	private struct BasicLimits
	{
		public long ProcessTime;

		public long JobTime;

		public uint LimitFlags;

		public nuint MinWorkingSet;

		public nuint MaxWorkingSet;

		public uint ActiveProcessLimit;

		public nuint Affinity;

		public uint PriorityClass;

		public uint SchedulingClass;
	}

	private struct IoCounters
	{
		public ulong ReadOperations;

		public ulong WriteOperations;

		public ulong OtherOperations;

		public ulong ReadBytes;

		public ulong WriteBytes;

		public ulong OtherBytes;
	}

	private struct ExtendedLimits
	{
		public BasicLimits Basic;

		public IoCounters Io;

		public nuint ProcessMemory;

		public nuint JobMemory;

		public nuint PeakProcessMemory;

		public nuint PeakJobMemory;
	}

	private readonly SafeFileHandle _handle;

	public ChildProcessJob(Process process)
	{
		_handle = CreateJobObject(IntPtr.Zero, null);
		ExtendedLimits structure = new ExtendedLimits
		{
			Basic = new BasicLimits
			{
				LimitFlags = 8192u
			}
		};
		int num = Marshal.SizeOf<ExtendedLimits>();
		nint num2 = Marshal.AllocHGlobal(num);
		try
		{
			Marshal.StructureToPtr(structure, num2, fDeleteOld: false);
			if (_handle.IsInvalid || !SetInformationJobObject(_handle, 9, num2, (uint)num) || !AssignProcessToJobObject(_handle, process.Handle))
			{
				throw new InvalidOperationException("Не удалось привязать локальный движок к приложению.");
			}
		}
		finally
		{
			Marshal.FreeHGlobal(num2);
		}
	}

	public void Dispose()
	{
		_handle.Dispose();
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateJobObject(nint attributes, string? name);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, nint info, uint length);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool AssignProcessToJobObject(SafeFileHandle job, nint process);
}
