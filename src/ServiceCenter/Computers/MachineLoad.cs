// SPDX-License-Identifier: GPL-3.0-only
using System.Runtime.InteropServices;

namespace ServiceCenter.Computers;

internal sealed record MachineLoad(int? Cpu,int? Memory,int? MemoryTotal,int? Gpu,int? Video,int? VideoTotal,int? Temperature)
{
    internal bool Valid=>Cpu is null or >=0 and <=100 && Gpu is null or >=0 and <=100 &&
        Temperature is null or >=0 and <=150 && ValidMemory(Memory,MemoryTotal) && ValidMemory(Video,VideoTotal);
    static bool ValidMemory(int? used,int? total)=>used==null&&total==null||total is >0 and <=100000000 && used>=0&&used<=total;
}

// One worker per application. Keep driver calls off the dispatcher and the network loop.
internal sealed class LoadReader
{
    long last;
    Task<MachineLoad>? job;
    ulong idle,kernel,user;
    bool baseline;
    internal MachineLoad? Read()
    {
        long now=Environment.TickCount64;
        if(job?.IsCompletedSuccessfully==true)cached=job.Result;
        if(job==null||job.IsCompleted&&now-last>=2000)
        {
            if(now-last>6000){baseline=false;cached=null;}
            last=now;job=Task.Run(Sample);
        }

        return now-last>6000?null:cached;
    }
    MachineLoad? cached;
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length,Load;
        public ulong Total,Available,Page,FreePage,Virtual,FreeVirtual,Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus memory);
    MachineLoad Sample()
    {
        int? cpu=null,ram=null,total=null,gpu=null,video=null,size=null,temp=null;
        if(GetSystemTimes(out var i,out var k,out var u))
        {
            if(baseline&&k>=kernel&&u>=user&&i>=idle)
            {
                ulong ticks=k-kernel+u-user;
                if(ticks>0&&i-idle<=ticks)cpu=(int)Math.Round(100d*(ticks-(i-idle))/ticks);
            }
            (idle,kernel,user,baseline)=(i,k,u,true);
        }
        var m=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};
        if(GlobalMemoryStatusEx(ref m)&&m.Total>=m.Available)
        {
            ram=(int)((m.Total-m.Available)>>20);total=(int)(m.Total>>20);
        }
        try
        {
            if(nvmlInit_v2()==0)
            {
                try
                {
                    if(nvmlDeviceGetHandleByIndex_v2(0,out var device)==0)
                    {
                        if(nvmlDeviceGetUtilizationRates(device,out var rate)==0&&rate.Gpu<=100)gpu=(int)rate.Gpu;
                        if(nvmlDeviceGetTemperature(device,0,out var t)==0&&t<=150)temp=(int)t;
                        if(nvmlDeviceGetMemoryInfo(device,out var v)==0&&v.Total>0&&v.Used<=v.Total&&v.Total<1UL<<46)
                        {video=(int)(v.Used>>20);size=(int)(v.Total>>20);}
                    }
                }
                finally{nvmlShutdown();}
            }
        }
        catch(Exception e)when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException){}
        return new(cpu,ram,total,gpu,video,size,temp);
    }
    [StructLayout(LayoutKind.Sequential)] struct Rate {public uint Gpu,Memory;}
    [StructLayout(LayoutKind.Sequential)] struct Vram {public ulong Total,Free,Used;}
    const DllImportSearchPath SystemDir=DllImportSearchPath.System32;
    [DllImport("nvml.dll"),DefaultDllImportSearchPaths(SystemDir)]static extern int nvmlInit_v2();
    [DllImport("nvml.dll"),DefaultDllImportSearchPaths(SystemDir)]static extern int nvmlShutdown();
    [DllImport("nvml.dll"),DefaultDllImportSearchPaths(SystemDir)]static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr device);
    [DllImport("nvml.dll"),DefaultDllImportSearchPaths(SystemDir)]static extern int nvmlDeviceGetTemperature(IntPtr device,uint sensor,out uint temperature);
    [DllImport("nvml.dll"),DefaultDllImportSearchPaths(SystemDir)]static extern int nvmlDeviceGetUtilizationRates(IntPtr device,out Rate rate);
    [DllImport("nvml.dll"),DefaultDllImportSearchPaths(SystemDir)]static extern int nvmlDeviceGetMemoryInfo(IntPtr device,out Vram memory);
}
