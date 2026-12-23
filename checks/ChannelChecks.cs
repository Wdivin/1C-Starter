using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class ChannelChecks
{
    static void Check(bool valid,string description)
    {
        if(!valid)throw new InvalidOperationException(description);
        Console.WriteLine("OK  "+description);
    }
    static string Hash(string file)
    {
        using var stream=File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static void Rules()
    {
        var stable=new Version(0,9,1,0);
        var first=new Version(0,9,1,1);
        var next=new Version(0,9,1,12);
        const string index="""
            [
              {"draft":false,"prerelease":true,"tag_name":"v0.9.1-rc.12"},
              {"draft":true,"prerelease":true,"tag_name":"v1.0.0-rc.1"},
              {"draft":false,"prerelease":false,"tag_name":"v0.9.2-rc.1"},
              {"draft":false,"prerelease":true,"tag_name":"v0.9.2-rc.0"},
              {"draft":false,"prerelease":true,"tag_name":"v0.9.2-rc.65535"},
              {"draft":false,"prerelease":true,"tag_name":"v0.9.1-rc.2"},
              {"draft":false,"prerelease":true,"tag_name":"v1.0.0-rc.1/other"}
            ]
            """;
        Check(Updates.FindPreview(index,new(0,9,0,0))==next,"numeric RC order excludes invalid tags and drafts");
        Check(Updates.FindPreview(index,stable)==null && Updates.FindPreview("[]",stable)==null,"stable supersedes its RC");
        Check(Updates.Newer(stable,next) && !Updates.Newer(next,stable) && Updates.Newer(next,first) &&
            !Updates.Newer(first,first) && !Updates.Newer(stable,new Version(0,9,2,1)),"version precedence and no downgrade");
        Check(Updates.Display(stable)=="0.9.1" && Updates.Display(next)=="0.9.1-rc.12","distinct versions");
    }

    public static void Channels(string manifestPath)
    {
        Rules();
        var signed=File.ReadAllText(manifestPath);
        var release=Updates.Verify(signed,true);
        string index="[]";
        var calls=new List<string>();
        string Read(string url,int limit)
        {
            calls.Add(url);
            return url.StartsWith("https://api.github.com/")?index:signed;
        }
        Check(Updates.Source==Updates.GitHub && Updates.Fetch(Updates.GitHub,Read).Release==release &&
            calls.Count==1 && calls.Single().EndsWith("/latest/download/release.json"),"default reads only stable manifest");
        Check(Updates.Fetch(Updates.Preview,Read).Release==release && calls.Count==3,"preview falls back to stable");
        index="""[{"tag_name":"v1.1.0-rc.3","prerelease":true,"draft":false}]""";
        try {Updates.Fetch(Updates.Preview,Read);throw new Exception("accepted mismatched RC");}
        catch(InvalidDataException){Check(calls.Last().EndsWith("/download/v1.1.0-rc.3/release.json"),"reject signed file for a different release");}

        Updates.Source="";
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,
            Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        GuideWindow.Register();
        var main=new Main(new Library());
        main.Show();
        main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var service=main.Menus.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="Сервис");
        var settings=service.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="Настройки…");
        void Configure(int current,int chosen,string expected,bool cancel=false)
        {
            Exception? problem=null;
            main.Dispatcher.InvokeAsync(()=>{
                var w=app.Windows.OfType<Window>().Single(x=>x.Title=="Настройки");
                try
                {
                    var panel=(DockPanel)w.Content;
                    var body=(StackPanel)((ScrollViewer)panel.Children[1]).Content;
                    var mode=body.Children.OfType<DockPanel>().SelectMany(x=>x.Children.OfType<ComboBox>()).Single(c=>c.Items.Contains("Папка"));
                    Check(mode.SelectedIndex==current,"load source "+current);
                    mode.SelectedIndex=chosen;
                    w.UpdateLayout();
                    if(chosen==1)DialogChecks.Render(w,"channel-settings");
                    var path=body.Children.OfType<DockPanel>().Single(d=>d.Children.OfType<TextBlock>().Any(t=>t.Text=="Папка выпусков"));
                    Check(path.IsVisible==(chosen==2),"folder visibility");
                    if(chosen==2)path.Children.OfType<TextBox>().Single().Text="offline";
                    if(cancel){w.Close();return;}
                    var bar=(DockPanel)((Border)panel.Children[0]).Child;
                    bar.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(b=>b.IsDefault)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch(Exception ex){problem=ex;if(w.IsVisible)w.Close();}
            },DispatcherPriority.ApplicationIdle);
            settings.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if(problem!=null)throw problem;
            Check(Updates.Source==expected,"source after settings "+chosen);
        }
        Configure(3,1,"",true);
        Configure(3,1,Updates.Preview);
        Configure(1,0,Updates.GitHub);
        Configure(0,2,"offline");
        Configure(2,3,"");
        main.ExitApplication();
        app.Shutdown();
    }

    // A child process exercises the actual update button and installer handshake.
    // The controller supplies only a private test directory and signed historical binaries.
    public static void Confirm(string root)
    {
        var relative=Path.GetRelativePath(AppContext.BaseDirectory,root).Split(Path.DirectorySeparatorChar);
        if(relative.Length!=2 || !relative[0].StartsWith("test-") || !Guid.TryParse(relative[0][5..],out _) || relative[1]!="Transferred")
            throw new ArgumentException("Expected isolated test profile");
        Root=root;
        Schedules.TestDirectory=Full("schedule");
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,
            Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        var main=new Main(Store.Read(Store.FileName));
        main.Show();
        main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var installed=Version.Parse(FileVersionInfo.GetVersionInfo(Full("Starter.exe")).FileVersion!);
        Updates.Source="feed";
        Check(Updates.Check(installed),"signed update staged");
        main.ShowUpdate(Updates.ReadyVersion);
        main.UpdateLayout();
        Check(main.UpdateReady.IsVisible,"restart button visible");
        main.Dispatcher.InvokeAsync(()=>{
            var dialog=app.Windows.OfType<Window>().Single(w=>w.Title=="Обновление стартера");
            var footer=(DockPanel)((Border)((DockPanel)dialog.Content).Children[0]).Child;
            var yes=footer.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(x=>x.Content as string=="Перезапустить");
            yes.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        },DispatcherPriority.ApplicationIdle);
        main.UpdateReady.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(main.RestartAfterUpdate && !main.IsVisible,"confirmed restart closed application");
        app.Shutdown();
        Updates.OnExit(main.RestartAfterUpdate,Full("Starter.exe"));
    }

    public static void Trial(string oldExe,string newExe,string manifest)
    {
        var before=Hash(oldExe);
        var after=Hash(newExe);
        Check(Updates.Verify(File.ReadAllText(manifest),true).Hash==after,"published target manifest");
        ProfileChecks.Example();
        var list=Store.Read(Store.FileName);
        list.CollapsedGroups.Add(list.Groups.Single());
        list.FavoritesCollapsed=true;
        list.TreeOrder.Add("B:"+list.Bases.Last().Id);
        list.Bases[0].BackupPlans.Add(new BackupPlan{Name="Test plan",Folders=["Archive"]});
        Store.Save(list);
        var originalData=Data;
        Root=Directory.CreateDirectory(Full("Transferred")).FullName;
        Schedules.TestDirectory=Full("schedule");
        foreach(var file in Directory.EnumerateFiles(originalData,"*",SearchOption.AllDirectories))
        {
            var copy=Path.Combine(Data,Path.GetRelativePath(originalData,file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file,copy);
        }
        var digests=Directory.EnumerateFiles(Data,"*.json",SearchOption.AllDirectories).ToDictionary(x=>x,Hash);
        void Intact()
        {
            Check(digests.All(pair=>Hash(pair.Key)==pair.Value),"list and snapshots unchanged");
            var saved=Store.Read(Store.FileName);
            using var vault=new Vault();
            vault.Unlock(saved,"demo-080");
            var user=vault.Open(saved.Bases[0]);
            Check(saved.FavoritesCollapsed && saved.Bases[0].Favorite && saved.CollapsedGroups.Count==1 &&
                saved.Bases[0].BackupPlans.Single().Name=="Test plan" && user.Enterprise.Password=="test-only" &&
                user.Others.Single().Designer.Name=="Разработчик","portable vault, profiles, favorite and scenario readable");
        }
        Intact();
        var target=Full("Starter.exe");
        File.Copy(oldExe,target);
        var feed=Directory.CreateDirectory(Full("feed")).FullName;
        File.Copy(manifest,Path.Combine(feed,"release.json"));
        File.Copy(newExe,Path.Combine(feed,"Starter.exe"));
        Updates.Source="feed";
        var installed=Version.Parse(FileVersionInfo.GetVersionInfo(target).FileVersion!);
        // A truncated download must never be installed. Retry with an intact file.
        using(var broken=File.OpenWrite(Path.Combine(feed,"Starter.exe")))broken.SetLength(1024);
        try {Updates.Check(installed);throw new Exception("short update accepted");}
        catch(InvalidDataException){Check(Hash(target)==before && Updates.Pending==null,"truncated update leaves old file intact");}
        File.Copy(newExe,Path.Combine(feed,"Starter.exe"),true);
        Check(Updates.Check(installed),"retry succeeded");
        using(var held=File.Open(target,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            try {Updates.Apply(Updates.Pending!,false);throw new Exception("replaced locked EXE");}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                Check(Hash(target)==before && !File.Exists(target+".previous") &&
                    !Directory.EnumerateFiles(Root,"*.new").Any(),"blocked replacement leaves no partial EXE");
            }
        }
        Updates.Source=Updates.Preview;
        Check(Updates.Pending==null,"channel change cancels pending install");
        Updates.Source="";
        using var driver=Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Checks.exe")){
            UseShellExecute=false,CreateNoWindow=true,ArgumentList={"--confirm-test",Root}})!;
        Check(driver.WaitForExit(30000) && driver.ExitCode==0,"restart handoff");
        Process? running=null;
        for(int i=0;i<120 && running==null;i++)
        {
            Thread.Sleep(200);
            foreach(var p in Process.GetProcessesByName("Starter"))
            {
                try
                {
                    if(string.Equals(p.MainModule?.FileName,target,StringComparison.OrdinalIgnoreCase)){running=p;break;}
                }
                catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
                p.Dispose();
            }
        }
        using(var updated=running??throw new Exception("No restarted application"))
            DiagnosticChecks.CloseFixture(updated);
        Check(Hash(target)==after && Hash(target+".previous")==before,"installed expected EXE and preserved original");
        Intact();
        Updates.Source="";
        File.Replace(target+".previous",target,target+".before-rollback");
        using var rolled=Process.Start(new ProcessStartInfo(target){WorkingDirectory=Root,UseShellExecute=false})!;
        DiagnosticChecks.CloseFixture(rolled);
        Check(Hash(target)==before && Hash(target+".before-rollback")==after,"rollback kept both executables");
        Intact();
    }
}
