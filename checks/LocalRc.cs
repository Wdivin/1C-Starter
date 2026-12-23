using System.Diagnostics;
using System.Text;
using System.IO;
using System.Security.Cryptography;
using System.Xml.Linq;
using Starter;
using static Starter.Paths;

// Every run gets a new root in the test output. Never point this fixture at an existing database.
static class LocalRc
{
    const string Doc="КонтрольныйЗаказ";

    static void Configure(Base source,string marker)
    {
        string seed=Full("Seed");
        Test85.GetConfig(source,seed);
        var config=Path.Combine(seed,"Configuration.xml");
        var xml=XDocument.Load(config);
        var root=xml.Root!;
        XNamespace ns=root.Name.Namespace;
        XNamespace xr=root.GetNamespaceOfPrefix("xr")!;
        XNamespace v8=root.GetNamespaceOfPrefix("v8")!;
        var configuration=root.Element(ns+"Configuration")!;
        var props=configuration.Element(ns+"Properties")!;
        props.SetElementValue(ns+"Name",source.Config);
        props.SetElementValue(ns+"Version",source.Release);
        props.SetElementValue(ns+"Comment",marker);
        configuration.Element(ns+"ChildObjects")!.Add(new XElement(ns+"Document",Doc));
        xml.Save(config);
        var types=new[]{"Object","Ref","Selection","List","Manager"}.Select(category=>
            new XElement(xr+"GeneratedType",new XAttribute("name",$"Document{category}.{Doc}"),
                new XAttribute("category",category),new XElement(xr+"TypeId",Guid.NewGuid()),
                new XElement(xr+"ValueId",Guid.NewGuid())));
        var document=new XElement(ns+"Document",new XAttribute("uuid",Guid.NewGuid()),
            new XElement(ns+"InternalInfo",types),
            new XElement(ns+"Properties",
                new XElement(ns+"Name",Doc),new XElement(ns+"Synonym"),new XElement(ns+"Comment","Синтетические данные"),
                new XElement(ns+"UseStandardCommands",true),new XElement(ns+"NumberType","String"),
                new XElement(ns+"NumberLength",6),new XElement(ns+"NumberAllowedLength","Variable"),
                new XElement(ns+"NumberPeriodicity","Nonperiodical"),new XElement(ns+"CheckUnique",true),
                new XElement(ns+"Autonumbering",false),new XElement(ns+"Posting","Deny"),
                new XElement(ns+"RealTimePosting","Deny"),new XElement(ns+"DataLockControlMode","Managed")),
            new XElement(ns+"ChildObjects",new XElement(ns+"Attribute",new XAttribute("uuid",Guid.NewGuid()),
                new XElement(ns+"Properties",new XElement(ns+"Name","Сумма"),new XElement(ns+"Synonym"),
                    new XElement(ns+"Comment"),new XElement(ns+"Type",new XElement(v8+"Type","xs:decimal"),
                        new XElement(v8+"NumberQualifiers",new XElement(v8+"Digits",15),
                            new XElement(v8+"FractionDigits",2),new XElement(v8+"AllowedSign","Any")))))));
        var docs=Directory.CreateDirectory(Path.Combine(seed,"Documents")).FullName;
        new XDocument(new XElement(root.Name,root.Attributes(),document)).Save(Path.Combine(docs,Doc+".xml"));
        var ext=Directory.CreateDirectory(Path.Combine(seed,"Ext")).FullName;
        using var module=typeof(LocalRc).Assembly.GetManifestResourceStream("RcOrders")!;
        using var reader=new StreamReader(module);
        File.WriteAllText(Path.Combine(ext,"OrdinaryApplicationModule.bsl"),reader.ReadToEnd().Replace("RC_MARKER",marker),new UTF8Encoding(true));
        Designer(source,"Load","/LoadConfigFromFiles",seed);
        Designer(source,"Update","/UpdateDBCfg");
    }

    static void Designer(Base item,string log,params string[] args)
    {
        var info=Launch.Build(item,new Accounts(),true);
        foreach(var arg in args)info.ArgumentList.Add(arg);
        Test85.Batch(info,Full(log+".log"));
    }

    static string Name(string line)=>"СтендСтартера"+line.Replace(".","");

