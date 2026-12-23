using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Starter;
using static Starter.Paths;

static class InstallerChecks
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception(message);
        Console.WriteLine("OK  "+message);
    }

    static string Hash(string file)
    {
        using var stream=File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static Process Running(string file)
    {
        for(int i=0;i<120;i++)
        {
            Thread.Sleep(100);
            foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file)))
            {
                try {if(string.Equals(p.MainModule?.FileName,file,StringComparison.OrdinalIgnoreCase))return p;}
                catch(Exception e) when(e is System.ComponentModel.Win32Exception or InvalidOperationException){}
                p.Dispose();
            }
        }
        throw new Exception("Starter did not reopen: "+file);
    }

    internal static void Run(string older,string package)
    {
        var source=Path.GetFullPath(package);
        var update=Path.Combine(source,"Starter.exe");
        var description=Path.Combine(source,"release.json");
        var release=Updates.Verify(File.ReadAllText(description));
        var version=Version.Parse(release.Version);
        var oldHash=Hash(older);
        Check(Hash(update)==release.Hash && Updates.IsStarter(older) && Updates.IsStarter(update),"verified fixtures");
        Check(Updates.Newer(version,Version.Parse(FileVersionInfo.GetVersionInfo(older).FileVersion!)),"newer signed target");
        var sandbox=Root;
        string Stage(string subdir,string name)
        {
            Root=Directory.CreateDirectory(Path.Combine(sandbox,subdir)).FullName;
            Schedules.TestDirectory=Full("schedule");
            Updates.Source="";
            Store.Save(new Library{Bases=[new Base{Name="Проба",Folder="dummy",Favorite=true}]});
            Atomic(AboutWindow.NoticeFile,"MIT");
            Atomic(Path.Combine(Data,"session.lock"),"");
            File.Copy(older,Full(name));
            Directory.CreateDirectory(Full(".update"));
            File.Copy(description,Full(".update/release.json"));
            var file=Full(".update/Starter.exe");
            File.Copy(update,file);
            return file;
        }
        const string name="Starter (1).exe";
        string Unique(string[] _) => throw new Exception("single target must not require a choice");
        var staged=Stage("one",name);
        var prior=Version.Parse(FileVersionInfo.GetVersionInfo(older).FileVersion!);
        Check(Updates.Target(staged,null,Unique)==Full(name),"legacy handoff recognizes renamed starter");
        Updates.CleanStage(Root,prior);
        Check(File.Exists(staged),"newer stage retained");
        var keep=Full(".update/other.txt");
        File.WriteAllText(keep,"keep");
        Updates.CleanStage(Root,version);
        Check(!File.Exists(staged) && !File.Exists(Full(".update/release.json")) && File.ReadAllText(keep)=="keep","cleanup preserves unrelated files");

        staged=Stage("invalid",name);
        File.WriteAllText(staged,"unverified");
        Updates.CleanStage(Root,version);
        Check(File.Exists(staged) && File.Exists(Full(".update/release.json")),"unknown content preserved");
        foreach(var input in new[]{@"..\Starter.exe",Full(name),"other.txt","not-found.exe"})
        {
            try {Updates.Target(staged,input,Unique);throw new Exception("invalid target accepted");}
            catch(Exception e) when(e is IOException or InvalidDataException){}
        }
        Check(true,"invalid and missing targets rejected");

        staged=Stage("multiple",name);
        File.Copy(older,Full("Starter.exe"));
        File.WriteAllText(Full("foreign.exe"),"unrelated");
        Check(Updates.Target(staged,null,files=>files.Length==2 && files.Contains(name)?name:null)==Full(name),
            "legacy multiple copies require a selection");
        Check(Updates.Target(staged,name,Unique)==Full(name),"explicit name takes precedence");
        var message="";
        Updates.Install(staged,Environment.ProcessId,true,name,oldHash,m=>message=m,75);
        Check(Environment.ExitCode==1 && message.Contains("30 секунд") && Hash(Full(name))==oldHash,"timeout reports failure and preserves current process");
        Environment.ExitCode=0;
        using(var slow=Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Checks.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,ArgumentList={"--wait-fixture"}})!)
        {
            Updates.Install(staged,slow.Id,true,name,oldHash,m=>{
                message=m;
                slow.StandardInput.Close();
                Check(slow.WaitForExit(5000),"old process ended during timeout notice");
            },100);
            Check(Environment.ExitCode==1 && message.Contains("30 секунд"),"delayed exit reported");
            Environment.ExitCode=0;
            using var restored=Running(Full(name));
            DiagnosticChecks.CloseFixture(restored);
        }
        Updates.Install(staged,int.MaxValue,false,name,new string('0',64),m=>message=m);
        Check(Environment.ExitCode==1 && message.Contains("изменился") && Hash(Full(name))==oldHash,"changed destination rejected");
        Environment.ExitCode=0;

        void Execute(string file,bool restart,bool explicitName)
        {
            var args=new ProcessStartInfo(file){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)!};
            args.ArgumentList.Add("--install");
            args.ArgumentList.Add(int.MaxValue.ToString());
            if(restart)args.ArgumentList.Add("--restart");
            if(explicitName)
            {
                args.ArgumentList.Add("--target");
                args.ArgumentList.Add(name);
                args.ArgumentList.Add(oldHash);
            }
            var profile=Hash(Store.FileName);
            using var installer=Process.Start(args)!;
            Check(installer.WaitForExit(15000) && installer.ExitCode==0,"single-file installer completed");
            if(restart)
            {
                using var child=Running(Full(name));
                DiagnosticChecks.CloseFixture(child);
            }
            for(int i=0;i<100 && Directory.Exists(Full(".update"));i++)Thread.Sleep(100);
            Check(!Directory.Exists(Full(".update")),"stage removed "+(restart?"on restart":"after exit"));
            Check(Hash(Full(name))==release.Hash && Hash(Full(name+".previous"))==oldHash && Hash(Store.FileName)==profile,
                "correct destination, backup and profile");
        }
        Execute(staged,false,true);
        Check(Hash(Full("Starter.exe"))==oldHash && File.ReadAllText(Full("foreign.exe"))=="unrelated","neighboring programs unchanged");
        staged=Stage("автозапуск с пробелами",name);
        Execute(staged,true,false);

        staged=Stage("locked",name);
        using(var blocked=File.Open(Full(name),FileMode.Open,FileAccess.Read,FileShare.Read))
            Updates.Install(staged,int.MaxValue,true,name,oldHash,m=>message=m);
        Check(Environment.ExitCode==1 && message.Contains("Запущена предыдущая версия") && Hash(Full(name))==oldHash,
            "locked file leaves old EXE and reports restart");
        Environment.ExitCode=0;
        using var reopened=Running(Full(name));
        DiagnosticChecks.CloseFixture(reopened);
        Check(!Directory.EnumerateFiles(Root,"*.new").Any(),"failed replace leaves no temporary file");
    }
}
