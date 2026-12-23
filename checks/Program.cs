using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Starter;
using static Starter.Paths;
using Library=Starter.Library;

static class Tests
{
    static void Assert(bool ok,string what)
    {
        if(!ok)throw new Exception(what);
        Console.WriteLine("OK  "+what);
    }
    static async Task ServerCopy(Base server,Accounts accounts,ConfigInfo expected,bool dtOnly)
    {
        Console.WriteLine($"Test directory: {Root}");
        using var monitor=new ExportMonitor();
        var dt=await Backup.Save(server,accounts,new BackupPlan{Format="DT"},monitor);
        var file=Backup.Verified(dt.Files.Single());
        Console.WriteLine($"OK  DT and SHA-256, {dt.Size}");
        if(dtOnly)return;
        var cf=await Backup.Save(server,accounts,new BackupPlan{Format="CF"},monitor);
        Backup.Verified(cf.Files.Single());
        Console.WriteLine($"OK  CF and SHA-256, {cf.Size}");
        var copy=Backup.NewBase(server,"Restored","Restored","Tests");
        await Backup.CreateCopy(server,accounts,copy,file,monitor);
        Console.WriteLine("OK  DT restored to new file database");
        copy.WindowsAuth=server.WindowsAuth;
        var actual=await ConfigReader.Read(copy,accounts,default);
        Assert(actual==expected,"restored configuration name and version match server");
    }

