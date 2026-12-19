using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace ServiceCenter;
// Only our private renderer is assigned. Closing the parent process releases the kernel handle.
internal static class OfficeJob
{
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern SafeFileHandle CreateJobObject(IntPtr attributes,string? name);
 [DllImport("kernel32.dll")]static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref Limits limits,uint length);
 [DllImport("kernel32.dll")]static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
 [StructLayout(LayoutKind.Sequential)]struct Basic{public long ProcessTime,JobTime;public uint Flags;public nuint MinWorkingSet,MaxWorkingSet;public uint Processes;public nuint Affinity;public uint Priority,Scheduling;}
 [StructLayout(LayoutKind.Sequential)]struct Io{public ulong ReadOperations,WriteOperations,OtherOperations,ReadBytes,WriteBytes,OtherBytes;}
 [StructLayout(LayoutKind.Sequential)]struct Limits{public Basic Basic;public Io Io;public nuint ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;}
 static readonly SafeFileHandle? handle=Create();
 static SafeFileHandle? Create(){var job=CreateJobObject(IntPtr.Zero,null);var limits=new Limits{Basic=new Basic{Flags=0x2000}};if(job.IsInvalid||!SetInformationJobObject(job,9,ref limits,(uint)Marshal.SizeOf<Limits>())){job.Dispose();return null;}return job;}
 public static void Attach(Process process){if(handle!=null)AssignProcessToJobObject(handle,process.Handle);}
}
