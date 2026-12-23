using System.Runtime.InteropServices;

namespace Starter;

enum StartMode { Normal,Maximized,Tray }

static class Startup
{
    internal static StartMode ForLaunch(bool atLogon)=>Mode switch {
        StartMode.Tray when !atLogon=>StartMode.Normal,
        var mode=>mode
    };
    static string FileName=>Path.Combine(Data,"start-mode.txt");
    public static StartMode Mode
    {
        get
        {
            if(!File.Exists(FileName))return StartMode.Normal;
            return File.ReadAllText(FileName).Trim() switch {
                "Maximized"=>StartMode.Maximized,"Tray"=>StartMode.Tray,_=>StartMode.Normal
            };
        }
        set=>Atomic(FileName,value.ToString());
    }

    static string SignalName(string folder)=>@"Local\1C-Starter-Open-"+Schedules.InstanceFor(folder);
    public static bool ActivateRunning(string? folder=null)
    {
        if(!EventWaitHandle.TryOpenExisting(SignalName(folder??Root),out var signal))return false;
        using(signal)return signal.Set();
    }

    public static void Listen(Main main)
    {
        var signal=new EventWaitHandle(false,EventResetMode.AutoReset,SignalName(Root));
        var handler=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>main.Dispatcher.InvokeAsync(()=>{
            if(main.TrayVisible)Run(main.ShowFromTray);
        }),null,Timeout.Infinite,false);
        main.Closed+=(_,_)=>{handler.Unregister(null);signal.Dispose();};
    }
}

// This shortcut is local to the Windows user. Copying Data must never enable it.
sealed class LogonShortcut(string folder,string exe)
{
    const string Argument="--autostart";
    internal string Link=>Path.Combine(folder,"Стартер 1С ("+Schedules.Hash(exe.ToUpperInvariant())[..8]+").lnk");
    public static LogonShortcut Current()=>new(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup,Environment.SpecialFolderOption.DoNotVerify),
        Environment.ProcessPath??throw new InvalidOperationException("Не определён путь к стартеру."));

    bool Shortcut(string path,bool create)
    {
        object shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true)!)!;
        try
        {
            object shortcut=((dynamic)shell).CreateShortcut(path);
            try
            {
                dynamic link=shortcut;
                if(!create)return string.Equals((string)link.TargetPath,exe,StringComparison.OrdinalIgnoreCase)
                    && (string)link.Arguments==Argument;
                link.TargetPath=exe;
                link.Arguments=Argument;
                link.WorkingDirectory=Path.GetDirectoryName(exe)!;
                link.Description="Стартер 1С";
                link.Save();
                return true;
            }
            finally {Marshal.FinalReleaseComObject(shortcut);}
        }
        finally {Marshal.FinalReleaseComObject(shell);}
    }

    public bool Enabled=>File.Exists(Link) && Shortcut(Link,false);
    public void Set(bool enable)
    {
        if(!Path.IsPathFullyQualified(folder))throw new IOException("Недоступна папка автозагрузки Windows.");
        if(File.Exists(Link))
        {
            if(!Enabled)throw new IOException("Ярлык автозагрузки изменён. Проверьте его в папке shell:startup.");
            if(!enable)File.Delete(Link);
            return;
        }
        if(!enable)return;
        if(!File.Exists(exe) || Path.GetFileName(exe).Equals("dotnet.exe",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Откройте настройки из портативного EXE.");
        Directory.CreateDirectory(folder);
        Shortcut(Link,true);
        if(!Enabled)throw new IOException("Не удалось проверить ярлык автозагрузки Windows.");
    }
}