    public static void Smoke(string folder)
    {
        var work=Root;
        Root=Path.GetFullPath(folder);
        var exe=Full("Starter.exe");
        var list=Store.Read(Store.FileName);
        if(Updates.Source!="" || !Updates.IsStarter(exe) || list.Bases.Count<8 ||
            list.Bases.Any(b=>!b.IsFile || b.Kind!=BaseKind.Test || b.Config!=Name(b.Version) ||
                b.Platform!="" || b.Options!="" || b.Processing!="" || b.Cipher!=null ||
                !Full(b.Folder).StartsWith(Full("Базы")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Expected an isolated, freshly assembled local stand.");
        foreach(var item in list.Bases.Where(x=>x.Favorite))
        {
            var config=ConfigReader.Read(item,new(),CancellationToken.None).GetAwaiter().GetResult();
            if(config.Name!=item.Config || config.Version!=item.Release)
                throw new IOException("Configuration mismatch: "+item.Name);
            Console.WriteLine($"PASS {item.Version} {config.Name} {config.Version}");
        }
        // Test the real single-file EXE on a copy so the user's first-open notice stays intact.
        File.Copy(exe,Path.Combine(work,"Starter.exe"));
        string original=Store.FileName;
        foreach(var item in list.Bases)item.Folder=Full(item.Folder);
        Root=work;
        Updates.Source="";
        Store.Save(list);
        using var app=Process.Start(new ProcessStartInfo(Full("Starter.exe")){UseShellExecute=false,WorkingDirectory=Root})!;
        DiagnosticChecks.CloseFixture(app);
        if(!File.Exists(AboutWindow.NoticeFile) || !File.Exists(original))throw new IOException("Startup failed");
        Console.WriteLine("PASS standalone RC, first run, isolated profile and clean exit");
    }

    // Use only the databases produced by --local-rc, with a new empty destination.
    // Copy all verified backup files using the same relative paths as in the history.
    public static void Assemble(string source83,string source85,string destination)
    {
        var dest=Path.GetFullPath(destination);
        if(Directory.Exists(dest) || File.Exists(dest))throw new IOException("Use a new folder for the stand.");
        var stand=new Library{Groups=["Исходные","Восстановленные"],CollapsedGroups=["Восстановленные"]};
        foreach(var (source,line) in new[]{(source83,"8.3"),(source85,"8.5")})
        {
            var relative=Path.GetRelativePath(AppContext.BaseDirectory,source);
            if(!relative.StartsWith("test-") || !Guid.TryParseExact(relative[5..],"D",out _))
                throw new IOException("Expected a generated 1C test directory.");
            Root=Path.GetFullPath(source);
            var library=Store.Read(Store.FileName);
            var original=library.Bases.Single(b=>b.Folder=="Source");
            if(original.Config!=Name(line) || original.Version!=line || original.Kind!=BaseKind.Test)
                throw new IOException("Unexpected configuration");
            void CopyFile(string path)
            {
                var file=Full(path);
                var child=Path.GetRelativePath(Root,file);
                if(Path.IsPathRooted(child) || child.StartsWith(".."))throw new IOException("Unexpected path");
                var copy=Path.Combine(dest,child);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file,copy);
            }
            var history=Backup.History(original);
            if(history.Count!=original.BackupPlans.Count || history.Count<3)throw new IOException("Incomplete history");
            foreach(var item in history)
            {
                if(item.Error!="" || item.Files.Count!=2)throw new IOException("Incomplete backup");
                foreach(var file in item.Files)CopyFile(Backup.Verified(file));
            }
            CopyFile(Backup.Index(original));
            stand.Groups.Add(@"Восстановленные\"+line);
            foreach(var b in library.Bases)
            {
                if(b.Folder is not ("Source" or "DT" or "CF" or "ZIP" or "7z") || !b.IsFile ||
                    b.Kind!=BaseKind.Test || b.Cipher!=null || b.Platform!="" || b.Options!="" || b.Processing!="")
                    throw new IOException("Unexpected test record");
                var file=Full(Path.Combine(b.Folder,"1Cv8.1CD"));
                var suffix=b.Folder=="CF"?"empty":"verify";
                var result=Directory.GetFiles(Full(b.Folder),"test-*-"+suffix+".txt").Single();
                var expected=suffix=="empty"?"EMPTY":Expected;
                if(File.ReadAllText(result).ReplaceLineEndings("\n").Trim()!=expected)
                    throw new IOException("Invalid control results");
                b.Description=suffix=="empty"?"Только конфигурация · 0 заказов":"3 заказа · 3 600,25";
                b.Client="Толстый клиент (ОП)";
                if(b!=original)b.Group=@"Восстановленные\"+line;
                b.Folder=Path.Combine("Базы",line,b.Folder);
                var output=Directory.CreateDirectory(Path.Combine(dest,b.Folder)).FullName;
                var database=Path.Combine(output,"1Cv8.1CD");
                File.Copy(file,database);
                if(DbHash(file)!=DbHash(database))throw new IOException("Database transfer mismatch");
                File.Copy(result,Path.Combine(output,"Сверка.txt"));
                stand.Bases.Add(b);
            }
        }
        Root=dest;
        Updates.Source="";
        Store.Save(stand);
        Directory.CreateDirectory(Snapshots);
        File.Copy(Store.FileName,Store.Snapshot("Исходный список RC"));
        var reopened=Store.Read(Store.FileName);
        int copies=0;
        foreach(var b in reopened.Bases.Where(x=>x.Favorite))
            foreach(var record in Backup.History(b))
                foreach(var file in record.Files){Backup.Verified(file);copies++;}
        Console.WriteLine($"PASS portable stand: {reopened.Bases.Count} databases, {copies} verified backup files");
    }

    const string Expected="000001 20260101 1250.50\n000002 20260102 2000.00\n000003 20260103 349.75\n3 3600.25";
    static string DbHash(string file){using var f=File.OpenRead(file);return Convert.ToHexString(SHA256.HashData(f));}

    static void Control(Base db,string marker,string operation="verify")
    {
        string folder=Full(db.Folder);
        string result=Path.Combine(folder,"test-"+marker+"-"+operation+".txt");
        if(File.Exists(result))throw new IOException("Test output already exists");
        var start=Launch.Build(db,new Accounts(),false);
        start.ArgumentList.Add("/RunModeOrdinaryApplication");
        start.ArgumentList.Add("/C");
        start.ArgumentList.Add(marker+"-"+operation);
        Test85.Batch(start,Full(db.Folder+"-"+operation+".log"));
        if(!File.Exists(result))throw new IOException("Control report not created: "+result);
        string rows=File.ReadAllText(result).ReplaceLineEndings("\n").Trim();
        Console.WriteLine(rows);
        var expected=operation=="empty"?"EMPTY":Expected;
        if(rows!=expected)throw new IOException("Unexpected documents or control total: "+db.Name);
        Console.WriteLine($"PASS {db.Version} {db.Folder} {operation}");
    }
    public static void Run(string line)
    {
        if(line is not ("8.3" or "8.5"))throw new ArgumentException("Use --local-rc 8.3 or 8.5");
        Console.WriteLine("Stand "+Root);
        Updates.Source="";
        var marker=Guid.NewGuid().ToString("N");
        var source=new Base{Name="Заказы · "+line,Group="Исходные",Folder="Source",Version=line,Config=Name(line),
            Release="1.0.0.1",Kind=BaseKind.Test,Favorite=true,Bits="x64"};
        Directory.CreateDirectory(Full(source.Folder));
        Console.WriteLine("Platform "+Launch.Resolve(source,true));
        Backup.CreateEmpty(source).GetAwaiter().GetResult();
        Configure(source,marker);
        Control(source,marker,"create");
        var list=new Library{Bases=[source],Groups=["Исходные","Восстановленные"]};
        foreach(string format in new[]{"DT","CF","ZIP","7z"})
        {
            if(format=="7z")
                try {ArchivePaths.Read().Resolve(format);}
                catch(FileNotFoundException){Console.WriteLine("SKIP "+format+" missing writer");continue;}
            var plan=new BackupPlan{Format=format,Name="Проверка "+format,Folders=[@"Копии\Основные",@"Копии\Зеркало"]};
            source.BackupPlans.Add(plan);
            source.SelectedPlan??=plan.Id;
            var saved=Backup.Save(source,new(),plan).GetAwaiter().GetResult();
            if(saved.Files.Count!=2 || saved.Files[0].Hash!=saved.Files[1].Hash)throw new IOException("Mirror mismatch");
            Backup.Verified(saved.Files[0]);
            var input=Backup.Verified(saved.Files[1]);
            var copy=Backup.NewBase(source,line+" · "+format,format,"Восстановленные");
            if(format=="CF")
            {
                Directory.CreateDirectory(Full(copy.Folder));
                Backup.CreateEmpty(copy).GetAwaiter().GetResult();
                Backup.Run(copy,new(),input,true).GetAwaiter().GetResult();
                Designer(copy,"ApplyCF","/UpdateDBCfg");
            }
            else
            {
                Backup.CreateCopy(source,new(),copy,input).GetAwaiter().GetResult();
                if(BackupPlan.IsArchive(format))
                {
                    if(DbHash(Path.Combine(Full(source.Folder),"1Cv8.1CD"))!=DbHash(Path.Combine(Full(copy.Folder),"1Cv8.1CD")))
                        throw new IOException("Binary mismatch");
                }
            }
            Control(copy,marker,format=="CF"?"empty":"verify");
            list.Bases.Add(copy);
        }
        Control(source,marker);
        Store.Save(list);
        Console.WriteLine("PASS local stand "+line);
    }
}
