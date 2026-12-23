using System.Diagnostics;
using System.IO;
using System.Xml.Linq;
using Starter;
using static Starter.Paths;

static class Test85
{
    internal static void Batch(ProcessStartInfo info, string log)
    {
        info.WindowStyle = ProcessWindowStyle.Hidden;
        foreach (var arg in new[]{"/Out",log,"/DisableStartupMessages","/DisableStartupDialogs"}) info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        Console.WriteLine($"1C PID {p.Id}: {Path.GetFileName(log)}");
        if(!p.WaitForExit(60000)) throw new TimeoutException(log);
        if(File.Exists(log))Console.WriteLine(File.ReadAllText(log));
        if(p.ExitCode!=0)throw new IOException($"1C exit {p.ExitCode}: {log}");
    }
    internal static string GetConfig(Base item,string dest)
    {
        Directory.CreateDirectory(dest);
        var info=Launch.Build(item,new(),true);
        info.ArgumentList.Add("/DumpConfigToFiles");
        info.ArgumentList.Add(dest);
        Batch(info,dest+".log");
        var xml=XDocument.Load(Path.Combine(dest,"Configuration.xml"));
        return xml.Descendants().First(x=>x.Name.LocalName=="Comment").Value;
    }
    static void Register(Base source, Base copy)
    {
        using(var session=File.Open(Path.Combine(Data,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
        {
            var list=File.Exists(Store.FileName)?Store.Read(Store.FileName):new Library();
            if(!File.Exists(Store.FileName) && File.Exists(Standard))
            {
                string old=Full(@"..\..\Original\SMSettings\"+Environment.UserName+@"\v8config.smc");
                list.Bases=Import.Read(Standard,old).DistinctBy(x=>x.Id).ToList();
            }
            list.Bases.AddRange(Import.Missing(list,[source,copy]));
            Store.Save(list);
        }
        using var gui=Process.Start(new ProcessStartInfo(Full("Starter.exe")) { WorkingDirectory=Root })!;
        gui.WaitForInputIdle(12000);
        gui.Refresh();
        Console.WriteLine($"Starter PID {gui.Id}: {gui.MainWindowTitle}");
    }

    public static void CheckMetadata(string v85="8.5",string v83="8.3")
    {
        if(!(v85=="8.5" || v85.StartsWith("8.5.")) || !(v83=="8.3" || v83.StartsWith("8.3.")))
            throw new ArgumentException("Сначала укажите релиз 8.5, затем 8.3.");
        Root=Path.Combine(AppContext.BaseDirectory,"meta-"+Guid.NewGuid().ToString("N")[..8]);
        Schedules.TestDirectory=Full("schedule");
        Directory.CreateDirectory(Root);
        var bases=new Library();
        foreach(var line in new[]{"8.5","8.3"})
        {
            var b=new Base{Name="Тест "+line,Folder="База "+line,Version=line=="8.5"?v85:v83};
            b.Validate();
            Directory.CreateDirectory(Full(b.Folder));
            Console.WriteLine("Platform: "+Launch.Resolve(b,true));
            Backup.CreateEmpty(b).GetAwaiter().GetResult();
            var seed=Full("Source"+line);
            GetConfig(b,seed);
            var cfg=Path.Combine(seed,"Configuration.xml");
            var xml=XDocument.Load(cfg);
            var name="Стартер"+line.Replace(".","");
            const string release="2.7.19.508";
            xml.Descendants().First(x=>x.Name.LocalName=="Name").Value=name;
            xml.Descendants().First(x=>x.Name.LocalName=="Version").Value=release;
            xml.Save(cfg);
            var load=Launch.Build(b,new(),true);
            load.ArgumentList.Add("/LoadConfigFromFiles");
            load.ArgumentList.Add(seed);
            Batch(load,seed+"-load.log");
            var update=Launch.Build(b,new(),true);
            update.ArgumentList.Add("/UpdateDBCfg");
            Batch(update,seed+"-update.log");
            bases.Bases.Add(b);
        }
        PlatformChecks.RunMetadataUI(bases);
    }

    internal static (Base Source,string Title,string Marker) CreateMarked(string branch)
    {
        var source=new Base{Name="Проверка "+branch,Folder="Тест "+branch.Replace(".",""),Version=branch,Bits="x64"};
        Directory.CreateDirectory(Full(source.Folder));
        var progress=new Steps();
        Backup.CreateEmpty(source,progress).GetAwaiter().GetResult();
        var seed=Full("Seed");
        GetConfig(source,seed);
        var cfg=Path.Combine(seed,"Configuration.xml");
        var xml=XDocument.Load(cfg);
        string marker=Guid.NewGuid().ToString("N");
        xml.Descendants().First(x=>x.Name.LocalName=="Comment").Value=marker;
        var title="КопияСтартера04"+marker[..6];
        xml.Descendants().First(x=>x.Name.LocalName=="Name").Value=title;
        xml.Save(cfg);
        var load=Launch.Build(source,new(),true);
        load.ArgumentList.Add("/LoadConfigFromFiles");
        load.ArgumentList.Add(seed);
        Batch(load,Full("Load.log"));
        var update=Launch.Build(source,new(),true);
        update.ArgumentList.Add("/UpdateDBCfg");
        Batch(update,Full("Update.log"));
        return (source,title,marker);
    }

    public static void CheckCopies()
    {
        Root=Path.Combine(AppContext.BaseDirectory,"copy85-"+Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Root);
        var (source,title,marker)=CreateMarked("8.5");
        var progress=new Steps();
        var library=new Library{Bases=[source]};
        Store.Save(library);
        var copy=Backup.NewBase(source,"Новая база","Новая база","Копии");
        Backup.CreateCopy(source,new(),copy,null,progress).GetAwaiter().GetResult();
        if(GetConfig(copy,Full("Check1"))!=marker)throw new IOException("First copy marker missing.");
        library.Bases.Add(copy);
        Store.Save(library);
        if(Store.Read(Store.FileName).Bases.Last().Id!=copy.Id)throw new IOException("Registration failed.");
        var plan=new BackupPlan {Name="Полный",Folders=["Backups","Папка 2","Mirror"],Keep=2};
        var saved=Backup.Save(source,new(),plan,progress).GetAwaiter().GetResult();
        var path=Backup.Verified(saved.Files[1]);
        var restored=Backup.NewBase(source,"Из истории","FromHistory","Копии");
        Backup.CreateCopy(source,new(),restored,path,progress).GetAwaiter().GetResult();
        if(GetConfig(restored,Full("Check2"))!=marker)throw new IOException("Second copy marker missing.");
        var safety=Backup.Save(restored,new(),Backup.Special(restored,"Перед восстановлением"),progress,"Страховочная").GetAwaiter().GetResult();
        Backup.Verified(safety.Files.Single());
        Backup.Run(restored,new(),path,true).GetAwaiter().GetResult();
        if(GetConfig(source,Full("Check3"))!=marker || GetConfig(restored,Full("Check4"))!=marker)
            throw new IOException("Marker missing.");
        plan.Format="CF";
        var cf=Backup.Save(source,new(),plan,progress).GetAwaiter().GetResult();
        Backup.Verified(cf.Files[2]);
        Console.WriteLine("PASS: 8.5 DT, CF, 3 locations, new copy, history restore, safety and original marker");
        WorkspaceChecks.OpenFromTray(library,copy,title);
    }
    sealed class Steps:IProgress<BackupStep>
    {
        public void Report(BackupStep step){if(step.Percent==null)Console.WriteLine(step.Title);}
    }

    public static void Run()
    {
        Root=Path.GetFullPath(@"..\..\..\..\Portable",AppContext.BaseDirectory);
        if(!File.Exists(Full("Starter.exe")))throw new IOException("Run from project root.");
        var platform=Platform.Choose(new Base{Version="8.5",Bits="x64"},Platform.Installed());
        Console.WriteLine("Platform: "+platform.Release);
        string parent=@"Test85\"+DateTime.Now.ToString("yyyyMMdd-HHmmss");
        if(Directory.Exists(Full(parent)))throw new IOException("Test path exists.");
        Directory.CreateDirectory(Full(parent));
        Base Create(string key,string name)
        {
            var b=new Base{Name=name,Folder=Path.Combine(parent,key),Version=platform.Release.ToString(),Bits="x64",Group="Тест 8.5",BackupDir=Path.Combine(parent,"Backups")};
            string folder=Full(b.Folder);
            Directory.CreateDirectory(folder);
            var info=new ProcessStartInfo(Path.Combine(platform.Bin,"1cv8.exe")){UseShellExecute=false,WorkingDirectory=Root};
            info.ArgumentList.Add("CREATEINFOBASE");
            info.ArgumentList.Add("File="+folder+";Locale=ru_RU;");
            Batch(info,folder+".log");
            Console.WriteLine("Created "+folder+" bytes="+new FileInfo(Path.Combine(folder,"1Cv8.1CD")).Length);
            return b;
        }
        var source=Create("Source","Тест 8.5 — исходная");
        var copy=Create("Restored","Тест 8.5 — восстановленная");
        try
        {
            var run=Full(Path.Combine(parent,"Check-"+DateTime.Now.ToString("HHmmss")));
            string marker="Starter85-"+Guid.NewGuid().ToString("N");
            string seed=Path.Combine(run,"Seed");
            if(GetConfig(source,seed)!="")throw new IOException("Source no longer blank.");
            var cfg=Path.Combine(seed,"Configuration.xml");
            var xml=XDocument.Load(cfg);
            xml.Descendants().First(x=>x.Name.LocalName=="Comment").Value=marker;
            xml.Descendants().First(x=>x.Name.LocalName=="Name").Value="ТестСтартера85";
            xml.Descendants().First(x=>x.Name.LocalName=="Version").Value="1.0.0.1";
            xml.Save(cfg);
            var load=Launch.Build(source,new(),true);
            load.ArgumentList.Add("/LoadConfigFromFiles");
            load.ArgumentList.Add(seed);
            Batch(load,Path.Combine(run,"Load.log"));
            var update=Launch.Build(source,new(),true);
            update.ArgumentList.Add("/UpdateDBCfg");
            Batch(update,Path.Combine(run,"Update.log"));
            string id=GetConfig(source,Path.Combine(run,"SourceXML"));
            if(id!=marker)throw new IOException("Source marker missing.");
            string before=GetConfig(copy,Path.Combine(run,"BeforeXML"));
            if(before!="")throw new IOException("Target no longer blank.");
            string file=Backup.Destination(source);
            Backup.Run(source,new(),file,false).GetAwaiter().GetResult();
            Console.WriteLine($"DT: {file} ({new FileInfo(file).Length} bytes)");
            copy.Prefix="Страховочная";
            Backup.Run(copy,new(),Backup.Destination(copy),false).GetAwaiter().GetResult();
            copy.Prefix="";
            Backup.Run(copy,new(),file,true).GetAwaiter().GetResult();
            string after=GetConfig(copy,Path.Combine(run,"AfterXML"));
            Console.WriteLine($"Marker: source={id} before={before} after={after}");
            if(id!=after)throw new InvalidDataException("Restored marker differs.");
            using var client=Process.Start(Launch.Build(copy,new(),false))!;
            Console.WriteLine("Client PID "+client.Id);
            for(int i=0;i<40;i++)
            {
                Thread.Sleep(500);
                client.Refresh();
                if(client.HasExited){Console.WriteLine("Client exit: "+client.ExitCode);break;}
                if(client.MainWindowHandle!=IntPtr.Zero && i>=10)
                {
                    Console.WriteLine($"Client title: {client.MainWindowTitle}");
                    break;
                }
            }
        }
        finally { Register(source,copy); }
    }
}