    [STAThread]
    static void Main(string[] args)
    {
        if(args is ["--wait-fixture"]){Console.ReadLine();return;}
        if(args is ["--launch-fixture"])return;
        if(args is ["--idle-archive"]){Thread.Sleep(15000);return;}
        if(args is ["--active-archive"]){for(int i=0;i<18;i++){Console.WriteLine(i);Thread.Sleep(90);}return;}
        if(args is ["--windows-task",var exe]){ScheduleChecks.WindowsTest(exe);return;}
        if(args is ["--timed-task",var published]){ScheduleChecks.WindowsTest(published,true);return;}
        if(args is ["--schedule85"]){ScheduleChecks.TrayTest();return;}
        if(args is ["--preview-legacy"]){ExchangeChecks.LocalPreview();return;}
        if (args is ["--test85"]) { Test85.Run(); return; }
        if (args is ["--copies85"]) { Test85.CheckCopies(); return; }
        if (args is ["--metadata"]) { Test85.CheckMetadata(); return; }
        if (args is ["--metadata",var v85,var v83]) { Test85.CheckMetadata(v85,v83); return; }
        if (args is ["--metadata",..])throw new ArgumentException("--metadata [VERSION_8.5 VERSION_8.3]");
        Root=Path.Combine(AppContext.BaseDirectory,"test-"+Guid.NewGuid());
        Directory.CreateDirectory(Root);
        Schedules.TestDirectory=Full("schedule");
        if(args is ["--local-rc",var branch]){LocalRc.Run(branch);return;}
        if(args is ["--rc-smoke",var standFolder]){LocalRc.Smoke(standFolder);return;}
        if(args is ["--assemble-rc",var source83,var source85,var targetDir])
        {LocalRc.Assemble(source83,source85,targetDir);return;}
        if(args is ["--installer",var olderExe,var package]){InstallerChecks.Run(olderExe,package);return;}
        if(args is ["--about"]){AboutChecks.Run();return;}
        if(args is ["--slow-download"]){DownloadChecks.Slow().GetAwaiter().GetResult();return;}
        if(args is ["--downloads",var folder]){DownloadChecks.Run(folder);return;}
        if(args is ["--web"]){WebChecks.Run();return;}
        if(args is ["--web-clients"]){WebChecks.Clients().GetAwaiter().GetResult();return;}
        if(args is ["--web-browser"]){WebChecks.Browser();return;}
        if(args is ["--channels",var manifestFilePath]){ChannelChecks.Channels(manifestFilePath);return;}
        if(args is ["--confirm-test",var trialRoot]){ChannelChecks.Confirm(trialRoot);return;}
        if(args is ["--channel-trial",var originalExe,var upgradeExe,var signedManifest]){ChannelChecks.Trial(originalExe,upgradeExe,signedManifest);return;}
        if(args is ["--preview-online"]){
            Updates.Source=Updates.Preview;
            Assert(Updates.Check(new Version(0,0,0,0)) && File.Exists(Updates.Pending),"GitHub test channel · "+Updates.ReadyVersion);
            return;
        }
        if(args is ["--dialogs"]){DialogChecks.Run();return;}
        if(args is ["--diagnostics"]){DiagnosticChecks.Run();return;}
        if(args is ["--update-restart",var older]){DiagnosticChecks.Restart(older);return;}
        if(args is ["--list-details"]){ListDetailsChecks.Run();return;}
        if(args is ["--profile"]){ProfileChecks.Run().GetAwaiter().GetResult();return;}
        if(args is ["--profile-example"]){ProfileChecks.Example();return;}
        if(args is ["--foreground", "8.3" or "8.5"]){ForegroundChecks.Run(args[1]);return;}
        if(args is ["--tray-menu"]){TrayChecks.Run();return;}
        if(args is ["--tree"]) {TreeChecks.Run();return;}
        if(args is ["--crash-fixture",var stage]){ResilienceChecks.Worker(stage).GetAwaiter().GetResult();return;}
        if(args is ["--resilience"]){ResilienceChecks.Run().GetAwaiter().GetResult();ResilienceChecks.ResumeInTray();return;}
        if(args is ["--full-disk",var drive,var label]){FullDiskChecks.Run(drive,label).GetAwaiter().GetResult();return;}
        if(args is ["--write-failures"]){WriteFailureChecks.Run().GetAwaiter().GetResult();return;}
        if(args is ["--startup"]) {StartupChecks.Run();return;}
        if(args is ["--server-windows",..])
        {
            if(args.Length!=4 && !(args.Length==5 && args[4] is "--read" or "--dt" or "--copy"))
                throw new ArgumentException("--server-windows SERVER CATALOG VERSION [--read|--dt|--copy]");
            var item=UserBatchChecks.WindowsServerProfile(new Base{
                Name="Server",Remote=true,Server=args[1],Catalog=args[2],Version=args[3],Kind=BaseKind.Test
            });
            Console.WriteLine(Launch.Resolve(item,true));
            if(args.Length==4)return;
            using var key=new Vault();
            Console.WriteLine(Diagnostics.Connection(item,default).GetAwaiter().GetResult());
            try
            {
                var accounts=key.Open(item);
                var config=ConfigReader.Read(item,accounts,default).GetAwaiter().GetResult();
                Console.WriteLine($"OK  {config.Name} {config.Version}");
                if(args[4]!="--read")ServerCopy(item,accounts,config,args[4]=="--dt").GetAwaiter().GetResult();
            }
            catch(ExportCancelledException ex){Console.Error.WriteLine(ex.Message);Environment.ExitCode=2;}
            catch(Exception e) when(e is IOException or TimeoutException)
            {
                Console.Error.WriteLine(e.Message);
                Environment.ExitCode=1;
            }
            return;
        }
        if(args is ["--audit"]){AuditChecks.Run().GetAwaiter().GetResult();return;}
        if(args is ["--archives",var rar])
        {
            ArchiveChecks.Run(Path.GetFullPath(rar),true).GetAwaiter().GetResult();
            return;
        }
        if(args is ["--github"])
        {
            Assert(Updates.Check(new Version(0,1,2,0)) && File.Exists(Updates.Pending),"GitHub download, signature, version and SHA-256");
            Console.WriteLine(Updates.Pending);
            return;
        }
        var demo=Full(@"Базы\Рабочая");
        var other=Full(@"Базы\Новая");
        Directory.CreateDirectory(demo);
        Directory.CreateDirectory(other);
        foreach(var dir in new[]{demo,other}) File.WriteAllText(Path.Combine(dir,"1Cv8.1CD"),"test file content");
        var source=Full("test.v8i");
        File.WriteAllText(source,"[Бухгалтерия]\nFolder=/Рабочие/\nConnect=File=\""+demo+"\";\nVersion=8.5\n[Торговля]\nConnect=Srvr=\"test:1541\";Ref=\"test\";\nDefaultVersion=8.3.24.1342\n");
        var list=new Library{Bases=Import.Read(source).ToList()};
        Assert(list.Bases.Count==2 && list.Bases[1].Address==@"test:1541\test","import");
        var added=Import.Missing(list,Import.Scan(Full("Базы"),default,out _));
        Assert(added.Count==1 && added[0].Folder==other,"scan and deduplication");
        var b=list.Bases[0];
        b.Favorite=true;
        b.Options="/Debug /C \"тест с пробелами\"";
        b.Config="Бухгалтерия предприятия";b.Release="3.0.170";
        var a=new Accounts {Designer=new Login{Name="admin",Password="dummy_secret"},Enterprise=new Login{Name="user",Password="xyz"}};
        using var vault=new Vault();
        vault.Unlock(list,"sample-password");
        vault.Seal(b,a);
        Store.Save(list);
        Assert(!File.ReadAllText(Store.FileName).Contains("dummy_secret"),"encrypted profile");
        b.Favorite=false;
        Store.Save(list);
        var snapshot=Store.Read(Directory.GetFiles(Snapshots).Single());
        Assert(snapshot.Bases[0].Favorite,"snapshot preserves favorites");
        vault.Dispose();
        try{vault.Unlock(snapshot,"wrong");throw new Exception("password accepted");}catch(InvalidDataException){}
        vault.Unlock(snapshot,"sample-password");
        Assert(vault.Open(snapshot.Bases[0]).Designer.Password==a.Designer.Password,"portable vault");
        var platforms=Platform.Installed();
        foreach(var item in list.Bases)
        {
            if(!platforms.Any(x=>x.Release.ToString().StartsWith(item.Version))) continue;
            var d=Launch.Build(item,a,true);
            var e=Launch.Build(item,a,false);
            Assert(d.FileName.Contains(item.Version) && d.ArgumentList.Contains("admin") && !d.ArgumentList.Contains("xyz") &&
                e.ArgumentList.Contains("xyz") && e.ArgumentList.Contains(item.Address) && (item.Remote||e.ArgumentList.Contains("тест с пробелами")),item.Version+" dry launch");
        }
        Assert(Platform.Choose(new Base{Version="8.3"},[new(new Version(8,3,9,1),"x64",""),new(new Version(8,5,1,1),"x64",""),new(new Version(8,3,10,1),"x64","")]).Release.Build==10,"numeric branch selection");
        b.Format="ZIP";
        var file=Backup.Destination(b);
        Backup.Run(b,a,file,false).GetAwaiter().GetResult();
        var dest=Full("Restored");Directory.CreateDirectory(dest);
        Backup.Extract(file,dest);
        Assert(File.ReadAllText(Path.Combine(dest,"1Cv8.1CD"))=="test file content","zip roundtrip");
        BackupChecks.Run(b).GetAwaiter().GetResult();
        WriteFailureChecks.Run().GetAwaiter().GetResult();
        ExportChecks.Run().GetAwaiter().GetResult();
        var cache=Full(b.Id.ToString());
        Directory.CreateDirectory(cache);
        File.WriteAllText(Path.Combine(cache,"keep.pfl"),"profile");
        File.WriteAllText(Path.Combine(cache,"temporary"),"data");
        Cache.Clear(cache,true);
        Assert(Directory.GetFiles(cache).Single().EndsWith(".pfl"),"selective cache");
        Cache.Clear(cache,false);
        Assert(!Directory.Exists(cache),"full cache");
        var manifestFile=Path.GetFullPath(@"..\..\..\..\Releases\release.json",AppContext.BaseDirectory);
        if(File.Exists(manifestFile))
        {
            var manifest=File.ReadAllText(manifestFile);
            var release=Updates.Verify(manifest);
            try {Updates.Verify(manifest.Replace(release.Hash,"tampered"));throw new Exception("tampering accepted");}
            catch(InvalidDataException){}
            Assert(true,"release signature");
        }
        DailyUse.Run(b,a);
        WorkspaceChecks.Run(snapshot);
        Schedules.TestDirectory=Full("schedule");
        PlatformChecks.Run(snapshot.Bases[0]).GetAwaiter().GetResult();
        IntegrityChecks.Run().GetAwaiter().GetResult();
        ArchiveChecks.Run().GetAwaiter().GetResult();
        ScheduleChecks.Run().GetAwaiter().GetResult();
        ExchangeChecks.Run();
        WebChecks.Rules();
        DownloadChecks.Transport().GetAwaiter().GetResult();
        Schedules.TestDirectory=Full("schedule");
        AuditChecks.Run().GetAwaiter().GetResult();
        ProfileChecks.Run().GetAwaiter().GetResult();
        var app=new Application{Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        GuideWindow.Register();
        ChannelChecks.Rules();
        AboutChecks.Resources();
        Assert(GuideWindow.Topics.Any(t=>t.Title=="Автор и лицензия" && t.Matches("MIT Wdivin риск")),
            "license and author in offline guide");
        Assert(GuideWindow.Topics.Any(t=>t.Title=="Веб-публикации" && t.Matches("Connect=ws Ctrl+Enter 401 403 404")),
            "offline guide covers web import, launch and HTTP status");
        Assert(GuideWindow.Topics.Any(t=>t.Title=="Архиваторы" && t.Text.Contains("15 минут")) &&
            GuideWindow.Topics.Any(t=>t.Title=="Диагностический отчёт" && t.Text.Contains("7 дней")) &&
            GuideWindow.Topics.Any(t=>t.Title=="Перенос и обновление" && t.Text.Contains("перезапуск") && t.Matches("0.9.5 1.0.0-rc.1 стабильные версии")),
            "guide includes archive timeout, diagnostics and restart instructions");
        Assert(GuideWindow.Topics.Length>=15 && GuideWindow.Topics.Any(t=>t.Matches("Ctrl+Shift+F7")) &&
            GuideWindow.Topics.Any(t=>t.Matches("архиватор RAR")),"offline guide and search index");
        UserBatchChecks.Run(snapshot);
        snapshot.Bases.AddRange(added);
        snapshot.Bases[0].Folder=@"Базы\Рабочая";
        snapshot.Bases[0].Kind=BaseKind.Production;
        snapshot.Bases[0].LastUsed=DateTime.Now;
        added[0].Kind=BaseKind.Test;
        added[0].LastUsed=DateTime.Now.AddMinutes(-5);
        var window=new Main(snapshot);
        if(args is ["--ui"])
        {
            Updates.Source="";
            UiSmoke.Run(window);
            return;
        }
        window.Search.Text="а";
        window.Search.Clear();
        Assert(window.Bases.Items.Count==6 && window.Bases.Items.OfType<Entry>().Count(e=>e.StarredSection)==2,"WPF list, favorites, groups, filter");
        var root=(FrameworkElement)window.Content;
        window.Content=null;
        var frame=new Border{Background=window.Background,Child=root,Width=982,Height=590};
        frame.Measure(new Size(982,590));
        frame.Arrange(new Rect(0,0,982,590));
        frame.UpdateLayout();
        var bmp=new RenderTargetBitmap(982,590,96,96,PixelFormats.Pbgra32);
        bmp.Render(frame);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var preview=File.Create(Path.Combine(AppContext.BaseDirectory,"preview.png"));
        png.Save(preview);
        Console.WriteLine("OK  WPF rendered");
        void Resize(int width)
        {
            frame.Width=width;
            frame.Measure(new Size(width,590));
            frame.Arrange(new Rect(0,0,width,590));
            frame.UpdateLayout();
        }
        static ScrollViewer? FindViewer(DependencyObject obj)
        {
            if(obj is ScrollViewer viewer)return viewer;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++)
                if(FindViewer(VisualTreeHelper.GetChild(obj,i)) is {} v)return v;
            return null;
        }
        var scroll=FindViewer(window.Bases)!;
        void Fits(int count)
        {
            double used=window.Table.Columns.Sum(c=>c.Width);
            Console.WriteLine($"list={window.Bases.ActualWidth}, viewport={scroll.ViewportWidth}, used={used}");
            Assert(window.Table.Columns.Count==count && scroll.ComputedHorizontalScrollBarVisibility!=Visibility.Visible
                && used<=scroll.ViewportWidth && used>=scroll.ViewportWidth-8,$"fit {count} columns");
        }
        Fits(4);
        Resize(732);
        Fits(3);
        Assert(window.Table.Columns.SequenceEqual(new[]{window.NameCol,window.VersionCol,window.ConfigCol}),"narrow priority");
        Resize(1110);
        Fits(5);
        Resize(1400);
        Fits(6);
        window.ApplyColumns([new("Name",ColumnMode.Always),new("Size",ColumnMode.Always),
            new("Modified",ColumnMode.Always),new("Version",ColumnMode.Always)]);
        Resize(1390);
        Fits(4);
        Assert(window.Table.Columns.Contains(window.SizeCol) && window.Table.Columns.Contains(window.ModifiedCol),"optional file columns");
        window.ApplyColumns([new("Name",ColumnMode.Always),new("Version",ColumnMode.Auto),new("Config",ColumnMode.Auto),
            new("Release",ColumnMode.Auto),new("Address",ColumnMode.Auto),new("Note",ColumnMode.Auto)]);
        for(int i=0;i<50;i++)snapshot.Bases.Add(new Base{Name="Дополнительная "+i,Folder=demo});
        window.Search.Text="Дополнительная";
        Resize(1399);
        Assert(scroll.ComputedVerticalScrollBarVisibility==Visibility.Visible,"vertical scroll");
        Fits(6);
        frame.Height=540;
        frame.UpdateLayout();
        Fits(6);
        Resize(732);
        Fits(3);
        window.ApplyColumns([new("Name",ColumnMode.Always),new("Note",ColumnMode.Always),
            new("Version",ColumnMode.Hidden), new("Config",ColumnMode.Auto),
            new("Release",ColumnMode.Auto),new("Address",ColumnMode.Auto)]);
        Assert(window.Table.Columns.SequenceEqual(new[]{window.NameCol,window.NoteCol}),"forced visibility");
        window.Table.Columns.Move(1,0);
        Resize(1400);
        Fits(5);
        var reopened=new Main(snapshot);
        var content=(FrameworkElement)reopened.Content;
        reopened.Content=null;
        content.Measure(new Size(1400,590));
        content.Arrange(new Rect(0,0,1400,590));
        content.UpdateLayout();
        Assert(reopened.Table.Columns[0]==reopened.NoteCol && !reopened.Table.Columns.Contains(reopened.VersionCol),"saved order and visibility");
        reopened.ExitApplication();
        window.ExitApplication();
        app.Shutdown();
    }
}
