using System.Runtime.InteropServices;

namespace Starter;

// Watch the child archiver, including periods blocked on redirected pipes.
// Never terminate a 1C process. Archive extraction writes only to a new .partial file.
static class ArchiveWatch
{
    [StructLayout(LayoutKind.Sequential)]
    struct Counters
    {
        public ulong Reads,Writes,Other,ReadBytes,WrittenBytes,OtherBytes;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetProcessIoCounters(Microsoft.Win32.SafeHandles.SafeProcessHandle process,out Counters counters);

    internal static async Task<bool> Watch(Process child,TimeSpan limit,CancellationToken token)
    {
        var idle=Stopwatch.StartNew();
        using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(Math.Clamp(limit.TotalMilliseconds/5,40,5000)));
        (ulong read,ulong written,TimeSpan cpu)? previous=null;
        try
        {
            do
            {
                if(child.HasExited)return false;
                bool measured=GetProcessIoCounters(child.SafeHandle,out var stats);
                var sample=(stats.ReadBytes,stats.WrittenBytes,child.TotalProcessorTime);
                if(!measured || sample!=previous)idle.Restart();
                previous=sample;
                if(idle.Elapsed>=limit && !token.IsCancellationRequested && !child.HasExited)
                {
                    child.Kill();
                    return true;
                }
            }while(await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(InvalidOperationException) when(child.HasExited){}
        catch(System.ComponentModel.Win32Exception){Trace.TraceWarning("Не удалось проверить активность архиватора.");}
        return false;
    }
}
